using System;
using Heartland.Accessibility;
using Heartland.Theming;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Heartland.Character
{
    using AccessibleObject = Heartland.Accessibility.AccessibleObject;
    using UIThemeSettings = Heartland.Theming.UIThemeSettings;
    /// <summary>
    /// Shared UGUI, ADA, and Theme construction helpers used by both WardrobePanelController (Page 1)
    /// and CustomizerSlidersPageController (Page 2), eliminating duplicated UI boilerplate.
    /// </summary>
    public static class CustomizerUIFactory
    {
        public static GameObject CreateUIBox(
            string name, Transform parent,
            Vector2 anchorMin, Vector2 anchorMax,
            Vector2 offsetMin, Vector2 offsetMax, Color color)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Image));
            obj.transform.SetParent(parent, false);
            RectTransform r = obj.GetComponent<RectTransform>();
            r.anchorMin = anchorMin;
            r.anchorMax = anchorMax;
            r.offsetMin = offsetMin;
            r.offsetMax = offsetMax;
            obj.GetComponent<Image>().color = color;
            return obj;
        }

        public static TMP_Text CreateTMPText(
            Transform parent, string text, float maxFontSize, FontStyles style,
            UIThemeSettings theme, Color surfaceBg, Color? preferredColor = null)
        {
            GameObject obj = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            obj.transform.SetParent(parent, false);
            RectTransform r = obj.GetComponent<RectTransform>();
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.zero;
            r.offsetMax = Vector2.zero;

            TextMeshProUGUI tmp = obj.GetComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;

            theme.ApplyTextStyle(
                tmp, maxFontSize, style, surfaceBg,
                preferredColor ?? theme.primaryTextColor,
                configureAutoSizing: true,
                autoSizeMin: theme.minimumReadableFontSize);
            return tmp;
        }

        public static Button CreateStyledButton(
            Transform parent, string objName, string text,
            Color bgColor, float maxFontSize, UIThemeSettings theme, float minHeight = 0f)
        {
            Color finalBg = theme.GetButtonColor(bgColor);
            GameObject btnObj = new GameObject(objName, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            btnObj.transform.SetParent(parent, false);
            btnObj.GetComponent<Image>().color = finalBg;

            if (minHeight > 0f)
            {
                LayoutElement le = btnObj.GetComponent<LayoutElement>();
                float finalH = Mathf.Max(minHeight, theme.minimumInteractiveSize.y);
                le.minHeight = finalH;
                le.preferredHeight = finalH;
            }

            TMP_Text tmp = CreateTMPText(btnObj.transform, text, maxFontSize, theme.buttonFontStyle, theme, finalBg, theme.primaryTextColor);
            tmp.rectTransform.offsetMin = new Vector2(8f, 4f);
            tmp.rectTransform.offsetMax = new Vector2(-8f, -4f);
            return btnObj.GetComponent<Button>();
        }

        public static Button CreateIconButton(Transform parent, string objName, Sprite iconSprite, Color bgColor, UIThemeSettings theme)
        {
            GameObject btnObj = new GameObject(objName, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            btnObj.transform.SetParent(parent, false);
            btnObj.GetComponent<Image>().color = theme.GetButtonColor(bgColor);

            GameObject iconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconObj.transform.SetParent(btnObj.transform, false);
            RectTransform ir = iconObj.GetComponent<RectTransform>();
            ir.anchorMin = Vector2.zero;
            ir.anchorMax = Vector2.one;
            ir.offsetMin = new Vector2(6f, 4f);
            ir.offsetMax = new Vector2(-6f, -4f);

            Image iconImg = iconObj.GetComponent<Image>();
            iconImg.sprite = iconSprite;
            iconImg.preserveAspect = true;
            iconImg.color = Color.white;
            iconImg.raycastTarget = false;
            return btnObj.GetComponent<Button>();
        }

        public static Button CreateColorSwatchButton(
            Transform parent, string objName, Color swatchColor, out Image outlineImg,
            bool addLayoutElement = true, float borderThickness = 4f)
        {
            GameObject frame = addLayoutElement
                ? new GameObject(objName, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement))
                : new GameObject(objName, typeof(RectTransform), typeof(Image), typeof(Button));
            frame.transform.SetParent(parent, false);

            if (addLayoutElement)
            {
                LayoutElement le = frame.GetComponent<LayoutElement>();
                le.preferredWidth = 56f;
                le.preferredHeight = 30f;
            }

            outlineImg = frame.GetComponent<Image>();
            outlineImg.color = new Color(1f, 1f, 1f, 0.25f);

            GameObject fill = CreateUIBox("Fill", frame.transform,
                Vector2.zero, Vector2.one,
                new Vector2(borderThickness, borderThickness),
                new Vector2(-borderThickness, -borderThickness),
                swatchColor);
            fill.GetComponent<Image>().raycastTarget = false;
            return frame.GetComponent<Button>();
        }

        public static Slider CreateLabeledSliderCard(
            Transform parent, string label, float minValue, float maxValue,
            bool wholeNumbers, float initialValue, Color fillColor,
            UIThemeSettings theme, out TMP_Text readout,
            Func<float, string> formatReadout = null, Action<float> onValueChanged = null,
            bool verticalCardRow = true)
        {
            Color cardBg = theme.GetCardBackground();
            GameObject card = CreateUIBox($"Slider_{label}", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, cardBg);
            LayoutElement cardLE = card.AddComponent<LayoutElement>();
            if (verticalCardRow)
            {
                float h = Mathf.Max(52f, theme.standardSliderRowHeight);
                cardLE.minHeight = h;
                cardLE.preferredHeight = h;
            }
            else
            {
                cardLE.flexibleWidth = 1f;
            }

            VerticalLayoutGroup vlg = card.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(verticalCardRow ? 12 : 8, verticalCardRow ? 12 : 8, verticalCardRow ? 5 : 3, verticalCardRow ? 6 : 3);
            vlg.spacing = verticalCardRow ? 4f : 2f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            GameObject topRow = new GameObject("TopRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            topRow.transform.SetParent(card.transform, false);
            LayoutElement topLE = topRow.GetComponent<LayoutElement>();
            topLE.minHeight = verticalCardRow ? 20f : 16f;
            topLE.preferredHeight = verticalCardRow ? 20f : 16f;
            HorizontalLayoutGroup topHLG = topRow.GetComponent<HorizontalLayoutGroup>();
            topHLG.childControlWidth = true;
            topHLG.childControlHeight = true;
            topHLG.childForceExpandWidth = false;

            TMP_Text lbl = CreateTMPText(topRow.transform, label, verticalCardRow ? 15f : 13f, theme.buttonFontStyle, theme, cardBg, theme.primaryTextColor);
            lbl.alignment = TextAlignmentOptions.MidlineLeft;
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            string initialTxt = formatReadout != null ? formatReadout(initialValue) : initialValue.ToString("0.0");
            TMP_Text valueReadout = CreateTMPText(topRow.transform, initialTxt, verticalCardRow ? 14f : 13f, theme.bodyFontStyle, theme, cardBg, theme.secondaryTextColor);
            valueReadout.alignment = TextAlignmentOptions.MidlineRight;
            LayoutElement valLE = valueReadout.gameObject.AddComponent<LayoutElement>();
            valLE.minWidth = 96f;
            valLE.preferredWidth = 96f;
            valLE.flexibleWidth = 0f;
            readout = valueReadout;

            GameObject sliderObj = new GameObject("Slider", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
            sliderObj.transform.SetParent(card.transform, false);
            LayoutElement sliderLE = sliderObj.GetComponent<LayoutElement>();
            sliderLE.minHeight = 20f;
            sliderLE.preferredHeight = 20f;

            CreateUIBox("Background", sliderObj.transform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(0f, -4f), new Vector2(0f, 4f), theme.GetSecondaryPanelBackground())
                .GetComponent<Image>().raycastTarget = false;

            GameObject fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(sliderObj.transform, false);
            RectTransform fillAreaRect = fillArea.GetComponent<RectTransform>();
            fillAreaRect.anchorMin = new Vector2(0f, 0.5f);
            fillAreaRect.anchorMax = new Vector2(1f, 0.5f);
            fillAreaRect.offsetMin = new Vector2(4f, -4f);
            fillAreaRect.offsetMax = new Vector2(-4f, 4f);

            GameObject fill = CreateUIBox("Fill", fillArea.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, fillColor);
            fill.GetComponent<Image>().raycastTarget = false;

            GameObject handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(sliderObj.transform, false);
            RectTransform handleAreaRect = handleArea.GetComponent<RectTransform>();
            handleAreaRect.anchorMin = Vector2.zero;
            handleAreaRect.anchorMax = Vector2.one;
            handleAreaRect.offsetMin = new Vector2(8f, 0f);
            handleAreaRect.offsetMax = new Vector2(-8f, 0f);

            GameObject handle = CreateUIBox("Handle", handleArea.transform, new Vector2(0f, 0f), new Vector2(0f, 1f),
                new Vector2(-8f, 1f), new Vector2(8f, -1f), theme.primaryTextColor);

            Slider slider = sliderObj.GetComponent<Slider>();
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = handle.GetComponent<RectTransform>();
            slider.targetGraphic = handle.GetComponent<Image>();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = minValue;
            slider.maxValue = Mathf.Max(minValue + 0.001f, maxValue);
            slider.wholeNumbers = wholeNumbers;
            slider.SetValueWithoutNotify(Mathf.Clamp(initialValue, slider.minValue, slider.maxValue));

            if (formatReadout != null || onValueChanged != null)
            {
                slider.onValueChanged.AddListener(val =>
                {
                    if (formatReadout != null) valueReadout.text = formatReadout(val);
                    onValueChanged?.Invoke(val);
                });
            }

            RegisterADA(sliderObj, label, $"Adjust {label}", "Slider");
            return slider;
        }

        public static void AddSectionHeader(Transform parent, string title, UIThemeSettings theme)
        {
            Color bg = theme.GetSecondaryPanelBackground();
            GameObject box = CreateUIBox($"Header_{title}", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, bg);
            LayoutElement le = box.AddComponent<LayoutElement>();
            le.minHeight = 34f;
            le.preferredHeight = 34f;
            TMP_Text txt = CreateTMPText(box.transform, title, 16f, theme.headingFontStyle, theme, bg, theme.secondaryTextColor);
            txt.rectTransform.offsetMin = new Vector2(8f, 2f);
            txt.rectTransform.offsetMax = new Vector2(-8f, -2f);
        }

        public static void AddSectionMessage(Transform parent, string message, UIThemeSettings theme)
        {
            GameObject box = new GameObject("InfoMessage", typeof(RectTransform), typeof(LayoutElement));
            box.transform.SetParent(parent, false);
            LayoutElement le = box.AddComponent<LayoutElement>();
            le.minHeight = 46f;
            le.preferredHeight = 46f;
            CreateTMPText(box.transform, message, theme.bodyFontSize, theme.bodyFontStyle, theme, theme.GetPanelBackground(), theme.secondaryTextColor);
        }

        public static void RegisterADA(GameObject go, string label, string hint, string role = "Button")
        {
            if (go == null) return;
            AccessibleObject acc = go.GetComponent<AccessibleObject>() ?? go.AddComponent<AccessibleObject>();
            acc.accessibleName = label;
            acc.accessibleRole = role;
            acc.accessibleFunction = hint;
        }

        public static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(parent.GetChild(i).gameObject);
        }

        public static string CleanDisplayName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = raw.Replace("(Clone)", string.Empty)
                .Replace("BSMC_", string.Empty)
                .Replace("BMSC_", string.Empty);
            int us = s.IndexOf('_');
            if (us >= 0 && us + 1 < s.Length) s = s.Substring(us + 1);
            return s.Replace('_', ' ').Trim();
        }
    }
}
