using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Replaces SVImageControl's screen-pixel-only InverseTransformPoint logic so the
    /// Saturation/Value color picker works on Screen-Space Overlay, Screen-Space Camera,
    /// and World-Space Canvases (PC WebGL + WebVR/XR).
    /// </summary>
    public class WorldSpaceSVPicker : MonoBehaviour, IDragHandler, IPointerClickHandler, IPointerDownHandler
    {
        [SerializeField] private ColorPickerControl colorPicker;
        [SerializeField] private Image pickerHandle;

        private RectTransform rect;
        private RectTransform pickerRect;
        private Canvas rootCanvas;

        private void Awake()
        {
            rect = GetComponent<RectTransform>();
            rootCanvas = GetComponentInParent<Canvas>()?.rootCanvas;

            if (colorPicker == null)
                colorPicker = GetComponentInParent<ColorPickerControl>() ?? FindFirstObjectByType<ColorPickerControl>();

            if (pickerHandle == null)
            {
                // Auto-find the handle child Image if not assigned
                foreach (Image img in GetComponentsInChildren<Image>(true))
                {
                    if (img.gameObject != gameObject)
                    {
                        pickerHandle = img;
                        break;
                    }
                }
            }

            if (pickerHandle != null)
                pickerRect = pickerHandle.GetComponent<RectTransform>();

            // Disable legacy SVImageControl input callbacks so both don't fight.
            var legacy = GetComponent<SVImageControl>();
            if (legacy != null)
                legacy.enabled = false;
        }

        public void Configure(ColorPickerControl picker, Image handle)
        {
            if (picker != null) colorPicker = picker;
            if (handle != null)
            {
                pickerHandle = handle;
                pickerRect = handle.GetComponent<RectTransform>();
            }
        }

        public void OnPointerDown(PointerEventData eventData) => UpdateColor(eventData);
        public void OnPointerClick(PointerEventData eventData) => UpdateColor(eventData);
        public void OnDrag(PointerEventData eventData) => UpdateColor(eventData);

        private void UpdateColor(PointerEventData eventData)
        {
            if (rect == null || colorPicker == null) return;
            if (rootCanvas == null) rootCanvas = GetComponentInParent<Canvas>()?.rootCanvas;

            Vector2 localPoint;
            RenderMode mode = rootCanvas != null ? rootCanvas.renderMode : RenderMode.ScreenSpaceOverlay;

            if (mode == RenderMode.ScreenSpaceOverlay)
            {
                // Overlay canvases MUST pass null camera; passing Camera.main breaks coordinates.
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, null, out localPoint))
                    return;
            }
            else
            {
                var raycast = eventData.pointerCurrentRaycast;
                bool hitThisRect = raycast.isValid
                    && raycast.worldPosition != Vector3.zero
                    && raycast.gameObject != null
                    && raycast.gameObject.transform.IsChildOf(transform);

                if (hitThisRect)
                {
                    // Exact 3D hit point for VR/WebXR TrackedDeviceGraphicRaycaster & WorldSpace mouse
                    Vector3 local3D = rect.InverseTransformPoint(raycast.worldPosition);
                    localPoint = new Vector2(local3D.x, local3D.y);
                }
                else
                {
                    Camera eventCam = eventData.pressEventCamera != null
                        ? eventData.pressEventCamera
                        : (rootCanvas != null && rootCanvas.worldCamera != null ? rootCanvas.worldCamera : Camera.main);

                    if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, eventCam, out localPoint))
                        return;
                }
            }

            Rect r = rect.rect;
            float xNorm = Mathf.Clamp01(Mathf.InverseLerp(r.xMin, r.xMax, localPoint.x));
            float yNorm = Mathf.Clamp01(Mathf.InverseLerp(r.yMin, r.yMax, localPoint.y));

            if (pickerRect != null)
            {
                pickerRect.localPosition = new Vector2(
                    Mathf.Lerp(r.xMin, r.xMax, xNorm),
                    Mathf.Lerp(r.yMin, r.yMax, yNorm)
                );
            }

            if (pickerHandle != null)
                pickerHandle.color = Color.HSVToRGB(0f, 0f, 1f - yNorm);

            colorPicker.SetSV(xNorm, yNorm);
        }
    }
}
