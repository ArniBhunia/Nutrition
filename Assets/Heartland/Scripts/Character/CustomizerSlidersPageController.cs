using System;
using System.Collections.Generic;
using Bozo.ModularCharacters;
using Heartland.Theming;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Heartland.Character
{
    using UIThemeSettings = Heartland.Theming.UIThemeSettings;
    /// <summary>
    /// Builds and drives Page 2 ("Customize+") inside WardrobePanelController:
    /// Body Shapes, Face Shapes, Bone Modifiers, Patterns, Decals, Edit Garment Color, and Edit Skin Tone.
    /// Uses CustomizerUIFactory to avoid duplicated UGUI code.
    /// </summary>
    [DisallowMultipleComponent]
    public class CustomizerSlidersPageController : MonoBehaviour
    {
        public enum SlidersTab
        {
            Body = 0,
            Face = 1,
            Patterns = 2,
            Decals = 3,
            GarmentColor = 4,
            SkinTone = 5
        }

        [Header("Visible Sections On Customize+ Page")]
        [SerializeField] private bool showBodySection = true;
        [SerializeField] private bool showFaceSection = true;
        [SerializeField] private bool showPatternsSection = true;
        [SerializeField] private bool showDecalsSection = true;
        [SerializeField] private bool showGarmentColorSection = true;
        [SerializeField] private bool showSkinToneSection = true;

        private readonly List<(SlidersTab tab, Button btn)> subTabButtons = new List<(SlidersTab, Button)>();
        private WardrobePanelController owner;
        private Transform subTabsContainer;
        private Transform contentContainer;
        private ScrollRect contentScrollRect;

        private SlidersTab activeTab = SlidersTab.Body;
        private TexturePackage[] cachedTexturePackages;
        private int activeDecalIndex;
        private int activePatternColorChannel = 1;
        private int activeSkinMixChannel = 1;
        private string selectedPatternCategory;
        private string selectedDecalCategory;

        private UIThemeSettings ActiveTheme => owner != null ? owner.ActiveUITheme : UIThemeSettings.Resolve();

        private static readonly string[] EditableOutfitCategoriesOrder =
            { "Top", "Overall", "Bottom", "Feet", "Socks", "Leggings", "Hat", "Gloves", "HairFront", "HairBack", "Head", "Body" };

        private static readonly (string boneKey, string label)[] DecalAnchorPresets =
        {
            ("spine_04", "Chest"), ("spine_02", "Waist"), ("pelvis", "Hips"), ("head", "Head"),
            ("upperarm_l", "L Arm"), ("upperarm_r", "R Arm"), ("thigh_l", "L Leg"), ("thigh_r", "R Leg")
        };

        private static readonly Color[] FallbackColorSwatches =
        {
            new Color(0.95f, 0.95f, 0.96f), new Color(0.62f, 0.64f, 0.68f), new Color(0.14f, 0.14f, 0.16f),
            new Color(0.76f, 0.20f, 0.22f), new Color(0.88f, 0.66f, 0.22f), new Color(0.18f, 0.45f, 0.30f),
            new Color(0.17f, 0.52f, 0.56f), new Color(0.31f, 0.50f, 0.74f), new Color(0.58f, 0.48f, 0.78f)
        };

        public bool IsEditingSkinToneSection => showSkinToneSection && activeTab == SlidersTab.SkinTone;

        public void Initialize(WardrobePanelController wardrobeOwner, Transform tabsParent, Transform listContentParent, ScrollRect listScroll)
        {
            owner = wardrobeOwner;
            subTabsContainer = tabsParent;
            contentContainer = listContentParent;
            contentScrollRect = listScroll;
            EnsureValidActiveTab();
            RebuildSubTabs();
        }

        public void SetSectionToggles(bool body, bool face, bool patterns, bool decals, bool colorMix)
        {
            showBodySection = body;
            showFaceSection = face;
            showPatternsSection = patterns;
            showDecalsSection = decals;
            showGarmentColorSection = colorMix;
            showSkinToneSection = colorMix;
            EnsureValidActiveTab();
            if (subTabsContainer != null) RebuildSubTabs();
        }

        public void SelectTab(SlidersTab tab)
        {
            activeTab = tab;
            RefreshSubTabHighlights();
            RebuildActiveTabContent();
        }

        public void RebuildActiveTabContent()
        {
            owner?.RefreshBottomFooterVisibility();
            if (contentContainer == null) return;
            CustomizerUIFactory.ClearChildren(contentContainer);

            OutfitSystem target = owner != null ? owner.SelectedPreviewCharacter : null;
            if (target == null)
            {
                CustomizerUIFactory.AddSectionMessage(contentContainer, "Loading character...", ActiveTheme);
                return;
            }

            switch (activeTab)
            {
                case SlidersTab.Body: BuildMorphTab(target, isHead: false); break;
                case SlidersTab.Face: BuildMorphTab(target, isHead: true); break;
                case SlidersTab.Patterns: BuildPatternsTab(target); break;
                case SlidersTab.Decals: BuildDecalsTab(target); break;
                case SlidersTab.GarmentColor: BuildGarmentColorTab(target); break;
                case SlidersTab.SkinTone: BuildSkinToneTab(target); break;
            }

            if (contentScrollRect != null) contentScrollRect.verticalNormalizedPosition = 1f;
        }

        public void RebuildSubTabs()
        {
            if (subTabsContainer == null) return;
            CustomizerUIFactory.ClearChildren(subTabsContainer);
            subTabButtons.Clear();

            AddSubTabIfEnabled(showBodySection, SlidersTab.Body, "Body", 64f);
            AddSubTabIfEnabled(showFaceSection, SlidersTab.Face, "Face", 64f);
            AddSubTabIfEnabled(showPatternsSection, SlidersTab.Patterns, "Patterns", 86f);
            AddSubTabIfEnabled(showDecalsSection, SlidersTab.Decals, "Decals", 76f);
            AddSubTabIfEnabled(showGarmentColorSection, SlidersTab.GarmentColor, "Edit Garment Color", 154f);
            AddSubTabIfEnabled(showSkinToneSection, SlidersTab.SkinTone, "Edit Skin Tone", 136f);
            RefreshSubTabHighlights();
        }

        private void AddSubTabIfEnabled(bool enabled, SlidersTab tab, string label, float width)
        {
            if (!enabled) return;
            UIThemeSettings theme = ActiveTheme;
            Button btn = CustomizerUIFactory.CreateStyledButton(subTabsContainer, $"SubTab_{label}", label,
                owner != null ? owner.InactiveButtonColor : theme.buttonNormalColor, 15f, theme, 36f);
            LayoutElement le = btn.GetComponent<LayoutElement>();
            le.preferredWidth = width; le.flexibleWidth = 1f;
            btn.onClick.AddListener(() => SelectTab(tab));
            CustomizerUIFactory.RegisterADA(btn.gameObject, $"Customize Tab: {label}", $"Open {label}");
            subTabButtons.Add((tab, btn));
        }

        private void RefreshSubTabHighlights()
        {
            UIThemeSettings theme = ActiveTheme;
            Color activeCol = theme.GetButtonColor(owner != null ? owner.ActiveHighlightColor : theme.buttonActiveColor);
            Color inactiveCol = theme.GetButtonColor(owner != null ? owner.InactiveButtonColor : theme.buttonNormalColor);
            foreach (var entry in subTabButtons)
                if (entry.btn != null) theme.ApplyButtonStyle(entry.btn, entry.tab == activeTab ? activeCol : inactiveCol, 15f);
        }

        private void EnsureValidActiveTab()
        {
            bool valid = activeTab switch
            {
                SlidersTab.Body => showBodySection,
                SlidersTab.Face => showFaceSection,
                SlidersTab.Patterns => showPatternsSection,
                SlidersTab.Decals => showDecalsSection,
                SlidersTab.GarmentColor => showGarmentColorSection,
                SlidersTab.SkinTone => showSkinToneSection,
                _ => false
            };
            if (valid) return;
            if (showBodySection) activeTab = SlidersTab.Body;
            else if (showFaceSection) activeTab = SlidersTab.Face;
            else if (showPatternsSection) activeTab = SlidersTab.Patterns;
            else if (showDecalsSection) activeTab = SlidersTab.Decals;
            else if (showGarmentColorSection) activeTab = SlidersTab.GarmentColor;
            else if (showSkinToneSection) activeTab = SlidersTab.SkinTone;
        }

        // Unified Body + Face Morph tab builder (eliminates duplicated BuildBodyTab / BuildFaceTab)
        private void BuildMorphTab(OutfitSystem target, bool isHead)
        {
            UIThemeSettings theme = ActiveTheme;
            Button resetBtn = CustomizerUIFactory.CreateStyledButton(contentContainer, "ResetMorphsBtn", "Reset All Body & Face Morphs", theme.buttonDangerColor, 15f, theme, 38f);
            resetBtn.onClick.AddListener(() => { target.ResetShapes(); target.ResetBodyMods(); RebuildActiveTabContent(); });
            CustomizerUIFactory.RegisterADA(resetBtn.gameObject, "Reset Morphs", "Reset character shape sliders");

            Dictionary<string, int> shapes = isHead ? target.GetFaceShapes() : target.GetBodyShapes();
            if (shapes != null && shapes.Count > 0)
            {
                CustomizerUIFactory.AddSectionHeader(contentContainer, isHead ? "Face Blendshapes" : "Body Blendshapes", theme);
                var sorted = new List<string>(shapes.Keys);
                sorted.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string key in sorted)
                {
                    AddSlider(PrettifyKey(key), 0f, 100f, false, Mathf.Clamp(target.GetShapeValue(key), 0f, 100f),
                        v => $"{Mathf.RoundToInt(v)}%", val => target.SetShape(key, val));
                }
            }

            List<BodyShapeModifier> mods = CollectMods(target, isHead);
            if (mods.Count > 0)
            {
                CustomizerUIFactory.AddSectionHeader(contentContainer, isHead ? "Facial Bone Proportions" : "Body Proportions", theme);
                foreach (BodyShapeModifier mod in mods) CreateModifierCards(mod);
            }

            if ((shapes == null || shapes.Count == 0) && mods.Count == 0)
                CustomizerUIFactory.AddSectionMessage(contentContainer, isHead ? "No face morphs found on this preset." : "No body morphs found on this preset.", theme);
        }

        private void CreateModifierCards(BodyShapeModifier mod)
        {
            if (mod == null) return;
            string t = string.IsNullOrEmpty(mod.shapeName) ? mod.name : mod.shapeName;

            if (mod.useScale)
            {
                if (mod.linkScaleAxis)
                    AddSlider($"{t} Scale", mod.scaleRange.x, mod.scaleRange.y, false, mod.scaleValue, v => $"{v:0.00}x", val => mod.SetScale(val, val, val, val));
                else
                {
                    if (mod.useXScale) AddSlider($"{t} Width (X)", mod.scaleRange.x, mod.scaleRange.y, false, mod.xScaleValue, v => $"{v:0.00}x", val => mod.SetScale(val, mod.yScaleValue, mod.zScaleValue, mod.scaleValue));
                    if (mod.useYScale) AddSlider($"{t} Height (Y)", mod.scaleRange.x, mod.scaleRange.y, false, mod.yScaleValue, v => $"{v:0.00}x", val => mod.SetScale(mod.xScaleValue, val, mod.zScaleValue, mod.scaleValue));
                    if (mod.useZScale) AddSlider($"{t} Depth (Z)", mod.scaleRange.x, mod.scaleRange.y, false, mod.zScaleValue, v => $"{v:0.00}x", val => mod.SetScale(mod.xScaleValue, mod.yScaleValue, val, mod.scaleValue));
                }
            }

            if (mod.usePosition)
            {
                if (mod.useXPos) AddSlider($"{t} Offset X", mod.posRange.x, mod.posRange.y, false, mod.xPosValue, v => $"{v * 100f:0.0}cm", val => mod.SetPosition(val, mod.yPosValue, mod.zPosValue));
                if (mod.useYPos) AddSlider($"{t} Offset Y", mod.posRange.x, mod.posRange.y, false, mod.yPosValue, v => $"{v * 100f:0.0}cm", val => mod.SetPosition(mod.xPosValue, val, mod.zPosValue));
                if (mod.useZPos) AddSlider($"{t} Offset Z", mod.posRange.x, mod.posRange.y, false, mod.zPosValue, v => $"{v * 100f:0.0}cm", val => mod.SetPosition(mod.xPosValue, mod.yPosValue, val));
            }

            if (mod.useRotation)
                AddSlider($"{t} Angle", mod.rotRange.x, mod.rotRange.y, false, mod.rotation, v => $"{Mathf.RoundToInt(v)}°", val => mod.SetRotation(val));
        }

        private void BuildPatternsTab(OutfitSystem target)
        {
            UIThemeSettings theme = ActiveTheme;
            var targets = CollectEditableTargets(target, forPatterns: true);
            if (targets.Count == 0) { CustomizerUIFactory.AddSectionMessage(contentContainer, "No equipped items support patterns.", theme); return; }

            Outfit garment = SelectEditableTarget(targets, ref selectedPatternCategory, owner != null ? owner.ActiveCategory : null);
            CustomizerUIFactory.AddSectionHeader(contentContainer, "Select Garment For Pattern", theme);
            BuildTargetGarmentBar(targets, selectedPatternCategory, cat => { selectedPatternCategory = cat; RebuildActiveTabContent(); });
            if (garment == null) return;

            Button clearBtn = CustomizerUIFactory.CreateStyledButton(contentContainer, "ClearPatternBtn", "None (Remove Pattern)", theme.buttonDangerColor, 16f, theme, 38f);
            clearBtn.onClick.AddListener(() => { garment.SetPattern(null); garment.SetPatternSize(Vector2.zero); RebuildActiveTabContent(); });

            Texture activePatTex = garment.GetPattern();
            TexturePackage activePkg = FindMatchingTexturePackage(activePatTex, TextureType.Pattern);
            float maxX = (activePkg != null && activePkg.maxScale.x > 0f) ? activePkg.maxScale.x : 20f;
            float maxY = (activePkg != null && activePkg.maxScale.y > 0f) ? activePkg.maxScale.y : 20f;

            if (activePatTex != null)
            {
                CustomizerUIFactory.AddSectionHeader(contentContainer, $"Active Pattern: {PrettifyKey(activePkg != null ? activePkg.name : activePatTex.name)}", theme);
                Vector2 patSize = garment.patternSize.x <= 0.05f || garment.patternSize.y <= 0.05f
                    ? new Vector2(Mathf.Clamp(4f, 0.5f, maxX), Mathf.Clamp(4f, 0.5f, maxY))
                    : garment.patternSize;

                AddSlider("Pattern Tile X", 0.5f, maxX, false, Mathf.Clamp(patSize.x, 0.5f, maxX), v => $"{v:0.0}x",
                    val => { Vector2 cur = garment.patternSize == Vector2.zero ? patSize : garment.patternSize; garment.SetPatternSize(new Vector2(val, cur.y > 0.05f ? cur.y : val)); });
                AddSlider("Pattern Tile Y", 0.5f, maxY, false, Mathf.Clamp(patSize.y, 0.5f, maxY), v => $"{v:0.0}x",
                    val => { Vector2 cur = garment.patternSize == Vector2.zero ? patSize : garment.patternSize; garment.SetPatternSize(new Vector2(cur.x > 0.05f ? cur.x : val, val)); });

                CustomizerUIFactory.AddSectionHeader(contentContainer, "Pattern Colors (Channels 1 - 3)", theme);
                BuildPatternChannelBar(garment);
                BuildSwatchGrid(garment.GetColor(activePatternColorChannel), col => { garment.SetColor(col, activePatternColorChannel, invokeEvent: true); RebuildActiveTabContent(); });
            }

            List<TexturePackage> matching = CollectPatternPackages(garment);
            if (matching.Count == 0) { CustomizerUIFactory.AddSectionMessage(contentContainer, "No Pattern packages found in Resources.", theme); return; }

            CustomizerUIFactory.AddSectionHeader(contentContainer, $"Available Patterns ({CustomizerUIFactory.CleanDisplayName(garment.name)})", theme);
            CreateTexturePackageGrid(matching, activePatTex, pkg =>
            {
                Vector2 curSize = garment.patternSize;
                bool validSize = curSize.x >= 0.25f && curSize.y >= 0.25f;
                Vector2 targetSize = (pkg.maxScale.x <= 0f || pkg.maxScale.y <= 0f)
                    ? Vector2.one
                    : new Vector2(Mathf.Clamp(validSize ? curSize.x : Mathf.Clamp(4f, 1f, pkg.maxScale.x), 0.5f, pkg.maxScale.x),
                                  Mathf.Clamp(validSize ? curSize.y : Mathf.Clamp(4f, 1f, pkg.maxScale.y), 0.5f, pkg.maxScale.y));

                if (pkg.colors != null && pkg.colors.Length > 0) garment.SetPattern(pkg.texture, pkg.colors);
                else garment.SetPattern(pkg.texture);
                garment.SetPatternSize(targetSize);
                RebuildActiveTabContent();
            });
        }

        private void BuildDecalsTab(OutfitSystem target)
        {
            UIThemeSettings theme = ActiveTheme;
            var targets = CollectEditableTargets(target, forPatterns: false);
            if (targets.Count == 0) { CustomizerUIFactory.AddSectionMessage(contentContainer, "No equipped items have decals enabled.", theme); return; }

            Outfit garment = SelectEditableTarget(targets, ref selectedDecalCategory, owner != null ? owner.ActiveCategory : null);
            CustomizerUIFactory.AddSectionHeader(contentContainer, "Select Garment For Decals", theme);
            BuildTargetGarmentBar(targets, selectedDecalCategory, cat => { selectedDecalCategory = cat; activeDecalIndex = 0; RebuildActiveTabContent(); });
            if (garment == null) return;

            int decalCount = garment.decalDatas != null ? garment.decalDatas.Count : 0;
            activeDecalIndex = decalCount > 0 ? Mathf.Clamp(activeDecalIndex, 0, decalCount - 1) : 0;

            GameObject bar = new GameObject("DecalActions", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            bar.transform.SetParent(contentContainer, false);
            bar.GetComponent<LayoutElement>().preferredHeight = 38f;
            HorizontalLayoutGroup hlg = bar.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f; hlg.childControlWidth = true; hlg.childControlHeight = true; hlg.childForceExpandWidth = true;

            Button addBtn = CustomizerUIFactory.CreateStyledButton(bar.transform, "AddDecalBtn", "+ Add", theme.buttonConfirmColor, 15f, theme, 38f);
            addBtn.onClick.AddListener(() => { garment.AddDecal(); activeDecalIndex = Mathf.Max(0, garment.decalDatas.Count - 1); ApplyDecalMutation(target, garment, activeDecalIndex, null); RebuildActiveTabContent(); });

            Button prevBtn = CustomizerUIFactory.CreateStyledButton(bar.transform, "PrevDecalBtn", "< Prev", theme.buttonNormalColor, 14f, theme, 38f);
            prevBtn.interactable = decalCount > 1;
            prevBtn.onClick.AddListener(() => { if (garment.decalDatas?.Count > 0) { activeDecalIndex = (activeDecalIndex - 1 + garment.decalDatas.Count) % garment.decalDatas.Count; RebuildActiveTabContent(); } });

            Button nextBtn = CustomizerUIFactory.CreateStyledButton(bar.transform, "NextDecalBtn", "Next >", theme.buttonNormalColor, 14f, theme, 38f);
            nextBtn.interactable = decalCount > 1;
            nextBtn.onClick.AddListener(() => { if (garment.decalDatas?.Count > 0) { activeDecalIndex = (activeDecalIndex + 1) % garment.decalDatas.Count; RebuildActiveTabContent(); } });

            Button remBtn = CustomizerUIFactory.CreateStyledButton(bar.transform, "RemoveDecalBtn", "Remove Last", theme.buttonDangerColor, 14f, theme, 38f);
            remBtn.interactable = decalCount > 0;
            remBtn.onClick.AddListener(() => { if (garment.decalDatas?.Count > 0) { garment.RemoveDecal(); activeDecalIndex = Mathf.Clamp(activeDecalIndex, 0, Mathf.Max(0, garment.decalDatas.Count - 1)); RebuildActiveTabContent(); } });

            Texture activeDecalTex = null;
            if (decalCount > 0)
            {
                DecalData d = garment.decalDatas[activeDecalIndex];
                activeDecalTex = d.decalTexture;

                CustomizerUIFactory.AddSectionHeader(contentContainer, $"Decal Slot {activeDecalIndex + 1} / {decalCount} - Anchor Bone", theme);
                BuildDecalAnchorBar(target, garment, d.parent);

                AddSlider("Decal Scale", 0.04f, 0.50f, false, Mathf.Clamp(d.scale, 0.04f, 0.50f), v => $"{v:0.00}", val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.scale = val; return cur; }));
                AddSlider("Offset X (Left / Right)", -0.35f, 0.35f, false, Mathf.Clamp(d.pos.x, -0.35f, 0.35f), v => $"{v * 100f:0.0}cm", val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.pos.x = val; return cur; }));
                AddSlider("Offset Y (Up / Down)", -0.35f, 0.35f, false, Mathf.Clamp(d.pos.y, -0.35f, 0.35f), v => $"{v * 100f:0.0}cm", val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.pos.y = val; return cur; }));
                AddSlider("Offset Z (Front / Back)", -0.30f, 0.30f, false, Mathf.Clamp(d.pos.z, -0.30f, 0.30f), v => $"{v * 100f:0.0}cm", val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.pos.z = val; return cur; }));
                AddSlider("Yaw (Wrap Around)", -180f, 180f, false, Mathf.Clamp(d.yaw, -180f, 180f), v => $"{Mathf.RoundToInt(v)}°", val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.yaw = val; return cur; }));
                AddSlider("Pitch (Tilt Forward/Back)", -90f, 90f, false, Mathf.Clamp(d.pitch, -90f, 90f), v => $"{Mathf.RoundToInt(v)}°", val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.pitch = val; return cur; }));
                AddSlider("Roll (Spin)", -180f, 180f, false, Mathf.Clamp(d.roll, -180f, 180f), v => $"{Mathf.RoundToInt(v)}°", val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.roll = val; return cur; }));

                CustomizerUIFactory.AddSectionHeader(contentContainer, "Decal Color", theme);
                BuildSwatchGrid(d.color, col => { ApplyDecalMutation(target, garment, activeDecalIndex, cur => { col.a = 1f; cur.color = col; return cur; }); RebuildActiveTabContent(); });
            }
            else
            {
                CustomizerUIFactory.AddSectionMessage(contentContainer, "Tap '+ Add' or click any sticker below to place a decal.", theme);
            }

            var decals = new List<TexturePackage>();
            foreach (TexturePackage p in GetTexturePackages())
                if (p != null && p.type == TextureType.Decal && p.texture != null) decals.Add(p);

            if (decals.Count > 0)
            {
                CustomizerUIFactory.AddSectionHeader(contentContainer, "Decal Stickers", theme);
                CreateTexturePackageGrid(decals, activeDecalTex, pkg =>
                {
                    if (garment.decalDatas == null || garment.decalDatas.Count == 0) { garment.AddDecal(); activeDecalIndex = 0; }
                    ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.decal = pkg.texture.name; cur.decalTexture = pkg.texture; if (cur.scale < 0.05f) cur.scale = 0.18f; cur.color.a = 1f; return cur; });
                    RebuildActiveTabContent();
                });
            }
        }

        private void BuildGarmentColorTab(OutfitSystem target)
        {
            UIThemeSettings theme = ActiveTheme;
            Outfit editTarget = ResolveEditableGarment(target);
            if (editTarget == null) { CustomizerUIFactory.AddSectionMessage(contentContainer, "Select a clothing, hair, or accessory item on Wardrobe to edit colors.", theme); return; }

            var channels = CollectChannels(editTarget, wantSkinChannels: false);
            int editCh = owner != null ? owner.ActiveClothChannel : 1;
            if (!channels.Exists(c => c.num == editCh)) editCh = channels[0].num;
            string chLabel = channels.Find(c => c.num == editCh).label;

            CustomizerUIFactory.AddSectionHeader(contentContainer, $"Garment: {CustomizerUIFactory.CleanDisplayName(editTarget.name)} ({chLabel})", theme);
            if (channels.Count > 1)
                BuildChannelSelectorGrid(channels, editCh, num => { owner?.SelectClothingChannel(num); RebuildActiveTabContent(); });

            Color cur = editTarget.GetColor(editCh);
            BuildHSVSlidersSection(editTarget, editCh, chLabel, cur);
            CustomizerUIFactory.AddSectionHeader(contentContainer, $"Quick Swatches ({chLabel})", theme);
            BuildSwatchGrid(cur, col => { col.a = 1f; editTarget.SetColor(col, editCh, invokeEvent: true); RebuildActiveTabContent(); });
        }

        private void BuildSkinToneTab(OutfitSystem target)
        {
            UIThemeSettings theme = ActiveTheme;
            Outfit editTarget = ResolveSkinHeadTarget(target);
            if (editTarget == null) { CustomizerUIFactory.AddSectionMessage(contentContainer, "No Head or Body skin outfit loaded.", theme); return; }

            var channels = CollectChannels(editTarget, wantSkinChannels: true);
            if (!channels.Exists(c => c.num == activeSkinMixChannel)) activeSkinMixChannel = channels[0].num;
            string chLabel = channels.Find(c => c.num == activeSkinMixChannel).label;

            CustomizerUIFactory.AddSectionHeader(contentContainer, "Skin, Eye Sclera & Tongue Parts", theme);
            BuildChannelSelectorGrid(channels, activeSkinMixChannel, num => { activeSkinMixChannel = num; RebuildActiveTabContent(); });

            Color cur = editTarget.GetColor(activeSkinMixChannel);
            BuildHSVSlidersSection(editTarget, activeSkinMixChannel, chLabel, cur);

            bool useSkinPalette = chLabel.IndexOf("Sclera", StringComparison.OrdinalIgnoreCase) < 0 && chLabel.IndexOf("Tongue", StringComparison.OrdinalIgnoreCase) < 0;
            CustomizerUIFactory.AddSectionHeader(contentContainer, $"Quick Swatches ({chLabel})", theme);
            BuildSwatchGrid(cur, col => { col.a = 1f; editTarget.SetColor(col, activeSkinMixChannel, invokeEvent: true); RebuildActiveTabContent(); }, useSkinPalette);
        }

        private void BuildHSVSlidersSection(Outfit editTarget, int editChannel, string label, Color current)
        {
            Color.RGBToHSV(current, out float h, out float s, out float v);
            GameObject preview = CustomizerUIFactory.CreateUIBox("ColorPreview", contentContainer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, current);
            preview.AddComponent<LayoutElement>().preferredHeight = 32f;
            Image prevImg = preview.GetComponent<Image>();

            void ApplyHSV()
            {
                Color c = Color.HSVToRGB(h, s, v);
                c.a = 1f; prevImg.color = c;
                editTarget.SetColor(c, editChannel, invokeEvent: true);
            }

            AddSlider($"{label} Hue", 0f, 1f, false, h, val => $"{Mathf.RoundToInt(val * 360f)}°", val => { h = val; ApplyHSV(); });
            AddSlider($"{label} Saturation", 0f, 1f, false, s, val => $"{Mathf.RoundToInt(val * 100f)}%", val => { s = val; ApplyHSV(); });
            AddSlider($"{label} Brightness", 0.05f, 1f, false, Mathf.Max(0.05f, v), val => $"{Mathf.RoundToInt(val * 100f)}%", val => { v = val; ApplyHSV(); });
        }

        private void AddSlider(string label, float min, float max, bool whole, float initial, Func<float, string> fmt, Action<float> onChanged)
        {
            UIThemeSettings theme = ActiveTheme;
            Color fill = owner != null ? owner.ActiveHighlightColor : theme.buttonActiveColor;
            CustomizerUIFactory.CreateLabeledSliderCard(contentContainer, label, min, max, whole, initial, fill, theme, out _, fmt, onChanged, verticalCardRow: true);
        }

        private static Outfit ResolveSkinHeadTarget(OutfitSystem target)
        {
            Outfit head = target.GetOutfit("Head");
            if (head != null) return head;
            Outfit body = target.GetOutfit("Body");
            return (body != null && body.inheritColor != null) ? (target.GetOutfit(body.inheritColor) ?? body) : body;
        }

        private Outfit ResolveEditableGarment(OutfitSystem target)
        {
            Outfit TryNonSkin(Outfit cand)
            {
                if (cand == null) return null;
                if (cand.inheritColor != null) cand = target.GetOutfit(cand.inheritColor) ?? cand;
                return CollectChannels(cand, wantSkinChannels: false, injectFallbackMain: false).Count > 0 ? cand : null;
            }

            if (owner != null && TryNonSkin(target.GetOutfit(owner.ActiveCategory)) is Outfit o) return o;
            foreach (string fb in new[] { "Top", "Overall", "Bottom", "Feet", "HairFront" })
                if (TryNonSkin(target.GetOutfit(fb)) is Outfit f) return f;
            return null;
        }

        private static List<(int num, string label)> CollectChannels(Outfit garment, bool wantSkinChannels, bool injectFallbackMain = true)
        {
            var result = new List<(int, string)>();
            if (garment != null && garment.ColorChannels != null)
            {
                for (int i = 0; i < garment.ColorChannels.Length; i++)
                {
                    string ch = garment.ColorChannels[i];
                    if (string.IsNullOrWhiteSpace(ch)) continue;
                    bool isSkin = WardrobePanelController.IsSkinOrHeadDetailChannel(ch);
                    if (isSkin == wantSkinChannels) result.Add((i + 1, ch.Trim()));
                }
            }
            if (result.Count == 0)
            {
                if (wantSkinChannels)
                {
                    result.Add((1, "Skin Tone")); result.Add((2, "Shade")); result.Add((3, "Highlights"));
                    result.Add((4, "Sclera")); result.Add((5, "Sclera Edge")); result.Add((6, "Tongue"));
                }
                else if (injectFallbackMain && !(garment != null && garment.Type != null && (garment.Type.name is "Head" or "Body" or "BodyType")))
                {
                    result.Add((1, "Main"));
                }
            }
            return result;
        }

        private void BuildChannelSelectorGrid(List<(int num, string label)> channels, int activeCh, Action<int> onSelect)
        {
            UIThemeSettings theme = ActiveTheme;
            Color activeCol = owner != null ? owner.ActiveHighlightColor : theme.buttonActiveColor;
            Color inactiveCol = owner != null ? owner.InactiveButtonColor : theme.buttonNormalColor;
            Transform grid = CreateFixedGrid("ChannelSelectorGrid", 3, new Vector2(188f, 36f));

            foreach (var ch in channels)
            {
                int captured = ch.num;
                Button btn = CustomizerUIFactory.CreateStyledButton(grid, $"MixCh_{captured}_{ch.label}", ch.label, captured == activeCh ? activeCol : inactiveCol, 14f, theme, 36f);
                btn.onClick.AddListener(() => onSelect?.Invoke(captured));
            }
        }

        private void BuildTargetGarmentBar(List<(string category, string label, Outfit outfit)> targets, string activeCat, Action<string> onSelect)
        {
            UIThemeSettings theme = ActiveTheme;
            Color activeCol = owner != null ? owner.ActiveHighlightColor : theme.buttonActiveColor;
            Color inactiveCol = owner != null ? owner.InactiveButtonColor : theme.buttonNormalColor;
            Transform grid = CreateFixedGrid("TargetGarmentGrid", 5, new Vector2(114f, 36f));

            foreach (var t in targets)
            {
                string cat = t.category;
                Button btn = CustomizerUIFactory.CreateStyledButton(grid, $"Target_{cat}", t.label,
                    string.Equals(cat, activeCat, StringComparison.OrdinalIgnoreCase) ? activeCol : inactiveCol, 14f, theme, 36f);
                btn.onClick.AddListener(() => onSelect?.Invoke(cat));
            }
        }

        private void BuildPatternChannelBar(Outfit garment)
        {
            UIThemeSettings theme = ActiveTheme;
            Color activeCol = owner != null ? owner.ActiveHighlightColor : theme.buttonActiveColor;
            Color inactiveCol = owner != null ? owner.InactiveButtonColor : theme.buttonNormalColor;

            GameObject row = new GameObject("PatternChannelBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(contentContainer, false);
            row.GetComponent<LayoutElement>().preferredHeight = 36f;
            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f; hlg.childControlWidth = true; hlg.childControlHeight = true; hlg.childForceExpandWidth = true;

            int chCount = Mathf.Clamp(garment.ColorChannels != null && garment.ColorChannels.Length > 0 ? garment.ColorChannels.Length : 3, 1, 3);
            activePatternColorChannel = Mathf.Clamp(activePatternColorChannel, 1, chCount);

            for (int ch = 1; ch <= chCount; ch++)
            {
                int cap = ch;
                Button btn = CustomizerUIFactory.CreateStyledButton(row.transform, $"PatCh_{cap}", $"Color {cap}", activePatternColorChannel == cap ? activeCol : inactiveCol, 14f, theme, 36f);
                btn.onClick.AddListener(() => { activePatternColorChannel = cap; RebuildActiveTabContent(); });
            }
        }

        private void BuildDecalAnchorBar(OutfitSystem target, Outfit garment, string activeBone)
        {
            Dictionary<string, Transform> bones = target.GetBones();
            if (bones == null || bones.Count == 0) return;

            UIThemeSettings theme = ActiveTheme;
            Color activeCol = owner != null ? owner.ActiveHighlightColor : theme.buttonActiveColor;
            Color inactiveCol = owner != null ? owner.InactiveButtonColor : theme.buttonNormalColor;
            Transform grid = CreateFixedGrid("DecalAnchorGrid", 5, new Vector2(114f, 34f));

            foreach (var preset in DecalAnchorPresets)
            {
                if (!bones.ContainsKey(preset.boneKey)) continue;
                string bk = preset.boneKey;
                Button btn = CustomizerUIFactory.CreateStyledButton(grid, $"Anchor_{bk}", preset.label,
                    string.Equals(activeBone, bk, StringComparison.OrdinalIgnoreCase) ? activeCol : inactiveCol, 14f, theme, 34f);
                btn.onClick.AddListener(() => { ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.parent = bk; return cur; }); RebuildActiveTabContent(); });
            }
        }

        private void BuildSwatchGrid(Color activeColor, Action<Color> onPick, bool useSkinSwatches = false)
        {
            Transform grid = CreateFixedGrid("Page2Swatches", 9, new Vector2(60f, 32f));
            Color activeCol = owner != null ? owner.ActiveHighlightColor : ActiveTheme.buttonActiveColor;
            var presets = owner != null ? (useSkinSwatches ? owner.SkinColorSwatches : owner.ClothingColorSwatches) : null;

            if (presets != null && presets.Count > 0)
            {
                foreach (var sw in presets) AddSwatchTile(grid, sw.color, activeColor, activeCol, onPick);
            }
            else
            {
                foreach (Color c in FallbackColorSwatches) AddSwatchTile(grid, c, activeColor, activeCol, onPick);
            }
        }

        private static void AddSwatchTile(Transform parent, Color c, Color cur, Color hl, Action<Color> onPick)
        {
            Button btn = CustomizerUIFactory.CreateColorSwatchButton(parent, "Swatch", c, out Image outline, addLayoutElement: false, borderThickness: 3f);
            bool close = (Mathf.Abs(c.r - cur.r) + Mathf.Abs(c.g - cur.g) + Mathf.Abs(c.b - cur.b)) < 0.08f;
            outline.color = close ? hl : new Color(1f, 1f, 1f, 0.25f);
            btn.onClick.AddListener(() => onPick?.Invoke(c));
        }

        private Transform CreateFixedGrid(string name, int cols, Vector2 cellSize)
        {
            GameObject gridObj = new GameObject(name, typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            gridObj.transform.SetParent(contentContainer, false);
            GridLayoutGroup grid = gridObj.GetComponent<GridLayoutGroup>();
            grid.cellSize = cellSize; grid.spacing = new Vector2(6f, 6f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount; grid.constraintCount = cols;
            grid.childAlignment = TextAnchor.UpperLeft;
            gridObj.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return gridObj.transform;
        }

        private void CreateTexturePackageGrid(List<TexturePackage> packages, Texture activeTex, Action<TexturePackage> onSelect)
        {
            UIThemeSettings theme = ActiveTheme;
            Transform grid = CreateFixedGrid("TexPkgGrid", 5, new Vector2(114f, 94f));
            Color activeCol = theme.GetButtonColor(owner != null ? owner.ActiveHighlightColor : theme.buttonActiveColor);
            Color tileBg = theme.GetButtonColor(owner != null ? owner.InactiveButtonColor : theme.buttonNormalColor);

            foreach (TexturePackage pkg in packages)
            {
                bool isSel = activeTex != null && pkg.texture == activeTex;
                Color bg = isSel ? activeCol : tileBg;
                GameObject tile = CustomizerUIFactory.CreateUIBox($"Tex_{pkg.name}", grid, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, bg);
                Button btn = tile.AddComponent<Button>();

                Sprite spr = pkg.icon;
                if (spr == null && pkg.texture is Texture2D t2d)
                    spr = Sprite.Create(t2d, new Rect(0f, 0f, t2d.width, t2d.height), new Vector2(0.5f, 0.5f));

                if (spr != null)
                {
                    GameObject iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                    iconGo.transform.SetParent(tile.transform, false);
                    RectTransform ir = iconGo.GetComponent<RectTransform>();
                    ir.anchorMin = new Vector2(0.08f, 0.24f); ir.anchorMax = new Vector2(0.92f, 0.94f);
                    ir.offsetMin = Vector2.zero; ir.offsetMax = Vector2.zero;
                    Image img = iconGo.GetComponent<Image>(); img.sprite = spr; img.preserveAspect = true; img.raycastTarget = false;
                }

                TMP_Text lbl = CustomizerUIFactory.CreateTMPText(tile.transform, PrettifyKey(pkg.name), 14f, theme.buttonFontStyle, theme, bg, theme.primaryTextColor);
                lbl.rectTransform.anchorMin = Vector2.zero; lbl.rectTransform.anchorMax = new Vector2(1f, spr != null ? 0.24f : 1f);
                lbl.rectTransform.offsetMin = new Vector2(3f, 2f); lbl.rectTransform.offsetMax = new Vector2(-3f, -2f);

                TexturePackage captured = pkg;
                btn.onClick.AddListener(() => onSelect?.Invoke(captured));
                CustomizerUIFactory.RegisterADA(tile, PrettifyKey(pkg.name), "Apply texture overlay");
            }
        }

        private List<(string category, string label, Outfit outfit)> CollectEditableTargets(OutfitSystem target, bool forPatterns)
        {
            var result = new List<(string, string, Outfit)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAdd(string cat)
            {
                if (string.IsNullOrEmpty(cat) || !seen.Add(cat)) return;
                Outfit o = target.GetOutfit(cat);
                if (o == null || (forPatterns && !o.supportPatterns) || (!forPatterns && !o.supportDecals)) return;
                string label = string.Equals(cat, "Feet", StringComparison.OrdinalIgnoreCase) ? "Shoes" : (string.Equals(cat, "BodyType", StringComparison.OrdinalIgnoreCase) ? "Body" : cat);
                result.Add((cat, label, o));
            }

            if (owner != null) TryAdd(owner.ActiveCategory);
            foreach (string c in EditableOutfitCategoriesOrder) TryAdd(c);
            return result;
        }

        private static Outfit SelectEditableTarget(List<(string category, string label, Outfit outfit)> targets, ref string selectedCat, string preferredCat)
        {
            foreach (var t in targets) if (string.Equals(t.category, selectedCat, StringComparison.OrdinalIgnoreCase)) return t.outfit;
            foreach (var t in targets) if (string.Equals(t.category, preferredCat, StringComparison.OrdinalIgnoreCase)) { selectedCat = t.category; return t.outfit; }
            selectedCat = targets[0].category;
            return targets[0].outfit;
        }

        private static void ApplyDecalMutation(OutfitSystem target, Outfit garment, int index, Func<DecalData, DecalData> mutator)
        {
            if (target == null || garment == null || !garment.GetDecal(index, out DecalData cur)) return;
            cur = mutator != null ? mutator(cur) : cur;

            var bones = target.GetBones();
            if (bones != null && bones.Count > 0 && (string.IsNullOrEmpty(cur.parent) || !bones.ContainsKey(cur.parent)))
                cur.parent = bones.ContainsKey("spine_04") ? "spine_04" : "pelvis";

            if (cur.scale < 0.04f) cur.scale = 0.15f;
            cur.color.a = 1f;
            garment.SetDecal(cur, index);
        }

        private List<TexturePackage> CollectPatternPackages(Outfit garment)
        {
            var matching = new List<TexturePackage>();
            var all = new List<TexturePackage>();
            foreach (TexturePackage p in GetTexturePackages())
            {
                if (p == null || p.type != TextureType.Pattern || p.texture == null) continue;
                all.Add(p);
                if (string.IsNullOrEmpty(p.catagory) || garment == null || string.IsNullOrEmpty(garment.TextureCatagory) ||
                    string.Equals(p.catagory, garment.TextureCatagory, StringComparison.OrdinalIgnoreCase))
                    matching.Add(p);
            }
            return matching.Count > 0 ? matching : all;
        }

        private TexturePackage FindMatchingTexturePackage(Texture tex, TextureType type)
        {
            if (tex == null) return null;
            foreach (TexturePackage p in GetTexturePackages())
                if (p != null && p.type == type && p.texture == tex) return p;
            return null;
        }

        private TexturePackage[] GetTexturePackages() => cachedTexturePackages ??= Resources.LoadAll<TexturePackage>("");

        private static List<BodyShapeModifier> CollectMods(OutfitSystem target, bool isHead)
        {
            var result = new List<BodyShapeModifier>();
            var mods = target.GetMods();
            if (mods == null) return result;
            foreach (var mod in mods.Values)
                if (mod != null && string.Equals(mod.sorting, "Head", StringComparison.OrdinalIgnoreCase) == isHead) result.Add(mod);
            result.Sort((a, b) => string.Compare(a.shapeName, b.shapeName, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        private static string PrettifyKey(string raw) => string.IsNullOrEmpty(raw) ? string.Empty : raw.Replace("Pattern_", string.Empty).Replace("Decal_", string.Empty).Replace('_', ' ').Trim();
    }
}
