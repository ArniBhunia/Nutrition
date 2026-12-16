using System;
using System.Collections;
using System.Collections.Generic;
using Bozo.ModularCharacters;
using Heartland.Accessibility;
using Heartland.Core;
using Heartland.Localization;
using Heartland.Theming;
using TMPro;
using uLipSync;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.XR;

namespace Heartland.Dialogue
{
    using AccessibleObject = Heartland.Accessibility.AccessibleObject;
    using AccessibilityTabManager = Heartland.Accessibility.AccessibilityTabManager;
    using TranslationManager = Heartland.Localization.TranslationManager;
    using UIThemeSettings = Heartland.Theming.UIThemeSettings;
    /// <summary>
    /// Conversation driver using WorldPointerInteractable (shared mouse + XR + ADA click handler),
    /// BoZoULipSyncBridge, TranslationManager CSV localization, and orbiting World-Space subtitles.
    /// </summary>
    public class CharacterDialogueController : MonoBehaviour, IThemeableUI
    {
        [Serializable]
        public struct LocalizedSpeechVariant
        {
            public string languageCode;
            [TextArea(2, 4)] public string text;
            public BakedData bakedLipSync;
            public AudioClip voiceClip;
        }

        [Serializable]
        public struct DialogueLine
        {
            public string translationID;
            [TextArea(2, 4)] public string text;
            public BakedData bakedLipSync;
            public AudioClip voiceClip;
            public float duration;
            public float animatorExpression;
            public List<LocalizedSpeechVariant> localizedVariants;
        }

        [Header("Dependencies")]
        [SerializeField] private BoZoULipSyncBridge uLipSyncBridge;
        [SerializeField] private OutfitSystem outfitSystem;
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private GameObject subtitlePanel;

        [Header("World-Space Subtitle Creation & Character Orbit")]
        [SerializeField] private bool autoCreateSubtitleCanvasIfEmpty = true;
        [SerializeField] private Vector2 subtitleCanvasSize = new Vector2(640f, 160f);
        [SerializeField] private float subtitleCanvasWorldScale = 0.0014f;
        [SerializeField] private bool rotateSubtitleAroundCharacter = true;
        [SerializeField] private Vector3 subtitleOrbitOffset = new Vector3(0f, 2.05f, 0.35f);
        [SerializeField] private float subtitleOrbitSpeed = 10f;
        [SerializeField] private bool subtitleUprightOnly = true;

        [Header("Standardized Subtitle Theme")]
        [SerializeField] private UIThemeSettings uiTheme;
        [SerializeField] private bool overrideSubtitleSizeFromTheme = false;

        [Header("PC Screen-Space Subtitles")]
        [Tooltip("On non-VR PC, renders subtitles on a crisp bottom-center ScreenSpace-Overlay canvas instead of world space.")]
        [SerializeField] private bool useScreenSpaceSubtitlesOnPC = true;
        [SerializeField] private GameObject pcScreenSpaceSubtitlePanel;
        [SerializeField] private TMP_Text pcScreenSpaceSubtitleText;

        [Header("Continuous Auto-Advance")]
        [Tooltip("Automatically advances through all dialogue lines one after another.")]
        [SerializeField] private bool continuousPlayback = true;
        [Range(0f, 5f)]
        [Tooltip("Optional pause in seconds (0 to 5) between finished dialogue lines.")]
        [SerializeField] private float pauseBetweenLinesSeconds = 0.5f;

        [Header("Dialogue Lines")]
        [SerializeField] private List<DialogueLine> lines = new List<DialogueLine>
        {
            new DialogueLine { text = "Hey! Nice look—ready to get started?", duration = 3.0f, animatorExpression = 1f },
            new DialogueLine { text = "You can talk to me anytime in VR or on the web.", duration = 3.2f, animatorExpression = 0f }
        };

        [Header("CSV Dialogue Import")]
        [SerializeField] private bool loadDialogueFromCSV = false;
        [SerializeField] private string csvDialoguePrefix = "";
        [SerializeField] private List<string> csvDialogueIDs = new List<string>();
        [SerializeField] private bool autoResolveAudioAndTextByID = true;

