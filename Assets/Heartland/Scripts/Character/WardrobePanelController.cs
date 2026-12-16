using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Bozo.ModularCharacters;
using Heartland.Accessibility;
using Heartland.Core;
using Heartland.Gameplay;
using Heartland.Theming;
using Heartland.World;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;

namespace Heartland.Character
{
    using AccessibleObject = Heartland.Accessibility.AccessibleObject;
    using AccessibilityTabManager = Heartland.Accessibility.AccessibilityTabManager;
    using CanvasBillboardToMainCamera = Heartland.World.CanvasBillboardToMainCamera;
    using UIThemeSettings = Heartland.Theming.UIThemeSettings;
    /// <summary>
    /// Owns Page 1 Wardrobe UI + Color Swatches + Pose/Expression + ADA Mode + PC Studio Lock,
    /// delegating 3D stage previews to PresetCarouselStageController and Page 2 morphs/patterns/decals
    /// to CustomizerSlidersPageController. Uses CustomizerUIFactory (no duplicated UGUI code).
    /// </summary>
    [DefaultExecutionOrder(-300)]
    public class WardrobePanelController : MonoBehaviour, IThemeableUI
    {
        public enum AdaModeBehavior
        {
            Off = 0,
            PresetsOnly = 1,
            SkipToLocationImmediately = 2
        }

        [Serializable]
        public class ColorSwatchPreset
        {
            public string label;
            public Color color = Color.white;
        }

        [Serializable]
        public class OutfitCategoryGroup
        {
            public bool enabled = true;
            public string categoryName = "Top";
            public string displayLabel;
            public Sprite categoryIcon;
            public List<Outfit> outfits = new List<Outfit>();
        }

        private const string TrackerTag = nameof(WardrobePanelController);

        [Header("Stage & Flow Controllers (Auto-Found If Empty)")]
        [SerializeField] private PresetCarouselStageController stageController;
        [SerializeField] private CharacterCustomizationSession customizationSession;
        [SerializeField] private ModuleManager moduleManager;
        [SerializeField] private PlayerLocomotionController playerLocomotion;
        [SerializeField] private CustomizerSlidersPageController slidersPageController;

        [Header("Customizer Canvas (Assign Your Own Canvas To Place Panel Inside)")]
        [SerializeField] private Canvas customizerCanvas;
        [SerializeField] private Vector3 autoCanvasLocalOffset = new Vector3(-1.25f, 1.05f, 0.85f);
        [SerializeField] private Vector2 autoCanvasSize = new Vector2(680f, 1080f);
        [SerializeField] private float autoCanvasWorldScale = 0.00125f;
        [SerializeField] private bool faceMainCamera = true;
        [SerializeField] private bool canvasFollowsCameraPosition = false;

        [Header("PC Fixed-Camera Studio Mode & ADA Mode")]
        [SerializeField] private bool lockPCCameraDuringCustomization = true;
        [SerializeField] private bool keepCanvasStaticOnPC = true;
        [SerializeField] private bool enableAdaMode = false;
        [SerializeField] private AdaModeBehavior adaBehavior = AdaModeBehavior.PresetsOnly;

        [Header("Standardized Theme")]
        [SerializeField] private UIThemeSettings uiTheme;
        [SerializeField] private bool overrideCanvasSizeFromTheme = false;
        [SerializeField] private Color activeHighlightColor = new Color(0.22f, 0.54f, 0.92f, 1f);
        [SerializeField] private Color inactiveButtonColor = new Color(0.18f, 0.21f, 0.27f, 1f);

        [Header("Enabled Categories (Uncheck Any To Hide)")]
        [SerializeField] private bool showTops = true;
        [SerializeField] private bool showBottoms = true;
        [SerializeField] private bool showShoes = true;
        [SerializeField] private bool showCombinedOutfits = true;
        [SerializeField] private bool showSocks = true;
        [SerializeField] private bool showLeggings = true;
        [SerializeField] private bool showFrontHair = true;
        [SerializeField] private bool showBackHair = true;
        [SerializeField] private bool showGlasses = true;
        [SerializeField] private bool showHats = true;
        [SerializeField] private bool showHeadAccessories = true;
        [SerializeField] private bool showGloves = true;
        [SerializeField] private bool showFacialHair = true;
        [SerializeField] private bool showEyebrows = true;
        [SerializeField] private bool showEyes = true;
        [SerializeField] private bool showPupils = true;
        [SerializeField] private bool showEyeShine = true;
        [SerializeField] private bool showEyelashes = true;
        [SerializeField] private bool showFaceDetails = true;
        [SerializeField] private bool showFaceTextures = true;
        [SerializeField] private bool showBodyMuscleOverlays = true;
        [SerializeField] private bool showMakeUpCheeks = true;
        [SerializeField] private bool showMakeUpEyes = true;
        [SerializeField] private bool showMakeUpLips = true;
        [SerializeField] private bool showHeadStyles = true;
        [SerializeField] private bool showBodyStyles = false;
        [SerializeField] private bool showTeeth = true;
        [SerializeField] private bool showUnderwearTops = false;
        [SerializeField] private bool showUnderwearBottoms = false;

        [Header("Category Removal & Compatibility")]
        [SerializeField] private bool allowRemovingCoreClothing = false;
        [SerializeField] private bool allowRemovingBaseParts = false;
        [SerializeField] private bool filterByRequiredTags = true;
        [SerializeField] private bool autoLoadOutfitsIfEmpty = true;
        [SerializeField] private Outfit fallbackTopPrefab;
        [SerializeField] private Outfit fallbackBottomPrefab;
        [SerializeField] private Outfit fallbackShoesPrefab;
        [SerializeField] private List<OutfitCategoryGroup> outfitCategories = new List<OutfitCategoryGroup>();

        [Header("Layout, Icons, Pose & Customize+ Page")]
        [SerializeField] private bool showStanceSlider = true;
        [SerializeField] private bool showExpressionSlider = true;
        [SerializeField] private bool useCategoryIcons = true;
        [SerializeField] private bool showIconTextToggleButton = true;
        [Range(2, 3)] [SerializeField] private int clothingGridColumns = 2;
        [SerializeField] private bool showItemNamesOnTiles = true;
        [SerializeField] private bool enableCustomizeSlidersPage = true;
        [SerializeField] private bool showBodySlidersSection = true;
        [SerializeField] private bool showFaceSlidersSection = true;
        [SerializeField] private bool showPatternsSection = true;
        [SerializeField] private bool showDecalsSection = true;
        [SerializeField] private bool showColorMixSection = true;
        [SerializeField] private string doneButtonLabel = "Done -> Continue";

        [Header("Palettes")]
        [SerializeField] private bool useDefaultWarmAndExpandedPalettes = true;
        [SerializeField] private List<ColorSwatchPreset> skinColorSwatches = new List<ColorSwatchPreset>();
        [SerializeField] private List<ColorSwatchPreset> clothingColorSwatches = new List<ColorSwatchPreset>();

        [Header("Events")]
        public UnityEvent<int> OnPresetSelected;

        private static readonly string[] ExpressionLabels = { "Neutral", "Smile", "Angry", "Sad", "Surprised", "Devious", "Happy" };
        private static readonly (string cat, string label, string icon)[] CategorySpecs =
        {
            ("Top", "Tops", "UI_Icon_Top.png"), ("Bottom", "Bottoms", "UI_Icon_Bottom.png"), ("Feet", "Shoes", "UI_Icon_Feet.png"),
            ("Overall", "Full Outfit", "UI_Icon_Overall.png"), ("Socks", "Socks", "UI_Icon_Socks.png"), ("Leggings", "Leggings", "UI_Icon_Leggings.png"),
            ("HairFront", "Hair Front", "UI_Icon_HairFront.png"), ("HairBack", "Hair Back", "UI_Icon_HairBack.png"), ("UpperFace", "Glasses", "UI_Icon_UpperFace.png"),
            ("Hat", "Hats", "UI_Icon_Hat.png"), ("HeadAcc", "Head Acc", "UI_Icon_HeadAcc.png"), ("Gloves", "Gloves", "UI_Icon_Hands.png"),
            ("LowerFace", "Beards", "UI_Icon_LowerFace.png"), ("EyeBrows", "Eyebrows", "UI_Icon_EyeBrows.png"), ("Eyes", "Eyes", "UI_Icon_Eyes.png"),
            ("Pupil", "Pupils", "UI_Icon_Pupil.png"), ("EyeShine", "Eye Shine", "UI_Icon_EyeShine.png"), ("EyeLashes", "Lashes", "UI_Icon_EyeLashes.png"),
            ("FaceDetails", "Face Details", "UI_Icon_FaceDetails.png"), ("FaceTexture", "Skin Overlay", "UI_Icon_FaceTextures.png"),
            ("BodyType", "Body", "UI_Icon_Body.png"), ("MakeUpCheeks", "Blush", "UI_Icon_MakeUpCheeks.png"),
            ("MakeUpEyes", "Eyeshadow", "UI_Icon_MakeUpEyes.png"), ("MakeUpLips", "Lipstick", "UI_Icon_MakeUpLips.png"),
            ("Head", "Head", "UI_Icon_Head.png"), ("Body", "Base Body", "UI_Icon_Body.png"), ("Teeth", "Teeth", "UI_Icon_Teeth.png"),
            ("UnderUpper", "Under Top", "UI_Icon_UnderUpper.png"), ("UnderLower", "Under Bottom", "UI_Icon_UnderLower.png")
        };

