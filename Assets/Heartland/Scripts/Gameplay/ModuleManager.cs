using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Bozo.ModularCharacters;
using Heartland.Accessibility;
using Heartland.Character;
using Heartland.Core;
using Heartland.Dialogue;
using Heartland.Localization;
using Heartland.Quiz;
using Heartland.Theming;
using Heartland.World;
using TMPro;
using uLipSync;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.XR;

namespace Heartland.Gameplay
{
    using AccessibleObject = Heartland.Accessibility.AccessibleObject;
    using TranslationManager = Heartland.Localization.TranslationManager;
    using UIThemeSettings = Heartland.Theming.UIThemeSettings;
    using UnifiedQuizController = Heartland.Quiz.UnifiedQuizController;

    /// <summary>
    /// Single unified runtime controller for Heartland:
    /// - Modules -> Scenes -> Tasks / Quizzes -> Start & Continue buttons (CSV-driven)
    /// - Black-fade multi-location & multi-anchor teleports with XR head alignment (absorbs StageLocationManager)
    /// - Continuous Character Speech, 0-5s pause, Click-to-Skip, uLipSync, PC ScreenSpace + VR WorldSpace subtitles
    /// - PC fixed-camera task framing + VR directional gaze reminder pop-up (absorbs VRLookAtTaskPrompt).
    /// </summary>
    public class ModuleManager : MonoBehaviour, IThemeableUI
    {
        public enum TaskCompletionMode
        {
            InspectAllObjects = 0,
            SelectCorrectObject = 1,
            InspectAnyOneObject = 2,
            ManualExternalComplete = 3
        }

        public enum SceneStepType
        {
            DialogueThenButton = 0,
            DialogueThenTask = 1,
            DialogueThenQuiz = 2
        }

        public enum CharacterClickSkipMode
        {
            SkipCurrentLine = 0,
            SkipEntireSequence = 1
        }

        public enum TaskTelemetrySendMode
        {
            OnEachSelection = 0,
            OnTaskCompleted = 1,
            Both = 2
        }

        [Serializable]
        public class TaskSelectionRecord
        {
            public int selectionOrder;
            public string itemId;
            public string objectTitle;
            public string gameObjectName;
            public bool isCorrectChoice;
            public int objectSelectionCount;
            public float elapsedTaskSeconds;
        }

        [Serializable]
        public class TaskTelemetryPayload
        {
            public string userID;
            public string eventType;
            public string moduleId;
            public string moduleTitle;
            public string sceneId;
            public string sceneTitle;
            public string completionMode;
            public int selectionOrder;
            public string selectedItemId;
            public string selectedObjectTitle;
            public string selectedObjectGameObjectName;
            public bool isCorrectChoice;
            public int selectedObjectCount;
            public int totalSelectionsInTask;
            public int attemptsUntilCorrect;
            public bool correctAchieved;
            public bool taskCompleted;
            public float elapsedTaskSeconds;
            public string selectionOrderSequence;
            public string perObjectSelectionCounts;
            public string timestampUtc;
        }

        [Serializable]
        public class LocationWaypoint
        {
            public string locationId = "Location1";
            public string displayName = "Location 1";
            public Transform characterPoint;
            public Transform playerRigPoint;

            [Header("State On Arrival")]
            public bool isCustomizationStage = false;
            public bool allowPlayerMovement = true;

            [Header("Optional Room Objects")]
            public GameObject[] activateOnArrival;
            public GameObject[] deactivateOnArrival;

            [Header("Events")]
            public UnityEvent OnArrived;
        }

        [Serializable]
        public struct LocalizedSpeechVariant
        {
            public string languageCode;
            [TextArea(2, 4)] public string text;
            public BakedData bakedLipSync;
            public AudioClip voiceClip;
        }

        [Serializable]
        public struct DialogueLine
        {
            public string translationID;
            [TextArea(2, 4)] public string text;
            public BakedData bakedLipSync;
            public AudioClip voiceClip;
            public float duration;
            public float animatorExpression;
            public List<LocalizedSpeechVariant> localizedVariants;
        }

        [Serializable]
        public class SharedObjectVisualSettings
        {
            [Header("Hover Glow (Matches Character)")]
            public bool enableHoverGlow = true;
            public Color hoverGlowColor = new Color(0.25f, 0.85f, 1.0f, 1.0f);
            [Range(0.002f, 0.04f)] public float glowOutlineWidth = 0.01f;

            [Header("Floating Label")]
            public Vector2 autoLabelSize = new Vector2(280f, 70f);
            public float autoLabelScale = 0.0011f;

            [Header("Inspection Rotation")]
            public float pcRotateStepDegrees = 30f;
            public float pcHoldRotateSpeed = 95f;
            public bool returnToStartPoseOnVRRelease = true;
            public bool autoCreatePCRotationButtonsIfEmpty = true;

            [Header("Theme")]
            public UIThemeSettings uiTheme;
        }

        [Serializable]
        public class TaskObjectConfig
        {
            public string itemId = "";
            public GameObject targetObject;
            public string objectTitle = "Task Object";
            public bool isCorrectChoice = false;
            public bool enableInspectionRotation = false;
            public DialogueLine feedbackDialogue = new DialogueLine
            {
                text = "Let's inspect this item.",
                duration = 5f,
                animatorExpression = 0f
            };

            [Header("Optional Label & PC Rotation UI Overrides")]
            public bool showFloatingLabel = true;
            public Vector3 labelOffset = new Vector3(0f, 0.32f, 0f);
            public Canvas customLabelCanvas;
            public TMP_Text customLabelText;
            public GameObject customPCRotationPanel;

            [NonSerialized] public TaskInteractableObject runtimeComponent;
        }

        [Serializable]
        public class ModuleSceneConfig
        {
            [Header("Scene Identity & Step Type")]
            public string sceneId = "Scene1";
            public string displayName = "Scene 1";
            public SceneStepType stepType = SceneStepType.DialogueThenTask;

            [Header("Anchors (Leave Empty To Reuse Module Default Anchors)")]
            public bool fadeTeleportOnEnter = true;
            public Transform characterAnchor;
            public Transform playerAnchor;

            [Header("PC Camera & VR Look Target")]
            public Transform pcFixedCameraPose;
            public Transform taskLookTarget;
            public bool lockPCCamera = true;
            public bool allowPlayerMovement = false;
            public bool showVRLookPrompt = true;

            [Header("Character Dialogue (Auto-Advances With 0-5s Pause)")]
            public List<DialogueLine> dialogueLines = new List<DialogueLine>();
            public bool waitForDialogueBeforeActivity = true;

            [Header("Task Step (When Step Type = DialogueThenTask)")]
            public TaskCompletionMode completionMode = TaskCompletionMode.SelectCorrectObject;
            public List<TaskObjectConfig> taskObjects = new List<TaskObjectConfig>();
            public DialogueLine completionDialogue;

            [Header("Quiz Step (When Step Type = DialogueThenQuiz)")]
            public UnifiedQuizController quizController;
            public GameObject quizRoot;

            [Header("Scene Visuals & Start / Continue Button")]
            public GameObject[] extraObjectsToEnable;
            public Button continueOrStartButton;
            public GameObject continueOrStartButtonRoot;

            [Header("Events")]
            public UnityEvent OnSceneStarted;
            public UnityEvent OnActivityUnlocked;
            public UnityEvent OnSceneCompleted;
        }

        [Serializable]
        public class StoryModuleConfig
        {
            [Header("Location / Module Identity")]
            public string moduleId = "Module1";
            public string displayName = "Location Module 1";
            public string stageLocationId = "";
            public Transform defaultCharacterAnchor;
            public Transform defaultPlayerAnchor;

            [Header("Scenes In Order (Intro -> Tasks -> Quiz -> Final)")]
            public List<ModuleSceneConfig> scenes = new List<ModuleSceneConfig>();

            [Header("Events")]
            public UnityEvent OnModuleStarted;
            public UnityEvent OnModuleCompleted;
        }

        [Header("CSV Story Data Source (Like Quiz CSV)")]
        [SerializeField] private string storyCSVResourceName = "Module1_SugarReduction";
        [SerializeField] private TextAsset storyCSVOverride;
        [SerializeField] private bool loadFromCSVOnAwake = true;

        [Header("Core References")]
        [SerializeField] private CharacterCustomizationSession customizationSession;
        [SerializeField] private CustomizationDataCollector dataCollector;
        [SerializeField] private PlayerLocomotionController playerLocomotion;
        [SerializeField] private BoZoULipSyncBridge uLipSyncBridge;
        [SerializeField] private OutfitSystem outfitSystem;
        [SerializeField] private Transform characterRoot;
        [SerializeField] private Transform playerRig;

        [Header("Location Waypoints & Screen Fade")]
        [SerializeField] private string defaultPostCustomizationLocationId = "Kitchen";
        [SerializeField] private List<LocationWaypoint> locations = new List<LocationWaypoint>
        {
            new LocationWaypoint { locationId = "Bedroom", displayName = "Bedroom (Creator)", isCustomizationStage = true, allowPlayerMovement = false },
            new LocationWaypoint { locationId = "Kitchen", displayName = "Kitchen", isCustomizationStage = false, allowPlayerMovement = true },
            new LocationWaypoint { locationId = "LivingRoom", displayName = "Living Room", isCustomizationStage = false, allowPlayerMovement = true },
            new LocationWaypoint { locationId = "DiningRoom", displayName = "Dining Room", isCustomizationStage = false, allowPlayerMovement = true },
            new LocationWaypoint { locationId = "Bathroom", displayName = "Bathroom", isCustomizationStage = false, allowPlayerMovement = true },
            new LocationWaypoint { locationId = "Garden", displayName = "Backyard / Garden", isCustomizationStage = false, allowPlayerMovement = true }
        };
        [SerializeField] private CanvasGroup fadeCanvasGroup;
        [SerializeField] private Color fadeColor = Color.black;
        [SerializeField] private float fadeOutDuration = 0.5f;
        [SerializeField] private float blackHoldDuration = 0.2f;
        [SerializeField] private float fadeInDuration = 0.5f;

        [Header("World-Space Subtitles (VR / Fallback)")]
        [SerializeField] private TMP_Text subtitleText;
        [SerializeField] private GameObject subtitlePanel;
        [SerializeField] private bool autoCreateSubtitleCanvasIfEmpty = true;
        [SerializeField] private Vector2 subtitleCanvasSize = new Vector2(640f, 160f);
        [SerializeField] private float subtitleCanvasWorldScale = 0.0014f;
        [SerializeField] private bool rotateSubtitleAroundCharacter = true;
        [SerializeField] private Vector3 subtitleOrbitOffset = new Vector3(0f, 2.05f, 0.35f);
        [SerializeField] private float subtitleOrbitSpeed = 10f;
        [SerializeField] private bool subtitleUprightOnly = true;

        [Header("PC Screen-Space Subtitles")]
        [SerializeField] private bool useScreenSpaceSubtitlesOnPC = true;
        [SerializeField] private GameObject pcScreenSpaceSubtitlePanel;
        [SerializeField] private TMP_Text pcScreenSpaceSubtitleText;

        [Header("VR Gaze Prompt (If Player Looks Away From Task)")]
        [SerializeField] private Canvas vrPromptCanvas;
        [SerializeField] private GameObject vrPromptPanel;
        [SerializeField] private TMP_Text vrPromptText;
        [SerializeField] private bool vrPromptActiveInVR = true;
        [SerializeField] private bool vrPromptAllowDesktopTest = false;
        [Range(10f, 80f)] [SerializeField] private float vrLookAwayAngleThreshold = 32f;
        [Min(0.2f)] [SerializeField] private float vrLookAwayGraceSeconds = 2.5f;
        [Min(0.5f)] [SerializeField] private float vrPromptDisplaySeconds = 3.5f;
        [Min(0.5f)] [SerializeField] private float vrPromptRepeatCooldown = 6.0f;
        [SerializeField] private float vrAutoPromptDistance = 1.4f;

