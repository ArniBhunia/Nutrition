using Heartland.Accessibility;
using TMPro;
using UnityEngine;

namespace Heartland.Localization
{
    using AccessibleObject = Heartland.Accessibility.AccessibleObject;
    /// <summary>
    /// Binds any UI label, button, media object, or AudioSource to a TranslationManager CSV row ID.
    /// </summary>
    public class LocalizedElement : MonoBehaviour
    {
        public string systemID;
        public bool isMediaObject = false;

        private void OnEnable()
        {
            if (TranslationManager.Instance != null)
                TranslationManager.Instance.OnLanguageChanged += HandleLanguageChanged;
            Refresh();
        }

        private void OnDisable()
        {
            if (TranslationManager.Instance != null)
                TranslationManager.Instance.OnLanguageChanged -= HandleLanguageChanged;
        }

        private void HandleLanguageChanged(string _) => Refresh();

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
}
