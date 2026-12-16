using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Bedroom -> Kitchen setup helper for PC WebGL + VR/WebXR:
    /// - Preserves your Canvas scaling and placement in the scene.
    /// - Keeps EventSystem mouse + XR raycast input working cleanly.
    /// - Controls PC WASD movement WITH wall collision (CharacterController / CapsuleCast fallback)
    ///   and tight stepOffset so players don't climb onto chairs/low furniture.
    /// - Provides toggles to disable player movement (PC + VR), PC camera look, VR jumping, and PC jumping.
    /// - Tracks every added component / helper object in AutoAddedComponentTracker for easy undo.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class HouseCustomizerAutoSetup : MonoBehaviour
    {
        private const string TrackerTag = nameof(HouseCustomizerAutoSetup);

        [Header("Core References (Auto-found if empty)")]
        [SerializeField] private OutfitSystem character;
        [SerializeField] private CharacterCreator characterCreator;
        [SerializeField] private Transform xrOriginOrPlayerRig;

        [Header("Kitchen Targets (Assign in Inspector)")]
        [SerializeField] private Transform kitchenCharacterPoint;
        [SerializeField] private Transform kitchenPlayerPoint;
        [Tooltip("Optional: leave empty to use the character's starting Bedroom position.")]
        [SerializeField] private Transform bedroomCharacterPoint;
        [Tooltip("Optional: leave empty to use the player's starting Bedroom position.")]
        [SerializeField] private Transform bedroomPlayerPoint;

        [Header("Creator UI & Feature Toggles")]
        [SerializeField] private bool disableDecals = true;
        [SerializeField] private bool hideAlphaSliderOnSkinnedOutfits = true;
        [SerializeField] private bool hideSaveLoadPanel = true;
        [SerializeField] private bool autoCreateControlButtons = true;
        [SerializeField] private string finishButtonLabel = "Done - Go to Kitchen";
        [Tooltip("Assigned automatically in Editor (CharacterCreatorCTRL) so Stance & Expression sliders work in Bedroom.")]
        [SerializeField] private RuntimeAnimatorController customizationAnimatorController;

        [Header("Movement, Camera & Jump Controls")]
        [Tooltip("Master toggle: disables ALL player movement (PC WASD + VR Continuous Move / Teleport / Grab Move).")]
        [SerializeField] private bool disablePlayerMovement = false;
        [Tooltip("Disables PC right-click mouse look / camera rotation (does not affect VR headset tracking).")]
        [SerializeField] private bool disablePCCameraMovement = false;
        [Tooltip("Disables VR jumping (XRI Locomotion JumpProvider / Jump child object).")]
        [SerializeField] private bool disableVRJumping = true;
        [Tooltip("Disables PC Spacebar jumping (mirror of VR jumping toggle).")]
        [SerializeField] private bool disablePCJumping = true;

        [Header("PC Browser Movement, Collision & Jump Settings")]
        [SerializeField] private bool enablePCBrowserControls = true;
        [SerializeField] private bool allowPCMoveDuringCustomization = false;
        [SerializeField] private bool allowPCMoveInKitchen = true;
        [SerializeField] private float pcLookSensitivity = 0.18f;
        [SerializeField] private float pcMoveSpeed = 2.2f;
        [SerializeField] private float pcJumpHeight = 1.0f;
        [Tooltip("Downward gravity applied on PC when moving/jumping.")]
        [SerializeField] private float pcGravity = 9.81f;
        [Tooltip("Overrides XR Origin CharacterController.stepOffset (Starter Assets default 0.5m climbs onto chairs!).")]
        [SerializeField] private bool overrideCharacterControllerStepOffset = true;
        [Range(0.02f, 0.5f)]
        [Tooltip("Max vertical step height player can walk up automatically (~0.18-0.22m climbs stairs without climbing chairs).")]
        [SerializeField] private float maxStepOffset = 0.2f;
        [Tooltip("Fallback collision radius when no CharacterController exists on the PC player rig.")]
        [SerializeField] private float fallbackCollisionRadius = 0.28f;
        [SerializeField] private LayerMask wallCollisionMask = ~0;

        private SingleCharacterManager singleCharacterManager;
        private XRWebGLCreatorAdapter xrAdapter;
        private CustomizationDataCollector dataCollector;
        private BedroomToKitchenTransition transitionManager;
        private AccessibilityTabManager accessibilityTabManager;

        private Canvas creatorCanvas;
        private ColorPickerControl colorPicker;
        private readonly List<GameObject> decalButtonsToKeepHidden = new List<GameObject>();
        private Slider cachedAlphaSlider;

        private CharacterController playerCharacterController;
        private Behaviour gravityProviderBehaviour;
        private bool originalGravityProviderEnabled;
        private readonly List<Behaviour> vrMoveBehaviours = new List<Behaviour>();
        private readonly List<GameObject> vrMoveObjects = new List<GameObject>();
        private readonly List<Behaviour> vrJumpBehaviours = new List<Behaviour>();
        private readonly List<GameObject> vrJumpObjects = new List<GameObject>();

        private float pcYaw;
        private float pcPitch;
        private float pcVerticalVelocity;
        private bool pcLookInitialized;
        private bool isInKitchen;
        private bool? lastXRInputState;
        private bool lastAppliedDisableMovement;
        private bool lastAppliedDisableJump;
        private float lastAppliedStepOffset = -1f;

        // Read-only diagnostics for ProjectScriptInspectorWindow
        public bool IsPlayerMovementDisabled => disablePlayerMovement;
        public bool IsPCCameraMovementDisabled => disablePCCameraMovement;
        public bool IsVRJumpingDisabled => disableVRJumping;
        public bool IsPCJumpingDisabled => disablePCJumping;
        public bool IsInKitchen => isInKitchen;
        public float MaxStepOffset => maxStepOffset;
        public Transform PlayerRig => xrOriginOrPlayerRig;
        public Canvas CreatorCanvas => creatorCanvas;

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (customizationAnimatorController == null)
            {
                customizationAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                    "Assets/BoZo_StylizedModularCharacters/Animations/CharacterCreatorCTRL.controller");
            }
        }