        [Header("Dialogue Playback & Interaction")]
        [Min(0.5f)]
        [SerializeField] private float defaultDialogueDuration = 5f;
        [Range(0f, 5f)]
        [SerializeField] private float pauseBetweenLinesSeconds = 0.5f;
        [SerializeField] private bool clickCharacterToSkipDialogue = false;
        [SerializeField] private CharacterClickSkipMode characterClickSkipMode = CharacterClickSkipMode.SkipCurrentLine;
        [Range(0f, 1f)]
        [SerializeField] private float minCharacterSkipInterval = 0.2f;
        [SerializeField] private bool autoSetupCharacterClickToSkip = true;
        [SerializeField] private bool autoResolveAudioAndTextByID = true;
        [SerializeField] private bool announceSubtitlesToScreenReader = true;
        [SerializeField] private bool facePlayerWhenTalking = true;
        [SerializeField] private float bodyTurnSpeed = 4f;

        [Header("Dialogue Facial Expression Fallback")]
        [Tooltip("Animator 'Expression' value when idle or when no BakedData lip-sync is present (0 = BSMC_Neutral so BoZoULipSyncBridge keeps clean idle smile).")]
        [Range(0f, 1f)]
        [SerializeField] private float defaultNoBakedDataExpression = 0f;
        [Tooltip("Upper cap for Animator 'Expression' parameter (1 = BSMC_Smile max). Lower this to soften Animator expressions.")]
        [Range(0f, 1f)]
        [SerializeField] private float maxAnimatorExpression = 1f;
        [SerializeField] private bool forceIdleSmileWhenNoBakedData = true;

        [Header("Google Sheets Task Telemetry (Matches Quiz)")]
        [SerializeField] private bool recordTaskSelectionTelemetry = true;
        [SerializeField] private TaskTelemetrySendMode taskTelemetrySendMode = TaskTelemetrySendMode.OnEachSelection;
        [SerializeField] private HeartlandEndpointsConfig endpointsConfig;
        [SerializeField] private string googleScriptURLOverride = "";
        [Tooltip("If checked and Task Telemetry URL is empty on HeartlandEndpointsConfig, reuse Quiz Telemetry URL.")]
        [SerializeField] private bool fallbackToQuizEndpointIfTaskUrlEmpty = true;
        [SerializeField] private string telemetryUserId = "Player1";

        [Header("Standardized Theme")]
        [SerializeField] private UIThemeSettings uiTheme;
        [SerializeField] private bool overrideSubtitleSizeFromTheme = false;

        [Header("Unified Entry & Story Triggers")]
        [SerializeField] private Button startSeriesButton;
        [SerializeField] private bool autoStartFirstModuleOnLocation = true;
        [SerializeField] private string autoStartLocationId = "Kitchen";
        [SerializeField] private bool hideAllSceneVisualsUntilStarted = true;
        [SerializeField] private bool showTaskObjectsBeforeDialogue = true;
        [SerializeField] private bool clearPCCameraLockWhenStoryEnds = true;
        [SerializeField] private bool allowFreeMovementAfterStoryEnds = true;

        [Header("Shared Task Object Defaults (Applied To All Objects)")]
        [SerializeField] private SharedObjectVisualSettings sharedObjectDefaults = new SharedObjectVisualSettings();

        [Header("Modules / Locations Sequence")]
        [SerializeField] private List<StoryModuleConfig> modules = new List<StoryModuleConfig>();

        [Header("Events")]
        public UnityEvent<string> OnLocationChanged;
        public UnityEvent OnStoryStarted;
        public UnityEvent OnStoryCompleted;
        public UnityEvent OnConversationStarted;
        public UnityEvent<string> OnLineDisplayed;
        public UnityEvent OnConversationEnded;

        private Canvas autoFadeCanvas;
        private bool isTransitioning;
        private int currentLocationIndex = -1;
        private int currentModuleIndex = -1;
        private int currentSceneIndex = -1;
        private bool currentSceneCompleted;
        private bool hasAutoStartedForLocation;
        private UnifiedQuizController subscribedQuiz;

        private Transform subtitleOrbitTransform;
        private bool subtitleOrbitTracked;
        private WorldPointerInteractable characterPointerInteractable;
        private Coroutine sequenceCoroutine;
        private Action activeSequenceOnComplete;
        private IReadOnlyList<DialogueLine> activeSequence;
        private int activeLineIndex = -1;
        private bool isDialogueActive;
        private bool skipCurrentLineRequested;
        private int lastCharacterSkipFrame = -1;
        private float lastCharacterSkipTime = -10f;
        private float lastPlayedEstimatedDuration = 5f;

        private readonly List<TaskSelectionRecord> currentTaskSelections = new List<TaskSelectionRecord>();
        private readonly Dictionary<string, int> currentTaskSelectionCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private float currentTaskStartTime;
        private int currentTaskAttemptsUntilCorrect;
        private bool currentTaskCorrectRecorded;
        private bool currentTaskSummarySent;
        private ModuleSceneConfig pendingCompletionScene;

        public IReadOnlyList<TaskSelectionRecord> CurrentTaskSelections => currentTaskSelections;

        private Transform vrTargetTransform;
        private bool vrMonitoringActive;
        private float vrLookAwayTimer;
        private float vrPromptVisibleTimer;
        private float vrCooldownTimer;
        private bool vrPromptShowing;

        public bool IsTalking => uLipSyncBridge != null && uLipSyncBridge.IsTalking;
        public bool IsSequencePlaying => sequenceCoroutine != null;
        public string CurrentLocationId =>
            (currentLocationIndex >= 0 && currentLocationIndex < locations.Count) ? locations[currentLocationIndex].locationId : string.Empty;
        public IReadOnlyList<LocationWaypoint> Locations => locations;
        public int CurrentModuleIndex => currentModuleIndex;
        public int CurrentSceneIndex => currentSceneIndex;
        public StoryModuleConfig CurrentModule => (currentModuleIndex >= 0 && currentModuleIndex < modules.Count) ? modules[currentModuleIndex] : null;
        public ModuleSceneConfig CurrentScene =>
            (CurrentModule != null && currentSceneIndex >= 0 && currentSceneIndex < CurrentModule.scenes.Count)
                ? CurrentModule.scenes[currentSceneIndex]
                : null;

        private void Awake()
        {
            if (customizationSession == null) customizationSession = FindFirstObjectByType<CharacterCustomizationSession>(FindObjectsInactive.Include);
            if (dataCollector == null) dataCollector = FindFirstObjectByType<CustomizationDataCollector>(FindObjectsInactive.Include);
            if (playerLocomotion == null) playerLocomotion = FindFirstObjectByType<PlayerLocomotionController>(FindObjectsInactive.Include);
            if (uLipSyncBridge == null) uLipSyncBridge = FindFirstObjectByType<BoZoULipSyncBridge>(FindObjectsInactive.Include);
            if (outfitSystem == null)
                outfitSystem = uLipSyncBridge != null ? uLipSyncBridge.GetComponent<OutfitSystem>() : PresetCarouselStageController.FindSceneMainCharacter();

            if (characterRoot == null && outfitSystem != null) characterRoot = outfitSystem.transform;
            if (playerRig == null && playerLocomotion != null) playerRig = playerLocomotion.transform;

            if (subtitlePanel != null) subtitlePanel.SetActive(false);
            if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(false);
            if (vrPromptPanel != null) vrPromptPanel.SetActive(false);

            EnsureFadeOverlay();
            SetFadeAlpha(0f);

            if (autoSetupCharacterClickToSkip && outfitSystem != null)
            {
                GameObject hitTarget = outfitSystem.gameObject;
                DisableConflictingLegacyControllers(hitTarget);

                WorldPointerInteractable[] existingInteractables = hitTarget.GetComponents<WorldPointerInteractable>();
                characterPointerInteractable = existingInteractables.Length > 0 ? existingInteractables[0] : null;
                for (int i = 1; i < existingInteractables.Length; i++)
                {
                    if (existingInteractables[i] != null) existingInteractables[i].enabled = false;
                }

                if (characterPointerInteractable == null)
                    characterPointerInteractable = HeartlandComponentTracker.AddComponentTracked<WorldPointerInteractable>(hitTarget, nameof(ModuleManager));

                characterPointerInteractable.Configure(
                    WorldPointerInteractable.AutoColliderKind.CapsuleCharacter,
                    100f,
                    ignoreOverUI: true,
                    hitRoot: hitTarget.transform,
                    activationGuard: () => clickCharacterToSkipDialogue && (IsSequencePlaying || IsTalking || isDialogueActive));
                hitTarget.GetComponent<CharacterHoverHighlight>()?.RefreshInteractableBinding();
            }

            if (loadFromCSVOnAwake)
                LoadModulesFromCSV();

            if (startSeriesButton != null)
                startSeriesButton.onClick.AddListener(StartStory);

            foreach (StoryModuleConfig mod in modules)
            {
                if (mod == null || mod.scenes == null) continue;
                foreach (ModuleSceneConfig sc in mod.scenes)
                {
                    if (sc == null) continue;
                    InitializeSceneTaskObjects(sc);

                    if (sc.continueOrStartButton != null)
                    {
                        sc.continueOrStartButton.onClick.RemoveListener(Advance);
                        sc.continueOrStartButton.onClick.AddListener(Advance);
                    }

                    if (hideAllSceneVisualsUntilStarted)
                        SetSceneVisualsEnabled(sc, false, includeQuiz: true, includeButton: true);
                }
            }
        }

        private void OnEnable()
        {
            if (characterPointerInteractable != null) characterPointerInteractable.Activated += HandleCharacterClicked;
            if (TranslationManager.Instance != null) TranslationManager.Instance.OnLanguageChanged += OnLanguageChanged;
        }

        private void OnDisable()
        {
            if (characterPointerInteractable != null) characterPointerInteractable.Activated -= HandleCharacterClicked;
            if (TranslationManager.Instance != null) TranslationManager.Instance.OnLanguageChanged -= OnLanguageChanged;
            UnsubscribeActiveQuiz();
        }

        private void Update()
        {
            if (facePlayerWhenTalking && IsTalking && outfitSystem != null && Camera.main != null)
            {
                Vector3 toPlayer = Camera.main.transform.position - outfitSystem.transform.position;
                toPlayer.y = 0f;
                if (toPlayer.sqrMagnitude > 0.01f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(toPlayer.normalized, Vector3.up);
                    outfitSystem.transform.rotation = Quaternion.Slerp(outfitSystem.transform.rotation, targetRot, Time.deltaTime * bodyTurnSpeed);
                }
            }

            UpdateVRLookPrompt();
        }

        private void LateUpdate()
        {
            if (rotateSubtitleAroundCharacter && subtitlePanel != null && subtitlePanel.activeInHierarchy)
                UpdateSubtitleOrbitAroundCharacter(instant: subtitleOrbitSpeed <= 0f);
        }

        private void HandleCharacterClicked()
        {
            if (!clickCharacterToSkipDialogue || !(IsSequencePlaying || IsTalking || isDialogueActive)) return;
            if (lastCharacterSkipFrame == Time.frameCount) return;
            if (Time.unscaledTime - lastCharacterSkipTime < minCharacterSkipInterval) return;

            lastCharacterSkipFrame = Time.frameCount;
            lastCharacterSkipTime = Time.unscaledTime;

            if (characterClickSkipMode == CharacterClickSkipMode.SkipEntireSequence)
                SkipActiveDialogue();
            else
                SkipCurrentLine();
        }

