using UnityEngine;
using TMPro;

/// <summary>
/// Binds any UI label, button, media object, or AudioSource to a TranslationManager CSV row ID.
/// Updates text, audio clip, and AccessibleObject metadata automatically whenever the language changes.
/// </summary>
public class LocalizedElement : MonoBehaviour
{
    [Tooltip("Row ID from AquaData_Text / AquaData_Media CSV (e.g. 'Quiz1', 'Door1a').")]
    public string systemID;

    [Tooltip("Enable for non-text images/diagrams whose alt-text comes from AquaData_Media CSV.")]
    public bool isMediaObject = false;

    private void OnEnable()
    {
        if (TranslationManager.Instance != null) TranslationManager.Instance.RegisterElement(this);
        Refresh();
    }

    private void OnDisable()
    {
        if (TranslationManager.Instance != null) TranslationManager.Instance.DeregisterElement(this);
    }

    /// <summary>
    /// Pulls localized text, AudioClip (Resources/Audio/{systemID}_{lang}), and ADA accessibility attributes.
    /// Preserves existing placeholder text if no translation entry exists yet.
    /// </summary>
    public void Refresh()
    {
        if (TranslationManager.Instance == null || string.IsNullOrEmpty(systemID)) return;

        AccessibleObject accObj = GetComponent<AccessibleObject>();
        AudioSource audioSrc = GetComponent<AudioSource>();

        if (isMediaObject)
        {
            if (accObj != null)
            {
                accObj.targetID = systemID;
                accObj.isMediaObject = true;
                accObj.RefreshAccessibility();
            }
            return;
        }

        string txt = TranslationManager.Instance.GetText(systemID);

        // Only overwrite existing UI text when a real translation entry was found.
        if (!string.IsNullOrEmpty(txt) && txt != systemID)
        {
            TextMeshProUGUI tmp = GetComponentInChildren<TextMeshProUGUI>(true);
            if (tmp != null) tmp.text = txt;
        }

        if (audioSrc != null)
        {
            AudioClip clip = TranslationManager.Instance.GetLocalizedAudioClip(systemID);
            if (clip != null) audioSrc.clip = clip;
        }

        if (accObj != null)
        {
            accObj.targetID = systemID;
            accObj.RefreshAccessibility();
        }
    }
}
