using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using System.Runtime.InteropServices;
using TMPro;

/// <summary>
/// Attaches ADA metadata (name, role, interaction hint, and optional localized audio)
/// to any UI control or 3D interactable, announcing focus and broadcasts via WebGL ARIA.
/// </summary>
public class AccessibleObject : MonoBehaviour
{
    [Tooltip("The exact ID in your CSV (e.g. 'Door1a' or a standard button ID). Leave empty to auto-infer from UI text/name.")]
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
    [Tooltip("Optional custom action triggered when activated via Enter/Spacebar.")]
    public UnityEvent onActivate;

#if UNITY_WEBGL
    [DllImport("__Internal")]
    private static extern void AnnounceToScreenReaderJS(string text);
#endif

    public bool IsFocused { get; private set; } = false;
    private bool wasPanelActive = false;

    private void Awake()
    {
        InferMetadataIfMissing();
    }

    private void OnEnable()
    {
        if (TranslationManager.Instance != null) TranslationManager.Instance.RegisterAccessibleObject(this);
        if (panelToMonitor != null && panelToMonitor != this.gameObject) wasPanelActive = panelToMonitor.activeInHierarchy;
        RefreshAccessibility();
    }

    private void OnDisable()
    {
        if (TranslationManager.Instance != null) TranslationManager.Instance.DeregisterAccessibleObject(this);
    }

    /// <summary>
    /// Reloads accessible name, role, and localized AudioClip from TranslationManager if bound to targetID,
    /// then fills any missing fields from child UI text or component type.
    /// </summary>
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
                {
                    accessibleRole = translatedRole;
                }
            }

            AudioSource audioSrc = GetComponent<AudioSource>();
            if (audioSrc != null)
            {
                string langCode = TranslationManager.Instance.currentLanguage;
                AudioClip clip = Resources.Load<AudioClip>($"Audio/{targetID}_{langCode}");
                if (clip == null) clip = Resources.Load<AudioClip>($"Audio/{targetID}");
                if (clip != null) audioSrc.clip = clip;
            }
        }

        InferMetadataIfMissing();
    }

    /// <summary>
    /// Populates sensible ADA defaults so buttons or 3D objects without CSV entries never announce "null".
    /// </summary>
    public void InferMetadataIfMissing()
    {
        if (string.IsNullOrWhiteSpace(accessibleRole))
        {
            accessibleRole = !string.IsNullOrWhiteSpace(fallbackRole) ? fallbackRole : DetectRole();
        }

        if (string.IsNullOrWhiteSpace(accessibleName))
        {
            accessibleName = !string.IsNullOrWhiteSpace(fallbackName) ? fallbackName : DetectLabelFromHierarchy();
        }

        if (accessibleRole == "Slider" && accessibleFunction == "Press Enter or Spacebar to activate.")
        {
            accessibleFunction = "Use Left and Right Arrow keys to adjust.";
        }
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

        return gameObject.name.Replace("(Clone)", "").Replace("_", " ").Trim();
    }

    /// <summary>
    /// Called by AccessibilityTabManager when keyboard focus enters or leaves this control.
    /// </summary>
    public void SetFocus(bool focused)
    {
        IsFocused = focused;
        if (!focused) return;

        // Refresh dynamic label if no explicit translation ID is bound.
        if (string.IsNullOrEmpty(targetID) && string.IsNullOrEmpty(fallbackName))
        {
            string liveLabel = DetectLabelFromHierarchy();
            if (!string.IsNullOrWhiteSpace(liveLabel))
                accessibleName = liveLabel;
        }
        InferMetadataIfMissing();

        bool isPanelOpen = (panelToMonitor != null && panelToMonitor.activeInHierarchy) ||
                           (accessibleRole == "Dialog" && gameObject.activeInHierarchy);

        if (isPanelOpen)
        {
            SendAnnouncement($"{accessibleName}, {accessibleRole}.");
        }
        else
        {
            SendAnnouncement($"{accessibleName}, {accessibleRole}. {accessibleFunction}");
        }
    }

    /// <summary>
    /// Invokes any Inspector-assigned onActivate callbacks (e.g. for 3D triggers or custom panels).
    /// </summary>
    public void InvokeCustomActivation()
    {
        onActivate?.Invoke();
    }

    private void Update()
    {
        if (panelToMonitor != null && panelToMonitor != this.gameObject)
        {
            bool isPanelActive = panelToMonitor.activeInHierarchy;
            if (isPanelActive && !wasPanelActive && IsFocused)
            {
                SendAnnouncement($"{accessibleName}, {accessibleRole}.");
            }
            wasPanelActive = isPanelActive;
        }
    }

    private void SendAnnouncement(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
#if UNITY_WEBGL && !UNITY_EDITOR
        AnnounceToScreenReaderJS(text);
#else
        Debug.Log($"[Screen Reader]: {text}");
#endif
    }

    /// <summary>
    /// Broadcasts an immediate screen-reader status announcement (used by quizzes, doors, and subtitles).
    /// </summary>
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