        private void DisableConflictingLegacyControllers(GameObject hitTarget)
        {
            if (hitTarget == null) return;
            MonoBehaviour[] components = hitTarget.GetComponents<MonoBehaviour>();
            for (int i = 0; i < components.Length; i++)
            {
                MonoBehaviour mb = components[i];
                if (mb == null || mb == this || !mb.enabled) continue;
                string typeName = mb.GetType().Name;
                if (typeName == "CharacterDialogueController" ||
                    typeName == "TaskSeriesManager" ||
                    typeName == "StageLocationManager" ||
                    typeName == "VRLookAtTaskPrompt")
                {
                    mb.enabled = false;
                    Debug.LogWarning($"[ModuleManager] Disabled legacy component '{typeName}' on '{hitTarget.name}' so it does not conflict with dialogue/click-to-skip.", hitTarget);
                }
            }
        }

        // --- Unified Fade & Teleportation (Replaces StageLocationManager) ---
        public void CompleteCustomizationAndGoToDefault() => CompleteCustomizationAndGoToDefault(null);

        public void CompleteCustomizationAndGoToDefault(Func<Task> onScreenBlackAsync, Action onFinished = null)
        {
            if (!string.IsNullOrEmpty(defaultPostCustomizationLocationId) && FindLocationIndex(defaultPostCustomizationLocationId) >= 0)
            {
                TeleportTo(defaultPostCustomizationLocationId, onScreenBlackAsync, onFinished);
                return;
            }

            for (int i = 0; i < locations.Count; i++)
            {
                if (locations[i] != null && !locations[i].isCustomizationStage)
                {
                    TeleportToIndex(i, onScreenBlackAsync, onFinished);
                    return;
                }
            }
            onFinished?.Invoke();
        }

        public void ReturnToCustomizationStage()
        {
            for (int i = 0; i < locations.Count; i++)
            {
                if (locations[i] != null && locations[i].isCustomizationStage)
                {
                    TeleportToIndex(i);
                    return;
                }
            }
        }

        public void TeleportTo(string locationId) => TeleportTo(locationId, null, null);

        public void TeleportTo(string locationId, Func<Task> onScreenBlackAsync, Action onFinished = null)
        {
            int idx = FindLocationIndex(locationId);
            if (idx < 0)
            {
                Debug.LogWarning($"[ModuleManager] Unknown locationId '{locationId}'.", this);
                onFinished?.Invoke();
                return;
            }
            TeleportToIndex(idx, onScreenBlackAsync, onFinished);
        }

        public void TeleportToNextLocation()
        {
            if (locations.Count == 0) return;
            TeleportToIndex((currentLocationIndex + 1) % locations.Count);
        }

        public void TeleportToPreviousLocation()
        {
            if (locations.Count == 0) return;
            TeleportToIndex(currentLocationIndex <= 0 ? locations.Count - 1 : currentLocationIndex - 1);
        }

        public void TeleportToIndex(int index) => TeleportToIndex(index, null, null);

        public void TeleportToIndex(int index, Func<Task> onScreenBlackAsync, Action onFinished = null)
        {
            if (isTransitioning || index < 0 || index >= locations.Count || locations[index] == null)
            {
                onFinished?.Invoke();
                return;
            }
            StartCoroutine(LocationTransitionRoutine(index, onScreenBlackAsync, onFinished));
        }

        private int FindLocationIndex(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return -1;
            for (int i = 0; i < locations.Count; i++)
                if (locations[i] != null && string.Equals(locations[i].locationId, id.Trim(), StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        private IEnumerator LocationTransitionRoutine(int targetIndex, Func<Task> onScreenBlackAsync, Action onFinished)
        {
            isTransitioning = true;
            LocationWaypoint dest = locations[targetIndex];
            bool leavingCustomization = customizationSession != null && customizationSession.IsCustomizing && !dest.isCustomizationStage;

            EnsureFadeOverlay();
            yield return FadeRoutine(0f, 1f, fadeOutDuration);

            if (onScreenBlackAsync != null)
            {
                Task t = onScreenBlackAsync();
                while (t != null && !t.IsCompleted)
                    yield return null;
            }

            if (leavingCustomization)
            {
                dataCollector?.SubmitFinalCustomization();
                customizationSession?.FinishCustomization();
            }
            else if (dest.isCustomizationStage)
            {
                StopDialogue();
                customizationSession?.EnterCustomizationMode();
            }

            MoveCharacterTo(dest.characterPoint);
            MovePlayerTo(dest.playerRigPoint);
            ApplyWaypointRoomState(dest);

            if (playerLocomotion != null)
            {
                playerLocomotion.SetPlayerMovementDisabled(!dest.allowPlayerMovement);
                if (!dest.isCustomizationStage)
                    playerLocomotion.SetPCCameraMovementDisabled(false);
            }

            currentLocationIndex = targetIndex;

            // If arriving at the start location triggers Module 0 Scene 0, set up its anchors/UI/camera during the same black screen.
            bool startIntroNow = !dest.isCustomizationStage &&
                                 !hasAutoStartedForLocation &&
                                 autoStartFirstModuleOnLocation &&
                                 modules.Count > 0 &&
                                 (string.IsNullOrEmpty(autoStartLocationId) ||
                                  string.Equals(dest.locationId?.Trim(), autoStartLocationId.Trim(), StringComparison.OrdinalIgnoreCase));

            Action afterFadeInIntro = null;
            if (startIntroNow)
            {
                hasAutoStartedForLocation = true;
                OnStoryStarted?.Invoke();
                PrepareSceneBehindBlackScreen(0, 0, moveAnchors: true, out afterFadeInIntro);
            }

            if (blackHoldDuration > 0f)
                yield return new WaitForSeconds(blackHoldDuration);

            yield return FadeRoutine(1f, 0f, fadeInDuration);
            isTransitioning = false;
            onFinished?.Invoke();

            dest.OnArrived?.Invoke();
            OnLocationChanged?.Invoke(dest.locationId);
            afterFadeInIntro?.Invoke();
        }

        private IEnumerator DirectAnchorTransitionRoutine(
            Transform characterAnchor, Transform playerAnchor, bool allowPlayerMovement,
            Action onScreenBlack, Action onFadeInComplete)
        {
            isTransitioning = true;
            EnsureFadeOverlay();
            yield return FadeRoutine(0f, 1f, fadeOutDuration);

            MoveCharacterTo(characterAnchor);
            MovePlayerTo(playerAnchor);

            if (playerLocomotion != null)
                playerLocomotion.SetPlayerMovementDisabled(!allowPlayerMovement);

            onScreenBlack?.Invoke();

            if (blackHoldDuration > 0f)
                yield return new WaitForSeconds(blackHoldDuration);

            yield return FadeRoutine(1f, 0f, fadeInDuration);
            isTransitioning = false;
            onFadeInComplete?.Invoke();
        }

        private static void ApplyWaypointRoomState(LocationWaypoint dest)
        {
            if (dest.deactivateOnArrival != null)
                foreach (GameObject go in dest.deactivateOnArrival) if (go != null) go.SetActive(false);
            if (dest.activateOnArrival != null)
                foreach (GameObject go in dest.activateOnArrival) if (go != null) go.SetActive(true);
        }

        private void MoveCharacterTo(Transform target)
        {
            if (characterRoot == null || target == null) return;
            if (characterRoot.TryGetComponent(out CharacterController cc)) cc.enabled = false;
            characterRoot.SetPositionAndRotation(target.position, target.rotation);
            if (cc != null) cc.enabled = true;
        }

        private void MovePlayerTo(Transform target)
        {
            if (target == null) return;
            Camera mainCam = Camera.main;
            Transform rig = playerRig != null ? playerRig : (mainCam != null ? mainCam.transform : null);
            if (rig == null) return;

            if (rig.TryGetComponent(out CharacterController cc)) cc.enabled = false;

            bool isXRRig = XRSettings.isDeviceActive || (mainCam != null && mainCam.transform != rig && rig.childCount > 0);
            if (isXRRig && mainCam != null && mainCam.transform != rig)
            {
                float yawDelta = Mathf.DeltaAngle(mainCam.transform.eulerAngles.y, target.eulerAngles.y);
                rig.RotateAround(mainCam.transform.position, Vector3.up, yawDelta);

                Vector3 headOffset = mainCam.transform.position - rig.position;
                headOffset.y = 0f;
                rig.position = target.position - headOffset + (cc != null ? Vector3.up * 0.05f : Vector3.zero);
            }
            else
            {
                rig.SetPositionAndRotation(target.position + (cc != null ? Vector3.up * 0.05f : Vector3.zero), target.rotation);
            }

            if (cc != null) cc.enabled = true;
            playerLocomotion?.SyncLookAnglesFromRig();
        }

        private IEnumerator FadeRoutine(float from, float to, float duration)
        {
            if (duration <= 0.001f) { SetFadeAlpha(to); yield break; }
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                SetFadeAlpha(Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration))));
                yield return null;
            }
            SetFadeAlpha(to);
        }

        private void SetFadeAlpha(float alpha)
        {
            if (fadeCanvasGroup == null) return;
            fadeCanvasGroup.alpha = alpha;
            fadeCanvasGroup.blocksRaycasts = alpha > 0.05f;
            if (autoFadeCanvas != null) autoFadeCanvas.enabled = alpha > 0.001f;
        }

        private void EnsureFadeOverlay()
        {
            if (fadeCanvasGroup != null) return;
            Camera mainCam = Camera.main;
            if (mainCam == null) return;

            GameObject fadeObj = HeartlandComponentTracker.CreateGameObjectTracked("Heartland_FadeCanvas", nameof(ModuleManager));
            fadeObj.transform.SetParent(mainCam.transform, false);
            fadeObj.transform.localPosition = new Vector3(0f, 0f, Mathf.Max(mainCam.nearClipPlane + 0.08f, 0.25f));
            fadeObj.transform.localRotation = Quaternion.identity;
            fadeObj.transform.localScale = Vector3.one * 0.01f;

            autoFadeCanvas = fadeObj.AddComponent<Canvas>();
            autoFadeCanvas.renderMode = RenderMode.WorldSpace;
            autoFadeCanvas.worldCamera = mainCam;
            autoFadeCanvas.sortingOrder = 999;
            fadeObj.GetComponent<RectTransform>().sizeDelta = new Vector2(500f, 500f);

            fadeCanvasGroup = fadeObj.AddComponent<CanvasGroup>();
            fadeCanvasGroup.interactable = false;
            fadeCanvasGroup.blocksRaycasts = false;

            GameObject imgObj = new GameObject("BlackPanel", typeof(RectTransform), typeof(Image));
            imgObj.transform.SetParent(fadeObj.transform, false);
            Image img = imgObj.GetComponent<Image>();
            img.color = fadeColor;
            img.raycastTarget = false;

            RectTransform imgRect = imgObj.GetComponent<RectTransform>();
            imgRect.anchorMin = Vector2.zero; imgRect.anchorMax = Vector2.one;
            imgRect.offsetMin = Vector2.zero; imgRect.offsetMax = Vector2.zero;
        }

