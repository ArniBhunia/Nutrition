using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace Heartland.Core
{
    /// <summary>
    /// Single source of truth for runtime platform adaptation across PC WebGL and VR/WebXR:
    /// switches EventSystem input modules safely between XRUIInputModule and InputSystemUIInputModule,
    /// ensures Canvases have both GraphicRaycaster and TrackedDeviceGraphicRaycaster when needed,
    /// and ensures Camera.main has a PhysicsRaycaster.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public class PlatformInputRouter : MonoBehaviour
    {
        public enum PlatformMode
        {
            AutoDetectXR = 0,
            ForceFlatDesktop = 1,
            ForceXR = 2
        }

        [SerializeField] private PlatformMode mode = PlatformMode.AutoDetectXR;
        [SerializeField] private EventSystem eventSystem;
        [SerializeField] private bool ensureCameraPhysicsRaycaster = true;

        private bool? lastXRState;

        public bool IsUsingXR => mode switch
        {
            PlatformMode.ForceXR => true,
            PlatformMode.ForceFlatDesktop => false,
            _ => XRSettings.isDeviceActive
        };

        private void Awake()
        {
            ApplyRouting();
        }

        private void Start()
        {
            ApplyRouting();
        }

        private void Update()
        {
            if (mode == PlatformMode.AutoDetectXR && lastXRState != XRSettings.isDeviceActive)
            {
                ApplyRouting();
            }
        }

        public void ApplyRouting()
        {
            bool xrActive = IsUsingXR;
            lastXRState = xrActive;

            if (ensureCameraPhysicsRaycaster && Camera.main != null && Camera.main.GetComponent<PhysicsRaycaster>() == null)
            {
                HeartlandComponentTracker.AddComponentTracked<PhysicsRaycaster>(Camera.main.gameObject, nameof(PlatformInputRouter));
            }

            if (eventSystem == null)
                eventSystem = EventSystem.current != null ? EventSystem.current : FindFirstObjectByType<EventSystem>();

            if (eventSystem == null)
            {
                GameObject esGo = HeartlandComponentTracker.CreateGameObjectTracked("EventSystem", nameof(PlatformInputRouter), typeof(EventSystem));
                eventSystem = esGo.GetComponent<EventSystem>();
            }

            Type xruiType = FindType("UnityEngine.XR.Interaction.Toolkit.UI.XRUIInputModule");
            Component xrui = xruiType != null ? eventSystem.GetComponent(xruiType) : null;
            bool hasConfiguredXrui = xrui != null && HasValidPointAction(xrui);

            if (xrActive && hasConfiguredXrui)
            {
                if (xrui is Behaviour xruiBeh) xruiBeh.enabled = true;
                TrySetProperty(xrui, "enableXRInput", true);
                TrySetProperty(xrui, "enableMouseInput", true);
                TrySetProperty(xrui, "enableTouchInput", true);

#if ENABLE_INPUT_SYSTEM
                InputSystemUIInputModule std = eventSystem.GetComponent<InputSystemUIInputModule>();
                if (std != null)
                    HeartlandComponentTracker.SetBehaviourEnabledTracked(std, false, nameof(PlatformInputRouter));
#endif
                return;
            }

            if (xrui is Behaviour xrBeh)
                HeartlandComponentTracker.SetBehaviourEnabledTracked(xrBeh, false, nameof(PlatformInputRouter));

#if ENABLE_INPUT_SYSTEM
            InputSystemUIInputModule inputModule = eventSystem.GetComponent<InputSystemUIInputModule>();
            if (inputModule == null)
                inputModule = HeartlandComponentTracker.AddComponentTracked<InputSystemUIInputModule>(eventSystem.gameObject, nameof(PlatformInputRouter));
            inputModule.enabled = true;

            StandaloneInputModule legacy = eventSystem.GetComponent<StandaloneInputModule>();
            if (legacy != null)
                HeartlandComponentTracker.SetBehaviourEnabledTracked(legacy, false, nameof(PlatformInputRouter));
#else
            if (eventSystem.GetComponent<StandaloneInputModule>() == null)
                HeartlandComponentTracker.AddComponentTracked<StandaloneInputModule>(eventSystem.gameObject, nameof(PlatformInputRouter));
#endif
        }

        public static void EnsureWorldCanvasRaycasters(Canvas canvas, string sourceTag)
        {
            if (canvas == null) return;
            if (canvas.worldCamera == null)
                canvas.worldCamera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();

            if (canvas.GetComponent<GraphicRaycaster>() == null)
                HeartlandComponentTracker.AddComponentTracked<GraphicRaycaster>(canvas.gameObject, sourceTag);

            Type trackedType = FindType("UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster");
            if (trackedType != null && canvas.GetComponent(trackedType) == null)
                HeartlandComponentTracker.AddComponentTracked(canvas.gameObject, trackedType, sourceTag);
        }

        private static bool HasValidPointAction(Component xruiModule)
        {
            PropertyInfo prop = xruiModule.GetType().GetProperty("pointAction", BindingFlags.Public | BindingFlags.Instance);
            if (prop == null) return false;
            object val = prop.GetValue(xruiModule);
            return val != null && !val.Equals(null);
        }

        private static void TrySetProperty(object target, string propName, object value)
        {
            PropertyInfo prop = target.GetType().GetProperty(propName, BindingFlags.Public | BindingFlags.Instance);
            if (prop != null && prop.CanWrite)
                prop.SetValue(target, value);
        }

        public static Type FindType(string fullName)
        {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = asm.GetType(fullName);
                if (t != null) return t;
            }
            return null;
        }
    }
}
