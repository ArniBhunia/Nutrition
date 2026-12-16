using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Builds and drives Page 2 ("Customize+") inside PresetOutfitCarouselCustomizer:
    /// Modular Body Shapes, Face Shapes, Bone Modifiers, Patterns, Decals, and HSV Color sliders,
    /// replacing BoZo's legacy CharacterCreator slider panels in a compact toggleable page.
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

        private readonly List<(SlidersTab tab, Button btn, Image bg)> subTabButtons =
            new List<(SlidersTab, Button, Image)>();

        private PresetOutfitCarouselCustomizer owner;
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
        {
            "Top", "Overall", "Bottom", "Feet", "Socks", "Leggings",
            "Hat", "Gloves", "HairFront", "HairBack", "Head", "Body"
        };

        private static readonly (string boneKey, string label)[] DecalAnchorPresets =
        {
            ("spine_04", "Chest"),
            ("spine_02", "Waist"),
            ("pelvis", "Hips"),
            ("head", "Head"),
            ("upperarm_l", "L Arm"),
            ("upperarm_r", "R Arm"),
            ("thigh_l", "L Leg"),
            ("thigh_r", "R Leg")
        };

        private static readonly Color[] FallbackColorSwatches =
        {
            new Color(0.95f, 0.95f, 0.96f),
            new Color(0.62f, 0.64f, 0.68f),
            new Color(0.14f, 0.14f, 0.16f),
            new Color(0.76f, 0.20f, 0.22f),
            new Color(0.88f, 0.66f, 0.22f),
            new Color(0.18f, 0.45f, 0.30f),
            new Color(0.17f, 0.52f, 0.56f),
            new Color(0.31f, 0.50f, 0.74f),
            new Color(0.58f, 0.48f, 0.78f)
        };

        public void Initialize(
            PresetOutfitCarouselCustomizer customizerOwner,
            Transform tabsParent,
            Transform listContentParent,
            ScrollRect listScroll)
        {
            owner = customizerOwner;
            subTabsContainer = tabsParent;
            contentContainer = listContentParent;
            contentScrollRect = listScroll;

            EnsureValidActiveTab();
            RebuildSubTabs();
        }

        public bool HasAnySectionEnabled =>
            showBodySection || showFaceSection || showPatternsSection || showDecalsSection || showGarmentColorSection || showSkinToneSection;

        public bool IsEditingSkinToneSection =>
            showSkinToneSection && activeTab == SlidersTab.SkinTone;

        public void SetSectionToggles(bool body, bool face, bool patterns, bool decals, bool colorMix)
        {
            showBodySection = body;
            showFaceSection = face;
            showPatternsSection = patterns;
            showDecalsSection = decals;
            showGarmentColorSection = colorMix;
            showSkinToneSection = colorMix;
            EnsureValidActiveTab();
            if (subTabsContainer != null)
                RebuildSubTabs();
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
            ClearChildren(contentContainer);

            OutfitSystem target = owner != null ? owner.SelectedPreviewCharacter : null;
            if (target == null)
            {
                AddSectionMessage("Loading character...");
                return;
            }

            switch (activeTab)
            {
                case SlidersTab.Body:
                    BuildBodyTab(target);
                    break;
                case SlidersTab.Face:
                    BuildFaceTab(target);
                    break;
                case SlidersTab.Patterns:
                    BuildPatternsTab(target);
                    break;
                case SlidersTab.Decals:
                    BuildDecalsTab(target);
                    break;
                case SlidersTab.GarmentColor:
                    BuildGarmentColorTab(target);
                    break;
                case SlidersTab.SkinTone:
                    BuildSkinToneTab(target);
                    break;
            }

            if (contentScrollRect != null)
                contentScrollRect.verticalNormalizedPosition = 1f;
        }

        public void RebuildSubTabs()
        {
            if (subTabsContainer == null) return;
            ClearChildren(subTabsContainer);
            subTabButtons.Clear();

            AddSubTabIfEnabled(showBodySection, SlidersTab.Body, "Body", 64f);
            AddSubTabIfEnabled(showFaceSection, SlidersTab.Face, "Face", 64f);
            AddSubTabIfEnabled(showPatternsSection, SlidersTab.Patterns, "Patterns", 86f);
            AddSubTabIfEnabled(showDecalsSection, SlidersTab.Decals, "Decals", 76f);
            AddSubTabIfEnabled(showGarmentColorSection, SlidersTab.GarmentColor, "Edit Garment Color", 154f);
            AddSubTabIfEnabled(showSkinToneSection, SlidersTab.SkinTone, "Edit Skin Tone", 136f);

            RefreshSubTabHighlights();
        }

        private void AddSubTabIfEnabled(bool enabled, SlidersTab tab, string label, float preferredWidth)
        {
            if (!enabled) return;
            UIThemeSettings theme = ActiveTheme;
            Color bgCol = owner != null ? owner.InactiveButtonColor : theme.buttonNormalColor;
            Button btn = CreateActionButton(subTabsContainer, $"SubTab_{label}", label, bgCol, 15f, 36f);
            LayoutElement le = btn.GetComponent<LayoutElement>();
            le.preferredWidth = preferredWidth;
            le.flexibleWidth = 1f;
            Image bg = btn.GetComponent<Image>();
            btn.onClick.AddListener(() => SelectTab(tab));
            RegisterADA(btn.gameObject, $"Customize Tab: {label}", $"Open {label}", "Button");
            subTabButtons.Add((tab, btn, bg));
        }

        private void RefreshSubTabHighlights()
        {
            UIThemeSettings theme = ActiveTheme;
            Color activeCol = theme.GetButtonColor(owner != null ? owner.ActiveHighlightColor : theme.buttonActiveColor);
            Color inactiveCol = theme.GetButtonColor(owner != null ? owner.InactiveButtonColor : theme.buttonNormalColor);

            for (int i = 0; i < subTabButtons.Count; i++)
            {
                Button btn = subTabButtons[i].btn;
                if (btn != null)
                    theme.ApplyButtonStyle(btn, (subTabButtons[i].tab == activeTab) ? activeCol : inactiveCol, 15f);
            }
        }

        private void EnsureValidActiveTab()
        {
            if (IsTabEnabled(activeTab)) return;
            if (showBodySection) activeTab = SlidersTab.Body;
            else if (showFaceSection) activeTab = SlidersTab.Face;
            else if (showPatternsSection) activeTab = SlidersTab.Patterns;
            else if (showDecalsSection) activeTab = SlidersTab.Decals;
            else if (showGarmentColorSection) activeTab = SlidersTab.GarmentColor;
            else if (showSkinToneSection) activeTab = SlidersTab.SkinTone;
        }

        private bool IsTabEnabled(SlidersTab tab)
        {
            switch (tab)
            {
                case SlidersTab.Body: return showBodySection;
                case SlidersTab.Face: return showFaceSection;
                case SlidersTab.Patterns: return showPatternsSection;
                case SlidersTab.Decals: return showDecalsSection;
                case SlidersTab.GarmentColor: return showGarmentColorSection;
                case SlidersTab.SkinTone: return showSkinToneSection;
                default: return false;
            }
        }

        // ------------------------- BODY & FACE TABS -------------------------

        private void BuildBodyTab(OutfitSystem target)
        {
            AddResetRow(target, "Reset All Body & Face Morphs", () =>
            {
                target.ResetShapes();
                target.ResetBodyMods();
                RebuildActiveTabContent();
            });

            Dictionary<string, int> bodyShapes = target.GetBodyShapes();
            if (bodyShapes != null && bodyShapes.Count > 0)
            {
                AddSectionHeader("Body Blendshapes");
                foreach (string key in SortKeys(bodyShapes.Keys))
                    CreateBlendshapeSliderRow(target, key);
            }

            List<BodyShapeModifier> bodyMods = CollectMods(target, isHead: false);
            if (bodyMods.Count > 0)
            {
                AddSectionHeader("Body Proportions");
                for (int i = 0; i < bodyMods.Count; i++)
                    CreateModifierCards(target, bodyMods[i]);
            }

            if ((bodyShapes == null || bodyShapes.Count == 0) && bodyMods.Count == 0)
                AddSectionMessage("No body morphs found on this preset.");
        }

        private void BuildFaceTab(OutfitSystem target)
        {
            AddResetRow(target, "Reset All Face & Body Morphs", () =>
            {
                target.ResetShapes();
                target.ResetBodyMods();
                RebuildActiveTabContent();
            });

            Dictionary<string, int> faceShapes = target.GetFaceShapes();
            if (faceShapes != null && faceShapes.Count > 0)
            {
                AddSectionHeader("Face Blendshapes");
                foreach (string key in SortKeys(faceShapes.Keys))
                    CreateBlendshapeSliderRow(target, key);
            }

            List<BodyShapeModifier> faceMods = CollectMods(target, isHead: true);
            if (faceMods.Count > 0)
            {
                AddSectionHeader("Facial Bone Proportions");
                for (int i = 0; i < faceMods.Count; i++)
                    CreateModifierCards(target, faceMods[i]);
            }

            if ((faceShapes == null || faceShapes.Count == 0) && faceMods.Count == 0)
                AddSectionMessage("No face morphs found on this preset.");
        }

        private void CreateBlendshapeSliderRow(OutfitSystem target, string shapeKey)
        {
            float initial = Mathf.Clamp(target.GetShapeValue(shapeKey), 0f, 100f);
            string displayName = PrettifyKey(shapeKey);

            CreateSliderRow(
                displayName,
                0f, 100f, false, initial,
                v => $"{Mathf.RoundToInt(v)}%",
                val => target.SetShape(shapeKey, val));
        }

        private void CreateModifierCards(OutfitSystem target, BodyShapeModifier mod)
        {
            if (mod == null) return;
            string baseTitle = string.IsNullOrEmpty(mod.shapeName) ? mod.name : mod.shapeName;

            if (mod.useScale)
            {
                if (mod.linkScaleAxis)
                {
                    CreateSliderRow(
                        $"{baseTitle} Scale",
                        mod.scaleRange.x, mod.scaleRange.y, false, mod.scaleValue,
                        v => $"{v:0.00}x",
                        val => mod.SetScale(val, val, val, val));
                }
                else
                {
                    if (mod.useXScale)
                        CreateSliderRow($"{baseTitle} Width (X)", mod.scaleRange.x, mod.scaleRange.y, false, mod.xScaleValue,
                            v => $"{v:0.00}x", val => mod.SetScale(val, mod.yScaleValue, mod.zScaleValue, mod.scaleValue));
                    if (mod.useYScale)
                        CreateSliderRow($"{baseTitle} Height (Y)", mod.scaleRange.x, mod.scaleRange.y, false, mod.yScaleValue,
                            v => $"{v:0.00}x", val => mod.SetScale(mod.xScaleValue, val, mod.zScaleValue, mod.scaleValue));
                    if (mod.useZScale)
                        CreateSliderRow($"{baseTitle} Depth (Z)", mod.scaleRange.x, mod.scaleRange.y, false, mod.zScaleValue,
                            v => $"{v:0.00}x", val => mod.SetScale(mod.xScaleValue, mod.yScaleValue, val, mod.scaleValue));
                }
            }

            if (mod.usePosition)
            {
                if (mod.useXPos)
                    CreateSliderRow($"{baseTitle} Offset X", mod.posRange.x, mod.posRange.y, false, mod.xPosValue,
                        v => $"{v * 100f:0.0}cm", val => mod.SetPosition(val, mod.yPosValue, mod.zPosValue));
                if (mod.useYPos)
                    CreateSliderRow($"{baseTitle} Offset Y", mod.posRange.x, mod.posRange.y, false, mod.yPosValue,
                        v => $"{v * 100f:0.0}cm", val => mod.SetPosition(mod.xPosValue, val, mod.zPosValue));
                if (mod.useZPos)
                    CreateSliderRow($"{baseTitle} Offset Z", mod.posRange.x, mod.posRange.y, false, mod.zPosValue,
                        v => $"{v * 100f:0.0}cm", val => mod.SetPosition(mod.xPosValue, mod.yPosValue, val));
            }

            if (mod.useRotation)
            {
                CreateSliderRow(
                    $"{baseTitle} Angle",
                    mod.rotRange.x, mod.rotRange.y, false, mod.rotation,
                    v => $"{Mathf.RoundToInt(v)}°",
                    val => mod.SetRotation(val));
            }
        }

        // ------------------------- PATTERNS TAB -------------------------

        private void BuildPatternsTab(OutfitSystem target)
        {
            List<(string category, string label, Outfit outfit)> targets = CollectEditableTargets(target, forPatterns: true);
            if (targets.Count == 0)
            {
                AddSectionMessage("No equipped clothing or skin items support patterns.");
                return;
            }

            Outfit garment = SelectEditableTarget(targets, ref selectedPatternCategory, owner != null ? owner.ActiveCategory : null);
            AddSectionHeader("Select Garment For Pattern");
            BuildTargetGarmentBar(targets, selectedPatternCategory, cat =>
            {
                selectedPatternCategory = cat;
                RebuildActiveTabContent();
            });

            if (garment == null) return;

            Button clearBtn = CreateActionButton(contentContainer, "ClearPatternBtn", "None (Remove Pattern)", new Color(0.32f, 0.21f, 0.23f, 1f), 16f, 38f);
            clearBtn.onClick.AddListener(() =>
            {
                garment.SetPattern(null);
                garment.SetPatternSize(Vector2.zero);
                RebuildActiveTabContent();
            });
            RegisterADA(clearBtn.gameObject, "Remove Pattern", "Clear pattern from selected garment", "Button");

            Texture activePatTex = garment.GetPattern();
            TexturePackage activePkg = FindMatchingTexturePackage(activePatTex, TextureType.Pattern);
            float maxScaleX = (activePkg != null && activePkg.maxScale.x > 0f) ? activePkg.maxScale.x : 20f;
            float maxScaleY = (activePkg != null && activePkg.maxScale.y > 0f) ? activePkg.maxScale.y : 20f;

            if (activePatTex != null)
            {
                AddSectionHeader($"Active Pattern: {PrettifyKey(activePkg != null ? activePkg.name : activePatTex.name)}");

                Vector2 patSize = garment.patternSize;
                if (patSize.x <= 0.05f || patSize.y <= 0.05f)
                    patSize = new Vector2(Mathf.Clamp(4f, 0.5f, maxScaleX), Mathf.Clamp(4f, 0.5f, maxScaleY));

                CreateSliderRow("Pattern Tile X", 0.5f, maxScaleX, false, Mathf.Clamp(patSize.x, 0.5f, maxScaleX),
                    v => $"{v:0.0}x",
                    val =>
                    {
                        Vector2 cur = garment.patternSize == Vector2.zero ? patSize : garment.patternSize;
                        garment.SetPatternSize(new Vector2(val, cur.y > 0.05f ? cur.y : val));
                    });

                CreateSliderRow("Pattern Tile Y", 0.5f, maxScaleY, false, Mathf.Clamp(patSize.y, 0.5f, maxScaleY),
                    v => $"{v:0.0}x",
                    val =>
                    {
                        Vector2 cur = garment.patternSize == Vector2.zero ? patSize : garment.patternSize;
                        garment.SetPatternSize(new Vector2(cur.x > 0.05f ? cur.x : val, val));
                    });

                AddSectionHeader("Pattern Colors (Channels 1 - 3)");
                BuildPatternChannelBar(garment);
                Color curPatCol = garment.GetColor(activePatternColorChannel);
                BuildSwatchGrid(curPatCol, pickedCol =>
                {
                    garment.SetColor(pickedCol, activePatternColorChannel, invokeEvent: true);
                    RebuildActiveTabContent();
                });
            }
            else
            {
                AddSectionMessage("Tap a pattern swatch below to apply it to this garment.");
            }

            List<TexturePackage> matchingPatterns = CollectPatternPackages(garment);
            if (matchingPatterns.Count == 0)
            {
                AddSectionMessage("No Pattern packages found in Resources.");
                return;
            }

            AddSectionHeader($"Available Patterns ({CleanGarmentTitle(garment.name)})");
            CreateTexturePackageGrid(matchingPatterns, activePatTex, pkg =>
            {
                Vector2 curSize = garment.patternSize;
                bool hasValidSize = curSize.x >= 0.25f && curSize.y >= 0.25f;

                Vector2 targetSize;
                if (pkg.maxScale.x <= 0f || pkg.maxScale.y <= 0f)
                {
                    targetSize = Vector2.one;
                }
                else
                {
                    float defX = hasValidSize ? curSize.x : Mathf.Clamp(4f, 1f, pkg.maxScale.x);
                    float defY = hasValidSize ? curSize.y : Mathf.Clamp(4f, 1f, pkg.maxScale.y);
                    targetSize = new Vector2(Mathf.Clamp(defX, 0.5f, pkg.maxScale.x), Mathf.Clamp(defY, 0.5f, pkg.maxScale.y));
                }

                if (pkg.colors != null && pkg.colors.Length > 0)
                    garment.SetPattern(pkg.texture, pkg.colors);
                else
                    garment.SetPattern(pkg.texture);

                garment.SetPatternSize(targetSize);
                RebuildActiveTabContent();
            });
        }

        // ------------------------- DECALS TAB -------------------------

        private void BuildDecalsTab(OutfitSystem target)
        {
            List<(string category, string label, Outfit outfit)> targets = CollectEditableTargets(target, forPatterns: false);
            if (targets.Count == 0)
            {
                AddSectionMessage("No equipped clothing or skin items have decals enabled.");
                return;
            }

            Outfit garment = SelectEditableTarget(targets, ref selectedDecalCategory, owner != null ? owner.ActiveCategory : null);
            AddSectionHeader("Select Garment For Decals");
            BuildTargetGarmentBar(targets, selectedDecalCategory, cat =>
            {
                selectedDecalCategory = cat;
                activeDecalIndex = 0;
                RebuildActiveTabContent();
            });

            if (garment == null) return;

            int decalCount = garment.decalDatas != null ? garment.decalDatas.Count : 0;
            activeDecalIndex = decalCount > 0 ? Mathf.Clamp(activeDecalIndex, 0, decalCount - 1) : 0;

            GameObject bar = new GameObject("DecalActions", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            bar.transform.SetParent(contentContainer, false);
            LayoutElement barLE = bar.GetComponent<LayoutElement>();
            barLE.minHeight = 38f;
            barLE.preferredHeight = 38f;
            HorizontalLayoutGroup hlg = bar.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            Button addBtn = CreateActionButton(bar.transform, "AddDecalBtn", "+ Add", new Color(0.18f, 0.48f, 0.34f, 1f), 15f, 38f);
            addBtn.onClick.AddListener(() =>
            {
                garment.AddDecal();
                activeDecalIndex = Mathf.Max(0, garment.decalDatas.Count - 1);
                ApplyDecalMutation(target, garment, activeDecalIndex, null);
                RebuildActiveTabContent();
            });

            Button prevBtn = CreateActionButton(bar.transform, "PrevDecalBtn", "< Prev", new Color(0.20f, 0.25f, 0.34f, 1f), 14f, 38f);
            prevBtn.interactable = decalCount > 1;
            prevBtn.onClick.AddListener(() =>
            {
                if (garment.decalDatas == null || garment.decalDatas.Count == 0) return;
                activeDecalIndex = (activeDecalIndex - 1 + garment.decalDatas.Count) % garment.decalDatas.Count;
                RebuildActiveTabContent();
            });

            Button nextBtn = CreateActionButton(bar.transform, "NextDecalBtn", "Next >", new Color(0.20f, 0.25f, 0.34f, 1f), 14f, 38f);
            nextBtn.interactable = decalCount > 1;
            nextBtn.onClick.AddListener(() =>
            {
                if (garment.decalDatas == null || garment.decalDatas.Count == 0) return;
                activeDecalIndex = (activeDecalIndex + 1) % garment.decalDatas.Count;
                RebuildActiveTabContent();
            });

            Button remBtn = CreateActionButton(bar.transform, "RemoveDecalBtn", "Remove Last", new Color(0.36f, 0.21f, 0.23f, 1f), 14f, 38f);
            remBtn.interactable = decalCount > 0;
            remBtn.onClick.AddListener(() =>
            {
                if (garment.decalDatas != null && garment.decalDatas.Count > 0)
                {
                    garment.RemoveDecal();
                    activeDecalIndex = Mathf.Clamp(activeDecalIndex, 0, Mathf.Max(0, garment.decalDatas.Count - 1));
                    RebuildActiveTabContent();
                }
            });

            Texture activeDecalTex = null;
            if (decalCount == 0)
            {
                AddSectionMessage("Tap '+ Add' or click any sticker below to place a decal.");
            }
            else
            {
                DecalData d = garment.decalDatas[activeDecalIndex];
                activeDecalTex = d.decalTexture;

                AddSectionHeader($"Decal Slot {activeDecalIndex + 1} / {decalCount} - Anchor Bone");
                BuildDecalAnchorBar(target, garment, d.parent);

                CreateSliderRow("Decal Scale", 0.04f, 0.50f, false, Mathf.Clamp(d.scale, 0.04f, 0.50f),
                    v => $"{v:0.00}",
                    val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.scale = val; return cur; }));

                CreateSliderRow("Offset X (Left / Right)", -0.35f, 0.35f, false, Mathf.Clamp(d.pos.x, -0.35f, 0.35f),
                    v => $"{v * 100f:0.0}cm",
                    val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.pos.x = val; return cur; }));

                CreateSliderRow("Offset Y (Up / Down)", -0.35f, 0.35f, false, Mathf.Clamp(d.pos.y, -0.35f, 0.35f),
                    v => $"{v * 100f:0.0}cm",
                    val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.pos.y = val; return cur; }));

                CreateSliderRow("Offset Z (Front / Back)", -0.30f, 0.30f, false, Mathf.Clamp(d.pos.z, -0.30f, 0.30f),
                    v => $"{v * 100f:0.0}cm",
                    val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.pos.z = val; return cur; }));

                CreateSliderRow("Yaw (Wrap Around)", -180f, 180f, false, Mathf.Clamp(d.yaw, -180f, 180f),
                    v => $"{Mathf.RoundToInt(v)}°",
                    val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.yaw = val; return cur; }));

                CreateSliderRow("Pitch (Tilt Forward/Back)", -90f, 90f, false, Mathf.Clamp(d.pitch, -90f, 90f),
                    v => $"{Mathf.RoundToInt(v)}°",
                    val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.pitch = val; return cur; }));

                CreateSliderRow("Roll (Spin)", -180f, 180f, false, Mathf.Clamp(d.roll, -180f, 180f),
                    v => $"{Mathf.RoundToInt(v)}°",
                    val => ApplyDecalMutation(target, garment, activeDecalIndex, cur => { cur.roll = val; return cur; }));

                AddSectionHeader("Decal Color");
                BuildSwatchGrid(d.color, pickedCol =>
                {
                    ApplyDecalMutation(target, garment, activeDecalIndex, cur =>
                    {
                        pickedCol.a = 1f;
                        cur.color = pickedCol;
                        return cur;
                    });
                    RebuildActiveTabContent();
                });
            }

            TexturePackage[] packages = GetTexturePackages();
            var decals = new List<TexturePackage>();
            for (int i = 0; i < packages.Length; i++)
            {
                if (packages[i] != null && packages[i].type == TextureType.Decal && packages[i].texture != null)
                    decals.Add(packages[i]);
            }

            if (decals.Count > 0)
            {
                AddSectionHeader("Decal Stickers");
                CreateTexturePackageGrid(decals, activeDecalTex, pkg =>
                {
                    if (garment.decalDatas == null || garment.decalDatas.Count == 0)
                    {
                        garment.AddDecal();
                        activeDecalIndex = 0;
                    }

                    ApplyDecalMutation(target, garment, activeDecalIndex, cur =>
                    {
                        cur.decal = pkg.texture.name;
                        cur.decalTexture = pkg.texture;
                        if (cur.scale < 0.05f) cur.scale = 0.18f;
                        cur.color.a = 1f;
                        return cur;
                    });
                    RebuildActiveTabContent();
                });
            }
            else
            {
                AddSectionMessage("No Decal packages found in Resources.");
            }
        }

        // ------------------------- GARMENT COLOR & SKIN TONE TABS -------------------------

        private void BuildGarmentColorTab(OutfitSystem target)
        {
            Outfit editTarget = ResolveEditableGarment(target);
            if (editTarget == null)
            {
                AddSectionMessage("Select a clothing, hair, or accessory item on the Wardrobe page to edit garment colors.");
                return;
            }

            List<(int number, string label)> clothChannels = CollectNonSkinChannels(editTarget);
            int editChannel = owner != null ? owner.ActiveClothChannel : 1;
            if (!clothChannels.Exists(c => c.number == editChannel))
                editChannel = clothChannels[0].number;

            string editChannelLabel = FindChannelLabel(clothChannels, editChannel);
            AddSectionHeader($"Garment: {CleanGarmentTitle(editTarget.name)} ({editChannelLabel})");
            if (clothChannels.Count > 1)
            {
                BuildChannelSelectorGrid(clothChannels, editChannel, chNum =>
                {
                    owner?.SelectClothingChannel(chNum);
                    RebuildActiveTabContent();
                });
            }

            Color current = editTarget.GetColor(editChannel);
            BuildHSVSlidersSection(editTarget, editChannel, editChannelLabel, current);

            AddSectionHeader($"Quick Swatches ({editChannelLabel})");
            BuildSwatchGrid(current, pickedCol =>
            {
                pickedCol.a = 1f;
                editTarget.SetColor(pickedCol, editChannel, invokeEvent: true);
                RebuildActiveTabContent();
            }, useSkinSwatches: false);
        }

        private void BuildSkinToneTab(OutfitSystem target)
        {
            Outfit editTarget = ResolveSkinHeadMixTarget(target);
            if (editTarget == null)
            {
                AddSectionMessage("No Head or Body skin outfit loaded on this preset.");
                return;
            }

            List<(int number, string label)> skinChannels = CollectSkinHeadDetailChannels(editTarget);
            if (!skinChannels.Exists(c => c.number == activeSkinMixChannel))
                activeSkinMixChannel = skinChannels[0].number;

            string editChannelLabel = FindChannelLabel(skinChannels, activeSkinMixChannel);
            AddSectionHeader("Skin, Eye Sclera & Tongue Parts");
            BuildChannelSelectorGrid(skinChannels, activeSkinMixChannel, chNum =>
            {
                activeSkinMixChannel = chNum;
                RebuildActiveTabContent();
            });

            Color current = editTarget.GetColor(activeSkinMixChannel);
            BuildHSVSlidersSection(editTarget, activeSkinMixChannel, editChannelLabel, current);

            bool useSkinPalette =
                editChannelLabel.IndexOf("Sclera", StringComparison.OrdinalIgnoreCase) < 0 &&
                editChannelLabel.IndexOf("Tongue", StringComparison.OrdinalIgnoreCase) < 0;

            AddSectionHeader($"Quick Swatches ({editChannelLabel})");
            BuildSwatchGrid(current, pickedCol =>
            {
                pickedCol.a = 1f;
                editTarget.SetColor(pickedCol, activeSkinMixChannel, invokeEvent: true);
                RebuildActiveTabContent();
            }, useSkinPalette);
        }

        private static string FindChannelLabel(List<(int number, string label)> channels, int channelNumber)
        {
            for (int i = 0; i < channels.Count; i++)
            {
                if (channels[i].number == channelNumber)
                    return channels[i].label;
            }
            return "Main";
        }

        private void BuildHSVSlidersSection(Outfit editTarget, int editChannel, string editChannelLabel, Color current)
        {
            Color.RGBToHSV(current, out float h, out float s, out float v);

            GameObject preview = CreateUIBox("ColorPreview", contentContainer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, current);
            LayoutElement prevLE = preview.AddComponent<LayoutElement>();
            prevLE.minHeight = 32f;
            prevLE.preferredHeight = 32f;
            Image prevImg = preview.GetComponent<Image>();

            void ApplyHSV()
            {
                Color newCol = Color.HSVToRGB(h, s, v);
                newCol.a = 1f;
                prevImg.color = newCol;
                editTarget.SetColor(newCol, editChannel, invokeEvent: true);
            }

            CreateSliderRow($"{editChannelLabel} Hue", 0f, 1f, false, h, val => $"{Mathf.RoundToInt(val * 360f)}°", val => { h = val; ApplyHSV(); });
            CreateSliderRow($"{editChannelLabel} Saturation", 0f, 1f, false, s, val => $"{Mathf.RoundToInt(val * 100f)}%", val => { s = val; ApplyHSV(); });
            CreateSliderRow($"{editChannelLabel} Brightness", 0.05f, 1f, false, Mathf.Max(0.05f, v), val => $"{Mathf.RoundToInt(val * 100f)}%", val => { v = val; ApplyHSV(); });
        }

        // ------------------------- UI PRIMITIVES -------------------------

        private static Outfit ResolveSkinHeadMixTarget(OutfitSystem target)
        {
            if (target == null) return null;
            Outfit head = target.GetOutfit("Head");
            if (head != null) return head;

            Outfit body = target.GetOutfit("Body");
            if (body != null && body.inheritColor != null)
            {
                Outfit inherited = target.GetOutfit(body.inheritColor);
                if (inherited != null) return inherited;
            }
            return body;
        }

        private static List<(int number, string label)> CollectSkinHeadDetailChannels(Outfit skinHead)
        {
            var result = new List<(int, string)>();
            if (skinHead != null && skinHead.ColorChannels != null)
            {
                for (int i = 0; i < skinHead.ColorChannels.Length; i++)
                {
                    string ch = skinHead.ColorChannels[i];
                    if (string.IsNullOrWhiteSpace(ch)) continue;
                    string trimmed = ch.Trim();
                    if (PresetOutfitCarouselCustomizer.IsSkinOrHeadDetailChannel(trimmed))
                        result.Add((i + 1, trimmed));
                }
            }

            if (result.Count == 0)
            {
                result.Add((1, "Skin Tone"));
                result.Add((2, "Shade"));
                result.Add((3, "Highlights"));
                result.Add((4, "Sclera"));
                result.Add((5, "Sclera Edge"));
                result.Add((6, "Tongue"));
            }
            return result;
        }

        private static List<(int number, string label)> CollectNonSkinChannels(Outfit garment)
        {
            var result = new List<(int, string)>();
            if (garment != null && garment.ColorChannels != null)
            {
                for (int i = 0; i < garment.ColorChannels.Length; i++)
                {
                    string ch = garment.ColorChannels[i];
                    if (string.IsNullOrWhiteSpace(ch)) continue;
                    string trimmed = ch.Trim();
                    if (PresetOutfitCarouselCustomizer.IsSkinOrHeadDetailChannel(trimmed)) continue;
                    result.Add((i + 1, trimmed));
                }
            }

            if (result.Count == 0)
                result.Add((1, "Main"));
            return result;
        }

        private static bool HasOnlySkinOrHeadDetailChannels(Outfit garment)
        {
            if (garment == null) return true;
            if (garment.ColorChannels == null || garment.ColorChannels.Length == 0)
            {
                string typeName = garment.Type != null ? garment.Type.name : string.Empty;
                return string.Equals(typeName, "Head", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(typeName, "Body", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(typeName, "BodyType", StringComparison.OrdinalIgnoreCase);
            }

            for (int i = 0; i < garment.ColorChannels.Length; i++)
            {
                string ch = garment.ColorChannels[i];
                if (!string.IsNullOrWhiteSpace(ch) && !PresetOutfitCarouselCustomizer.IsSkinOrHeadDetailChannel(ch))
                    return false;
            }
            return true;
        }

        private void BuildChannelSelectorGrid(List<(int number, string label)> channels, int activeCh, Action<int> onSelect)
        {
            Color activeCol = owner != null ? owner.ActiveHighlightColor : new Color(0.22f, 0.54f, 0.92f, 1f);
            Color inactiveCol = owner != null ? owner.InactiveButtonColor : new Color(0.18f, 0.21f, 0.27f, 1f);

            GameObject gridObj = new GameObject("ChannelSelectorGrid", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            gridObj.transform.SetParent(contentContainer, false);

            GridLayoutGroup grid = gridObj.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(188f, 36f);
            grid.spacing = new Vector2(6f, 6f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 3;
            grid.childAlignment = TextAnchor.UpperLeft;

            ContentSizeFitter csf = gridObj.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            for (int i = 0; i < channels.Count; i++)
            {
                int chNum = channels[i].number;
                string lbl = channels[i].label;
                bool isSel = chNum == activeCh;
                Button btn = CreateActionButton(gridObj.transform, $"MixCh_{chNum}_{lbl}", lbl, isSel ? activeCol : inactiveCol, 14f, 36f);
                btn.onClick.AddListener(() => onSelect?.Invoke(chNum));
            }
        }

        private Outfit ResolveEditableGarment(OutfitSystem target)
        {
            if (target == null || owner == null) return null;

            Outfit ResolveNonSkin(Outfit candidate)
            {
                if (candidate == null) return null;
                if (candidate.inheritColor != null)
                {
                    Outfit inherited = target.GetOutfit(candidate.inheritColor);
                    if (inherited != null) candidate = inherited;
                }
                return HasOnlySkinOrHeadDetailChannels(candidate) ? null : candidate;
            }

            Outfit garment = ResolveNonSkin(target.GetOutfit(owner.ActiveCategory));
            if (garment != null) return garment;

            string[] fallbacks = { "Top", "Overall", "Bottom", "Feet", "HairFront" };
            for (int i = 0; i < fallbacks.Length; i++)
            {
                garment = ResolveNonSkin(target.GetOutfit(fallbacks[i]));
                if (garment != null) return garment;
            }

            return null;
        }

        private List<(string category, string label, Outfit outfit)> CollectEditableTargets(OutfitSystem target, bool forPatterns)
        {
            var result = new List<(string, string, Outfit)>();
            if (target == null) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void TryAddCategory(string cat)
            {
                if (string.IsNullOrEmpty(cat) || !seen.Add(cat)) return;
                Outfit o = target.GetOutfit(cat);
                if (o == null) return;
                if (forPatterns && !o.supportPatterns) return;
                if (!forPatterns && !o.supportDecals) return;
                string label = string.Equals(cat, "Feet", StringComparison.OrdinalIgnoreCase)
                    ? "Shoes"
                    : (string.Equals(cat, "BodyType", StringComparison.OrdinalIgnoreCase) ? "Body" : cat);
                result.Add((cat, label, o));
            }

            if (owner != null)
                TryAddCategory(owner.ActiveCategory);

            for (int i = 0; i < EditableOutfitCategoriesOrder.Length; i++)
                TryAddCategory(EditableOutfitCategoriesOrder[i]);

            return result;
        }

        private static Outfit SelectEditableTarget(
            List<(string category, string label, Outfit outfit)> targets,
            ref string selectedCategory,
            string preferredCategory)
        {
            if (targets == null || targets.Count == 0) return null;

            if (!string.IsNullOrEmpty(selectedCategory))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    if (string.Equals(targets[i].category, selectedCategory, StringComparison.OrdinalIgnoreCase))
                        return targets[i].outfit;
                }
            }

            if (!string.IsNullOrEmpty(preferredCategory))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    if (string.Equals(targets[i].category, preferredCategory, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedCategory = targets[i].category;
                        return targets[i].outfit;
                    }
                }
            }

            selectedCategory = targets[0].category;
            return targets[0].outfit;
        }

        private void BuildTargetGarmentBar(
            List<(string category, string label, Outfit outfit)> targets,
            string activeCat,
            Action<string> onSelect)
        {
            Color activeCol = owner != null ? owner.ActiveHighlightColor : new Color(0.22f, 0.54f, 0.92f, 1f);
            Color inactiveCol = owner != null ? owner.InactiveButtonColor : new Color(0.18f, 0.21f, 0.27f, 1f);

            GameObject gridObj = new GameObject("TargetGarmentGrid", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            gridObj.transform.SetParent(contentContainer, false);

            GridLayoutGroup grid = gridObj.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(114f, 36f);
            grid.spacing = new Vector2(6f, 6f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.UpperLeft;

            ContentSizeFitter csf = gridObj.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            for (int i = 0; i < targets.Count; i++)
            {
                string cat = targets[i].category;
                bool isSel = string.Equals(cat, activeCat, StringComparison.OrdinalIgnoreCase);
                Button btn = CreateActionButton(gridObj.transform, $"Target_{cat}", targets[i].label, isSel ? activeCol : inactiveCol, 14f, 36f);
                btn.onClick.AddListener(() => onSelect?.Invoke(cat));
            }
        }

        private void BuildPatternChannelBar(Outfit garment)
        {
            Color activeCol = owner != null ? owner.ActiveHighlightColor : new Color(0.22f, 0.54f, 0.92f, 1f);
            Color inactiveCol = owner != null ? owner.InactiveButtonColor : new Color(0.18f, 0.21f, 0.27f, 1f);

            GameObject row = new GameObject("PatternChannelBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(contentContainer, false);
            LayoutElement le = row.GetComponent<LayoutElement>();
            le.minHeight = 36f;
            le.preferredHeight = 36f;
            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            int channelCount = Mathf.Clamp(garment.ColorChannels != null && garment.ColorChannels.Length > 0 ? garment.ColorChannels.Length : 3, 1, 3);
            activePatternColorChannel = Mathf.Clamp(activePatternColorChannel, 1, channelCount);

            for (int ch = 1; ch <= channelCount; ch++)
            {
                int captured = ch;
                bool isSel = activePatternColorChannel == captured;
                Button btn = CreateActionButton(row.transform, $"PatCh_{captured}", $"Color {captured}", isSel ? activeCol : inactiveCol, 14f, 36f);
                btn.onClick.AddListener(() =>
                {
                    activePatternColorChannel = captured;
                    RebuildActiveTabContent();
                });
            }
        }

        private void BuildDecalAnchorBar(OutfitSystem target, Outfit garment, string activeBone)
        {
            Dictionary<string, Transform> bones = target.GetBones();
            if (bones == null || bones.Count == 0) return;

            Color activeCol = owner != null ? owner.ActiveHighlightColor : new Color(0.22f, 0.54f, 0.92f, 1f);
            Color inactiveCol = owner != null ? owner.InactiveButtonColor : new Color(0.18f, 0.21f, 0.27f, 1f);

            GameObject gridObj = new GameObject("DecalAnchorGrid", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            gridObj.transform.SetParent(contentContainer, false);

            GridLayoutGroup grid = gridObj.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(114f, 34f);
            grid.spacing = new Vector2(6f, 6f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.UpperLeft;

            ContentSizeFitter csf = gridObj.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            for (int i = 0; i < DecalAnchorPresets.Length; i++)
            {
                string boneKey = DecalAnchorPresets[i].boneKey;
                if (!bones.ContainsKey(boneKey)) continue;

                bool isSel = string.Equals(activeBone, boneKey, StringComparison.OrdinalIgnoreCase);
                Button btn = CreateActionButton(gridObj.transform, $"Anchor_{boneKey}", DecalAnchorPresets[i].label, isSel ? activeCol : inactiveCol, 14f, 34f);
                btn.onClick.AddListener(() =>
                {
                    ApplyDecalMutation(target, garment, activeDecalIndex, cur =>
                    {
                        cur.parent = boneKey;
                        return cur;
                    });
                    RebuildActiveTabContent();
                });
            }
        }

        private void BuildSwatchGrid(Color activeColor, Action<Color> onPick, bool useSkinSwatches = false)
        {
            GameObject gridObj = new GameObject("Page2Swatches", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            gridObj.transform.SetParent(contentContainer, false);

            GridLayoutGroup grid = gridObj.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(60f, 32f);
            grid.spacing = new Vector2(6f, 6f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 9;
            grid.childAlignment = TextAnchor.UpperLeft;

            ContentSizeFitter csf = gridObj.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Color activeCol = owner != null ? owner.ActiveHighlightColor : new Color(0.22f, 0.54f, 0.92f, 1f);
            IReadOnlyList<PresetOutfitCarouselCustomizer.ColorSwatchPreset> presets = owner != null
                ? (useSkinSwatches ? owner.SkinColorSwatches : owner.ClothingColorSwatches)
                : null;

            if (presets != null && presets.Count > 0)
            {
                for (int i = 0; i < presets.Count; i++)
                    CreateSwatchTile(gridObj.transform, presets[i].color, activeColor, activeCol, onPick);
            }
            else
            {
                for (int i = 0; i < FallbackColorSwatches.Length; i++)
                    CreateSwatchTile(gridObj.transform, FallbackColorSwatches[i], activeColor, activeCol, onPick);
            }
        }

        private static void CreateSwatchTile(Transform parent, Color swatchColor, Color currentColor, Color highlightCol, Action<Color> onPick)
        {
            bool isClose = (Mathf.Abs(swatchColor.r - currentColor.r) + Mathf.Abs(swatchColor.g - currentColor.g) + Mathf.Abs(swatchColor.b - currentColor.b)) < 0.08f;
            GameObject frame = CreateUIBox("Swatch", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, isClose ? highlightCol : new Color(1f, 1f, 1f, 0.25f));
            Button btn = frame.AddComponent<Button>();

            GameObject fill = CreateUIBox("Fill", frame.transform, Vector2.zero, Vector2.one, new Vector2(3f, 3f), new Vector2(-3f, -3f), swatchColor);
            fill.GetComponent<Image>().raycastTarget = false;

            btn.onClick.AddListener(() => onPick?.Invoke(swatchColor));
        }

        private void ApplyDecalMutation(OutfitSystem target, Outfit garment, int index, Func<DecalData, DecalData> mutator)
        {
            if (target == null || garment == null || !garment.GetDecal(index, out DecalData cur))
                return;

            cur = mutator != null ? mutator(cur) : cur;
            cur.parent = ResolveSafeDecalBone(target, garment, cur.parent);
            if (cur.scale < 0.04f) cur.scale = 0.15f;
            cur.color.a = 1f;
            garment.SetDecal(cur, index);
        }

        private static string ResolveSafeDecalBone(OutfitSystem target, Outfit garment, string currentBone)
        {
            Dictionary<string, Transform> bones = target != null ? target.GetBones() : null;
            if (bones == null || bones.Count == 0)
                return string.IsNullOrEmpty(currentBone) ? "spine_04" : currentBone;

            if (!string.IsNullOrEmpty(currentBone) && bones.ContainsKey(currentBone))
                return currentBone;

            string cat = garment != null && garment.Type != null ? garment.Type.name : string.Empty;
            if (string.Equals(cat, "Head", StringComparison.OrdinalIgnoreCase) && bones.ContainsKey("head"))
                return "head";
            if ((string.Equals(cat, "Bottom", StringComparison.OrdinalIgnoreCase) || string.Equals(cat, "Feet", StringComparison.OrdinalIgnoreCase)) && bones.ContainsKey("pelvis"))
                return "pelvis";
            if (bones.ContainsKey("spine_04"))
                return "spine_04";

            foreach (string k in bones.Keys)
                return k;

            return "spine_04";
        }

        private List<TexturePackage> CollectPatternPackages(Outfit garment)
        {
            TexturePackage[] packages = GetTexturePackages();
            var matching = new List<TexturePackage>();
            var all = new List<TexturePackage>();

            for (int i = 0; i < packages.Length; i++)
            {
                TexturePackage p = packages[i];
                if (p == null || p.type != TextureType.Pattern || p.texture == null) continue;
                all.Add(p);

                if (string.IsNullOrEmpty(p.catagory) ||
                    garment == null ||
                    string.IsNullOrEmpty(garment.TextureCatagory) ||
                    string.Equals(p.catagory, garment.TextureCatagory, StringComparison.OrdinalIgnoreCase))
                {
                    matching.Add(p);
                }
            }

            return matching.Count > 0 ? matching : all;
        }

        private TexturePackage FindMatchingTexturePackage(Texture tex, TextureType type)
        {
            if (tex == null) return null;
            TexturePackage[] packages = GetTexturePackages();
            for (int i = 0; i < packages.Length; i++)
            {
                TexturePackage p = packages[i];
                if (p != null && p.type == type && p.texture == tex)
                    return p;
            }
            return null;
        }

        private TexturePackage[] GetTexturePackages()
        {
            if (cachedTexturePackages == null)
                cachedTexturePackages = Resources.LoadAll<TexturePackage>("");
            return cachedTexturePackages;
        }

        private static List<BodyShapeModifier> CollectMods(OutfitSystem target, bool isHead)
        {
            var result = new List<BodyShapeModifier>();
            Dictionary<string, BodyShapeModifier> mods = target.GetMods();
            if (mods == null) return result;

            foreach (BodyShapeModifier mod in mods.Values)
            {
                if (mod == null) continue;
                bool modIsHead = string.Equals(mod.sorting, "Head", StringComparison.OrdinalIgnoreCase);
                if (modIsHead == isHead)
                    result.Add(mod);
            }

            result.Sort((a, b) => string.Compare(a.shapeName, b.shapeName, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        private static List<string> SortKeys(IEnumerable<string> keys)
        {
            var list = new List<string>(keys);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        private void AddSectionHeader(string title)
        {
            UIThemeSettings theme = ActiveTheme;
            Color bg = theme.GetSecondaryPanelBackground();
            GameObject box = CreateUIBox($"Header_{title}", contentContainer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, bg);
            LayoutElement le = box.AddComponent<LayoutElement>();
            le.minHeight = 34f;
            le.preferredHeight = 34f;
            TMP_Text txt = CreateTMPText(box.transform, title, 16f, theme.headingFontStyle, bg, theme.secondaryTextColor);
            txt.rectTransform.offsetMin = new Vector2(8f, 2f);
            txt.rectTransform.offsetMax = new Vector2(-8f, -2f);
        }

        private void AddSectionMessage(string message)
        {
            UIThemeSettings theme = ActiveTheme;
            GameObject box = new GameObject("InfoMessage", typeof(RectTransform), typeof(LayoutElement));
            box.transform.SetParent(contentContainer, false);
            LayoutElement le = box.AddComponent<LayoutElement>();
            le.minHeight = 46f;
            le.preferredHeight = 46f;
            CreateTMPText(box.transform, message, theme.bodyFontSize, theme.bodyFontStyle, theme.GetPanelBackground(), theme.secondaryTextColor);
        }

        private void AddResetRow(OutfitSystem target, string label, Action onReset)
        {
            UIThemeSettings theme = ActiveTheme;
            Button resetBtn = CreateActionButton(contentContainer, "ResetMorphsBtn", label, theme.buttonDangerColor, 15f, 38f);
            resetBtn.onClick.AddListener(() => onReset?.Invoke());
            RegisterADA(resetBtn.gameObject, label, "Reset character shape sliders", "Button");
        }

        private void CreateTexturePackageGrid(List<TexturePackage> packages, Texture activeTex, Action<TexturePackage> onSelect)
        {
            UIThemeSettings theme = ActiveTheme;
            GameObject gridObj = new GameObject("TexPkgGrid", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            gridObj.transform.SetParent(contentContainer, false);

            GridLayoutGroup grid = gridObj.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(114f, 94f);
            grid.spacing = new Vector2(8f, 8f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.UpperCenter;

            ContentSizeFitter csf = gridObj.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Color activeCol = theme.GetButtonColor(owner != null ? owner.ActiveHighlightColor : theme.buttonActiveColor);
            Color tileBg = theme.GetButtonColor(owner != null ? owner.InactiveButtonColor : theme.buttonNormalColor);
            for (int i = 0; i < packages.Count; i++)
            {
                TexturePackage pkg = packages[i];
                bool isSelected = activeTex != null && pkg.texture == activeTex;
                Color finalTileBg = isSelected ? activeCol : tileBg;
                GameObject tile = CreateUIBox($"Tex_{pkg.name}", gridObj.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, finalTileBg);
                Button btn = tile.AddComponent<Button>();

                Sprite displaySprite = pkg.icon;
                if (displaySprite == null && pkg.texture is Texture2D tex2D)
                    displaySprite = Sprite.Create(tex2D, new Rect(0f, 0f, tex2D.width, tex2D.height), new Vector2(0.5f, 0.5f));

                if (displaySprite != null)
                {
                    GameObject iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                    iconGo.transform.SetParent(tile.transform, false);
                    RectTransform ir = iconGo.GetComponent<RectTransform>();
                    ir.anchorMin = new Vector2(0.08f, 0.24f);
                    ir.anchorMax = new Vector2(0.92f, 0.94f);
                    ir.offsetMin = Vector2.zero;
                    ir.offsetMax = Vector2.zero;
                    Image img = iconGo.GetComponent<Image>();
                    img.sprite = displaySprite;
                    img.preserveAspect = true;
                    img.raycastTarget = false;
                }

                TMP_Text lbl = CreateTMPText(tile.transform, PrettifyKey(pkg.name), 14f, theme.buttonFontStyle, finalTileBg, theme.primaryTextColor);
                lbl.rectTransform.anchorMin = Vector2.zero;
                lbl.rectTransform.anchorMax = new Vector2(1f, displaySprite != null ? 0.24f : 1f);
                lbl.rectTransform.offsetMin = new Vector2(3f, 2f);
                lbl.rectTransform.offsetMax = new Vector2(-3f, -2f);

                TexturePackage captured = pkg;
                btn.onClick.AddListener(() => onSelect?.Invoke(captured));
                RegisterADA(tile, PrettifyKey(pkg.name), "Apply texture overlay", "Button");
            }
        }

        private void CreateSliderRow(
            string label,
            float minValue,
            float maxValue,
            bool wholeNumbers,
            float initialValue,
            Func<float, string> formatReadout,
            Action<float> onValueChanged)
        {
            UIThemeSettings theme = ActiveTheme;
            Color cardBg = theme.GetCardBackground();
            Color fillCol = owner != null ? owner.ActiveHighlightColor : theme.buttonActiveColor;

            GameObject card = CreateUIBox($"Slider_{label}", contentContainer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, cardBg);
            LayoutElement cardLE = card.AddComponent<LayoutElement>();
            float h = Mathf.Max(52f, theme.standardSliderRowHeight);
            cardLE.minHeight = h;
            cardLE.preferredHeight = h;

            VerticalLayoutGroup vlg = card.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 5, 6);
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            GameObject topRow = new GameObject("TopRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            topRow.transform.SetParent(card.transform, false);
            LayoutElement topLE = topRow.GetComponent<LayoutElement>();
            topLE.minHeight = 20f;
            topLE.preferredHeight = 20f;
            HorizontalLayoutGroup topHLG = topRow.GetComponent<HorizontalLayoutGroup>();
            topHLG.childControlWidth = true;
            topHLG.childControlHeight = true;
            topHLG.childForceExpandWidth = true;

            TMP_Text lbl = CreateTMPText(topRow.transform, label, 15f, theme.buttonFontStyle, cardBg, theme.primaryTextColor);
            lbl.alignment = TextAlignmentOptions.MidlineLeft;
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            TMP_Text readout = CreateTMPText(topRow.transform, formatReadout(initialValue), 14f, theme.bodyFontStyle, cardBg, theme.secondaryTextColor);
            readout.alignment = TextAlignmentOptions.MidlineRight;
            readout.gameObject.AddComponent<LayoutElement>().preferredWidth = 84f;

            GameObject sliderObj = new GameObject("Slider", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
            sliderObj.transform.SetParent(card.transform, false);
            LayoutElement sliderLE = sliderObj.GetComponent<LayoutElement>();
            sliderLE.minHeight = 20f;
            sliderLE.preferredHeight = 20f;

            GameObject bg = CreateUIBox("Background", sliderObj.transform,
                new Vector2(0f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(0f, -4f), new Vector2(0f, 4f),
                theme.GetSecondaryPanelBackground());
            bg.GetComponent<Image>().raycastTarget = false;

            GameObject fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(sliderObj.transform, false);
            RectTransform fillAreaRect = fillArea.GetComponent<RectTransform>();
            fillAreaRect.anchorMin = new Vector2(0f, 0.5f);
            fillAreaRect.anchorMax = new Vector2(1f, 0.5f);
            fillAreaRect.offsetMin = new Vector2(4f, -4f);
            fillAreaRect.offsetMax = new Vector2(-4f, 4f);

            GameObject fill = CreateUIBox("Fill", fillArea.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, fillCol);
            fill.GetComponent<Image>().raycastTarget = false;

            GameObject handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(sliderObj.transform, false);
            RectTransform handleAreaRect = handleArea.GetComponent<RectTransform>();
            handleAreaRect.anchorMin = Vector2.zero;
            handleAreaRect.anchorMax = Vector2.one;
            handleAreaRect.offsetMin = new Vector2(8f, 0f);
            handleAreaRect.offsetMax = new Vector2(-8f, 0f);

            GameObject handle = CreateUIBox("Handle", handleArea.transform,
                new Vector2(0f, 0f), new Vector2(0f, 1f),
                new Vector2(-8f, 1f), new Vector2(8f, -1f),
                theme.primaryTextColor);

            Slider slider = sliderObj.GetComponent<Slider>();
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = handle.GetComponent<RectTransform>();
            slider.targetGraphic = handle.GetComponent<Image>();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = minValue;
            slider.maxValue = Mathf.Max(minValue + 0.001f, maxValue);
            slider.wholeNumbers = wholeNumbers;
            slider.SetValueWithoutNotify(Mathf.Clamp(initialValue, slider.minValue, slider.maxValue));

            slider.onValueChanged.AddListener(val =>
            {
                readout.text = formatReadout(val);
                onValueChanged?.Invoke(val);
            });

            RegisterADA(sliderObj, label, $"Adjust {label}", "Slider");
        }

        private static string PrettifyKey(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = raw.Replace("Pattern_", "").Replace("Decal_", "").Replace('_', ' ');
            return s.Trim();
        }

        private static string CleanGarmentTitle(string raw)
        {
            string s = raw.Replace("(Clone)", "").Replace("BSMC_", "").Replace("BMSC_", "");
            int us = s.IndexOf('_');
            if (us >= 0 && us + 1 < s.Length) s = s.Substring(us + 1);
            return s.Replace('_', ' ').Trim();
        }

        private static void ClearChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
                Destroy(parent.GetChild(i).gameObject);
        }

        private static void RegisterADA(GameObject go, string label, string hint, string role)
        {
            AccessibleObject acc = go.GetComponent<AccessibleObject>() ?? go.AddComponent<AccessibleObject>();
            acc.accessibleName = label;
            acc.accessibleRole = role;
            acc.accessibleFunction = hint;
        }

        private Button CreateActionButton(Transform parent, string name, string text, Color bgCol, float fontSize, float height)
        {
            UIThemeSettings theme = ActiveTheme;
            Color finalBg = theme.GetButtonColor(bgCol);
            float finalH = Mathf.Max(height, theme.minimumInteractiveSize.y);

            GameObject go = CreateUIBox(name, parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, finalBg);
            LayoutElement le = go.AddComponent<LayoutElement>();
            le.minHeight = finalH;
            le.preferredHeight = finalH;
            Button btn = go.AddComponent<Button>();
            TMP_Text txt = CreateTMPText(go.transform, text, fontSize, theme.buttonFontStyle, finalBg, theme.primaryTextColor);
            txt.rectTransform.offsetMin = new Vector2(6f, 3f);
            txt.rectTransform.offsetMax = new Vector2(-6f, -3f);
            return btn;
        }

        private static GameObject CreateUIBox(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color color)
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

        private TMP_Text CreateTMPText(Transform parent, string text, float maxFontSize, FontStyles style, Color bgColor, Color preferredColor)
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

            ActiveTheme.ApplyTextStyle(
                tmp,
                maxFontSize,
                style,
                bgColor,
                preferredColor,
                configureAutoSizing: true,
                autoSizeMin: ActiveTheme.minimumReadableFontSize);
            return tmp;
        }
    }
}