        // --- CSV Loader ---
        [ContextMenu("Load Story Modules From CSV (Preserves Manual Scene Refs & Audio)")]
        public void LoadModulesFromCSV()
        {
            TextAsset csvAsset = storyCSVOverride != null ? storyCSVOverride : Resources.Load<TextAsset>(storyCSVResourceName);
            if (csvAsset == null || string.IsNullOrWhiteSpace(csvAsset.text))
            {
                if (storyCSVOverride != null || !Application.isPlaying)
                    Debug.LogWarning($"[ModuleManager] CSV not found: '{storyCSVResourceName}' in Resources (and no storyCSVOverride set).", this);
                return;
            }

            var savedModules = new Dictionary<string, StoryModuleConfig>(StringComparer.OrdinalIgnoreCase);
            var savedScenes = new Dictionary<string, (string moduleId, ModuleSceneConfig scene)>(StringComparer.OrdinalIgnoreCase);
            var savedObjects = new Dictionary<string, TaskObjectConfig>(StringComparer.OrdinalIgnoreCase);
            var savedDialogueById = new Dictionary<string, DialogueLine>(StringComparer.OrdinalIgnoreCase);
            var savedDialogueByIndex = new Dictionary<string, DialogueLine>(StringComparer.OrdinalIgnoreCase);

            foreach (StoryModuleConfig m in modules)
            {
                if (m == null || string.IsNullOrEmpty(m.moduleId)) continue;
                savedModules[m.moduleId] = m;
                if (m.scenes == null) continue;
                foreach (ModuleSceneConfig s in m.scenes)
                {
                    if (s == null || string.IsNullOrEmpty(s.sceneId)) continue;
                    savedScenes[$"{m.moduleId}::{s.sceneId}"] = (m.moduleId, s);

                    if (s.dialogueLines != null)
                    {
                        for (int di = 0; di < s.dialogueLines.Count; di++)
                        {
                            var dl = s.dialogueLines[di];
                            savedDialogueByIndex[$"{m.moduleId}::{s.sceneId}::{di}"] = dl;
                            if (!string.IsNullOrEmpty(dl.translationID))
                                savedDialogueById[$"{m.moduleId}::{s.sceneId}::{dl.translationID}"] = dl;
                        }
                    }

                    if (s.taskObjects == null) continue;
                    foreach (TaskObjectConfig o in s.taskObjects)
                    {
                        if (o == null) continue;
                        string key = !string.IsNullOrEmpty(o.itemId) ? o.itemId : o.objectTitle;
                        if (!string.IsNullOrEmpty(key)) savedObjects[$"{m.moduleId}::{s.sceneId}::{key}"] = o;
                    }
                }
            }

            string raw = csvAsset.text.Length > 0 && csvAsset.text[0] == '\uFEFF' ? csvAsset.text.Substring(1) : csvAsset.text;
            string[] rows = Regex.Split(raw, "\r\n|\r|\n");
            if (rows.Length <= 1) return;

            var colIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string[] headers = SplitCSVRow(rows[0]);
            for (int c = 0; c < headers.Length; c++)
            {
                string h = Unescape(headers[c]);
                if (!string.IsNullOrEmpty(h)) colIndex[h] = c;
            }

            string Cell(string[] cols, string name, string fallback = "") =>
                colIndex.TryGetValue(name, out int idx) && idx < cols.Length ? Unescape(cols[idx]) : fallback;

            bool BoolCell(string[] cols, string name, bool def)
            {
                string v = Cell(cols, name).Trim().ToUpperInvariant();
                if (v == "TRUE" || v == "1" || v == "YES") return true;
                if (v == "FALSE" || v == "0" || v == "NO") return false;
                return def;
            }

            float FloatCell(string[] cols, string name, float def) =>
                float.TryParse(Cell(cols, name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : def;

            static void CopyPreservedAudioAndVariants(DialogueLine prev, ref DialogueLine target)
            {
                if (prev.bakedLipSync != null) target.bakedLipSync = prev.bakedLipSync;
                if (prev.voiceClip != null) target.voiceClip = prev.voiceClip;
                if (prev.localizedVariants != null && prev.localizedVariants.Count > 0) target.localizedVariants = prev.localizedVariants;
            }

            var parsedModules = new List<StoryModuleConfig>();
            var moduleMap = new Dictionary<string, StoryModuleConfig>(StringComparer.OrdinalIgnoreCase);
            var sceneMap = new Dictionary<string, (string moduleId, ModuleSceneConfig scene)>(StringComparer.OrdinalIgnoreCase);
            StoryModuleConfig lastMod = null;
            ModuleSceneConfig lastScene = null;
            string lastSceneModId = "";

            for (int r = 1; r < rows.Length; r++)
            {
                if (string.IsNullOrWhiteSpace(rows[r])) continue;
                string[] cols = SplitCSVRow(rows[r]);
                string rowType = Cell(cols, "rowType").Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(rowType)) continue;

                string modId = Cell(cols, "moduleId", lastMod != null ? lastMod.moduleId : "");
                string scId = Cell(cols, "sceneId", lastScene != null ? lastScene.sceneId : "");

                if (rowType == "MODULE")
                {
                    if (string.IsNullOrEmpty(modId)) continue;
                    var mod = new StoryModuleConfig
                    {
                        moduleId = modId,
                        displayName = Cell(cols, "title", modId),
                        stageLocationId = Cell(cols, "stageLocationId", "")
                    };
                    if (savedModules.TryGetValue(modId, out StoryModuleConfig prevM))
                    {
                        mod.defaultCharacterAnchor = prevM.defaultCharacterAnchor;
                        mod.defaultPlayerAnchor = prevM.defaultPlayerAnchor;
                        mod.OnModuleStarted = prevM.OnModuleStarted;
                        mod.OnModuleCompleted = prevM.OnModuleCompleted;
                    }
                    moduleMap[modId] = mod;
                    parsedModules.Add(mod);
                    lastMod = mod;
                    lastScene = null;
                }
                else if (rowType == "SCENE")
                {
                    if (string.IsNullOrEmpty(modId) || !moduleMap.TryGetValue(modId, out StoryModuleConfig ownerMod)) continue;
                    if (string.IsNullOrEmpty(scId)) continue;

                    Enum.TryParse(Cell(cols, "stepType", "DialogueThenTask"), true, out SceneStepType step);
                    Enum.TryParse(Cell(cols, "completionMode", "SelectCorrectObject"), true, out TaskCompletionMode mode);

                    var sc = new ModuleSceneConfig
                    {
                        sceneId = scId,
                        displayName = Cell(cols, "title", scId),
                        stepType = step,
                        completionMode = mode,
                        waitForDialogueBeforeActivity = BoolCell(cols, "waitForDialogue", true),
                        lockPCCamera = BoolCell(cols, "lockPCCamera", true),
                        allowPlayerMovement = BoolCell(cols, "allowMove", false),
                        showVRLookPrompt = BoolCell(cols, "showVRLookPrompt", true),
                        fadeTeleportOnEnter = BoolCell(cols, "fadeTeleport", true)
                    };

                    if (savedScenes.TryGetValue($"{modId}::{scId}", out var prevEntry))
                    {
                        ModuleSceneConfig prevS = prevEntry.scene;
                        sc.characterAnchor = prevS.characterAnchor;
                        sc.playerAnchor = prevS.playerAnchor;
                        sc.pcFixedCameraPose = prevS.pcFixedCameraPose;
                        sc.taskLookTarget = prevS.taskLookTarget;
                        sc.quizController = prevS.quizController;
                        sc.quizRoot = prevS.quizRoot;
                        sc.extraObjectsToEnable = prevS.extraObjectsToEnable;
                        sc.continueOrStartButton = prevS.continueOrStartButton;
                        sc.continueOrStartButtonRoot = prevS.continueOrStartButtonRoot;
                        sc.OnSceneStarted = prevS.OnSceneStarted;
                        sc.OnActivityUnlocked = prevS.OnActivityUnlocked;
                        sc.OnSceneCompleted = prevS.OnSceneCompleted;
                    }

                    ownerMod.scenes.Add(sc);
                    sceneMap[$"{modId}::{scId}"] = (modId, sc);
                    lastScene = sc;
                    lastSceneModId = modId;
                }
                else if (rowType == "DIALOGUE" || rowType == "COMPLETE_DIALOGUE")
                {
                    ModuleSceneConfig targetSc = lastScene;
                    string targetModId = lastSceneModId;
                    if (!string.IsNullOrEmpty(modId) && !string.IsNullOrEmpty(scId) && sceneMap.TryGetValue($"{modId}::{scId}", out var found))
                    {
                        targetSc = found.scene;
                        targetModId = found.moduleId;
                    }
                    if (targetSc == null) continue;

                    var line = new DialogueLine
                    {
                        translationID = Cell(cols, "translationId", ""),
                        text = Cell(cols, "dialogueText", ""),
                        duration = FloatCell(cols, "duration", defaultDialogueDuration),
                        animatorExpression = Mathf.Clamp(FloatCell(cols, "expression", defaultNoBakedDataExpression), 0f, maxAnimatorExpression)
                    };

                    if (rowType == "COMPLETE_DIALOGUE")
                    {
                        if (savedScenes.TryGetValue($"{targetModId}::{targetSc.sceneId}", out var prevScEntry))
                            CopyPreservedAudioAndVariants(prevScEntry.scene.completionDialogue, ref line);
                        targetSc.completionDialogue = line;
                    }
                    else
                    {
                        int lineIndex = targetSc.dialogueLines.Count;
                        if (!string.IsNullOrEmpty(line.translationID) &&
                            savedDialogueById.TryGetValue($"{targetModId}::{targetSc.sceneId}::{line.translationID}", out var prevById))
                        {
                            CopyPreservedAudioAndVariants(prevById, ref line);
                        }
                        else if (savedDialogueByIndex.TryGetValue($"{targetModId}::{targetSc.sceneId}::{lineIndex}", out var prevByIdx))
                        {
                            CopyPreservedAudioAndVariants(prevByIdx, ref line);
                        }
                        targetSc.dialogueLines.Add(line);
                    }
                }
                else if (rowType == "OBJECT")
                {
                    ModuleSceneConfig targetSc = lastScene;
                    string targetModId = lastSceneModId;
                    if (!string.IsNullOrEmpty(modId) && !string.IsNullOrEmpty(scId) && sceneMap.TryGetValue($"{modId}::{scId}", out var found))
                    {
                        targetSc = found.scene;
                        targetModId = found.moduleId;
                    }
                    if (targetSc == null) continue;

                    string itId = Cell(cols, "itemId", "");
                    string objTitle = Cell(cols, "title", itId);
                    var feedback = new DialogueLine
                    {
                        translationID = Cell(cols, "translationId", ""),
                        text = Cell(cols, "dialogueText", ""),
                        duration = FloatCell(cols, "duration", defaultDialogueDuration),
                        animatorExpression = Mathf.Clamp(FloatCell(cols, "expression", defaultNoBakedDataExpression), 0f, maxAnimatorExpression)
                    };

                    var obj = new TaskObjectConfig
                    {
                        itemId = !string.IsNullOrEmpty(itId) ? itId : objTitle,
                        objectTitle = !string.IsNullOrEmpty(objTitle) ? objTitle : itId,
                        isCorrectChoice = BoolCell(cols, "isCorrectChoice", false),
                        enableInspectionRotation = BoolCell(cols, "enableRotation", false),
                        showFloatingLabel = BoolCell(cols, "showFloatingLabel", true),
                        feedbackDialogue = feedback
                    };

                    if (savedObjects.TryGetValue($"{targetModId}::{targetSc.sceneId}::{obj.itemId}", out TaskObjectConfig prevO))
                    {
                        obj.targetObject = prevO.targetObject;
                        obj.labelOffset = prevO.labelOffset;
                        obj.customLabelCanvas = prevO.customLabelCanvas;
                        obj.customLabelText = prevO.customLabelText;
                        obj.customPCRotationPanel = prevO.customPCRotationPanel;
                        CopyPreservedAudioAndVariants(prevO.feedbackDialogue, ref feedback);
                        obj.feedbackDialogue = feedback;
                    }

                    targetSc.taskObjects.Add(obj);
                }
            }

            if (parsedModules.Count > 0)
            {
                modules = parsedModules;
#if UNITY_EDITOR
                if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(this);
#endif
            }
        }

        private static string[] SplitCSVRow(string row) =>
            Regex.Split(row, ",(?=(?:[^\"]*\"[^\"]*\")*(?![^\"]*\"))");

        private static string Unescape(string raw) =>
            string.IsNullOrEmpty(raw) ? string.Empty : raw.Trim().Trim('"').Replace("\"\"", "\"").Replace("\\n", "\n");

        // --- Module / Scene Flow ---
        public void StartStory() => StartTaskSeries();

        public void StartTaskSeries()
        {
            if (modules.Count == 0)
            {
                Debug.LogWarning("[ModuleManager] No Modules configured.", this);
                return;
            }
            OnStoryStarted?.Invoke();
            StartModule(0);
        }

        public void StartModule(string moduleId)
        {
            int idx = modules.FindIndex(m => m != null && string.Equals(m.moduleId, moduleId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                Debug.LogWarning($"[ModuleManager] Unknown moduleId '{moduleId}'.", this);
                return;
            }
            StartModule(idx);
        }

        public void StartModule(int moduleIndex)
        {
            if (moduleIndex < 0 || moduleIndex >= modules.Count || modules[moduleIndex] == null) return;
            StoryModuleConfig mod = modules[moduleIndex];
            if (mod.scenes == null || mod.scenes.Count == 0)
            {
                Debug.LogWarning($"[ModuleManager] Module '{mod.moduleId}' has no scenes.", this);
                return;
            }
            GoToScene(moduleIndex, 0);
        }

        public void Advance() => AdvanceModuleFlow();
        public void AdvanceToNextTask() => AdvanceModuleFlow();

        public void AdvanceModuleFlow()
        {
            if (CurrentModule == null) { StartStory(); return; }

            int nextScene = currentSceneIndex + 1;
            if (nextScene < CurrentModule.scenes.Count)
            {
                GoToScene(currentModuleIndex, nextScene);
                return;
            }

            CurrentModule.OnModuleCompleted?.Invoke();
            int nextModule = currentModuleIndex + 1;
            if (nextModule < modules.Count)
            {
                StartModule(nextModule);
                return;
            }

            CompleteStory();
        }

        public void GoToScene(int moduleIndex, int sceneIndex)
        {
            if (moduleIndex < 0 || moduleIndex >= modules.Count || modules[moduleIndex] == null) return;
            StoryModuleConfig nextMod = modules[moduleIndex];
            if (nextMod.scenes == null || sceneIndex < 0 || sceneIndex >= nextMod.scenes.Count || nextMod.scenes[sceneIndex] == null) return;

            ModuleSceneConfig nextScene = nextMod.scenes[sceneIndex];
            Transform charAnchor = nextScene.characterAnchor != null ? nextScene.characterAnchor : nextMod.defaultCharacterAnchor;
            Transform plyAnchor = nextScene.playerAnchor != null ? nextScene.playerAnchor : nextMod.defaultPlayerAnchor;

            PrepareSceneBehindBlackScreen(moduleIndex, sceneIndex, moveAnchors: false, out Action afterFadeIn, out Action applyBlack);

            if (nextScene.fadeTeleportOnEnter && (charAnchor != null || plyAnchor != null))
            {
                StartCoroutine(DirectAnchorTransitionRoutine(charAnchor, plyAnchor, nextScene.allowPlayerMovement, applyBlack, afterFadeIn));
            }
            else
            {
                applyBlack();
                afterFadeIn();
            }
        }

        private void PrepareSceneBehindBlackScreen(int moduleIndex, int sceneIndex, bool moveAnchors, out Action afterFadeIn) =>
            PrepareSceneBehindBlackScreen(moduleIndex, sceneIndex, moveAnchors, out afterFadeIn, out _);

        private void PrepareSceneBehindBlackScreen(int moduleIndex, int sceneIndex, bool moveAnchors, out Action afterFadeIn, out Action applyDuringBlackScreen)
        {
            StoryModuleConfig prevMod = CurrentModule;
            ModuleSceneConfig prevScene = CurrentScene;
            StoryModuleConfig nextMod = modules[moduleIndex];
            ModuleSceneConfig nextScene = nextMod.scenes[sceneIndex];
            bool enteringNewModule = prevMod != nextMod;

            InitializeSceneTaskObjects(nextScene);
            UnsubscribeActiveQuiz();
            SetVRLookTarget(null, false);
            StopDialogue();
            ResetCurrentTaskTracking();

            Transform charAnchor = nextScene.characterAnchor != null ? nextScene.characterAnchor : nextMod.defaultCharacterAnchor;
            Transform plyAnchor = nextScene.playerAnchor != null ? nextScene.playerAnchor : nextMod.defaultPlayerAnchor;

            applyDuringBlackScreen = () =>
            {
                if (prevScene != null)
                {
                    prevScene.OnSceneCompleted?.Invoke();
                    SetSceneVisualsEnabled(prevScene, false, includeQuiz: true, includeButton: true);
                }

                currentModuleIndex = moduleIndex;
                currentSceneIndex = sceneIndex;
                currentSceneCompleted = false;

                if (moveAnchors)
                {
                    MoveCharacterTo(charAnchor);
                    MovePlayerTo(plyAnchor);
                    if (playerLocomotion != null)
                        playerLocomotion.SetPlayerMovementDisabled(!nextScene.allowPlayerMovement);
                }

                bool unlockNow = !nextScene.waitForDialogueBeforeActivity || nextScene.dialogueLines == null || nextScene.dialogueLines.Count == 0;
                bool showTaskPropsNow = nextScene.stepType == SceneStepType.DialogueThenTask && (unlockNow || showTaskObjectsBeforeDialogue);
                SetSceneExtraObjects(nextScene, true);
                SetSceneActionButtonVisible(nextScene, false);
                SetSceneQuizEnabled(nextScene, nextScene.stepType == SceneStepType.DialogueThenQuiz && unlockNow);
                SetSceneTaskObjectsEnabled(nextScene, showTaskPropsNow, interactable: unlockNow);

                if (playerLocomotion != null)
                {
                    if (!XRSettings.isDeviceActive && nextScene.lockPCCamera)
                        playerLocomotion.SetPCCameraFixedLook(nextScene.pcFixedCameraPose, nextScene.taskLookTarget, lockLookAndMove: true);
                    else
                        playerLocomotion.ClearPCCameraFixedLook(restoreCameraLocalPose: true, unlockLook: !nextScene.lockPCCamera);
                }
            };

            if (moveAnchors) applyDuringBlackScreen();

            afterFadeIn = () =>
            {
                if (enteringNewModule) nextMod.OnModuleStarted?.Invoke();
                nextScene.OnSceneStarted?.Invoke();

                bool hasDialogue = nextScene.dialogueLines != null && nextScene.dialogueLines.Count > 0;
                if (hasDialogue)
                {
                    if (!nextScene.waitForDialogueBeforeActivity)
                        UnlockSceneActivity(nextScene);

                    PlayDialogueSequence(nextScene.dialogueLines, () =>
                    {
                        if (CurrentScene == nextScene && nextScene.waitForDialogueBeforeActivity)
                            UnlockSceneActivity(nextScene);
                    });
                }
                else
                {
                    UnlockSceneActivity(nextScene);
                }
            };
        }

        private void UnlockSceneActivity(ModuleSceneConfig scene)
        {
            if (scene == null || CurrentScene != scene) return;
            scene.OnActivityUnlocked?.Invoke();

            switch (scene.stepType)
            {
                case SceneStepType.DialogueThenButton:
                    CompleteCurrentScene();
                    break;

                case SceneStepType.DialogueThenTask:
                    currentTaskStartTime = Time.unscaledTime;
                    SetSceneTaskObjectsEnabled(scene, true, interactable: true);
                    Transform lookTarget = ResolveSceneLookTarget(scene);
                    SetVRLookTarget(lookTarget, scene.showVRLookPrompt && lookTarget != null);
                    break;

                case SceneStepType.DialogueThenQuiz:
                    SetSceneQuizEnabled(scene, true);
                    if (scene.quizController != null)
                    {
                        subscribedQuiz = scene.quizController;
                        subscribedQuiz.QuizCompleted += HandleActiveQuizCompleted;
                        subscribedQuiz.ResetAndStartQuiz();
                    }
                    else
                    {
                        CompleteCurrentScene();
                    }
                    break;
            }
        }

        private void HandleActiveQuizCompleted()
        {
            UnsubscribeActiveQuiz();
            CompleteCurrentScene();
        }

        private void UnsubscribeActiveQuiz()
        {
            if (subscribedQuiz != null)
            {
                subscribedQuiz.QuizCompleted -= HandleActiveQuizCompleted;
                subscribedQuiz = null;
            }
        }

        public void CompleteCurrentTask() => CompleteCurrentScene();

        public void CompleteCurrentScene() => CompleteCurrentSceneInternal(CurrentScene, playCompletionDialogue: true);

        private void CompleteCurrentSceneInternal(ModuleSceneConfig sc, bool playCompletionDialogue)
        {
            if (sc == null || currentSceneCompleted) return;
            currentSceneCompleted = true;

            SetVRLookTarget(null, false);
            SetSceneActionButtonVisible(sc, true);

            if (playCompletionDialogue && HasDialogueContent(sc.completionDialogue))
                PlayDialogueLine(sc.completionDialogue);

            sc.OnSceneCompleted?.Invoke();
        }

        public void CompleteStory()
        {
            pendingCompletionScene = null;
            UnsubscribeActiveQuiz();
            SetVRLookTarget(null, false);
            StopDialogue();

            if (CurrentScene != null)
                SetSceneVisualsEnabled(CurrentScene, false, includeQuiz: true, includeButton: true);

            currentModuleIndex = -1;
            currentSceneIndex = -1;
            currentSceneCompleted = false;

            if (playerLocomotion != null)
            {
                if (clearPCCameraLockWhenStoryEnds)
                    playerLocomotion.ClearPCCameraFixedLook(restoreCameraLocalPose: true, unlockLook: true);
                if (allowFreeMovementAfterStoryEnds)
                    playerLocomotion.SetPlayerMovementDisabled(false);
            }

            OnStoryCompleted?.Invoke();
        }

        // --- VR Gaze Prompt (Absorbs VRLookAtTaskPrompt) ---
        public void SetVRLookTarget(Transform target, bool enableMonitoring)
        {
            vrTargetTransform = target;
            vrMonitoringActive = enableMonitoring && target != null;
            vrLookAwayTimer = 0f;
            vrCooldownTimer = 0f;
            HideVRPrompt();
        }

        private void UpdateVRLookPrompt()
        {
            if (!vrMonitoringActive || vrTargetTransform == null) { if (vrPromptShowing) HideVRPrompt(); return; }
            bool platformAllowed = XRSettings.isDeviceActive ? vrPromptActiveInVR : vrPromptAllowDesktopTest;
            if (!platformAllowed) { if (vrPromptShowing) HideVRPrompt(); return; }

            Camera cam = Camera.main;
            if (cam == null) return;

            if (vrCooldownTimer > 0f) vrCooldownTimer -= Time.unscaledDeltaTime;

            Vector3 toTarget = vrTargetTransform.position - cam.transform.position;
            if (toTarget.sqrMagnitude < 0.001f) return;

            bool isLooking = Vector3.Angle(cam.transform.forward, toTarget.normalized) <= vrLookAwayAngleThreshold;
            if (isLooking)
            {
                vrLookAwayTimer = 0f;
                if (vrPromptShowing) HideVRPrompt();
                return;
            }

            if (vrPromptShowing)
            {
                if (vrPromptText != null) vrPromptText.text = BuildVRDirectionMessage(cam.transform, toTarget.normalized);
                vrPromptVisibleTimer -= Time.unscaledDeltaTime;
                if (vrPromptVisibleTimer <= 0f)
                {
                    HideVRPrompt();
                    vrCooldownTimer = vrPromptRepeatCooldown;
                    vrLookAwayTimer = 0f;
                }
                return;
            }

            if (vrCooldownTimer > 0f) return;
            vrLookAwayTimer += Time.unscaledDeltaTime;
            if (vrLookAwayTimer >= vrLookAwayGraceSeconds)
                ShowVRPrompt(BuildVRDirectionMessage(cam.transform, toTarget.normalized));
        }

        private static string BuildVRDirectionMessage(Transform camTransform, Vector3 worldDirNorm)
        {
            Vector3 localDir = camTransform.InverseTransformDirection(worldDirNorm);
            if (localDir.z < -0.35f) return "Turn around toward the task";
            if (Mathf.Abs(localDir.y) >= Mathf.Abs(localDir.x))
                return localDir.y >= 0f ? "Look up toward the task" : "Look down toward the task";
            return localDir.x >= 0f ? "Look to your right toward the task" : "Look to your left toward the task";
        }

        private void ShowVRPrompt(string message)
        {
            EnsureFallbackVRPromptUI(Camera.main);
            if (vrPromptText != null) vrPromptText.text = message;
            if (vrPromptPanel != null) vrPromptPanel.SetActive(true);
            else if (vrPromptCanvas != null) vrPromptCanvas.gameObject.SetActive(true);
            vrPromptShowing = true;
            vrPromptVisibleTimer = vrPromptDisplaySeconds;
            AccessibleObject.Speak(message);
        }

        public void HideVRPrompt()
        {
            vrPromptShowing = false;
            if (vrPromptPanel != null) vrPromptPanel.SetActive(false);
            else if (vrPromptCanvas != null && vrPromptCanvas.name == "VRTaskLookPrompt_Canvas")
                vrPromptCanvas.gameObject.SetActive(false);
        }

        private void EnsureFallbackVRPromptUI(Camera cam)
        {
            if (vrPromptText != null && (vrPromptPanel != null || vrPromptCanvas != null)) return;

            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);
            GameObject canvasObj = HeartlandComponentTracker.CreateGameObjectTracked(
                "VRTaskLookPrompt_Canvas", nameof(ModuleManager),
                typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));

            if (cam != null)
            {
                canvasObj.transform.SetParent(cam.transform, false);
                canvasObj.transform.localPosition = new Vector3(0f, 0.14f, Mathf.Max(0.75f, vrAutoPromptDistance));
                canvasObj.transform.localRotation = Quaternion.identity;
            }

            vrPromptCanvas = canvasObj.GetComponent<Canvas>();
            vrPromptCanvas.renderMode = RenderMode.WorldSpace;
            vrPromptCanvas.worldCamera = cam;
            vrPromptCanvas.sortingOrder = 150;
            canvasObj.GetComponent<RectTransform>().sizeDelta = new Vector2(460f, 96f);
            canvasObj.GetComponent<RectTransform>().localScale = Vector3.one * 0.0012f;

            vrPromptPanel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            vrPromptPanel.transform.SetParent(canvasObj.transform, false);
            RectTransform pr = vrPromptPanel.GetComponent<RectTransform>();
            pr.anchorMin = Vector2.zero; pr.anchorMax = Vector2.one; pr.offsetMin = Vector2.zero; pr.offsetMax = Vector2.zero;
            Color bg = theme.GetSubtitleBackground();
            vrPromptPanel.GetComponent<Image>().color = bg;

            GameObject txtObj = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtObj.transform.SetParent(vrPromptPanel.transform, false);
            RectTransform tr = txtObj.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one; tr.offsetMin = new Vector2(14f, 8f); tr.offsetMax = new Vector2(-14f, -8f);

            TextMeshProUGUI tmp = txtObj.GetComponent<TextMeshProUGUI>();
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            theme.ApplyTextStyle(tmp, 22f, theme.headingFontStyle, bg, theme.subtitleTextColor, configureAutoSizing: true, autoSizeMin: 14f);
            vrPromptText = tmp;
        }

