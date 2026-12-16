using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Teen-safe 3D Sliding Preset Carousel + Clothes-Only & Limited-Color Customizer for VR, WebXR, and PC/WebGL:
    /// - Shows 2, 3, or 4 live presets horizontally in view and slides smoothly left/right with < Prev / Next >
    ///   (plus direct PC mouse click or VR controller ray click on any visible character).
    /// - Manual pads (presetPads) are optional: leave empty for automatic horizontal staging, or assign 2-4 custom pads.
    /// - Runs at -300 execution order to disable BoZo's heavy legacy CharacterCreator before CharacterCreator.Awake() runs.
    /// - Auto-loads only dressed "Base" presets and targeted "Top"/"Bottom"/"Feet" folders when Inspector lists are empty.
    /// - Properly awaits BMAC_SaveSystem sequentially so textures never stay black.
    /// </summary>
    [DefaultExecutionOrder(-300)]
    public class PresetOutfitCarouselCustomizer : MonoBehaviour
    {
        public enum VisibleSlotCount
        {
            Two = 2,
            Three = 3,
            Four = 4
        }

        public enum AdaModeBehavior
        {
            Off = 0,
            PresetsOnly = 1,
            SkipToKitchenImmediately = 2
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
            [Tooltip("Optional custom tab display label (defaults to categoryName, or Shoes for Feet).")]
            public string displayLabel;
            [Tooltip("Category icon sprite (auto-populated from BoZo UI textures in Editor).")]
            public Sprite categoryIcon;
            [Tooltip("Optional: leave empty to auto-load outfits from Resources/{categoryName}, or assign specific prefabs.")]
            public List<Outfit> outfits = new List<Outfit>();
        }

        private const string TrackerTag = nameof(PresetOutfitCarouselCustomizer);
        private const string DefaultCreatorCtrlPath = "Assets/BoZo_StylizedModularCharacters/Animations/CharacterCreatorCTRL.controller";

        [Header("Core Managers (Auto-Found If Empty)")]
        [SerializeField] private SingleCharacterManager singleCharacterManager;
        [SerializeField] private BedroomToKitchenTransition transitionManager;
        [SerializeField] private CustomizationDataCollector dataCollector;
        [SerializeField] private OutfitSystem mainCharacter;
        [Tooltip("Optional: BoZo's original CharacterCreator canvas to disable automatically before its Awake() runs.")]
        [SerializeField] private CharacterCreator legacyCharacterCreator;
        [SerializeField] private bool disableLegacyCharacterCreator = true;

        [Header("3D Sliding Carousel (Centered On Main Character)")]
        [Tooltip("How many presets stay active and visible horizontally at once (2, 3, or 4).")]
        [SerializeField] private VisibleSlotCount visiblePresetsCount = VisibleSlotCount.Three;
        [SerializeField] private float slotSpacing = 0.9f;
        [SerializeField] private float arcDepth = 0.14f;
        [SerializeField] private float selectedForwardOffset = 0.28f;
        [SerializeField] private float selectedScale = 1.07f;
        [SerializeField] private float slideSpeed = 8f;
        [SerializeField] private bool wrapAroundCarousel = true;
        [SerializeField] private float characterTurnSpeed = 120f;

        [Header("Editable Scene Stage, High-Poly Circle & Visual Previews")]
        [Tooltip("Optional scene stage parent ('PresetCarouselStage'). Auto-created at mainCharacter's position if left empty.")]
        [SerializeField] private Transform carouselRoot;
        [Tooltip("Editable selection pad ('PresetSelectionRing'). Move/scale it in Scene View; upgraded automatically to a smooth disc mesh.")]
        [SerializeField] private GameObject selectionRing;
        [Range(32, 128)]
        [Tooltip("Radial smoothness of the selection pad (96+ removes jagged low-poly edges).")]
        [SerializeField] private int selectionRingSegments = 96;
        [SerializeField] private Vector3 selectionRingScale = new Vector3(0.75f, 0.01f, 0.75f);
        [Tooltip("If checked, Play Mode spawns presets at the exact positions/rotations of your Edit-Mode preview character copies below instead of using slotSpacing.")]
        [SerializeField] private bool useManualPreviewPositionsOnPlay = false;
        [Tooltip("Auto-filled when running 'Build Editable Preset Previews & Circle in Scene' so you can see & drag real 3D character copies in Scene View.")]
        [SerializeField] private List<Transform> scenePresetPreviewTransforms = new List<Transform>();

        [Header("Preview Rig & Presets")]
        [Tooltip("Optional template prefab for preview characters. Falls back to BSMC_CharacterMergedBase (512px textures).")]
        [SerializeField] private GameObject characterTemplatePrefab;
        [SerializeField] private RuntimeAnimatorController customizationAnimatorController;
        [SerializeField] private OutfitSystem.TextureSize previewTextureSize = OutfitSystem.TextureSize._512;
        [SerializeField] private bool autoLoadPresetsIfEmpty = true;
        [SerializeField] private bool skipUndressedDefaultPresets = true;
        [SerializeField] private List<DataObject> characterPresets = new List<DataObject>();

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
        [Tooltip("Legacy base Body mesh category (disabled by default: removing AnimeBasic hides arms/legs).")]
        [SerializeField] private bool showBodyStyles = false;
        [SerializeField] private bool showTeeth = true;
        [SerializeField] private bool showUnderwearTops = true;
        [SerializeField] private bool showUnderwearBottoms = true;

        [Header("Category Removal Toggles")]
        [Tooltip("Shows the 'None (Remove)' option on Top, Bottom, and Shoes (Feet) and allows leaving them empty.")]
        [SerializeField] private bool allowRemovingCoreClothing = false;
        [Tooltip("Shows the 'None (Remove)' option on Head, Body, Eyes, Pupils, Eyebrows, and Teeth as well.")]
        [SerializeField] private bool allowRemovingBaseParts = false;

        [Header("Pose & Expression Sliders")]
        [SerializeField] private bool showStanceSlider = true;
        [SerializeField] private bool showExpressionSlider = true;

        [Header("Layout, Icons & Customize+ Sliders Page")]
        [Tooltip("Show BoZo UI icons on category tabs instead of text.")]
        [SerializeField] private bool useCategoryIcons = true;
        [Tooltip("Show the quick [Icons / Text] switch button in the header.")]
        [SerializeField] private bool showIconTextToggleButton = true;
        [Range(2, 3)]
        [Tooltip("Number of vertical clothing columns (2 = dual-column layout, 3 = compact).")]
        [SerializeField] private int clothingGridColumns = 2;
        [Tooltip("Show text labels underneath clothing icons (uncheck for pure icon tiles).")]
        [SerializeField] private bool showItemNamesOnTiles = true;
        [Tooltip("Adds a separate toggleable 'Customize+' page containing all Body/Face shapes, bone sliders, Patterns, Decals, and HSV Color Mix.")]
        [SerializeField] private bool enableCustomizeSlidersPage = true;
        [SerializeField] private bool showBodySlidersSection = true;
        [SerializeField] private bool showFaceSlidersSection = true;
        [SerializeField] private bool showPatternsSection = true;
        [SerializeField] private bool showDecalsSection = true;
        [SerializeField] private bool showColorMixSection = true;

        [Header("Style Compatibility Filtering")]
        [Tooltip("Checks each outfit's requiredTags against the active character's tags (matching BoZo CharacterCreator).")]
        [SerializeField] private bool filterByRequiredTags = true;

        [Header("Clothes & Selectables Categories (No Sliders)")]
        [SerializeField] private bool autoLoadOutfitsIfEmpty = true;
        [SerializeField] private List<OutfitCategoryGroup> outfitCategories = new List<OutfitCategoryGroup>
        {
            new OutfitCategoryGroup { enabled = true, categoryName = "Top", displayLabel = "Tops" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Bottom", displayLabel = "Bottoms" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Feet", displayLabel = "Shoes" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Overall", displayLabel = "Full Outfit" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Socks", displayLabel = "Socks" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Leggings", displayLabel = "Leggings" },
            new OutfitCategoryGroup { enabled = true, categoryName = "HairFront", displayLabel = "Hair Front" },
            new OutfitCategoryGroup { enabled = true, categoryName = "HairBack", displayLabel = "Hair Back" },
            new OutfitCategoryGroup { enabled = true, categoryName = "UpperFace", displayLabel = "Glasses" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Hat", displayLabel = "Hats" },
            new OutfitCategoryGroup { enabled = true, categoryName = "HeadAcc", displayLabel = "Head Acc" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Gloves", displayLabel = "Gloves" },
            new OutfitCategoryGroup { enabled = true, categoryName = "LowerFace", displayLabel = "Beards" },
            new OutfitCategoryGroup { enabled = true, categoryName = "EyeBrows", displayLabel = "Eyebrows" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Eyes", displayLabel = "Eyes" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Pupil", displayLabel = "Pupils" },
            new OutfitCategoryGroup { enabled = true, categoryName = "EyeShine", displayLabel = "Eye Shine" },
            new OutfitCategoryGroup { enabled = true, categoryName = "EyeLashes", displayLabel = "Lashes" },
            new OutfitCategoryGroup { enabled = true, categoryName = "FaceDetails", displayLabel = "Face Details" },
            new OutfitCategoryGroup { enabled = true, categoryName = "FaceTexture", displayLabel = "Skin Overlay" },
            new OutfitCategoryGroup { enabled = true, categoryName = "BodyType", displayLabel = "Body" },
            new OutfitCategoryGroup { enabled = true, categoryName = "MakeUpCheeks", displayLabel = "Blush" },
            new OutfitCategoryGroup { enabled = true, categoryName = "MakeUpEyes", displayLabel = "Eyeshadow" },
            new OutfitCategoryGroup { enabled = true, categoryName = "MakeUpLips", displayLabel = "Lipstick" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Head", displayLabel = "Head" },
            new OutfitCategoryGroup { enabled = false, categoryName = "Body", displayLabel = "Base Body" },
            new OutfitCategoryGroup { enabled = true, categoryName = "Teeth", displayLabel = "Teeth" },
            new OutfitCategoryGroup { enabled = true, categoryName = "UnderUpper", displayLabel = "Under Top" },
            new OutfitCategoryGroup { enabled = true, categoryName = "UnderLower", displayLabel = "Under Bottom" }
        };

        [Header("Fallback Clothing Guard")]
        [SerializeField] private Outfit fallbackTopPrefab;
        [SerializeField] private Outfit fallbackBottomPrefab;
        [SerializeField] private Outfit fallbackShoesPrefab;

        [Header("Limited Skin & Clothing Color Palettes")]
        [Tooltip("When enabled, automatically supplies BoZo-calibrated warm skin tones and the expanded 18-color clothing palette (even on existing Scene components). Uncheck to customize swatches manually in Inspector.")]
        [SerializeField] private bool useDefaultWarmAndExpandedPalettes = true;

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

        [SerializeField] private List<ColorSwatchPreset> skinColorSwatches = new List<ColorSwatchPreset>(DefaultSkinSwatches);
        [SerializeField] private List<ColorSwatchPreset> clothingColorSwatches = new List<ColorSwatchPreset>(DefaultClothingSwatches);

        [Header("Canvas Facing & Hover Glow")]
        [SerializeField] private bool faceMainCamera = true;
        [Tooltip("When enabled, the Customizer Canvas also moves live while playing to keep its offset relative to Main Camera.")]
        [SerializeField] private bool canvasFollowsCameraPosition = false;
        [SerializeField] private bool enableHoverGlow = true;
        [SerializeField] private Color hoverGlowColor = new Color(0.25f, 0.85f, 1.0f, 1.0f);
        [SerializeField] private bool useCapsuleOutlineOnly = false;

        [Header("Customizer Canvas (Assign Your Own Canvas To Place Panel Inside)")]
        [Tooltip("Assign your own Canvas here (or let it auto-create once): the script builds ONLY the 'Panel' inside it without changing your Canvas position, rotation, or scale.")]
        [SerializeField] private Canvas customizerCanvas;
        [SerializeField] private Vector3 autoCanvasLocalOffset = new Vector3(-1.25f, 1.05f, 0.85f);
        [SerializeField] private Vector2 autoCanvasSize = new Vector2(680f, 1080f);
        [SerializeField] private float autoCanvasWorldScale = 0.00125f;

        [Header("Highlight Colors")]
        [SerializeField] private Color activeHighlightColor = new Color(0.22f, 0.54f, 0.92f, 1f);
        [SerializeField] private Color inactiveButtonColor = new Color(0.18f, 0.21f, 0.27f, 1f);

        [Header("Standardized UI Theme (Font, Opacity, Color, Size, ADA)")]
        [Tooltip("Optional shared UIThemeSettings asset (falls back to scene UIThemeManager or ADA defaults).")]
        [SerializeField] private UIThemeSettings uiTheme;
        [Tooltip("When checked, applies theme.customizerCanvasSize & world scale when building/updating the Canvas.")]
        [SerializeField] private bool overrideCanvasSizeFromTheme = false;

        [Header("PC Fixed-Camera Studio Mode (ScreenSpace Feel For WorldSpace UI)")]
        [Tooltip("Locks PC camera panning/rotation during customization so WorldSpace UI acts like ScreenSpace UI on PC (VR headset tracking is unaffected; Kitchen look restores on Done).")]
        [SerializeField] private bool lockPCCameraDuringCustomization = true;
        [Tooltip("On non-VR PC, keeps WorldSpace Canvas position stationary parallel to the fixed PC camera.")]
        [SerializeField] private bool keepCanvasStaticOnPC = true;

        [Header("ADA Simplified Mode (Disable Customization)")]
        [Tooltip("Disables all detailed customization so ADA users only pick Presets or go straight to the Kitchen.")]
        [SerializeField] private bool enableAdaMode = false;
        [SerializeField] private AdaModeBehavior adaBehavior = AdaModeBehavior.PresetsOnly;

        [Header("Optional UI Bindings (Auto-Built If Left Empty)")]
        [SerializeField] private TMP_Text presetTitleText;
        [SerializeField] private Button presetLeftButton;
        [SerializeField] private Button presetRightButton;
        [SerializeField] private Transform categoryTabsContainer;
        [SerializeField] private Transform outfitGridContainer;
        [SerializeField] private Transform skinSwatchesContainer;
        [SerializeField] private Transform clothChannelsContainer;
        [SerializeField] private Transform clothSwatchesContainer;
        [SerializeField] private Button rotateLeftButton;
        [SerializeField] private Button rotateRightButton;
        [SerializeField] private Button doneButton;
        [SerializeField] private Slider stanceSlider;
        [SerializeField] private TMP_Text stanceValueText;
        [SerializeField] private Slider expressionSlider;
        [SerializeField] private TMP_Text expressionValueText;
        [SerializeField] private Button wardrobePageButton;
        [SerializeField] private Button customizePageButton;
        [SerializeField] private Button iconTextToggleButton;

        [Header("Events")]
        public UnityEvent<int> OnPresetSelected;

        private static readonly string[] ExpressionLabels =
        {
            "Neutral", "Smile", "Angry", "Sad", "Surprised", "Devious", "Happy"
        };

        private sealed class CarouselSlot
        {
            public int presetIndex;
            public string presetName;
            public GameObject root;
            public OutfitSystem outfitSystem;
            public float yawOffset;
            public float expressionValue;
            public bool isLoaded;
            public bool isLoading;
        }

        private sealed class OutfitButtonEntry
        {
            public Outfit prefab;
            public Button button;
            public Image background;
        }

        private sealed class CategoryButtonEntry
        {
            public string category;
            public Button button;
            public Image background;
        }

        private sealed class SwatchButtonEntry
        {
            public Color color;
            public Button button;
            public Image outline;
        }

        private sealed class ChannelButtonEntry
        {
            public int channelNumber;
            public Button button;
            public Image background;
        }

        private readonly List<CarouselSlot> carouselSlots = new List<CarouselSlot>();
        private readonly Dictionary<DataObject, CharacterData> cachedPresetData = new Dictionary<DataObject, CharacterData>();
        private readonly List<CategoryButtonEntry> categoryButtons = new List<CategoryButtonEntry>();
        private readonly List<OutfitButtonEntry> outfitButtons = new List<OutfitButtonEntry>();
        private readonly List<SwatchButtonEntry> skinButtons = new List<SwatchButtonEntry>();
        private readonly List<ChannelButtonEntry> clothChannelButtons = new List<ChannelButtonEntry>();
        private readonly List<SwatchButtonEntry> clothButtons = new List<SwatchButtonEntry>();

        private AccessibilityTabManager accessibilityTabManager;
        private Material selectionRingMaterial;
        private Mesh smoothDiscMesh;
        private readonly List<Vector3> cachedManualSlotLocalPositions = new List<Vector3>();
        private readonly List<Quaternion> cachedManualSlotLocalRotations = new List<Quaternion>();
        private Vector3 stageWorldPos;
        private Quaternion stageWorldRot = Quaternion.identity;
        private Vector3 mainCharSavedPos;
        private Quaternion mainCharSavedRot;
        private bool mainCharHiddenOffstage;

        private int selectedIndex;
        private int windowStartIndex;
        private float currentVisualWindowStart;
        private string activeCategory = "Top";
        private int activeClothChannel = 1;
        private ScrollRect clothingScrollRect;
        private ScrollRect slidersScrollRect;
        private Transform slidersSubTabsContainer;
        private Transform slidersContentContainer;
        private CustomizerSlidersPageController slidersPageController;
        private bool isSlidersPageActive;
        private float spinDirection;
        private bool isInitialized;
        private bool isConfirming;
        private HouseCustomizerAutoSetup houseAutoSetup;
        private bool savedHousePCCamDisabled;
        private bool appliedPCCameraLock;
        private CameraController disabledBoZoCamCtrl;

        public static PresetOutfitCarouselCustomizer ActivePCCameraLockInstance { get; private set; }

        public int SelectedPresetIndex => selectedIndex;
        public string ActiveCategory => activeCategory;
        public int ActiveClothChannel => activeClothChannel;
        public Color ActiveHighlightColor => activeHighlightColor;
        public Color InactiveButtonColor => inactiveButtonColor;
        public IReadOnlyList<ColorSwatchPreset> SkinColorSwatches => skinColorSwatches;
        public IReadOnlyList<ColorSwatchPreset> ClothingColorSwatches => clothingColorSwatches;
        public UIThemeSettings ActiveUITheme => UIThemeSettings.Resolve(uiTheme);
        public OutfitSystem SelectedPreviewCharacter =>
            (selectedIndex >= 0 && selectedIndex < carouselSlots.Count) ? carouselSlots[selectedIndex].outfitSystem : null;

        private static readonly (string category, string iconFile)[] DefaultCategoryIconFiles =
        {
            ("Top", "UI_Icon_Top.png"),
            ("Bottom", "UI_Icon_Bottom.png"),
            ("Feet", "UI_Icon_Feet.png"),
            ("Overall", "UI_Icon_Overall.png"),
            ("Socks", "UI_Icon_Socks.png"),
            ("Leggings", "UI_Icon_Leggings.png"),
            ("HairFront", "UI_Icon_HairFront.png"),
            ("HairBack", "UI_Icon_HairBack.png"),
            ("UpperFace", "UI_Icon_UpperFace.png"),
            ("Hat", "UI_Icon_Hat.png"),
            ("HeadAcc", "UI_Icon_HeadAcc.png"),
            ("Gloves", "UI_Icon_Hands.png"),
            ("LowerFace", "UI_Icon_LowerFace.png"),
            ("EyeBrows", "UI_Icon_EyeBrows.png"),
            ("Eyes", "UI_Icon_Eyes.png"),
            ("Pupil", "UI_Icon_Pupil.png"),
            ("EyeShine", "UI_Icon_EyeShine.png"),
            ("EyeLashes", "UI_Icon_EyeLashes.png"),
            ("FaceDetails", "UI_Icon_FaceDetails.png"),
            ("FaceTexture", "UI_Icon_FaceTextures.png"),
            ("BodyType", "UI_Icon_Body.png"),
            ("MakeUpCheeks", "UI_Icon_MakeUpCheeks.png"),
            ("MakeUpEyes", "UI_Icon_MakeUpEyes.png"),
            ("MakeUpLips", "UI_Icon_MakeUpLips.png"),
            ("Head", "UI_Icon_Head.png"),
            ("Body", "UI_Icon_Body.png"),
            ("Teeth", "UI_Icon_Teeth.png"),
            ("UnderUpper", "UI_Icon_UnderUpper.png"),
            ("UnderLower", "UI_Icon_UnderLower.png")
        };

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (customizationAnimatorController == null)
            {
                customizationAnimatorController = UnityEditor.AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(DefaultCreatorCtrlPath);
            }
            PopulateCategoryIconsInEditor();
        }

        [ContextMenu("Populate Category Icons")]
        public void PopulateCategoryIconsInEditor()
        {
            if (outfitCategories == null) return;
            const string iconRoot = "Assets/BoZo_StylizedModularCharacters/Textures/UI/";
            bool dirty = false;
            for (int i = 0; i < outfitCategories.Count; i++)
            {
                OutfitCategoryGroup grp = outfitCategories[i];
                if (grp == null) continue;

                // Migrate legacy "Muscles" label on BodyType -> "Body" and fix old wrong Shoulders icon.
                if (string.Equals(grp.categoryName, "BodyType", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Equals(grp.displayLabel, "Muscles", StringComparison.OrdinalIgnoreCase))
                    {
                        grp.displayLabel = "Body";
                        dirty = true;
                    }
                    if (grp.categoryIcon != null && string.Equals(grp.categoryIcon.name, "UI_Icon_Shoulders", StringComparison.OrdinalIgnoreCase))
                    {
                        grp.categoryIcon = null;
                    }
                }
                else if (string.Equals(grp.categoryName, "Body", StringComparison.OrdinalIgnoreCase) &&
                         string.Equals(grp.displayLabel, "Body", StringComparison.OrdinalIgnoreCase))
                {
                    grp.displayLabel = "Base Body";
                    dirty = true;
                }

                if (grp.categoryIcon != null) continue;
                Sprite s = FindEditorCategoryIcon(iconRoot, grp.categoryName);
                if (s != null)
                {
                    grp.categoryIcon = s;
                    dirty = true;
                }
            }
            if (dirty && !Application.isPlaying)
                UnityEditor.EditorUtility.SetDirty(this);
        }

        private static Sprite FindEditorCategoryIcon(string iconRoot, string categoryName)
        {
            for (int i = 0; i < DefaultCategoryIconFiles.Length; i++)
            {
                if (!string.Equals(DefaultCategoryIconFiles[i].category, categoryName, StringComparison.OrdinalIgnoreCase))
                    continue;

                string fullPath = iconRoot + DefaultCategoryIconFiles[i].iconFile;
                Sprite s = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(fullPath);
                if (s != null) return s;

                UnityEngine.Object[] subAssets = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(fullPath);
                for (int a = 0; a < subAssets.Length; a++)
                {
                    if (subAssets[a] is Sprite subSprite)
                        return subSprite;
                }
            }
            return null;
        }
#endif

        private void Awake()
        {
            ResolveSceneReferences();
            DisableLegacyCreatorIfRequested();
            ApplyDefaultWarmAndExpandedPalettesIfEnabled();
            AutoPopulatePresetsAndOutfitsIfEmpty();
        }

        private async void Start()
        {
            accessibilityTabManager = FindFirstObjectByType<AccessibilityTabManager>();
            ApplyPCCameraLock(true);
            EnsureCameraPhysicsRaycaster();

            if (enableAdaMode && adaBehavior == AdaModeBehavior.SkipToKitchenImmediately)
            {
                await ExecuteAdaSkipToKitchenAsync();
                return;
            }

            SpawnCarouselSlots();
            CreateCanvasIfNeeded();
            SyncSingleCharacterManagerCanvasRoot();
            HideMainCharacterIfSeparate();

            // Position the canvas and initial visible slots right away so UI & stage appear immediately.
            activeCategory = GetFirstEnabledCategoryName();

            PopulateCategoryTabs();
            PopulateColorSwatches();
            SelectCategory(activeCategory);
            SelectPreset(0, snapPosition: true);
            UpdateCarouselSlidePositions();
            ApplyAdaModeToUI();

            if (customizerCanvas != null)
            {
                customizerCanvas.gameObject.SetActive(true);
                customizerCanvas.enabled = true;
            }

            isInitialized = true;
            accessibilityTabManager?.RefreshNavigableItems();

            // Sequentially load CharacterData onto each spawned character safely.
            await LoadCarouselPresetsSequentiallyAsync();
            if (this == null) return;

            RebuildOutfitGrid(activeCategory);
            RebuildClothingChannelTabs();
            RefreshColorSwatchHighlights();
            SyncPoseAndExpressionUI();
            if (isSlidersPageActive && slidersPageController != null)
                slidersPageController.RebuildActiveTabContent();
            UpdateTitleText();
            ApplyAdaModeToUI();
        }

        private void Update()
        {
            if (!isInitialized || carouselSlots.Count == 0) return;

            UpdateCarouselSlidePositions();

            if (Mathf.Abs(spinDirection) > 0.01f && selectedIndex >= 0 && selectedIndex < carouselSlots.Count)
            {
                carouselSlots[selectedIndex].yawOffset += spinDirection * characterTurnSpeed * Time.deltaTime;
            }
        }

        private void OnDestroy()
        {
            RestorePCCameraLock();

            if (mainCharHiddenOffstage && mainCharacter != null && !isConfirming)
            {
                mainCharacter.transform.SetPositionAndRotation(mainCharSavedPos, mainCharSavedRot);
            }

            if (selectionRingMaterial != null)
                Destroy(selectionRingMaterial);

            if (smoothDiscMesh != null)
                Destroy(smoothDiscMesh);

            cachedPresetData.Clear();
            carouselSlots.Clear();
        }

        /// <summary>
        /// Slides the horizontal carousel left and selects the previous preset.
        /// </summary>
        public void SlideLeft()
        {
            StepSelection(-1);
        }

        /// <summary>
        /// Slides the horizontal carousel right and selects the next preset.
        /// </summary>
        public void SlideRight()
        {
            StepSelection(1);
        }

        /// <summary>
        /// Selects a preset by index and shifts the horizontal window smoothly so it stays in view.
        /// </summary>
        public void SelectPreset(int index, bool snapPosition = false)
        {
            if (carouselSlots.Count == 0) return;

            selectedIndex = Mathf.Clamp(index, 0, carouselSlots.Count - 1);
            int visible = GetEffectiveVisibleCount();

            if (carouselSlots.Count <= visible)
            {
                windowStartIndex = 0;
            }
            else if (snapPosition || !IsIndexInWindow(selectedIndex, windowStartIndex, visible, carouselSlots.Count))
            {
                windowStartIndex = WrapOrClampIndex(selectedIndex - (visible - 1) / 2);
            }

            if (snapPosition)
                currentVisualWindowStart = windowStartIndex;

            if (isInitialized && !carouselSlots[selectedIndex].isLoaded && !carouselSlots[selectedIndex].isLoading)
            {
                _ = EnsureSlotLoadedAsync(carouselSlots[selectedIndex], selectedIndex);
            }

            UpdateTitleText();
            if (filterByRequiredTags)
                RebuildOutfitGrid(activeCategory);
            else
                RefreshOutfitHighlightsOnly();
            RebuildClothingChannelTabs();
            RefreshColorSwatchHighlights();
            SyncPoseAndExpressionUI();
            if (isSlidersPageActive && slidersPageController != null)
                slidersPageController.RebuildActiveTabContent();
            OnPresetSelected?.Invoke(selectedIndex);
        }

        /// <summary>
        /// Switches the active clothing category tab and rebuilds outfit tiles.
        /// </summary>
        public void SelectCategory(string category)
        {
            if (string.IsNullOrEmpty(category)) return;
            activeCategory = category;

            foreach (CategoryButtonEntry tab in categoryButtons)
            {
                if (tab.background != null)
                {
                    bool isMatch = string.Equals(tab.category, activeCategory, StringComparison.OrdinalIgnoreCase);
                    tab.background.color = isMatch ? activeHighlightColor : inactiveButtonColor;
                }
            }

            RebuildOutfitGrid(activeCategory);
            RebuildClothingChannelTabs();
            RefreshColorSwatchHighlights();
            accessibilityTabManager?.RefreshNavigableItems();
        }

        /// <summary>
        /// Equips a clothing prefab onto the selected preset character and highlights only that single tile.
        /// </summary>
        public async void EquipOutfitOnSelected(Outfit outfitPrefab)
        {
            if (enableAdaMode) return;
            OutfitSystem target = SelectedPreviewCharacter;
            if (target == null || outfitPrefab == null || outfitPrefab.Type == null) return;
            if (IsDisallowedItem(outfitPrefab)) return;

            RemoveConflictingOutfitsBeforeEquip(target, outfitPrefab);

            Outfit instance = Instantiate(outfitPrefab, target.transform);
            instance.gameObject.name = outfitPrefab.name;
            instance.Attach();

            await Task.Yield();
            if (this == null) return;

            EnsurePresetStaysClothed(target);
            if (filterByRequiredTags)
                RebuildOutfitGrid(activeCategory);
            else
                RefreshOutfitHighlightsOnly();
            RebuildClothingChannelTabs();
            RefreshColorSwatchHighlights();
            if (isSlidersPageActive && slidersPageController != null)
                slidersPageController.RebuildActiveTabContent();

            AccessibleObject.Speak($"Equipped {CleanDisplayName(outfitPrefab.name)}");
        }

        private static void RemoveConflictingOutfitsBeforeEquip(OutfitSystem target, Outfit newOutfit)
        {
            if (target == null || newOutfit == null || newOutfit.Type == null) return;

            if (newOutfit.IncompatibleSets != null)
            {
                for (int i = 0; i < newOutfit.IncompatibleSets.Length; i++)
                {
                    OutfitType incompatibleType = newOutfit.IncompatibleSets[i];
                    if (incompatibleType != null && target.GetOutfit(incompatibleType) != null)
                        target.RemoveOutfit(incompatibleType, merge: false);
                }
            }

            string typeName = newOutfit.Type.name;
            bool isTopOrBottom = string.Equals(typeName, "Top", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(typeName, "Bottom", StringComparison.OrdinalIgnoreCase);
            if (isTopOrBottom && target.GetOutfit("Overall") != null)
            {
                target.RemoveOutfit("Overall", merge: false);
            }

            // Re-enable any non-merged complementary slot that was deactivated by Overall's HideTypes.
            ReactivateNonMergedOutfitIfNeeded(target.GetOutfit("Top"));
            ReactivateNonMergedOutfitIfNeeded(target.GetOutfit("Bottom"));
        }

        private static void ReactivateNonMergedOutfitIfNeeded(Outfit slotOutfit)
        {
            if (slotOutfit != null && !slotOutfit.mergeMesh && !slotOutfit.gameObject.activeSelf)
                slotOutfit.gameObject.SetActive(true);
        }

        /// <summary>
        /// Applies a curated skin-tone swatch to Head (master skin) so Body & face update cleanly.
        /// </summary>
        public void ApplySkinColor(Color baseSkinColor)
        {
            if (enableAdaMode) return;
            OutfitSystem target = SelectedPreviewCharacter;
            if (target == null) return;

            Outfit skinMaster = ResolveSkinMasterOutfit(target);
            if (skinMaster == null) return;

            Color shade = DeriveSkinShade(baseSkinColor);
            Color highlight = DeriveSkinHighlight(baseSkinColor);

            skinMaster.SetColor(baseSkinColor, 1, invokeEvent: false);
            if (skinMaster.ColorChannels != null && skinMaster.ColorChannels.Length >= 2)
                skinMaster.SetColor(shade, 2, invokeEvent: false);
            if (skinMaster.ColorChannels != null && skinMaster.ColorChannels.Length >= 3)
                skinMaster.SetColor(highlight, 3, invokeEvent: false);

            skinMaster.SetColor(baseSkinColor, 1, invokeEvent: true);
            RefreshColorSwatchHighlights();
        }

        /// <summary>
        /// Selects which clothing color channel (1 = Primary, 2 = Secondary, 3 = Tertiary, etc.) the color swatches edit.
        /// </summary>
        public void SelectClothingChannel(int channelNumber)
        {
            activeClothChannel = Mathf.Max(1, channelNumber);
            foreach (ChannelButtonEntry entry in clothChannelButtons)
            {
                if (entry.background != null)
                    entry.background.color = (entry.channelNumber == activeClothChannel) ? activeHighlightColor : inactiveButtonColor;
            }
            RefreshColorSwatchHighlights();
        }

        /// <summary>
        /// Applies a curated clothing swatch to the active channel (Primary / Secondary / Tertiary)
        /// of the currently equipped garment in activeCategory.
        /// </summary>
        public void ApplyClothingColor(Color clothColor)
        {
            if (enableAdaMode) return;
            OutfitSystem target = SelectedPreviewCharacter;
            if (target == null || string.IsNullOrEmpty(activeCategory)) return;

            Outfit colorTarget = ResolveClothColorTarget(target);
            if (colorTarget == null) return;

            int maxChannels = (colorTarget.ColorChannels != null && colorTarget.ColorChannels.Length > 0)
                ? colorTarget.ColorChannels.Length
                : 1;
            int channel = Mathf.Clamp(activeClothChannel, 1, maxChannels);

            colorTarget.SetColor(clothColor, channel, invokeEvent: true);
            RefreshColorSwatchHighlights();
        }

        /// <summary>
        /// Transfers the chosen customized preset onto mainCharacter and transitions to the Kitchen.
        /// </summary>
        public async void ConfirmAndFinishCustomization()
        {
            if (isConfirming) return;
            isConfirming = true;

            try
            {
                OutfitSystem chosenPreview = SelectedPreviewCharacter;
                if (chosenPreview != null && mainCharacter != null)
                {
                    EnsurePresetStaysClothed(chosenPreview);
                    CharacterData finalData = BMAC_SaveSystem.GetCharacterData(chosenPreview);

                    float chosenExpression = (selectedIndex >= 0 && selectedIndex < carouselSlots.Count)
                        ? carouselSlots[selectedIndex].expressionValue
                        : 0f;

                    if (mainCharHiddenOffstage)
                    {
                        mainCharacter.transform.SetPositionAndRotation(mainCharSavedPos, mainCharSavedRot);
                        mainCharHiddenOffstage = false;
                    }

                    await LoadCharacterSafelyAsync(mainCharacter, finalData);
                    if (mainCharacter != null && mainCharacter.animator != null)
                        SetAnimatorFloatIfExists(mainCharacter.animator, "Expression", chosenExpression);
                }

                if (carouselRoot != null)
                    carouselRoot.gameObject.SetActive(false);

                if (selectionRing != null)
                    selectionRing.SetActive(false);

                if (customizerCanvas != null)
                    customizerCanvas.gameObject.SetActive(false);

                RestorePCCameraLock();

                if (transitionManager != null)
                    transitionManager.CompleteCustomizationAndMoveToKitchen();
                else if (singleCharacterManager != null)
                    singleCharacterManager.FinishCustomization();
            }
            finally
            {
                isConfirming = false;
            }
        }

        /// <summary>
        /// Undoes tracked helper GameObjects and components created by PresetOutfitCarouselCustomizer.
        /// </summary>
        [ContextMenu("Undo Auto-Added Items")]
        public void UndoAutoAddedItems()
        {
            AutoAddedComponentTracker.UndoBySource(TrackerTag);
        }

        private int GetEffectiveVisibleCount()
        {
            if (useManualPreviewPositionsOnPlay && scenePresetPreviewTransforms != null && scenePresetPreviewTransforms.Count >= 2)
                return Mathf.Clamp(scenePresetPreviewTransforms.Count, 2, 4);
            return Mathf.Clamp((int)visiblePresetsCount, 2, 4);
        }

        private void StepSelection(int delta)
        {
            if (carouselSlots.Count == 0) return;

            int visible = Mathf.Min(GetEffectiveVisibleCount(), carouselSlots.Count);
            int nextIndex = wrapAroundCarousel
                ? WrapOrClampIndex(selectedIndex + delta)
                : Mathf.Clamp(selectedIndex + delta, 0, carouselSlots.Count - 1);

            if (carouselSlots.Count > visible)
            {
                windowStartIndex = WrapOrClampIndex(windowStartIndex + delta);
            }

            SelectPreset(nextIndex);
        }

        private int WrapOrClampIndex(int idx)
        {
            int count = carouselSlots.Count;
            if (count <= 0) return 0;
            if (!wrapAroundCarousel) return Mathf.Clamp(idx, 0, count - 1);
            return ((idx % count) + count) % count;
        }

        /// <summary>
        /// Spawns visible 3D character preview copies + smooth selection ring around mainCharacter
        /// in Edit Mode so you can see, position, and frame everything before Play Mode.
        /// </summary>
        [ContextMenu("Build Editable Preset Previews & Circle in Scene")]
        public void BuildEditableStagePreviewsInScene()
        {
            ResolveSceneReferences();
            ClearEditModeCharacterPreviews();

            EnsureCarouselRootAndTransform(isEditModeBuild: true);
            CreateSelectionRing(isEditModeBuild: true);

            GameObject fallbackTemplate = characterTemplatePrefab != null
                ? characterTemplatePrefab
                : Resources.Load<GameObject>("BSMC_CharacterMergedBase");
            bool clonedFromSceneMain = false;
            if (fallbackTemplate == null && mainCharacter != null)
            {
                fallbackTemplate = mainCharacter.gameObject;
                clonedFromSceneMain = mainCharacter.initalized;
            }

            if (fallbackTemplate == null)
            {
                Debug.LogWarning("[PresetOutfitCarouselCustomizer] No character template or mainCharacter found for Edit-Mode preview.", this);
                return;
            }

            int visible = Mathf.Clamp((int)visiblePresetsCount, 2, 4);
            float halfSpan = (visible - 1) * 0.5f;
            scenePresetPreviewTransforms.Clear();

            for (int i = 0; i < visible; i++)
            {
                float centeredSlot = i - halfSpan;
                float normDist = halfSpan > 0.01f ? Mathf.Abs(centeredSlot) / halfSpan : 0f;
                bool isSel = i == 0;
                float localX = -centeredSlot * slotSpacing;
                float localZ = (normDist * normDist) * arcDepth + (isSel ? selectedForwardOffset : 0f);
                Vector3 localPos = new Vector3(localX, 0f, localZ);

                GameObject preview = Instantiate(fallbackTemplate, carouselRoot);
                preview.name = $"EditPreview_Slot_{i}";
                preview.transform.localPosition = localPos;
                preview.transform.localRotation = Quaternion.identity;
                preview.transform.localScale = Vector3.one * (isSel ? selectedScale : 1f);
                StripGameplayScriptsForEditPreview(preview, clonedFromSceneMain);

#if UNITY_EDITOR
                if (!Application.isPlaying)
                    UnityEditor.Undo.RegisterCreatedObjectUndo(preview, "Create EditPreview_Slot");
#endif

                scenePresetPreviewTransforms.Add(preview.transform);
                if (isSel && selectionRing != null)
                {
                    float ringY = Mathf.Abs(selectionRing.transform.localPosition.y) > 0.0001f ? selectionRing.transform.localPosition.y : 0.015f;
                    selectionRing.transform.localPosition = new Vector3(localPos.x, ringY, localPos.z);
                    selectionRing.SetActive(true);
                }
            }

#if UNITY_EDITOR
            if (!Application.isPlaying)
                UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        [ContextMenu("Clear Edit-Mode Character Previews")]
        public void ClearEditModeCharacterPreviews()
        {
            for (int i = 0; i < scenePresetPreviewTransforms.Count; i++)
            {
                Transform t = scenePresetPreviewTransforms[i];
                if (t == null || (mainCharacter != null && t.gameObject == mainCharacter.gameObject)) continue;
                if (Application.isPlaying) Destroy(t.gameObject);
                else DestroyImmediate(t.gameObject);
            }
            scenePresetPreviewTransforms.Clear();

            if (carouselRoot != null)
            {
                for (int i = carouselRoot.childCount - 1; i >= 0; i--)
                {
                    Transform ch = carouselRoot.GetChild(i);
                    if (ch.name.StartsWith("EditPreview_Slot_", StringComparison.Ordinal))
                    {
                        if (Application.isPlaying) Destroy(ch.gameObject);
                        else DestroyImmediate(ch.gameObject);
                    }
                }
            }
        }

        [ContextMenu("Build All Editable Scene Objects (Stage + UI Panel)")]
        public void BuildAllEditableInScene()
        {
            BuildEditableStagePreviewsInScene();
            BuildEditableCanvasInScene();
        }

        private void EnsureCarouselRootAndTransform(bool isEditModeBuild)
        {
            if (carouselRoot == null)
            {
                GameObject existing = GameObject.Find("PresetCarouselStage");
                if (existing != null) carouselRoot = existing.transform;
            }

            if (carouselRoot == null)
            {
                GameObject stageObj = (!isEditModeBuild && Application.isPlaying)
                    ? AutoAddedComponentTracker.CreateGameObjectTracked("PresetCarouselStage", TrackerTag)
                    : new GameObject("PresetCarouselStage");
#if UNITY_EDITOR
                if (!Application.isPlaying)
                    UnityEditor.Undo.RegisterCreatedObjectUndo(stageObj, "Create PresetCarouselStage");
#endif
                carouselRoot = stageObj.transform;
            }

            carouselRoot.SetPositionAndRotation(stageWorldPos, stageWorldRot);
            carouselRoot.gameObject.SetActive(true);
        }

        private static void StripGameplayScriptsForEditPreview(GameObject previewObj, bool removeExistingOutfits)
        {
            if (previewObj == null) return;
            foreach (Behaviour beh in previewObj.GetComponentsInChildren<Behaviour>(true))
            {
                if (beh == null || beh is Animator) continue;
                if (beh.GetType().Namespace == "Bozo.ModularCharacters" ||
                    beh is BoZoULipSyncBridge ||
                    beh is CharacterDialogueController ||
                    beh is SingleCharacterManager)
                {
                    beh.enabled = false;
                }
            }
            if (removeExistingOutfits)
            {
                foreach (Outfit o in previewObj.GetComponentsInChildren<Outfit>(true))
                {
                    if (Application.isPlaying) Destroy(o.gameObject);
                    else DestroyImmediate(o.gameObject);
                }
            }
        }

        private void SpawnCarouselSlots()
        {
            carouselSlots.Clear();
            EnsureCarouselRootAndTransform(isEditModeBuild: false);

            cachedManualSlotLocalPositions.Clear();
            cachedManualSlotLocalRotations.Clear();
            if (useManualPreviewPositionsOnPlay && scenePresetPreviewTransforms != null)
            {
                for (int i = 0; i < scenePresetPreviewTransforms.Count; i++)
                {
                    Transform pt = scenePresetPreviewTransforms[i];
                    if (pt == null) continue;
                    cachedManualSlotLocalPositions.Add(carouselRoot.InverseTransformPoint(pt.position));
                    cachedManualSlotLocalRotations.Add(Quaternion.Inverse(carouselRoot.rotation) * pt.rotation);
                }
            }

            ClearEditModeCharacterPreviews();
            CreateSelectionRing(isEditModeBuild: false);

            GameObject fallbackTemplate = characterTemplatePrefab != null
                ? characterTemplatePrefab
                : Resources.Load<GameObject>("BSMC_CharacterMergedBase");
            bool clonedFromSceneMain = false;
            if (fallbackTemplate == null && mainCharacter != null)
            {
                fallbackTemplate = mainCharacter.gameObject;
                clonedFromSceneMain = mainCharacter.initalized;
            }

            if (fallbackTemplate == null)
            {
                Debug.LogWarning("[PresetOutfitCarouselCustomizer] No character template or mainCharacter found.", this);
                return;
            }

            int totalToSpawn = Mathf.Max(characterPresets.Count, GetEffectiveVisibleCount());
            GameObject spawnHolder = new GameObject("_CarouselSpawnHolder");
            spawnHolder.SetActive(false);

            try
            {
                for (int i = 0; i < totalToSpawn; i++)
                {
                    string presetName = (i < characterPresets.Count && characterPresets[i] != null)
                        ? characterPresets[i].name
                        : $"Character {i + 1}";

                    GameObject clone = Instantiate(fallbackTemplate, stageWorldPos, stageWorldRot, spawnHolder.transform);
                    clone.SetActive(false);
                    clone.transform.SetParent(carouselRoot, true);
                    clone.name = $"PresetPreview_{presetName}";
                    StripGameplayScriptsFromPreview(clone, removeExistingOutfits: clonedFromSceneMain);

                    OutfitSystem sys = clone.GetComponent<OutfitSystem>();
                    if (sys == null)
                    {
                        Destroy(clone);
                        continue;
                    }

                    sys.loadMode = OutfitSystem.LoadMode.Manual;
                    sys.characterData = null;
                    sys.isStatic = false;
                    sys.async = false;
                    sys.cleanAfterMerge = false;
                    sys.cleanScriptsAfterPrefab = false;
                    sys._textureSize = previewTextureSize;
                    if (mainCharacter != null && mainCharacter.mergeMaterial != null && sys.mergeMaterial == null)
                        sys.mergeMaterial = mainCharacter.mergeMaterial;

                    if (sys.animator != null && customizationAnimatorController != null)
                        sys.animator.runtimeAnimatorController = customizationAnimatorController;

                    AddClickableHandle(clone, carouselSlots.Count);

                    clone.SetActive(true);

                    CarouselSlot newSlot = new CarouselSlot
                    {
                        presetIndex = carouselSlots.Count,
                        presetName = presetName,
                        root = clone,
                        outfitSystem = sys
                    };
                    sys.OnMergeComplete.AddListener(() => ApplySlotExpression(newSlot));
                    sys.OnColorChanged.AddListener(() => ApplySlotExpression(newSlot));
                    carouselSlots.Add(newSlot);
                }
            }
            finally
            {
                Destroy(spawnHolder);
            }
        }

        private async Task LoadCarouselPresetsSequentiallyAsync()
        {
            await Task.Yield();
            if (this == null) return;

            int visible = Mathf.Min(GetEffectiveVisibleCount(), carouselSlots.Count);
            var orderedIndices = new List<int>(carouselSlots.Count);

            // Phase 1: Load currently visible window slots first so stage renders right away.
            for (int offset = 0; offset < visible; offset++)
            {
                int idx = WrapOrClampIndex(windowStartIndex + offset);
                if (!orderedIndices.Contains(idx))
                    orderedIndices.Add(idx);
            }

            // Phase 2: Warm up remaining presets smoothly in the background.
            for (int i = 0; i < carouselSlots.Count; i++)
            {
                if (!orderedIndices.Contains(i))
                    orderedIndices.Add(i);
            }

            for (int k = 0; k < orderedIndices.Count; k++)
            {
                int slotIdx = orderedIndices[k];
                CarouselSlot slot = carouselSlots[slotIdx];
                if (slot.outfitSystem == null) continue;

                await EnsureSlotLoadedAsync(slot, slotIdx);
                if (this == null) return;

                // Spread off-window preset loading across frames to prevent startup lag.
                if (k >= visible)
                {
                    await Task.Yield();
                    await Task.Yield();
                    await Task.Yield();
                    if (this == null) return;
                }
            }
        }

        private async Task EnsureSlotLoadedAsync(CarouselSlot slot, int presetIndex)
        {
            if (slot == null || slot.outfitSystem == null || slot.isLoaded || slot.isLoading)
                return;

            slot.isLoading = true;
            if (slot.root != null && !slot.root.activeSelf)
                slot.root.SetActive(true);

            try
            {
                if (presetIndex >= 0 && presetIndex < characterPresets.Count && characterPresets[presetIndex] != null)
                {
                    CharacterData data = GetCachedCharacterData(characterPresets[presetIndex]);
                    if (data != null)
                    {
                        await LoadCharacterSafelyAsync(slot.outfitSystem, data);
                        if (this == null) return;
                    }
                }

                if (slot.outfitSystem.animator != null && customizationAnimatorController != null)
                {
                    slot.outfitSystem.animator.runtimeAnimatorController = customizationAnimatorController;
                    slot.outfitSystem.animator.Rebind();
                    slot.outfitSystem.SetStance(slot.outfitSystem.stance);
                    ApplySlotExpression(slot);
                }

                EnsurePresetStaysClothed(slot.outfitSystem);
                slot.isLoaded = true;
            }
            finally
            {
                slot.isLoading = false;
            }
        }

        private CharacterData GetCachedCharacterData(DataObject preset)
        {
            if (preset == null) return null;
            if (cachedPresetData.TryGetValue(preset, out CharacterData cached))
                return cached;

            CharacterData data = preset.GetCharacterData();
            cachedPresetData[preset] = data;
            return data;
        }

        private async Task LoadCharacterSafelyAsync(OutfitSystem target, CharacterData data)
        {
            if (target == null || data == null) return;

            if (!target.initalized)
                target.Init();

            float queueWait = 12f;
            while ((BMAC_SaveSystem.isLoading || target.isloading || target.isMerging) && queueWait > 0f && this != null)
            {
                queueWait -= Time.deltaTime;
                await Task.Yield();
            }

            bool loaded = false;
            UnityAction onLoaded = () => loaded = true;
            target.OnCharacterLoaded += onLoaded;

            try
            {
                await target.LoadCharacter(data);

                float elapsed = 0f;
                float timeout = 12f;
                while (!loaded && elapsed < timeout && this != null)
                {
                    if (elapsed > 0.25f && !BMAC_SaveSystem.isLoading && !target.isloading && !target.isMerging)
                        break;

                    elapsed += Time.deltaTime;
                    await Task.Yield();
                }

                float settleTimeout = 5f;
                while ((BMAC_SaveSystem.isLoading || target.isloading || target.isMerging || target.isUpdatingTexture) && settleTimeout > 0f && this != null)
                {
                    settleTimeout -= Time.deltaTime;
                    await Task.Yield();
                }

                if (target.GetCharacterBody() != null)
                    target.GetCharacterBody().enabled = true;
            }
            finally
            {
                target.OnCharacterLoaded -= onLoaded;
            }
        }

        private void UpdateCarouselSlidePositions()
        {
            int total = carouselSlots.Count;
            if (total == 0) return;

            int visible = Mathf.Min(GetEffectiveVisibleCount(), total);

            float targetWindow = windowStartIndex;
            if (wrapAroundCarousel && total > visible)
            {
                float diff = Mathf.Repeat((targetWindow - currentVisualWindowStart) + total * 0.5f, total) - total * 0.5f;
                currentVisualWindowStart = Mathf.Repeat(currentVisualWindowStart + diff * Mathf.Min(1f, Time.deltaTime * slideSpeed), total);
            }
            else
            {
                currentVisualWindowStart = Mathf.Lerp(currentVisualWindowStart, targetWindow, Time.deltaTime * slideSpeed);
            }

            bool useCustomPads = useManualPreviewPositionsOnPlay && cachedManualSlotLocalPositions.Count >= visible;
            float halfSpan = (visible - 1) * 0.5f;

            for (int i = 0; i < total; i++)
            {
                CarouselSlot slot = carouselSlots[i];
                if (slot.root == null) continue;

                float relSlot = i - currentVisualWindowStart;
                if (wrapAroundCarousel && total > visible)
                {
                    relSlot = Mathf.Repeat(relSlot + total * 0.5f, total) - total * 0.5f;
                }

                float maxActiveMargin = 0.65f;
                bool inActiveRange = relSlot >= -maxActiveMargin && relSlot <= (visible - 1) + maxActiveMargin;
                bool shouldBeActive = inActiveRange || slot.isLoading;

                if (slot.root.activeSelf != shouldBeActive)
                    slot.root.SetActive(shouldBeActive);

                if (!shouldBeActive) continue;

                if (!inActiveRange && slot.isLoading)
                {
                    // Keep active off-camera below floor while merging so Animator/Mesh never complain.
                    slot.root.transform.localPosition = new Vector3(0f, -60f, 0f);
                    continue;
                }

                bool isSelected = i == selectedIndex;
                Vector3 localPos;
                Quaternion localRot = Quaternion.Euler(0f, slot.yawOffset, 0f);

                if (useCustomPads)
                {
                    localPos = SampleLocalPadTrack(relSlot, visible, out Quaternion padRot);
                    localRot = padRot * Quaternion.Euler(0f, slot.yawOffset, 0f);
                    if (isSelected)
                        localPos += (padRot * Vector3.forward) * selectedForwardOffset;
                }
                else
                {
                    // Negate X when facing player so slot 0 sits on viewer's LEFT and advances LEFT -> CENTER -> RIGHT.
                    float centeredSlot = relSlot - halfSpan;
                    float normDist = halfSpan > 0.01f ? Mathf.Abs(centeredSlot) / halfSpan : 0f;
                    float localX = -centeredSlot * slotSpacing;
                    float localZ = (normDist * normDist) * arcDepth + (isSelected ? selectedForwardOffset : 0f);
                    localPos = new Vector3(localX, 0f, localZ);
                }

                slot.root.transform.localPosition = localPos;
                slot.root.transform.localRotation = localRot;

                float edgeVisibility = 1f;
                if (relSlot < 0f) edgeVisibility = Mathf.Clamp01(1f + relSlot / maxActiveMargin);
                else if (relSlot > visible - 1) edgeVisibility = Mathf.Clamp01(1f - (relSlot - (visible - 1)) / maxActiveMargin);

                float targetScale = (isSelected ? selectedScale : 1f) * edgeVisibility;
                slot.root.transform.localScale = Vector3.one * targetScale;

                if (isSelected && selectionRing != null)
                {
                    selectionRing.SetActive(true);
                    float ringY = Mathf.Abs(selectionRing.transform.localPosition.y) > 0.0001f ? selectionRing.transform.localPosition.y : 0.015f;
                    selectionRing.transform.localPosition = new Vector3(localPos.x, ringY, localPos.z);
                }
            }
        }

        private Vector3 SampleLocalPadTrack(float relSlot, int visible, out Quaternion localRot)
        {
            int clampedLow = Mathf.Clamp(Mathf.FloorToInt(relSlot), 0, visible - 1);
            int clampedHigh = Mathf.Clamp(clampedLow + 1, 0, visible - 1);
            float frac = relSlot - clampedLow;

            Vector3 pLow = cachedManualSlotLocalPositions[clampedLow];
            Vector3 pHigh = cachedManualSlotLocalPositions[clampedHigh];
            Quaternion rLow = cachedManualSlotLocalRotations[clampedLow];
            Quaternion rHigh = cachedManualSlotLocalRotations[clampedHigh];

            localRot = Quaternion.Slerp(rLow, rHigh, Mathf.Clamp01(frac));

            if (relSlot < 0f && visible >= 2)
            {
                Vector3 step = cachedManualSlotLocalPositions[1] - pLow;
                return pLow + step * relSlot;
            }
            if (relSlot > visible - 1 && visible >= 2)
            {
                Vector3 last = cachedManualSlotLocalPositions[visible - 1];
                Vector3 prev = cachedManualSlotLocalPositions[visible - 2];
                return last + (last - prev) * (relSlot - (visible - 1));
            }

            return Vector3.Lerp(pLow, pHigh, frac);
        }

        private void HideMainCharacterIfSeparate()
        {
            if (mainCharacter == null || mainCharHiddenOffstage) return;

            mainCharSavedPos = mainCharacter.transform.position;
            mainCharSavedRot = mainCharacter.transform.rotation;
            mainCharacter.transform.position = mainCharSavedPos + new Vector3(0f, -60f, 0f);
            mainCharHiddenOffstage = true;
        }

        private void ResolveSceneReferences()
        {
            if (singleCharacterManager == null) singleCharacterManager = FindFirstObjectByType<SingleCharacterManager>();
            if (transitionManager == null) transitionManager = FindFirstObjectByType<BedroomToKitchenTransition>();
            if (dataCollector == null) dataCollector = FindFirstObjectByType<CustomizationDataCollector>();
            if (mainCharacter == null && singleCharacterManager != null) mainCharacter = singleCharacterManager.Character;
            if (mainCharacter == null) mainCharacter = FindFirstObjectByType<OutfitSystem>();
            if (legacyCharacterCreator == null)
                legacyCharacterCreator = FindFirstObjectByType<CharacterCreator>(FindObjectsInactive.Include);

            if (mainCharacter != null)
            {
                stageWorldPos = mainCharacter.transform.position;
                stageWorldRot = mainCharacter.transform.rotation;
            }
            else
            {
                stageWorldPos = transform.position;
                stageWorldRot = transform.rotation;
            }

            if (customizationAnimatorController == null && singleCharacterManager != null)
            {
                FieldInfo ctrlField = typeof(SingleCharacterManager).GetField("customizationAnimatorController", BindingFlags.NonPublic | BindingFlags.Instance);
                if (ctrlField != null)
                    customizationAnimatorController = ctrlField.GetValue(singleCharacterManager) as RuntimeAnimatorController;
            }
        }

        private void AutoPopulatePresetsAndOutfitsIfEmpty()
        {
            if (autoLoadPresetsIfEmpty && characterPresets.Count == 0)
            {
                DataObject[] loaded = Resources.LoadAll<DataObject>("Base");
                if (loaded != null && loaded.Length > 0)
                {
                    Array.Sort(loaded, (a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
                    foreach (DataObject preset in loaded)
                    {
                        if (preset == null) continue;
                        if (skipUndressedDefaultPresets && !PresetHasOuterClothes(preset)) continue;
                        characterPresets.Add(preset);
                    }
                }
            }

            // Ensure all selectable categories exist even on components serialized before new categories were added.
            EnsureCategoryGroup("Top", "Tops");
            EnsureCategoryGroup("Bottom", "Bottoms");
            EnsureCategoryGroup("Feet", "Shoes");
            EnsureCategoryGroup("Overall", "Full Outfit");
            EnsureCategoryGroup("Socks", "Socks");
            EnsureCategoryGroup("Leggings", "Leggings");
            EnsureCategoryGroup("HairFront", "Hair Front");
            EnsureCategoryGroup("HairBack", "Hair Back");
            EnsureCategoryGroup("UpperFace", "Glasses");
            EnsureCategoryGroup("Hat", "Hats");
            EnsureCategoryGroup("HeadAcc", "Head Acc");
            EnsureCategoryGroup("Gloves", "Gloves");
            EnsureCategoryGroup("LowerFace", "Beards");
            EnsureCategoryGroup("EyeBrows", "Eyebrows");
            EnsureCategoryGroup("Eyes", "Eyes");
            EnsureCategoryGroup("Pupil", "Pupils");
            EnsureCategoryGroup("EyeShine", "Eye Shine");
            EnsureCategoryGroup("EyeLashes", "Lashes");
            EnsureCategoryGroup("FaceDetails", "Face Details");
            EnsureCategoryGroup("FaceTexture", "Skin Overlay");
            EnsureCategoryGroup("BodyType", "Body");
            EnsureCategoryGroup("MakeUpCheeks", "Blush");
            EnsureCategoryGroup("MakeUpEyes", "Eyeshadow");
            EnsureCategoryGroup("MakeUpLips", "Lipstick");
            EnsureCategoryGroup("Head", "Head");
            EnsureCategoryGroup("Body", "Base Body");
            EnsureCategoryGroup("Teeth", "Teeth");
            EnsureCategoryGroup("UnderUpper", "Under Top");
            EnsureCategoryGroup("UnderLower", "Under Bottom");

            if (!autoLoadOutfitsIfEmpty) return;

            for (int i = 0; i < outfitCategories.Count; i++)
            {
                OutfitCategoryGroup grp = outfitCategories[i];
                if (grp == null || string.IsNullOrEmpty(grp.categoryName))
                    continue;

                if (!IsCategoryEnabled(grp))
                    continue;

                if (grp.outfits != null && grp.outfits.Count > 0)
                    continue;

                if (grp.outfits == null)
                    grp.outfits = new List<Outfit>();

                Outfit[] catOutfits = Resources.LoadAll<Outfit>(grp.categoryName);
                if (catOutfits == null || catOutfits.Length == 0) continue;

                Array.Sort(catOutfits, (a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
                for (int k = 0; k < catOutfits.Length; k++)
                {
                    Outfit item = catOutfits[k];
                    if (item == null || item.Type == null || !item.showCharacterCreator) continue;
                    if (IsDisallowedItem(item)) continue;

                    grp.outfits.Add(item);
                }
            }
        }

        private void EnsureCategoryGroup(string catName, string defaultLabel)
        {
            OutfitCategoryGroup existing = outfitCategories.Find(g => g != null && string.Equals(g.categoryName, catName, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                if (string.Equals(catName, "BodyType", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(existing.displayLabel, "Muscles", StringComparison.OrdinalIgnoreCase))
                {
                    existing.displayLabel = "Body";
                }
                else if (string.Equals(catName, "Body", StringComparison.OrdinalIgnoreCase) &&
                         string.Equals(existing.displayLabel, "Body", StringComparison.OrdinalIgnoreCase))
                {
                    existing.displayLabel = "Base Body";
                }
                return;
            }

            outfitCategories.Add(new OutfitCategoryGroup
            {
                enabled = !string.Equals(catName, "Body", StringComparison.OrdinalIgnoreCase),
                categoryName = catName,
                displayLabel = defaultLabel
            });
        }

        private bool IsCategoryEnabled(OutfitCategoryGroup grp)
        {
            if (grp == null || !grp.enabled) return false;
            string n = grp.categoryName;
            if (string.Equals(n, "Top", StringComparison.OrdinalIgnoreCase)) return showTops;
            if (string.Equals(n, "Bottom", StringComparison.OrdinalIgnoreCase)) return showBottoms;
            if (string.Equals(n, "Feet", StringComparison.OrdinalIgnoreCase)) return showShoes;
            if (string.Equals(n, "Overall", StringComparison.OrdinalIgnoreCase)) return showCombinedOutfits;
            if (string.Equals(n, "Socks", StringComparison.OrdinalIgnoreCase)) return showSocks;
            if (string.Equals(n, "Leggings", StringComparison.OrdinalIgnoreCase)) return showLeggings;
            if (string.Equals(n, "HairFront", StringComparison.OrdinalIgnoreCase)) return showFrontHair;
            if (string.Equals(n, "HairBack", StringComparison.OrdinalIgnoreCase)) return showBackHair;
            if (string.Equals(n, "UpperFace", StringComparison.OrdinalIgnoreCase)) return showGlasses;
            if (string.Equals(n, "Hat", StringComparison.OrdinalIgnoreCase)) return showHats;
            if (string.Equals(n, "HeadAcc", StringComparison.OrdinalIgnoreCase)) return showHeadAccessories;
            if (string.Equals(n, "Gloves", StringComparison.OrdinalIgnoreCase)) return showGloves;
            if (string.Equals(n, "LowerFace", StringComparison.OrdinalIgnoreCase)) return showFacialHair;
            if (string.Equals(n, "EyeBrows", StringComparison.OrdinalIgnoreCase)) return showEyebrows;
            if (string.Equals(n, "Eyes", StringComparison.OrdinalIgnoreCase)) return showEyes;
            if (string.Equals(n, "Pupil", StringComparison.OrdinalIgnoreCase)) return showPupils;
            if (string.Equals(n, "EyeShine", StringComparison.OrdinalIgnoreCase)) return showEyeShine;
            if (string.Equals(n, "EyeLashes", StringComparison.OrdinalIgnoreCase)) return showEyelashes;
            if (string.Equals(n, "FaceDetails", StringComparison.OrdinalIgnoreCase)) return showFaceDetails;
            if (string.Equals(n, "FaceTexture", StringComparison.OrdinalIgnoreCase)) return showFaceTextures;
            if (string.Equals(n, "BodyType", StringComparison.OrdinalIgnoreCase)) return showBodyMuscleOverlays;
            if (string.Equals(n, "MakeUpCheeks", StringComparison.OrdinalIgnoreCase)) return showMakeUpCheeks;
            if (string.Equals(n, "MakeUpEyes", StringComparison.OrdinalIgnoreCase)) return showMakeUpEyes;
            if (string.Equals(n, "MakeUpLips", StringComparison.OrdinalIgnoreCase)) return showMakeUpLips;
            if (string.Equals(n, "Head", StringComparison.OrdinalIgnoreCase)) return showHeadStyles;
            if (string.Equals(n, "Body", StringComparison.OrdinalIgnoreCase)) return showBodyStyles;
            if (string.Equals(n, "Teeth", StringComparison.OrdinalIgnoreCase)) return showTeeth;
            if (string.Equals(n, "UnderUpper", StringComparison.OrdinalIgnoreCase)) return showUnderwearTops;
            if (string.Equals(n, "UnderLower", StringComparison.OrdinalIgnoreCase)) return showUnderwearBottoms;
            return true;
        }

        private string GetFirstEnabledCategoryName()
        {
            for (int i = 0; i < outfitCategories.Count; i++)
            {
                OutfitCategoryGroup grp = outfitCategories[i];
                if (grp != null && !string.IsNullOrEmpty(grp.categoryName) && IsCategoryEnabled(grp))
                    return grp.categoryName;
            }
            return "Top";
        }

        private bool IsOptionalAccessoryCategory(string category)
        {
            if (string.Equals(category, "Top", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "Bottom", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "Feet", StringComparison.OrdinalIgnoreCase))
            {
                return allowRemovingCoreClothing;
            }

            if (string.Equals(category, "Head", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "Body", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "Eyes", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "Pupil", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "EyeBrows", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "Teeth", StringComparison.OrdinalIgnoreCase))
            {
                return allowRemovingBaseParts;
            }

            return string.Equals(category, "Overall", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "Socks", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "Leggings", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "UpperFace", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "Hat", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "HeadAcc", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "Gloves", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "LowerFace", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "HairFront", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "HairBack", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "EyeShine", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "EyeLashes", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "FaceDetails", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "FaceTexture", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "BodyType", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "MakeUpCheeks", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "MakeUpEyes", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "MakeUpLips", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "UnderUpper", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(category, "UnderLower", StringComparison.OrdinalIgnoreCase);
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
                ReactivateNonMergedOutfitIfNeeded(target.GetOutfit("Top"));
                ReactivateNonMergedOutfitIfNeeded(target.GetOutfit("Bottom"));
                EnsurePresetStaysClothed(target);
            }

            RefreshOutfitHighlightsOnly();
            RebuildClothingChannelTabs();
            RefreshColorSwatchHighlights();
            AccessibleObject.Speak($"Removed {category}");
        }

        private bool PresetHasOuterClothes(DataObject preset)
        {
            CharacterData data = GetCachedCharacterData(preset);
            if (data == null || data.outfitDatas == null) return false;

            bool hasTopOrOverall = false;
            bool hasBottomOrOverall = false;
            for (int i = 0; i < data.outfitDatas.Count; i++)
            {
                string path = data.outfitDatas[i].outfit;
                if (string.IsNullOrEmpty(path)) continue;
                if (path.StartsWith("Overall/", StringComparison.OrdinalIgnoreCase))
                {
                    hasTopOrOverall = true;
                    hasBottomOrOverall = true;
                }
                else if (path.StartsWith("Top/", StringComparison.OrdinalIgnoreCase))
                {
                    hasTopOrOverall = true;
                }
                else if (path.StartsWith("Bottom/", StringComparison.OrdinalIgnoreCase))
                {
                    hasBottomOrOverall = true;
                }
            }

            return hasTopOrOverall && hasBottomOrOverall;
        }

        private void SyncSingleCharacterManagerCanvasRoot()
        {
            if (singleCharacterManager == null || customizerCanvas == null) return;
            FieldInfo rootField = typeof(SingleCharacterManager).GetField("creatorUIRoot", BindingFlags.NonPublic | BindingFlags.Instance);
            if (rootField != null)
                rootField.SetValue(singleCharacterManager, customizerCanvas.gameObject);

            if (!singleCharacterManager.IsCustomizing)
                singleCharacterManager.EnterCustomizationMode();
        }

        private void DisableLegacyCreatorIfRequested()
        {
            if (!disableLegacyCharacterCreator || legacyCharacterCreator == null) return;

            Canvas legacyCanvas = legacyCharacterCreator.GetComponentInParent<Canvas>()?.rootCanvas
                ?? legacyCharacterCreator.GetComponentInChildren<Canvas>(true);
            if (legacyCanvas != null && legacyCanvas != customizerCanvas)
            {
                AutoAddedComponentTracker.SetBehaviourEnabledTracked(legacyCanvas, false, TrackerTag);
                foreach (GraphicRaycaster gr in legacyCanvas.GetComponentsInChildren<GraphicRaycaster>(true))
                    AutoAddedComponentTracker.SetBehaviourEnabledTracked(gr, false, TrackerTag);

                if (legacyCanvas.gameObject != gameObject)
                    legacyCanvas.gameObject.SetActive(false);
            }

            AutoAddedComponentTracker.SetBehaviourEnabledTracked(legacyCharacterCreator, false, TrackerTag);
            if (legacyCharacterCreator.gameObject != gameObject)
                legacyCharacterCreator.gameObject.SetActive(false);

            foreach (CreatorSaveLoad saveLoad in legacyCharacterCreator.GetComponentsInChildren<CreatorSaveLoad>(true))
                AutoAddedComponentTracker.SetBehaviourEnabledTracked(saveLoad, false, TrackerTag);

            foreach (ColorPickerControl picker in legacyCharacterCreator.GetComponentsInChildren<ColorPickerControl>(true))
                AutoAddedComponentTracker.SetBehaviourEnabledTracked(picker, false, TrackerTag);
        }

        private void EnsureCameraPhysicsRaycaster()
        {
            Camera cam = Camera.main;
            if (cam != null && cam.GetComponent<PhysicsRaycaster>() == null)
                AutoAddedComponentTracker.AddComponentTracked<PhysicsRaycaster>(cam.gameObject, TrackerTag);
        }

        private void UpdateTitleText()
        {
            if (presetTitleText == null || carouselSlots.Count == 0) return;
            CarouselSlot slot = carouselSlots[selectedIndex];
            presetTitleText.text = $"{slot.presetName}  ({selectedIndex + 1}/{carouselSlots.Count})";
        }

        private void EnsurePresetStaysClothed(OutfitSystem target)
        {
            if (target == null || allowRemovingCoreClothing) return;
            bool hasOverall = target.GetOutfit("Overall") != null;
            if (!hasOverall)
            {
                if (target.GetOutfit("Top") == null)
                    EquipFallbackCategory(target, "Top", fallbackTopPrefab);

                if (target.GetOutfit("Bottom") == null)
                    EquipFallbackCategory(target, "Bottom", fallbackBottomPrefab);
            }

            if (target.GetOutfit("Feet") == null)
                EquipFallbackCategory(target, "Feet", fallbackShoesPrefab);
        }

        private void EquipFallbackCategory(OutfitSystem target, string category, Outfit explicitFallback)
        {
            Outfit prefab = explicitFallback;
            if (prefab == null)
            {
                OutfitCategoryGroup grp = outfitCategories.Find(g => string.Equals(g.categoryName, category, StringComparison.OrdinalIgnoreCase));
                if (grp != null)
                {
                    for (int i = 0; i < grp.outfits.Count; i++)
                    {
                        if (grp.outfits[i] != null && IsOutfitCompatibleWithCharacter(grp.outfits[i], target))
                        {
                            prefab = grp.outfits[i];
                            break;
                        }
                    }
                }
            }

            if (prefab == null) return;
            Outfit inst = Instantiate(prefab, target.transform);
            inst.gameObject.name = prefab.name;
            inst.Attach();
        }

        private void PopulateCategoryTabs()
        {
            if (categoryTabsContainer == null) return;
            ClearChildren(categoryTabsContainer);
            categoryButtons.Clear();

#if UNITY_EDITOR
            PopulateCategoryIconsInEditor();
#endif

            GridLayoutGroup catGrid = categoryTabsContainer.GetComponent<GridLayoutGroup>();
            if (catGrid != null)
            {
                if (useCategoryIcons)
                {
                    catGrid.cellSize = new Vector2(64f, 38f);
                    catGrid.spacing = new Vector2(6f, 6f);
                }
                else
                {
                    catGrid.cellSize = new Vector2(118f, 36f);
                    catGrid.spacing = new Vector2(6f, 6f);
                }
            }

            for (int i = 0; i < outfitCategories.Count; i++)
            {
                OutfitCategoryGroup grp = outfitCategories[i];
                if (grp == null || string.IsNullOrEmpty(grp.categoryName)) continue;
                if (!IsCategoryEnabled(grp)) continue;

                string display = !string.IsNullOrEmpty(grp.displayLabel)
                    ? grp.displayLabel
                    : (grp.categoryName == "Feet" ? "Shoes" : grp.categoryName);

                Button btn = (useCategoryIcons && grp.categoryIcon != null)
                    ? CreateCategoryIconButton(categoryTabsContainer, $"Tab_{grp.categoryName}", grp.categoryIcon, inactiveButtonColor)
                    : CreateStyledButton(categoryTabsContainer, $"Tab_{grp.categoryName}", display, inactiveButtonColor, 16f);

                Image img = btn.GetComponent<Image>();

                string captured = grp.categoryName;
                btn.onClick.AddListener(() => SelectCategory(captured));
                RegisterAccessibleControl(btn.gameObject, $"Clothing Category: {display}", "Switch clothing options");

                categoryButtons.Add(new CategoryButtonEntry { category = grp.categoryName, button = btn, background = img });
            }

            UpdateIconTextToggleLabel();
        }

        private static Button CreateCategoryIconButton(Transform parent, string objName, Sprite iconSprite, Color bgColor)
        {
            GameObject btnObj = new GameObject(objName, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            btnObj.transform.SetParent(parent, false);
            btnObj.GetComponent<Image>().color = bgColor;
            Button btn = btnObj.GetComponent<Button>();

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

            return btn;
        }

        public void ToggleCategoryDisplayMode()
        {
            useCategoryIcons = !useCategoryIcons;
            PopulateCategoryTabs();
            SelectCategory(activeCategory);
        }

        private void UpdateIconTextToggleLabel()
        {
            if (iconTextToggleButton == null) return;
            TMP_Text txt = iconTextToggleButton.GetComponentInChildren<TMP_Text>(true);
            if (txt != null)
                txt.text = useCategoryIcons ? "View: Icons" : "View: Text";
        }

        public void SwitchCustomizerPage(bool showSlidersPage)
        {
            if (enableAdaMode) return;
            isSlidersPageActive = showSlidersPage && enableCustomizeSlidersPage;

            if (customizerCanvas != null)
            {
                Transform catBar = customizerCanvas.transform.Find("Panel/TopHeader/ClothingCategoriesBar");
                if (catBar != null)
                    catBar.gameObject.SetActive(!isSlidersPageActive);

                Transform subTabsBar = customizerCanvas.transform.Find("Panel/TopHeader/SliderSubTabsBar");
                if (subTabsBar != null)
                    subTabsBar.gameObject.SetActive(isSlidersPageActive);
            }

            if (clothingScrollRect != null)
                clothingScrollRect.gameObject.SetActive(!isSlidersPageActive);

            if (slidersScrollRect != null)
                slidersScrollRect.gameObject.SetActive(isSlidersPageActive);

            if (wardrobePageButton != null)
            {
                Image bg = wardrobePageButton.GetComponent<Image>();
                if (bg != null) bg.color = !isSlidersPageActive ? activeHighlightColor : inactiveButtonColor;
            }

            if (customizePageButton != null)
            {
                Image bg = customizePageButton.GetComponent<Image>();
                if (bg != null) bg.color = isSlidersPageActive ? activeHighlightColor : inactiveButtonColor;
            }

            if (isSlidersPageActive)
            {
                EnsureSlidersPageInitialized();
                slidersPageController?.RebuildActiveTabContent();
            }

            RefreshBottomFooterVisibility();
            accessibilityTabManager?.RefreshNavigableItems();
        }

        private void RebuildOutfitGrid(string category)
        {
            if (outfitGridContainer == null) return;
            ClearChildren(outfitGridContainer);
            outfitButtons.Clear();

            if (IsOptionalAccessoryCategory(category))
            {
                Button noneBtn = CreateStyledButton(outfitGridContainer, $"None_{category}", "None (Remove)", new Color(0.28f, 0.20f, 0.22f, 1f), 16f);
                string capturedCat = category;
                noneBtn.onClick.AddListener(() => RemoveOptionalCategoryOnSelected(capturedCat));
                RegisterAccessibleControl(noneBtn.gameObject, $"Remove {category}", $"Clear {category} slot");
            }

            OutfitSystem target = SelectedPreviewCharacter;
            OutfitCategoryGroup grp = outfitCategories.Find(g => string.Equals(g.categoryName, category, StringComparison.OrdinalIgnoreCase));
            if (grp != null && grp.outfits != null)
            {
                for (int i = 0; i < grp.outfits.Count; i++)
                {
                    Outfit prefab = grp.outfits[i];
                    if (!IsOutfitCompatibleWithCharacter(prefab, target)) continue;

                    Button btn = CreateOutfitTileButton(outfitGridContainer, prefab);
                    Image bg = btn.GetComponent<Image>();

                    Outfit captured = prefab;
                    btn.onClick.AddListener(() => EquipOutfitOnSelected(captured));
                    RegisterAccessibleControl(btn.gameObject, $"Equip {CleanDisplayName(prefab.name)}", $"Equip in {category}");

                    outfitButtons.Add(new OutfitButtonEntry { prefab = prefab, button = btn, background = bg });
                }
            }

            if (clothingScrollRect == null && outfitGridContainer != null)
                clothingScrollRect = outfitGridContainer.GetComponentInParent<ScrollRect>();

            if (clothingScrollRect != null)
                clothingScrollRect.verticalNormalizedPosition = 1f;

            RefreshOutfitHighlightsOnly();
        }

        private void RefreshOutfitHighlightsOnly()
        {
            OutfitSystem target = SelectedPreviewCharacter;
            Outfit equipped = target != null ? target.GetOutfit(activeCategory) : null;
            string equippedName = equipped != null ? CleanPrefabKey(equipped.name) : string.Empty;

            foreach (OutfitButtonEntry entry in outfitButtons)
            {
                if (entry.background == null || entry.prefab == null) continue;
                bool isActive = !string.IsNullOrEmpty(equippedName) &&
                    string.Equals(equippedName, CleanPrefabKey(entry.prefab.name), StringComparison.OrdinalIgnoreCase);

                entry.background.color = isActive ? activeHighlightColor : inactiveButtonColor;
            }
        }

        private void PopulateColorSwatches()
        {
            if (skinSwatchesContainer != null)
            {
                ClearChildren(skinSwatchesContainer);
                skinButtons.Clear();

                for (int i = 0; i < skinColorSwatches.Count; i++)
                {
                    ColorSwatchPreset swatch = skinColorSwatches[i];
                    Button btn = CreateColorSwatchButton(skinSwatchesContainer, $"Skin_{swatch.label}", swatch.color, out Image outline);
                    Color c = swatch.color;
                    string lbl = swatch.label;
                    btn.onClick.AddListener(() =>
                    {
                        ApplySkinColor(c);
                        AccessibleObject.Speak($"Skin color set to {lbl}");
                    });
                    RegisterAccessibleControl(btn.gameObject, $"Skin Tone: {swatch.label}", "Change skin tone");
                    skinButtons.Add(new SwatchButtonEntry { color = c, button = btn, outline = outline });
                }
            }

            if (clothSwatchesContainer != null)
            {
                ClearChildren(clothSwatchesContainer);
                clothButtons.Clear();

                for (int i = 0; i < clothingColorSwatches.Count; i++)
                {
                    ColorSwatchPreset swatch = clothingColorSwatches[i];
                    Button btn = CreateColorSwatchButton(clothSwatchesContainer, $"Cloth_{swatch.label}", swatch.color, out Image outline);
                    Color c = swatch.color;
                    string lbl = swatch.label;
                    btn.onClick.AddListener(() =>
                    {
                        ApplyClothingColor(c);
                        AccessibleObject.Speak($"{activeCategory} color set to {lbl}");
                    });
                    RegisterAccessibleControl(btn.gameObject, $"Clothing Color: {swatch.label}", "Change current garment color");
                    clothButtons.Add(new SwatchButtonEntry { color = c, button = btn, outline = outline });
                }
            }
        }

        public static bool IsSkinOrHeadDetailChannel(string channelName)
        {
            if (string.IsNullOrWhiteSpace(channelName)) return false;
            string n = channelName.Trim();
            return string.Equals(n, "Skin Tone", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Shade", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Highlight", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Highlights", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Sclera", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Sclera Edge", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Sclera Shade", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Tongue", StringComparison.OrdinalIgnoreCase);
        }

        private Outfit ResolveClothColorTarget(OutfitSystem target)
        {
            if (target == null || string.IsNullOrEmpty(activeCategory)) return null;
            Outfit garment = target.GetOutfit(activeCategory);
            if (garment != null && garment.inheritColor != null)
            {
                Outfit inherited = target.GetOutfit(garment.inheritColor);
                if (inherited != null) garment = inherited;
            }
            if (garment == null) return null;

            // Skin Tone, Shade, Highlights, Sclera, Sclera Edge, and Tongue live exclusively in Customize+ -> Edit Skin Tone.
            if (garment.ColorChannels != null && garment.ColorChannels.Length > 0)
            {
                bool hasAnyNonSkinChannel = false;
                for (int i = 0; i < garment.ColorChannels.Length; i++)
                {
                    string ch = garment.ColorChannels[i];
                    if (!string.IsNullOrWhiteSpace(ch) && !IsSkinOrHeadDetailChannel(ch))
                    {
                        hasAnyNonSkinChannel = true;
                        break;
                    }
                }
                if (!hasAnyNonSkinChannel) return null;
            }
            else if (string.Equals(activeCategory, "Head", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(activeCategory, "Body", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(activeCategory, "BodyType", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return garment;
        }

        private void RebuildClothingChannelTabs()
        {
            if (clothChannelsContainer == null) return;
            ClearChildren(clothChannelsContainer);
            clothChannelButtons.Clear();

            OutfitSystem target = SelectedPreviewCharacter;
            Outfit garment = ResolveClothColorTarget(target);

            if (clothSwatchesContainer != null && clothSwatchesContainer.parent != null)
                clothSwatchesContainer.parent.gameObject.SetActive(garment != null);

            var validChannels = new List<(int number, string label)>();
            if (garment != null && garment.ColorChannels != null)
            {
                for (int i = 0; i < garment.ColorChannels.Length; i++)
                {
                    string chName = garment.ColorChannels[i];
                    if (string.IsNullOrWhiteSpace(chName)) continue;
                    string trimmed = chName.Trim();
                    if (IsSkinOrHeadDetailChannel(trimmed)) continue;
                    validChannels.Add((i + 1, trimmed));
                }
            }

            if (garment != null && validChannels.Count == 0)
                validChannels.Add((1, "Main"));

            if (validChannels.Count > 0 && !validChannels.Exists(c => c.number == activeClothChannel))
                activeClothChannel = validChannels[0].number;

            // Hide channel tabs when garment only has 1 color channel (or none) to keep the UI clean.
            Transform stripRoot = clothChannelsContainer.parent != null ? clothChannelsContainer.parent : clothChannelsContainer;
            bool showTabs = validChannels.Count > 1;
            stripRoot.gameObject.SetActive(showTabs);
            if (!showTabs) return;

            for (int i = 0; i < validChannels.Count; i++)
            {
                int chNum = validChannels[i].number;
                string chLabel = validChannels[i].label;
                bool isActive = chNum == activeClothChannel;

                Button btn = CreateStyledButton(clothChannelsContainer, $"Channel_{chNum}_{chLabel}", chLabel,
                    isActive ? activeHighlightColor : inactiveButtonColor, 15f);
                Image bg = btn.GetComponent<Image>();

                btn.onClick.AddListener(() => SelectClothingChannel(chNum));
                RegisterAccessibleControl(btn.gameObject, $"Color Part: {chLabel}", $"Select {chLabel} color channel");

                clothChannelButtons.Add(new ChannelButtonEntry { channelNumber = chNum, button = btn, background = bg });
            }
        }

        private void RefreshColorSwatchHighlights()
        {
            OutfitSystem target = SelectedPreviewCharacter;
            if (target == null) return;

            Outfit skinMaster = ResolveSkinMasterOutfit(target);
            Color? currentSkin = skinMaster != null ? skinMaster.GetColor(1) : (Color?)null;
            HighlightClosestSwatch(skinButtons, currentSkin);

            Outfit activeGarment = ResolveClothColorTarget(target);
            Color? currentCloth = activeGarment != null ? activeGarment.GetColor(activeClothChannel) : (Color?)null;
            HighlightClosestSwatch(clothButtons, currentCloth);
        }

        private void HighlightClosestSwatch(List<SwatchButtonEntry> swatches, Color? targetColor)
        {
            int bestIdx = -1;
            float bestDist = 0.08f;

            if (targetColor.HasValue)
            {
                for (int i = 0; i < swatches.Count; i++)
                {
                    float d = ColorDistance(swatches[i].color, targetColor.Value);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestIdx = i;
                    }
                }
            }

            for (int i = 0; i < swatches.Count; i++)
            {
                if (swatches[i].outline != null)
                    swatches[i].outline.color = (i == bestIdx) ? activeHighlightColor : new Color(1f, 1f, 1f, 0.25f);
            }
        }

        private void CreateCanvasIfNeeded()
        {
            if (customizerCanvas != null && categoryTabsContainer != null && outfitGridContainer != null)
            {
                if (clothChannelsContainer == null && clothSwatchesContainer != null)
                {
                    Transform stripParent = clothSwatchesContainer.parent != null ? clothSwatchesContainer.parent.parent : null;
                    if (stripParent != null)
                    {
                        clothChannelsContainer = CreateChannelStrip(stripParent, "ClothPartStrip", "Part:");
                        clothChannelsContainer.parent.SetSiblingIndex(Mathf.Max(0, clothSwatchesContainer.parent.GetSiblingIndex()));
                    }
                }
                UpgradeFooterSwatchesLayoutIfNeeded();
                EnsureCanvasBillboardIfEnabled();
                WireHeaderButtons();
                return;
            }

            BuildCanvasUIHierarchy(isEditModePreview: false);
            WireHeaderButtons();
        }

        private void EnsureCanvasBillboardIfEnabled()
        {
            if (customizerCanvas == null) return;
            CanvasBillboardToMainCamera billboard = customizerCanvas.GetComponent<CanvasBillboardToMainCamera>();
            if (faceMainCamera)
            {
                bool isPCStatic = !UnityEngine.XR.XRSettings.isDeviceActive && lockPCCameraDuringCustomization && keepCanvasStaticOnPC;
                bool followPos = canvasFollowsCameraPosition && !isPCStatic;

                bool newlyAdded = billboard == null;
                if (newlyAdded)
                    billboard = customizerCanvas.gameObject.AddComponent<CanvasBillboardToMainCamera>();

                billboard.enabled = true;
                if (newlyAdded || canvasFollowsCameraPosition || isPCStatic)
                {
                    billboard.Configure(
                        CanvasBillboardToMainCamera.BillboardMode.ParallelToCamera,
                        uprightYOnly: true,
                        followPosition: followPos,
                        rotationSmoothing: 10f);
                }
            }
            else if (billboard != null)
            {
                billboard.enabled = false;
            }
        }

        /// <summary>
        /// Context menu wrapper to build/rebuild ONLY the UI Panel inside your assigned Canvas (or create a fallback Canvas if unassigned).
        /// </summary>
        [ContextMenu("Build / Rebuild Panel Inside Canvas")]
        public void BuildEditableCanvasInScene()
        {
            BuildCanvasUIHierarchy(isEditModePreview: true);
        }

        /// <summary>
        /// Builds the vertical Preset Clothes Panel inside customizerCanvas without altering
        /// an already-assigned Canvas's world position, rotation, or scale.
        /// </summary>
        public Canvas BuildCanvasUIHierarchy(bool isEditModePreview = true)
        {
            ApplyDefaultWarmAndExpandedPalettesIfEnabled();
            ResolveSceneReferences();

            UIThemeSettings theme = ActiveUITheme;
            bool hasExplicitTheme = uiTheme != null || (UIThemeManager.Instance != null && UIThemeManager.Instance.ActiveTheme != null);
            if (hasExplicitTheme)
            {
                activeHighlightColor = theme.GetButtonColor(theme.buttonActiveColor);
                inactiveButtonColor = theme.GetButtonColor(theme.buttonNormalColor);
            }

            GameObject canvasObj;
            if (customizerCanvas != null)
            {
                // Preserve user's own Canvas GameObject, Transform, RectTransform, and RenderMode!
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
                    ? AutoAddedComponentTracker.CreateGameObjectTracked("PresetClothesCustomizer_Canvas", TrackerTag,
                        typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster))
                    : new GameObject("PresetClothesCustomizer_Canvas",
                        typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));

#if UNITY_EDITOR
                if (!Application.isPlaying)
                    UnityEditor.Undo.RegisterCreatedObjectUndo(canvasObj, "Create PresetClothesCustomizer_Canvas");
#endif

                Vector3 forwardDir = stageWorldRot * Vector3.forward;
                if (Camera.main != null)
                {
                    Vector3 toCamera = Camera.main.transform.position - stageWorldPos;
                    toCamera.y = 0f;
                    if (toCamera.sqrMagnitude > 0.05f && Vector3.Dot(toCamera, forwardDir) < 0f)
                    {
                        stageWorldRot = Quaternion.LookRotation(toCamera.normalized, Vector3.up);
                    }
                }

                canvasObj.transform.position = stageWorldPos + (stageWorldRot * autoCanvasLocalOffset);
                canvasObj.transform.rotation = stageWorldRot * Quaternion.Euler(0f, 180f, 0f);

                customizerCanvas = canvasObj.GetComponent<Canvas>();
                customizerCanvas.renderMode = RenderMode.WorldSpace;
                customizerCanvas.worldCamera = Camera.main;

                RectTransform newRect = canvasObj.GetComponent<RectTransform>();
                Vector2 targetSize = overrideCanvasSizeFromTheme ? theme.customizerCanvasSize : autoCanvasSize;
                float targetScale = overrideCanvasSizeFromTheme ? theme.customizerCanvasWorldScale : autoCanvasWorldScale;
                newRect.sizeDelta = new Vector2(Mathf.Max(680f, targetSize.x), Mathf.Max(1080f, targetSize.y));
                newRect.localScale = Vector3.one * targetScale;
            }

            if (canvasObj.GetComponent<GraphicRaycaster>() == null)
                canvasObj.AddComponent<GraphicRaycaster>();

            Type trackedRaycasterType = FindType("UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster");
            if (trackedRaycasterType != null && canvasObj.GetComponent(trackedRaycasterType) == null)
                canvasObj.AddComponent(trackedRaycasterType);

            RectTransform canvasRect = canvasObj.GetComponent<RectTransform>();
            GameObject panel = CreateUIBox("Panel", canvasRect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, theme.GetPanelBackground());

            // 1. Anchored Top Header
            const float footerHeight = 190f;

            GameObject headerObj = new GameObject("TopHeader", typeof(RectTransform), typeof(VerticalLayoutGroup));
            headerObj.transform.SetParent(panel.transform, false);
            RectTransform headerRect = headerObj.GetComponent<RectTransform>();
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.offsetMin = new Vector2(14f, -12f - 290f);
            headerRect.offsetMax = new Vector2(-14f, -12f);

            VerticalLayoutGroup headerLayout = headerObj.GetComponent<VerticalLayoutGroup>();
            headerLayout.spacing = 8f;
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = true;
            headerLayout.childForceExpandHeight = false;

            // Row 1: Preset Navigation (< Prev | Name | Next >)
            GameObject topBar = new GameObject("PresetNavBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            topBar.transform.SetParent(headerObj.transform, false);
            LayoutElement topLE = topBar.GetComponent<LayoutElement>();
            topLE.minHeight = 46f;
            topLE.preferredHeight = 46f;
            HorizontalLayoutGroup topLayout = topBar.GetComponent<HorizontalLayoutGroup>();
            topLayout.spacing = 8f;
            topLayout.childControlWidth = true;
            topLayout.childControlHeight = true;
            topLayout.childForceExpandHeight = true;

            presetLeftButton = CreateStyledButton(topBar.transform, "PresetLeftButton", "<  Prev", inactiveButtonColor, 18f);
            presetLeftButton.GetComponent<LayoutElement>().preferredWidth = 108f;

            GameObject titleBox = CreateUIBox("PresetTitleBox", topBar.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, theme.GetCardBackground());
            titleBox.AddComponent<LayoutElement>().flexibleWidth = 1f;
            presetTitleText = CreateTMPText(titleBox.transform, "Character Preset", theme.headingFontSize, theme.headingFontStyle, theme.GetCardBackground());

            presetRightButton = CreateStyledButton(topBar.transform, "PresetRightButton", "Next  >", inactiveButtonColor, 18f);
            presetRightButton.GetComponent<LayoutElement>().preferredWidth = 108f;

            // Row 2: Turn + Done Actions
            GameObject actionBar = new GameObject("ActionBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            actionBar.transform.SetParent(headerObj.transform, false);
            LayoutElement actionLE = actionBar.GetComponent<LayoutElement>();
            actionLE.minHeight = 40f;
            actionLE.preferredHeight = 40f;
            HorizontalLayoutGroup actionLayout = actionBar.GetComponent<HorizontalLayoutGroup>();
            actionLayout.spacing = 8f;
            actionLayout.childControlWidth = true;
            actionLayout.childControlHeight = true;
            actionLayout.childForceExpandHeight = true;

            rotateLeftButton = CreateStyledButton(actionBar.transform, "RotateLeftBtn", "Turn <", inactiveButtonColor, 16f);
            rotateLeftButton.GetComponent<LayoutElement>().preferredWidth = 115f;

            rotateRightButton = CreateStyledButton(actionBar.transform, "RotateRightBtn", "Turn >", inactiveButtonColor, 16f);
            rotateRightButton.GetComponent<LayoutElement>().preferredWidth = 115f;

            doneButton = CreateStyledButton(actionBar.transform, "DoneButton", "Done -> Kitchen", theme.buttonConfirmColor, 18f);
            doneButton.GetComponent<LayoutElement>().flexibleWidth = 1f;

            // Row 3: Page Switcher (Wardrobe | Customize+ | Icons/Text toggle)
            BuildPageAndToggleBar(headerObj.transform);

            // Row 4: Stance & Expression Sliders
            BuildPoseExpressionBar(headerObj.transform);

            // Row 5a: Horizontally Scrollable 2-Row Category Bar (< | Tabs Grid | >)
            GameObject catStrip = new GameObject("ClothingCategoriesBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            catStrip.transform.SetParent(headerObj.transform, false);
            LayoutElement catStripLE = catStrip.GetComponent<LayoutElement>();
            catStripLE.minHeight = 86f;
            catStripLE.preferredHeight = 86f;
            HorizontalLayoutGroup catStripLayout = catStrip.GetComponent<HorizontalLayoutGroup>();
            catStripLayout.spacing = 6f;
            catStripLayout.childControlWidth = true;
            catStripLayout.childControlHeight = true;
            catStripLayout.childForceExpandWidth = false;
            catStripLayout.childForceExpandHeight = true;

            Button catLeftBtn = CreateStyledButton(catStrip.transform, "CatScrollLeft", "<", inactiveButtonColor, 18f);
            catLeftBtn.GetComponent<LayoutElement>().preferredWidth = 34f;

            GameObject catScrollObj = CreateUIBox("ClothingCategoriesScroll", catStrip.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, theme.GetSecondaryPanelBackground());
            catScrollObj.AddComponent<LayoutElement>().flexibleWidth = 1f;
            ScrollRect catScroll = catScrollObj.AddComponent<ScrollRect>();
            catScroll.horizontal = true;
            catScroll.vertical = false;
            catScroll.movementType = ScrollRect.MovementType.Clamped;
            catScroll.scrollSensitivity = 30f;

            GameObject catVp = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            catVp.transform.SetParent(catScrollObj.transform, false);
            RectTransform catVpRect = catVp.GetComponent<RectTransform>();
            catVpRect.anchorMin = Vector2.zero;
            catVpRect.anchorMax = Vector2.one;
            catVpRect.offsetMin = new Vector2(4f, 4f);
            catVpRect.offsetMax = new Vector2(-4f, -4f);

            GameObject catRow = new GameObject("ClothingCategoriesRow", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            catRow.transform.SetParent(catVp.transform, false);
            RectTransform catRowRect = catRow.GetComponent<RectTransform>();
            catRowRect.anchorMin = new Vector2(0f, 0f);
            catRowRect.anchorMax = new Vector2(0f, 1f);
            catRowRect.pivot = new Vector2(0f, 0.5f);
            catRowRect.offsetMin = Vector2.zero;
            catRowRect.offsetMax = Vector2.zero;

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

            catScroll.viewport = catVpRect;
            catScroll.content = catRowRect;
            categoryTabsContainer = catRow.transform;

            Button catRightBtn = CreateStyledButton(catStrip.transform, "CatScrollRight", ">", inactiveButtonColor, 18f);
            catRightBtn.GetComponent<LayoutElement>().preferredWidth = 34f;
            RegisterAccessibleControl(catLeftBtn.gameObject, "Previous Categories", "Scroll category tabs left");
            RegisterAccessibleControl(catRightBtn.gameObject, "Next Categories", "Scroll category tabs right");

            // Row 5b: Page 2 Sub-Tabs (Body | Face | Patterns | Decals | Edit Garment Color | Edit Skin Tone)
            Transform subTabsBar = BuildSliderSubTabsBar(headerObj.transform);
            subTabsBar.gameObject.SetActive(false);

            // 2a. Page 1 Middle ScrollView (2 or 3 Vertical Clothing Columns)
            CreateMiddleScrollContainer(panel.transform, "ClothingScrollView", "ClothingGrid", useGridLayout: true,
                out clothingScrollRect, out outfitGridContainer);
            ConfigureClothingGridLayout(outfitGridContainer.GetComponent<GridLayoutGroup>());

            // 2b. Page 2 Middle ScrollView (Customize+ Sliders, Patterns, Decals, HSV Color Mix)
            CreateMiddleScrollContainer(panel.transform, "SlidersScrollView", "SlidersContent", useGridLayout: false,
                out slidersScrollRect, out slidersContentContainer);
            slidersScrollRect.gameObject.SetActive(false);

            // 3. Anchored Bottom Footer (Skin + Part Channel + Cloth Color)
            GameObject footerObj = new GameObject("BottomFooter", typeof(RectTransform), typeof(VerticalLayoutGroup));
            footerObj.transform.SetParent(panel.transform, false);
            RectTransform footerRect = footerObj.GetComponent<RectTransform>();
            footerRect.anchorMin = new Vector2(0f, 0f);
            footerRect.anchorMax = new Vector2(1f, 0f);
            footerRect.pivot = new Vector2(0.5f, 0f);
            footerRect.offsetMin = new Vector2(14f, 12f);
            footerRect.offsetMax = new Vector2(-14f, 12f + footerHeight);

            VerticalLayoutGroup footerLayout = footerObj.GetComponent<VerticalLayoutGroup>();
            footerLayout.spacing = 6f;
            footerLayout.childControlWidth = true;
            footerLayout.childControlHeight = true;
            footerLayout.childForceExpandWidth = true;
            footerLayout.childForceExpandHeight = false;

            skinSwatchesContainer = CreateColorStrip(footerObj.transform, "SkinToneStrip", "Skin:");
            clothChannelsContainer = CreateChannelStrip(footerObj.transform, "ClothPartStrip", "Part:");
            clothSwatchesContainer = CreateColorStrip(footerObj.transform, "ClothColorStrip", "Color:");

            EnsureSlidersPageInitialized();
            ApplyPanelLayoutHeights();
            EnsureCanvasBillboardIfEnabled();
            LayoutRebuilder.ForceRebuildLayoutImmediate(canvasRect);

#if UNITY_EDITOR
            if (!Application.isPlaying)
                UnityEditor.EditorUtility.SetDirty(this);
#endif
            return customizerCanvas;
        }

        private Transform CreateChannelStrip(Transform parent, string stripName, string labelText)
        {
            GameObject strip = new GameObject(stripName, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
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
            lblObj.GetComponent<LayoutElement>().preferredWidth = 72f;
            TMP_Text tmp = CreateTMPText(lblObj.transform, labelText, 16f, FontStyles.Bold);
            tmp.alignment = TextAlignmentOptions.MidlineLeft;

            GameObject row = new GameObject("Channels", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(strip.transform, false);
            row.GetComponent<LayoutElement>().flexibleWidth = 1f;
            HorizontalLayoutGroup rowLayout = row.GetComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 8f;
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = true;
            return row.transform;
        }

        private Transform CreateColorStrip(Transform parent, string stripName, string labelText)
        {
            GameObject strip = new GameObject(stripName, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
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
            lblObj.GetComponent<LayoutElement>().preferredWidth = 68f;
            TMP_Text tmp = CreateTMPText(lblObj.transform, labelText, 17f, FontStyles.Bold);
            tmp.alignment = TextAlignmentOptions.MidlineLeft;

            GameObject row = new GameObject("Swatches", typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(strip.transform, false);
            row.GetComponent<LayoutElement>().flexibleWidth = 1f;
            ConfigureColorGrid(row.GetComponent<GridLayoutGroup>());
            return row.transform;
        }

        private static void ConfigureColorGrid(GridLayoutGroup grid)
        {
            if (grid == null) return;
            grid.cellSize = new Vector2(56f, 30f);
            grid.spacing = new Vector2(8f, 6f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 9;
            grid.childAlignment = TextAnchor.MiddleLeft;
        }

        private void UpgradeFooterSwatchesLayoutIfNeeded()
        {
            if (customizerCanvas == null) return;

            RectTransform panelRect = customizerCanvas.transform.Find("Panel") as RectTransform;
            RectTransform topHeader = customizerCanvas.transform.Find("Panel/TopHeader") as RectTransform;
            RectTransform scrollRect = customizerCanvas.transform.Find("Panel/ClothingScrollView") as RectTransform;
            if (scrollRect != null && clothingScrollRect == null)
                clothingScrollRect = scrollRect.GetComponent<ScrollRect>();

            if (outfitGridContainer != null)
                ConfigureClothingGridLayout(outfitGridContainer.GetComponent<GridLayoutGroup>());

            if (topHeader != null)
            {
                Transform existingPageBar = topHeader.Find("PageAndToggleBar");
                if (existingPageBar == null)
                {
                    Transform pageBar = BuildPageAndToggleBar(topHeader);
                    Transform poseExisting = topHeader.Find("PoseExpressionBar");
                    Transform catExisting = topHeader.Find("ClothingCategoriesBar");
                    int insertIdx = poseExisting != null ? poseExisting.GetSiblingIndex()
                        : (catExisting != null ? catExisting.GetSiblingIndex() : topHeader.childCount - 1);
                    pageBar.SetSiblingIndex(insertIdx);
                }
                else
                {
                    if (wardrobePageButton == null) wardrobePageButton = existingPageBar.Find("WardrobePageBtn")?.GetComponent<Button>();
                    if (customizePageButton == null) customizePageButton = existingPageBar.Find("CustomizePageBtn")?.GetComponent<Button>();
                    if (iconTextToggleButton == null) iconTextToggleButton = existingPageBar.Find("IconTextToggleBtn")?.GetComponent<Button>();
                    existingPageBar.gameObject.SetActive(enableCustomizeSlidersPage || showIconTextToggleButton);
                }

                Transform existingPoseBar = topHeader.Find("PoseExpressionBar");
                bool showPoseBar = showStanceSlider || showExpressionSlider;
                if (showPoseBar && (existingPoseBar == null || stanceSlider == null || expressionSlider == null))
                {
                    if (existingPoseBar != null)
                        DestroyImmediate(existingPoseBar.gameObject);

                    Transform poseBar = BuildPoseExpressionBar(topHeader);
                    Transform catBar = topHeader.Find("ClothingCategoriesBar");
                    if (poseBar != null && catBar != null)
                        poseBar.SetSiblingIndex(catBar.GetSiblingIndex());
                }
                else if (existingPoseBar != null)
                {
                    existingPoseBar.gameObject.SetActive(showPoseBar);
                }

                Transform existingSubTabs = topHeader.Find("SliderSubTabsBar");
                if (existingSubTabs == null)
                {
                    existingSubTabs = BuildSliderSubTabsBar(topHeader);
                    existingSubTabs.gameObject.SetActive(isSlidersPageActive && enableCustomizeSlidersPage);
                }
                else
                {
                    slidersSubTabsContainer = existingSubTabs;
                }
            }

            if (panelRect != null && slidersScrollRect == null)
            {
                Transform existingSlidersScroll = panelRect.Find("SlidersScrollView");
                if (existingSlidersScroll != null)
                {
                    slidersScrollRect = existingSlidersScroll.GetComponent<ScrollRect>();
                    slidersContentContainer = existingSlidersScroll.Find("Viewport/SlidersContent");
                }
                else
                {
                    CreateMiddleScrollContainer(panelRect, "SlidersScrollView", "SlidersContent", useGridLayout: false,
                        out slidersScrollRect, out slidersContentContainer);
                }
                if (slidersScrollRect != null)
                    slidersScrollRect.gameObject.SetActive(isSlidersPageActive && enableCustomizeSlidersPage);
            }

            ConvertStripToGrid(skinSwatchesContainer);
            ConvertStripToGrid(clothSwatchesContainer);
            EnsureSlidersPageInitialized();
            ApplyPanelLayoutHeights();
        }

        private Transform BuildPageAndToggleBar(Transform headerParent)
        {
            GameObject bar = new GameObject("PageAndToggleBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            bar.transform.SetParent(headerParent, false);
            LayoutElement barLE = bar.GetComponent<LayoutElement>();
            barLE.minHeight = 38f;
            barLE.preferredHeight = 38f;

            HorizontalLayoutGroup hlg = bar.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            wardrobePageButton = CreateStyledButton(bar.transform, "WardrobePageBtn", "Wardrobe", !isSlidersPageActive ? activeHighlightColor : inactiveButtonColor, 16f);
            wardrobePageButton.GetComponent<LayoutElement>().flexibleWidth = 1f;

            customizePageButton = CreateStyledButton(bar.transform, "CustomizePageBtn", "Customize+ (Sliders)", isSlidersPageActive ? activeHighlightColor : inactiveButtonColor, 16f);
            customizePageButton.GetComponent<LayoutElement>().flexibleWidth = 1f;
            customizePageButton.gameObject.SetActive(enableCustomizeSlidersPage);

            iconTextToggleButton = CreateStyledButton(bar.transform, "IconTextToggleBtn", useCategoryIcons ? "View: Icons" : "View: Text", new Color(0.22f, 0.27f, 0.36f, 1f), 15f);
            iconTextToggleButton.GetComponent<LayoutElement>().preferredWidth = 132f;
            iconTextToggleButton.gameObject.SetActive(showIconTextToggleButton);

            bar.SetActive(enableCustomizeSlidersPage || showIconTextToggleButton);
            return bar.transform;
        }

        private Transform BuildSliderSubTabsBar(Transform headerParent)
        {
            GameObject subBar = new GameObject("SliderSubTabsBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            subBar.transform.SetParent(headerParent, false);
            LayoutElement le = subBar.GetComponent<LayoutElement>();
            le.minHeight = 40f;
            le.preferredHeight = 40f;

            HorizontalLayoutGroup hlg = subBar.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            slidersSubTabsContainer = subBar.transform;
            return subBar.transform;
        }

        private void CreateMiddleScrollContainer(
            Transform panelParent,
            string scrollName,
            string contentName,
            bool useGridLayout,
            out ScrollRect scrollRect,
            out Transform contentTransform)
        {
            GameObject scrollObj = CreateUIBox(scrollName, panelParent,
                Vector2.zero, Vector2.one,
                new Vector2(14f, 12f + 190f + 10f),
                new Vector2(-14f, -(12f + 290f + 10f)),
                ActiveUITheme.GetSecondaryPanelBackground());

            scrollRect = scrollObj.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 35f;

            GameObject viewportObj = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportObj.transform.SetParent(scrollObj.transform, false);
            RectTransform vpRect = viewportObj.GetComponent<RectTransform>();
            vpRect.anchorMin = Vector2.zero;
            vpRect.anchorMax = Vector2.one;
            vpRect.offsetMin = new Vector2(4f, 4f);
            vpRect.offsetMax = new Vector2(-22f, -4f);

            GameObject contentObj = new GameObject(contentName, typeof(RectTransform), typeof(ContentSizeFitter));
            contentObj.transform.SetParent(viewportObj.transform, false);
            RectTransform contentRect = contentObj.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.offsetMin = Vector2.zero;
            contentRect.offsetMax = Vector2.zero;

            if (useGridLayout)
            {
                GridLayoutGroup grid = contentObj.AddComponent<GridLayoutGroup>();
                ConfigureClothingGridLayout(grid);
            }
            else
            {
                VerticalLayoutGroup vlg = contentObj.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(10, 10, 10, 10);
                vlg.spacing = 8f;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;
            }

            ContentSizeFitter csf = contentObj.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            GameObject sbObj = CreateUIBox("ScrollbarVertical", scrollObj.transform,
                new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-18f, 4f), new Vector2(-4f, -4f), new Color(0.15f, 0.17f, 0.22f, 1f));
            Scrollbar scrollbar = sbObj.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;

            GameObject sbSliding = new GameObject("SlidingArea", typeof(RectTransform));
            sbSliding.transform.SetParent(sbObj.transform, false);
            RectTransform slidingRect = sbSliding.GetComponent<RectTransform>();
            slidingRect.anchorMin = Vector2.zero;
            slidingRect.anchorMax = Vector2.one;
            slidingRect.offsetMin = Vector2.zero;
            slidingRect.offsetMax = Vector2.zero;

            GameObject sbHandle = CreateUIBox("Handle", sbSliding.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.45f, 0.52f, 0.66f, 1f));
            scrollbar.handleRect = sbHandle.GetComponent<RectTransform>();
            scrollbar.targetGraphic = sbHandle.GetComponent<Image>();

            scrollRect.viewport = vpRect;
            scrollRect.content = contentRect;
            scrollRect.verticalScrollbar = scrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            contentTransform = contentObj.transform;
        }

        private void ConfigureClothingGridLayout(GridLayoutGroup grid)
        {
            if (grid == null) return;
            int cols = Mathf.Clamp(clothingGridColumns, 2, 3);
            grid.padding = new RectOffset(8, 8, 8, 8);
            grid.spacing = new Vector2(10f, 10f);
            grid.cellSize = cols == 2 ? new Vector2(286f, 126f) : new Vector2(188f, 110f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = cols;
            grid.childAlignment = TextAnchor.UpperCenter;
        }

        public void RefreshBottomFooterVisibility()
        {
            ApplyPanelLayoutHeights();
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
                if (adaPresetsOnly)
                {
                    panelRect.anchorMin = new Vector2(0f, 1f);
                    panelRect.anchorMax = new Vector2(1f, 1f);
                    panelRect.pivot = new Vector2(0.5f, 1f);
                    panelRect.offsetMin = new Vector2(0f, -(headerHeight + 24f));
                    panelRect.offsetMax = Vector2.zero;
                }
                else
                {
                    panelRect.anchorMin = Vector2.zero;
                    panelRect.anchorMax = Vector2.one;
                    panelRect.pivot = new Vector2(0.5f, 0.5f);
                    panelRect.offsetMin = Vector2.zero;
                    panelRect.offsetMax = Vector2.zero;
                }
            }

            if (topHeader != null)
            {
                topHeader.anchorMin = new Vector2(0f, 1f);
                topHeader.anchorMax = new Vector2(1f, 1f);
                topHeader.pivot = new Vector2(0.5f, 1f);
                topHeader.offsetMin = new Vector2(14f, -(12f + headerHeight));
                topHeader.offsetMax = new Vector2(-14f, -12f);
            }

            if (footerRect != null)
            {
                footerRect.gameObject.SetActive(!hideFooter);
                footerRect.anchorMin = new Vector2(0f, 0f);
                footerRect.anchorMax = new Vector2(1f, 0f);
                footerRect.pivot = new Vector2(0.5f, 0f);
                footerRect.offsetMin = new Vector2(14f, 12f);
                footerRect.offsetMax = new Vector2(-14f, 12f + footerHeight);
            }

            float middleBottom = hideFooter ? 12f : (12f + footerHeight + 10f);
            Vector2 middleMin = new Vector2(14f, middleBottom);
            Vector2 middleMax = new Vector2(-14f, -(12f + headerHeight + 10f));

            if (clothingScrollRect != null && clothingScrollRect.transform is RectTransform clothRect)
            {
                clothRect.gameObject.SetActive(!adaPresetsOnly && !isSlidersPageActive);
                clothRect.anchorMin = Vector2.zero;
                clothRect.anchorMax = Vector2.one;
                clothRect.offsetMin = middleMin;
                clothRect.offsetMax = middleMax;
            }

            if (slidersScrollRect != null && slidersScrollRect.transform is RectTransform slideRect)
            {
                slideRect.gameObject.SetActive(!adaPresetsOnly && isSlidersPageActive);
                slideRect.anchorMin = Vector2.zero;
                slideRect.anchorMax = Vector2.one;
                slideRect.offsetMin = middleMin;
                slideRect.offsetMax = middleMax;
            }

            if (panelRect != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);
        }

        private float ComputeActiveHeaderHeight(RectTransform topHeader)
        {
            if (topHeader == null)
                return isSlidersPageActive ? 240f : 290f;

            float sum = 0f;
            int activeCount = 0;
            for (int i = 0; i < topHeader.childCount; i++)
            {
                Transform child = topHeader.GetChild(i);
                if (!child.gameObject.activeSelf) continue;
                LayoutElement le = child.GetComponent<LayoutElement>();
                float h = le != null && le.preferredHeight > 0f ? le.preferredHeight : 40f;
                sum += h;
                activeCount++;
            }

            if (activeCount > 1)
                sum += (activeCount - 1) * 8f;

            float minH = (enableAdaMode && adaBehavior == AdaModeBehavior.PresetsOnly) ? 88f : 140f;
            return Mathf.Max(minH, sum + 2f);
        }

        private void EnsureSlidersPageInitialized()
        {
            if (!enableCustomizeSlidersPage) return;
            if (slidersPageController == null)
                slidersPageController = GetComponent<CustomizerSlidersPageController>()
                    ?? AutoAddedComponentTracker.AddComponentTracked<CustomizerSlidersPageController>(gameObject, TrackerTag);

            slidersPageController.SetSectionToggles(
                showBodySlidersSection, showFaceSlidersSection,
                showPatternsSection, showDecalsSection, showColorMixSection);

            if (slidersSubTabsContainer != null && slidersContentContainer != null)
                slidersPageController.Initialize(this, slidersSubTabsContainer, slidersContentContainer, slidersScrollRect);
        }

        private void ApplyPCCameraLock(bool lockNow)
        {
            if (UnityEngine.XR.XRSettings.isDeviceActive || !lockPCCameraDuringCustomization)
                return;

            if (lockNow)
            {
                ActivePCCameraLockInstance = this;

                if (houseAutoSetup == null)
                    houseAutoSetup = FindFirstObjectByType<HouseCustomizerAutoSetup>();

                if (houseAutoSetup != null && !appliedPCCameraLock)
                {
                    savedHousePCCamDisabled = houseAutoSetup.IsPCCameraMovementDisabled;
                    houseAutoSetup.SetPCCameraMovementDisabled(true);
                    appliedPCCameraLock = true;
                }

                CameraController bozoCam = FindFirstObjectByType<CameraController>();
                if (bozoCam != null && bozoCam.enabled)
                {
                    disabledBoZoCamCtrl = bozoCam;
                    bozoCam.enabled = false;
                }
            }
            else
            {
                RestorePCCameraLock();
            }
        }

        private void RestorePCCameraLock()
        {
            if (ActivePCCameraLockInstance == this)
                ActivePCCameraLockInstance = null;

            if (appliedPCCameraLock && houseAutoSetup != null)
            {
                houseAutoSetup.SetPCCameraMovementDisabled(savedHousePCCamDisabled);
                appliedPCCameraLock = false;
            }

            if (disabledBoZoCamCtrl != null)
            {
                disabledBoZoCamCtrl.enabled = true;
                disabledBoZoCamCtrl = null;
            }
        }

        /// <summary>
        /// Toggles ADA Simplified Mode at runtime: PresetsOnly hides all customization controls,
        /// while SkipToKitchenImmediately equips the active preset and enters the Kitchen right away.
        /// </summary>
        public void SetAdaMode(bool enabled, AdaModeBehavior behavior = AdaModeBehavior.PresetsOnly)
        {
            enableAdaMode = enabled;
            adaBehavior = behavior;

            if (enableAdaMode && adaBehavior == AdaModeBehavior.SkipToKitchenImmediately)
            {
                if (isInitialized)
                    ConfirmAndFinishCustomization();
                else
                    _ = ExecuteAdaSkipToKitchenAsync();
                return;
            }

            ApplyAdaModeToUI();
        }

        private void ApplyAdaModeToUI()
        {
            if (customizerCanvas == null) return;
            bool isPresetsOnly = enableAdaMode && adaBehavior == AdaModeBehavior.PresetsOnly;
            if (isPresetsOnly)
                isSlidersPageActive = false;

            Transform topHeader = customizerCanvas.transform.Find("Panel/TopHeader");
            if (topHeader != null)
            {
                Transform pageBar = topHeader.Find("PageAndToggleBar");
                if (pageBar != null)
                    pageBar.gameObject.SetActive(!isPresetsOnly && (enableCustomizeSlidersPage || showIconTextToggleButton));

                Transform poseBar = topHeader.Find("PoseExpressionBar");
                if (poseBar != null)
                    poseBar.gameObject.SetActive(!isPresetsOnly && (showStanceSlider || showExpressionSlider));

                Transform catBar = topHeader.Find("ClothingCategoriesBar");
                if (catBar != null)
                    catBar.gameObject.SetActive(!isPresetsOnly && !isSlidersPageActive);

                Transform subBar = topHeader.Find("SliderSubTabsBar");
                if (subBar != null)
                    subBar.gameObject.SetActive(!isPresetsOnly && isSlidersPageActive);
            }

            if (rotateLeftButton != null)
                rotateLeftButton.gameObject.SetActive(!isPresetsOnly);
            if (rotateRightButton != null)
                rotateRightButton.gameObject.SetActive(!isPresetsOnly);

            ApplyPanelLayoutHeights();
            accessibilityTabManager?.RefreshNavigableItems();
        }

        private async Task ExecuteAdaSkipToKitchenAsync()
        {
            if (isConfirming) return;
            isConfirming = true;

            try
            {
                if (mainCharacter != null && characterPresets != null && characterPresets.Count > 0)
                {
                    int idx = Mathf.Clamp(selectedIndex, 0, characterPresets.Count - 1);
                    DataObject preset = characterPresets[idx];
                    CharacterData data = GetCachedCharacterData(preset);
                    if (data != null)
                        await LoadCharacterSafelyAsync(mainCharacter, data);
                }

                if (carouselRoot != null)
                    carouselRoot.gameObject.SetActive(false);
                if (selectionRing != null)
                    selectionRing.SetActive(false);
                if (customizerCanvas != null)
                    customizerCanvas.gameObject.SetActive(false);

                RestorePCCameraLock();

                if (transitionManager != null)
                    transitionManager.CompleteCustomizationAndMoveToKitchen();
                else if (singleCharacterManager != null)
                    singleCharacterManager.FinishCustomization();
            }
            finally
            {
                isConfirming = false;
            }
        }

        private Transform BuildPoseExpressionBar(Transform headerParent)
        {
            GameObject poseBar = new GameObject("PoseExpressionBar", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            poseBar.transform.SetParent(headerParent, false);
            LayoutElement barLE = poseBar.GetComponent<LayoutElement>();
            barLE.minHeight = 44f;
            barLE.preferredHeight = 44f;

            HorizontalLayoutGroup barLayout = poseBar.GetComponent<HorizontalLayoutGroup>();
            barLayout.spacing = 10f;
            barLayout.childControlWidth = true;
            barLayout.childControlHeight = true;
            barLayout.childForceExpandWidth = true;
            barLayout.childForceExpandHeight = true;

            stanceSlider = CreateLabeledSlider(poseBar.transform, "StanceControl", "Stance", 0f, 1f, false, 0.5f, out stanceValueText);
            expressionSlider = CreateLabeledSlider(poseBar.transform, "ExpressionControl", "Expression", 0f, 6f, true, 0f, out expressionValueText);

            if (stanceSlider != null && stanceSlider.transform.parent != null)
                stanceSlider.transform.parent.gameObject.SetActive(showStanceSlider);
            if (expressionSlider != null && expressionSlider.transform.parent != null)
                expressionSlider.transform.parent.gameObject.SetActive(showExpressionSlider);

            poseBar.SetActive(showStanceSlider || showExpressionSlider);
            return poseBar.transform;
        }

        private Slider CreateLabeledSlider(
            Transform parent,
            string objName,
            string labelText,
            float minValue,
            float maxValue,
            bool wholeNumbers,
            float initialValue,
            out TMP_Text valueText)
        {
            GameObject card = CreateUIBox(objName, parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.12f, 0.14f, 0.19f, 1f));
            card.AddComponent<LayoutElement>().flexibleWidth = 1f;

            VerticalLayoutGroup cardLayout = card.AddComponent<VerticalLayoutGroup>();
            cardLayout.padding = new RectOffset(8, 8, 3, 3);
            cardLayout.spacing = 2f;
            cardLayout.childControlWidth = true;
            cardLayout.childControlHeight = true;
            cardLayout.childForceExpandWidth = true;
            cardLayout.childForceExpandHeight = false;

            GameObject labelRow = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            labelRow.transform.SetParent(card.transform, false);
            LayoutElement labelRowLE = labelRow.GetComponent<LayoutElement>();
            labelRowLE.minHeight = 16f;
            labelRowLE.preferredHeight = 16f;
            HorizontalLayoutGroup labelHLG = labelRow.GetComponent<HorizontalLayoutGroup>();
            labelHLG.childControlWidth = true;
            labelHLG.childControlHeight = true;
            labelHLG.childForceExpandWidth = true;

            TMP_Text lbl = CreateTMPText(labelRow.transform, labelText, 13f, FontStyles.Bold);
            lbl.alignment = TextAlignmentOptions.MidlineLeft;
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            valueText = CreateTMPText(labelRow.transform, wholeNumbers ? "Neutral" : "50%", 13f, FontStyles.Normal);
            valueText.color = new Color(0.76f, 0.88f, 1f, 1f);
            valueText.alignment = TextAlignmentOptions.MidlineRight;
            valueText.gameObject.AddComponent<LayoutElement>().preferredWidth = 96f;

            GameObject sliderObj = new GameObject("Slider", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
            sliderObj.transform.SetParent(card.transform, false);
            LayoutElement sliderLE = sliderObj.GetComponent<LayoutElement>();
            sliderLE.minHeight = 20f;
            sliderLE.preferredHeight = 20f;

            GameObject bg = CreateUIBox("Background", sliderObj.transform,
                new Vector2(0f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(0f, -4f), new Vector2(0f, 4f),
                new Color(0.22f, 0.25f, 0.32f, 1f));
            bg.GetComponent<Image>().raycastTarget = false;

            GameObject fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(sliderObj.transform, false);
            RectTransform fillAreaRect = fillArea.GetComponent<RectTransform>();
            fillAreaRect.anchorMin = new Vector2(0f, 0.5f);
            fillAreaRect.anchorMax = new Vector2(1f, 0.5f);
            fillAreaRect.offsetMin = new Vector2(4f, -4f);
            fillAreaRect.offsetMax = new Vector2(-4f, 4f);

            GameObject fill = CreateUIBox("Fill", fillArea.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, activeHighlightColor);
            fill.GetComponent<Image>().raycastTarget = false;

            GameObject handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(sliderObj.transform, false);
            RectTransform handleAreaRect = handleArea.GetComponent<RectTransform>();
            handleAreaRect.anchorMin = Vector2.zero;
            handleAreaRect.anchorMax = Vector2.one;
            handleAreaRect.offsetMin = new Vector2(8f, 0f);
            handleAreaRect.offsetMax = new Vector2(-8f, 0f);

            GameObject handle = CreateUIBox("Handle", handleArea.transform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(-8f, 1f), new Vector2(8f, -1f), Color.white);
            Image handleImg = handle.GetComponent<Image>();

            Slider slider = sliderObj.GetComponent<Slider>();
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = handle.GetComponent<RectTransform>();
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = minValue;
            slider.maxValue = maxValue;
            slider.wholeNumbers = wholeNumbers;
            slider.SetValueWithoutNotify(initialValue);

            return slider;
        }

        private static void ConvertStripToGrid(Transform swatchContainer)
        {
            if (swatchContainer == null) return;

            if (swatchContainer.parent != null)
            {
                LayoutElement stripLE = swatchContainer.parent.GetComponent<LayoutElement>();
                if (stripLE != null)
                {
                    stripLE.minHeight = 68f;
                    stripLE.preferredHeight = 68f;
                }
            }

            HorizontalLayoutGroup oldHlg = swatchContainer.GetComponent<HorizontalLayoutGroup>();
            if (oldHlg != null)
                DestroyImmediate(oldHlg);

            GridLayoutGroup grid = swatchContainer.GetComponent<GridLayoutGroup>();
            if (grid == null)
                grid = swatchContainer.gameObject.AddComponent<GridLayoutGroup>();

            ConfigureColorGrid(grid);
        }

        private void WireHeaderButtons()
        {
            if (presetLeftButton != null)
            {
                presetLeftButton.onClick.RemoveListener(SlideLeft);
                presetLeftButton.onClick.AddListener(SlideLeft);
                RegisterAccessibleControl(presetLeftButton.gameObject, "Previous Character Preset", "Slide presets left");
            }

            if (presetRightButton != null)
            {
                presetRightButton.onClick.RemoveListener(SlideRight);
                presetRightButton.onClick.AddListener(SlideRight);
                RegisterAccessibleControl(presetRightButton.gameObject, "Next Character Preset", "Slide presets right");
            }

            if (doneButton != null)
            {
                doneButton.onClick.RemoveListener(ConfirmAndFinishCustomization);
                doneButton.onClick.AddListener(ConfirmAndFinishCustomization);
                RegisterAccessibleControl(doneButton.gameObject, "Done Go to Kitchen", "Confirm character and enter kitchen");
            }

            AddHoldSpinTrigger(rotateLeftButton, -1f, "Rotate Character Left");
            AddHoldSpinTrigger(rotateRightButton, 1f, "Rotate Character Right");

            if (categoryTabsContainer != null)
            {
                ScrollRect catScroll = categoryTabsContainer.GetComponentInParent<ScrollRect>();
                Transform bar = catScroll != null ? catScroll.transform.parent : null;
                if (catScroll != null && bar != null)
                {
                    catScroll.horizontalNormalizedPosition = 0f;
                    Button leftCatBtn = bar.Find("CatScrollLeft")?.GetComponent<Button>();
                    Button rightCatBtn = bar.Find("CatScrollRight")?.GetComponent<Button>();
                    if (leftCatBtn != null)
                    {
                        leftCatBtn.onClick.RemoveAllListeners();
                        leftCatBtn.onClick.AddListener(() => catScroll.horizontalNormalizedPosition = Mathf.Clamp01(catScroll.horizontalNormalizedPosition - 0.35f));
                    }
                    if (rightCatBtn != null)
                    {
                        rightCatBtn.onClick.RemoveAllListeners();
                        rightCatBtn.onClick.AddListener(() => catScroll.horizontalNormalizedPosition = Mathf.Clamp01(catScroll.horizontalNormalizedPosition + 0.35f));
                    }
                }
            }

            if (stanceSlider != null)
            {
                stanceSlider.minValue = 0f;
                stanceSlider.maxValue = 1f;
                stanceSlider.wholeNumbers = false;
                stanceSlider.onValueChanged.RemoveListener(OnStanceSliderChanged);
                stanceSlider.onValueChanged.AddListener(OnStanceSliderChanged);
                RegisterAccessibleControl(stanceSlider.gameObject, "Character Stance", "Adjust character stance", "Slider");
                if (stanceSlider.transform.parent != null)
                    stanceSlider.transform.parent.gameObject.SetActive(showStanceSlider);
            }

            if (expressionSlider != null)
            {
                expressionSlider.minValue = 0f;
                expressionSlider.maxValue = 6f;
                expressionSlider.wholeNumbers = true;
                expressionSlider.onValueChanged.RemoveListener(OnExpressionSliderChanged);
                expressionSlider.onValueChanged.AddListener(OnExpressionSliderChanged);
                RegisterAccessibleControl(expressionSlider.gameObject, "Facial Expression", "Select facial expression", "Slider");
                if (expressionSlider.transform.parent != null)
                    expressionSlider.transform.parent.gameObject.SetActive(showExpressionSlider);
            }

            if (wardrobePageButton != null)
            {
                wardrobePageButton.onClick.RemoveAllListeners();
                wardrobePageButton.onClick.AddListener(() => SwitchCustomizerPage(false));
                RegisterAccessibleControl(wardrobePageButton.gameObject, "Wardrobe Page", "Show clothes and accessories");
            }

            if (customizePageButton != null)
            {
                customizePageButton.onClick.RemoveAllListeners();
                customizePageButton.onClick.AddListener(() => SwitchCustomizerPage(true));
                customizePageButton.gameObject.SetActive(enableCustomizeSlidersPage);
                RegisterAccessibleControl(customizePageButton.gameObject, "Customize+ Page", "Show body, face, pattern, and decal sliders");
            }

            if (iconTextToggleButton != null)
            {
                iconTextToggleButton.onClick.RemoveAllListeners();
                iconTextToggleButton.onClick.AddListener(ToggleCategoryDisplayMode);
                iconTextToggleButton.gameObject.SetActive(showIconTextToggleButton);
                UpdateIconTextToggleLabel();
                RegisterAccessibleControl(iconTextToggleButton.gameObject, "Toggle Category View", "Switch category tabs between icons and text");
            }
        }

        private void OnStanceSliderChanged(float value)
        {
            OutfitSystem target = SelectedPreviewCharacter;
            if (target != null)
                target.SetStance(value);

            UpdateStanceReadout(value);
        }

        private void OnExpressionSliderChanged(float value)
        {
            int idx = Mathf.Clamp(Mathf.RoundToInt(value), 0, ExpressionLabels.Length - 1);
            if (selectedIndex >= 0 && selectedIndex < carouselSlots.Count)
            {
                CarouselSlot slot = carouselSlots[selectedIndex];
                slot.expressionValue = idx;
                ApplySlotExpression(slot);
            }

            UpdateExpressionReadout(idx);
        }

        private void SyncPoseAndExpressionUI()
        {
            OutfitSystem target = SelectedPreviewCharacter;
            float stanceVal = target != null ? Mathf.Clamp01(target.stance) : 0.5f;
            if (stanceSlider != null)
                stanceSlider.SetValueWithoutNotify(stanceVal);
            UpdateStanceReadout(stanceVal);

            float exprVal = (selectedIndex >= 0 && selectedIndex < carouselSlots.Count)
                ? carouselSlots[selectedIndex].expressionValue
                : 0f;
            if (expressionSlider != null)
                expressionSlider.SetValueWithoutNotify(exprVal);
            UpdateExpressionReadout(Mathf.RoundToInt(exprVal));
        }

        private void UpdateStanceReadout(float value)
        {
            if (stanceValueText != null)
                stanceValueText.text = $"{Mathf.RoundToInt(Mathf.Clamp01(value) * 100f)}%";
        }

        private void UpdateExpressionReadout(int index)
        {
            if (expressionValueText != null)
            {
                int safeIdx = Mathf.Clamp(index, 0, ExpressionLabels.Length - 1);
                expressionValueText.text = ExpressionLabels[safeIdx];
            }
        }

        private static void ApplySlotExpression(CarouselSlot slot)
        {
            if (slot == null || slot.outfitSystem == null || slot.outfitSystem.animator == null) return;
            SetAnimatorFloatIfExists(slot.outfitSystem.animator, "Expression", slot.expressionValue);
        }

        private static void SetAnimatorFloatIfExists(Animator anim, string paramName, float value)
        {
            if (anim == null || string.IsNullOrEmpty(paramName)) return;
            AnimatorControllerParameter[] parameters = anim.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].type == AnimatorControllerParameterType.Float &&
                    string.Equals(parameters[i].name, paramName, StringComparison.Ordinal))
                {
                    anim.SetFloat(paramName, value);
                    return;
                }
            }
        }

        private void AddHoldSpinTrigger(Button btn, float dir, string adaLabel)
        {
            if (btn == null) return;
            RegisterAccessibleControl(btn.gameObject, adaLabel, "Hold to rotate character");

            EventTrigger trigger = btn.gameObject.GetComponent<EventTrigger>() ?? btn.gameObject.AddComponent<EventTrigger>();

            var down = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            down.callback.AddListener(_ => spinDirection = dir);
            trigger.triggers.Add(down);

            var up = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
            up.callback.AddListener(_ => { if (Mathf.Approximately(spinDirection, dir)) spinDirection = 0f; });
            trigger.triggers.Add(up);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => { if (Mathf.Approximately(spinDirection, dir)) spinDirection = 0f; });
            trigger.triggers.Add(exit);
        }

        private void CreateSelectionRing(bool isEditModeBuild = false)
        {
            if (selectionRing == null && carouselRoot != null)
            {
                Transform existing = carouselRoot.Find("PresetSelectionRing");
                if (existing != null) selectionRing = existing.gameObject;
            }

            bool newlyCreated = false;
            if (selectionRing == null)
            {
                selectionRing = (!isEditModeBuild && Application.isPlaying)
                    ? AutoAddedComponentTracker.CreateGameObjectTracked("PresetSelectionRing", TrackerTag, typeof(MeshFilter), typeof(MeshRenderer))
                    : new GameObject("PresetSelectionRing", typeof(MeshFilter), typeof(MeshRenderer));
                newlyCreated = true;

#if UNITY_EDITOR
                if (!Application.isPlaying)
                    UnityEditor.Undo.RegisterCreatedObjectUndo(selectionRing, "Create PresetSelectionRing");
#endif
            }

            if (selectionRing.transform.parent != carouselRoot && carouselRoot != null)
                selectionRing.transform.SetParent(carouselRoot, false);

            MeshFilter mf = selectionRing.GetComponent<MeshFilter>() ?? selectionRing.AddComponent<MeshFilter>();
            mf.sharedMesh = GetOrCreateSmoothDiscMesh();

            if (newlyCreated)
                selectionRing.transform.localScale = selectionRingScale;

            Renderer rend = selectionRing.GetComponent<MeshRenderer>() ?? selectionRing.AddComponent<MeshRenderer>();
            if (rend != null && (newlyCreated || rend.sharedMaterial == null))
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
                if (sh != null)
                {
                    selectionRingMaterial = new Material(sh)
                    {
                        hideFlags = Application.isPlaying ? HideFlags.DontSave : HideFlags.None
                    };
                    selectionRingMaterial.color = activeHighlightColor;
                    rend.sharedMaterial = selectionRingMaterial;
                }
            }
        }

        private Mesh GetOrCreateSmoothDiscMesh()
        {
            int segs = Mathf.Clamp(selectionRingSegments, 32, 128);
            if (smoothDiscMesh != null)
                return smoothDiscMesh;

            smoothDiscMesh = BuildSmoothDiscMesh(segs, 0.5f, 1f);
            smoothDiscMesh.hideFlags = Application.isPlaying ? HideFlags.DontSave : HideFlags.None;
            return smoothDiscMesh;
        }

        private static Mesh BuildSmoothDiscMesh(int segments, float radius, float height)
        {
            Mesh mesh = new Mesh { name = $"SmoothSelectionDisc_{segments}" };
            float halfH = height * 0.5f;

            // Top cap center + ring, bottom cap center + ring, side top + side bottom rings.
            int vertCount = 1 + (segments + 1) + 1 + (segments + 1) + (segments + 1) * 2;
            Vector3[] verts = new Vector3[vertCount];
            Vector3[] normals = new Vector3[vertCount];
            var tris = new List<int>(segments * 12);

            int topCenterIdx = 0;
            verts[topCenterIdx] = new Vector3(0f, halfH, 0f);
            normals[topCenterIdx] = Vector3.up;

            int topRingStart = 1;
            int botCenterIdx = topRingStart + segments + 1;
            int botRingStart = botCenterIdx + 1;
            int sideStart = botRingStart + segments + 1;

            verts[botCenterIdx] = new Vector3(0f, -halfH, 0f);
            normals[botCenterIdx] = Vector3.down;

            for (int i = 0; i <= segments; i++)
            {
                float a = (i / (float)segments) * Mathf.PI * 2f;
                float cos = Mathf.Cos(a);
                float sin = Mathf.Sin(a);
                Vector3 radial = new Vector3(cos, 0f, sin);

                verts[topRingStart + i] = new Vector3(cos * radius, halfH, sin * radius);
                normals[topRingStart + i] = Vector3.up;

                verts[botRingStart + i] = new Vector3(cos * radius, -halfH, sin * radius);
                normals[botRingStart + i] = Vector3.down;

                verts[sideStart + i * 2] = new Vector3(cos * radius, halfH, sin * radius);
                normals[sideStart + i * 2] = radial;
                verts[sideStart + i * 2 + 1] = new Vector3(cos * radius, -halfH, sin * radius);
                normals[sideStart + i * 2 + 1] = radial;

                if (i < segments)
                {
                    // Top cap
                    tris.Add(topCenterIdx);
                    tris.Add(topRingStart + i + 1);
                    tris.Add(topRingStart + i);

                    // Bottom cap
                    tris.Add(botCenterIdx);
                    tris.Add(botRingStart + i);
                    tris.Add(botRingStart + i + 1);

                    // Side rim
                    int s0 = sideStart + i * 2;
                    int s1 = s0 + 1;
                    int s2 = sideStart + (i + 1) * 2;
                    int s3 = s2 + 1;
                    tris.Add(s0);
                    tris.Add(s2);
                    tris.Add(s1);
                    tris.Add(s2);
                    tris.Add(s3);
                    tris.Add(s1);
                }
            }

            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.triangles = tris.ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void AddClickableHandle(GameObject previewObj, int slotIndex)
        {
            CapsuleCollider col = previewObj.GetComponent<CapsuleCollider>();
            if (col == null)
            {
                col = previewObj.AddComponent<CapsuleCollider>();
                col.center = new Vector3(0f, 0.9f, 0f);
                col.radius = 0.32f;
                col.height = 1.75f;
                col.isTrigger = false;
            }

            XRSimpleInteractable interactable = previewObj.GetComponent<XRSimpleInteractable>()
                ?? previewObj.AddComponent<XRSimpleInteractable>();
            if (!interactable.colliders.Contains(col))
            {
                interactable.colliders.Add(col);
                interactable.enabled = false;
                interactable.enabled = true;
            }

            PresetClickProxy proxy = previewObj.GetComponent<PresetClickProxy>()
                ?? previewObj.AddComponent<PresetClickProxy>();
            proxy.Init(this, slotIndex, interactable);

            CharacterHoverHighlight hoverHighlight = previewObj.GetComponent<CharacterHoverHighlight>();
            if (enableHoverGlow)
            {
                if (hoverHighlight == null)
                    hoverHighlight = previewObj.AddComponent<CharacterHoverHighlight>();
                hoverHighlight.enabled = true;
                hoverHighlight.Configure(hoverGlowColor, capsuleOnly: useCapsuleOutlineOnly);
            }
            else if (hoverHighlight != null)
            {
                hoverHighlight.enabled = false;
            }
        }

        private static void StripGameplayScriptsFromPreview(GameObject previewObj, bool removeExistingOutfits = false)
        {
            DestroyIfExists<BoZoULipSyncBridge>(previewObj);
            DestroyIfExists<CharacterDialogueController>(previewObj);
            DestroyIfExists<SingleCharacterManager>(previewObj);

            if (removeExistingOutfits)
            {
                foreach (Outfit o in previewObj.GetComponentsInChildren<Outfit>(true))
                    Destroy(o.gameObject);
            }

            foreach (AudioSource audio in previewObj.GetComponentsInChildren<AudioSource>(true))
                Destroy(audio);

            foreach (Collider col in previewObj.GetComponentsInChildren<Collider>(true))
                Destroy(col);
        }

        private static void DestroyIfExists<T>(GameObject target) where T : Component
        {
            foreach (T c in target.GetComponentsInChildren<T>(true))
                Destroy(c);
        }

        private static bool IsIndexInWindow(int idx, int start, int visible, int total)
        {
            for (int offset = 0; offset < visible; offset++)
            {
                if (((start + offset) % total) == idx) return true;
            }
            return false;
        }

        private static Outfit ResolveSkinMasterOutfit(OutfitSystem target)
        {
            Outfit head = target.GetOutfit("Head");
            if (head != null) return head;

            Outfit body = target.GetOutfit("Body");
            if (body != null && body.inheritColor != null)
            {
                Outfit parent = target.GetOutfit(body.inheritColor);
                if (parent != null) return parent;
            }
            return body;
        }

        private void ApplyDefaultWarmAndExpandedPalettesIfEnabled()
        {
            if (!useDefaultWarmAndExpandedPalettes) return;

            skinColorSwatches = new List<ColorSwatchPreset>(DefaultSkinSwatches);
            clothingColorSwatches = new List<ColorSwatchPreset>(DefaultClothingSwatches);
        }

        private static Color DeriveSkinShade(Color baseColor)
        {
            // Calibrated to BoZo stylized presets (rich warm reddish shadow rather than desaturated grey).
            return new Color(
                Mathf.Clamp01(baseColor.r * 0.64f),
                Mathf.Clamp01(baseColor.g * 0.06f),
                Mathf.Clamp01(baseColor.b * 0.03f),
                1f);
        }

        private static Color DeriveSkinHighlight(Color baseColor)
        {
            // BoZo stylized presets match Highlights directly to the warm Skin Tone base.
            return new Color(baseColor.r, baseColor.g, baseColor.b, 1f);
        }

        private bool IsOutfitCompatibleWithCharacter(Outfit item, OutfitSystem target)
        {
            if (item == null || item.Type == null) return false;
            if (IsDisallowedItem(item)) return false;

            if (filterByRequiredTags && target != null && item.requiredTags != null && item.requiredTags.Length > 0)
            {
                for (int i = 0; i < item.requiredTags.Length; i++)
                {
                    string tag = item.requiredTags[i];
                    if (string.IsNullOrWhiteSpace(tag)) continue;
                    if (!target.ContainsTag(tag))
                        return false;
                }
            }

            return true;
        }

        private bool IsDisallowedItem(Outfit item)
        {
            if (item == null || item.Type == null) return true;

            string typeName = item.Type.name;
            if (string.Equals(typeName, "UnderUpper", StringComparison.OrdinalIgnoreCase))
                return !showUnderwearTops;
            if (string.Equals(typeName, "UnderLower", StringComparison.OrdinalIgnoreCase))
                return !showUnderwearBottoms;

            return false;
        }

        private static float ColorDistance(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);
        }

        private static string CleanPrefabKey(string raw)
        {
            return raw.Replace("(Clone)", string.Empty).Replace(" ", string.Empty);
        }

        private static string CleanDisplayName(string raw)
        {
            string s = raw.Replace("(Clone)", string.Empty)
                .Replace("BSMC_", string.Empty)
                .Replace("BMSC_", string.Empty);
            int us = s.IndexOf('_');
            if (us >= 0 && us + 1 < s.Length)
                s = s.Substring(us + 1);
            return s.Replace('_', ' ').Trim();
        }

        private static void ClearChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
                Destroy(parent.GetChild(i).gameObject);
        }

        private static void RegisterAccessibleControl(GameObject go, string label, string hint, string role = "Button")
        {
            if (go == null) return;
            AccessibleObject acc = go.GetComponent<AccessibleObject>() ?? go.AddComponent<AccessibleObject>();
            acc.accessibleName = label;
            acc.accessibleRole = role;
            acc.accessibleFunction = hint;
        }

        private Button CreateStyledButton(Transform parent, string objName, string text, Color bgColor, float maxFontSize)
        {
            UIThemeSettings theme = ActiveUITheme;
            Color finalBg = theme.GetButtonColor(bgColor);

            GameObject btnObj = new GameObject(objName, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            btnObj.transform.SetParent(parent, false);
            btnObj.GetComponent<Image>().color = finalBg;
            Button btn = btnObj.GetComponent<Button>();

            TMP_Text tmp = CreateTMPText(btnObj.transform, text, maxFontSize, theme.buttonFontStyle, finalBg);
            tmp.rectTransform.offsetMin = new Vector2(8f, 4f);
            tmp.rectTransform.offsetMax = new Vector2(-8f, -4f);
            return btn;
        }

        [ContextMenu("Apply UI Theme Now")]
        public void ApplyUITheme(UIThemeSettings overrideSettings = null)
        {
            if (overrideSettings != null)
                uiTheme = overrideSettings;

            UIThemeSettings theme = ActiveUITheme;
            bool hasExplicitTheme = overrideSettings != null || uiTheme != null || (UIThemeManager.Instance != null && UIThemeManager.Instance.ActiveTheme != null);
            if (hasExplicitTheme)
            {
                activeHighlightColor = theme.GetButtonColor(theme.buttonActiveColor);
                inactiveButtonColor = theme.GetButtonColor(theme.buttonNormalColor);
            }

            if (customizerCanvas == null) return;

            if (overrideCanvasSizeFromTheme && customizerCanvas.transform is RectTransform canvasRect)
            {
                canvasRect.sizeDelta = new Vector2(Mathf.Max(680f, theme.customizerCanvasSize.x), Mathf.Max(1080f, theme.customizerCanvasSize.y));
                canvasRect.localScale = Vector3.one * theme.customizerCanvasWorldScale;
            }

            Transform panel = customizerCanvas.transform.Find("Panel");
            if (panel != null)
            {
                Image panelImg = panel.GetComponent<Image>();
                if (panelImg != null) panelImg.color = theme.GetPanelBackground();

                Transform catScroll = panel.Find("TopHeader/ClothingCategoriesBar/ClothingCategoriesScroll");
                if (catScroll != null && catScroll.GetComponent<Image>() is Image catImg)
                    catImg.color = theme.GetSecondaryPanelBackground();

                Transform titleBox = panel.Find("TopHeader/PresetNavBar/PresetTitleBox");
                if (titleBox != null && titleBox.GetComponent<Image>() is Image titleImg)
                {
                    titleImg.color = theme.GetCardBackground();
                    if (presetTitleText != null)
                        theme.ApplyTextStyle(presetTitleText, theme.headingFontSize, theme.headingFontStyle, titleImg.color, theme.primaryTextColor, configureAutoSizing: true);
                }

                if (doneButton != null)
                    theme.ApplyButtonStyle(doneButton, theme.buttonConfirmColor, 18f);
                if (presetLeftButton != null)
                    theme.ApplyButtonStyle(presetLeftButton, inactiveButtonColor, 18f);
                if (presetRightButton != null)
                    theme.ApplyButtonStyle(presetRightButton, inactiveButtonColor, 18f);
                if (rotateLeftButton != null)
                    theme.ApplyButtonStyle(rotateLeftButton, inactiveButtonColor, 16f);
                if (rotateRightButton != null)
                    theme.ApplyButtonStyle(rotateRightButton, inactiveButtonColor, 16f);
                if (wardrobePageButton != null)
                    theme.ApplyButtonStyle(wardrobePageButton, !isSlidersPageActive ? activeHighlightColor : inactiveButtonColor, 16f);
                if (customizePageButton != null)
                    theme.ApplyButtonStyle(customizePageButton, isSlidersPageActive ? activeHighlightColor : inactiveButtonColor, 16f);
                if (iconTextToggleButton != null)
                    theme.ApplyButtonStyle(iconTextToggleButton, inactiveButtonColor, 15f);
            }

            if (clothingScrollRect != null && clothingScrollRect.GetComponent<Image>() is Image cScrollImg)
                cScrollImg.color = theme.GetSecondaryPanelBackground();
            if (slidersScrollRect != null && slidersScrollRect.GetComponent<Image>() is Image sScrollImg)
                sScrollImg.color = theme.GetSecondaryPanelBackground();

            PopulateCategoryTabs();
            SelectCategory(activeCategory);
            if (slidersPageController != null)
            {
                slidersPageController.RebuildSubTabs();
                if (isSlidersPageActive)
                    slidersPageController.RebuildActiveTabContent();
            }
        }

        private Button CreateOutfitTileButton(Transform parent, Outfit prefab)
        {
            GameObject tile = new GameObject($"Tile_{prefab.name}", typeof(RectTransform), typeof(Image), typeof(Button));
            tile.transform.SetParent(parent, false);
            tile.GetComponent<Image>().color = inactiveButtonColor;
            Button btn = tile.GetComponent<Button>();

            if (prefab.OutfitIcon != null)
            {
                GameObject iconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconObj.transform.SetParent(tile.transform, false);
                RectTransform ir = iconObj.GetComponent<RectTransform>();
                ir.anchorMin = new Vector2(0.06f, showItemNamesOnTiles ? 0.24f : 0.08f);
                ir.anchorMax = new Vector2(0.94f, showItemNamesOnTiles ? 0.94f : 0.92f);
                ir.offsetMin = Vector2.zero;
                ir.offsetMax = Vector2.zero;

                Image iconImg = iconObj.GetComponent<Image>();
                iconImg.sprite = prefab.OutfitIcon;
                iconImg.preserveAspect = true;
                iconImg.raycastTarget = false;
            }

            if (showItemNamesOnTiles || prefab.OutfitIcon == null)
            {
                TMP_Text lbl = CreateTMPText(tile.transform, CleanDisplayName(prefab.name), 15f, FontStyles.Bold);
                lbl.rectTransform.anchorMin = Vector2.zero;
                lbl.rectTransform.anchorMax = new Vector2(1f, prefab.OutfitIcon != null ? 0.26f : 1f);
                lbl.rectTransform.offsetMin = new Vector2(4f, 2f);
                lbl.rectTransform.offsetMax = new Vector2(-4f, -2f);
            }

            return btn;
        }

        private static Button CreateColorSwatchButton(Transform parent, string objName, Color swatchColor, out Image outlineImg)
        {
            GameObject frame = new GameObject(objName, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            frame.transform.SetParent(parent, false);
            frame.GetComponent<LayoutElement>().preferredWidth = 56f;
            frame.GetComponent<LayoutElement>().preferredHeight = 30f;
            outlineImg = frame.GetComponent<Image>();
            outlineImg.color = new Color(1f, 1f, 1f, 0.25f);

            GameObject fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(frame.transform, false);
            RectTransform fr = fill.GetComponent<RectTransform>();
            fr.anchorMin = Vector2.zero;
            fr.anchorMax = Vector2.one;
            fr.offsetMin = new Vector2(4f, 4f);
            fr.offsetMax = new Vector2(-4f, -4f);
            Image fillImg = fill.GetComponent<Image>();
            fillImg.color = swatchColor;
            fillImg.raycastTarget = false;

            return frame.GetComponent<Button>();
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

        private TMP_Text CreateTMPText(Transform parent, string text, float maxFontSize, FontStyles style, Color? surfaceColor = null)
        {
            UIThemeSettings theme = ActiveUITheme;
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

            Color bg = surfaceColor ?? theme.GetPanelBackground();
            theme.ApplyTextStyle(
                tmp,
                maxFontSize,
                style,
                bg,
                theme.primaryTextColor,
                configureAutoSizing: true,
                autoSizeMin: theme.minimumReadableFontSize);
            return tmp;
        }

        private static Type FindType(string fullName)
        {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = asm.GetType(fullName);
                if (t != null) return t;
            }
            return null;
        }

        /// <summary>
        /// Attached to each 3D carousel character so mouse clicks or VR XR rays select it.
        /// </summary>
        public sealed class PresetClickProxy : MonoBehaviour, IPointerClickHandler
        {
            private PresetOutfitCarouselCustomizer owner;
            private int slotIndex;
            private XRSimpleInteractable interactable;
#if ENABLE_INPUT_SYSTEM
            private InputAction xrTriggerAction;
#endif

            public void Init(PresetOutfitCarouselCustomizer customizer, int index, XRSimpleInteractable xrInteractable)
            {
                owner = customizer;
                slotIndex = index;
                interactable = xrInteractable;

                if (interactable != null)
                {
                    interactable.selectEntered.RemoveListener(OnXRSelectEntered);
                    interactable.selectEntered.AddListener(OnXRSelectEntered);
                }

#if ENABLE_INPUT_SYSTEM
                if (xrTriggerAction == null)
                {
                    xrTriggerAction = new InputAction("XRPresetCarouselTrigger", InputActionType.Button);
                    xrTriggerAction.AddBinding("<XRController>/{TriggerButton}");
                    xrTriggerAction.AddBinding("<MetaAimHand>/indexPressed");
                    xrTriggerAction.performed += OnXRTriggerPerformed;
                    xrTriggerAction.Enable();
                }
#endif
            }

            private void OnDestroy()
            {
                if (interactable != null)
                    interactable.selectEntered.RemoveListener(OnXRSelectEntered);

#if ENABLE_INPUT_SYSTEM
                if (xrTriggerAction != null)
                {
                    xrTriggerAction.performed -= OnXRTriggerPerformed;
                    xrTriggerAction.Dispose();
                    xrTriggerAction = null;
                }
#endif
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                owner?.SelectPreset(slotIndex);
            }

            private void OnXRSelectEntered(SelectEnterEventArgs _)
            {
                owner?.SelectPreset(slotIndex);
            }

#if ENABLE_INPUT_SYSTEM
            private void OnXRTriggerPerformed(InputAction.CallbackContext _)
            {
                if (interactable != null && interactable.isHovered)
                    owner?.SelectPreset(slotIndex);
            }
#endif
        }
    }
}
