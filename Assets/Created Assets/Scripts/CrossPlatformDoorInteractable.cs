using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Makes any furniture door or drawer interactive in both PC Browser (mouse click) and WebVR/VR (XR ray select),
    /// even when the 3D mesh has no hinge Transform and its pivot is centered.
    /// Attach directly to the door/drawer mesh GameObject.
    /// </summary>
    public class CrossPlatformDoorInteractable : MonoBehaviour
    {
        public enum HingeMode
        {
            LeftEdge,
            RightEdge,
            BottomEdge,
            TopEdge,
            UseMeshPivot,
            SlideDrawer
        }

        [Header("Hinge / Motion")]
        [SerializeField] private HingeMode hingeMode = HingeMode.LeftEdge;
        [Tooltip("Degrees to swing open (negate e.g. -90 to swing the opposite direction).")]
        [SerializeField] private float openAngle = 90f;
        [SerializeField] private float openSpeed = 6f;

        [Header("Drawer Settings (Only for SlideDrawer mode)")]
        [SerializeField] private Vector3 slideLocalAxis = Vector3.forward;
        [SerializeField] private float slideDistance = 0.35f;

        [Header("Interaction")]
        [SerializeField] private float maxClickDistance = 8f;
        [SerializeField] private bool startOpen = false;

        [Header("Optional Audio & Events")]
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip openClip;
        [SerializeField] private AudioClip closeClip;
        public UnityEvent OnOpened;
        public UnityEvent OnClosed;

        private Transform motionPivot;
        private Quaternion closedLocalRot;
        private Quaternion openLocalRot;
        private Vector3 closedLocalPos;
        private Vector3 openLocalPos;

        private XRSimpleInteractable xrInteractable;
        private Collider targetCollider;
        private bool isOpen;
        private float currentLerp;
#if ENABLE_INPUT_SYSTEM
        private InputAction xrTriggerAction;
#endif

        public bool IsOpen => isOpen;

        private void Awake()
        {
            EnsureColliderAndXRInteractable();
            BuildRuntimeHingePivot();

            isOpen = startOpen;
            currentLerp = startOpen ? 1f : 0f;
            ApplyMotion(currentLerp);

#if ENABLE_INPUT_SYSTEM
            // Bind VR controller trigger alongside XRI selectEntered (often bound to Grip in Starter Assets).
            xrTriggerAction = new InputAction("XRDoorTrigger", InputActionType.Button);
            xrTriggerAction.AddBinding("<XRController>/{TriggerButton}");
            xrTriggerAction.AddBinding("<MetaAimHand>/indexPressed");
            xrTriggerAction.performed += OnXRTriggerPerformed;
#endif
        }

        private void OnEnable()
        {
            if (xrInteractable != null)
                xrInteractable.selectEntered.AddListener(OnXRSelectEntered);

#if ENABLE_INPUT_SYSTEM
            xrTriggerAction?.Enable();
#endif
        }

        private void OnDisable()
        {
            if (xrInteractable != null)
                xrInteractable.selectEntered.RemoveListener(OnXRSelectEntered);

#if ENABLE_INPUT_SYSTEM
            xrTriggerAction?.Disable();
#endif
        }

        private void OnDestroy()
        {
#if ENABLE_INPUT_SYSTEM
            if (xrTriggerAction != null)
            {
                xrTriggerAction.performed -= OnXRTriggerPerformed;
                xrTriggerAction.Dispose();
                xrTriggerAction = null;
            }
#endif
        }

        /// <summary>
        /// Ensures this door/drawer has a Collider and XRSimpleInteractable registered with XRI.
        /// </summary>
        private void EnsureColliderAndXRInteractable()
        {
            targetCollider = GetComponent<Collider>();
            if (targetCollider == null)
                targetCollider = AutoAddedComponentTracker.AddComponentTracked<BoxCollider>(gameObject, nameof(CrossPlatformDoorInteractable));

            xrInteractable = GetComponent<XRSimpleInteractable>();
            if (xrInteractable == null)
                xrInteractable = AutoAddedComponentTracker.AddComponentTracked<XRSimpleInteractable>(gameObject, nameof(CrossPlatformDoorInteractable));

            if (!xrInteractable.colliders.Contains(targetCollider))
            {
                xrInteractable.colliders.Add(targetCollider);
                // Toggle enabled so XRInteractionManager re-registers the collider list at runtime.
                xrInteractable.enabled = false;
                xrInteractable.enabled = true;
            }
        }

#if ENABLE_INPUT_SYSTEM
        private void OnXRTriggerPerformed(InputAction.CallbackContext _)
        {
            if (xrInteractable != null && xrInteractable.isHovered)
                Toggle();
        }
#endif

        /// <summary>
        /// Creates a runtime hinge pivot at the requested cabinet edge when a mesh has a centered pivot.
        /// </summary>
        private void BuildRuntimeHingePivot()
        {
            if (hingeMode == HingeMode.UseMeshPivot || hingeMode == HingeMode.SlideDrawer)
            {
                motionPivot = transform;
                closedLocalPos = motionPivot.localPosition;
                closedLocalRot = motionPivot.localRotation;

                if (hingeMode == HingeMode.SlideDrawer)
                {
                    Vector3 axis = slideLocalAxis.sqrMagnitude > 0.001f ? slideLocalAxis.normalized : Vector3.forward;
                    openLocalPos = closedLocalPos + axis * slideDistance;
                    openLocalRot = closedLocalRot;
                }
                else
                {
                    openLocalPos = closedLocalPos;
                    openLocalRot = closedLocalRot * Quaternion.Euler(0f, openAngle, 0f);
                }
                return;
            }

            // Align the hinge pivot to the parent furniture's axes (avoids Blender -90 X import rotation issues).
            Transform parent = transform.parent;
            Quaternion pivotWorldRot = parent != null ? parent.rotation : Quaternion.identity;

            GameObject pivotObj = new GameObject(name + "_HingePivot");
            motionPivot = pivotObj.transform;
            motionPivot.SetParent(parent, false);
            motionPivot.rotation = pivotWorldRot;
            motionPivot.localScale = Vector3.one;

            Bounds cabinetBounds = GetBoundsInSpace(motionPivot);
            Vector3 pivotLocalOffset = Vector3.zero;
            Vector3 hingeAxis = Vector3.up;

            switch (hingeMode)
            {
                case HingeMode.LeftEdge:
                    pivotLocalOffset = new Vector3(cabinetBounds.min.x, cabinetBounds.center.y, cabinetBounds.center.z);
                    hingeAxis = Vector3.up;
                    break;
                case HingeMode.RightEdge:
                    pivotLocalOffset = new Vector3(cabinetBounds.max.x, cabinetBounds.center.y, cabinetBounds.center.z);
                    hingeAxis = Vector3.up;
                    break;
                case HingeMode.BottomEdge:
                    pivotLocalOffset = new Vector3(cabinetBounds.center.x, cabinetBounds.min.y, cabinetBounds.center.z);
                    hingeAxis = Vector3.right;
                    break;
                case HingeMode.TopEdge:
                    pivotLocalOffset = new Vector3(cabinetBounds.center.x, cabinetBounds.max.y, cabinetBounds.center.z);
                    hingeAxis = Vector3.right;
                    break;
            }

            motionPivot.position = motionPivot.TransformPoint(pivotLocalOffset);

            // Reparent this door under the runtime hinge pivot preserving world transform
            transform.SetParent(motionPivot, true);

            closedLocalPos = motionPivot.localPosition;
            openLocalPos = closedLocalPos;
            closedLocalRot = motionPivot.localRotation;
            openLocalRot = closedLocalRot * Quaternion.AngleAxis(openAngle, hingeAxis);
        }

        private Bounds GetBoundsInSpace(Transform targetSpace)
        {
            if (TryGetComponent(out Renderer rend))
            {
                Bounds wb = rend.bounds;
                Vector3 c = wb.center;
                Vector3 e = wb.extents;
                Bounds result = new Bounds(targetSpace.InverseTransformPoint(c), Vector3.zero);
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 worldCorner = c + new Vector3(e.x * sx, e.y * sy, e.z * sz);
                    result.Encapsulate(targetSpace.InverseTransformPoint(worldCorner));
                }
                return result;
            }

            if (TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
                return mf.sharedMesh.bounds;

            return new Bounds(Vector3.zero, Vector3.one * 0.5f);
        }

        private void OnXRSelectEntered(SelectEnterEventArgs _) => Toggle();

        /// <summary>
        /// Invoked by AccessibilityTabManager when the player focuses the door via Tab and presses Enter/Spacebar.
        /// </summary>
        public void OnAccessibilityActivate() => Toggle();

        private void Update()
        {
            CheckDesktopClick();

            float targetLerp = isOpen ? 1f : 0f;
            if (!Mathf.Approximately(currentLerp, targetLerp))
            {
                currentLerp = Mathf.MoveTowards(currentLerp, targetLerp, Time.deltaTime * openSpeed);
                ApplyMotion(Mathf.SmoothStep(0f, 1f, currentLerp));
            }
        }

        /// <summary>
        /// Raycasts from the desktop/WebGL cursor while ignoring UI hits and trigger volumes.
        /// </summary>
        private void CheckDesktopClick()
        {
            if (Camera.main == null) return;

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame) return;
            Vector2 screenPos = Mouse.current.position.ReadValue();
#else
            if (!Input.GetMouseButtonDown(0)) return;
            Vector2 screenPos = Input.mousePosition;
#endif
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                return;

            Ray ray = Camera.main.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, maxClickDistance, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider == targetCollider || hit.collider.transform.IsChildOf(transform))
                    Toggle();
            }
        }

        /// <summary>
        /// Toggles open/closed state; can also be invoked via UnityEvents or keyboard accessibility.
        /// </summary>
        public void Toggle()
        {
            SetOpen(!isOpen);
        }

        public void SetOpen(bool open)
        {
            if (isOpen == open) return;
            isOpen = open;

            if (audioSource != null)
            {
                AudioClip clip = isOpen ? openClip : closeClip;
                if (clip != null) audioSource.PlayOneShot(clip);
            }

            if (isOpen) OnOpened?.Invoke();
            else OnClosed?.Invoke();
        }

        private void ApplyMotion(float t)
        {
            if (motionPivot == null) return;
            motionPivot.localPosition = Vector3.Lerp(closedLocalPos, openLocalPos, t);
            motionPivot.localRotation = Quaternion.Slerp(closedLocalRot, openLocalRot, t);
        }
    }
}
