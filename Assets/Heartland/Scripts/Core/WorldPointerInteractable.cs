using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Heartland.Core
{
    /// <summary>
    /// Reusable cross-platform 3D interaction component handling:
    /// - Desktop mouse clicks (Physics raycast + EventSystem UI guard)
    /// - VR / WebXR controller rays (XRSimpleInteractable selectEntered + direct trigger action fallback)
    /// - Keyboard ADA activation (OnAccessibilityActivate from Tab navigation)
    /// Replaces duplicated raycast & XR trigger boilerplate across doors, dialogue, and carousel props.
    /// </summary>
    public class WorldPointerInteractable : MonoBehaviour, IPointerClickHandler
    {
        public enum AutoColliderKind
        {
            None = 0,
            CapsuleCharacter = 1,
            BoxProp = 2
        }

        [Header("Interaction Options")]
        [SerializeField] private float maxClickDistance = 100f;
        [SerializeField] private bool ignoreWhenPointerOverUI = true;
        [SerializeField] private AutoColliderKind autoColliderKind = AutoColliderKind.BoxProp;
        [SerializeField] private Transform hitRootOverride;
        [SerializeField] private bool logRayBlockers = true;

        [Header("Events")]
        public UnityEvent OnActivated;

        public event Action Activated;
        public event Action<bool> DesktopHoverChanged;

        private Collider targetCollider;
        private XRSimpleInteractable xrInteractable;
        private Func<bool> canActivatePredicate;
        private bool createXRSimpleInteractable = true;
        private int lastTriggerFrame = -1;
        private bool desktopPressHandledThisClick;
        private static readonly List<RaycastResult> uiRaycastCache = new List<RaycastResult>();
        private static readonly RaycastHit[] physicsHitCache = new RaycastHit[16];
        private static int cachedUiCheckFrame = -1;
        private static bool cachedUiCheckBlocked;
        private static GameObject cachedBlockingUiObject;
#if ENABLE_INPUT_SYSTEM
        private InputAction xrTriggerAction;
#endif

        public bool IsXRHovered => xrInteractable != null && xrInteractable.isHovered;
        public bool IsDesktopHovered { get; private set; }

        public void Configure(
            AutoColliderKind colliderKind,
            float clickDistance = 100f,
            bool ignoreOverUI = true,
            Transform hitRoot = null,
            Func<bool> activationGuard = null,
            bool ensureXRInteractable = true)
        {
            autoColliderKind = colliderKind;
            maxClickDistance = clickDistance;
            ignoreWhenPointerOverUI = ignoreOverUI;
            hitRootOverride = hitRoot;
            canActivatePredicate = activationGuard;
            createXRSimpleInteractable = ensureXRInteractable;
            EnsureColliderAndXRInteractable();
        }

        private void Awake()
        {
            EnsureColliderAndXRInteractable();

#if ENABLE_INPUT_SYSTEM
            xrTriggerAction = new InputAction("WorldPointerXRTrigger", InputActionType.Button);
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
            desktopPressHandledThisClick = false;
            SetDesktopHover(false);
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

        public void EnsureColliderAndXRInteractable()
        {
            Transform targetTransform = hitRootOverride != null ? hitRootOverride : transform;
            GameObject targetObj = targetTransform.gameObject;

            targetCollider = targetObj.GetComponent<Collider>();
            if (targetCollider == null)
                targetCollider = targetObj.GetComponentInChildren<Collider>();

            if (targetCollider == null && autoColliderKind != AutoColliderKind.None)
            {
                if (autoColliderKind == AutoColliderKind.CapsuleCharacter)
                {
                    CapsuleCollider cap = HeartlandComponentTracker.AddComponentTracked<CapsuleCollider>(targetObj, nameof(WorldPointerInteractable));
                    cap.center = new Vector3(0f, 0.9f, 0f);
                    cap.height = 1.8f;
                    cap.radius = 0.34f;
                    cap.isTrigger = false;
                    targetCollider = cap;
                }
                else
                {
                    targetCollider = HeartlandComponentTracker.AddComponentTracked<BoxCollider>(targetObj, nameof(WorldPointerInteractable));
                }
            }
            else if (autoColliderKind == AutoColliderKind.CapsuleCharacter &&
                     targetCollider is CapsuleCollider existingCap &&
                     existingCap.center == Vector3.zero &&
                     Mathf.Approximately(existingCap.height, 1f))
            {
                existingCap.center = new Vector3(0f, 0.9f, 0f);
                existingCap.height = 1.8f;
                existingCap.radius = Mathf.Max(existingCap.radius, 0.34f);
            }

            if (!createXRSimpleInteractable)
                return;

            xrInteractable = targetObj.GetComponent<XRSimpleInteractable>();
            if (xrInteractable == null)
                xrInteractable = HeartlandComponentTracker.AddComponentTracked<XRSimpleInteractable>(targetObj, nameof(WorldPointerInteractable));

            if (targetCollider != null && !xrInteractable.colliders.Contains(targetCollider))
            {
                xrInteractable.colliders.Add(targetCollider);
                xrInteractable.enabled = false;
                xrInteractable.enabled = true;
            }
        }

        private void Update()
        {
            UpdateDesktopPointerState();
        }

        private void UpdateDesktopPointerState()
        {
            if (XRSettings.isDeviceActive)
            {
                SetDesktopHover(false);
                return;
            }

            Camera cam = Camera.main;
            if (cam == null)
            {
                SetDesktopHover(false);
                return;
            }

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null)
            {
                desktopPressHandledThisClick = false;
                SetDesktopHover(false);
                return;
            }
            bool isLeftHeld = Mouse.current.leftButton.isPressed;
            bool leftDownThisFrame = Mouse.current.leftButton.wasPressedThisFrame;
            Vector2 screenPos = Mouse.current.position.ReadValue();
#else
            bool isLeftHeld = Input.GetMouseButton(0);
            bool leftDownThisFrame = Input.GetMouseButtonDown(0);
            Vector2 screenPos = Input.mousePosition;
#endif
            if (!isLeftHeld)
                desktopPressHandledThisClick = false;

            if (ignoreWhenPointerOverUI && IsPointerOverUGUICanvasCached(screenPos, out GameObject blockingUiObject))
            {
                SetDesktopHover(false);
                if (leftDownThisFrame)
                    LogIfTargetRayWasBlocked(cam.ScreenPointToRay(screenPos), blockingUiObject, null, -1f);
                return;
            }

            Ray ray = cam.ScreenPointToRay(screenPos);
            bool hasHit = TryGetClosestWorldHit(ray, cam, out RaycastHit hit);
            bool hitsSelf = hasHit && IsSelfColliderHit(hit.collider);

            SetDesktopHover(hitsSelf);

            if (leftDownThisFrame)
            {
                if (hitsSelf)
                {
                    desktopPressHandledThisClick = true;
                    Trigger();
                }
                else if (hasHit)
                {
                    LogIfTargetRayWasBlocked(ray, null, hit.collider, hit.distance);
                }
            }
        }

        private bool IsSelfColliderHit(Collider col)
        {
            if (col == null) return false;
            Transform root = hitRootOverride != null ? hitRootOverride : transform;
            return col == targetCollider || col.transform == root || col.transform.IsChildOf(root);
        }

        private void SetDesktopHover(bool hovered)
        {
            if (IsDesktopHovered == hovered) return;
            IsDesktopHovered = hovered;
            DesktopHoverChanged?.Invoke(hovered);
        }

        private static bool IsPointerOverUGUICanvasCached(Vector2 screenPos, out GameObject blockingUiObject)
        {
            if (cachedUiCheckFrame != Time.frameCount)
            {
                cachedUiCheckFrame = Time.frameCount;
                cachedUiCheckBlocked = IsPointerOverUGUICanvas(screenPos, out cachedBlockingUiObject);
            }
            blockingUiObject = cachedBlockingUiObject;
            return cachedUiCheckBlocked;
        }

        private bool TryGetClosestWorldHit(Ray ray, Camera cam, out RaycastHit closestHit)
        {
            closestHit = default;
            int hitCount = Physics.RaycastNonAlloc(ray, physicsHitCache, maxClickDistance, ~0, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            bool found = false;

            for (int i = 0; i < hitCount; i++)
            {
                Collider col = physicsHitCache[i].collider;
                if (col == null) continue;
                // Ignore the player rig's own collider/CharacterController when the camera sits behind or inside it.
                if (cam != null && cam.transform.IsChildOf(col.transform)) continue;

                if (physicsHitCache[i].distance < bestDist)
                {
                    bestDist = physicsHitCache[i].distance;
                    closestHit = physicsHitCache[i];
                    found = true;
                }
            }

            return found;
        }

        private void LogIfTargetRayWasBlocked(Ray ray, GameObject blockingUiObject, Collider blockingCollider, float blockerDistance)
        {
            if (!logRayBlockers || targetCollider == null) return;
            if (canActivatePredicate != null && !canActivatePredicate()) return;
            if (!targetCollider.Raycast(ray, out RaycastHit selfHit, maxClickDistance)) return;

            if (blockingUiObject != null)
            {
                Canvas parentCanvas = blockingUiObject.GetComponentInParent<Canvas>();
                string canvasName = parentCanvas != null ? parentCanvas.name : "None";
                Debug.LogWarning($"[WorldPointerInteractable] Click aimed at '{name}' (dist {selfHit.distance:F2}m) was blocked by UI '{blockingUiObject.name}' (Canvas: '{canvasName}').", blockingUiObject);
            }
            else if (blockingCollider != null)
            {
                Debug.LogWarning($"[WorldPointerInteractable] Click aimed at '{name}' (dist {selfHit.distance:F2}m) was blocked by Collider '{blockingCollider.name}' on Layer '{LayerMask.LayerToName(blockingCollider.gameObject.layer)}' (dist {blockerDistance:F2}m).", blockingCollider);
            }
        }

        private static bool IsPointerOverUGUICanvas(Vector2 screenPos, out GameObject blockingUiObject)
        {
            blockingUiObject = null;
            if (EventSystem.current == null) return false;
            var pointerData = new PointerEventData(EventSystem.current) { position = screenPos };
            uiRaycastCache.Clear();
            EventSystem.current.RaycastAll(pointerData, uiRaycastCache);
            for (int i = 0; i < uiRaycastCache.Count; i++)
            {
                GameObject hitObj = uiRaycastCache[i].gameObject;
                if (hitObj == null) continue;
                Graphic g = hitObj.GetComponent<Graphic>();
                if (g == null || !g.raycastTarget || g.color.a <= 0.005f) continue;

                CanvasGroup[] groups = hitObj.GetComponentsInParent<CanvasGroup>(false);
                bool invisibleOrNonBlockingGroup = false;
                for (int c = 0; c < groups.Length; c++)
                {
                    if (groups[c].alpha <= 0.005f || !groups[c].blocksRaycasts)
                    {
                        invisibleOrNonBlockingGroup = true;
                        break;
                    }
                }
                if (invisibleOrNonBlockingGroup) continue;

                blockingUiObject = hitObj;
                return true;
            }
            return false;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData != null && eventData.button == PointerEventData.InputButton.Left)
            {
                // Desktop mouse clicks are already fired on press in CheckDesktopPointerClick; skip the paired mouse-up OnPointerClick.
                if (desktopPressHandledThisClick) return;
                Trigger();
            }
        }

#if ENABLE_INPUT_SYSTEM
        private void OnXRTriggerPerformed(InputAction.CallbackContext _)
        {
            if (IsXRHovered)
                Trigger();
        }
#endif

        private void OnXRSelectEntered(SelectEnterEventArgs _) => Trigger();

        /// <summary>
        /// Called automatically by AccessibilityTabManager on Enter / Spacebar.
        /// </summary>
        public void OnAccessibilityActivate() => Trigger();

        public void Trigger()
        {
            if (!enabled || !gameObject.activeInHierarchy) return;
            if (lastTriggerFrame == Time.frameCount) return;
            if (canActivatePredicate != null && !canActivatePredicate()) return;

            lastTriggerFrame = Time.frameCount;
            Activated?.Invoke();
            OnActivated?.Invoke();
        }
    }
}
