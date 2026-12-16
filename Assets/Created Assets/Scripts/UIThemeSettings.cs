using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Centralized, ADA-compliant UI Theme asset controlling font, opacity, colors, sizes,
/// and WCAG contrast across the Customizer UI, Subtitle UI, Quiz Prefab UI, and future UIs.
/// Create via: Assets -> Create -> Heartland -> UI Theme Settings (optional: place at Resources/UIThemeSettings).
/// </summary>
[CreateAssetMenu(fileName = "UIThemeSettings", menuName = "Heartland/UI Theme Settings", order = 1)]
public class UIThemeSettings : ScriptableObject
{
    [Header("Typography (Font & Scale)")]
    [Tooltip("Shared TMP Font Asset applied to Customizer, Subtitles, Quiz, and UIThemeApplier targets. Leave empty to keep existing fonts.")]
    public TMP_FontAsset fontAsset;
    public FontStyles headingFontStyle = FontStyles.Bold;
    public FontStyles bodyFontStyle = FontStyles.Normal;
    public FontStyles buttonFontStyle = FontStyles.Bold;
    [Range(0.75f, 1.60f)]
    [Tooltip("Global font size multiplier applied across standardized UI text.")]
    public float fontScaleMultiplier = 1.0f;

    [Header("ADA Readability & Contrast")]
    [Tooltip("Ensures text never drops below minimumReadableFontSize (recommended >= 14pt for ADA).")]
    public bool enforceMinimumFontSize = true;
    [Range(12f, 24f)]
    public float minimumReadableFontSize = 14f;
    [Tooltip("Automatically selects high-contrast text color against each panel/button background to satisfy WCAG 2.1.")]
    public bool enforceWCAGContrast = true;
    [Range(3.0f, 7.0f)]
    public float minimumWCAGContrast = 4.5f;
    public Vector2 minimumInteractiveSize = new Vector2(44f, 36f);

    [Header("Standardized Font Sizes (Before Global Multiplier)")]
    public float headingFontSize = 22f;
    public float bodyFontSize = 16f;
    public float buttonFontSize = 16f;
    public float subtitleFontMin = 18f;
    public float subtitleFontMax = 34f;
    public float quizQuestionFontSize = 24f;
    public float quizAnswerFontSize = 18f;

    [Header("Surface & Control Opacities")]
    [Range(0.35f, 1f)] public float panelOpacity = 0.94f;
    [Range(0.45f, 1f)] public float cardOpacity = 0.92f;
    [Range(0.50f, 1f)] public float buttonOpacity = 1.00f;
    [Range(0.45f, 1f)] public float subtitleOpacity = 0.90f;

    [Header("Panel & Button Colors")]
    public Color panelBackgroundColor = new Color(0.08f, 0.10f, 0.14f, 1f);
    public Color secondaryPanelColor = new Color(0.11f, 0.13f, 0.18f, 1f);
    public Color cardBackgroundColor = new Color(0.14f, 0.17f, 0.23f, 1f);
    public Color buttonNormalColor = new Color(0.18f, 0.22f, 0.29f, 1f);
    public Color buttonActiveColor = new Color(0.18f, 0.48f, 0.88f, 1f);
    public Color buttonConfirmColor = new Color(0.12f, 0.48f, 0.28f, 1f);
    public Color buttonDangerColor = new Color(0.54f, 0.18f, 0.22f, 1f);

    [Header("Text Colors")]
    public Color primaryTextColor = Color.white;
    public Color secondaryTextColor = new Color(0.84f, 0.90f, 0.98f, 1f);
    public Color darkTextColor = new Color(0.08f, 0.10f, 0.14f, 1f);

    [Header("Subtitle UI Colors & Size")]
    public Color subtitleBackgroundColor = new Color(0.06f, 0.08f, 0.12f, 1f);
    public Color subtitleTextColor = Color.white;
    public Vector2 subtitleCanvasSize = new Vector2(640f, 160f);
    public float subtitleCanvasWorldScale = 0.0014f;

    [Header("Quiz Prefab UI Colors & Scale")]
    public Color quizPanelBackgroundColor = new Color(0.10f, 0.13f, 0.19f, 1f);
    public Color quizSelectedColor = new Color(0.86f, 0.66f, 0.12f, 1f);
    public Color quizCorrectColor = new Color(0.14f, 0.52f, 0.30f, 1f);
    public Color quizIncorrectColor = new Color(0.64f, 0.16f, 0.20f, 1f);
    [Range(0.7f, 1.5f)] public float quizCanvasScaleMultiplier = 1.0f;

    [Header("Customizer & Control Sizes")]
    public Vector2 customizerCanvasSize = new Vector2(680f, 1080f);
    public float customizerCanvasWorldScale = 0.00125f;
    [Range(36f, 84f)] public float standardSliderRowHeight = 52f;
    [Range(32f, 64f)] public float standardButtonHeight = 40f;

    private static UIThemeSettings fallbackInstance;