        [Header("Interaction & Accessibility")]
        [SerializeField] private bool clickCharacterToAdvance = true;
        [Tooltip("If enabled, clicking/selecting the character during dialogue skips the remaining dialogue and immediately advances to the next step.")]
        [SerializeField] private bool clickCharacterToSkipDialogue = false;
        [SerializeField] private bool autoSetupCapsuleAndXRInteractable = true;
        [SerializeField] private bool ignoreWhileTalking = true;
        [SerializeField] private bool announceSubtitlesToScreenReader = true;
        [SerializeField] private bool updateOrReplayActiveLineOnLanguageChange = true;
        [SerializeField] private bool facePlayerWhenTalking = true;
        [SerializeField] private float bodyTurnSpeed = 4f;

        [Header("Events")]
        public UnityEvent OnConversationStarted;
        public UnityEvent<string> OnLineDisplayed;
        public UnityEvent OnConversationEnded;

        private int currentIndex = -1;
        private bool conversationActive;
        private Transform subtitleOrbitTransform;
        private bool subtitleOrbitTracked;
        private WorldPointerInteractable pointerInteractable;
        private Func<bool> interactionGuardOverride;
        private Coroutine sequenceCoroutine;
        private Action activeSequenceOnComplete;
        private float lastPlayedEstimatedDuration = 2.5f;

        public bool IsTalking => uLipSyncBridge != null && uLipSyncBridge.IsTalking;
        public bool IsSequencePlaying => sequenceCoroutine != null;

        public void SetInteractionGuard(Func<bool> guard) => interactionGuardOverride = guard;

        private void Awake()
        {
            if (uLipSyncBridge == null) uLipSyncBridge = FindFirstObjectByType<BoZoULipSyncBridge>();
            if (outfitSystem == null)
                outfitSystem = uLipSyncBridge != null ? uLipSyncBridge.GetComponent<OutfitSystem>() : (GetComponent<OutfitSystem>() ?? FindFirstObjectByType<OutfitSystem>());

            EnsureSubtitleCanvasIfNeeded(isEditModePreview: false);
            ResolveSubtitleOrbitTransform();

            if (subtitlePanel != null) subtitlePanel.SetActive(false);

            if (autoSetupCapsuleAndXRInteractable)
            {
                GameObject hitTarget = outfitSystem != null ? outfitSystem.gameObject : gameObject;
                pointerInteractable = hitTarget.GetComponent<WorldPointerInteractable>();
                if (pointerInteractable == null)
                    pointerInteractable = HeartlandComponentTracker.AddComponentTracked<WorldPointerInteractable>(hitTarget, nameof(CharacterDialogueController));
                pointerInteractable.Configure(
                    WorldPointerInteractable.AutoColliderKind.CapsuleCharacter,
                    100f,
                    ignoreOverUI: true,
                    hitRoot: hitTarget.transform,
                    activationGuard: () =>
                    {
                        if (interactionGuardOverride != null && !interactionGuardOverride()) return false;
                        if (clickCharacterToSkipDialogue && (IsSequencePlaying || IsTalking || conversationActive)) return true;
                        return clickCharacterToAdvance && (!ignoreWhileTalking || !IsTalking);
                    });
            }
        }

        private void OnEnable()
        {
            if (pointerInteractable != null) pointerInteractable.Activated += TriggerFromInteraction;
            if (TranslationManager.Instance != null) TranslationManager.Instance.OnLanguageChanged += OnLanguageChanged;
        }

        private void OnDisable()
        {
            if (pointerInteractable != null) pointerInteractable.Activated -= TriggerFromInteraction;
            if (TranslationManager.Instance != null) TranslationManager.Instance.OnLanguageChanged -= OnLanguageChanged;
        }

        private void Start()
        {
            if (loadDialogueFromCSV) LoadDialogueFromCSV();
        }