        // --- Integrated Speech, uLipSync & Subtitles ---
        public void PlayDialogueLine(DialogueLine line)
        {
            StopSequenceCoroutine(invokeComplete: false);
            uLipSyncBridge?.Stop();
            isDialogueActive = true;
            ShowActiveSubtitleRoot(true);
            string lang = TranslationManager.Instance != null ? TranslationManager.Instance.currentLanguage : "en";
            PlayResolvedLine(line, lang);
        }

        public void PlayDialogueSequence(IReadOnlyList<DialogueLine> sequence, Action onSequenceComplete = null)
        {
            StopSequenceCoroutine(invokeComplete: false);
            if (sequence == null || sequence.Count == 0)
            {
                onSequenceComplete?.Invoke();
                return;
            }

            activeSequence = sequence;
            activeLineIndex = 0;
            skipCurrentLineRequested = false;
            isDialogueActive = true;
            activeSequenceOnComplete = onSequenceComplete;
            OnConversationStarted?.Invoke();
            sequenceCoroutine = StartCoroutine(PlaySequenceRoutine(sequence, onSequenceComplete));
        }

        public void SkipCurrentLine()
        {
            if (sequenceCoroutine != null)
            {
                skipCurrentLineRequested = true;
                uLipSyncBridge?.Stop();
                return;
            }

            if (isDialogueActive || IsTalking)
                SkipActiveDialogue();
        }

