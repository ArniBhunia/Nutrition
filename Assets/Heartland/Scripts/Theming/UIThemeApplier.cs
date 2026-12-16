using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Heartland.Theming
{
    /// <summary>
    /// Attach to any current or future UI Canvas / prefab root to standardize its
    /// background panels, cards, buttons, and TMP texts from UIThemeSettings.
    /// </summary>
    [DisallowMultipleComponent]
    public class UIThemeApplier : MonoBehaviour, IThemeableUI
    {
        public enum UIThemeRole
        {
            GenericPanel = 0,
            QuizPanel = 1,
            SubtitlePanel = 2
        }

        [SerializeField] private UIThemeSettings themeOverride;
        [SerializeField] private UIThemeRole role = UIThemeRole.GenericPanel;
        [SerializeField] private bool applyOnStart = true;
        [SerializeField] private bool scaleCanvasFromTheme = false;

        private void Start()
        {
            if (applyOnStart)
                ApplyTheme(null);
        }

        [ContextMenu("Apply UI Theme")]
        public void ApplyThemeMenu() => ApplyTheme(null);

        public void ApplyTheme(UIThemeSettings overrideSettings)
        {
            UIThemeSettings theme = UIThemeSettings.Resolve(themeOverride != null ? themeOverride : overrideSettings);
            if (theme == null) return;

            if (scaleCanvasFromTheme && role == UIThemeRole.QuizPanel && GetComponent<Canvas>() != null)
                transform.localScale = Vector3.one * (0.001f * Mathf.Max(0.5f, theme.quizCanvasScaleMultiplier));

            Color rootBg = role switch
            {
                UIThemeRole.QuizPanel => theme.GetQuizPanelBackground(),
                UIThemeRole.SubtitlePanel => theme.GetSubtitleBackground(),
                _ => theme.GetPanelBackground()
            };

            if (GetComponent<Image>() is Image rootImg)
                rootImg.color = rootBg;

            foreach (Button btn in GetComponentsInChildren<Button>(true))
            {
                if (btn != null)
                    theme.ApplyButtonStyle(btn, theme.buttonNormalColor, theme.buttonFontSize);
            }

            foreach (TMP_Text tmp in GetComponentsInChildren<TMP_Text>(true))
            {
                if (tmp == null || tmp.GetComponentInParent<Button>() != null) continue;

                Image parentBgImg = tmp.transform.parent != null ? tmp.transform.parent.GetComponent<Image>() : null;
                Color bg = (parentBgImg != null && parentBgImg.color.a > 0.35f) ? parentBgImg.color : rootBg;
                bool isHeading = tmp.fontSize >= 20f || (tmp.fontStyle & FontStyles.Bold) != 0;

                theme.ApplyTextStyle(
                    tmp,
                    isHeading ? theme.headingFontSize : theme.bodyFontSize,
                    isHeading ? theme.headingFontStyle : theme.bodyFontStyle,
                    bg,
                    isHeading ? theme.primaryTextColor : theme.secondaryTextColor);
            }
        }
    }
}
