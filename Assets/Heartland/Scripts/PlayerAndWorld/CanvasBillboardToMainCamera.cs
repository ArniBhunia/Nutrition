using UnityEngine;

namespace Heartland.World
{
    /// <summary>
    /// Rotates (and optionally moves) a World Space Canvas live while playing so it stays
    /// parallel/tangent to Main Camera's view plane (or points directly at the camera)
    /// across Desktop, WebGL, and VR/XR.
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
        [SerializeField] private Camera targetCamera;

        [Header("Orientation")]
        [SerializeField] private BillboardMode billboardMode = BillboardMode.ParallelToCamera;
        [SerializeField] private bool yAxisOnly = true;
        [SerializeField] private bool invertForwardForUnityUI = true;
        [SerializeField] private float turnSpeed = 10f;

        [Header("Live Position Movement (Optional)")]
        [SerializeField] private bool followCameraPosition = false;
        [SerializeField] private bool preservePlacedOffsetOnStart = true;
        [SerializeField] private Vector3 customCameraOffset = new Vector3(0f, -0.25f, 1.5f);
        [SerializeField] private bool horizontalFollowYawOnly = true;
        [SerializeField] private float positionFollowSpeed = 6f;

        [Header("Behavior")]
        [SerializeField] private bool onlyWhenWorldSpace = true;
        [SerializeField] private bool snapOnEnable = true;

        private Canvas cachedCanvas;
        private Vector3 capturedCameraSpaceOffset;
        private bool hasCapturedOffset;

        private void Awake() => cachedCanvas = GetComponent<Canvas>();

        private void Start()
        {
            CaptureOffsetFromCameraIfNeeded();
            if (snapOnEnable) SnapToCameraNow();
        }

        private void OnEnable()
        {
            if (snapOnEnable) SnapToCameraNow();
        }

        private void LateUpdate()
        {
            if (Application.isPlaying) UpdateLiveMovementAndRotation(instant: false);
        }

        public void Configure(BillboardMode mode = BillboardMode.ParallelToCamera, bool uprightYOnly = true, bool followPosition = false, float rotationSmoothing = 10f)
        {
            billboardMode = mode;
            yAxisOnly = uprightYOnly;
            followCameraPosition = followPosition;
            turnSpeed = rotationSmoothing;
        }

        [ContextMenu("Snap Parallel To Main Camera Now")]
        public void SnapToCameraNow() => UpdateLiveMovementAndRotation(instant: true);

        private void CaptureOffsetFromCameraIfNeeded()
        {
            if (hasCapturedOffset) return;
            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;

            capturedCameraSpaceOffset = preservePlacedOffsetOnStart
                ? Quaternion.Inverse(GetCameraBasisRotation(cam.transform, horizontalFollowYawOnly)) * (transform.position - cam.transform.position)
                : customCameraOffset;
            hasCapturedOffset = true;
        }

        private void UpdateLiveMovementAndRotation(bool instant)
        {
            if (onlyWhenWorldSpace)
            {
                if (cachedCanvas == null) cachedCanvas = GetComponent<Canvas>();
                if (cachedCanvas != null && cachedCanvas.renderMode != RenderMode.WorldSpace) return;
            }

            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;

            if (followCameraPosition && Application.isPlaying)
            {
                CaptureOffsetFromCameraIfNeeded();
                Vector3 localOffset = preservePlacedOffsetOnStart ? capturedCameraSpaceOffset : customCameraOffset;
                Vector3 desiredPos = cam.transform.position + (GetCameraBasisRotation(cam.transform, horizontalFollowYawOnly) * localOffset);

                transform.position = (instant || positionFollowSpeed <= 0f)
                    ? desiredPos
                    : Vector3.Lerp(transform.position, desiredPos, 1f - Mathf.Exp(-positionFollowSpeed * Time.unscaledDeltaTime));
            }

            Quaternion targetRot = ComputeTargetRotation(cam.transform);
            transform.rotation = (instant || turnSpeed <= 0f)
                ? targetRot
                : Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-turnSpeed * Time.unscaledDeltaTime));
        }

        private Quaternion ComputeTargetRotation(Transform camTransform)
        {
            if (billboardMode == BillboardMode.ParallelToCamera)
            {
                if (yAxisOnly)
                {
                    Vector3 camFwd = camTransform.forward; camFwd.y = 0f;
                    if (camFwd.sqrMagnitude < 0.0001f) { camFwd = camTransform.up; camFwd.y = 0f; }
                    if (camFwd.sqrMagnitude < 0.0001f) camFwd = Vector3.forward;
                    return Quaternion.LookRotation(invertForwardForUnityUI ? camFwd.normalized : -camFwd.normalized, Vector3.up);
                }
                return Quaternion.LookRotation(invertForwardForUnityUI ? camTransform.forward : -camTransform.forward, camTransform.up);
            }

            Vector3 toCamera = camTransform.position - transform.position;
            if (yAxisOnly) toCamera.y = 0f;
            if (toCamera.sqrMagnitude < 0.0001f) return transform.rotation;
            return Quaternion.LookRotation(invertForwardForUnityUI ? -toCamera.normalized : toCamera.normalized, Vector3.up);
        }

        private static Quaternion GetCameraBasisRotation(Transform camTransform, bool yawOnly)
        {
            if (!yawOnly) return camTransform.rotation;
            Vector3 fwd = camTransform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
            return Quaternion.LookRotation(fwd.normalized, Vector3.up);
        }
    }
}