        public void SkipActiveDialogue()
        {
            Action pending = activeSequenceOnComplete;
            activeSequenceOnComplete = null;
            StopDialogue();
            pending?.Invoke();
        }

        public void StopDialogue()
        {
            StopSequenceCoroutine(invokeComplete: false);
            skipCurrentLineRequested = false;
            isDialogueActive = false;
            activeSequence = null;
            activeLineIndex = -1;
            uLipSyncBridge?.Stop();
            SetCharacterAnimatorExpression(defaultNoBakedDataExpression);
            if (subtitlePanel != null) subtitlePanel.SetActive(false);
            if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(false);
            OnConversationEnded?.Invoke();
        }

        private IEnumerator PlaySequenceRoutine(IReadOnlyList<DialogueLine> sequence, Action onSequenceComplete)
        {
            string lang = TranslationManager.Instance != null ? TranslationManager.Instance.currentLanguage : "en";

            for (int i = 0; i < sequence.Count; i++)
            {
                activeLineIndex = i;
                skipCurrentLineRequested = false;
                PlayResolvedLine(sequence[i], lang);

                float fallbackDuration = Mathf.Max(0.4f, lastPlayedEstimatedDuration);
                float elapsed = 0f;

                yield return null;
                elapsed += Time.unscaledDeltaTime;

                if (!skipCurrentLineRequested)
                {
                    if (uLipSyncBridge != null && uLipSyncBridge.IsTalking)
                    {
                        while (!skipCurrentLineRequested && uLipSyncBridge != null && uLipSyncBridge.IsTalking)
                            yield return null;
                    }
                    else
                    {
                        while (!skipCurrentLineRequested && elapsed < fallbackDuration)
                        {
                            elapsed += Time.unscaledDeltaTime;
                            yield return null;
                        }
                    }
                }

                if (skipCurrentLineRequested)
                {
                    skipCurrentLineRequested = false;
                    uLipSyncBridge?.Stop();
                    continue;
                }

                if (i < sequence.Count - 1 && pauseBetweenLinesSeconds > 0f)
                {
                    float pauseElapsed = 0f;
                    while (!skipCurrentLineRequested && pauseElapsed < pauseBetweenLinesSeconds)
                    {
                        pauseElapsed += Time.unscaledDeltaTime;
                        yield return null;
                    }
                    skipCurrentLineRequested = false;
                }
            }

            sequenceCoroutine = null;
            activeSequenceOnComplete = null;
            StopDialogue();
            onSequenceComplete?.Invoke();
        }

        private void StopSequenceCoroutine(bool invokeComplete)
        {
            if (sequenceCoroutine != null)
            {
                StopCoroutine(sequenceCoroutine);
                sequenceCoroutine = null;
            }

            Action pending = activeSequenceOnComplete;
            activeSequenceOnComplete = null;
            if (invokeComplete) pending?.Invoke();
        }

        private void OnLanguageChanged(string newLang)
        {
            if (!isDialogueActive || activeSequence == null || activeLineIndex < 0 || activeLineIndex >= activeSequence.Count) return;
            uLipSyncBridge?.Stop();
            PlayResolvedLine(activeSequence[activeLineIndex], newLang);
        }

        private void PlayResolvedLine(DialogueLine line, string lang)
        {
            ResolveLocalizedLine(line, lang, autoResolveAudioAndTextByID, out string text, out BakedData baked, out AudioClip clip);

            if (clip != null)
                lastPlayedEstimatedDuration = Mathf.Max(0.4f, clip.length);
            else if (baked != null && baked.duration > 0f)
                lastPlayedEstimatedDuration = baked.duration;
            else if (line.duration > 0f)
                lastPlayedEstimatedDuration = line.duration;
            else
                lastPlayedEstimatedDuration = Mathf.Max(0.5f, defaultDialogueDuration);

            bool hasBakedData = baked != null;
            float effectiveExpression = (forceIdleSmileWhenNoBakedData && !hasBakedData)
                ? defaultNoBakedDataExpression
                : (line.animatorExpression >= 0f ? line.animatorExpression : defaultNoBakedDataExpression);
            effectiveExpression = Mathf.Clamp(effectiveExpression, 0f, maxAnimatorExpression);

            PrepareSubtitleAndExpression(text, effectiveExpression);
            if (baked != null) uLipSyncBridge?.Play(baked);
            else if (clip != null) uLipSyncBridge?.PlayClipFallback(clip);
            OnLineDisplayed?.Invoke(text);
        }