#endif

        private void Awake()
        {
            ResolveSceneReferences();
            EnsureCrossPlatformComponents();
            CacheXRLocomotionReferences();
            ApplyCharacterControllerStepOffset();
            ApplyLocomotionToggles(force: true);
            SetupEventSystemSafely();
            SetupCreatorWidgets();
            SetupTransitionEndpoints();
            CreateControlButtonsIfNeeded();
        }

        private void Start()
        {
            accessibilityTabManager = FindFirstObjectByType<AccessibilityTabManager>();

            if (!XRSettings.isDeviceActive)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }

            if (disableDecals)
                ApplyDecalHiding();

            if (characterCreator != null)
                characterCreator.onCategoryChanged += OnCategoryChanged;
        }

        private void OnDestroy()
        {
            if (characterCreator != null)
                characterCreator.onCategoryChanged -= OnCategoryChanged;
        }

        private void OnCategoryChanged(string _)
        {
            if (disableDecals)
                ApplyDecalHiding();
        }

        private void LateUpdate()
        {
            if (lastXRInputState != XRSettings.isDeviceActive)
            {
                SetupEventSystemSafely();
                SyncGravityProviderForPlatform();
            }

            // Live-update toggles/stepOffset if changed in Inspector or at runtime.
            if (lastAppliedDisableMovement != disablePlayerMovement || lastAppliedDisableJump != disableVRJumping)
                ApplyLocomotionToggles(force: false);

            if (overrideCharacterControllerStepOffset && !Mathf.Approximately(lastAppliedStepOffset, maxStepOffset))
                ApplyCharacterControllerStepOffset();

            if (disableDecals)
                KeepDecalsHidden();

            if (hideAlphaSliderOnSkinnedOutfits)
                UpdateAlphaSliderVisibility();

            if (enablePCBrowserControls && !XRSettings.isDeviceActive)
                UpdatePCBrowserLookAndMove();
        }

        /// <summary>
        /// Public setter to enable/disable all player movement (PC WASD + VR locomotion).
        /// </summary>
        public void SetPlayerMovementDisabled(bool disabled)
        {
            disablePlayerMovement = disabled;
            ApplyLocomotionToggles(force: true);
        }

        /// <summary>
        /// Public setter to enable/disable PC right-click camera movement.
        /// </summary>
        public void SetPCCameraMovementDisabled(bool disabled)
        {
            disablePCCameraMovement = disabled;
        }

        /// <summary>
        /// Public setter to enable/disable VR jumping.
        /// </summary>
        public void SetVRJumpingDisabled(bool disabled)
        {
            disableVRJumping = disabled;
            ApplyLocomotionToggles(force: true);
        }

        /// <summary>
        /// Public setter to enable/disable PC Spacebar jumping.
        /// </summary>
        public void SetPCJumpingDisabled(bool disabled)
        {
            disablePCJumping = disabled;
        }

        /// <summary>
        /// Updates CharacterController.stepOffset so players don't climb onto chairs/low props.
        /// </summary>
        public void ApplyCharacterControllerStepOffset()
        {
            if (!overrideCharacterControllerStepOffset || playerCharacterController == null) return;
            // CharacterController requires stepOffset <= height.
            float safeOffset = Mathf.Min(maxStepOffset, Mathf.Max(0.02f, playerCharacterController.height - 0.05f));
            playerCharacterController.stepOffset = safeOffset;
            lastAppliedStepOffset = maxStepOffset;
        }

        /// <summary>
        /// Reverts all components, helper GameObjects, and disabled scripts added by HouseCustomizerAutoSetup.
        /// </summary>
        [ContextMenu("Undo Auto-Added Items")]
        public void UndoAutoAddedItems()
        {
            AutoAddedComponentTracker.UndoBySource(TrackerTag);
        }

        private void ResolveSceneReferences()
        {
            if (character == null)
                character = FindFirstObjectByType<OutfitSystem>();

            if (characterCreator == null)
                characterCreator = FindFirstObjectByType<CharacterCreator>();

            if (characterCreator != null)
            {
                if (characterCreator.character == null && character != null)
                    characterCreator.character = character;

                creatorCanvas = characterCreator.GetComponentInParent<Canvas>()?.rootCanvas
                    ?? characterCreator.GetComponentInChildren<Canvas>(true);
                colorPicker = characterCreator.GetComponentInChildren<ColorPickerControl>(true);
            }

            if (xrOriginOrPlayerRig == null)
            {
                GameObject xrObj = GameObject.Find("XR Origin (XR Rig)") ?? GameObject.Find("XR Origin");
                if (xrObj != null) xrOriginOrPlayerRig = xrObj.transform;
                else if (Camera.main != null) xrOriginOrPlayerRig = Camera.main.transform;
            }

            if (xrOriginOrPlayerRig != null)
            {
                playerCharacterController = xrOriginOrPlayerRig.GetComponent<CharacterController>()
                    ?? xrOriginOrPlayerRig.GetComponentInChildren<CharacterController>();
            }
        }

        private void CacheXRLocomotionReferences()
        {
            vrMoveBehaviours.Clear();
            vrMoveObjects.Clear();
            vrJumpBehaviours.Clear();
            vrJumpObjects.Clear();
            gravityProviderBehaviour = null;

            if (xrOriginOrPlayerRig == null) return;

            foreach (Behaviour beh in xrOriginOrPlayerRig.GetComponentsInChildren<Behaviour>(true))
            {
                if (beh == null) continue;
                string typeName = beh.GetType().Name;

                if (typeName == "GravityProvider")
                {
                    gravityProviderBehaviour = beh;
                    originalGravityProviderEnabled = beh.enabled;
                }
                else if (typeName == "JumpProvider")
                {
                    vrJumpBehaviours.Add(beh);
                }
                else if (typeName == "ContinuousMoveProvider" ||
                         typeName == "DynamicMoveProvider" ||
                         typeName == "TeleportationProvider" ||
                         typeName == "GrabMoveProvider")
                {
                    vrMoveBehaviours.Add(beh);
                }
            }

            // Also locate XRI Starter Assets' standard Locomotion sub-objects (Move / Teleportation / Grab Move / Jump).
            foreach (Transform t in xrOriginOrPlayerRig.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;
                string n = t.name;
                if (n == "Jump")
                    vrJumpObjects.Add(t.gameObject);
                else if (n == "Move" || n == "Teleportation" || n == "Grab Move" || n == "Climb Teleport")
                    vrMoveObjects.Add(t.gameObject);
            }

            SyncGravityProviderForPlatform();
        }

        private void SyncGravityProviderForPlatform()
        {
            if (gravityProviderBehaviour == null) return;

            // On flat PC, let HouseCustomizerAutoSetup manage gravity + PC jumping uniformly
            // so XRI's GravityProvider doesn't fight jump velocity. Restore on VR headsets.
            if (!XRSettings.isDeviceActive && enablePCBrowserControls)
                AutoAddedComponentTracker.SetBehaviourEnabledTracked(gravityProviderBehaviour, false, TrackerTag);
            else
                gravityProviderBehaviour.enabled = originalGravityProviderEnabled;
        }

        private void ApplyLocomotionToggles(bool force)
        {
            if (!force && lastAppliedDisableMovement == disablePlayerMovement && lastAppliedDisableJump == disableVRJumping)
                return;

            lastAppliedDisableMovement = disablePlayerMovement;
            lastAppliedDisableJump = disableVRJumping;

            // 1. Toggle VR movement providers / Locomotion movement objects.
            bool allowVRMove = !disablePlayerMovement;
            foreach (Behaviour beh in vrMoveBehaviours)
            {
                if (beh == null) continue;
                if (!allowVRMove)
                    AutoAddedComponentTracker.SetBehaviourEnabledTracked(beh, false, TrackerTag);
                else
                    beh.enabled = true;
            }

            foreach (GameObject go in vrMoveObjects)
            {
                if (go != null) go.SetActive(allowVRMove);
            }

            // 2. Toggle VR jumping (JumpProvider / Locomotion Jump).
            bool allowJump = !disableVRJumping && !disablePlayerMovement;
            foreach (Behaviour beh in vrJumpBehaviours)
            {
                if (beh == null) continue;
                if (!allowJump)
                    AutoAddedComponentTracker.SetBehaviourEnabledTracked(beh, false, TrackerTag);
                else
                    beh.enabled = true;
            }

            foreach (GameObject go in vrJumpObjects)
            {
                if (go != null) go.SetActive(allowJump);
            }
        }

        private void EnsureCrossPlatformComponents()
        {
            singleCharacterManager = GetComponent<SingleCharacterManager>() ?? FindFirstObjectByType<SingleCharacterManager>();
            if (singleCharacterManager == null)
                singleCharacterManager = AutoAddedComponentTracker.AddComponentTracked<SingleCharacterManager>(gameObject, TrackerTag);

            xrAdapter = GetComponent<XRWebGLCreatorAdapter>() ?? FindFirstObjectByType<XRWebGLCreatorAdapter>();
            if (xrAdapter == null)
                xrAdapter = AutoAddedComponentTracker.AddComponentTracked<XRWebGLCreatorAdapter>(gameObject, TrackerTag);

            dataCollector = GetComponent<CustomizationDataCollector>() ?? FindFirstObjectByType<CustomizationDataCollector>();
            if (dataCollector == null)
                dataCollector = AutoAddedComponentTracker.AddComponentTracked<CustomizationDataCollector>(gameObject, TrackerTag);

            transitionManager = GetComponent<BedroomToKitchenTransition>() ?? FindFirstObjectByType<BedroomToKitchenTransition>();
            if (transitionManager == null)
                transitionManager = AutoAddedComponentTracker.AddComponentTracked<BedroomToKitchenTransition>(gameObject, TrackerTag);

            transitionManager.OnArrivedInKitchen.AddListener(() =>
            {
                isInKitchen = true;
                pcLookInitialized = false;
                pcVerticalVelocity = 0f;
            });
        }

        private void SetupEventSystemSafely()
        {
            lastXRInputState = XRSettings.isDeviceActive;

            EventSystem es = EventSystem.current != null ? EventSystem.current : FindFirstObjectByType<EventSystem>();
            if (es == null)
            {
                GameObject esObj = AutoAddedComponentTracker.CreateGameObjectTracked("EventSystem", TrackerTag);
                es = AutoAddedComponentTracker.AddComponentTracked<EventSystem>(esObj, TrackerTag);
            }

            // Use XRUIInputModule only when XR is active (and actions are wired);
            // use InputSystemUIInputModule on flat PC browser so mouse clicks always work.
            Type xruiType = FindType("UnityEngine.XR.Interaction.Toolkit.UI.XRUIInputModule");
            Component existingXrui = xruiType != null ? es.GetComponent(xruiType) : null;
            bool hasConfiguredXrui = existingXrui != null && HasValidPointAction(existingXrui);

            if (XRSettings.isDeviceActive && hasConfiguredXrui)
            {
                var bozoHandler = es.GetComponent<Bozo.Utilities.BoZo_EventSystemHandler>();
                if (bozoHandler != null)
                    AutoAddedComponentTracker.SetBehaviourEnabledTracked(bozoHandler, false, TrackerTag);

                if (existingXrui is Behaviour b) b.enabled = true;
                TrySetProperty(existingXrui, "enableXRInput", true);
                TrySetProperty(existingXrui, "enableMouseInput", true);
                TrySetProperty(existingXrui, "enableTouchInput", true);

#if ENABLE_INPUT_SYSTEM
                var stdInput = es.GetComponent<InputSystemUIInputModule>();
                if (stdInput != null)
                    AutoAddedComponentTracker.SetBehaviourEnabledTracked(stdInput, false, TrackerTag);
#endif
                return;
            }

            if (existingXrui is Behaviour xruiBehaviour)
                AutoAddedComponentTracker.SetBehaviourEnabledTracked(xruiBehaviour, false, TrackerTag);

#if ENABLE_INPUT_SYSTEM
            var inputModule = es.GetComponent<InputSystemUIInputModule>();
            if (inputModule == null)
                inputModule = AutoAddedComponentTracker.AddComponentTracked<InputSystemUIInputModule>(es.gameObject, TrackerTag);
            inputModule.enabled = true;

            var legacy = es.GetComponent<StandaloneInputModule>();
            if (legacy != null)
                AutoAddedComponentTracker.SetBehaviourEnabledTracked(legacy, false, TrackerTag);
#else
            if (es.GetComponent<StandaloneInputModule>() == null)
                AutoAddedComponentTracker.AddComponentTracked<StandaloneInputModule>(es.gameObject, TrackerTag);
#endif
        }

        private void SetupCreatorWidgets()
        {
            if (characterCreator == null) return;

            if (creatorCanvas != null && creatorCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                if (creatorCanvas.worldCamera == null)
                    creatorCanvas.worldCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();

                EventSystem es = EventSystem.current != null ? EventSystem.current : FindFirstObjectByType<EventSystem>();
                Type xruiType = FindType("UnityEngine.XR.Interaction.Toolkit.UI.XRUIInputModule");
                Component existingXrui = (es != null && xruiType != null) ? es.GetComponent(xruiType) : null;
                bool hasConfiguredXrui = existingXrui != null && HasValidPointAction(existingXrui);

                Type trackedRaycasterType = FindType("UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster");
                if (hasConfiguredXrui && trackedRaycasterType != null)
                {
                    if (creatorCanvas.GetComponent(trackedRaycasterType) == null)
                        AutoAddedComponentTracker.AddComponentTracked(creatorCanvas.gameObject, trackedRaycasterType, TrackerTag);
                }

                // Keep GraphicRaycaster enabled so Mouse/Touch clicks work alongside XR TrackedDeviceGraphicRaycaster.
                GraphicRaycaster plain = creatorCanvas.GetComponent<GraphicRaycaster>();
                if (plain == null)
                    plain = AutoAddedComponentTracker.AddComponentTracked<GraphicRaycaster>(creatorCanvas.gameObject, TrackerTag);
                plain.enabled = true;
            }

            CameraController camCtrl = FindFirstObjectByType<CameraController>();
            if (camCtrl != null)
                AutoAddedComponentTracker.SetBehaviourEnabledTracked(camCtrl, false, TrackerTag);

            if (hideSaveLoadPanel)
            {
                CreatorSaveLoad saveLoad = characterCreator.GetComponentInChildren<CreatorSaveLoad>(true);
                if (saveLoad != null && saveLoad.gameObject != characterCreator.gameObject && saveLoad.gameObject != creatorCanvas?.gameObject)
                    saveLoad.gameObject.SetActive(false);
            }

            SVImageControl svControl = characterCreator.GetComponentInChildren<SVImageControl>(true);
            if (svControl != null && svControl.GetComponent<WorldSpaceSVPicker>() == null)
                AutoAddedComponentTracker.AddComponentTracked<WorldSpaceSVPicker>(svControl.gameObject, TrackerTag);

            WireStanceAndExpressionSliders();

            if (colorPicker != null)
            {
                if (disableDecals)
                {
                    if (characterCreator.decalController != null)
                        decalButtonsToKeepHidden.Add(characterCreator.decalController.gameObject);

                    foreach (Button btn in colorPicker.GetComponentsInChildren<Button>(true))
                    {
                        if (btn.name.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0)
                            decalButtonsToKeepHidden.Add(btn.gameObject);
                    }
                }

                if (hideAlphaSliderOnSkinnedOutfits)
                {
                    foreach (Slider s in colorPicker.GetComponentsInChildren<Slider>(true))
                    {
                        if (s.name.IndexOf("alpha", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            cachedAlphaSlider = s;
                            break;
                        }
                    }
                }
            }
        }

        private void SetupTransitionEndpoints()
        {
            if (transitionManager == null) return;

            if (bedroomCharacterPoint == null && character != null)
            {
                GameObject go = AutoAddedComponentTracker.CreateGameObjectTracked("Auto_BedroomCharacterPoint", TrackerTag);
                go.transform.SetPositionAndRotation(character.transform.position, character.transform.rotation);
                bedroomCharacterPoint = go.transform;
            }

            if (bedroomPlayerPoint == null && xrOriginOrPlayerRig != null)
            {
                GameObject go = AutoAddedComponentTracker.CreateGameObjectTracked("Auto_BedroomPlayerPoint", TrackerTag);
                go.transform.SetPositionAndRotation(xrOriginOrPlayerRig.position, xrOriginOrPlayerRig.rotation);
                bedroomPlayerPoint = go.transform;
            }

            SetPrivateFieldIfNull(singleCharacterManager, "character", character);
            SetPrivateFieldIfNull(singleCharacterManager, "characterCreator", characterCreator);
            SetPrivateFieldIfNull(singleCharacterManager, "creatorUIRoot", creatorCanvas != null ? creatorCanvas.gameObject : null);
            SetPrivateFieldIfNull(singleCharacterManager, "customizationAnimatorController", customizationAnimatorController);

            SetPrivateFieldIfNull(transitionManager, "characterManager", singleCharacterManager);
            SetPrivateFieldIfNull(transitionManager, "dataCollector", dataCollector);
            SetPrivateFieldIfNull(transitionManager, "characterRoot", character != null ? character.transform : null);
            SetPrivateFieldIfNull(transitionManager, "playerRig", xrOriginOrPlayerRig);
            SetPrivateFieldIfNull(transitionManager, "bedroomCharacterPoint", bedroomCharacterPoint);
            SetPrivateFieldIfNull(transitionManager, "bedroomPlayerPoint", bedroomPlayerPoint);
            SetPrivateFieldIfNull(transitionManager, "kitchenCharacterPoint", kitchenCharacterPoint);
            SetPrivateFieldIfNull(transitionManager, "kitchenPlayerPoint", kitchenPlayerPoint);

            SetPrivateFieldIfNull(xrAdapter, "characterRoot", character != null ? character.transform : null);
            SetPrivateFieldIfNull(xrAdapter, "creatorCanvas", creatorCanvas);
            TrySetPrivateBool(xrAdapter, "overrideWorldCanvasPlacement", false);
        }

        /// <summary>
        /// Fixes CharacterCreator.prefab's unwired Stance slider and ExpressionSelect components
        /// so both Stance and Facial Expression sliders drive the BoZo character cleanly.
        /// </summary>
        private void WireStanceAndExpressionSliders()
        {
            if (characterCreator == null || character == null) return;

            // 1. Wire ExpressionSelect components and ensure their Slider passes values to SetExpression.
            foreach (ExpressionSelect expr in characterCreator.GetComponentsInChildren<ExpressionSelect>(true))
            {
                if (expr == null) continue;
                expr.outfitSystem = character;
                expr.animator = character.animator;

                Slider exprSlider = expr.GetComponent<Slider>() ?? expr.GetComponentInParent<Slider>();
                if (exprSlider != null)
                {
                    ExpressionSelect targetExpr = expr;
                    exprSlider.onValueChanged.AddListener(val =>
                    {
                        if (targetExpr.animator == null && character != null)
                            targetExpr.animator = character.animator;
                        targetExpr.SetExpression(val);
                    });
                }
            }

            // 2. Wire Stance slider (in CharacterCreator.prefab its persistent target defaults to null).
            foreach (Slider slider in characterCreator.GetComponentsInChildren<Slider>(true))
            {
                if (slider == null) continue;
                bool isStanceSlider = slider.name.IndexOf("stance", StringComparison.OrdinalIgnoreCase) >= 0;

                if (!isStanceSlider)
                {
                    int persistentCount = slider.onValueChanged.GetPersistentEventCount();
                    for (int i = 0; i < persistentCount; i++)
                    {
                        if (slider.onValueChanged.GetPersistentMethodName(i) == "SetStance")
                        {
                            isStanceSlider = true;
                            break;
                        }
                    }
                }

                if (!isStanceSlider)
                {
                    TMP_Text lbl = slider.transform.parent != null ? slider.transform.parent.GetComponentInChildren<TMP_Text>(true) : null;
                    if (lbl != null && lbl.text.IndexOf("stance", StringComparison.OrdinalIgnoreCase) >= 0)
                        isStanceSlider = true;
                }

                if (isStanceSlider)
                {
                    slider.SetValueWithoutNotify(character.stance);
                    slider.onValueChanged.AddListener(val =>
                    {
                        if (character != null) character.SetStance(val);
                    });
                }
            }
        }

        private void ApplyDecalHiding()
        {
            if (characterCreator != null && characterCreator.decalController != null)
                characterCreator.decalController.gameObject.SetActive(false);

            KeepDecalsHidden();
        }

        private void KeepDecalsHidden()
        {
            for (int i = 0; i < decalButtonsToKeepHidden.Count; i++)
            {
                GameObject go = decalButtonsToKeepHidden[i];
                if (go != null && go.activeSelf)
                    go.SetActive(false);
            }
        }

        private void UpdateAlphaSliderVisibility()
        {
            if (cachedAlphaSlider == null || colorPicker == null || colorPicker.colorObject == null) return;

            bool supportsAlpha = colorPicker.colorObject.skinnedRenderer == null;
            if (cachedAlphaSlider.gameObject.activeSelf != supportsAlpha)
                cachedAlphaSlider.gameObject.SetActive(supportsAlpha);
        }

        private void CreateControlButtonsIfNeeded()
        {
            if (!autoCreateControlButtons || creatorCanvas == null) return;
            if (FindFirstObjectByType<PresetOutfitCarouselCustomizer>() != null) return;
            if (creatorCanvas.transform.Find("CrossPlatform_ControlBar") != null) return;

            GameObject bar = AutoAddedComponentTracker.CreateGameObjectTracked(
                "CrossPlatform_ControlBar", TrackerTag, typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
            bar.transform.SetParent(creatorCanvas.transform, false);

            RectTransform barRect = bar.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0.5f, 0f);
            barRect.anchorMax = new Vector2(0.5f, 0f);
            barRect.pivot = new Vector2(0.5f, 1f);
            barRect.anchoredPosition = new Vector2(0f, -20f);
            barRect.sizeDelta = new Vector2(680f, 80f);

            Image barBg = bar.GetComponent<Image>();
            barBg.color = new Color(0.08f, 0.09f, 0.12f, 0.85f);

            HorizontalLayoutGroup layout = bar.GetComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(14, 14, 10, 10);
            layout.spacing = 14f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = true;

            Button leftBtn = CreateUIButton(bar.transform, "< Rotate", new Color(0.22f, 0.26f, 0.34f, 1f));
            AddHoldEvents(leftBtn.gameObject, () => xrAdapter.TurnLeftHold(true), () => xrAdapter.TurnLeftHold(false));

            Button rightBtn = CreateUIButton(bar.transform, "Rotate >", new Color(0.22f, 0.26f, 0.34f, 1f));
            AddHoldEvents(rightBtn.gameObject, () => xrAdapter.TurnRightHold(true), () => xrAdapter.TurnRightHold(false));

            Button doneBtn = CreateUIButton(bar.transform, finishButtonLabel, new Color(0.16f, 0.58f, 0.36f, 1f));
            doneBtn.onClick.AddListener(() => transitionManager.CompleteCustomizationAndMoveToKitchen());
        }

        private static Button CreateUIButton(Transform parent, string label, Color bgColor)
        {
            GameObject btnObj = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
            btnObj.transform.SetParent(parent, false);

            Image img = btnObj.GetComponent<Image>();
            img.color = bgColor;

            Button btn = btnObj.GetComponent<Button>();
            ColorBlock colors = btn.colors;
            colors.highlightedColor = bgColor * 1.15f;
            colors.pressedColor = bgColor * 0.85f;
            btn.colors = colors;

            GameObject txtObj = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtObj.transform.SetParent(btnObj.transform, false);
            RectTransform txtRect = txtObj.GetComponent<RectTransform>();
            txtRect.anchorMin = Vector2.zero;
            txtRect.anchorMax = Vector2.one;
            txtRect.offsetMin = new Vector2(8f, 4f);
            txtRect.offsetMax = new Vector2(-8f, -4f);

            TextMeshProUGUI tmp = txtObj.GetComponent<TextMeshProUGUI>();
            tmp.text = label;
            tmp.fontSize = 24f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;

            return btn;
        }

        private static void AddHoldEvents(GameObject target, Action onDown, Action onUp)
        {
            EventTrigger trigger = AutoAddedComponentTracker.AddComponentTracked<EventTrigger>(target, TrackerTag);

            var downEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            downEntry.callback.AddListener(_ => onDown?.Invoke());
            trigger.triggers.Add(downEntry);

            var upEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
            upEntry.callback.AddListener(_ => onUp?.Invoke());
            trigger.triggers.Add(upEntry);

            var exitEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exitEntry.callback.AddListener(_ => onUp?.Invoke());
            trigger.triggers.Add(exitEntry);
        }

        private void UpdatePCBrowserLookAndMove()
        {
            Transform rig = xrOriginOrPlayerRig != null ? xrOriginOrPlayerRig : (Camera.main != null ? Camera.main.transform : null);
            if (rig == null) return;

            if (!pcLookInitialized)
            {
                Vector3 e = rig.eulerAngles;
                pcYaw = e.y;
                pcPitch = e.x > 180f ? e.x - 360f : e.x;
                pcLookInitialized = true;
            }

            bool rightHeld = false;
            bool jumpPressed = false;
            Vector2 lookDelta = Vector2.zero;
            Vector2 moveInput = Vector2.zero;

#if ENABLE_INPUT_SYSTEM
            if (!disablePCCameraMovement && Mouse.current != null && Mouse.current.rightButton.isPressed)
            {
                rightHeld = true;
                lookDelta = Mouse.current.delta.ReadValue();
            }
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) moveInput.y += 1f;
                if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) moveInput.y -= 1f;
                if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) moveInput.x += 1f;
                if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) moveInput.x -= 1f;
                jumpPressed = Keyboard.current.spaceKey.wasPressedThisFrame;
            }