        private void Update()
        {
            if (facePlayerWhenTalking && IsTalking && outfitSystem != null && Camera.main != null)
            {
                Vector3 toPlayer = Camera.main.transform.position - outfitSystem.transform.position;
                toPlayer.y = 0f;
                if (toPlayer.sqrMagnitude > 0.01f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(toPlayer.normalized, Vector3.up);
                    outfitSystem.transform.rotation = Quaternion.Slerp(outfitSystem.transform.rotation, targetRot, Time.deltaTime * bodyTurnSpeed);
                }
            }
        }

        private void LateUpdate()
        {
            if (rotateSubtitleAroundCharacter)
                UpdateSubtitleOrbitAroundCharacter(instant: subtitleOrbitSpeed <= 0f);
        }

        public void OnAccessibilityActivate() => TriggerFromInteraction();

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
                    animatorExpression = -1f
                });
            }
        }

        public void PlayLineByID(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            string lang = TranslationManager.Instance != null ? TranslationManager.Instance.currentLanguage : "en";
            PlayResolvedLine(new DialogueLine { translationID = id.Trim(), text = id.Trim(), animatorExpression = -1f }, lang);
        }

        public void PlayDialogueLine(DialogueLine customLine)
        {
            StopSequenceCoroutine(invokeComplete: false);
            uLipSyncBridge?.Stop();
            ShowActiveSubtitleRoot(true);
            string lang = TranslationManager.Instance != null ? TranslationManager.Instance.currentLanguage : "en";
            PlayResolvedLine(customLine, lang);
        }

        /// <summary>
        /// Continuously plays through a list of dialogue lines with pauseBetweenLinesSeconds (0..5s)
        /// between lines, then invokes onSequenceComplete.
        /// </summary>
        public void PlayDialogueSequence(IReadOnlyList<DialogueLine> sequence, Action onSequenceComplete = null)
        {
            StopSequenceCoroutine(invokeComplete: false);

            if (sequence == null || sequence.Count == 0)
            {
                onSequenceComplete?.Invoke();
                return;
            }

            conversationActive = true;
            currentIndex = 0;
            activeSequenceOnComplete = onSequenceComplete;
            OnConversationStarted?.Invoke();
            sequenceCoroutine = StartCoroutine(PlaySequenceRoutine(sequence, onSequenceComplete));
        }

        private IEnumerator PlaySequenceRoutine(IReadOnlyList<DialogueLine> sequence, Action onSequenceComplete)
        {
            string lang = TranslationManager.Instance != null ? TranslationManager.Instance.currentLanguage : "en";

            for (int i = 0; i < sequence.Count; i++)
            {
                currentIndex = i;
                PlayResolvedLine(sequence[i], lang);

                float fallbackDuration = Mathf.Max(0.4f, lastPlayedEstimatedDuration);
                float elapsed = 0f;

                // Give uLipSyncBridge one frame to begin playback if clip/bakedData was triggered.
                yield return null;
                elapsed += Time.unscaledDeltaTime;

                if (uLipSyncBridge != null && uLipSyncBridge.IsTalking)
                {
                    while (uLipSyncBridge != null && uLipSyncBridge.IsTalking)
                        yield return null;
                }
                else
                {
                    while (elapsed < fallbackDuration)
                    {
                        elapsed += Time.unscaledDeltaTime;
                        yield return null;
                    }
                }

                if (i < sequence.Count - 1 && pauseBetweenLinesSeconds > 0f)
                    yield return new WaitForSeconds(pauseBetweenLinesSeconds);
            }

            sequenceCoroutine = null;
            activeSequenceOnComplete = null;
            EndConversation();
            onSequenceComplete?.Invoke();
        }

        private void StopSequenceCoroutine(bool invokeComplete)
        {
            if (sequenceCoroutine != null)
            {
                StopCoroutine(sequenceCoroutine);
                sequenceCoroutine = null;
            }

            Action pending = activeSequenceOnComplete;
            activeSequenceOnComplete = null;
            if (invokeComplete) pending?.Invoke();
        }

        public void SetCharacterLanguage(string languageCode)
        {
            if (TranslationManager.Instance != null)
                TranslationManager.Instance.SwitchLanguage(languageCode);
            else
                OnLanguageChanged(languageCode);
        }

        private void OnLanguageChanged(string newLang)
        {
            if (!updateOrReplayActiveLineOnLanguageChange || !conversationActive) return;
            if (currentIndex < 0 || currentIndex >= lines.Count) return;

            uLipSyncBridge?.Stop();
            PlayResolvedLine(lines[currentIndex], newLang);
        }

        public void SkipActiveDialogue()
        {
            Action pending = activeSequenceOnComplete;
            activeSequenceOnComplete = null;
            EndConversation();
            pending?.Invoke();
        }

        public void TriggerFromInteraction()
        {
            if (clickCharacterToSkipDialogue && (IsSequencePlaying || IsTalking || conversationActive))
            {
                SkipActiveDialogue();
                return;
            }

            if (lines.Count == 0) return;
            NextLine();
        }

        public void StartConversation()
        {
            if (lines.Count == 0 || (ignoreWhileTalking && IsTalking)) return;
            if (continuousPlayback)
            {
                PlayDialogueSequence(lines, null);
                return;
            }

            currentIndex = -1;
            conversationActive = true;
            ShowActiveSubtitleRoot(true);
            OnConversationStarted?.Invoke();
            NextLine();
        }

        public void NextLine()
        {
            if (IsSequencePlaying) return;
            if (ignoreWhileTalking && IsTalking) return;
            if (!conversationActive) { StartConversation(); return; }

            currentIndex++;
            if (currentIndex >= lines.Count) { EndConversation(); return; }

            string lang = TranslationManager.Instance != null ? TranslationManager.Instance.currentLanguage : "en";
            PlayResolvedLine(lines[currentIndex], lang);
        }

        private void PlayResolvedLine(DialogueLine line, string lang)
        {
            ResolveLocalizedLine(line, lang, autoResolveAudioAndTextByID, out string text, out BakedData baked, out AudioClip clip);

            if (clip != null)
                lastPlayedEstimatedDuration = Mathf.Max(0.4f, clip.length);
            else if (baked != null && baked.duration > 0f)
                lastPlayedEstimatedDuration = baked.duration;
            else if (line.duration > 0f)
                lastPlayedEstimatedDuration = line.duration;
            else
                lastPlayedEstimatedDuration = Mathf.Clamp((text != null ? text.Length : 20) * 0.055f, 1.5f, 6.0f);

            if (baked != null) SayBaked(baked, text, line.animatorExpression);
            else Say(text, clip, line.animatorExpression);
        }

        private static void ResolveLocalizedLine(
            DialogueLine line, string lang, bool resolveById,
            out string resolvedText, out BakedData resolvedBaked, out AudioClip resolvedClip)
        {
            resolvedText = line.text;
            resolvedBaked = line.bakedLipSync;
            resolvedClip = line.voiceClip;

            bool matchedVariant = false;
            if (line.localizedVariants != null && !string.IsNullOrEmpty(lang))
            {
                for (int i = 0; i < line.localizedVariants.Count; i++)
                {
                    var v = line.localizedVariants[i];
                    if (string.Equals(v.languageCode?.Trim(), lang.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        matchedVariant = true;
                        if (!string.IsNullOrEmpty(v.text)) resolvedText = v.text;
                        if (v.bakedLipSync != null) resolvedBaked = v.bakedLipSync;
                        if (v.voiceClip != null) resolvedClip = v.voiceClip;
                        break;
                    }
                }
            }

            if (resolveById && !string.IsNullOrEmpty(line.translationID))
            {
                string id = line.translationID.Trim();
                if (TranslationManager.Instance != null && TranslationManager.Instance.TryGetText(id, out string csvText))
                    resolvedText = csvText;

                if (!matchedVariant || (resolvedBaked == line.bakedLipSync && resolvedClip == line.voiceClip))
                {
                    BakedData bakedById = Resources.Load<BakedData>($"BakedData/{id}_{lang}")
                        ?? Resources.Load<BakedData>($"BakedData/{id}")
                        ?? Resources.Load<BakedData>($"{id}_{lang}")
                        ?? Resources.Load<BakedData>(id);
                    if (bakedById != null)
                    {
                        resolvedBaked = bakedById;
                    }
                    else if (TranslationManager.Instance != null)
                    {
                        AudioClip csvClip = TranslationManager.Instance.GetLocalizedAudioClip(id, lang);
                        if (csvClip != null) { resolvedClip = csvClip; if (!matchedVariant) resolvedBaked = null; }
                    }
                }
            }
        }

        public void SayBaked(BakedData bakedData, string text = "", float expressionValue = -1f)
        {
            if (bakedData == null) return;
            PrepareSubtitleAndExpression(text, expressionValue);
            uLipSyncBridge?.Play(bakedData);
            OnLineDisplayed?.Invoke(text);
        }

        public void Say(string text, AudioClip clip = null, float expressionValue = -1f)
        {
            PrepareSubtitleAndExpression(text, expressionValue);
            if (uLipSyncBridge != null && clip != null) uLipSyncBridge.PlayClipFallback(clip);
            OnLineDisplayed?.Invoke(text);
        }

        private void PrepareSubtitleAndExpression(string text, float expressionValue)
        {
            bool usePCScreenSpace = Application.isPlaying && useScreenSpaceSubtitlesOnPC && !XRSettings.isDeviceActive;
            if (usePCScreenSpace)
                EnsurePCScreenSpaceSubtitleCanvas();
            else
            {
                EnsureSubtitleCanvasIfNeeded(isEditModePreview: false);
                ResolveSubtitleOrbitTransform();
            }

            bool hasText = !string.IsNullOrEmpty(text);

            if (usePCScreenSpace)
            {
                if (subtitlePanel != null) subtitlePanel.SetActive(false);
                if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(hasText);
                if (pcScreenSpaceSubtitleText != null) pcScreenSpaceSubtitleText.text = text;
            }
            else
            {
                if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(false);
                if (subtitlePanel != null)
                {
                    bool wasInactive = !subtitlePanel.activeSelf;
                    subtitlePanel.SetActive(hasText);
                    if (hasText && wasInactive && rotateSubtitleAroundCharacter)
                        UpdateSubtitleOrbitAroundCharacter(instant: true);
                }
                if (subtitleText != null) subtitleText.text = text;
            }

            if (announceSubtitlesToScreenReader && hasText) AccessibleObject.Speak(text);

            if (outfitSystem != null && outfitSystem.animator != null && expressionValue >= 0f)
            {
                foreach (var p in outfitSystem.animator.parameters)
                {
                    if (p.name == "Expression") { outfitSystem.animator.SetFloat("Expression", expressionValue); break; }
                }
            }
        }

        private void ShowActiveSubtitleRoot(bool visible)
        {
            bool usePCScreenSpace = Application.isPlaying && useScreenSpaceSubtitlesOnPC && !XRSettings.isDeviceActive;
            if (usePCScreenSpace)
            {
                EnsurePCScreenSpaceSubtitleCanvas();
                if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(visible);
                if (subtitlePanel != null) subtitlePanel.SetActive(false);
            }
            else
            {
                if (subtitlePanel != null) subtitlePanel.SetActive(visible);
                if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(false);
            }
        }

        private void EnsurePCScreenSpaceSubtitleCanvas()
        {
            if (pcScreenSpaceSubtitlePanel != null && pcScreenSpaceSubtitleText != null) return;

            GameObject canvasObj = HeartlandComponentTracker.CreateGameObjectTracked(
                "HeartlandPCSubtitle_Canvas", nameof(CharacterDialogueController),
                typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            Canvas c = canvasObj.GetComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 120;

            CanvasScaler scaler = canvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            GameObject panelObj = new GameObject("PCSubtitlePanel", typeof(RectTransform), typeof(Image));
            panelObj.transform.SetParent(canvasObj.transform, false);
            RectTransform pr = panelObj.GetComponent<RectTransform>();
            pr.anchorMin = new Vector2(0.18f, 0.04f);
            pr.anchorMax = new Vector2(0.82f, 0.16f);
            pr.offsetMin = Vector2.zero;
            pr.offsetMax = Vector2.zero;
            panelObj.GetComponent<Image>().raycastTarget = false;

            GameObject textObj = new GameObject("PCSubtitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
            textObj.transform.SetParent(panelObj.transform, false);
            RectTransform tr = textObj.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(24f, 12f); tr.offsetMax = new Vector2(-24f, -12f);

            TextMeshProUGUI tmp = textObj.GetComponent<TextMeshProUGUI>();
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableAutoSizing = true;
            tmp.raycastTarget = false;

            pcScreenSpaceSubtitlePanel = panelObj;
            pcScreenSpaceSubtitleText = tmp;
            ApplyTheme(UIThemeSettings.Resolve(uiTheme));
        }

        [ContextMenu("Build Editable Subtitle Canvas in Scene")]
        public void BuildEditableSubtitleCanvasInScene()
        {
            EnsureSubtitleCanvasIfNeeded(isEditModePreview: true);
            ResolveSubtitleOrbitTransform();
            UpdateSubtitleOrbitAroundCharacter(instant: true);
        }

        private void EnsureSubtitleCanvasIfNeeded(bool isEditModePreview)
        {
            if (!isEditModePreview && (!autoCreateSubtitleCanvasIfEmpty || (subtitlePanel != null && subtitleText != null))) return;
            if (subtitlePanel != null && subtitleText != null && !isEditModePreview) return;

            if (subtitlePanel != null && isEditModePreview)
            {
                Canvas existingRoot = subtitlePanel.GetComponentInParent<Canvas>()?.rootCanvas;
                if (existingRoot != null && existingRoot.gameObject.name == "HeartlandSubtitle_Canvas")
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
                    ? HeartlandComponentTracker.CreateGameObjectTracked("HeartlandSubtitle_Canvas", nameof(CharacterDialogueController), typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler))
                    : new GameObject("HeartlandSubtitle_Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));

#if UNITY_EDITOR
                if (!Application.isPlaying) UnityEditor.Undo.RegisterCreatedObjectUndo(canvasObj, "Create HeartlandSubtitle_Canvas");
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
                panelRect.anchorMin = Vector2.zero; panelRect.anchorMax = Vector2.one;
                panelRect.offsetMin = Vector2.zero; panelRect.offsetMax = Vector2.zero;
                panelObj.GetComponent<Image>().raycastTarget = false;

                GameObject textObj = new GameObject("SubtitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
                textObj.transform.SetParent(panelObj.transform, false);
                RectTransform textRect = textObj.GetComponent<RectTransform>();
                textRect.anchorMin = Vector2.zero; textRect.anchorMax = Vector2.one;
                textRect.offsetMin = new Vector2(20f, 14f); textRect.offsetMax = new Vector2(-20f, -14f);

                TextMeshProUGUI tmp = textObj.GetComponent<TextMeshProUGUI>();
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.enableAutoSizing = true;
                tmp.raycastTarget = false;

                subtitlePanel = panelObj;
                subtitleText = tmp;
                subtitleOrbitTransform = canvasObj.transform;
                subtitleOrbitTracked = true;

#if UNITY_EDITOR
                if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(this);
#endif
            }

            ApplyTheme(UIThemeSettings.Resolve(uiTheme));
        }

        [ContextMenu("Apply Subtitle Theme Now")]
        public void ApplySubtitleThemeMenu() => ApplyTheme(null);

        public void ApplyTheme(UIThemeSettings overrideSettings)
        {
            if (overrideSettings != null) uiTheme = overrideSettings;
            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);
            if (theme == null) return;

            Color subBg = theme.GetSubtitleBackground();
            if (subtitlePanel != null)
            {
                if (subtitlePanel.GetComponent<Image>() is Image bg) bg.color = subBg;
                Canvas subCanvas = subtitlePanel.GetComponentInParent<Canvas>()?.rootCanvas;
                if (overrideSubtitleSizeFromTheme && subCanvas != null && subCanvas.transform is RectTransform canvasRect)
                {
                    canvasRect.sizeDelta = theme.subtitleCanvasSize;
                    canvasRect.localScale = Vector3.one * theme.subtitleCanvasWorldScale;
                }
            }

            if (subtitleText != null)
                theme.ApplyTextStyle(subtitleText, theme.subtitleFontMax, theme.headingFontStyle, subBg, theme.subtitleTextColor, true, theme.subtitleFontMin);

            if (pcScreenSpaceSubtitlePanel != null && pcScreenSpaceSubtitlePanel.GetComponent<Image>() is Image pcBg)
                pcBg.color = subBg;
            if (pcScreenSpaceSubtitleText != null)
                theme.ApplyTextStyle(pcScreenSpaceSubtitleText, theme.subtitleFontMax, theme.headingFontStyle, subBg, theme.subtitleTextColor, true, theme.subtitleFontMin);
        }

        private void ResolveSubtitleOrbitTransform()
        {
            if (subtitleOrbitTracked && subtitleOrbitTransform != null) return;
            if (subtitlePanel == null) { subtitleOrbitTransform = null; subtitleOrbitTracked = false; return; }

            Canvas rootCanvas = subtitlePanel.GetComponentInParent<Canvas>()?.rootCanvas;
            if (rootCanvas != null)
            {
                if (rootCanvas.renderMode != RenderMode.WorldSpace)
                {
                    subtitleOrbitTransform = null;
                    subtitleOrbitTracked = true;
                    return;
                }
                subtitleOrbitTransform = rootCanvas.transform;
            }
            else
            {
                subtitleOrbitTransform = subtitlePanel.transform;
            }
            subtitleOrbitTracked = true;
        }

        private void UpdateSubtitleOrbitAroundCharacter(bool instant)
        {
            if (subtitleOrbitTransform == null) { ResolveSubtitleOrbitTransform(); if (subtitleOrbitTransform == null) return; }
            Transform charAnchor = outfitSystem != null ? outfitSystem.transform : transform;
            Camera cam = Camera.main;
            if (charAnchor == null || cam == null) return;

            Vector3 toPlayer = cam.transform.position - charAnchor.position;
            Vector3 horizontalDir = new Vector3(toPlayer.x, 0f, toPlayer.z);
            if (horizontalDir.sqrMagnitude < 0.0001f)
            {
                horizontalDir = new Vector3(charAnchor.forward.x, 0f, charAnchor.forward.z);
                if (horizontalDir.sqrMagnitude < 0.0001f) horizontalDir = Vector3.forward;
            }

            Vector3 fwdTowardPlayer = horizontalDir.normalized;
            Vector3 rightFromPlayerView = Vector3.Cross(fwdTowardPlayer, Vector3.up).normalized;

            Vector3 desiredPos = charAnchor.position + (rightFromPlayerView * subtitleOrbitOffset.x) + (Vector3.up * subtitleOrbitOffset.y) + (fwdTowardPlayer * subtitleOrbitOffset.z);
            Vector3 rotDir = -fwdTowardPlayer;
            if (!subtitleUprightOnly)
            {
                Vector3 fullToPlayer = cam.transform.position - desiredPos;
                if (fullToPlayer.sqrMagnitude > 0.0001f) rotDir = -fullToPlayer.normalized;
            }

            Quaternion desiredRot = Quaternion.LookRotation(rotDir, Vector3.up);
            if (instant || subtitleOrbitSpeed <= 0f || !Application.isPlaying)
                subtitleOrbitTransform.SetPositionAndRotation(desiredPos, desiredRot);
            else
            {
                float t = 1f - Mathf.Exp(-subtitleOrbitSpeed * Time.unscaledDeltaTime);
                subtitleOrbitTransform.position = Vector3.Lerp(subtitleOrbitTransform.position, desiredPos, t);
                subtitleOrbitTransform.rotation = Quaternion.Slerp(subtitleOrbitTransform.rotation, desiredRot, t);
            }
        }

        public void EndConversation()
        {
            StopSequenceCoroutine(invokeComplete: false);
            conversationActive = false;
            currentIndex = -1;
            uLipSyncBridge?.Stop();
            if (subtitlePanel != null) subtitlePanel.SetActive(false);
            if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(false);
            OnConversationEnded?.Invoke();
        }
    }
}
