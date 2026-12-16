using UnityEngine;

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Rotates (and optionally moves) a World Space Canvas live while playing so it stays
    /// parallel/tangent to Main Camera's view plane (or points directly at the camera)
    /// on Desktop, WebGL, and VR/XR. Attach to Subtitle Canvas, Customizer Canvas, etc.
    /// </summary>
    [DisallowMultipleComponent]
    public class CanvasBillboardToMainCamera : MonoBehaviour
    {
        public enum BillboardMode
        {
            ParallelToCamera = 0,
            PointAtCameraPosition = 1
        }

        [Header("Target Camera")]
        [Tooltip("Optional override camera. Leave empty to automatically follow Camera.main.")]
        [SerializeField] private Camera targetCamera;

        [Header("Orientation (Parallel / Tangent To Camera)")]
        [SerializeField] private BillboardMode billboardMode = BillboardMode.ParallelToCamera;
        [Tooltip("Keeps the Canvas upright by turning only around the world Y axis.")]
        [SerializeField] private bool yAxisOnly = true;
        [Tooltip("Unity UI Canvases face -Z on their front side. Keep checked so text reads facing the viewer.")]
        [SerializeField] private bool invertForwardForUnityUI = true;
        [Tooltip("Higher values rotate faster during play. Set 0 for instant tracking every frame.")]
        [SerializeField] private float turnSpeed = 10f;

        [Header("Live Position Movement (Optional)")]
        [Tooltip("When enabled, smoothly moves the Canvas live to maintain its offset relative to Main Camera while playing.")]
        [SerializeField] private bool followCameraPosition = false;
        [Tooltip("Automatically captures the initial offset from Main Camera on Start instead of using customCameraOffset.")]
        [SerializeField] private bool preservePlacedOffsetOnStart = true;
        [SerializeField] private Vector3 customCameraOffset = new Vector3(0f, -0.25f, 1.5f);
        [Tooltip("Keep follow offset horizontal around Camera yaw so looking up/down doesn't swing the UI vertically.")]
        [SerializeField] private bool horizontalFollowYawOnly = true;
        [SerializeField] private float positionFollowSpeed = 6f;

        [Header("Behavior")]
        [Tooltip("Only rotate/follow when attached Canvas is in WorldSpace mode.")]
        [SerializeField] private bool onlyWhenWorldSpace = true;
        [SerializeField] private bool snapOnEnable = true;

        private Canvas cachedCanvas;
        private Vector3 capturedCameraSpaceOffset;
        private bool hasCapturedOffset;

        private void Awake()
        {
            cachedCanvas = GetComponent<Canvas>();
        }

        private void Start()
        {
            CaptureOffsetFromCameraIfNeeded();
            if (snapOnEnable)
                SnapToCameraNow();
        }

        private void OnEnable()
        {
            if (snapOnEnable)
                SnapToCameraNow();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            UpdateLiveMovementAndRotation(instant: false);
        }

        /// <summary>
        /// Configures live billboard orientation and optional live camera-relative movement.
        /// </summary>
        public void Configure(
            BillboardMode mode = BillboardMode.ParallelToCamera,
            bool uprightYOnly = true,
            bool followPosition = false,
            float rotationSmoothing = 10f)
        {
            billboardMode = mode;
            yAxisOnly = uprightYOnly;
            followCameraPosition = followPosition;
            turnSpeed = rotationSmoothing;
        }

        /// <summary>
        /// Immediately aligns the Canvas parallel to the active camera.
        /// </summary>
        [ContextMenu("Snap Parallel To Main Camera Now")]
        public void SnapToCameraNow()
        {
            UpdateLiveMovementAndRotation(instant: true);
        }

        private void CaptureOffsetFromCameraIfNeeded()
        {
            if (hasCapturedOffset) return;

            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;

            if (preservePlacedOffsetOnStart)
            {
                Quaternion camBasis = GetCameraBasisRotation(cam.transform, horizontalFollowYawOnly);
                capturedCameraSpaceOffset = Quaternion.Inverse(camBasis) * (transform.position - cam.transform.position);
            }
            else
            {
                capturedCameraSpaceOffset = customCameraOffset;
            }

            hasCapturedOffset = true;
        }

        private void UpdateLiveMovementAndRotation(bool instant)
        {
            if (onlyWhenWorldSpace)
            {
                if (cachedCanvas == null) cachedCanvas = GetComponent<Canvas>();
                if (cachedCanvas != null && cachedCanvas.renderMode != RenderMode.WorldSpace)
                    return;
            }

            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;

            if (followCameraPosition && Application.isPlaying)
            {
                CaptureOffsetFromCameraIfNeeded();
                Vector3 localOffset = preservePlacedOffsetOnStart ? capturedCameraSpaceOffset : customCameraOffset;
                Quaternion camBasis = GetCameraBasisRotation(cam.transform, horizontalFollowYawOnly);
                Vector3 desiredPos = cam.transform.position + (camBasis * localOffset);

                if (instant || positionFollowSpeed <= 0f)
                {
                    transform.position = desiredPos;
                }
                else
                {
                    float pt = 1f - Mathf.Exp(-positionFollowSpeed * Time.unscaledDeltaTime);
                    transform.position = Vector3.Lerp(transform.position, desiredPos, pt);
                }
            }

            Quaternion targetRot = ComputeTargetRotation(cam.transform);
            if (instant || turnSpeed <= 0f)
            {
                transform.rotation = targetRot;
            }
            else
            {
                float rt = 1f - Mathf.Exp(-turnSpeed * Time.unscaledDeltaTime);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, rt);
            }
        }

        private Quaternion ComputeTargetRotation(Transform camTransform)
        {
            if (billboardMode == BillboardMode.ParallelToCamera)
            {
                if (yAxisOnly)
                {
                    Vector3 camFwd = camTransform.forward;
                    camFwd.y = 0f;
                    if (camFwd.sqrMagnitude < 0.0001f)
                    {
                        camFwd = camTransform.up;
                        camFwd.y = 0f;
                    }
                    if (camFwd.sqrMagnitude < 0.0001f)
                        camFwd = Vector3.forward;

                    Vector3 dir = invertForwardForUnityUI ? camFwd.normalized : -camFwd.normalized;
                    return Quaternion.LookRotation(dir, Vector3.up);
                }
                else
                {
                    Vector3 dir = invertForwardForUnityUI ? camTransform.forward : -camTransform.forward;
                    return Quaternion.LookRotation(dir, camTransform.up);
                }
            }
            else
            {
                Vector3 toCamera = camTransform.position - transform.position;
                if (yAxisOnly)
                    toCamera.y = 0f;

                if (toCamera.sqrMagnitude < 0.0001f)
                    return transform.rotation;

                Vector3 lookDir = invertForwardForUnityUI ? -toCamera.normalized : toCamera.normalized;
                return Quaternion.LookRotation(lookDir, Vector3.up);
            }
        }

        private static Quaternion GetCameraBasisRotation(Transform camTransform, bool yawOnly)
        {
            if (!yawOnly)
                return camTransform.rotation;

            Vector3 fwd = camTransform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.0001f)
                fwd = Vector3.forward;
            return Quaternion.LookRotation(fwd.normalized, Vector3.up);
        }
    }
}
