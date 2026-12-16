using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using uLipSync;

#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Events;
#endif

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Streamlines uLipSync (BakedData) + Idle/Talking Animator state + blinking + look-at
    /// on a BoZo modular character across URP, VR, WebXR, and WebGL.
    /// Automatically re-binds uLipSyncBlendShape whenever OutfitSystem rebuilds CombinedSkinnedMesh.
    /// </summary>
    [DefaultExecutionOrder(50)]
    public class BoZoULipSyncBridge : MonoBehaviour
    {
        [Serializable]
        public class PhonemeBinding
        {
            public string phoneme;
            public string blendShapeName;
            [Range(0f, 1.5f)] public float maxWeight = 0.85f;
        }

        [Header("BoZo & uLipSync References")]
        [SerializeField] private OutfitSystem outfitSystem;
        [SerializeField] private AudioSource voiceAudioSource;
        [SerializeField] private uLipSyncBakedDataPlayer bakedDataPlayer;
        [SerializeField] private uLipSyncBlendShape lipSyncBlendShape;

        [Header("Motion Animation (Idle <-> Talking)")]
        [SerializeField] private string isTalkingBoolParam = "IsTalking";
        [Tooltip("Optional: keep talking animation active for a brief tail after audio stops.")]
        [SerializeField] private float talkingStopDelay = 0.1f;

        [Header("Phoneme -> BoZo BlendShape Mapping")]
        [SerializeField] private List<PhonemeBinding> phonemeBindings = new List<PhonemeBinding>
        {
            new PhonemeBinding { phoneme = "A", blendShapeName = "Expression_LipsA", maxWeight = 1.0f },
            new PhonemeBinding { phoneme = "I", blendShapeName = "Expression_LipsI", maxWeight = 1.0f },
            new PhonemeBinding { phoneme = "U", blendShapeName = "Expression_LipsU", maxWeight = 1.0f },
            new PhonemeBinding { phoneme = "E", blendShapeName = "Expression_LipsE", maxWeight = 1.0f },
            new PhonemeBinding { phoneme = "O", blendShapeName = "Expression_LipsO", maxWeight = 1.0f }
        };

        [Header("Symmetric Mouth Mirroring (_L -> _R)")]
        [Tooltip("Only needed if you map asymmetric _L shapes instead of Expression_LipsA/I/U/E/O.")]
        [SerializeField] private bool mirrorLeftToRightMouth = false;

        [Header("Jaw & Teeth Synchronization")]
        [Tooltip("BoZo's Expression_LipsA/I/U/E/O only move the lips. Enable this to also open the jaw & lower teeth (Expression_Jaw_Open).")]
        [SerializeField] private bool syncJawWithLips = true;
        [Range(0f, 100f)]
        [SerializeField] private float maxJawOpenWeight = 60f;
        [SerializeField] private float jawSmoothSpeed = 24f;
        [Range(0f, 1f)] [SerializeField] private float jawForA = 0.70f;
        [Range(0f, 1f)] [SerializeField] private float jawForO = 0.50f;
        [Range(0f, 1f)] [SerializeField] private float jawForE = 0.35f;
        [Range(0f, 1f)] [SerializeField] private float jawForU = 0.15f;
        [Range(0f, 1f)] [SerializeField] private float jawForI = 0.12f;

        [Header("Auto Blinking")]
        [SerializeField] private bool enableBlinking = true;
        [SerializeField] private Vector2 blinkIntervalRange = new Vector2(2.4f, 5.2f);
        [SerializeField] private float blinkDuration = 0.14f;

        [Header("Natural Talking Smile")]
        [Tooltip("Applies a warm smile while talking and softens it when the mouth opens wide so lip-sync never stacks into an extreme grin.")]
        [SerializeField] private bool enableTalkingSmile = true;
        [Range(0f, 100f)] [SerializeField] private float talkingSmileWeight = 45f;
        [Range(0f, 100f)] [SerializeField] private float idleSmileWeight = 35f;
        [Range(0f, 1f)] [Tooltip("Reduces smile corners when jaw/vowels open wide to avoid creepy teeth stretching.")]
        [SerializeField] private float smileMouthOpenDucking = 0.55f;
        [Range(0f, 1f)] [SerializeField] private float smileWideRatio = 0.25f;
        [Range(0f, 1f)] [Tooltip("Lower-eyelid raise (Duchenne smile) paired with eyebrow lift so squinting looks warm, not evil.")]
        [SerializeField] private float smileEyeSquintRatio = 0.25f;
        [Range(0f, 1f)] [Tooltip("Lifts Expression_Brows_Raised_L/R with the smile so squinting eyes look friendly and open.")]
        [SerializeField] private float smileBrowRaiseRatio = 0.55f;
        [Range(0f, 0.5f)] [Tooltip("Slight inner-brow lift (Expression_Brows_Sad_L/R) matching BSMC_Smile to soften angled brows.")]
        [SerializeField] private float smileInnerBrowSoftRatio = 0.15f;
        [Range(0f, 25f)] [Tooltip("Subtle conversational eyebrow bounce while speaking.")]
        [SerializeField] private float talkingBrowExpressiveness = 10f;
        [SerializeField] private bool clearAngryBrowsOnSmile = true;
        [SerializeField] private float smileSmoothSpeed = 10f;
        [Tooltip("Clamps extreme Animator smile/grimace blendshapes during speech so they don't stack on top of uLipSync visemes.")]
        [SerializeField] private bool clampExtremeMouthDuringSpeech = true;

        [Header("Player Look-At (VR / WebXR / WebGL)")]
        [SerializeField] private bool lookAtPlayer = true;
        [SerializeField] private Transform lookTargetOverride;
        [SerializeField] private float headTurnSpeed = 6f;
        [SerializeField] private float maxHeadYaw = 55f;
        [SerializeField] private float maxHeadPitch = 25f;

        [Header("Events")]
        public UnityEvent OnTalkingStarted;
        public UnityEvent OnTalkingStopped;

        private SkinnedMeshRenderer bodyRenderer;
        private Animator animator;
        private Transform headBone;
        private bool hasHeadBone;
        private bool hasIsTalkingParam;

        private readonly List<(int leftIdx, int rightIdx)> mirrorPairs = new List<(int, int)>();
        private int jawOpenIdx = -1;
        private int lipsAIdx = -1;
        private int lipsIIdx = -1;
        private int lipsUIdx = -1;
        private int lipsEIdx = -1;
        private int lipsOIdx = -1;
        private int eyeClosedLIdx = -1;
        private int eyeClosedRIdx = -1;
        private int mouthHappyLIdx = -1;
        private int mouthHappyRIdx = -1;
        private int mouthWideLIdx = -1;
        private int mouthWideRIdx = -1;
        private int mouthGrimaceLIdx = -1;
        private int mouthGrimaceRIdx = -1;
        private int eyeLowerClosedLIdx = -1;
        private int eyeLowerClosedRIdx = -1;
        private int browsRaisedLIdx = -1;
        private int browsRaisedRIdx = -1;
        private int browsSadLIdx = -1;
        private int browsSadRIdx = -1;
        private int browsLoweredLIdx = -1;
        private int browsLoweredRIdx = -1;
        private int browAngryLIdx = -1;
        private int browAngryRIdx = -1;

        private float currentJawWeight;
        private float currentSmileWeight;
        private float currentBrowWeight;
        private float blinkTimer;
        private float blinkProgress = -1f;
        private float currentLookYaw;
        private float currentLookPitch;

        private bool runtimeListenerAttached;
        private bool wasTalking;
        private float stopCooldown;

        public bool IsTalking
        {
            get
            {
                bool bakedPlaying = bakedDataPlayer != null && bakedDataPlayer.isPlaying;
                bool audioPlaying = voiceAudioSource != null && voiceAudioSource.isPlaying;
                return bakedPlaying || audioPlaying;
            }
        }

        private void Awake()
        {
            ResolveComponentReferences();
            ResetBlinkTimer();
        }

        private void OnEnable()
        {
            ResolveComponentReferences();

            if (outfitSystem != null)
            {
                outfitSystem.OnRigChanged += OnRigChanged;
                outfitSystem.OnCharacterLoaded += RefreshRigBindings;
            }

            EnsureRuntimeLipSyncConnection();
            RefreshRigBindings();
        }

        private void OnDisable()
        {
            if (outfitSystem != null)
            {
                outfitSystem.OnRigChanged -= OnRigChanged;
                outfitSystem.OnCharacterLoaded -= RefreshRigBindings;
            }

            RemoveRuntimeLipSyncConnection();
        }

        private void OnRigChanged(SkinnedMeshRenderer _) => RefreshRigBindings();

        private void ResolveComponentReferences()
        {
            if (outfitSystem == null)
                outfitSystem = GetComponent<OutfitSystem>();

            if (voiceAudioSource == null)
                voiceAudioSource = GetComponentInChildren<AudioSource>();

            if (bakedDataPlayer == null)
                bakedDataPlayer = GetComponent<uLipSyncBakedDataPlayer>();

            if (lipSyncBlendShape == null)
                lipSyncBlendShape = GetComponent<uLipSyncBlendShape>();
        }

        private void EnsureRuntimeLipSyncConnection()
        {
            if (bakedDataPlayer == null || lipSyncBlendShape == null) return;

            // Only attach a runtime listener if none was persistently wired in the Inspector.
            if (bakedDataPlayer.onLipSyncUpdate.GetPersistentEventCount() == 0 && !runtimeListenerAttached)
            {
                bakedDataPlayer.onLipSyncUpdate.AddListener(lipSyncBlendShape.OnLipSyncUpdate);
                runtimeListenerAttached = true;
            }
        }

        private void RemoveRuntimeLipSyncConnection()
        {
            if (bakedDataPlayer != null && lipSyncBlendShape != null && runtimeListenerAttached)
            {
                bakedDataPlayer.onLipSyncUpdate.RemoveListener(lipSyncBlendShape.OnLipSyncUpdate);
                runtimeListenerAttached = false;
            }
        }

        /// <summary>
        /// Re-binds uLipSyncBlendShape, mirror pairs, blink blendshapes, head bone, and Animator
        /// to the current merged CombinedSkinnedMesh.
        /// </summary>
        public void RefreshRigBindings()
        {
            if (outfitSystem == null) return;

            bodyRenderer = outfitSystem.GetCharacterBody();
            animator = outfitSystem.animator;

            ApplyBindingsToULipSync();
            CacheMirrorAndBlinkIndices();
            CacheHeadBone();
            CacheAnimatorParams();
        }

        private void ApplyBindingsToULipSync()
        {
            if (lipSyncBlendShape == null || bodyRenderer == null || bodyRenderer.sharedMesh == null) return;

            lipSyncBlendShape.skinnedMeshRenderer = bodyRenderer;
            // LateUpdate ensures lip-sync applies after Animator pose evaluation.
            lipSyncBlendShape.updateMethod = UpdateMethod.LateUpdate;

            Mesh mesh = bodyRenderer.sharedMesh;
            lipSyncBlendShape.blendShapes.Clear();

            for (int i = 0; i < phonemeBindings.Count; i++)
            {
                PhonemeBinding binding = phonemeBindings[i];
                if (string.IsNullOrEmpty(binding.phoneme) || string.IsNullOrEmpty(binding.blendShapeName))
                    continue;

                int idx = FindBlendShapeIndex(mesh, binding.blendShapeName);
                // Fallback if a custom head lacks Expression_Lips* visemes
                if (idx < 0)
                    idx = FindFallbackShapeIndex(mesh, binding.phoneme);

                lipSyncBlendShape.blendShapes.Add(new uLipSyncBlendShape.BlendShapeInfo
                {
                    phoneme = binding.phoneme,
                    index = idx,
                    maxWeight = binding.maxWeight
                });
            }
        }

        private static int FindFallbackShapeIndex(Mesh mesh, string phoneme)
        {
            return phoneme switch
            {
                "A" => FindBlendShapeIndex(mesh, "Expression_Jaw_Open"),
                "I" => FindBlendShapeIndex(mesh, "Expression_Mouth_Wide_L"),
                "U" => FindBlendShapeIndex(mesh, "Expression_Mouth_Pucker_L"),
                "E" => FindBlendShapeIndex(mesh, "Expression_Mouth_Wide_L"),
                "O" => FindBlendShapeIndex(mesh, "Expression_Mouth_Oh_L"),
                _ => -1
            };
        }

        private void CacheMirrorAndBlinkIndices()
        {
            mirrorPairs.Clear();
            jawOpenIdx = -1;
            lipsAIdx = lipsIIdx = lipsUIdx = lipsEIdx = lipsOIdx = -1;
            eyeClosedLIdx = -1;
            eyeClosedRIdx = -1;

            if (bodyRenderer == null || bodyRenderer.sharedMesh == null) return;

            Mesh mesh = bodyRenderer.sharedMesh;

            jawOpenIdx = FindBlendShapeIndex(mesh, "Expression_Jaw_Open");
            lipsAIdx = FindBlendShapeIndex(mesh, "Expression_LipsA");
            lipsIIdx = FindBlendShapeIndex(mesh, "Expression_LipsI");
            lipsUIdx = FindBlendShapeIndex(mesh, "Expression_LipsU");
            lipsEIdx = FindBlendShapeIndex(mesh, "Expression_LipsE");
            lipsOIdx = FindBlendShapeIndex(mesh, "Expression_LipsO");

            if (mirrorLeftToRightMouth)
            {
                TryAddMirrorPair(mesh, "Expression_Mouth_Pucker_L", "Expression_Mouth_Pucker_R");
                TryAddMirrorPair(mesh, "Expression_Mouth_Wide_L", "Expression_Mouth_Wide_R");
                TryAddMirrorPair(mesh, "Expression_Mouth_Oh_L", "Expression_Mouth_Oh_R");
            }

            eyeClosedLIdx = FindBlendShapeIndex(mesh, "Expression_Eyes_UpperClosed_L", "BS_Eyes_UpperClosed_L");
            eyeClosedRIdx = FindBlendShapeIndex(mesh, "Expression_Eyes_UpperClosed_R", "BS_Eyes_UpperClosed_R");

            mouthHappyLIdx = FindBlendShapeIndex(mesh, "Expression_Mouth_Happy_L", "Expression_MouthSmile_L", "BS_Mouth_Happy_L");
            mouthHappyRIdx = FindBlendShapeIndex(mesh, "Expression_Mouth_Happy_R", "Expression_MouthSmile_R", "BS_Mouth_Happy_R");
            mouthWideLIdx = FindBlendShapeIndex(mesh, "Expression_Mouth_Wide_L", "Expression_MouthWide_L", "BS_Mouth_Wide_L");
            mouthWideRIdx = FindBlendShapeIndex(mesh, "Expression_Mouth_Wide_R", "Expression_MouthWide_R", "BS_Mouth_Wide_R");
            mouthGrimaceLIdx = FindBlendShapeIndex(mesh, "Expression_Mouth_Grimace_L", "Expression_Grimace_L");
            mouthGrimaceRIdx = FindBlendShapeIndex(mesh, "Expression_Mouth_Grimace_R", "Expression_Grimace_R");
            eyeLowerClosedLIdx = FindBlendShapeIndex(mesh, "Expression_Eyes_LowerClosed_L", "BS_Eyes_LowerClosed_L");
            eyeLowerClosedRIdx = FindBlendShapeIndex(mesh, "Expression_Eyes_LowerClosed_R", "BS_Eyes_LowerClosed_R");
            browsRaisedLIdx = FindBlendShapeIndex(mesh, "Expression_Brows_Raised_L", "BS_Brows_Raised_L");
            browsRaisedRIdx = FindBlendShapeIndex(mesh, "Expression_Brows_Raised_R", "BS_Brows_Raised_R");
            browsSadLIdx = FindBlendShapeIndex(mesh, "Expression_Brows_Sad_L", "BS_Brows_Sad_L");
            browsSadRIdx = FindBlendShapeIndex(mesh, "Expression_Brows_Sad_R", "BS_Brows_Sad_R");
            browsLoweredLIdx = FindBlendShapeIndex(mesh, "Expression_Brows_Lowered_L", "BS_Brows_Lowered_L");
            browsLoweredRIdx = FindBlendShapeIndex(mesh, "Expression_Brows_Lowered_R", "BS_Brows_Lowered_R");
            browAngryLIdx = FindBlendShapeIndex(mesh, "Expression_Brow_Angry_L", "BS_Brow_Angry_L");
            browAngryRIdx = FindBlendShapeIndex(mesh, "Expression_Brow_Angry_R", "BS_Brow_Angry_R");
        }

        private void TryAddMirrorPair(Mesh mesh, string leftName, string rightName)
        {
            int left = FindBlendShapeIndex(mesh, leftName);
            int right = FindBlendShapeIndex(mesh, rightName);
            if (left >= 0 && right >= 0)
                mirrorPairs.Add((left, right));
        }

        private static int FindBlendShapeIndex(Mesh mesh, params string[] candidates)
        {
            for (int c = 0; c < candidates.Length; c++)
            {
                int exact = mesh.GetBlendShapeIndex(candidates[c]);
                if (exact >= 0) return exact;
            }

            int count = mesh.blendShapeCount;
            for (int i = 0; i < count; i++)
            {
                string shapeName = mesh.GetBlendShapeName(i);
                for (int c = 0; c < candidates.Length; c++)
                {
                    if (shapeName.EndsWith(candidates[c]))
                        return i;
                }
            }
            return -1;
        }

        private void CacheHeadBone()
        {
            hasHeadBone = false;
            if (outfitSystem != null && outfitSystem.GetBones().TryGetValue("head", out Transform bone) && bone != null)
            {
                headBone = bone;
                hasHeadBone = true;
            }
        }

        private void CacheAnimatorParams()
        {
            hasIsTalkingParam = false;
            if (animator == null || string.IsNullOrEmpty(isTalkingBoolParam)) return;

            foreach (var p in animator.parameters)
            {
                if (p.name == isTalkingBoolParam && p.type == AnimatorControllerParameterType.Bool)
                {
                    hasIsTalkingParam = true;
                    break;
                }
            }
        }

        private void Update()
        {
            UpdateTalkingAnimatorState();
            UpdateBlinking();
        }

        private void LateUpdate()
        {
            MirrorMouthBlendShapes();
            SyncJawAndTeethWithLips();
            UpdateNaturalTalkingSmile();
            UpdateHeadLookAt();
        }

        private void SyncJawAndTeethWithLips()
        {
            if (!syncJawWithLips || jawOpenIdx < 0 || bodyRenderer == null || bodyRenderer.sharedMesh == null)
                return;

            int count = bodyRenderer.sharedMesh.blendShapeCount;
            if (jawOpenIdx >= count) return;

            float a = (lipsAIdx >= 0 && lipsAIdx < count) ? bodyRenderer.GetBlendShapeWeight(lipsAIdx) : 0f;
            float i = (lipsIIdx >= 0 && lipsIIdx < count) ? bodyRenderer.GetBlendShapeWeight(lipsIIdx) : 0f;
            float u = (lipsUIdx >= 0 && lipsUIdx < count) ? bodyRenderer.GetBlendShapeWeight(lipsUIdx) : 0f;
            float e = (lipsEIdx >= 0 && lipsEIdx < count) ? bodyRenderer.GetBlendShapeWeight(lipsEIdx) : 0f;
            float o = (lipsOIdx >= 0 && lipsOIdx < count) ? bodyRenderer.GetBlendShapeWeight(lipsOIdx) : 0f;

            float targetJaw = a * jawForA + o * jawForO + e * jawForE + u * jawForU + i * jawForI;
            targetJaw = Mathf.Clamp(targetJaw, 0f, maxJawOpenWeight);

            currentJawWeight = Mathf.Lerp(currentJawWeight, targetJaw, Time.deltaTime * jawSmoothSpeed);

            if (IsTalking || currentJawWeight > 0.05f)
            {
                bodyRenderer.SetBlendShapeWeight(jawOpenIdx, currentJawWeight);
            }
            else if (currentJawWeight > 0f)
            {
                currentJawWeight = 0f;
                bodyRenderer.SetBlendShapeWeight(jawOpenIdx, 0f);
            }
        }

        /// <summary>
        /// Blends a gentle smile while talking (and resting idle), ducking smile intensity
        /// whenever the jaw/lips open wide so visemes + smile never stack into an extreme grin.
        /// </summary>
        private void UpdateNaturalTalkingSmile()
        {
            if (!enableTalkingSmile || bodyRenderer == null || bodyRenderer.sharedMesh == null)
                return;

            int count = bodyRenderer.sharedMesh.blendShapeCount;
            bool talking = IsTalking;

            float lipsA = (lipsAIdx >= 0 && lipsAIdx < count) ? bodyRenderer.GetBlendShapeWeight(lipsAIdx) : 0f;
            float lipsO = (lipsOIdx >= 0 && lipsOIdx < count) ? bodyRenderer.GetBlendShapeWeight(lipsOIdx) : 0f;
            float lipsU = (lipsUIdx >= 0 && lipsUIdx < count) ? bodyRenderer.GetBlendShapeWeight(lipsUIdx) : 0f;

            float maxVisemeOpen = Mathf.Max(lipsA, Mathf.Max(lipsO, lipsU)) / 100f;
            float jawOpenNorm = maxJawOpenWeight > 0.1f ? currentJawWeight / maxJawOpenWeight : 0f;
            float mouthOpenNorm = Mathf.Clamp01(Mathf.Max(jawOpenNorm, maxVisemeOpen));

            float baseSmile = talking ? talkingSmileWeight : idleSmileWeight;
            float duckFactor = talking ? Mathf.Clamp01(1f - mouthOpenNorm * smileMouthOpenDucking) : 1f;
            float targetSmile = baseSmile * duckFactor;

            currentSmileWeight = Mathf.Lerp(currentSmileWeight, targetSmile, Time.deltaTime * smileSmoothSpeed);

            if (mouthHappyLIdx >= 0 && mouthHappyLIdx < count)
                bodyRenderer.SetBlendShapeWeight(mouthHappyLIdx, currentSmileWeight);
            if (mouthHappyRIdx >= 0 && mouthHappyRIdx < count)
                bodyRenderer.SetBlendShapeWeight(mouthHappyRIdx, currentSmileWeight);

            if (clampExtremeMouthDuringSpeech && talking)
            {
                float targetWide = currentSmileWeight * smileWideRatio;
                if (mouthWideLIdx >= 0 && mouthWideLIdx < count)
                    bodyRenderer.SetBlendShapeWeight(mouthWideLIdx, Mathf.Max(targetWide, Mathf.Min(bodyRenderer.GetBlendShapeWeight(mouthWideLIdx), Mathf.Max(targetWide, 35f))));
                if (mouthWideRIdx >= 0 && mouthWideRIdx < count)
                    bodyRenderer.SetBlendShapeWeight(mouthWideRIdx, Mathf.Max(targetWide, Mathf.Min(bodyRenderer.GetBlendShapeWeight(mouthWideRIdx), Mathf.Max(targetWide, 35f))));
                if (mouthGrimaceLIdx >= 0 && mouthGrimaceLIdx < count)
                    bodyRenderer.SetBlendShapeWeight(mouthGrimaceLIdx, 0f);
                if (mouthGrimaceRIdx >= 0 && mouthGrimaceRIdx < count)
                    bodyRenderer.SetBlendShapeWeight(mouthGrimaceRIdx, 0f);
            }
            else
            {
                float wide = currentSmileWeight * smileWideRatio;
                if (mouthWideLIdx >= 0 && mouthWideLIdx < count) bodyRenderer.SetBlendShapeWeight(mouthWideLIdx, wide);
                if (mouthWideRIdx >= 0 && mouthWideRIdx < count) bodyRenderer.SetBlendShapeWeight(mouthWideRIdx, wide);
            }

            float eyeSquint = currentSmileWeight * smileEyeSquintRatio;
            if (eyeLowerClosedLIdx >= 0 && eyeLowerClosedLIdx < count)
                bodyRenderer.SetBlendShapeWeight(eyeLowerClosedLIdx, eyeSquint);
            if (eyeLowerClosedRIdx >= 0 && eyeLowerClosedRIdx < count)
                bodyRenderer.SetBlendShapeWeight(eyeLowerClosedRIdx, eyeSquint);

            // Lift outer & inner brows softly so squinting looks warm and friendly instead of sinister.
            float speechBrowPulse = talking ? (0.5f + 0.5f * Mathf.Sin(Time.time * 4.2f)) * talkingBrowExpressiveness * (0.4f + 0.6f * mouthOpenNorm) : 0f;
            float targetBrow = Mathf.Clamp(currentSmileWeight * smileBrowRaiseRatio + speechBrowPulse, 0f, 100f);
            currentBrowWeight = Mathf.Lerp(currentBrowWeight, targetBrow, Time.deltaTime * smileSmoothSpeed);

            if (browsRaisedLIdx >= 0 && browsRaisedLIdx < count)
                bodyRenderer.SetBlendShapeWeight(browsRaisedLIdx, currentBrowWeight);
            if (browsRaisedRIdx >= 0 && browsRaisedRIdx < count)
                bodyRenderer.SetBlendShapeWeight(browsRaisedRIdx, currentBrowWeight);

            float softInnerBrow = currentSmileWeight * smileInnerBrowSoftRatio;
            if (browsSadLIdx >= 0 && browsSadLIdx < count)
                bodyRenderer.SetBlendShapeWeight(browsSadLIdx, softInnerBrow);
            if (browsSadRIdx >= 0 && browsSadRIdx < count)
                bodyRenderer.SetBlendShapeWeight(browsSadRIdx, softInnerBrow);

            if (clearAngryBrowsOnSmile && currentSmileWeight > 1f)
            {
                if (browsLoweredLIdx >= 0 && browsLoweredLIdx < count) bodyRenderer.SetBlendShapeWeight(browsLoweredLIdx, 0f);
                if (browsLoweredRIdx >= 0 && browsLoweredRIdx < count) bodyRenderer.SetBlendShapeWeight(browsLoweredRIdx, 0f);
                if (browAngryLIdx >= 0 && browAngryLIdx < count) bodyRenderer.SetBlendShapeWeight(browAngryLIdx, 0f);
                if (browAngryRIdx >= 0 && browAngryRIdx < count) bodyRenderer.SetBlendShapeWeight(browAngryRIdx, 0f);
            }
        }

        private void UpdateTalkingAnimatorState()
        {
            bool talkingNow = IsTalking;

            if (talkingNow)
            {
                stopCooldown = talkingStopDelay;
                if (!wasTalking)
                {
                    wasTalking = true;
                    SetAnimatorTalking(true);
                    OnTalkingStarted?.Invoke();
                }
            }
            else if (wasTalking)
            {
                stopCooldown -= Time.deltaTime;
                if (stopCooldown <= 0f)
                {
                    wasTalking = false;
                    SetAnimatorTalking(false);
                    OnTalkingStopped?.Invoke();
                }
            }
        }

        private void SetAnimatorTalking(bool talking)
        {
            if (animator != null && hasIsTalkingParam)
                animator.SetBool(isTalkingBoolParam, talking);
        }

        private void MirrorMouthBlendShapes()
        {
            if (!mirrorLeftToRightMouth || bodyRenderer == null || bodyRenderer.sharedMesh == null) return;

            int count = bodyRenderer.sharedMesh.blendShapeCount;
            for (int i = 0; i < mirrorPairs.Count; i++)
            {
                var (leftIdx, rightIdx) = mirrorPairs[i];
                if (leftIdx < count && rightIdx < count)
                {
                    float leftWeight = bodyRenderer.GetBlendShapeWeight(leftIdx);
                    bodyRenderer.SetBlendShapeWeight(rightIdx, leftWeight);
                }
            }
        }

        private void UpdateBlinking()
        {
            if (!enableBlinking || bodyRenderer == null || bodyRenderer.sharedMesh == null) return;
            if (eyeClosedLIdx < 0 && eyeClosedRIdx < 0) return;

            if (blinkProgress < 0f)
            {
                blinkTimer -= Time.deltaTime;
                if (blinkTimer <= 0f)
                    blinkProgress = 0f;
            }
            else
            {
                blinkProgress += Time.deltaTime / Mathf.Max(0.02f, blinkDuration);
                float weight = Mathf.Sin(Mathf.Clamp01(blinkProgress) * Mathf.PI) * 100f;

                if (eyeClosedLIdx >= 0) bodyRenderer.SetBlendShapeWeight(eyeClosedLIdx, weight);
                if (eyeClosedRIdx >= 0) bodyRenderer.SetBlendShapeWeight(eyeClosedRIdx, weight);

                if (blinkProgress >= 1f)
                {
                    if (eyeClosedLIdx >= 0) bodyRenderer.SetBlendShapeWeight(eyeClosedLIdx, 0f);
                    if (eyeClosedRIdx >= 0) bodyRenderer.SetBlendShapeWeight(eyeClosedRIdx, 0f);
                    blinkProgress = -1f;
                    ResetBlinkTimer();
                }
            }
        }

        private void ResetBlinkTimer()
        {
            blinkTimer = UnityEngine.Random.Range(blinkIntervalRange.x, blinkIntervalRange.y);
        }

        private void UpdateHeadLookAt()
        {
            if (!hasHeadBone || headBone == null || outfitSystem == null) return;

            float targetYaw = 0f;
            float targetPitch = 0f;

            if (lookAtPlayer)
            {
                Transform target = lookTargetOverride != null ? lookTargetOverride : (Camera.main != null ? Camera.main.transform : null);
                if (target != null)
                {
                    Vector3 dirToTarget = target.position - headBone.position;
                    if (dirToTarget.sqrMagnitude > 0.001f)
                    {
                        Transform root = outfitSystem.transform;
                        Vector3 localDir = root.InverseTransformDirection(dirToTarget.normalized);
                        float rawYaw = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;

                        if (Mathf.Abs(rawYaw) <= 115f)
                        {
                            float horizontal = Mathf.Sqrt(localDir.x * localDir.x + localDir.z * localDir.z);
                            float rawPitch = -Mathf.Atan2(localDir.y, horizontal) * Mathf.Rad2Deg;
                            targetYaw = Mathf.Clamp(rawYaw, -maxHeadYaw, maxHeadYaw);
                            targetPitch = Mathf.Clamp(rawPitch, -maxHeadPitch, maxHeadPitch);
                        }
                    }
                }
            }

            float t = Time.deltaTime * headTurnSpeed;
            currentLookYaw = Mathf.Lerp(currentLookYaw, targetYaw, t);
            currentLookPitch = Mathf.Lerp(currentLookPitch, targetPitch, t);

            if (Mathf.Abs(currentLookYaw) > 0.05f || Mathf.Abs(currentLookPitch) > 0.05f)
            {
                Quaternion rootRot = outfitSystem.transform.rotation;
                Quaternion worldDelta = rootRot * Quaternion.Euler(currentLookPitch, currentLookYaw, 0f) * Quaternion.Inverse(rootRot);
                headBone.rotation = worldDelta * headBone.rotation;
            }
        }

        public void SetLookAtEnabled(bool enabled)
        {
            lookAtPlayer = enabled;
        }

        /// <summary>
        /// Plays a pre-baked uLipSync BakedData clip (plays AudioClip + lip-sync + IsTalking motion).
        /// </summary>
        public void Play(BakedData bakedData)
        {
            if (bakedData == null || bakedDataPlayer == null) return;
            RefreshRigBindings();
            EnsureRuntimeLipSyncConnection();
            bakedDataPlayer.Play(bakedData);
        }

        /// <summary>
        /// Fallback for playing a localized AudioClip directly on the character's voice AudioSource
        /// when a language variant only provides an AudioClip without a separate BakedData asset.
        /// </summary>
        public void PlayClipFallback(AudioClip clip)
        {
            if (clip == null) return;
            if (voiceAudioSource == null) ResolveComponentReferences();
            if (voiceAudioSource == null) return;

            Stop();
            voiceAudioSource.clip = clip;
            voiceAudioSource.Play();
        }

        public void Stop()
        {
            if (bakedDataPlayer != null)
                bakedDataPlayer.Stop();

            if (voiceAudioSource != null && voiceAudioSource.isPlaying)
                voiceAudioSource.Stop();
        }

#if UNITY_EDITOR
        [ContextMenu("Auto-Setup uLipSync Components & Wiring")]
        private void AutoSetupInEditor()
        {
            Undo.RecordObject(gameObject, "Auto-Setup BoZo uLipSync Bridge");

            if (outfitSystem == null)
                outfitSystem = GetComponent<OutfitSystem>();

            if (voiceAudioSource == null)
            {
                voiceAudioSource = GetComponentInChildren<AudioSource>();
                if (voiceAudioSource == null)
                    voiceAudioSource = AutoAddedComponentTracker.AddComponentTracked<AudioSource>(gameObject, nameof(BoZoULipSyncBridge));
            }
            voiceAudioSource.playOnAwake = false;

            if (bakedDataPlayer == null)
            {
                bakedDataPlayer = GetComponent<uLipSyncBakedDataPlayer>();
                if (bakedDataPlayer == null)
                    bakedDataPlayer = AutoAddedComponentTracker.AddComponentTracked<uLipSyncBakedDataPlayer>(gameObject, nameof(BoZoULipSyncBridge));
            }
            bakedDataPlayer.audioSource = voiceAudioSource;
            bakedDataPlayer.playOnAwake = false;
            bakedDataPlayer.playAudioSource = true;

            if (lipSyncBlendShape == null)
            {
                lipSyncBlendShape = GetComponent<uLipSyncBlendShape>();
                if (lipSyncBlendShape == null)
                    lipSyncBlendShape = AutoAddedComponentTracker.AddComponentTracked<uLipSyncBlendShape>(gameObject, nameof(BoZoULipSyncBridge));
            }
            lipSyncBlendShape.updateMethod = UpdateMethod.LateUpdate;
            if (outfitSystem != null)
                lipSyncBlendShape.skinnedMeshRenderer = outfitSystem.GetCharacterBody();

            ResetPhonemesToBoZoDefaults();

            // Wire persistent UnityEvent listener without duplicating it
            bool alreadyWired = false;
            int count = bakedDataPlayer.onLipSyncUpdate.GetPersistentEventCount();
            for (int i = 0; i < count; i++)
            {
                if (bakedDataPlayer.onLipSyncUpdate.GetPersistentTarget(i) == lipSyncBlendShape &&
                    bakedDataPlayer.onLipSyncUpdate.GetPersistentMethodName(i) == nameof(uLipSyncBlendShape.OnLipSyncUpdate))
                {
                    alreadyWired = true;
                    break;
                }
            }
            if (!alreadyWired)
            {
                UnityEventTools.AddPersistentListener(bakedDataPlayer.onLipSyncUpdate, lipSyncBlendShape.OnLipSyncUpdate);
            }

            EditorUtility.SetDirty(this);
            EditorUtility.SetDirty(bakedDataPlayer);
            EditorUtility.SetDirty(lipSyncBlendShape);
            EditorUtility.SetDirty(voiceAudioSource);
            Debug.Log("[BoZoULipSyncBridge] Setup complete! Now add an 'IsTalking' (Bool) parameter to your Animator Controller.", this);
        }

        [ContextMenu("Undo Auto-Added Components")]
        private void UndoAutoAddedComponents()
        {
            AutoAddedComponentTracker.UndoBySource(nameof(BoZoULipSyncBridge));
        }

        [ContextMenu("Reset Phonemes to BoZo LipsA-I-U-E-O")]
        private void ResetPhonemesToBoZoDefaults()
        {
            Undo.RecordObject(this, "Reset BoZo Phoneme Bindings");
            phonemeBindings = new List<PhonemeBinding>
            {
                new PhonemeBinding { phoneme = "A", blendShapeName = "Expression_LipsA", maxWeight = 1.0f },
                new PhonemeBinding { phoneme = "I", blendShapeName = "Expression_LipsI", maxWeight = 1.0f },
                new PhonemeBinding { phoneme = "U", blendShapeName = "Expression_LipsU", maxWeight = 1.0f },
                new PhonemeBinding { phoneme = "E", blendShapeName = "Expression_LipsE", maxWeight = 1.0f },
                new PhonemeBinding { phoneme = "O", blendShapeName = "Expression_LipsO", maxWeight = 1.0f }
            };
            mirrorLeftToRightMouth = false;
            EditorUtility.SetDirty(this);
        }
#endif
    }
}