        private static readonly ColorSwatchPreset[] DefaultSkinSwatches =
        {
            new ColorSwatchPreset { label = "Porcelain Peach", color = new Color(1.00f, 0.76f, 0.66f) },
            new ColorSwatchPreset { label = "Fair Warm", color = new Color(1.00f, 0.69f, 0.58f) },
            new ColorSwatchPreset { label = "Peachy Ivory", color = new Color(1.00f, 0.624f, 0.519f) },
            new ColorSwatchPreset { label = "Warm Bisque", color = new Color(0.94f, 0.61f, 0.48f) },
            new ColorSwatchPreset { label = "Golden Sand", color = new Color(0.89f, 0.58f, 0.42f) },
            new ColorSwatchPreset { label = "Warm Honey", color = new Color(0.84f, 0.53f, 0.37f) },
            new ColorSwatchPreset { label = "Sunlit Olive", color = new Color(0.77f, 0.49f, 0.35f) },
            new ColorSwatchPreset { label = "Warm Tan", color = new Color(0.671f, 0.431f, 0.333f) },
            new ColorSwatchPreset { label = "Terracotta", color = new Color(0.631f, 0.394f, 0.326f) },
            new ColorSwatchPreset { label = "Warm Caramel", color = new Color(0.58f, 0.36f, 0.26f) },
            new ColorSwatchPreset { label = "Toasted Bronze", color = new Color(0.50f, 0.31f, 0.23f) },
            new ColorSwatchPreset { label = "Rich Chestnut", color = new Color(0.42f, 0.28f, 0.23f) },
            new ColorSwatchPreset { label = "Deep Cocoa", color = new Color(0.327f, 0.252f, 0.231f) },
            new ColorSwatchPreset { label = "Espresso", color = new Color(0.25f, 0.18f, 0.16f) }
        };

        private static readonly ColorSwatchPreset[] DefaultClothingSwatches =
        {
            new ColorSwatchPreset { label = "Pure White", color = new Color(0.95f, 0.95f, 0.96f) },
            new ColorSwatchPreset { label = "Warm Cream", color = new Color(0.93f, 0.87f, 0.76f) },
            new ColorSwatchPreset { label = "Soft Grey", color = new Color(0.62f, 0.64f, 0.68f) },
            new ColorSwatchPreset { label = "Charcoal", color = new Color(0.22f, 0.24f, 0.28f) },
            new ColorSwatchPreset { label = "Jet Black", color = new Color(0.11f, 0.11f, 0.13f) },
            new ColorSwatchPreset { label = "Espresso", color = new Color(0.28f, 0.18f, 0.12f) },
            new ColorSwatchPreset { label = "Chestnut", color = new Color(0.48f, 0.29f, 0.18f) },
            new ColorSwatchPreset { label = "Crimson", color = new Color(0.76f, 0.20f, 0.22f) },
            new ColorSwatchPreset { label = "Coral", color = new Color(0.90f, 0.42f, 0.36f) },
            new ColorSwatchPreset { label = "Dusty Rose", color = new Color(0.82f, 0.52f, 0.58f) },
            new ColorSwatchPreset { label = "Terracotta", color = new Color(0.76f, 0.36f, 0.22f) },
            new ColorSwatchPreset { label = "Mustard", color = new Color(0.88f, 0.66f, 0.22f) },
            new ColorSwatchPreset { label = "Sage", color = new Color(0.49f, 0.62f, 0.47f) },
            new ColorSwatchPreset { label = "Forest Green", color = new Color(0.18f, 0.45f, 0.30f) },
            new ColorSwatchPreset { label = "Teal", color = new Color(0.17f, 0.52f, 0.56f) },
            new ColorSwatchPreset { label = "Denim Blue", color = new Color(0.31f, 0.50f, 0.74f) },
            new ColorSwatchPreset { label = "Navy", color = new Color(0.15f, 0.24f, 0.46f) },
            new ColorSwatchPreset { label = "Lavender", color = new Color(0.58f, 0.48f, 0.78f) }
        };

        private readonly List<(string category, Button btn, Image bg)> categoryButtons = new List<(string, Button, Image)>();
        private readonly List<(Outfit prefab, Button btn, Image bg)> outfitButtons = new List<(Outfit, Button, Image)>();
        private readonly List<(Color color, Image outline)> skinButtons = new List<(Color, Image)>();
        private readonly List<(int channel, Image bg)> clothChannelButtons = new List<(int, Image)>();
        private readonly List<(Color color, Image outline)> clothButtons = new List<(Color, Image)>();

        private TMP_Text presetTitleText;
        private Button presetLeftButton, presetRightButton, rotateLeftButton, rotateRightButton, doneButton, wardrobePageButton, customizePageButton, iconTextToggleButton;
        private Transform categoryTabsContainer, outfitGridContainer, skinSwatchesContainer, clothChannelsContainer, clothSwatchesContainer;
        private Transform slidersSubTabsContainer, slidersContentContainer;
        private Slider stanceSlider, expressionSlider;
        private TMP_Text stanceValueText, expressionValueText;
        private ScrollRect clothingScrollRect, slidersScrollRect;
        private AccessibilityTabManager accessibilityTabManager;

        private string activeCategory = "Top";
        private int activeClothChannel = 1;
        private bool isSlidersPageActive;
        private bool isInitialized;
        private bool isConfirming;
        private bool savedPCCamDisabled;
        private bool appliedPCCamLock;

        public string ActiveCategory => activeCategory;
        public int ActiveClothChannel => activeClothChannel;
        public Color ActiveHighlightColor => activeHighlightColor;
        public Color InactiveButtonColor => inactiveButtonColor;
        public UIThemeSettings ActiveUITheme => UIThemeSettings.Resolve(uiTheme);
        public bool IsInitialized => isInitialized;
        public IReadOnlyList<ColorSwatchPreset> SkinColorSwatches => skinColorSwatches;
        public IReadOnlyList<ColorSwatchPreset> ClothingColorSwatches => clothingColorSwatches;
        public OutfitSystem SelectedPreviewCharacter => stageController != null ? stageController.SelectedPreviewCharacter : null;

#if UNITY_EDITOR
        private void OnValidate() => PopulateCategoryIconsInEditor();

        [ContextMenu("Populate Category Icons")]
        public void PopulateCategoryIconsInEditor()
        {
            EnsureAllCategoryGroupsExist();
            const string iconRoot = "Assets/BoZo_StylizedModularCharacters/Textures/UI/";
            bool dirty = false;

            for (int i = 0; i < outfitCategories.Count; i++)
            {
                OutfitCategoryGroup grp = outfitCategories[i];
                if (grp == null || grp.categoryIcon != null) continue;
                foreach (var spec in CategorySpecs)
                {
                    if (!string.Equals(spec.cat, grp.categoryName, StringComparison.OrdinalIgnoreCase)) continue;
                    string path = iconRoot + spec.icon;
                    Sprite s = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(path);
                    if (s == null)
                    {
                        foreach (var sub in UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path))
                            if (sub is Sprite sp) { s = sp; break; }
                    }
                    if (s != null) { grp.categoryIcon = s; dirty = true; }
                    break;
                }
            }
            if (dirty && !Application.isPlaying) UnityEditor.EditorUtility.SetDirty(this);
        }
#endif

        private void Awake()
        {
            ResolveDependencies();
            ApplyDefaultPalettesIfEnabled();
            EnsureAllCategoryGroupsExist();
            AutoLoadOutfitsIfEmpty();
        }

        private async void Start()
        {
            accessibilityTabManager = FindFirstObjectByType<AccessibilityTabManager>();
            ApplyStudioCameraLock(true);

            if (enableAdaMode && adaBehavior == AdaModeBehavior.SkipToLocationImmediately)
            {
                await ExecuteAdaSkipAsync();
                return;
            }

            if (stageController != null)
            {
                stageController.OnSelectionChanged += HandleStageSelectionChanged;
                stageController.InitializeStage(EnsurePresetStaysClothed);
            }

            BuildCanvasUIHierarchy(isEditModePreview: false);
            if (customizationSession != null)
            {
                customizationSession.SetCreatorUIRoot(customizerCanvas != null ? customizerCanvas.gameObject : null);
                if (!customizationSession.IsCustomizing)
                    customizationSession.EnterCustomizationMode();
            }

            activeCategory = GetFirstEnabledCategoryName();
            PopulateCategoryTabs();
            PopulateColorSwatches();
            SelectCategory(activeCategory);
            ApplyAdaModeToUI();

            if (customizerCanvas != null)
            {
                customizerCanvas.gameObject.SetActive(true);
                customizerCanvas.enabled = true;
            }

            isInitialized = true;
            stageController?.MarkInitialized();
            accessibilityTabManager?.RefreshNavigableItems();

            if (stageController != null)
            {
                await stageController.WarmupAllPresetsAsync();
                if (this == null) return;
            }

            RefreshSelectedCharacterUI();
            ApplyAdaModeToUI();
        }

        private void OnDestroy()
        {
            if (stageController != null)
                stageController.OnSelectionChanged -= HandleStageSelectionChanged;
            RestoreStudioCameraLock();
        }

        private void ResolveDependencies()
        {
            if (stageController == null) stageController = GetComponent<PresetCarouselStageController>() ?? FindFirstObjectByType<PresetCarouselStageController>();
            if (customizationSession == null) customizationSession = GetComponent<CharacterCustomizationSession>() ?? FindFirstObjectByType<CharacterCustomizationSession>();
            if (moduleManager == null) moduleManager = GetComponent<ModuleManager>() ?? FindFirstObjectByType<ModuleManager>();
            if (playerLocomotion == null) playerLocomotion = FindFirstObjectByType<PlayerLocomotionController>();
            if (slidersPageController == null) slidersPageController = GetComponent<CustomizerSlidersPageController>();
        }

        private void HandleStageSelectionChanged(int index)
        {
            RefreshSelectedCharacterUI();
            OnPresetSelected?.Invoke(index);
        }

        private void RefreshSelectedCharacterUI()
        {
            if (presetTitleText != null && stageController != null)
                presetTitleText.text = stageController.GetSelectedPresetLabel();

            if (filterByRequiredTags) RebuildOutfitGrid(activeCategory);
            else RefreshOutfitHighlightsOnly();

            RebuildClothingChannelTabs();
            RefreshColorSwatchHighlights();
            SyncPoseAndExpressionUI();
            if (isSlidersPageActive) slidersPageController?.RebuildActiveTabContent();
        }

        public void SelectCategory(string category)
        {
            if (string.IsNullOrEmpty(category)) return;
            activeCategory = category;

            foreach (var tab in categoryButtons)
                if (tab.bg != null) tab.bg.color = string.Equals(tab.category, activeCategory, StringComparison.OrdinalIgnoreCase) ? activeHighlightColor : inactiveButtonColor;

            RebuildOutfitGrid(activeCategory);
            RebuildClothingChannelTabs();
            RefreshColorSwatchHighlights();
            accessibilityTabManager?.RefreshNavigableItems();
        }

