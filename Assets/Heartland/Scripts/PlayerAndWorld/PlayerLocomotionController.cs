using System.Collections.Generic;
using Heartland.Accessibility;
using Heartland.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Heartland.World
{
    /// <summary>
    /// Focused player locomotion & camera controller meant for XR Origin (or desktop player rig).
    /// Extracted cleanly from HouseCustomizerAutoSetup:
    /// - Synchronizes XRI Move/Teleportation/Grab/Jump/Gravity providers with PC WASD + Look + Jump
    /// - Enforces CharacterController.stepOffset (~0.2m) so players don't climb onto furniture
    /// - Supports disabling movement, PC look rotation, and PC/VR jumping independently.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerLocomotionController : MonoBehaviour
    {
        private const string TrackerTag = nameof(PlayerLocomotionController);

        [Header("Rig Reference (Defaults To This Transform)")]
        [SerializeField] private Transform playerRig;

        [Header("Movement, Camera & Jump Toggles")]
        [SerializeField] private bool disablePlayerMovement = false;
        [SerializeField] private bool disablePCCameraMovement = false;
        [SerializeField] private bool disableVRJumping = true;
        [SerializeField] private bool disablePCJumping = true;

        [Header("PC Browser Movement, Collision & Jump")]
        [SerializeField] private bool enablePCBrowserControls = true;
        [SerializeField] private float pcLookSensitivity = 0.18f;
        [SerializeField] private float pcMoveSpeed = 2.2f;
        [SerializeField] private float pcJumpHeight = 1.0f;
        [SerializeField] private float pcGravity = 9.81f;
        [SerializeField] private bool overrideStepOffset = true;
        [Range(0.02f, 0.5f)] [SerializeField] private float maxStepOffset = 0.2f;
        [SerializeField] private float fallbackCollisionRadius = 0.28f;
        [SerializeField] private LayerMask wallCollisionMask = ~0;

        private CharacterController playerCC;
        private AccessibilityTabManager accessibilityTabManager;
        private Behaviour gravityProviderBehaviour;
        private bool originalGravityEnabled;

        private readonly List<Behaviour> vrMoveBehaviours = new List<Behaviour>();
        private readonly List<GameObject> vrMoveObjects = new List<GameObject>();
        private readonly List<Behaviour> vrJumpBehaviours = new List<Behaviour>();
        private readonly List<GameObject> vrJumpObjects = new List<GameObject>();

        private float pcYaw;
        private float pcPitch;
        private float pcVerticalVelocity;
        private bool pcLookInitialized;
        private bool pcCameraFixedOverrideActive;
        private bool savedPCCamLocalPose;
        private Vector3 savedCamLocalPos;
        private Quaternion savedCamLocalRot;
        private bool? lastXRState;
        private bool lastDisabledMove;
        private bool lastDisabledJump;
        private float lastAppliedStepOffset = -1f;

        public bool IsPlayerMovementDisabled => disablePlayerMovement;
        public bool IsPCCameraMovementDisabled => disablePCCameraMovement;
        public bool IsVRJumpingDisabled => disableVRJumping;
        public bool IsPCJumpingDisabled => disablePCJumping;
        public float MaxStepOffset => maxStepOffset;

        private void Awake()
        {
            if (playerRig == null) playerRig = transform;
            playerCC = playerRig.GetComponent<CharacterController>() ?? playerRig.GetComponentInChildren<CharacterController>();
            accessibilityTabManager = FindFirstObjectByType<AccessibilityTabManager>();

            CacheXRLocomotionReferences();
            ApplyStepOffset();
            ApplyLocomotionToggles(force: true);
        }

        private void Start()
        {
            if (!XRSettings.isDeviceActive)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private void LateUpdate()
        {
            if (lastXRState != XRSettings.isDeviceActive)
                SyncGravityProviderForPlatform();

            if (lastDisabledMove != disablePlayerMovement || lastDisabledJump != disableVRJumping)
                ApplyLocomotionToggles(force: false);

            if (overrideStepOffset && !Mathf.Approximately(lastAppliedStepOffset, maxStepOffset))
                ApplyStepOffset();

            if (enablePCBrowserControls && !XRSettings.isDeviceActive)
                UpdatePCBrowserLookAndMove();
        }

        public void SetPlayerMovementDisabled(bool disabled)
        {
            disablePlayerMovement = disabled;
            ApplyLocomotionToggles(force: true);
        }

        public void SetPCCameraMovementDisabled(bool disabled) => disablePCCameraMovement = disabled;

        /// <summary>
        /// Desktop-only fixed camera framing for stations/tasks without touching VR HMD tracking.
        /// Pass fixedCameraPose (an oriented Transform in the scene) and/or lookAtTarget.
        /// </summary>
        public void SetPCCameraFixedLook(Transform fixedCameraPose, Transform lookAtTarget = null, bool lockLookAndMove = true)
        {
            if (XRSettings.isDeviceActive) return;

            Camera cam = Camera.main;
            Transform rig = playerRig != null ? playerRig : transform;
            if (cam == null) return;

            if (!pcCameraFixedOverrideActive)
            {
                savedCamLocalPos = cam.transform.localPosition;
                savedCamLocalRot = cam.transform.localRotation;
                savedPCCamLocalPose = true;
            }

            pcCameraFixedOverrideActive = true;
            if (lockLookAndMove)
            {
                disablePCCameraMovement = true;
                SetPlayerMovementDisabled(true);
            }

            if (fixedCameraPose != null)
            {
                cam.transform.SetPositionAndRotation(fixedCameraPose.position, fixedCameraPose.rotation);
                if (lookAtTarget != null)
                    cam.transform.LookAt(lookAtTarget.position, Vector3.up);
            }
            else if (lookAtTarget != null)
            {
                Vector3 toTarget = lookAtTarget.position - cam.transform.position;
                if (toTarget.sqrMagnitude > 0.0001f)
                {
                    if (cam.transform != rig)
                    {
                        Vector3 flat = new Vector3(toTarget.x, 0f, toTarget.z);
                        if (flat.sqrMagnitude > 0.0001f)
                            rig.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
                        cam.transform.rotation = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
                    }
                    else
                    {
                        rig.rotation = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
                    }
                }
            }

            SyncLookAnglesFromRig();
        }

        public void ClearPCCameraFixedLook(bool restoreCameraLocalPose = true, bool unlockLook = true)
        {
            if (!pcCameraFixedOverrideActive) return;
            pcCameraFixedOverrideActive = false;

            if (!XRSettings.isDeviceActive && restoreCameraLocalPose && savedPCCamLocalPose && Camera.main != null)
            {
                Camera cam = Camera.main;
                Transform rig = playerRig != null ? playerRig : transform;
                if (cam.transform != rig)
                    cam.transform.SetLocalPositionAndRotation(savedCamLocalPos, savedCamLocalRot);
            }
            savedPCCamLocalPose = false;

            if (unlockLook)
                disablePCCameraMovement = false;

            SyncLookAnglesFromRig();
        }

        public void SetVRJumpingDisabled(bool disabled)
        {
            disableVRJumping = disabled;
            ApplyLocomotionToggles(force: true);
        }

        public void SetPCJumpingDisabled(bool disabled) => disablePCJumping = disabled;

        public void SyncLookAnglesFromRig()
        {
            pcLookInitialized = false;
            pcVerticalVelocity = 0f;
        }

        public void ApplyStepOffset()
        {
            if (!overrideStepOffset || playerCC == null) return;
            playerCC.stepOffset = Mathf.Min(maxStepOffset, Mathf.Max(0.02f, playerCC.height - 0.05f));
            lastAppliedStepOffset = maxStepOffset;
        }

        private void CacheXRLocomotionReferences()
        {
            vrMoveBehaviours.Clear(); vrMoveObjects.Clear();
            vrJumpBehaviours.Clear(); vrJumpObjects.Clear();
            gravityProviderBehaviour = null;
            if (playerRig == null) return;

            foreach (Behaviour beh in playerRig.GetComponentsInChildren<Behaviour>(true))
            {
                if (beh == null) continue;
                string typeName = beh.GetType().Name;
                if (typeName == "GravityProvider") { gravityProviderBehaviour = beh; originalGravityEnabled = beh.enabled; }
                else if (typeName == "JumpProvider") vrJumpBehaviours.Add(beh);
                else if (typeName is "ContinuousMoveProvider" or "DynamicMoveProvider" or "TeleportationProvider" or "GrabMoveProvider")
                    vrMoveBehaviours.Add(beh);
            }

            foreach (Transform t in playerRig.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;
                if (t.name == "Jump") vrJumpObjects.Add(t.gameObject);
                else if (t.name is "Move" or "Teleportation" or "Grab Move" or "Climb Teleport") vrMoveObjects.Add(t.gameObject);
            }

            SyncGravityProviderForPlatform();
        }

        private void SyncGravityProviderForPlatform()
        {
            lastXRState = XRSettings.isDeviceActive;
            if (gravityProviderBehaviour == null) return;

            if (!XRSettings.isDeviceActive && enablePCBrowserControls)
                HeartlandComponentTracker.SetBehaviourEnabledTracked(gravityProviderBehaviour, false, TrackerTag);
            else
                gravityProviderBehaviour.enabled = originalGravityEnabled;
        }

        private void ApplyLocomotionToggles(bool force)
        {
            if (!force && lastDisabledMove == disablePlayerMovement && lastDisabledJump == disableVRJumping) return;
            lastDisabledMove = disablePlayerMovement;
            lastDisabledJump = disableVRJumping;

            bool allowVRMove = !disablePlayerMovement;
            foreach (Behaviour b in vrMoveBehaviours)
            {
                if (b == null) continue;
                if (!allowVRMove) HeartlandComponentTracker.SetBehaviourEnabledTracked(b, false, TrackerTag);
                else b.enabled = true;
            }
            foreach (GameObject go in vrMoveObjects) if (go != null) go.SetActive(allowVRMove);

            bool allowJump = !disableVRJumping && !disablePlayerMovement;
            foreach (Behaviour b in vrJumpBehaviours)
            {
                if (b == null) continue;
                if (!allowJump) HeartlandComponentTracker.SetBehaviourEnabledTracked(b, false, TrackerTag);
                else b.enabled = true;
            }
            foreach (GameObject go in vrJumpObjects) if (go != null) go.SetActive(allowJump);
        }

        private void UpdatePCBrowserLookAndMove()
        {
            Transform rig = playerRig != null ? playerRig : (Camera.main != null ? Camera.main.transform : null);
            if (rig == null) return;

            if (!pcLookInitialized)
            {
                Vector3 e = rig.eulerAngles;
                pcYaw = e.y;
                pcPitch = e.x > 180f ? e.x - 360f : e.x;
                pcLookInitialized = true;
            }

            bool rightHeld = false, jumpPressed = false;
            Vector2 lookDelta = Vector2.zero, moveInput = Vector2.zero;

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

            if (!disablePCCameraMovement && !pcCameraFixedOverrideActive && rightHeld)
            {
                pcYaw += lookDelta.x * pcLookSensitivity;
                pcPitch = Mathf.Clamp(pcPitch - lookDelta.y * pcLookSensitivity, -65f, 65f);

                Camera cam = Camera.main;
                if (cam != null && cam.transform != rig)
                {
                    rig.rotation = Quaternion.Euler(0f, pcYaw, 0f);
                    cam.transform.localRotation = Quaternion.Euler(pcPitch, 0f, 0f);
                }
                else rig.rotation = Quaternion.Euler(pcPitch, pcYaw, 0f);
            }

            bool canMove = !disablePlayerMovement;
            bool canJump = canMove && !disablePCJumping && !IsUIBlockingJump();
            MovePCWithCollisions(rig, canMove ? moveInput : Vector2.zero, canJump && jumpPressed);
        }

        private bool IsUIBlockingJump()
        {
            if (accessibilityTabManager != null && accessibilityTabManager.HasFocusedItem) return true;
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null)
                if (EventSystem.current.currentSelectedGameObject.GetComponent<TMP_InputField>()?.isFocused == true) return true;
            return false;
        }

        private void MovePCWithCollisions(Transform rig, Vector2 moveInput, bool jumpRequested)
        {
            Vector3 horizontalStep = Vector3.zero;
            if (moveInput.sqrMagnitude > 0.01f)
            {
                Vector3 fwd = rig.forward; fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.0001f && Camera.main != null) fwd = Camera.main.transform.forward;
                fwd.y = 0f; fwd.Normalize();

                Vector3 right = rig.right; right.y = 0f;
                if (right.sqrMagnitude < 0.0001f && Camera.main != null) right = Camera.main.transform.right;
                right.y = 0f; right.Normalize();

                horizontalStep = (fwd * moveInput.y + right * moveInput.x).normalized * (pcMoveSpeed * Time.deltaTime);
            }

            if (playerCC != null && playerCC.enabled)
            {
                if (playerCC.isGrounded)
                {
                    if (pcVerticalVelocity < 0f) pcVerticalVelocity = -1f;
                    if (jumpRequested) pcVerticalVelocity = Mathf.Sqrt(2f * pcGravity * Mathf.Max(0.1f, pcJumpHeight));
                }
                else pcVerticalVelocity -= pcGravity * Time.deltaTime;

                Vector3 motion = horizontalStep;
                motion.y = pcVerticalVelocity * Time.deltaTime;
                playerCC.Move(motion);
                return;
            }

            float dist = horizontalStep.magnitude;
            if (dist <= 0.0001f) return;

            Vector3 p1 = rig.position + Vector3.up * (fallbackCollisionRadius + 0.1f);
            Vector3 p2 = rig.position + Vector3.up * 1.6f;

            if (Physics.CapsuleCast(p1, p2, fallbackCollisionRadius, horizontalStep / dist, out RaycastHit hit, dist + 0.05f, wallCollisionMask, QueryTriggerInteraction.Ignore))
            {
                Vector3 slide = Vector3.ProjectOnPlane(horizontalStep, hit.normal);
                slide.y = 0f;
                if (slide.magnitude > 0.0001f && !Physics.CapsuleCast(p1, p2, fallbackCollisionRadius, slide.normalized, slide.magnitude + 0.05f, wallCollisionMask, QueryTriggerInteraction.Ignore))
                    rig.position += slide;
            }
            else rig.position += horizontalStep;
        }
    }
}