    public static UIThemeSettings Resolve(UIThemeSettings explicitOverride = null)
    {
        if (explicitOverride != null) return explicitOverride;
        if (UIThemeManager.Instance != null && UIThemeManager.Instance.ActiveTheme != null)
            return UIThemeManager.Instance.ActiveTheme;

        UIThemeSettings resTheme = Resources.Load<UIThemeSettings>("UIThemeSettings");
        if (resTheme != null) return resTheme;

        if (fallbackInstance == null)
        {
            fallbackInstance = CreateInstance<UIThemeSettings>();
            fallbackInstance.hideFlags = HideFlags.HideAndDontSave;
            fallbackInstance.name = "DefaultRuntimeUITheme";
        }
        return fallbackInstance;
    }

    public Color WithAlpha(Color color, float alpha)
    {
        color.a = Mathf.Clamp01(alpha);
        return color;
    }

    public Color GetPanelBackground() => WithAlpha(panelBackgroundColor, panelOpacity);
    public Color GetSecondaryPanelBackground() => WithAlpha(secondaryPanelColor, cardOpacity);
    public Color GetCardBackground() => WithAlpha(cardBackgroundColor, cardOpacity);
    public Color GetButtonColor(Color baseCol) => WithAlpha(baseCol, buttonOpacity);
    public Color GetSubtitleBackground() => WithAlpha(subtitleBackgroundColor, subtitleOpacity);
    public Color GetQuizPanelBackground() => WithAlpha(quizPanelBackgroundColor, panelOpacity);

    public float ScaleFontSize(float baseSize)
    {
        float scaled = baseSize * Mathf.Max(0.5f, fontScaleMultiplier);
        return enforceMinimumFontSize ? Mathf.Max(minimumReadableFontSize, scaled) : Mathf.Max(8f, scaled);
    }

    public Color GetContrastSafeTextColor(Color bgColor, Color preferredColor)
    {
        if (!enforceWCAGContrast) return preferredColor;

        Color compositeBg = bgColor;
        compositeBg.a = 1f;

        float target = bgColor.a >= 0.45f ? minimumWCAGContrast : 4.5f;
        float prefRatio = ContrastRatio(preferredColor, compositeBg);
        if (prefRatio >= target) return preferredColor;

        float lightRatio = ContrastRatio(primaryTextColor, compositeBg);
        float darkRatio = ContrastRatio(darkTextColor, compositeBg);

        if (lightRatio >= darkRatio && lightRatio > prefRatio) return primaryTextColor;
        if (darkRatio > lightRatio && darkRatio > prefRatio) return darkTextColor;
        return prefRatio >= 3.0f ? preferredColor : (lightRatio >= darkRatio ? primaryTextColor : darkTextColor);
    }

    public void ApplyTextStyle(
        TMP_Text tmp,
        float baseSize,
        FontStyles style,
        Color surfaceColor,
        Color? preferredColor = null,
        bool configureAutoSizing = false,
        float autoSizeMin = 14f)
    {
        if (tmp == null) return;

        if (fontAsset != null)
            tmp.font = fontAsset;

        tmp.fontStyle = style;

        float scaledMax = ScaleFontSize(baseSize);
        if (configureAutoSizing)
        {
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = ScaleFontSize(autoSizeMin);
            tmp.fontSizeMax = Mathf.Max(tmp.fontSizeMin, scaledMax);
        }
        else if (tmp.enableAutoSizing)
        {
            tmp.fontSizeMin = enforceMinimumFontSize ? Mathf.Max(minimumReadableFontSize, tmp.fontSizeMin) : tmp.fontSizeMin;
            tmp.fontSizeMax = Mathf.Max(tmp.fontSizeMin, scaledMax);
        }
        else
        {
            tmp.fontSize = scaledMax;
        }

        tmp.color = GetContrastSafeTextColor(surfaceColor, preferredColor ?? primaryTextColor);
    }

    public void ApplyButtonStyle(
        Button btn,
        Color baseBgColor,
        float baseFontSize = -1f,
        FontStyles? styleOverride = null,
        bool configureAutoSizing = true)
    {
        if (btn == null) return;

        Color finalBg = GetButtonColor(baseBgColor);
        Image img = btn.GetComponent<Image>();
        if (img != null)
            img.color = finalBg;

        LayoutElement le = btn.GetComponent<LayoutElement>();
        if (le != null && minimumInteractiveSize.y > 0f && le.preferredHeight > 0f && le.preferredHeight < minimumInteractiveSize.y)
            le.preferredHeight = minimumInteractiveSize.y;

        float fSize = baseFontSize > 0f ? baseFontSize : buttonFontSize;
        TMP_Text[] texts = btn.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < texts.Length; i++)
        {
            ApplyTextStyle(
                texts[i],
                fSize,
                styleOverride ?? buttonFontStyle,
                finalBg,
                primaryTextColor,
                configureAutoSizing: configureAutoSizing,
                autoSizeMin: minimumReadableFontSize);
        }
    }

    public static float ContrastRatio(Color a, Color b)
    {
        float l1 = RelativeLuminance(a);
        float l2 = RelativeLuminance(b);
        return (Mathf.Max(l1, l2) + 0.05f) / (Mathf.Min(l1, l2) + 0.05f);
    }

    private static float RelativeLuminance(Color c)
    {
        return 0.2126f * Linearize(c.r) + 0.7152f * Linearize(c.g) + 0.0722f * Linearize(c.b);
    }

    private static float Linearize(float channel)
    {
        return channel <= 0.03928f ? channel / 12.92f : Mathf.Pow((channel + 0.055f) / 1.055f, 2.4f);
    }
}