        public async void EquipOutfitOnSelected(Outfit prefab)
        {
            if (enableAdaMode) return;
            OutfitSystem target = SelectedPreviewCharacter;
            if (target == null || prefab == null || prefab.Type == null) return;

            RemoveConflictingOutfitsBeforeEquip(target, prefab);
            Outfit instance = Instantiate(prefab, target.transform);
            instance.gameObject.name = prefab.name;
            instance.Attach();

            await Task.Yield();
            if (this == null) return;

            EnsurePresetStaysClothed(target);
            if (filterByRequiredTags) RebuildOutfitGrid(activeCategory);
            else RefreshOutfitHighlightsOnly();

            RebuildClothingChannelTabs();
            RefreshColorSwatchHighlights();
            if (isSlidersPageActive) slidersPageController?.RebuildActiveTabContent();
            AccessibleObject.Speak($"Equipped {CustomizerUIFactory.CleanDisplayName(prefab.name)}");
        }

        public async void RemoveOptionalCategoryOnSelected(string category)
        {
            if (enableAdaMode) return;
            OutfitSystem target = SelectedPreviewCharacter;
            if (target == null || !IsOptionalAccessoryCategory(category)) return;

            target.RemoveOutfit(category);
            await Task.Yield();
            if (this == null) return;

            if (string.Equals(category, "Overall", StringComparison.OrdinalIgnoreCase))
            {
                ReactivateNonMerged(target.GetOutfit("Top"));
                ReactivateNonMerged(target.GetOutfit("Bottom"));
                EnsurePresetStaysClothed(target);
            }

            RefreshOutfitHighlightsOnly();
            RebuildClothingChannelTabs();
            RefreshColorSwatchHighlights();
            AccessibleObject.Speak($"Removed {category}");
        }

        public void ApplySkinColor(Color baseSkinColor)
        {
            if (enableAdaMode) return;
            OutfitSystem target = SelectedPreviewCharacter;
            if (target == null) return;

            Outfit skinMaster = ResolveSkinMasterOutfit(target);
            if (skinMaster == null) return;

            Color shade = new Color(Mathf.Clamp01(baseSkinColor.r * 0.64f), Mathf.Clamp01(baseSkinColor.g * 0.06f), Mathf.Clamp01(baseSkinColor.b * 0.03f), 1f);
            Color highlight = new Color(baseSkinColor.r, baseSkinColor.g, baseSkinColor.b, 1f);

            skinMaster.SetColor(baseSkinColor, 1, invokeEvent: false);
            if (skinMaster.ColorChannels != null && skinMaster.ColorChannels.Length >= 2) skinMaster.SetColor(shade, 2, invokeEvent: false);
            if (skinMaster.ColorChannels != null && skinMaster.ColorChannels.Length >= 3) skinMaster.SetColor(highlight, 3, invokeEvent: false);
            skinMaster.SetColor(baseSkinColor, 1, invokeEvent: true);

            RefreshColorSwatchHighlights();
        }

        public void SelectClothingChannel(int channelNumber)
        {
            activeClothChannel = Mathf.Max(1, channelNumber);
            foreach (var entry in clothChannelButtons)
                if (entry.bg != null) entry.bg.color = entry.channel == activeClothChannel ? activeHighlightColor : inactiveButtonColor;
            RefreshColorSwatchHighlights();
        }

        public void ApplyClothingColor(Color clothColor)
        {
            if (enableAdaMode) return;
            OutfitSystem target = SelectedPreviewCharacter;
            Outfit colorTarget = ResolveClothColorTarget(target);
            if (colorTarget == null) return;

            int maxCh = (colorTarget.ColorChannels != null && colorTarget.ColorChannels.Length > 0) ? colorTarget.ColorChannels.Length : 1;
            colorTarget.SetColor(clothColor, Mathf.Clamp(activeClothChannel, 1, maxCh), invokeEvent: true);
            RefreshColorSwatchHighlights();
        }

        public async void ConfirmAndFinishCustomization()
        {
            if (isConfirming) return;
            isConfirming = true;

            if (moduleManager != null)
            {
                moduleManager.CompleteCustomizationAndGoToDefault(
                    () => FinalizeStageAndUIAsync(ensureClothed: true),
                    () => isConfirming = false);
                return;
            }

            try
            {
                await FinalizeStageAndUIAsync(ensureClothed: true);
                customizationSession?.FinishCustomization();
            }
            finally
            {
                isConfirming = false;
            }
        }

        private async Task ExecuteAdaSkipAsync()
        {
            if (isConfirming) return;
            isConfirming = true;

            if (moduleManager != null)
            {
                moduleManager.CompleteCustomizationAndGoToDefault(
                    () => FinalizeStageAndUIAsync(ensureClothed: false),
                    () => isConfirming = false);
                return;
            }

            try
            {
                await FinalizeStageAndUIAsync(ensureClothed: false);
                customizationSession?.FinishCustomization();
            }
            finally
            {
                isConfirming = false;
            }
        }

        private async Task FinalizeStageAndUIAsync(bool ensureClothed)
        {
            if (stageController != null)
                await stageController.ApplySelectedPresetToMainAsync(ensureClothed ? EnsurePresetStaysClothed : null);

            if (customizerCanvas != null) customizerCanvas.gameObject.SetActive(false);
            RestoreStudioCameraLock();
        }

        public void SwitchCustomizerPage(bool showSlidersPage)
        {
            if (enableAdaMode) return;
            isSlidersPageActive = showSlidersPage && enableCustomizeSlidersPage;

            if (customizerCanvas != null)
            {
                Transform catBar = customizerCanvas.transform.Find("Panel/TopHeader/ClothingCategoriesBar");
                if (catBar != null) catBar.gameObject.SetActive(!isSlidersPageActive);

                Transform subBar = customizerCanvas.transform.Find("Panel/TopHeader/SliderSubTabsBar");
                if (subBar != null) subBar.gameObject.SetActive(isSlidersPageActive);
            }

            if (clothingScrollRect != null) clothingScrollRect.gameObject.SetActive(!isSlidersPageActive);
            if (slidersScrollRect != null) slidersScrollRect.gameObject.SetActive(isSlidersPageActive);

            if (wardrobePageButton != null && wardrobePageButton.GetComponent<Image>() is Image wb) wb.color = !isSlidersPageActive ? activeHighlightColor : inactiveButtonColor;
            if (customizePageButton != null && customizePageButton.GetComponent<Image>() is Image cb) cb.color = isSlidersPageActive ? activeHighlightColor : inactiveButtonColor;

            if (isSlidersPageActive)
            {
                EnsureSlidersPageInitialized();
                slidersPageController?.RebuildActiveTabContent();
            }

            RefreshBottomFooterVisibility();
            accessibilityTabManager?.RefreshNavigableItems();
        }

        public void ToggleCategoryDisplayMode()
        {
            useCategoryIcons = !useCategoryIcons;
            PopulateCategoryTabs();
            SelectCategory(activeCategory);
        }

        public void RefreshBottomFooterVisibility() => ApplyPanelLayoutHeights();

        [ContextMenu("Build / Rebuild Panel Inside Canvas")]
        public void BuildEditableCanvasInScene() => BuildCanvasUIHierarchy(isEditModePreview: true);

        public Canvas BuildCanvasUIHierarchy(bool isEditModePreview = true)
        {
            ApplyDefaultPalettesIfEnabled();
            ResolveDependencies();

            UIThemeSettings theme = ActiveUITheme;
            if (uiTheme != null || (UIThemeManager.Instance != null && UIThemeManager.Instance.ActiveTheme != null))
            {
                activeHighlightColor = theme.GetButtonColor(theme.buttonActiveColor);
                inactiveButtonColor = theme.GetButtonColor(theme.buttonNormalColor);
            }

            GameObject canvasObj;
            if (customizerCanvas != null)
            {
                canvasObj = customizerCanvas.gameObject;
                Transform oldPanel = canvasObj.transform.Find("Panel");
                if (oldPanel != null)
                {
                    if (Application.isPlaying) Destroy(oldPanel.gameObject);
                    else DestroyImmediate(oldPanel.gameObject);
                }
                if (customizerCanvas.renderMode == RenderMode.WorldSpace && customizerCanvas.worldCamera == null)
                    customizerCanvas.worldCamera = Camera.main;
            }
            else
            {
                canvasObj = Application.isPlaying
                    ? HeartlandComponentTracker.CreateGameObjectTracked("HeartlandWardrobe_Canvas", TrackerTag, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler))
                    : new GameObject("HeartlandWardrobe_Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
#if UNITY_EDITOR
                if (!Application.isPlaying) UnityEditor.Undo.RegisterCreatedObjectUndo(canvasObj, "Create HeartlandWardrobe_Canvas");
#endif
                Vector3 stagePos = stageController != null ? stageController.StageWorldPos : transform.position;
                Quaternion stageRot = stageController != null ? stageController.StageWorldRot : transform.rotation;
                canvasObj.transform.SetPositionAndRotation(stagePos + (stageRot * autoCanvasLocalOffset), stageRot * Quaternion.Euler(0f, 180f, 0f));

                customizerCanvas = canvasObj.GetComponent<Canvas>();
                customizerCanvas.renderMode = RenderMode.WorldSpace;
                customizerCanvas.worldCamera = Camera.main;

                RectTransform rect = canvasObj.GetComponent<RectTransform>();
                Vector2 sz = overrideCanvasSizeFromTheme ? theme.customizerCanvasSize : autoCanvasSize;
                rect.sizeDelta = new Vector2(Mathf.Max(680f, sz.x), Mathf.Max(1080f, sz.y));
                rect.localScale = Vector3.one * (overrideCanvasSizeFromTheme ? theme.customizerCanvasWorldScale : autoCanvasWorldScale);
            }

            PlatformInputRouter.EnsureWorldCanvasRaycasters(customizerCanvas, TrackerTag);
            RectTransform canvasRect = canvasObj.GetComponent<RectTransform>();
            GameObject panel = CustomizerUIFactory.CreateUIBox("Panel", canvasRect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, theme.GetPanelBackground());

            GameObject headerObj = new GameObject("TopHeader", typeof(RectTransform), typeof(VerticalLayoutGroup));
            headerObj.transform.SetParent(panel.transform, false);
            RectTransform headerRect = headerObj.GetComponent<RectTransform>();
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = Vector2.one;
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.offsetMin = new Vector2(14f, -302f);
            headerRect.offsetMax = new Vector2(-14f, -12f);

            VerticalLayoutGroup headerLayout = headerObj.GetComponent<VerticalLayoutGroup>();
            headerLayout.spacing = 8f;
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = true;
            headerLayout.childForceExpandHeight = false;

            BuildHeaderPresetAndActionRows(headerObj.transform, theme);
            BuildHeaderPageToggleAndPoseBars(headerObj.transform, theme);
            BuildHeaderCategoryAndSubTabBars(headerObj.transform, theme);

            CreateMiddleScrollContainer(panel.transform, "ClothingScrollView", "ClothingGrid", useGrid: true, out clothingScrollRect, out outfitGridContainer);
            CreateMiddleScrollContainer(panel.transform, "SlidersScrollView", "SlidersContent", useGrid: false, out slidersScrollRect, out slidersContentContainer);
            slidersScrollRect.gameObject.SetActive(false);

            GameObject footerObj = new GameObject("BottomFooter", typeof(RectTransform), typeof(VerticalLayoutGroup));
            footerObj.transform.SetParent(panel.transform, false);
            RectTransform footerRect = footerObj.GetComponent<RectTransform>();
            footerRect.anchorMin = Vector2.zero;
            footerRect.anchorMax = new Vector2(1f, 0f);
            footerRect.pivot = new Vector2(0.5f, 0f);
            footerRect.offsetMin = new Vector2(14f, 12f);
            footerRect.offsetMax = new Vector2(-14f, 202f);

            VerticalLayoutGroup fLayout = footerObj.GetComponent<VerticalLayoutGroup>();
            fLayout.spacing = 6f;
            fLayout.childControlWidth = true;
            fLayout.childControlHeight = true;
            fLayout.childForceExpandWidth = true;
            fLayout.childForceExpandHeight = false;

            skinSwatchesContainer = CreateColorStrip(footerObj.transform, "SkinToneStrip", "Skin:", theme);
            clothChannelsContainer = CreateChannelStrip(footerObj.transform, "ClothPartStrip", "Part:", theme);
            clothSwatchesContainer = CreateColorStrip(footerObj.transform, "ClothColorStrip", "Color:", theme);

            EnsureSlidersPageInitialized();
            ApplyPanelLayoutHeights();
            ConfigureBillboard();
            WireHeaderActions();
            LayoutRebuilder.ForceRebuildLayoutImmediate(canvasRect);

#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(this);
#endif
            return customizerCanvas;
        }

