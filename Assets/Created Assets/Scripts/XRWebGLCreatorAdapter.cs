using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Adapts BoZo's desktop Character Creator scene for URP, VR, WebXR, and WebGL:
    /// - Disables CameraController in XR so head tracking is never overwritten.
    /// - Switches the creator Canvas between ScreenSpace (WebGL flat) and WorldSpace (VR/WebXR).
    /// - Prevents BoZo_EventSystemHandler from overriding an XR UI Input Module.
    /// - Provides pointer-independent character rotation for VR/WebXR controllers and WebGL.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class XRWebGLCreatorAdapter : MonoBehaviour
    {
        public enum TargetMode
        {
            AutoDetectXR,
            ForceFlatWebGL,
            ForceVRWebXR
        }

        [Header("Mode")]
        [SerializeField] private TargetMode mode = TargetMode.AutoDetectXR;
        [Tooltip("Also disables BoZo CameraController on PC/Desktop so WorldSpace UI stays fixed like ScreenSpace UI.")]
        [SerializeField] private bool disableCameraControllerOnDesktopToo = false;

        [Header("Scene References")]
        [SerializeField] private Transform characterRoot;
        [SerializeField] private CameraController cameraController;
        [SerializeField] private CharacterSpinner legacySpinner;
        [SerializeField] private Canvas creatorCanvas;
        [SerializeField] private EventSystem eventSystem;

        [Header("VR / WebXR World-Space Canvas Placement")]
        [Tooltip("If enabled, repositions the Creator Canvas relative to Character Root. Keep off if you placed/scaled the Canvas yourself.")]
        [SerializeField] private bool overrideWorldCanvasPlacement = false;
        [SerializeField] private Vector3 worldCanvasOffsetFromCharacter = new Vector3(0.85f, 1.35f, 0.25f);
        [SerializeField] private Vector3 worldCanvasEuler = new Vector3(0f, -20f, 0f);
        [SerializeField] private float worldCanvasScale = 0.0012f;

        [Header("Character Rotation")]
        [SerializeField] private float buttonTurnSpeed = 120f;
        [SerializeField] private float dragTurnSpeed = 0.35f;

        private float continuousTurnDirection;
        private bool isUsingXR;
        private bool? lastAppliedXRState;

        public bool IsUsingXR => isUsingXR;

        private void Awake()
        {
            if (cameraController == null)
                cameraController = FindFirstObjectByType<CameraController>();

            if (legacySpinner == null)
                legacySpinner = FindFirstObjectByType<CharacterSpinner>();

            if (eventSystem == null)
                eventSystem = EventSystem.current != null ? EventSystem.current : FindFirstObjectByType<EventSystem>();

            ApplyModeConfiguration();
        }

        private void Start()
        {
            // Re-check in Start because WebXR/OpenXR loaders may finish activating after Awake.
            ApplyModeConfiguration();
        }

        private void Update()
        {
            if (mode == TargetMode.AutoDetectXR && lastAppliedXRState != XRSettings.isDeviceActive)
            {
                ApplyModeConfiguration();
            }

            if (characterRoot != null && Mathf.Abs(continuousTurnDirection) > 0.001f)
            {
                characterRoot.Rotate(0f, continuousTurnDirection * buttonTurnSpeed * Time.deltaTime, 0f, Space.World);
            }
        }

        public void ApplyModeConfiguration()
        {
            isUsingXR = mode switch
            {
                TargetMode.ForceVRWebXR => true,
                TargetMode.ForceFlatWebGL => false,
                _ => XRSettings.isDeviceActive
            };
            lastAppliedXRState = isUsingXR;

            if (cameraController != null)
            {
                // Never let CameraController move/overwrite Camera.main transform or FOV in VR/WebXR (or when PC camera is studio-locked).
                bool lockCam = isUsingXR || disableCameraControllerOnDesktopToo ||
                    PresetOutfitCarouselCustomizer.ActivePCCameraLockInstance != null;
                AutoAddedComponentTracker.SetBehaviourEnabledTracked(cameraController, !lockCam, nameof(XRWebGLCreatorAdapter));
            }

            if (legacySpinner != null && isUsingXR)
            {
                // Screen-space delta spinning is unreliable with VR laser pointers.
                AutoAddedComponentTracker.SetBehaviourEnabledTracked(legacySpinner, false, nameof(XRWebGLCreatorAdapter));
            }

            ConfigureCanvas();
            ConfigureEventSystem();
        }

        private void ConfigureCanvas()
        {
            if (creatorCanvas == null) return;

            if (isUsingXR)
            {
                if (creatorCanvas.worldCamera == null)
                    creatorCanvas.worldCamera = Camera.main;

                if (overrideWorldCanvasPlacement)
                {
                    creatorCanvas.renderMode = RenderMode.WorldSpace;
                    RectTransform rt = creatorCanvas.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        if (characterRoot != null)
                        {
                            rt.position = characterRoot.TransformPoint(worldCanvasOffsetFromCharacter);
                            rt.rotation = characterRoot.rotation * Quaternion.Euler(worldCanvasEuler);
                        }
                        else
                        {
                            rt.position = worldCanvasOffsetFromCharacter;
                            rt.rotation = Quaternion.Euler(worldCanvasEuler);
                        }
                        rt.localScale = Vector3.one * worldCanvasScale;
                    }
                }

                // Ensure GraphicRaycaster exists (or leave XR TrackedDeviceGraphicRaycaster intact).
                if (creatorCanvas.GetComponent<GraphicRaycaster>() == null &&
                    creatorCanvas.GetComponent("TrackedDeviceGraphicRaycaster") == null)
                    AutoAddedComponentTracker.AddComponentTracked<GraphicRaycaster>(creatorCanvas.gameObject, nameof(XRWebGLCreatorAdapter));
            }
            else
            {
                if (creatorCanvas.renderMode == RenderMode.WorldSpace && Camera.main != null)
                {
                    creatorCanvas.worldCamera = Camera.main;
                }
            }
        }

        private void ConfigureEventSystem()
        {
            if (eventSystem == null) return;

            var bozoHandler = eventSystem.GetComponent<Bozo.Utilities.BoZo_EventSystemHandler>();
            if (isUsingXR)
            {
                // If an XR UI input module (XRI / WebXR) is already attached, avoid forcing InputSystemUIInputModule over it.
                bool hasValidXRModule = false;
                var modules = eventSystem.GetComponents<BaseInputModule>();
                foreach (var m in modules)
                {
                    if (m == null) continue;
                    string typeName = m.GetType().Name;
                    if (typeName.Contains("XR") || typeName.Contains("WebXR"))
                    {
                        var pointProp = m.GetType().GetProperty("pointAction");
                        bool hasActions = pointProp == null || pointProp.GetValue(m) != null;
                        if (hasActions)
                        {
                            hasValidXRModule = true;
                            m.enabled = true;
                        }
                    }
                }

                if (hasValidXRModule)
                {
                    if (bozoHandler != null)
                        AutoAddedComponentTracker.SetBehaviourEnabledTracked(bozoHandler, false, nameof(XRWebGLCreatorAdapter));
#if ENABLE_INPUT_SYSTEM
                    var stdNew = eventSystem.GetComponent<InputSystemUIInputModule>();
                    if (stdNew != null)
                        AutoAddedComponentTracker.SetBehaviourEnabledTracked(stdNew, false, nameof(XRWebGLCreatorAdapter));
#endif
                }
            }
        }

        /// <summary>
        /// Hook to UI buttons or XR thumbstick input (-1 = left, +1 = right, 0 = stop).
        /// </summary>
        public void SetContinuousTurn(float direction)
        {
            continuousTurnDirection = Mathf.Clamp(direction, -1f, 1f);
        }

        public void TurnLeftHold(bool held) => continuousTurnDirection = held ? 1f : 0f;
        public void TurnRightHold(bool held) => continuousTurnDirection = held ? -1f : 0f;

        public void RotateByDegrees(float degrees)
        {
            if (characterRoot != null)
                characterRoot.Rotate(0f, degrees, 0f, Space.World);
        }

        public void RotateFromDragDelta(float delta)
        {
            if (characterRoot != null)
                characterRoot.Rotate(0f, -delta * dragTurnSpeed, 0f, Space.World);
        }
    }
}