#else
            if (!disablePCCameraMovement && Input.GetMouseButton(1))
            {
                rightHeld = true;
                lookDelta = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * 15f;
            }
            moveInput = new Vector2(Input.GetAxis("Horizontal"), Input.GetAxis("Vertical"));
            jumpPressed = Input.GetKeyDown(KeyCode.Space);
#endif

            if (!disablePCCameraMovement && rightHeld)
            {
                pcYaw += lookDelta.x * pcLookSensitivity;
                pcPitch = Mathf.Clamp(pcPitch - lookDelta.y * pcLookSensitivity, -65f, 65f);

                Camera cam = Camera.main;
                if (cam != null && cam.transform != rig)
                {
                    rig.rotation = Quaternion.Euler(0f, pcYaw, 0f);
                    cam.transform.localRotation = Quaternion.Euler(pcPitch, 0f, 0f);
                }
                else
                {
                    rig.rotation = Quaternion.Euler(pcPitch, pcYaw, 0f);
                }
            }

            bool canMove = !disablePlayerMovement && (isInKitchen ? allowPCMoveInKitchen : allowPCMoveDuringCustomization);
            bool canJump = canMove && !disablePCJumping && !IsUIBlockingJump();
            MovePCWithCollisions(rig, canMove ? moveInput : Vector2.zero, canJump && jumpPressed);
        }

        private bool IsUIBlockingJump()
        {
            if (accessibilityTabManager != null && accessibilityTabManager.HasFocusedItem)
                return true;

            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null)
            {
                if (EventSystem.current.currentSelectedGameObject.GetComponent<TMP_InputField>()?.isFocused == true)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Moves the PC player rig using CharacterController.Move (applying gravity + toggleable jumping
        /// + stepOffset clamping so players don't climb onto chairs), or a CapsuleCast sweep fallback.
        /// </summary>
        private void MovePCWithCollisions(Transform rig, Vector2 moveInput, bool jumpRequested)
        {
            Vector3 horizontalStep = Vector3.zero;
            if (moveInput.sqrMagnitude > 0.01f)
            {
                Vector3 fwd = rig.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.0001f && Camera.main != null) fwd = Camera.main.transform.forward;
                fwd.y = 0f;
                fwd.Normalize();

                Vector3 right = rig.right;
                right.y = 0f;
                if (right.sqrMagnitude < 0.0001f && Camera.main != null) right = Camera.main.transform.right;
                right.y = 0f;
                right.Normalize();

                horizontalStep = (fwd * moveInput.y + right * moveInput.x).normalized * (pcMoveSpeed * Time.deltaTime);
            }

            if (playerCharacterController != null && playerCharacterController.enabled)
            {
                if (playerCharacterController.isGrounded)
                {
                    if (pcVerticalVelocity < 0f)
                        pcVerticalVelocity = -1f;

                    if (jumpRequested)
                        pcVerticalVelocity = Mathf.Sqrt(2f * pcGravity * Mathf.Max(0.1f, pcJumpHeight));
                }
                else
                {
                    pcVerticalVelocity -= pcGravity * Time.deltaTime;
                }

                Vector3 motion = horizontalStep;
                motion.y = pcVerticalVelocity * Time.deltaTime;
                playerCharacterController.Move(motion);
                return;
            }

            // Fallback CapsuleCast wall-slide if no CharacterController exists on the rig.
            float dist = horizontalStep.magnitude;
            if (dist <= 0.0001f) return;

            Vector3 dir = horizontalStep / dist;
            Vector3 p1 = rig.position + Vector3.up * (fallbackCollisionRadius + 0.1f);
            Vector3 p2 = rig.position + Vector3.up * 1.6f;

            if (Physics.CapsuleCast(p1, p2, fallbackCollisionRadius, dir, out RaycastHit hit, dist + 0.05f, wallCollisionMask, QueryTriggerInteraction.Ignore))
            {
                // Slide along wall plane instead of passing through.
                Vector3 slide = Vector3.ProjectOnPlane(horizontalStep, hit.normal);
                slide.y = 0f;
                float slideDist = slide.magnitude;
                if (slideDist > 0.0001f && !Physics.CapsuleCast(p1, p2, fallbackCollisionRadius, slide / slideDist, slideDist + 0.05f, wallCollisionMask, QueryTriggerInteraction.Ignore))
                {
                    rig.position += slide;
                }
            }
            else
            {
                rig.position += horizontalStep;
            }
        }

        private static bool HasValidPointAction(Component xruiModule)
        {
            PropertyInfo prop = xruiModule.GetType().GetProperty("pointAction", BindingFlags.Public | BindingFlags.Instance);
            if (prop == null) return false;
            object actionRef = prop.GetValue(xruiModule);
            return actionRef != null && !actionRef.Equals(null);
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

        private static void TrySetProperty(object target, string propName, object value)
        {
            PropertyInfo prop = target.GetType().GetProperty(propName, BindingFlags.Public | BindingFlags.Instance);
            if (prop != null && prop.CanWrite)
                prop.SetValue(target, value);
        }

        private static void SetPrivateFieldIfNull(object target, string fieldName, object value)
        {
            if (target == null || value == null) return;
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null) return;
            object existing = field.GetValue(target);
            if (existing == null || existing.Equals(null))
                field.SetValue(target, value);
        }

        private static void TrySetPrivateBool(object target, string fieldName, bool value)
        {
            if (target == null) return;
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
            if (field != null && field.FieldType == typeof(bool))
                field.SetValue(target, value);
        }
    }
}