        private void BuildHeaderPresetAndActionRows(Transform headerParent, UIThemeSettings theme)
        {
            GameObject topBar = new GameObject("PresetNavBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            topBar.transform.SetParent(headerParent, false);
            LayoutElement topLE = topBar.GetComponent<LayoutElement>();
            topLE.minHeight = 46f;
            topLE.preferredHeight = 46f;
            HorizontalLayoutGroup topHLG = topBar.GetComponent<HorizontalLayoutGroup>();
            topHLG.spacing = 8f;
            topHLG.childControlWidth = true;
            topHLG.childControlHeight = true;
            topHLG.childForceExpandWidth = false;
            topHLG.childForceExpandHeight = true;

            presetLeftButton = CustomizerUIFactory.CreateStyledButton(topBar.transform, "PresetLeftButton", "<  Prev", inactiveButtonColor, 18f, theme);
            SetFixedWidthLayout(presetLeftButton.GetComponent<LayoutElement>(), 108f);

            GameObject titleBox = CustomizerUIFactory.CreateUIBox("PresetTitleBox", topBar.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, theme.GetCardBackground());
            titleBox.AddComponent<LayoutElement>().flexibleWidth = 1f;
            presetTitleText = CustomizerUIFactory.CreateTMPText(titleBox.transform, "Character Preset", theme.headingFontSize, theme.headingFontStyle, theme, theme.GetCardBackground());

            presetRightButton = CustomizerUIFactory.CreateStyledButton(topBar.transform, "PresetRightButton", "Next  >", inactiveButtonColor, 18f, theme);
            SetFixedWidthLayout(presetRightButton.GetComponent<LayoutElement>(), 108f);

            GameObject actionBar = new GameObject("ActionBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            actionBar.transform.SetParent(headerParent, false);
            LayoutElement actionLE = actionBar.GetComponent<LayoutElement>();
            actionLE.minHeight = 40f;
            actionLE.preferredHeight = 40f;
            HorizontalLayoutGroup actionHLG = actionBar.GetComponent<HorizontalLayoutGroup>();
            actionHLG.spacing = 8f;
            actionHLG.childControlWidth = true;
            actionHLG.childControlHeight = true;
            actionHLG.childForceExpandWidth = false;
            actionHLG.childForceExpandHeight = true;

            rotateLeftButton = CustomizerUIFactory.CreateStyledButton(actionBar.transform, "RotateLeftBtn", "Turn <", inactiveButtonColor, 16f, theme);
            SetFixedWidthLayout(rotateLeftButton.GetComponent<LayoutElement>(), 115f);

            rotateRightButton = CustomizerUIFactory.CreateStyledButton(actionBar.transform, "RotateRightBtn", "Turn >", inactiveButtonColor, 16f, theme);
            SetFixedWidthLayout(rotateRightButton.GetComponent<LayoutElement>(), 115f);

            doneButton = CustomizerUIFactory.CreateStyledButton(actionBar.transform, "DoneButton", doneButtonLabel, theme.buttonConfirmColor, 18f, theme);
            doneButton.GetComponent<LayoutElement>().flexibleWidth = 1f;
        }

        private void BuildHeaderPageToggleAndPoseBars(Transform headerParent, UIThemeSettings theme)
        {
            GameObject pageBar = new GameObject("PageAndToggleBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            pageBar.transform.SetParent(headerParent, false);
            LayoutElement pageLE = pageBar.GetComponent<LayoutElement>();
            pageLE.minHeight = 38f;
            pageLE.preferredHeight = 38f;
            HorizontalLayoutGroup pHLG = pageBar.GetComponent<HorizontalLayoutGroup>();
            pHLG.spacing = 8f;
            pHLG.childControlWidth = true;
            pHLG.childControlHeight = true;
            pHLG.childForceExpandWidth = false;
            pHLG.childForceExpandHeight = true;

            wardrobePageButton = CustomizerUIFactory.CreateStyledButton(pageBar.transform, "WardrobePageBtn", "Wardrobe", activeHighlightColor, 16f, theme);
            wardrobePageButton.GetComponent<LayoutElement>().flexibleWidth = 1f;

            customizePageButton = CustomizerUIFactory.CreateStyledButton(pageBar.transform, "CustomizePageBtn", "Customize+ (Sliders)", inactiveButtonColor, 16f, theme);
            customizePageButton.GetComponent<LayoutElement>().flexibleWidth = 1f;
            customizePageButton.gameObject.SetActive(enableCustomizeSlidersPage);

            iconTextToggleButton = CustomizerUIFactory.CreateStyledButton(pageBar.transform, "IconTextToggleBtn", useCategoryIcons ? "View: Icons" : "View: Text", inactiveButtonColor, 15f, theme);
            SetFixedWidthLayout(iconTextToggleButton.GetComponent<LayoutElement>(), 132f);
            iconTextToggleButton.gameObject.SetActive(showIconTextToggleButton);
            pageBar.SetActive(enableCustomizeSlidersPage || showIconTextToggleButton);

            GameObject poseBar = new GameObject("PoseExpressionBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            poseBar.transform.SetParent(headerParent, false);
            LayoutElement poseLE = poseBar.GetComponent<LayoutElement>();
            poseLE.minHeight = 44f;
            poseLE.preferredHeight = 44f;
            HorizontalLayoutGroup poseHLG = poseBar.GetComponent<HorizontalLayoutGroup>();
            poseHLG.spacing = 10f;
            poseHLG.childControlWidth = true;
            poseHLG.childControlHeight = true;
            poseHLG.childForceExpandWidth = true;
            poseHLG.childForceExpandHeight = true;

            stanceSlider = CustomizerUIFactory.CreateLabeledSliderCard(poseBar.transform, "Stance", 0f, 1f, false, 0.5f, activeHighlightColor, theme, out stanceValueText, verticalCardRow: false);
            expressionSlider = CustomizerUIFactory.CreateLabeledSliderCard(poseBar.transform, "Expression", 0f, 6f, true, 0f, activeHighlightColor, theme, out expressionValueText, verticalCardRow: false);
            if (stanceSlider != null && stanceSlider.transform.parent != null) stanceSlider.transform.parent.gameObject.SetActive(showStanceSlider);
            if (expressionSlider != null && expressionSlider.transform.parent != null) expressionSlider.transform.parent.gameObject.SetActive(showExpressionSlider);
            poseBar.SetActive(showStanceSlider || showExpressionSlider);
        }

        private void BuildHeaderCategoryAndSubTabBars(Transform headerParent, UIThemeSettings theme)
        {
            GameObject catStrip = new GameObject("ClothingCategoriesBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            catStrip.transform.SetParent(headerParent, false);
            LayoutElement catStripLE = catStrip.GetComponent<LayoutElement>();
            catStripLE.minHeight = 86f;
            catStripLE.preferredHeight = 86f;
            HorizontalLayoutGroup cHLG = catStrip.GetComponent<HorizontalLayoutGroup>();
            cHLG.spacing = 6f;
            cHLG.childControlWidth = true;
            cHLG.childControlHeight = true;
            cHLG.childForceExpandWidth = false;
            cHLG.childForceExpandHeight = true;

            Button catLeftBtn = CustomizerUIFactory.CreateStyledButton(catStrip.transform, "CatScrollLeft", "<", inactiveButtonColor, 18f, theme);
            SetFixedWidthLayout(catLeftBtn.GetComponent<LayoutElement>(), 34f);

            GameObject catScrollObj = CustomizerUIFactory.CreateUIBox("ClothingCategoriesScroll", catStrip.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, theme.GetSecondaryPanelBackground());
            catScrollObj.AddComponent<LayoutElement>().flexibleWidth = 1f;
            ScrollRect catScroll = catScrollObj.AddComponent<ScrollRect>();
            catScroll.horizontal = true;
            catScroll.vertical = false;
            catScroll.movementType = ScrollRect.MovementType.Clamped;
            catScroll.scrollSensitivity = 30f;

            GameObject vp = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            vp.transform.SetParent(catScrollObj.transform, false);
            RectTransform vpRect = vp.GetComponent<RectTransform>();
            vpRect.anchorMin = Vector2.zero; vpRect.anchorMax = Vector2.one; vpRect.offsetMin = new Vector2(4f, 4f); vpRect.offsetMax = new Vector2(-4f, -4f);

            GameObject catRow = new GameObject("ClothingCategoriesRow", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            catRow.transform.SetParent(vp.transform, false);
            RectTransform catRowRect = catRow.GetComponent<RectTransform>();
            catRowRect.anchorMin = Vector2.zero; catRowRect.anchorMax = new Vector2(0f, 1f); catRowRect.pivot = new Vector2(0f, 0.5f);
            catRowRect.offsetMin = Vector2.zero; catRowRect.offsetMax = Vector2.zero;

            GridLayoutGroup catGrid = catRow.GetComponent<GridLayoutGroup>();
            catGrid.cellSize = useCategoryIcons ? new Vector2(64f, 38f) : new Vector2(118f, 36f);
            catGrid.spacing = new Vector2(6f, 6f);
            catGrid.constraint = GridLayoutGroup.Constraint.FixedRowCount;
            catGrid.constraintCount = 2;
            catGrid.startAxis = GridLayoutGroup.Axis.Horizontal;
            catGrid.childAlignment = TextAnchor.MiddleLeft;

            ContentSizeFitter catCsf = catRow.GetComponent<ContentSizeFitter>();
            catCsf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            catCsf.verticalFit = ContentSizeFitter.FitMode.Unconstrained;

            catScroll.viewport = vpRect; catScroll.content = catRowRect;
            categoryTabsContainer = catRow.transform;

            Button catRightBtn = CustomizerUIFactory.CreateStyledButton(catStrip.transform, "CatScrollRight", ">", inactiveButtonColor, 18f, theme);
            SetFixedWidthLayout(catRightBtn.GetComponent<LayoutElement>(), 34f);

            CustomizerUIFactory.RegisterADA(catLeftBtn.gameObject, "Previous Categories", "Scroll category tabs left");
            CustomizerUIFactory.RegisterADA(catRightBtn.gameObject, "Next Categories", "Scroll category tabs right");
            catLeftBtn.onClick.AddListener(() => catScroll.horizontalNormalizedPosition = Mathf.Clamp01(catScroll.horizontalNormalizedPosition - 0.35f));
            catRightBtn.onClick.AddListener(() => catScroll.horizontalNormalizedPosition = Mathf.Clamp01(catScroll.horizontalNormalizedPosition + 0.35f));

            GameObject subBar = new GameObject("SliderSubTabsBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            subBar.transform.SetParent(headerParent, false);
            LayoutElement subLE = subBar.GetComponent<LayoutElement>();
            subLE.minHeight = 40f;
            subLE.preferredHeight = 40f;
            HorizontalLayoutGroup subHLG = subBar.GetComponent<HorizontalLayoutGroup>();
            subHLG.spacing = 6f; subHLG.childControlWidth = true; subHLG.childControlHeight = true; subHLG.childForceExpandWidth = true; subHLG.childForceExpandHeight = true;
            subBar.SetActive(false);
            slidersSubTabsContainer = subBar.transform;
        }

        private static void SetFixedWidthLayout(LayoutElement le, float width)
        {
            if (le == null) return;
            le.minWidth = width;
            le.preferredWidth = width;
            le.flexibleWidth = 0f;
        }

        private void CreateMiddleScrollContainer(Transform panelParent, string scrollName, string contentName, bool useGrid, out ScrollRect sr, out Transform contentTransform)
        {
            GameObject scrollObj = CustomizerUIFactory.CreateUIBox(scrollName, panelParent, Vector2.zero, Vector2.one,
                new Vector2(14f, 212f), new Vector2(-14f, -312f), ActiveUITheme.GetSecondaryPanelBackground());

            sr = scrollObj.AddComponent<ScrollRect>();
            sr.horizontal = false; sr.vertical = true; sr.movementType = ScrollRect.MovementType.Clamped; sr.scrollSensitivity = 35f;

            GameObject vp = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            vp.transform.SetParent(scrollObj.transform, false);
            RectTransform vpRect = vp.GetComponent<RectTransform>();
            vpRect.anchorMin = Vector2.zero; vpRect.anchorMax = Vector2.one; vpRect.offsetMin = new Vector2(4f, 4f); vpRect.offsetMax = new Vector2(-22f, -4f);

            GameObject content = new GameObject(contentName, typeof(RectTransform), typeof(ContentSizeFitter));
            content.transform.SetParent(vp.transform, false);
            RectTransform cRect = content.GetComponent<RectTransform>();
            cRect.anchorMin = new Vector2(0f, 1f); cRect.anchorMax = new Vector2(1f, 1f); cRect.pivot = new Vector2(0.5f, 1f);
            cRect.offsetMin = Vector2.zero; cRect.offsetMax = Vector2.zero;

            if (useGrid)
            {
                GridLayoutGroup grid = content.AddComponent<GridLayoutGroup>();
                int cols = Mathf.Clamp(clothingGridColumns, 2, 3);
                grid.padding = new RectOffset(8, 8, 8, 8);
                grid.spacing = new Vector2(10f, 10f);
                grid.cellSize = cols == 2 ? new Vector2(286f, 126f) : new Vector2(188f, 110f);
                grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                grid.constraintCount = cols;
                grid.childAlignment = TextAnchor.UpperCenter;
            }
            else
            {
                VerticalLayoutGroup vlg = content.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(10, 10, 10, 10);
                vlg.spacing = 8f; vlg.childControlWidth = true; vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
            }
            ContentSizeFitter csf = content.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            GameObject sbObj = CustomizerUIFactory.CreateUIBox("ScrollbarVertical", scrollObj.transform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-18f, 4f), new Vector2(-4f, -4f), new Color(0.15f, 0.17f, 0.22f, 1f));
            Scrollbar sb = sbObj.AddComponent<Scrollbar>(); sb.direction = Scrollbar.Direction.BottomToTop;
            GameObject sbSliding = new GameObject("SlidingArea", typeof(RectTransform));
            sbSliding.transform.SetParent(sbObj.transform, false);
            RectTransform sRect = sbSliding.GetComponent<RectTransform>();
            sRect.anchorMin = Vector2.zero; sRect.anchorMax = Vector2.one; sRect.offsetMin = Vector2.zero; sRect.offsetMax = Vector2.zero;
            GameObject sbHandle = CustomizerUIFactory.CreateUIBox("Handle", sbSliding.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.45f, 0.52f, 0.66f, 1f));
            sb.handleRect = sbHandle.GetComponent<RectTransform>(); sb.targetGraphic = sbHandle.GetComponent<Image>();

            sr.viewport = vpRect; sr.content = cRect; sr.verticalScrollbar = sb; sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            contentTransform = content.transform;
        }

        private Transform CreateChannelStrip(Transform parent, string name, string label, UIThemeSettings theme)
        {
            GameObject strip = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            strip.transform.SetParent(parent, false);
            LayoutElement stripLE = strip.GetComponent<LayoutElement>();
            stripLE.minHeight = 36f;
            stripLE.preferredHeight = 38f;
            HorizontalLayoutGroup hlg = strip.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;

            GameObject lblObj = new GameObject("Label", typeof(RectTransform), typeof(LayoutElement));
            lblObj.transform.SetParent(strip.transform, false);
            SetFixedWidthLayout(lblObj.GetComponent<LayoutElement>(), 72f);
            CustomizerUIFactory.CreateTMPText(lblObj.transform, label, 16f, FontStyles.Bold, theme, theme.GetPanelBackground()).alignment = TextAlignmentOptions.MidlineLeft;

            GameObject row = new GameObject("Channels", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(strip.transform, false);
            row.GetComponent<LayoutElement>().flexibleWidth = 1f;
            HorizontalLayoutGroup rHLG = row.GetComponent<HorizontalLayoutGroup>();
            rHLG.spacing = 8f;
            rHLG.childControlWidth = true;
            rHLG.childControlHeight = true;
            rHLG.childForceExpandWidth = true;
            rHLG.childForceExpandHeight = true;
            return row.transform;
        }

        private Transform CreateColorStrip(Transform parent, string name, string label, UIThemeSettings theme)
        {
            GameObject strip = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            strip.transform.SetParent(parent, false);
            LayoutElement stripLE = strip.GetComponent<LayoutElement>();
            stripLE.minHeight = 68f;
            stripLE.preferredHeight = 68f;
            HorizontalLayoutGroup hlg = strip.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;

            GameObject lblObj = new GameObject("Label", typeof(RectTransform), typeof(LayoutElement));
            lblObj.transform.SetParent(strip.transform, false);
            SetFixedWidthLayout(lblObj.GetComponent<LayoutElement>(), 68f);
            CustomizerUIFactory.CreateTMPText(lblObj.transform, label, 17f, FontStyles.Bold, theme, theme.GetPanelBackground()).alignment = TextAlignmentOptions.MidlineLeft;

            GameObject row = new GameObject("Swatches", typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(strip.transform, false);
            row.GetComponent<LayoutElement>().flexibleWidth = 1f;
            GridLayoutGroup grid = row.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(56f, 30f);
            grid.spacing = new Vector2(8f, 6f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 9;
            grid.childAlignment = TextAnchor.MiddleLeft;
            return row.transform;
        }

        private void WireHeaderActions()
        {
            if (presetLeftButton != null && stageController != null)
            {
                presetLeftButton.onClick.AddListener(stageController.SlideLeft);
                CustomizerUIFactory.RegisterADA(presetLeftButton.gameObject, "Previous Preset", "Slide presets left");
            }
            if (presetRightButton != null && stageController != null)
            {
                presetRightButton.onClick.AddListener(stageController.SlideRight);
                CustomizerUIFactory.RegisterADA(presetRightButton.gameObject, "Next Preset", "Slide presets right");
            }
            if (doneButton != null)
            {
                doneButton.onClick.AddListener(ConfirmAndFinishCustomization);
                CustomizerUIFactory.RegisterADA(doneButton.gameObject, doneButtonLabel, "Confirm character and continue");
            }

            AddHoldSpinTrigger(rotateLeftButton, -1f, "Rotate Character Left");
            AddHoldSpinTrigger(rotateRightButton, 1f, "Rotate Character Right");

            if (wardrobePageButton != null) wardrobePageButton.onClick.AddListener(() => SwitchCustomizerPage(false));
            if (customizePageButton != null) customizePageButton.onClick.AddListener(() => SwitchCustomizerPage(true));
            if (iconTextToggleButton != null) iconTextToggleButton.onClick.AddListener(ToggleCategoryDisplayMode);

            if (stanceSlider != null)
            {
                stanceSlider.onValueChanged.AddListener(val =>
                {
                    if (SelectedPreviewCharacter != null) SelectedPreviewCharacter.SetStance(val);
                    if (stanceValueText != null) stanceValueText.text = $"{Mathf.RoundToInt(Mathf.Clamp01(val) * 100f)}%";
                });
            }
            if (expressionSlider != null)
            {
                expressionSlider.onValueChanged.AddListener(val =>
                {
                    int idx = Mathf.Clamp(Mathf.RoundToInt(val), 0, ExpressionLabels.Length - 1);
                    stageController?.SetSelectedExpression(idx);
                    if (expressionValueText != null) expressionValueText.text = ExpressionLabels[idx];
                });
            }
        }

        private void AddHoldSpinTrigger(Button btn, float dir, string adaLabel)
        {
            if (btn == null || stageController == null) return;
            CustomizerUIFactory.RegisterADA(btn.gameObject, adaLabel, "Hold to rotate character");
            EventTrigger trigger = btn.gameObject.GetComponent<EventTrigger>() ?? btn.gameObject.AddComponent<EventTrigger>();

            var down = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            down.callback.AddListener(_ => stageController.SetSpinDirection(dir));
            trigger.triggers.Add(down);

            var up = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
            up.callback.AddListener(_ => stageController.SetSpinDirection(0f));
            trigger.triggers.Add(up);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => stageController.SetSpinDirection(0f));
            trigger.triggers.Add(exit);
        }

        private void PopulateCategoryTabs()
        {
            if (categoryTabsContainer == null) return;
            CustomizerUIFactory.ClearChildren(categoryTabsContainer);
            categoryButtons.Clear();

            if (categoryTabsContainer.GetComponent<GridLayoutGroup>() is GridLayoutGroup g)
                g.cellSize = useCategoryIcons ? new Vector2(64f, 38f) : new Vector2(118f, 36f);

            UIThemeSettings theme = ActiveUITheme;
            foreach (OutfitCategoryGroup grp in outfitCategories)
            {
                if (grp == null || string.IsNullOrEmpty(grp.categoryName) || !IsCategoryEnabled(grp)) continue;
                string display = !string.IsNullOrEmpty(grp.displayLabel) ? grp.displayLabel : grp.categoryName;
                Button btn = (useCategoryIcons && grp.categoryIcon != null)
                    ? CustomizerUIFactory.CreateIconButton(categoryTabsContainer, $"Tab_{grp.categoryName}", grp.categoryIcon, inactiveButtonColor, theme)
                    : CustomizerUIFactory.CreateStyledButton(categoryTabsContainer, $"Tab_{grp.categoryName}", display, inactiveButtonColor, 16f, theme);

                string cap = grp.categoryName;
                btn.onClick.AddListener(() => SelectCategory(cap));
                CustomizerUIFactory.RegisterADA(btn.gameObject, $"Clothing Category: {display}", "Switch clothing options");
                categoryButtons.Add((grp.categoryName, btn, btn.GetComponent<Image>()));
            }

            if (iconTextToggleButton != null && iconTextToggleButton.GetComponentInChildren<TMP_Text>(true) is TMP_Text t)
                t.text = useCategoryIcons ? "View: Icons" : "View: Text";
        }

        private void RebuildOutfitGrid(string category)
        {
            if (outfitGridContainer == null) return;
            CustomizerUIFactory.ClearChildren(outfitGridContainer);
            outfitButtons.Clear();
            UIThemeSettings theme = ActiveUITheme;

            if (IsOptionalAccessoryCategory(category))
            {
                Button noneBtn = CustomizerUIFactory.CreateStyledButton(outfitGridContainer, $"None_{category}", "None (Remove)", theme.buttonDangerColor, 16f, theme);
                string cap = category;
                noneBtn.onClick.AddListener(() => RemoveOptionalCategoryOnSelected(cap));
                CustomizerUIFactory.RegisterADA(noneBtn.gameObject, $"Remove {category}", $"Clear {category} slot");
            }

            OutfitSystem target = SelectedPreviewCharacter;
            OutfitCategoryGroup grp = outfitCategories.Find(g => string.Equals(g.categoryName, category, StringComparison.OrdinalIgnoreCase));
            if (grp != null && grp.outfits != null)
            {
                foreach (Outfit prefab in grp.outfits)
                {
                    if (!IsOutfitCompatibleWithCharacter(prefab, target)) continue;
                    Button btn = CreateOutfitTileButton(outfitGridContainer, prefab, theme);
                    Outfit cap = prefab;
                    btn.onClick.AddListener(() => EquipOutfitOnSelected(cap));
                    CustomizerUIFactory.RegisterADA(btn.gameObject, $"Equip {CustomizerUIFactory.CleanDisplayName(prefab.name)}", $"Equip in {category}");
                    outfitButtons.Add((prefab, btn, btn.GetComponent<Image>()));
                }
            }

            if (clothingScrollRect != null) clothingScrollRect.verticalNormalizedPosition = 1f;
            RefreshOutfitHighlightsOnly();
        }

        private Button CreateOutfitTileButton(Transform parent, Outfit prefab, UIThemeSettings theme)
        {
            Color bgCol = theme.GetButtonColor(inactiveButtonColor);
            GameObject tile = CustomizerUIFactory.CreateUIBox($"Tile_{prefab.name}", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, bgCol);
            Button btn = tile.AddComponent<Button>();

            if (prefab.OutfitIcon != null)
            {
                GameObject iconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconObj.transform.SetParent(tile.transform, false);
                RectTransform ir = iconObj.GetComponent<RectTransform>();
                ir.anchorMin = new Vector2(0.06f, showItemNamesOnTiles ? 0.24f : 0.08f);
                ir.anchorMax = new Vector2(0.94f, showItemNamesOnTiles ? 0.94f : 0.92f);
                ir.offsetMin = Vector2.zero; ir.offsetMax = Vector2.zero;
                Image img = iconObj.GetComponent<Image>();
                img.sprite = prefab.OutfitIcon; img.preserveAspect = true; img.raycastTarget = false;
            }

            if (showItemNamesOnTiles || prefab.OutfitIcon == null)
            {
                TMP_Text lbl = CustomizerUIFactory.CreateTMPText(tile.transform, CustomizerUIFactory.CleanDisplayName(prefab.name), 15f, FontStyles.Bold, theme, bgCol);
                lbl.rectTransform.anchorMin = Vector2.zero;
                lbl.rectTransform.anchorMax = new Vector2(1f, prefab.OutfitIcon != null ? 0.26f : 1f);
                lbl.rectTransform.offsetMin = new Vector2(4f, 2f); lbl.rectTransform.offsetMax = new Vector2(-4f, -2f);
            }
            return btn;
        }

        private void RefreshOutfitHighlightsOnly()
        {
            OutfitSystem target = SelectedPreviewCharacter;
            Outfit equipped = target != null ? target.GetOutfit(activeCategory) : null;
            string eqKey = equipped != null ? CleanPrefabKey(equipped.name) : string.Empty;

            foreach (var entry in outfitButtons)
            {
                if (entry.bg == null || entry.prefab == null) continue;
                bool active = !string.IsNullOrEmpty(eqKey) && string.Equals(eqKey, CleanPrefabKey(entry.prefab.name), StringComparison.OrdinalIgnoreCase);
                entry.bg.color = active ? activeHighlightColor : inactiveButtonColor;
            }
        }

        private void PopulateColorSwatches()
        {
            if (skinSwatchesContainer != null)
            {
                CustomizerUIFactory.ClearChildren(skinSwatchesContainer);
                skinButtons.Clear();
                foreach (var sw in skinColorSwatches)
                {
                    Button btn = CustomizerUIFactory.CreateColorSwatchButton(skinSwatchesContainer, $"Skin_{sw.label}", sw.color, out Image outline);
                    Color c = sw.color; string lbl = sw.label;
                    btn.onClick.AddListener(() => { ApplySkinColor(c); AccessibleObject.Speak($"Skin color set to {lbl}"); });
                    CustomizerUIFactory.RegisterADA(btn.gameObject, $"Skin Tone: {lbl}", "Change skin tone");
                    skinButtons.Add((c, outline));
                }
            }

            if (clothSwatchesContainer != null)
            {
                CustomizerUIFactory.ClearChildren(clothSwatchesContainer);
                clothButtons.Clear();
                foreach (var sw in clothingColorSwatches)
                {
                    Button btn = CustomizerUIFactory.CreateColorSwatchButton(clothSwatchesContainer, $"Cloth_{sw.label}", sw.color, out Image outline);
                    Color c = sw.color; string lbl = sw.label;
                    btn.onClick.AddListener(() => { ApplyClothingColor(c); AccessibleObject.Speak($"{activeCategory} color set to {lbl}"); });
                    CustomizerUIFactory.RegisterADA(btn.gameObject, $"Clothing Color: {lbl}", "Change current garment color");
                    clothButtons.Add((c, outline));
                }
            }
        }

        private void RebuildClothingChannelTabs()
        {
            if (clothChannelsContainer == null) return;
            CustomizerUIFactory.ClearChildren(clothChannelsContainer);
            clothChannelButtons.Clear();

            Outfit garment = ResolveClothColorTarget(SelectedPreviewCharacter);
            if (clothSwatchesContainer != null && clothSwatchesContainer.parent != null)
                clothSwatchesContainer.parent.gameObject.SetActive(garment != null);

            var valid = new List<(int num, string label)>();
            if (garment != null && garment.ColorChannels != null)
            {
                for (int i = 0; i < garment.ColorChannels.Length; i++)
                {
                    string ch = garment.ColorChannels[i];
                    if (string.IsNullOrWhiteSpace(ch) || IsSkinOrHeadDetailChannel(ch)) continue;
                    valid.Add((i + 1, ch.Trim()));
                }
            }
            if (garment != null && valid.Count == 0) valid.Add((1, "Main"));
            if (valid.Count > 0 && !valid.Exists(c => c.num == activeClothChannel)) activeClothChannel = valid[0].num;

            Transform stripRoot = clothChannelsContainer.parent != null ? clothChannelsContainer.parent : clothChannelsContainer;
            bool showTabs = valid.Count > 1;
            stripRoot.gameObject.SetActive(showTabs);
            if (!showTabs) return;

            UIThemeSettings theme = ActiveUITheme;
            foreach (var ch in valid)
            {
                Button btn = CustomizerUIFactory.CreateStyledButton(clothChannelsContainer, $"Channel_{ch.num}_{ch.label}", ch.label,
                    ch.num == activeClothChannel ? activeHighlightColor : inactiveButtonColor, 15f, theme);
                int captured = ch.num;
                btn.onClick.AddListener(() => SelectClothingChannel(captured));
                CustomizerUIFactory.RegisterADA(btn.gameObject, $"Color Part: {ch.label}", $"Select {ch.label} color channel");
                clothChannelButtons.Add((captured, btn.GetComponent<Image>()));
            }
        }

        private void RefreshColorSwatchHighlights()
        {
            OutfitSystem target = SelectedPreviewCharacter;
            if (target == null) return;
            Outfit skinMaster = ResolveSkinMasterOutfit(target);
            HighlightClosestSwatch(skinButtons, skinMaster != null ? skinMaster.GetColor(1) : (Color?)null);

            Outfit cloth = ResolveClothColorTarget(target);
            HighlightClosestSwatch(clothButtons, cloth != null ? cloth.GetColor(activeClothChannel) : (Color?)null);
        }

        private void HighlightClosestSwatch(List<(Color color, Image outline)> swatches, Color? current)
        {
            int bestIdx = -1;
            float bestDist = 0.08f;
            if (current.HasValue)
            {
                for (int i = 0; i < swatches.Count; i++)
                {
                    float d = Mathf.Abs(swatches[i].color.r - current.Value.r) + Mathf.Abs(swatches[i].color.g - current.Value.g) + Mathf.Abs(swatches[i].color.b - current.Value.b);
                    if (d < bestDist) { bestDist = d; bestIdx = i; }
                }
            }
            for (int i = 0; i < swatches.Count; i++)
                if (swatches[i].outline != null)
                    swatches[i].outline.color = (i == bestIdx) ? activeHighlightColor : new Color(1f, 1f, 1f, 0.25f);
        }

        private void SyncPoseAndExpressionUI()
        {
            OutfitSystem target = SelectedPreviewCharacter;
            float stanceVal = target != null ? Mathf.Clamp01(target.stance) : 0.5f;
            if (stanceSlider != null) stanceSlider.SetValueWithoutNotify(stanceVal);
            if (stanceValueText != null) stanceValueText.text = $"{Mathf.RoundToInt(stanceVal * 100f)}%";

            float exprVal = stageController != null && stageController.SelectedSlot != null ? stageController.SelectedSlot.expressionValue : 0f;
            if (expressionSlider != null) expressionSlider.SetValueWithoutNotify(exprVal);
            if (expressionValueText != null) expressionValueText.text = ExpressionLabels[Mathf.Clamp(Mathf.RoundToInt(exprVal), 0, ExpressionLabels.Length - 1)];
        }

        private void EnsureSlidersPageInitialized()
        {
            if (!enableCustomizeSlidersPage) return;
            if (slidersPageController == null)
                slidersPageController = GetComponent<CustomizerSlidersPageController>() ?? HeartlandComponentTracker.AddComponentTracked<CustomizerSlidersPageController>(gameObject, TrackerTag);

            slidersPageController.SetSectionToggles(showBodySlidersSection, showFaceSlidersSection, showPatternsSection, showDecalsSection, showColorMixSection);
            if (slidersSubTabsContainer != null && slidersContentContainer != null)
                slidersPageController.Initialize(this, slidersSubTabsContainer, slidersContentContainer, slidersScrollRect);
        }

        private void ApplyPanelLayoutHeights()
        {
            if (customizerCanvas == null) return;
            RectTransform panelRect = customizerCanvas.transform.Find("Panel") as RectTransform;
            RectTransform topHeader = customizerCanvas.transform.Find("Panel/TopHeader") as RectTransform;
            RectTransform footerRect = customizerCanvas.transform.Find("Panel/BottomFooter") as RectTransform;

            bool adaPresetsOnly = enableAdaMode && adaBehavior == AdaModeBehavior.PresetsOnly;
            const float footerHeight = 190f;
            float headerHeight = ComputeActiveHeaderHeight(topHeader);
            bool hideFooter = adaPresetsOnly || (isSlidersPageActive && slidersPageController != null && slidersPageController.IsEditingSkinToneSection);

            if (panelRect != null)
            {
                panelRect.anchorMin = adaPresetsOnly ? new Vector2(0f, 1f) : Vector2.zero;
                panelRect.anchorMax = Vector2.one;
                panelRect.pivot = adaPresetsOnly ? new Vector2(0.5f, 1f) : new Vector2(0.5f, 0.5f);
                panelRect.offsetMin = adaPresetsOnly ? new Vector2(0f, -(headerHeight + 24f)) : Vector2.zero;
                panelRect.offsetMax = Vector2.zero;
            }

            if (topHeader != null)
            {
                topHeader.anchorMin = new Vector2(0f, 1f); topHeader.anchorMax = Vector2.one; topHeader.pivot = new Vector2(0.5f, 1f);
                topHeader.offsetMin = new Vector2(14f, -(12f + headerHeight)); topHeader.offsetMax = new Vector2(-14f, -12f);
            }

            if (footerRect != null)
            {
                footerRect.gameObject.SetActive(!hideFooter);
                footerRect.anchorMin = Vector2.zero; footerRect.anchorMax = new Vector2(1f, 0f); footerRect.pivot = new Vector2(0.5f, 0f);
                footerRect.offsetMin = new Vector2(14f, 12f); footerRect.offsetMax = new Vector2(-14f, 12f + footerHeight);
            }

            float middleBottom = hideFooter ? 12f : (12f + footerHeight + 10f);
            Vector2 middleMin = new Vector2(14f, middleBottom);
            Vector2 middleMax = new Vector2(-14f, -(12f + headerHeight + 10f));

            if (clothingScrollRect != null && clothingScrollRect.transform is RectTransform clothRect)
            {
                clothRect.gameObject.SetActive(!adaPresetsOnly && !isSlidersPageActive);
                clothRect.anchorMin = Vector2.zero; clothRect.anchorMax = Vector2.one;
                clothRect.offsetMin = middleMin; clothRect.offsetMax = middleMax;
            }
            if (slidersScrollRect != null && slidersScrollRect.transform is RectTransform slideRect)
            {
                slideRect.gameObject.SetActive(!adaPresetsOnly && isSlidersPageActive);
                slideRect.anchorMin = Vector2.zero; slideRect.anchorMax = Vector2.one;
                slideRect.offsetMin = middleMin; slideRect.offsetMax = middleMax;
            }

            if (panelRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);
        }

        private float ComputeActiveHeaderHeight(RectTransform topHeader)
        {
            if (topHeader == null) return isSlidersPageActive ? 240f : 290f;
            float sum = 0f; int count = 0;
            for (int i = 0; i < topHeader.childCount; i++)
            {
                Transform ch = topHeader.GetChild(i);
                if (!ch.gameObject.activeSelf) continue;
                LayoutElement le = ch.GetComponent<LayoutElement>();
                sum += (le != null && le.preferredHeight > 0f) ? le.preferredHeight : 40f;
                count++;
            }
            if (count > 1) sum += (count - 1) * 8f;
            return Mathf.Max((enableAdaMode && adaBehavior == AdaModeBehavior.PresetsOnly) ? 88f : 140f, sum + 2f);
        }

        private void ApplyAdaModeToUI()
        {
            if (customizerCanvas == null) return;
            bool isPresetsOnly = enableAdaMode && adaBehavior == AdaModeBehavior.PresetsOnly;
            if (isPresetsOnly) isSlidersPageActive = false;

            Transform topHeader = customizerCanvas.transform.Find("Panel/TopHeader");
            if (topHeader != null)
            {
                if (topHeader.Find("PageAndToggleBar") is Transform pb) pb.gameObject.SetActive(!isPresetsOnly && (enableCustomizeSlidersPage || showIconTextToggleButton));
                if (topHeader.Find("PoseExpressionBar") is Transform ps) ps.gameObject.SetActive(!isPresetsOnly && (showStanceSlider || showExpressionSlider));
                if (topHeader.Find("ClothingCategoriesBar") is Transform cb) cb.gameObject.SetActive(!isPresetsOnly && !isSlidersPageActive);
                if (topHeader.Find("SliderSubTabsBar") is Transform sb) sb.gameObject.SetActive(!isPresetsOnly && isSlidersPageActive);
            }

            if (rotateLeftButton != null) rotateLeftButton.gameObject.SetActive(!isPresetsOnly);
            if (rotateRightButton != null) rotateRightButton.gameObject.SetActive(!isPresetsOnly);
            ApplyPanelLayoutHeights();
            accessibilityTabManager?.RefreshNavigableItems();
        }

        public void ApplyTheme(UIThemeSettings overrideSettings)
        {
            if (overrideSettings != null) uiTheme = overrideSettings;
            UIThemeSettings theme = ActiveUITheme;
            if (theme == null) return;

            activeHighlightColor = theme.GetButtonColor(theme.buttonActiveColor);
            inactiveButtonColor = theme.GetButtonColor(theme.buttonNormalColor);

            if (customizerCanvas == null) return;
            if (overrideCanvasSizeFromTheme && customizerCanvas.transform is RectTransform cRect)
            {
                cRect.sizeDelta = new Vector2(Mathf.Max(680f, theme.customizerCanvasSize.x), Mathf.Max(1080f, theme.customizerCanvasSize.y));
                cRect.localScale = Vector3.one * theme.customizerCanvasWorldScale;
            }

            if (customizerCanvas.transform.Find("Panel") is Transform panel && panel.GetComponent<Image>() is Image pImg)
                pImg.color = theme.GetPanelBackground();

            PopulateCategoryTabs();
            SelectCategory(activeCategory);
            slidersPageController?.RebuildSubTabs();
            if (isSlidersPageActive) slidersPageController?.RebuildActiveTabContent();
        }

        private void ConfigureBillboard()
        {
            if (customizerCanvas == null) return;
            CanvasBillboardToMainCamera billboard = customizerCanvas.GetComponent<CanvasBillboardToMainCamera>();
            if (faceMainCamera)
            {
                bool isPCStatic = !XRSettings.isDeviceActive && lockPCCameraDuringCustomization && keepCanvasStaticOnPC;
                if (billboard == null) billboard = customizerCanvas.gameObject.AddComponent<CanvasBillboardToMainCamera>();
                billboard.enabled = true;
                billboard.Configure(CanvasBillboardToMainCamera.BillboardMode.ParallelToCamera, true, canvasFollowsCameraPosition && !isPCStatic, 10f);
            }
            else if (billboard != null) billboard.enabled = false;
        }

        private void ApplyStudioCameraLock(bool lockNow)
        {
            if (XRSettings.isDeviceActive || !lockPCCameraDuringCustomization || playerLocomotion == null) return;
            if (lockNow && !appliedPCCamLock)
            {
                savedPCCamDisabled = playerLocomotion.IsPCCameraMovementDisabled;
                playerLocomotion.SetPCCameraMovementDisabled(true);
                appliedPCCamLock = true;
            }
        }

        private void RestoreStudioCameraLock()
        {
            if (appliedPCCamLock && playerLocomotion != null)
            {
                playerLocomotion.SetPCCameraMovementDisabled(savedPCCamDisabled);
                appliedPCCamLock = false;
            }
        }

        private void ApplyDefaultPalettesIfEnabled()
        {
            if (!useDefaultWarmAndExpandedPalettes) return;
            skinColorSwatches = new List<ColorSwatchPreset>(DefaultSkinSwatches);
            clothingColorSwatches = new List<ColorSwatchPreset>(DefaultClothingSwatches);
        }

        private void EnsureAllCategoryGroupsExist()
        {
            foreach (var spec in CategorySpecs)
            {
                if (!outfitCategories.Exists(g => g != null && string.Equals(g.categoryName, spec.cat, StringComparison.OrdinalIgnoreCase)))
                {
                    outfitCategories.Add(new OutfitCategoryGroup
                    {
                        enabled = !string.Equals(spec.cat, "Body", StringComparison.OrdinalIgnoreCase),
                        categoryName = spec.cat,
                        displayLabel = spec.label
                    });
                }
            }
        }

        private void AutoLoadOutfitsIfEmpty()
        {
            if (!autoLoadOutfitsIfEmpty) return;
            foreach (var grp in outfitCategories)
            {
                if (grp == null || string.IsNullOrEmpty(grp.categoryName) || !IsCategoryEnabled(grp) || (grp.outfits != null && grp.outfits.Count > 0)) continue;
                grp.outfits ??= new List<Outfit>();
                Outfit[] loaded = Resources.LoadAll<Outfit>(grp.categoryName);
                if (loaded == null || loaded.Length == 0) continue;
                Array.Sort(loaded, (a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
                foreach (Outfit item in loaded)
                    if (item != null && item.Type != null && item.showCharacterCreator && !IsDisallowedItem(item)) grp.outfits.Add(item);
            }
        }

        private bool IsCategoryEnabled(OutfitCategoryGroup grp)
        {
            if (grp == null || !grp.enabled) return false;
            return grp.categoryName switch
            {
                "Top" => showTops, "Bottom" => showBottoms, "Feet" => showShoes, "Overall" => showCombinedOutfits,
                "Socks" => showSocks, "Leggings" => showLeggings, "HairFront" => showFrontHair, "HairBack" => showBackHair,
                "UpperFace" => showGlasses, "Hat" => showHats, "HeadAcc" => showHeadAccessories, "Gloves" => showGloves,
                "LowerFace" => showFacialHair, "EyeBrows" => showEyebrows, "Eyes" => showEyes, "Pupil" => showPupils,
                "EyeShine" => showEyeShine, "EyeLashes" => showEyelashes, "FaceDetails" => showFaceDetails,
                "FaceTexture" => showFaceTextures, "BodyType" => showBodyMuscleOverlays, "MakeUpCheeks" => showMakeUpCheeks,
                "MakeUpEyes" => showMakeUpEyes, "MakeUpLips" => showMakeUpLips, "Head" => showHeadStyles,
                "Body" => showBodyStyles, "Teeth" => showTeeth, "UnderUpper" => showUnderwearTops,
                "UnderLower" => showUnderwearBottoms, _ => true
            };
        }

        private string GetFirstEnabledCategoryName()
        {
            foreach (var grp in outfitCategories)
                if (grp != null && !string.IsNullOrEmpty(grp.categoryName) && IsCategoryEnabled(grp)) return grp.categoryName;
            return "Top";
        }

        private bool IsOptionalAccessoryCategory(string cat)
        {
            if (cat is "Top" or "Bottom" or "Feet") return allowRemovingCoreClothing;
            if (cat is "Head" or "Body" or "Eyes" or "Pupil" or "EyeBrows" or "Teeth") return allowRemovingBaseParts;
            return true;
        }

        private bool IsOutfitCompatibleWithCharacter(Outfit item, OutfitSystem target)
        {
            if (item == null || item.Type == null || IsDisallowedItem(item)) return false;
            if (filterByRequiredTags && target != null && item.requiredTags != null)
            {
                foreach (string tag in item.requiredTags)
                    if (!string.IsNullOrWhiteSpace(tag) && !target.ContainsTag(tag)) return false;
            }
            return true;
        }

        private bool IsDisallowedItem(Outfit item) =>
            (string.Equals(item.Type.name, "UnderUpper", StringComparison.OrdinalIgnoreCase) && !showUnderwearTops) ||
            (string.Equals(item.Type.name, "UnderLower", StringComparison.OrdinalIgnoreCase) && !showUnderwearBottoms);

        private void EnsurePresetStaysClothed(OutfitSystem target)
        {
            if (target == null || allowRemovingCoreClothing) return;
            if (target.GetOutfit("Overall") == null)
            {
                if (target.GetOutfit("Top") == null) EquipFallback(target, "Top", fallbackTopPrefab);
                if (target.GetOutfit("Bottom") == null) EquipFallback(target, "Bottom", fallbackBottomPrefab);
            }
            if (target.GetOutfit("Feet") == null) EquipFallback(target, "Feet", fallbackShoesPrefab);
        }

        private void EquipFallback(OutfitSystem target, string category, Outfit explicitFallback)
        {
            Outfit prefab = explicitFallback;
            if (prefab == null)
            {
                var grp = outfitCategories.Find(g => string.Equals(g.categoryName, category, StringComparison.OrdinalIgnoreCase));
                if (grp != null) prefab = grp.outfits.Find(o => o != null && IsOutfitCompatibleWithCharacter(o, target));
            }
            if (prefab == null) return;
            Outfit inst = Instantiate(prefab, target.transform);
            inst.gameObject.name = prefab.name;
            inst.Attach();
        }

        private static void RemoveConflictingOutfitsBeforeEquip(OutfitSystem target, Outfit newOutfit)
        {
            if (newOutfit.IncompatibleSets != null)
                foreach (OutfitType inc in newOutfit.IncompatibleSets)
                    if (inc != null && target.GetOutfit(inc) != null) target.RemoveOutfit(inc, merge: false);

            if ((newOutfit.Type.name == "Top" || newOutfit.Type.name == "Bottom") && target.GetOutfit("Overall") != null)
                target.RemoveOutfit("Overall", merge: false);

            ReactivateNonMerged(target.GetOutfit("Top"));
            ReactivateNonMerged(target.GetOutfit("Bottom"));
        }

        private static void ReactivateNonMerged(Outfit slot)
        {
            if (slot != null && !slot.mergeMesh && !slot.gameObject.activeSelf) slot.gameObject.SetActive(true);
        }

        public static bool IsSkinOrHeadDetailChannel(string ch) =>
            !string.IsNullOrWhiteSpace(ch) && (
                ch.Trim().Equals("Skin Tone", StringComparison.OrdinalIgnoreCase) ||
                ch.Trim().Equals("Shade", StringComparison.OrdinalIgnoreCase) ||
                ch.Trim().Equals("Highlight", StringComparison.OrdinalIgnoreCase) ||
                ch.Trim().Equals("Highlights", StringComparison.OrdinalIgnoreCase) ||
                ch.Trim().Equals("Sclera", StringComparison.OrdinalIgnoreCase) ||
                ch.Trim().Equals("Sclera Edge", StringComparison.OrdinalIgnoreCase) ||
                ch.Trim().Equals("Sclera Shade", StringComparison.OrdinalIgnoreCase) ||
                ch.Trim().Equals("Tongue", StringComparison.OrdinalIgnoreCase));

        private Outfit ResolveClothColorTarget(OutfitSystem target)
        {
            if (target == null || string.IsNullOrEmpty(activeCategory)) return null;
            Outfit garment = target.GetOutfit(activeCategory);
            if (garment != null && garment.inheritColor != null) garment = target.GetOutfit(garment.inheritColor) ?? garment;
            if (garment == null) return null;

            if (garment.ColorChannels != null && garment.ColorChannels.Length > 0)
            {
                bool hasCloth = false;
                foreach (string ch in garment.ColorChannels)
                    if (!string.IsNullOrWhiteSpace(ch) && !IsSkinOrHeadDetailChannel(ch)) { hasCloth = true; break; }
                if (!hasCloth) return null;
            }
            else if (activeCategory is "Head" or "Body" or "BodyType") return null;
            return garment;
        }

        private static Outfit ResolveSkinMasterOutfit(OutfitSystem target)
        {
            Outfit head = target.GetOutfit("Head");
            if (head != null) return head;
            Outfit body = target.GetOutfit("Body");
            return (body != null && body.inheritColor != null) ? (target.GetOutfit(body.inheritColor) ?? body) : body;
        }

        private static string CleanPrefabKey(string raw) => raw.Replace("(Clone)", string.Empty).Replace(" ", string.Empty);
    }
}
