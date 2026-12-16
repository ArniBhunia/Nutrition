using Heartland.Core;
using UnityEngine;
using UnityEngine.Events;

namespace Heartland.World
{
    /// <summary>
    /// Interactive furniture door/drawer across Desktop, VR/WebXR rays, and Keyboard ADA
    /// via WorldPointerInteractable, building a runtime edge hinge pivot when needed.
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
        private Quaternion closedLocalRot, openLocalRot;
        private Vector3 closedLocalPos, openLocalPos;
        private WorldPointerInteractable pointerInteractable;
        private bool isOpen;
        private float currentLerp;

        public bool IsOpen => isOpen;

        private void Awake()
        {
            pointerInteractable = GetComponent<WorldPointerInteractable>()
                ?? HeartlandComponentTracker.AddComponentTracked<WorldPointerInteractable>(gameObject, nameof(CrossPlatformDoorInteractable));
            pointerInteractable.Configure(WorldPointerInteractable.AutoColliderKind.BoxProp, maxClickDistance, ignoreOverUI: true, hitRoot: transform);

            BuildRuntimeHingePivot();
            isOpen = startOpen;
            currentLerp = startOpen ? 1f : 0f;
            ApplyMotion(currentLerp);
        }

        private void OnEnable() { if (pointerInteractable != null) pointerInteractable.Activated += Toggle; }
        private void OnDisable() { if (pointerInteractable != null) pointerInteractable.Activated -= Toggle; }

        private void Update()
        {
            float target = isOpen ? 1f : 0f;
            if (!Mathf.Approximately(currentLerp, target))
            {
                currentLerp = Mathf.MoveTowards(currentLerp, target, Time.deltaTime * openSpeed);
                ApplyMotion(Mathf.SmoothStep(0f, 1f, currentLerp));
            }
        }

        public void OnAccessibilityActivate() => Toggle();
        public void Toggle() => SetOpen(!isOpen);

        public void SetOpen(bool open)
        {
            if (isOpen == open) return;
            isOpen = open;
            if (audioSource != null && (isOpen ? openClip : closeClip) is AudioClip clip)
                audioSource.PlayOneShot(clip);
            if (isOpen) OnOpened?.Invoke();
            else OnClosed?.Invoke();
        }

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

            Transform parent = transform.parent;
            GameObject pivotObj = new GameObject(name + "_HingePivot");
            motionPivot = pivotObj.transform;
            motionPivot.SetParent(parent, false);
            motionPivot.rotation = parent != null ? parent.rotation : Quaternion.identity;
            motionPivot.localScale = Vector3.one;

            Bounds b = GetBoundsInSpace(motionPivot);
            Vector3 offset = Vector3.zero;
            Vector3 hingeAxis = Vector3.up;
            switch (hingeMode)
            {
                case HingeMode.LeftEdge: offset = new Vector3(b.min.x, b.center.y, b.center.z); hingeAxis = Vector3.up; break;
                case HingeMode.RightEdge: offset = new Vector3(b.max.x, b.center.y, b.center.z); hingeAxis = Vector3.up; break;
                case HingeMode.BottomEdge: offset = new Vector3(b.center.x, b.min.y, b.center.z); hingeAxis = Vector3.right; break;
                case HingeMode.TopEdge: offset = new Vector3(b.center.x, b.max.y, b.center.z); hingeAxis = Vector3.right; break;
            }

            motionPivot.position = motionPivot.TransformPoint(offset);
            transform.SetParent(motionPivot, true);

            closedLocalPos = motionPivot.localPosition;
            openLocalPos = closedLocalPos;
            closedLocalRot = motionPivot.localRotation;
            openLocalRot = closedLocalRot * Quaternion.AngleAxis(openAngle, hingeAxis);
        }

        private Bounds GetBoundsInSpace(Transform space)
        {
            if (TryGetComponent(out Renderer rend))
            {
                Bounds wb = rend.bounds;
                Bounds result = new Bounds(space.InverseTransformPoint(wb.center), Vector3.zero);
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    result.Encapsulate(space.InverseTransformPoint(wb.center + Vector3.Scale(wb.extents, new Vector3(sx, sy, sz))));
                return result;
            }
            if (TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null) return mf.sharedMesh.bounds;
            return new Bounds(Vector3.zero, Vector3.one * 0.5f);
        }

        private void ApplyMotion(float t)
        {
            if (motionPivot == null) return;
            motionPivot.localPosition = Vector3.Lerp(closedLocalPos, openLocalPos, t);
            motionPivot.localRotation = Quaternion.Slerp(closedLocalRot, openLocalRot, t);
        }
    }
}
