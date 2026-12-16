using System.Collections.Generic;
using Heartland.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Heartland.Accessibility
{
    /// <summary>
    /// Handles Tab / Shift+Tab cycling, Enter / Spacebar activation, Slider arrow keys,
    /// ScrollRect centering, visible focus outline, and automatic runtime UI tagging.
    /// </summary>
    public class AccessibilityTabManager : MonoBehaviour
    {
        [Header("Tab Navigation")]
        public List<AccessibleObject> navigableItems = new List<AccessibleObject>();

        [Header("ADA Auto-Discovery (Static + Runtime UI)")]
        public bool autoAttachToUIControls = true;
        public bool autoDiscoverNavigableItems = true;
        public bool autoCreateFocusIndicator = true;

        [Header("Global Focus Indicator")]
        public RectTransform sharedFocusIndicator;
        public Vector2 focusPadding = new Vector2(10f, 10f);

        private int currentTabIndex = -1;
        private AccessibleObject currentFocusedItem;
        private Transform originalIndicatorParent;
        private float nextRuntimeScanTime;

        public bool HasFocusedItem => currentFocusedItem != null && currentFocusedItem.gameObject.activeInHierarchy;
        public AccessibleObject CurrentFocusedItem => currentFocusedItem;

        private void Start()
        {
            if (sharedFocusIndicator == null && autoCreateFocusIndicator)
                CreateFallbackFocusIndicator();

            if (sharedFocusIndicator != null)
            {
                originalIndicatorParent = sharedFocusIndicator.parent;
                sharedFocusIndicator.gameObject.SetActive(false);
            }

            RefreshNavigableItems();
        }

        private void Update()
        {
            HandleTabNavigation();
            HandleKeyboardActivation();
        }

        public void RefreshNavigableItems()
        {
            if (autoAttachToUIControls)
            {
                Selectable[] selectables = FindObjectsByType<Selectable>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (Selectable sel in selectables)
                {
                    if (sel == null || sel.GetComponent<AccessibleObject>() != null) continue;
                    if (IsHandledSelectable(sel))
                    {
                        AccessibleObject added = HeartlandComponentTracker.AddComponentTracked<AccessibleObject>(sel.gameObject, nameof(AccessibilityTabManager));
                        added.InferMetadataIfMissing();
                    }
                }
            }

            if (!autoDiscoverNavigableItems) return;

            navigableItems.RemoveAll(item => item == null);
            AccessibleObject[] allAccessible = FindObjectsByType<AccessibleObject>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            var discovered = new List<AccessibleObject>();
            foreach (AccessibleObject item in allAccessible)
            {
                if (item != null && !navigableItems.Contains(item))
                    discovered.Add(item);
            }

            discovered.Sort(CompareScreenOrHierarchyOrder);
            navigableItems.AddRange(discovered);
        }

        private static bool IsHandledSelectable(Selectable sel) =>
            sel is Button || sel is Toggle || sel is Slider || sel is TMP_Dropdown || sel is TMP_InputField;

        private static int CompareScreenOrHierarchyOrder(AccessibleObject a, AccessibleObject b)
        {
            Vector3 posA = a.transform.position;
            Vector3 posB = b.transform.position;
            int yCmp = posB.y.CompareTo(posA.y);
            if (Mathf.Abs(posB.y - posA.y) > 0.05f && yCmp != 0) return yCmp;
            return posA.x.CompareTo(posB.x);
        }

        public void SetSilentTabIndex(AccessibleObject target)
        {
            if (navigableItems == null || navigableItems.Count == 0) return;
            int index = navigableItems.IndexOf(target);
            if (index == -1) return;

            currentTabIndex = index;
            ClearFocus();
        }

        private void HandleTabNavigation()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current == null || !Keyboard.current.tabKey.wasPressedThisFrame) return;
            bool shiftPressed = Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed;
#else
            if (!Input.GetKeyDown(KeyCode.Tab)) return;
            bool shiftPressed = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#endif
            if (Time.unscaledTime >= nextRuntimeScanTime && (autoAttachToUIControls || autoDiscoverNavigableItems))
            {
                nextRuntimeScanTime = Time.unscaledTime + 0.5f;
                RefreshNavigableItems();
            }

            if (navigableItems == null || navigableItems.Count == 0) return;
            if (currentTabIndex < 0 || currentTabIndex >= navigableItems.Count)
                currentTabIndex = shiftPressed ? 0 : -1;

            int startIndex = Mathf.Clamp(currentTabIndex, 0, navigableItems.Count - 1);
            AccessibleObject targetItem = null;
            int safety = navigableItems.Count;

            while (safety-- > 0)
            {
                currentTabIndex = shiftPressed
                    ? (currentTabIndex - 1 + navigableItems.Count) % navigableItems.Count
                    : (currentTabIndex + 1) % navigableItems.Count;

                AccessibleObject candidate = navigableItems[currentTabIndex];
                if (IsFocusable(candidate))
                {
                    targetItem = candidate;
                    break;
                }

                if (currentTabIndex == startIndex) break;
            }

            if (targetItem != null && IsFocusable(targetItem))
                FocusTarget(targetItem);
        }

        private static bool IsFocusable(AccessibleObject item)
        {
            if (item == null || !item.gameObject.activeInHierarchy) return false;
            Selectable sel = item.GetComponent<Selectable>();
            return sel == null || sel.IsInteractable();
        }

        private void HandleKeyboardActivation()
        {
            if (currentFocusedItem == null || !currentFocusedItem.gameObject.activeInHierarchy) return;

#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current == null) return;
            bool enterPressed = Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame;
            bool spacePressed = Keyboard.current.spaceKey.wasPressedThisFrame;
            bool leftPressed = Keyboard.current.leftArrowKey.wasPressedThisFrame;
            bool rightPressed = Keyboard.current.rightArrowKey.wasPressedThisFrame;
            bool escapePressed = Keyboard.current.escapeKey.wasPressedThisFrame;
#else
            bool enterPressed = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            bool spacePressed = Input.GetKeyDown(KeyCode.Space);
            bool leftPressed = Input.GetKeyDown(KeyCode.LeftArrow);
            bool rightPressed = Input.GetKeyDown(KeyCode.RightArrow);
            bool escapePressed = Input.GetKeyDown(KeyCode.Escape);
#endif
            if (escapePressed)
            {
                ClearFocus();
                return;
            }

            Slider slider = currentFocusedItem.GetComponent<Slider>();
            if (slider != null && slider.IsInteractable() && (leftPressed || rightPressed))
            {
                float span = slider.maxValue - slider.minValue;
                float delta = slider.wholeNumbers ? 1f : Mathf.Max(0.05f, span * 0.1f);
                slider.value = Mathf.Clamp(slider.value + (rightPressed ? delta : -delta), slider.minValue, slider.maxValue);
                string pct = span > 0f ? $"{Mathf.RoundToInt(((slider.value - slider.minValue) / span) * 100f)}%" : slider.value.ToString("0.##");
                AccessibleObject.Speak($"{currentFocusedItem.accessibleName}, {pct}");
                return;
            }

            TMP_InputField inputField = currentFocusedItem.GetComponent<TMP_InputField>();
            bool isTypingInInput = inputField != null && inputField.isFocused;
            if (enterPressed || (spacePressed && !isTypingInInput))
                ActivateTarget(currentFocusedItem);
        }

        private static void ActivateTarget(AccessibleObject target)
        {
            if (target == null) return;

            Button btn = target.GetComponent<Button>();
            if (btn != null && btn.IsInteractable())
            {
                btn.onClick.Invoke();
                target.InvokeCustomActivation();
                return;
            }

            Toggle toggle = target.GetComponent<Toggle>();
            if (toggle != null && toggle.IsInteractable())
            {
                toggle.isOn = !toggle.isOn;
                AccessibleObject.Speak($"{target.accessibleName}, {(toggle.isOn ? "checked" : "unchecked")}");
                target.InvokeCustomActivation();
                return;
            }

            TMP_Dropdown dropdown = target.GetComponent<TMP_Dropdown>();
            if (dropdown != null && dropdown.IsInteractable())
            {
                dropdown.Show();
                target.InvokeCustomActivation();
                return;
            }

            TMP_InputField input = target.GetComponent<TMP_InputField>();
            if (input != null && input.IsInteractable())
            {
                input.ActivateInputField();
                target.InvokeCustomActivation();
                return;
            }

            if (EventSystem.current != null &&
                ExecuteEvents.Execute(target.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler))
            {
                target.InvokeCustomActivation();
                return;
            }

            target.InvokeCustomActivation();
            target.gameObject.SendMessage("OnAccessibilityActivate", SendMessageOptions.DontRequireReceiver);
        }

        public void ClearFocus()
        {
            if (currentFocusedItem != null)
            {
                currentFocusedItem.SetFocus(false);
                currentFocusedItem = null;
            }

            if (sharedFocusIndicator != null)
                sharedFocusIndicator.gameObject.SetActive(false);
        }

        private void FocusTarget(AccessibleObject target)
        {
            if (currentFocusedItem != null)
                currentFocusedItem.SetFocus(false);

            currentFocusedItem = target;

            if (EventSystem.current != null && target.GetComponent<Selectable>() != null)
                EventSystem.current.SetSelectedGameObject(target.gameObject);

            EnsureVisibleInScrollRect(target.GetComponent<RectTransform>());
            UpdateFocusIndicatorVisuals(target);
            target.SetFocus(true);
        }

        private static void EnsureVisibleInScrollRect(RectTransform targetRect)
        {
            if (targetRect == null) return;
            ScrollRect scroll = targetRect.GetComponentInParent<ScrollRect>();
            if (scroll == null || scroll.content == null || scroll.viewport == null) return;

            Bounds targetBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, targetRect);
            Rect vpRect = scroll.viewport.rect;

            if (scroll.vertical)
            {
                float deltaY = 0f;
                if (targetBounds.max.y > vpRect.max.y) deltaY = targetBounds.max.y - vpRect.max.y;
                else if (targetBounds.min.y < vpRect.min.y) deltaY = targetBounds.min.y - vpRect.min.y;

                if (Mathf.Abs(deltaY) > 0.01f)
                    scroll.content.anchoredPosition -= new Vector2(0f, deltaY);
            }
        }

        private void UpdateFocusIndicatorVisuals(AccessibleObject target)
        {
            if (sharedFocusIndicator == null) return;
            sharedFocusIndicator.gameObject.SetActive(true);

            RectTransform targetRect = target.GetComponent<RectTransform>();
            if (targetRect == null && target.panelToMonitor != null)
                targetRect = target.panelToMonitor.GetComponent<RectTransform>();

            if (targetRect != null)
            {
                sharedFocusIndicator.SetParent(targetRect.parent, true);
                sharedFocusIndicator.SetAsLastSibling();
                sharedFocusIndicator.position = targetRect.position;
                sharedFocusIndicator.rotation = targetRect.rotation;
                sharedFocusIndicator.pivot = targetRect.pivot;
                sharedFocusIndicator.localScale = targetRect.localScale;
                sharedFocusIndicator.sizeDelta = new Vector2(targetRect.rect.width + focusPadding.x, targetRect.rect.height + focusPadding.y);
            }
            else
            {
                sharedFocusIndicator.SetParent(originalIndicatorParent, true);
                sharedFocusIndicator.position = target.transform.position;
                sharedFocusIndicator.rotation = target.transform.rotation;
                sharedFocusIndicator.localScale = Vector3.one;
                sharedFocusIndicator.sizeDelta = new Vector2(100f, 100f);
            }
        }

        private void CreateFallbackFocusIndicator()
        {
            Canvas rootCanvas = FindFirstObjectByType<Canvas>();
            if (rootCanvas == null) return;

            GameObject go = HeartlandComponentTracker.CreateGameObjectTracked(
                "ADA_FocusIndicator", nameof(AccessibilityTabManager), typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(rootCanvas.transform, false);

            Image img = go.GetComponent<Image>();
            img.raycastTarget = false;
            img.color = new Color(1f, 0.85f, 0.1f, 0.95f);

            Texture2D tex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[32 * 32];
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    bool isBorder = x < 4 || x >= 28 || y < 4 || y >= 28;
                    pixels[y * 32 + x] = isBorder ? Color.white : Color.clear;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            img.sprite = Sprite.Create(tex, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(6, 6, 6, 6));
            img.type = Image.Type.Sliced;

            sharedFocusIndicator = go.GetComponent<RectTransform>();
        }
    }
}