        private static void ResolveLocalizedLine(
            DialogueLine line, string lang, bool resolveById,
            out string resolvedText, out BakedData resolvedBaked, out AudioClip resolvedClip)
        {
            resolvedText = line.text;
            resolvedBaked = line.bakedLipSync;
            resolvedClip = line.voiceClip;

            bool matchedVariant = false;
            if (line.localizedVariants != null && !string.IsNullOrEmpty(lang))
            {
                for (int i = 0; i < line.localizedVariants.Count; i++)
                {
                    var v = line.localizedVariants[i];
                    if (string.Equals(v.languageCode?.Trim(), lang.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        matchedVariant = true;
                        if (!string.IsNullOrEmpty(v.text)) resolvedText = v.text;
                        if (v.bakedLipSync != null) resolvedBaked = v.bakedLipSync;
                        if (v.voiceClip != null) resolvedClip = v.voiceClip;
                        break;
                    }
                }
            }

            if (resolveById && !string.IsNullOrEmpty(line.translationID))
            {
                string id = line.translationID.Trim();
                if (TranslationManager.Instance != null && TranslationManager.Instance.TryGetText(id, out string csvText))
                    resolvedText = csvText;

                if (!matchedVariant || (resolvedBaked == null && resolvedClip == null))
                {
                    BakedData bakedById = Resources.Load<BakedData>($"BakedData/{id}_{lang}")
                        ?? Resources.Load<BakedData>($"BakedData/{id}")
                        ?? Resources.Load<BakedData>($"{id}_{lang}")
                        ?? Resources.Load<BakedData>(id);
                    if (bakedById != null)
                        resolvedBaked = bakedById;
                    else if (TranslationManager.Instance != null)
                    {
                        AudioClip csvClip = TranslationManager.Instance.GetLocalizedAudioClip(id, lang);
                        if (csvClip != null) resolvedClip = csvClip;
                    }
                }
            }
        }

        private void PrepareSubtitleAndExpression(string text, float expressionValue)
        {
            bool usePCScreenSpace = Application.isPlaying && useScreenSpaceSubtitlesOnPC && !XRSettings.isDeviceActive;
            if (usePCScreenSpace)
                EnsurePCScreenSpaceSubtitleCanvas();
            else
            {
                EnsureWorldSubtitleCanvasIfNeeded();
                ResolveSubtitleOrbitTransform();
            }

            bool hasText = !string.IsNullOrEmpty(text);

            if (usePCScreenSpace)
            {
                if (subtitlePanel != null) subtitlePanel.SetActive(false);
                if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(hasText);
                if (pcScreenSpaceSubtitleText != null) pcScreenSpaceSubtitleText.text = text;
            }
            else
            {
                if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(false);
                if (subtitlePanel != null)
                {
                    bool wasInactive = !subtitlePanel.activeSelf;
                    subtitlePanel.SetActive(hasText);
                    if (hasText && wasInactive && rotateSubtitleAroundCharacter)
                        UpdateSubtitleOrbitAroundCharacter(instant: true);
                }
                if (subtitleText != null) subtitleText.text = text;
            }

            if (announceSubtitlesToScreenReader && hasText) AccessibleObject.Speak(text);

            SetCharacterAnimatorExpression(expressionValue);
        }

        private void SetCharacterAnimatorExpression(float expressionValue)
        {
            if (outfitSystem != null && outfitSystem.animator != null && expressionValue >= 0f)
            {
                float clamped = Mathf.Clamp(expressionValue, 0f, maxAnimatorExpression);
                foreach (var p in outfitSystem.animator.parameters)
                {
                    if (p.name == "Expression") { outfitSystem.animator.SetFloat("Expression", clamped); break; }
                }
            }
        }

        private void ShowActiveSubtitleRoot(bool visible)
        {
            if (Application.isPlaying && useScreenSpaceSubtitlesOnPC && !XRSettings.isDeviceActive)
            {
                EnsurePCScreenSpaceSubtitleCanvas();
                if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(visible);
                if (subtitlePanel != null) subtitlePanel.SetActive(false);
            }
            else
            {
                if (subtitlePanel != null) subtitlePanel.SetActive(visible);
                if (pcScreenSpaceSubtitlePanel != null) pcScreenSpaceSubtitlePanel.SetActive(false);
            }
        }

        private void EnsurePCScreenSpaceSubtitleCanvas()
        {
            if (pcScreenSpaceSubtitlePanel != null && pcScreenSpaceSubtitleText != null) return;

            GameObject canvasObj = HeartlandComponentTracker.CreateGameObjectTracked(
                "HeartlandPCSubtitle_Canvas", nameof(ModuleManager),
                typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            Canvas c = canvasObj.GetComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 120;

            CanvasScaler scaler = canvasObj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            GameObject panelObj = new GameObject("PCSubtitlePanel", typeof(RectTransform), typeof(Image));
            panelObj.transform.SetParent(canvasObj.transform, false);
            RectTransform pr = panelObj.GetComponent<RectTransform>();
            pr.anchorMin = new Vector2(0.18f, 0.04f);
            pr.anchorMax = new Vector2(0.82f, 0.16f);
            pr.offsetMin = Vector2.zero; pr.offsetMax = Vector2.zero;
            panelObj.GetComponent<Image>().raycastTarget = false;

            GameObject textObj = new GameObject("PCSubtitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
            textObj.transform.SetParent(panelObj.transform, false);
            RectTransform tr = textObj.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(24f, 12f); tr.offsetMax = new Vector2(-24f, -12f);

            TextMeshProUGUI tmp = textObj.GetComponent<TextMeshProUGUI>();
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableAutoSizing = true;
            tmp.raycastTarget = false;

            pcScreenSpaceSubtitlePanel = panelObj;
            pcScreenSpaceSubtitleText = tmp;
            ApplyTheme(UIThemeSettings.Resolve(uiTheme));
        }

        private void EnsureWorldSubtitleCanvasIfNeeded()
        {
            if (!autoCreateSubtitleCanvasIfEmpty || (subtitlePanel != null && subtitleText != null)) return;

            GameObject canvasObj = HeartlandComponentTracker.CreateGameObjectTracked(
                "HeartlandSubtitle_Canvas", nameof(ModuleManager),
                typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            Canvas subCanvas = canvasObj.GetComponent<Canvas>();
            subCanvas.renderMode = RenderMode.WorldSpace;
            subCanvas.worldCamera = Camera.main;

            RectTransform canvasRect = canvasObj.GetComponent<RectTransform>();
            canvasRect.sizeDelta = subtitleCanvasSize;
            canvasRect.localScale = Vector3.one * subtitleCanvasWorldScale;

            GameObject panelObj = new GameObject("SubtitlePanel", typeof(RectTransform), typeof(Image));
            panelObj.transform.SetParent(canvasObj.transform, false);
            RectTransform pr = panelObj.GetComponent<RectTransform>();
            pr.anchorMin = Vector2.zero; pr.anchorMax = Vector2.one;
            pr.offsetMin = Vector2.zero; pr.offsetMax = Vector2.zero;
            panelObj.GetComponent<Image>().raycastTarget = false;

            GameObject textObj = new GameObject("SubtitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
            textObj.transform.SetParent(panelObj.transform, false);
            RectTransform tr = textObj.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(20f, 14f); tr.offsetMax = new Vector2(-20f, -14f);

            TextMeshProUGUI tmp = textObj.GetComponent<TextMeshProUGUI>();
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableAutoSizing = true;
            tmp.raycastTarget = false;

            subtitlePanel = panelObj;
            subtitleText = tmp;
            subtitleOrbitTransform = canvasObj.transform;
            subtitleOrbitTracked = true;
            ApplyTheme(UIThemeSettings.Resolve(uiTheme));
        }

        public void ApplyTheme(UIThemeSettings overrideSettings)
        {
            if (overrideSettings != null) uiTheme = overrideSettings;
            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);
            if (theme == null) return;

            Color subBg = theme.GetSubtitleBackground();
            if (subtitlePanel != null)
            {
                if (subtitlePanel.GetComponent<Image>() is Image bg) bg.color = subBg;
                Canvas subCanvas = subtitlePanel.GetComponentInParent<Canvas>()?.rootCanvas;
                if (overrideSubtitleSizeFromTheme && subCanvas != null && subCanvas.transform is RectTransform canvasRect)
                {
                    canvasRect.sizeDelta = theme.subtitleCanvasSize;
                    canvasRect.localScale = Vector3.one * theme.subtitleCanvasWorldScale;
                }
            }

            if (subtitleText != null)
                theme.ApplyTextStyle(subtitleText, theme.subtitleFontMax, theme.headingFontStyle, subBg, theme.subtitleTextColor, true, theme.subtitleFontMin);
            if (pcScreenSpaceSubtitlePanel != null && pcScreenSpaceSubtitlePanel.GetComponent<Image>() is Image pcBg)
                pcBg.color = subBg;
            if (pcScreenSpaceSubtitleText != null)
                theme.ApplyTextStyle(pcScreenSpaceSubtitleText, theme.subtitleFontMax, theme.headingFontStyle, subBg, theme.subtitleTextColor, true, theme.subtitleFontMin);
            if (vrPromptPanel != null && vrPromptPanel.GetComponent<Image>() is Image vrBg)
                vrBg.color = subBg;
            if (vrPromptText != null)
                theme.ApplyTextStyle(vrPromptText, 22f, theme.headingFontStyle, subBg, theme.subtitleTextColor, true, 14f);
        }

        private void ResolveSubtitleOrbitTransform()
        {
            if (subtitleOrbitTracked && subtitleOrbitTransform != null) return;
            if (subtitlePanel == null) { subtitleOrbitTransform = null; subtitleOrbitTracked = false; return; }

            Canvas rootCanvas = subtitlePanel.GetComponentInParent<Canvas>()?.rootCanvas;
            if (rootCanvas != null && rootCanvas.renderMode != RenderMode.WorldSpace)
            {
                subtitleOrbitTransform = null;
                subtitleOrbitTracked = true;
                return;
            }
            subtitleOrbitTransform = rootCanvas != null ? rootCanvas.transform : subtitlePanel.transform;
            subtitleOrbitTracked = true;
        }

        private void UpdateSubtitleOrbitAroundCharacter(bool instant)
        {
            if (subtitleOrbitTransform == null) { ResolveSubtitleOrbitTransform(); if (subtitleOrbitTransform == null) return; }
            Transform charAnchor = outfitSystem != null ? outfitSystem.transform : transform;
            Camera cam = Camera.main;
            if (charAnchor == null || cam == null) return;

            Vector3 toPlayer = cam.transform.position - charAnchor.position;
            Vector3 horizontalDir = new Vector3(toPlayer.x, 0f, toPlayer.z);
            if (horizontalDir.sqrMagnitude < 0.0001f)
            {
                horizontalDir = new Vector3(charAnchor.forward.x, 0f, charAnchor.forward.z);
                if (horizontalDir.sqrMagnitude < 0.0001f) horizontalDir = Vector3.forward;
            }

            Vector3 fwdTowardPlayer = horizontalDir.normalized;
            Vector3 rightFromPlayerView = Vector3.Cross(fwdTowardPlayer, Vector3.up).normalized;
            Vector3 desiredPos = charAnchor.position + (rightFromPlayerView * subtitleOrbitOffset.x) + (Vector3.up * subtitleOrbitOffset.y) + (fwdTowardPlayer * subtitleOrbitOffset.z);

            Vector3 rotDir = -fwdTowardPlayer;
            if (!subtitleUprightOnly)
            {
                Vector3 fullToPlayer = cam.transform.position - desiredPos;
                if (fullToPlayer.sqrMagnitude > 0.0001f) rotDir = -fullToPlayer.normalized;
            }

            Quaternion desiredRot = Quaternion.LookRotation(rotDir, Vector3.up);
            if (instant || subtitleOrbitSpeed <= 0f || !Application.isPlaying)
                subtitleOrbitTransform.SetPositionAndRotation(desiredPos, desiredRot);
            else
            {
                float t = 1f - Mathf.Exp(-subtitleOrbitSpeed * Time.unscaledDeltaTime);
                subtitleOrbitTransform.position = Vector3.Lerp(subtitleOrbitTransform.position, desiredPos, t);
                subtitleOrbitTransform.rotation = Quaternion.Slerp(subtitleOrbitTransform.rotation, desiredRot, t);
            }
        }

        // --- Task Objects Helpers ---
        private void ResetCurrentTaskTracking()
        {
            currentTaskSelections.Clear();
            currentTaskSelectionCounts.Clear();
            currentTaskStartTime = Time.unscaledTime;
            currentTaskAttemptsUntilCorrect = 0;
            currentTaskCorrectRecorded = false;
            currentTaskSummarySent = false;
            pendingCompletionScene = null;
        }

        private void FinalizePendingSceneCompletion(bool playCompletionDialogue = true)
        {
            ModuleSceneConfig pending = pendingCompletionScene;
            pendingCompletionScene = null;
            if (pending == null || CurrentScene != pending) return;
            CompleteCurrentSceneInternal(pending, playCompletionDialogue);
        }

        private void HandleObjectInspected(TaskInteractableObject obj)
        {
            ModuleSceneConfig sc = CurrentScene;
            if (sc == null || sc.taskObjects == null) return;

            TaskObjectConfig clickedConfig = null;
            foreach (TaskObjectConfig cfg in sc.taskObjects)
            {
                if (cfg == null) continue;
                if (cfg.runtimeComponent == obj)
                    clickedConfig = cfg;
                else if (cfg.runtimeComponent != null)
                    cfg.runtimeComponent.SetSelected(false);
            }

            if (sc.stepType != SceneStepType.DialogueThenTask) return;

            DialogueLine selectedFeedback = (clickedConfig != null && HasDialogueContent(clickedConfig.feedbackDialogue))
                ? clickedConfig.feedbackDialogue
                : (obj != null ? obj.FeedbackDialogue : default);

            bool taskAlreadyClosed = currentSceneCompleted || pendingCompletionScene == sc;
            bool completesNow = false;
            if (!taskAlreadyClosed)
            {
                switch (sc.completionMode)
                {
                    case TaskCompletionMode.InspectAnyOneObject:
                        completesNow = true;
                        break;
                    case TaskCompletionMode.SelectCorrectObject:
                        completesNow = clickedConfig != null && clickedConfig.isCorrectChoice;
                        break;
                    case TaskCompletionMode.InspectAllObjects:
                        completesNow = true;
                        foreach (TaskObjectConfig cfg in sc.taskObjects)
                        {
                            if (cfg != null && cfg.runtimeComponent != null && !cfg.runtimeComponent.IsInspected)
                            {
                                completesNow = false;
                                break;
                            }
                        }
                        break;
                }
            }

            RecordAndSendTaskSelection(sc, obj, clickedConfig, completesNow);

            if (!taskAlreadyClosed && completesNow)
            {
                SetVRLookTarget(null, false);
                if (HasDialogueContent(selectedFeedback))
                {
                    pendingCompletionScene = sc;
                    PlayDialogueSequence(new List<DialogueLine> { selectedFeedback }, () => FinalizePendingSceneCompletion(playCompletionDialogue: true));
                }
                else
                {
                    CompleteCurrentScene();
                }
                return;
            }

            if (pendingCompletionScene == sc)
                FinalizePendingSceneCompletion(playCompletionDialogue: !HasDialogueContent(selectedFeedback));

            if (HasDialogueContent(selectedFeedback))
                PlayDialogueLine(selectedFeedback);
        }

        private void RecordAndSendTaskSelection(
            ModuleSceneConfig sc,
            TaskInteractableObject obj,
            TaskObjectConfig clickedConfig,
            bool completesNow)
        {
            string itemId = !string.IsNullOrEmpty(clickedConfig?.itemId)
                ? clickedConfig.itemId
                : (obj != null ? obj.name : "UnknownObject");
            string objTitle = !string.IsNullOrEmpty(clickedConfig?.objectTitle)
                ? clickedConfig.objectTitle
                : (obj != null ? obj.ObjectTitle : itemId);
            string goName = obj != null ? obj.gameObject.name : itemId;

            currentTaskSelectionCounts.TryGetValue(itemId, out int objCount);
            objCount++;
            currentTaskSelectionCounts[itemId] = objCount;

            int order = currentTaskSelections.Count + 1;
            float elapsed = Mathf.Max(0f, Time.unscaledTime - currentTaskStartTime);
            bool isCorrect = clickedConfig != null && clickedConfig.isCorrectChoice;

            if (!currentTaskCorrectRecorded)
            {
                if (sc.completionMode == TaskCompletionMode.SelectCorrectObject)
                {
                    if (isCorrect)
                    {
                        currentTaskCorrectRecorded = true;
                        currentTaskAttemptsUntilCorrect = order;
                    }
                }
                else if (completesNow)
                {
                    currentTaskCorrectRecorded = true;
                    currentTaskAttemptsUntilCorrect = order;
                }
            }

            currentTaskSelections.Add(new TaskSelectionRecord
            {
                selectionOrder = order,
                itemId = itemId,
                objectTitle = objTitle,
                gameObjectName = goName,
                isCorrectChoice = isCorrect,
                objectSelectionCount = objCount,
                elapsedTaskSeconds = elapsed
            });

            if (!recordTaskSelectionTelemetry) return;

            string url = ResolveTaskTelemetryUrl();
            if (string.IsNullOrEmpty(url)) return;

            bool willComplete = currentSceneCompleted || completesNow;

            if (taskTelemetrySendMode == TaskTelemetrySendMode.OnEachSelection || taskTelemetrySendMode == TaskTelemetrySendMode.Both)
            {
                SendTaskTelemetryPayload(url, "TaskSelection", sc, itemId, objTitle, goName, isCorrect, objCount, order, willComplete, elapsed);
            }

            if ((taskTelemetrySendMode == TaskTelemetrySendMode.OnTaskCompleted || taskTelemetrySendMode == TaskTelemetrySendMode.Both) &&
                willComplete && !currentTaskSummarySent)
            {
                currentTaskSummarySent = true;
                SendTaskTelemetryPayload(url, "TaskSummary", sc, itemId, objTitle, goName, isCorrect, objCount, order, true, elapsed);
            }
        }

        private void SendTaskTelemetryPayload(
            string url, string eventType, ModuleSceneConfig sc,
            string itemId, string objTitle, string goName, bool isCorrect,
            int objCount, int order, bool taskCompleted, float elapsedSeconds)
        {
            StoryModuleConfig mod = CurrentModule;
            var orderNames = new List<string>(currentTaskSelections.Count);
            for (int i = 0; i < currentTaskSelections.Count; i++)
                orderNames.Add(currentTaskSelections[i].itemId);

            var countPairs = new List<string>(currentTaskSelectionCounts.Count);
            foreach (var kvp in currentTaskSelectionCounts)
                countPairs.Add($"{kvp.Key}:{kvp.Value}");

            var payload = new TaskTelemetryPayload
            {
                userID = string.IsNullOrEmpty(telemetryUserId) ? "Player1" : telemetryUserId,
                eventType = eventType,
                moduleId = mod != null ? mod.moduleId : string.Empty,
                moduleTitle = mod != null ? mod.displayName : string.Empty,
                sceneId = sc.sceneId,
                sceneTitle = sc.displayName,
                completionMode = sc.completionMode.ToString(),
                selectionOrder = order,
                selectedItemId = itemId,
                selectedObjectTitle = objTitle,
                selectedObjectGameObjectName = goName,
                isCorrectChoice = isCorrect,
                selectedObjectCount = objCount,
                totalSelectionsInTask = currentTaskSelections.Count,
                attemptsUntilCorrect = currentTaskAttemptsUntilCorrect,
                correctAchieved = currentTaskCorrectRecorded,
                taskCompleted = taskCompleted,
                elapsedTaskSeconds = elapsedSeconds,
                selectionOrderSequence = string.Join(" -> ", orderNames),
                perObjectSelectionCounts = string.Join("; ", countPairs),
                timestampUtc = DateTime.UtcNow.ToString("o")
            };

            GoogleSheetsTelemetryClient.PostJson(this, url, JsonUtility.ToJson(payload), nameof(ModuleManager));
        }

        private string ResolveTaskTelemetryUrl()
        {
            if (!string.IsNullOrWhiteSpace(googleScriptURLOverride))
                return googleScriptURLOverride.Trim();

            HeartlandEndpointsConfig cfg = HeartlandEndpointsConfig.Resolve(endpointsConfig);
            if (cfg == null) return string.Empty;
            if (!string.IsNullOrWhiteSpace(cfg.taskTelemetryUrl)) return cfg.taskTelemetryUrl.Trim();
            if (fallbackToQuizEndpointIfTaskUrlEmpty && !string.IsNullOrWhiteSpace(cfg.quizTelemetryUrl))
                return cfg.quizTelemetryUrl.Trim();
            return string.Empty;
        }

        private void InitializeSceneTaskObjects(ModuleSceneConfig sc)
        {
            if (sc.taskObjects == null) return;
            foreach (TaskObjectConfig cfg in sc.taskObjects)
            {
                if (cfg == null || cfg.targetObject == null) continue;

                TaskInteractableObject comp = cfg.runtimeComponent;
                if (comp == null) comp = cfg.targetObject.GetComponent<TaskInteractableObject>();
                if (comp == null) comp = cfg.targetObject.AddComponent<TaskInteractableObject>();

                cfg.runtimeComponent = comp;
                comp.ApplyConfiguration(cfg, sharedObjectDefaults, this);
            }
        }

        private void SetSceneVisualsEnabled(ModuleSceneConfig sc, bool enabled, bool includeQuiz, bool includeButton)
        {
            SetSceneTaskObjectsEnabled(sc, enabled);
            SetSceneExtraObjects(sc, enabled);
            if (includeQuiz) SetSceneQuizEnabled(sc, enabled);
            if (includeButton) SetSceneActionButtonVisible(sc, false);
        }

        private void SetSceneTaskObjectsEnabled(ModuleSceneConfig sc, bool visible, bool interactable = true)
        {
            if (sc.taskObjects == null) return;
            foreach (TaskObjectConfig cfg in sc.taskObjects)
            {
                if (cfg == null) continue;
                TaskInteractableObject comp = cfg.runtimeComponent != null
                    ? cfg.runtimeComponent
                    : (cfg.targetObject != null ? cfg.targetObject.GetComponent<TaskInteractableObject>() : null);
                if (comp != null)
                    comp.SetTaskActive(visible, (visible && interactable) ? HandleObjectInspected : null, interactable);
            }
        }

        private static void SetSceneExtraObjects(ModuleSceneConfig sc, bool enabled)
        {
            if (sc.extraObjectsToEnable == null) return;
            foreach (GameObject go in sc.extraObjectsToEnable)
                if (go != null) go.SetActive(enabled);
        }

        private static void SetSceneQuizEnabled(ModuleSceneConfig sc, bool enabled)
        {
            GameObject qRoot = sc.quizRoot != null
                ? sc.quizRoot
                : (sc.quizController != null ? sc.quizController.gameObject : null);
            if (qRoot != null) qRoot.SetActive(enabled);
        }

        private static void SetSceneActionButtonVisible(ModuleSceneConfig sc, bool visible)
        {
            GameObject root = sc.continueOrStartButtonRoot != null
                ? sc.continueOrStartButtonRoot
                : (sc.continueOrStartButton != null ? sc.continueOrStartButton.gameObject : null);
            if (root != null) root.SetActive(visible);
        }

        private static Transform ResolveSceneLookTarget(ModuleSceneConfig sc)
        {
            if (sc.taskLookTarget != null) return sc.taskLookTarget;
            if (sc.taskObjects != null)
            {
                foreach (var cfg in sc.taskObjects)
                    if (cfg != null && cfg.targetObject != null) return cfg.targetObject.transform;
            }
            return sc.pcFixedCameraPose;
        }

        private static bool HasDialogueContent(DialogueLine line) =>
            !string.IsNullOrEmpty(line.translationID) ||
            !string.IsNullOrEmpty(line.text) ||
            line.bakedLipSync != null ||
            line.voiceClip != null;
    }
}
