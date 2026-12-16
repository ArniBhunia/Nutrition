using System.Runtime.InteropServices;
using Heartland.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Heartland.Accessibility
{
    /// <summary>
    /// Attaches ADA metadata (name, role, interaction hint, and optional localized audio)
    /// to any UI control or 3D interactable, announcing focus and broadcasts via WebGL ARIA.
    /// </summary>
    public class AccessibleObject : MonoBehaviour
    {
        [Tooltip("The exact ID in your CSV (e.g. 'Door1a' or a button ID). Leave empty to auto-infer from UI text/name.")]
        public string targetID;
        public bool isMediaObject = false;

        [Header("Fallback Metadata (Used When CSV / TargetID Is Missing)")]
        [SerializeField] private string fallbackName;
        [SerializeField] private string fallbackRole;

        public string accessibleName { get; set; }
        public string accessibleRole { get; set; }
        public string mediaAltText { get; set; }

        public string accessibleFunction = "Press Enter or Spacebar to activate.";
        public GameObject panelToMonitor;

        [Header("Keyboard / Screen Reader Activation")]
        public UnityEvent onActivate;

#if UNITY_WEBGL
        [DllImport("__Internal")]
        private static extern void AnnounceToScreenReaderJS(string text);
#endif

        public bool IsFocused { get; private set; }
        private bool wasPanelActive;

        private void Awake()
        {
            InferMetadataIfMissing();
        }

        private void OnEnable()
        {
            if (TranslationManager.Instance != null)
                TranslationManager.Instance.OnLanguageChanged += HandleLanguageChanged;

            if (panelToMonitor != null && panelToMonitor != gameObject)
                wasPanelActive = panelToMonitor.activeInHierarchy;

            RefreshAccessibility();
        }

        private void OnDisable()
        {
            if (TranslationManager.Instance != null)
                TranslationManager.Instance.OnLanguageChanged -= HandleLanguageChanged;
        }

        private void HandleLanguageChanged(string _) => RefreshAccessibility();

        public void RefreshAccessibility()
        {
            if (TranslationManager.Instance != null && !string.IsNullOrEmpty(targetID))
            {
                if (isMediaObject)
                {
                    accessibleName = TranslationManager.Instance.GetMediaAltText(targetID);
                    accessibleRole = TranslationManager.Instance.GetMediaRole(targetID);
                }
                else
                {
                    string translatedName = TranslationManager.Instance.GetText(targetID);
                    if (!string.IsNullOrEmpty(translatedName) && translatedName != targetID)
                    {
                        accessibleName = translatedName;
                        TextMeshProUGUI tmp = GetComponent<TextMeshProUGUI>();
                        if (tmp != null) tmp.text = accessibleName;
                    }

                    string translatedRole = TranslationManager.Instance.GetRole(targetID);
                    if (!string.IsNullOrEmpty(translatedRole) && translatedRole != "Auto")
                        accessibleRole = translatedRole;
                }

                AudioSource audioSrc = GetComponent<AudioSource>();
                if (audioSrc != null)
                {
                    AudioClip clip = TranslationManager.Instance.GetLocalizedAudioClip(targetID);
                    if (clip != null) audioSrc.clip = clip;
                }
            }

            InferMetadataIfMissing();
        }

        public void InferMetadataIfMissing()
        {
            if (string.IsNullOrWhiteSpace(accessibleRole))
                accessibleRole = !string.IsNullOrWhiteSpace(fallbackRole) ? fallbackRole : DetectRole();

            if (string.IsNullOrWhiteSpace(accessibleName))
                accessibleName = !string.IsNullOrWhiteSpace(fallbackName) ? fallbackName : DetectLabelFromHierarchy();

            if (accessibleRole == "Slider" && accessibleFunction == "Press Enter or Spacebar to activate.")
                accessibleFunction = "Use Left and Right Arrow keys to adjust.";
        }

        private string DetectRole()
        {
            if (GetComponent<Button>() != null) return "Button";
            if (GetComponent<Toggle>() != null) return "Checkbox";
            if (GetComponent<Slider>() != null) return "Slider";
            if (GetComponent<TMP_Dropdown>() != null) return "Dropdown";
            if (GetComponent<TMP_InputField>() != null) return "Text Input";
            if (GetComponent<TMP_Text>() != null || GetComponent<Text>() != null) return "Text";
            if (GetComponent<Collider>() != null) return "Interactive Object";
            return "Control";
        }

        private string DetectLabelFromHierarchy()
        {
            TMP_Text tmp = GetComponentInChildren<TMP_Text>(true);
            if (tmp != null && !string.IsNullOrWhiteSpace(tmp.text))
                return tmp.text.Trim();

            Text legacyText = GetComponentInChildren<Text>(true);
            if (legacyText != null && !string.IsNullOrWhiteSpace(legacyText.text))
                return legacyText.text.Trim();

            return gameObject.name.Replace("(Clone)", string.Empty).Replace("_", " ").Trim();
        }

        public void SetFocus(bool focused)
        {
            IsFocused = focused;
            if (!focused) return;

            if (string.IsNullOrEmpty(targetID) && string.IsNullOrEmpty(fallbackName))
            {
                string liveLabel = DetectLabelFromHierarchy();
                if (!string.IsNullOrWhiteSpace(liveLabel))
                    accessibleName = liveLabel;
            }
            InferMetadataIfMissing();

            bool isPanelOpen = (panelToMonitor != null && panelToMonitor.activeInHierarchy) ||
                               (accessibleRole == "Dialog" && gameObject.activeInHierarchy);

            SendAnnouncement(isPanelOpen
                ? $"{accessibleName}, {accessibleRole}."
                : $"{accessibleName}, {accessibleRole}. {accessibleFunction}");
        }

        public void InvokeCustomActivation() => onActivate?.Invoke();

        private void Update()
        {
            if (panelToMonitor != null && panelToMonitor != gameObject)
            {
                bool isPanelActive = panelToMonitor.activeInHierarchy;
                if (isPanelActive && !wasPanelActive && IsFocused)
                    SendAnnouncement($"{accessibleName}, {accessibleRole}.");
                wasPanelActive = isPanelActive;
            }
        }

        private static void SendAnnouncement(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
#if UNITY_WEBGL && !UNITY_EDITOR
            AnnounceToScreenReaderJS(text);
#else
            Debug.Log($"[Screen Reader]: {text}");
#endif
        }

        public static void Speak(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
#if UNITY_WEBGL && !UNITY_EDITOR
            AnnounceToScreenReaderJS(text);
#else
            Debug.Log($"[Screen Reader Broadcast]: {text}");
#endif
        }
    }
}
