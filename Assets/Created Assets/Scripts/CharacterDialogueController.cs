using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using uLipSync;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Conversation driver for the single customized character across PC Browser (mouse click),
    /// Keyboard ADA (Tab + Enter/Spacebar), and VR/WebXR rays (XRSimpleInteractable).
    /// Supports pre-baked uLipSync BakedData clips AND multi-language switching via TranslationManager.
    /// </summary>
    public class CharacterDialogueController : MonoBehaviour
    {
        /// <summary>
        /// Optional language-specific override for a single dialogue line (e.g. 'en', 'it', 'fr').
        /// </summary>
        [Serializable]
        public struct LocalizedSpeechVariant
        {
            [Tooltip("ISO language code matching TranslationManager.currentLanguage (e.g. 'en', 'it', 'fr').")]
            public string languageCode;
            [TextArea(2, 4)]
            [Tooltip("Optional localized subtitle override (ignored if TranslationManager resolves translationID).")]
            public string text;
            [Tooltip("Optional language-specific uLipSync BakedData asset (AudioClip + phoneme frames).")]
            public BakedData bakedLipSync;
            [Tooltip("Optional language-specific AudioClip fallback if no BakedData is used.")]
            public AudioClip voiceClip;
        }

        [Serializable]
        public struct DialogueLine
        {
            [Tooltip("Optional CSV ID in TranslationManager for localized subtitle + Resources/Audio/{id}_{lang} fallback.")]
            public string translationID;
            [TextArea(2, 4)]
            public string text;
            [Tooltip("Preferred: uLipSync BakedData asset (contains AudioClip + phoneme frames).")]
            public BakedData bakedLipSync;
            [Tooltip("Optional fallback if no BakedData is assigned.")]
            public AudioClip voiceClip;
            [Tooltip("Fallback speaking duration in seconds when neither BakedData nor AudioClip is assigned.")]
            public float duration;
            [Tooltip("Optional Animator float value for 'Expression' parameter (-1 ignores).")]
            public float animatorExpression;
            [Tooltip("Optional per-language audio, BakedData, and subtitle overrides.")]
            public List<LocalizedSpeechVariant> localizedVariants;
        }

        [Header("Dependencies")]
        [SerializeField] private BoZoULipSyncBridge uLipSyncBridge;
        [SerializeField] private OutfitSystem outfitSystem;
        [SerializeField] private SingleCharacterManager characterManager;
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private GameObject subtitlePanel;

        [Header("World-Space Subtitle Creation & Character Orbit")]
        [Tooltip("Auto-creates a World Space Subtitle Canvas above/around the character if subtitlePanel or subtitleText is unassigned.")]
        [SerializeField] private bool autoCreateSubtitleCanvasIfEmpty = true;
        [SerializeField] private Vector2 subtitleCanvasSize = new Vector2(640f, 160f);
        [SerializeField] private float subtitleCanvasWorldScale = 0.0014f;
        [Tooltip("Orbits the Subtitle Canvas around the character toward Main Camera so it always stays facing the player without CanvasBillboardToMainCamera.")]
        [SerializeField] private bool rotateSubtitleAroundCharacter = true;
        [Tooltip("Orbit offset relative to Character -> Player direction: X = side, Y = height above character pivot, Z = distance toward player.")]
        [SerializeField] private Vector3 subtitleOrbitOffset = new Vector3(0f, 2.05f, 0.35f);
        [SerializeField] private float subtitleOrbitSpeed = 10f;
        [SerializeField] private bool subtitleUprightOnly = true;
        [SerializeField] private bool disableExternalBillboardOnSubtitle = true;

        [Header("Standardized Subtitle Theme (Font, Opacity, Color, Size, ADA)")]
        [Tooltip("Optional shared UIThemeSettings asset (falls back to scene UIThemeManager or ADA defaults).")]
        [SerializeField] private UIThemeSettings uiTheme;
        [Tooltip("When checked, applies theme.subtitleCanvasSize and world scale to the Subtitle Canvas.")]
        [SerializeField] private bool overrideSubtitleSizeFromTheme = false;

        [Header("Dialogue Lines")]
        [SerializeField] private List<DialogueLine> lines = new List<DialogueLine>
        {
            new DialogueLine { text = "Hey! Nice look—ready to get started?", duration = 3.0f, animatorExpression = 1f },
            new DialogueLine { text = "You can talk to me anytime in VR or on the web.", duration = 3.2f, animatorExpression = 0f }
        };

        [Header("CSV Dialogue Import (ID-Based Audio & Text)")]
        [Tooltip("If enabled, automatically builds dialogue lines from TranslationManager CSVs (AquaData_Dialogue or AquaData_Text) and loads AudioClips/BakedData named by ID.")]
        [SerializeField] private bool loadDialogueFromCSV = false;
        [Tooltip("Optional ID prefix filter (e.g. 'Kitchen' loads 'Kitchen1', 'Kitchen2', ...). Leave empty to load all dialogue rows (or specify csvDialogueIDs below).")]
        [SerializeField] private string csvDialoguePrefix = "";
        [Tooltip("Optional explicit list of CSV row IDs in play order (overrides prefix scan if non-empty).")]
        [SerializeField] private List<string> csvDialogueIDs = new List<string>();
        [Tooltip("When true, resolves subtitle text from CSV and loads AudioClip/BakedData named by ID from Resources.")]
        [SerializeField] private bool autoResolveAudioAndTextByID = true;

        [Header("Click, XR Ray & ADA Accessibility")]
        [SerializeField] private bool clickCharacterToAdvance = true;
        [SerializeField] private bool autoSetupCapsuleAndXRInteractable = true;
        [SerializeField] private bool blockClickWhileCustomizing = false;
        [SerializeField] private bool ignoreWhileTalking = true;
        [Tooltip("Announce subtitle lines via AccessibleObject.Speak for WebGL screen readers.")]
        [SerializeField] private bool announceSubtitlesToScreenReader = true;

        [Header("Language Switching")]
        [Tooltip("If active line is currently showing when language changes, replay/update it immediately.")]
        [SerializeField] private bool updateOrReplayActiveLineOnLanguageChange = true;

        [Header("Options")]
        [SerializeField] private bool facePlayerWhenTalking = true;
        [SerializeField] private float bodyTurnSpeed = 4f;
        [SerializeField] private float wordsPerSecondFallback = 2.6f;

        [Header("Events")]
        public UnityEvent OnConversationStarted;
        public UnityEvent<string> OnLineDisplayed;
        public UnityEvent OnConversationEnded;

        private int currentIndex = -1;
        private bool conversationActive;
        private Transform subtitleOrbitTransform;
        private bool subtitleOrbitTracked;
        private XRSimpleInteractable xrInteractable;
#if ENABLE_INPUT_SYSTEM
        private InputAction xrTriggerAction;
#endif

        public bool IsTalking => uLipSyncBridge != null && uLipSyncBridge.IsTalking;

        private void Awake()
        {
            // Auto-locate character components when attached to a parent/manager GameObject.
            if (uLipSyncBridge == null)
                uLipSyncBridge = FindFirstObjectByType<BoZoULipSyncBridge>();

            if (outfitSystem == null)
            {
                if (uLipSyncBridge != null) outfitSystem = uLipSyncBridge.GetComponent<OutfitSystem>();
                else outfitSystem = GetComponent<OutfitSystem>() ?? FindFirstObjectByType<OutfitSystem>();
            }

            if (characterManager == null)
                characterManager = FindFirstObjectByType<SingleCharacterManager>();

            EnsureSubtitleCanvasIfNeeded(isEditModePreview: false);
            ResolveSubtitleOrbitTransform();

            if (subtitlePanel != null)
                subtitlePanel.SetActive(false);

            if (autoSetupCapsuleAndXRInteractable)
                SetupColliderAndXRInteractable();

#if ENABLE_INPUT_SYSTEM
            // Bind trigger directly alongside XRI selectEntered (often mapped to Grip in Starter Assets).
            xrTriggerAction = new InputAction("XRTriggerClick", InputActionType.Button);
            xrTriggerAction.AddBinding("<XRController>/{TriggerButton}");
            xrTriggerAction.AddBinding("<MetaAimHand>/indexPressed");
            xrTriggerAction.performed += OnXRTriggerPerformed;
#endif
        }

        private void OnEnable()
        {
            if (xrInteractable != null)
                xrInteractable.selectEntered.AddListener(OnXRSelectEntered);

            if (TranslationManager.Instance != null)
                TranslationManager.Instance.OnLanguageChanged += OnLanguageChanged;

#if ENABLE_INPUT_SYSTEM
            xrTriggerAction?.Enable();
#endif
        }

        private void OnDisable()
        {
            if (xrInteractable != null)
                xrInteractable.selectEntered.RemoveListener(OnXRSelectEntered);

            if (TranslationManager.Instance != null)
                TranslationManager.Instance.OnLanguageChanged -= OnLanguageChanged;

#if ENABLE_INPUT_SYSTEM
            xrTriggerAction?.Disable();
#endif
        }

        private void OnDestroy()
        {
#if ENABLE_INPUT_SYSTEM
            if (xrTriggerAction != null)
            {
                xrTriggerAction.performed -= OnXRTriggerPerformed;
                xrTriggerAction.Dispose();
                xrTriggerAction = null;
            }
#endif
        }

        private void Start()
        {
            if (loadDialogueFromCSV)
                LoadDialogueFromCSV();
        }

        /// <summary>
        /// Builds dialogue lines from TranslationManager CSV entries (using csvDialogueIDs or csvDialoguePrefix),
        /// pairing each ID with its localized CSV text and Resources AudioClip / BakedData named by ID.
        /// </summary>
        [ContextMenu("Load Dialogue Lines From CSV")]
        public void LoadDialogueFromCSV()
        {
            if (TranslationManager.Instance == null) return;

            List<string> ids = (csvDialogueIDs != null && csvDialogueIDs.Count > 0)
                ? csvDialogueIDs
                : TranslationManager.Instance.GetDialogueIDs(csvDialoguePrefix);

            if (ids == null || ids.Count == 0) return;

            lines = new List<DialogueLine>(ids.Count);
            foreach (string id in ids)
            {
                if (string.IsNullOrWhiteSpace(id)) continue;
                string cleanId = id.Trim();
                lines.Add(new DialogueLine
                {
                    translationID = cleanId,
                    text = TranslationManager.Instance.TryGetText(cleanId, out string t) ? t : cleanId,
                    duration = 0f,
                    animatorExpression = -1f
                });
            }
        }

        /// <summary>
        /// Immediately speaks a single dialogue line by its CSV / audio clip ID.
        /// </summary>
        public void PlayLineByID(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            string lang = TranslationManager.Instance != null ? TranslationManager.Instance.currentLanguage : "en";
            DialogueLine tempLine = new DialogueLine
            {
                translationID = id.Trim(),
                text = id.Trim(),
                duration = 0f,
                animatorExpression = -1f
            };
            PlayResolvedLine(tempLine, lang);
        }

        private void SetupColliderAndXRInteractable()
        {
            GameObject targetObj = outfitSystem != null ? outfitSystem.gameObject : gameObject;

            if (targetObj.layer != 0 && targetObj.layer != 5 && targetObj.layer != 31)
                Debug.LogWarning($"[CharacterDialogueController] '{targetObj.name}' is on layer {LayerMask.LayerToName(targetObj.layer)}. XRI NearFarInteractor's default RaycastMask only hits Default (0) and UI (5).", this);

            Collider existingCol = targetObj.GetComponent<CapsuleCollider>();
            if (existingCol == null)
                existingCol = targetObj.GetComponentInChildren<Collider>();

            if (existingCol == null)
            {
                CapsuleCollider cap = AutoAddedComponentTracker.AddComponentTracked<CapsuleCollider>(targetObj, nameof(CharacterDialogueController));
                cap.center = new Vector3(0f, 0.9f, 0f);
                cap.height = 1.8f;
                cap.radius = 0.32f;
                cap.isTrigger = false;
                existingCol = cap;
            }
            else if (existingCol is CapsuleCollider cap && cap.center == Vector3.zero && Mathf.Approximately(cap.height, 1f))
            {
                // Fix default Unity CapsuleCollider values that leave half of it underground.
                cap.center = new Vector3(0f, 0.9f, 0f);
                cap.height = 1.8f;
                cap.radius = Mathf.Max(cap.radius, 0.32f);
            }

            xrInteractable = targetObj.GetComponent<XRSimpleInteractable>();
            if (xrInteractable == null)
                xrInteractable = AutoAddedComponentTracker.AddComponentTracked<XRSimpleInteractable>(targetObj, nameof(CharacterDialogueController));

            if (!xrInteractable.colliders.Contains(existingCol))
            {
                xrInteractable.colliders.Add(existingCol);
                // Re-enable to force XRInteractionManager to register the newly added collider.
                xrInteractable.enabled = false;
                xrInteractable.enabled = true;
            }
        }

#if ENABLE_INPUT_SYSTEM
        private void OnXRTriggerPerformed(InputAction.CallbackContext _)
        {
            if (!clickCharacterToAdvance || xrInteractable == null) return;
            if (xrInteractable.isHovered)
                TriggerFromInteraction();
        }
#endif

        private void OnXRSelectEntered(SelectEnterEventArgs _)
        {
            if (!clickCharacterToAdvance) return;
            TriggerFromInteraction();
        }

        private void Update()
        {
            if (clickCharacterToAdvance)
                CheckPointerClickOnCharacter();

            if (facePlayerWhenTalking && IsTalking && outfitSystem != null && Camera.main != null)
            {
                Vector3 toPlayer = Camera.main.transform.position - outfitSystem.transform.position;
                toPlayer.y = 0f;
                if (toPlayer.sqrMagnitude > 0.01f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(toPlayer.normalized, Vector3.up);
                    outfitSystem.transform.rotation = Quaternion.Slerp(
                        outfitSystem.transform.rotation,
                        targetRot,
                        Time.deltaTime * bodyTurnSpeed
                    );
                }
            }
        }

        private void LateUpdate()
        {
            if (rotateSubtitleAroundCharacter)
                UpdateSubtitleOrbitAroundCharacter(instant: subtitleOrbitSpeed <= 0f);
        }

        private void CheckPointerClickOnCharacter()
        {
            if (outfitSystem == null || Camera.main == null) return;
            if (blockClickWhileCustomizing && characterManager != null && characterManager.IsCustomizing) return;
            if (ignoreWhileTalking && IsTalking) return;

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame) return;
            Vector2 screenPos = Mouse.current.position.ReadValue();
#else
            if (!Input.GetMouseButtonDown(0)) return;
            Vector2 screenPos = Input.mousePosition;
#endif
            Ray ray = Camera.main.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, 100f))
            {
                if (hit.collider.transform.IsChildOf(outfitSystem.transform))
                    TriggerFromInteraction();
            }
        }

        /// <summary>
        /// Invoked by AccessibilityTabManager when the player focuses the character via Tab and presses Enter/Spacebar.
        /// </summary>
        public void OnAccessibilityActivate() => TriggerFromInteraction();

        /// <summary>
        /// Switches the active language via TranslationManager (can be wired directly to UI Buttons/Dropdowns).
        /// </summary>
        public void SetCharacterLanguage(string languageCode)
        {
            if (TranslationManager.Instance != null)
            {
                TranslationManager.Instance.SwitchLanguage(languageCode);
            }
            else
            {
                OnLanguageChanged(languageCode);
            }
        }

        private void OnLanguageChanged(string newLang)
        {
            if (!updateOrReplayActiveLineOnLanguageChange || !conversationActive) return;
            if (currentIndex < 0 || currentIndex >= lines.Count) return;

            // Stop previous language audio cleanly before replaying the current line in the new language.
            uLipSyncBridge?.Stop();
            PlayResolvedLine(lines[currentIndex], newLang);
        }

        public void TriggerFromInteraction()
        {
            if (blockClickWhileCustomizing && characterManager != null && characterManager.IsCustomizing)
                return;

            if (lines.Count == 0)
            {
                Debug.LogWarning("[CharacterDialogueController] No dialogue lines configured.", this);
                return;
            }

            if (uLipSyncBridge == null)
                Debug.LogWarning("[CharacterDialogueController] BoZoULipSyncBridge is not assigned.", this);

            NextLine();
        }

        public void StartConversation()
        {
            if (lines.Count == 0) return;
            if (ignoreWhileTalking && IsTalking) return;

            currentIndex = -1;
            conversationActive = true;

            if (subtitlePanel != null)
                subtitlePanel.SetActive(true);

            OnConversationStarted?.Invoke();
            NextLine();
        }

        public void NextLine()
        {
            if (ignoreWhileTalking && IsTalking) return;

            if (!conversationActive)
            {
                StartConversation();
                return;
            }

            currentIndex++;
            if (currentIndex >= lines.Count)
            {
                EndConversation();
                return;
            }

            string lang = TranslationManager.Instance != null ? TranslationManager.Instance.currentLanguage : "en";
            PlayResolvedLine(lines[currentIndex], lang);
        }

        private void PlayResolvedLine(DialogueLine line, string lang)
        {
            ResolveLocalizedLine(line, lang, autoResolveAudioAndTextByID, out string resolvedText, out BakedData resolvedBaked, out AudioClip resolvedClip);

            if (resolvedBaked != null)
                SayBaked(resolvedBaked, resolvedText, line.animatorExpression);
            else
                Say(resolvedText, resolvedClip, line.duration, line.animatorExpression);
        }

        private static void ResolveLocalizedLine(
            DialogueLine line,
            string lang,
            bool resolveById,
            out string resolvedText,
            out BakedData resolvedBaked,
            out AudioClip resolvedClip)
        {
            resolvedText = line.text;
            resolvedBaked = line.bakedLipSync;
            resolvedClip = line.voiceClip;

            // 1. Check explicit per-language variant overrides on this DialogueLine.
            bool matchedVariant = false;
            if (line.localizedVariants != null && !string.IsNullOrEmpty(lang))
            {
                for (int i = 0; i < line.localizedVariants.Count; i++)
                {
                    LocalizedSpeechVariant variant = line.localizedVariants[i];
                    if (string.Equals(variant.languageCode?.Trim(), lang.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        matchedVariant = true;
                        if (!string.IsNullOrEmpty(variant.text)) resolvedText = variant.text;
                        if (variant.bakedLipSync != null) resolvedBaked = variant.bakedLipSync;
                        if (variant.voiceClip != null) resolvedClip = variant.voiceClip;
                        break;
                    }
                }
            }

            // 2. Resolve subtitle text and ID-named BakedData / AudioClip from TranslationManager & Resources.
            if (resolveById && !string.IsNullOrEmpty(line.translationID))
            {
                string id = line.translationID.Trim();

                if (TranslationManager.Instance != null && TranslationManager.Instance.TryGetText(id, out string csvText))
                    resolvedText = csvText;

                if (!matchedVariant || (resolvedBaked == line.bakedLipSync && resolvedClip == line.voiceClip))
                {
                    BakedData bakedById = LoadLocalizedBakedDataByID(id, lang);
                    if (bakedById != null)
                    {
                        resolvedBaked = bakedById;
                    }
                    else if (TranslationManager.Instance != null)
                    {
                        AudioClip csvClip = TranslationManager.Instance.GetLocalizedAudioClip(id, lang);
                        if (csvClip != null)
                        {
                            resolvedClip = csvClip;
                            if (!matchedVariant) resolvedBaked = null;
                        }
                    }
                    else
                    {
                        AudioClip directClip = Resources.Load<AudioClip>($"Audio/{id}_{lang}")
                            ?? Resources.Load<AudioClip>($"Audio/{id}")
                            ?? Resources.Load<AudioClip>($"{id}_{lang}")
                            ?? Resources.Load<AudioClip>(id);
                        if (directClip != null)
                        {
                            resolvedClip = directClip;
                            if (!matchedVariant) resolvedBaked = null;
                        }
                    }
                }
            }
        }

        private static BakedData LoadLocalizedBakedDataByID(string id, string lang)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return Resources.Load<BakedData>($"BakedData/{id}_{lang}")
                ?? Resources.Load<BakedData>($"BakedData/{id}")
                ?? Resources.Load<BakedData>($"{id}_{lang}")
                ?? Resources.Load<BakedData>(id);
        }

        /// <summary>
        /// Plays a pre-baked uLipSync BakedData clip with optional subtitle and Animator Expression.
        /// </summary>
        public void SayBaked(BakedData bakedData, string text = "", float expressionValue = -1f)
        {
            if (bakedData == null) return;

            PrepareSubtitleAndExpression(text, expressionValue);

            if (uLipSyncBridge != null)
                uLipSyncBridge.Play(bakedData);

            OnLineDisplayed?.Invoke(text);
        }

        /// <summary>
        /// Speaks an arbitrary line programmatically (fallback when no BakedData asset is used).
        /// </summary>
        public void Say(string text, AudioClip clip = null, float durationOverride = 0f, float expressionValue = -1f)
        {
            PrepareSubtitleAndExpression(text, expressionValue);

            if (uLipSyncBridge != null && clip != null)
            {
                uLipSyncBridge.PlayClipFallback(clip);
            }

            OnLineDisplayed?.Invoke(text);
        }

        private void PrepareSubtitleAndExpression(string text, float expressionValue)
        {
            EnsureSubtitleCanvasIfNeeded(isEditModePreview: false);
            ResolveSubtitleOrbitTransform();

            bool hasText = !string.IsNullOrEmpty(text);
            if (subtitlePanel != null)
            {
                bool wasInactive = !subtitlePanel.activeSelf;
                subtitlePanel.SetActive(hasText);
                if (hasText && wasInactive && rotateSubtitleAroundCharacter)
                    UpdateSubtitleOrbitAroundCharacter(instant: true);
            }

            if (subtitleText != null)
                subtitleText.text = text;

            if (announceSubtitlesToScreenReader && hasText)
                AccessibleObject.Speak(text);

            if (outfitSystem != null && outfitSystem.animator != null && expressionValue >= 0f)
            {
                foreach (var param in outfitSystem.animator.parameters)
                {
                    if (param.name == "Expression")
                    {
                        outfitSystem.animator.SetFloat("Expression", expressionValue);
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Creates an editable World Space Subtitle Canvas in the scene when none is assigned.
        /// </summary>
        [ContextMenu("Build Editable Subtitle Canvas in Scene")]
        public void BuildEditableSubtitleCanvasInScene()
        {
            EnsureSubtitleCanvasIfNeeded(isEditModePreview: true);
            ResolveSubtitleOrbitTransform();
            UpdateSubtitleOrbitAroundCharacter(instant: true);
        }

        private void EnsureSubtitleCanvasIfNeeded(bool isEditModePreview)
        {
            if (!isEditModePreview && (!autoCreateSubtitleCanvasIfEmpty || (subtitlePanel != null && subtitleText != null)))
                return;

            if (subtitlePanel != null && subtitleText != null && !isEditModePreview)
                return;

            if (subtitlePanel != null && isEditModePreview)
            {
                Canvas existingRoot = subtitlePanel.GetComponentInParent<Canvas>()?.rootCanvas;
                if (existingRoot != null && existingRoot.gameObject.name == "CharacterSubtitle_Canvas")
                {
                    if (Application.isPlaying) Destroy(existingRoot.gameObject);
                    else DestroyImmediate(existingRoot.gameObject);
                    subtitlePanel = null;
                    subtitleText = null;
                }
            }

            if (subtitlePanel == null || subtitleText == null)
            {
                GameObject canvasObj = Application.isPlaying
                    ? AutoAddedComponentTracker.CreateGameObjectTracked(
                        "CharacterSubtitle_Canvas",
                        nameof(CharacterDialogueController),
                        typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler))
                    : new GameObject(
                        "CharacterSubtitle_Canvas",
                        typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));

#if UNITY_EDITOR
                if (!Application.isPlaying)
                    UnityEditor.Undo.RegisterCreatedObjectUndo(canvasObj, "Create CharacterSubtitle_Canvas");
#endif

                Canvas subCanvas = canvasObj.GetComponent<Canvas>();
                subCanvas.renderMode = RenderMode.WorldSpace;
                subCanvas.worldCamera = Camera.main;

                RectTransform canvasRect = canvasObj.GetComponent<RectTransform>();
                canvasRect.sizeDelta = subtitleCanvasSize;
                canvasRect.localScale = Vector3.one * subtitleCanvasWorldScale;

                GameObject panelObj = new GameObject("SubtitlePanel", typeof(RectTransform), typeof(Image));
                panelObj.transform.SetParent(canvasObj.transform, false);
                RectTransform panelRect = panelObj.GetComponent<RectTransform>();
                panelRect.anchorMin = Vector2.zero;
                panelRect.anchorMax = Vector2.one;
                panelRect.offsetMin = Vector2.zero;
                panelRect.offsetMax = Vector2.zero;
                Image bg = panelObj.GetComponent<Image>();
                bg.color = new Color(0.06f, 0.08f, 0.12f, 0.88f);
                bg.raycastTarget = false;

                GameObject textObj = new GameObject("SubtitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
                textObj.transform.SetParent(panelObj.transform, false);
                RectTransform textRect = textObj.GetComponent<RectTransform>();
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.offsetMin = new Vector2(18f, 12f);
                textRect.offsetMax = new Vector2(-18f, -12f);

                TextMeshProUGUI tmp = textObj.GetComponent<TextMeshProUGUI>();
                tmp.text = isEditModePreview ? "Subtitle Preview Text" : string.Empty;
                tmp.enableAutoSizing = true;
                tmp.fontSizeMin = 16f;
                tmp.fontSizeMax = 34f;
                tmp.fontStyle = FontStyles.Bold;
                tmp.color = Color.white;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.raycastTarget = false;

                subtitlePanel = panelObj;
                subtitleText = tmp;
                subtitleOrbitTransform = canvasObj.transform;
                subtitleOrbitTracked = true;

#if UNITY_EDITOR
                if (!Application.isPlaying)
                    UnityEditor.EditorUtility.SetDirty(this);
#endif
            }

            ApplySubtitleTheme();
        }

        [ContextMenu("Apply Subtitle Theme Now")]
        public void ApplySubtitleTheme(UIThemeSettings overrideSettings = null)
        {
            if (overrideSettings != null)
                uiTheme = overrideSettings;

            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);
            if (theme == null) return;

            Color subBg = theme.GetSubtitleBackground();
            if (subtitlePanel != null)
            {
                Image bg = subtitlePanel.GetComponent<Image>();
                if (bg != null)
                    bg.color = subBg;

                Canvas subCanvas = subtitlePanel.GetComponentInParent<Canvas>()?.rootCanvas;
                if (overrideSubtitleSizeFromTheme && subCanvas != null && subCanvas.transform is RectTransform canvasRect)
                {
                    canvasRect.sizeDelta = theme.subtitleCanvasSize;
                    canvasRect.localScale = Vector3.one * theme.subtitleCanvasWorldScale;
                }
            }

            if (subtitleText != null)
            {
                theme.ApplyTextStyle(
                    subtitleText,
                    theme.subtitleFontMax,
                    theme.headingFontStyle,
                    subBg,
                    theme.subtitleTextColor,
                    configureAutoSizing: true,
                    autoSizeMin: theme.subtitleFontMin);
            }
        }

        private void ResolveSubtitleOrbitTransform()
        {
            if (subtitleOrbitTracked && subtitleOrbitTransform != null)
                return;

            if (subtitlePanel == null)
            {
                subtitleOrbitTransform = null;
                subtitleOrbitTracked = false;
                return;
            }

            Canvas rootCanvas = subtitlePanel.GetComponentInParent<Canvas>()?.rootCanvas;
            if (rootCanvas != null)
            {
                if (rootCanvas.renderMode != RenderMode.WorldSpace)
                {
                    // Do not orbit a screen-space HUD Canvas in 3D world space.
                    subtitleOrbitTransform = null;
                    subtitleOrbitTracked = true;
                    return;
                }

                subtitleOrbitTransform = rootCanvas.transform;
                if (disableExternalBillboardOnSubtitle)
                {
                    CanvasBillboardToMainCamera externalBillboard = rootCanvas.GetComponent<CanvasBillboardToMainCamera>();
                    if (externalBillboard != null)
                        externalBillboard.enabled = false;
                }
            }
            else
            {
                subtitleOrbitTransform = subtitlePanel.transform;
            }

            subtitleOrbitTracked = true;
        }

        private void UpdateSubtitleOrbitAroundCharacter(bool instant)
        {
            if (subtitleOrbitTransform == null)
            {
                ResolveSubtitleOrbitTransform();
                if (subtitleOrbitTransform == null) return;
            }

            Transform charAnchor = outfitSystem != null ? outfitSystem.transform : transform;
            Camera cam = Camera.main;
            if (charAnchor == null || cam == null) return;

            Vector3 charPos = charAnchor.position;
            Vector3 toPlayer = cam.transform.position - charPos;
            Vector3 horizontalDir = new Vector3(toPlayer.x, 0f, toPlayer.z);
            if (horizontalDir.sqrMagnitude < 0.0001f)
            {
                horizontalDir = new Vector3(charAnchor.forward.x, 0f, charAnchor.forward.z);
                if (horizontalDir.sqrMagnitude < 0.0001f)
                    horizontalDir = Vector3.forward;
            }

            Vector3 fwdTowardPlayer = horizontalDir.normalized;
            Vector3 rightFromPlayerView = Vector3.Cross(fwdTowardPlayer, Vector3.up).normalized;

            Vector3 desiredPos = charPos
                + (rightFromPlayerView * subtitleOrbitOffset.x)
                + (Vector3.up * subtitleOrbitOffset.y)
                + (fwdTowardPlayer * subtitleOrbitOffset.z);

            Vector3 rotDir = -fwdTowardPlayer;
            if (!subtitleUprightOnly)
            {
                Vector3 fullToPlayer = cam.transform.position - desiredPos;
                if (fullToPlayer.sqrMagnitude > 0.0001f)
                    rotDir = -fullToPlayer.normalized;
            }

            Quaternion desiredRot = Quaternion.LookRotation(rotDir, Vector3.up);

            if (instant || subtitleOrbitSpeed <= 0f || !Application.isPlaying)
            {
                subtitleOrbitTransform.SetPositionAndRotation(desiredPos, desiredRot);
            }
            else
            {
                float t = 1f - Mathf.Exp(-subtitleOrbitSpeed * Time.unscaledDeltaTime);
                subtitleOrbitTransform.position = Vector3.Lerp(subtitleOrbitTransform.position, desiredPos, t);
                subtitleOrbitTransform.rotation = Quaternion.Slerp(subtitleOrbitTransform.rotation, desiredRot, t);
            }
        }

        public void EndConversation()
        {
            conversationActive = false;
            currentIndex = -1;

            if (uLipSyncBridge != null)
                uLipSyncBridge.Stop();

            if (subtitlePanel != null)
                subtitlePanel.SetActive(false);

            OnConversationEnded?.Invoke();
        }

        private float EstimateDuration(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 1.5f;
            int wordCount = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            return Mathf.Max(1.5f, wordCount / Mathf.Max(0.5f, wordsPerSecondFallback));
        }
    }
}
