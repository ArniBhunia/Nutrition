using Heartland.Accessibility;
using UnityEngine;
using UnityEngine.Events;

namespace Heartland.Core
{
    /// <summary>
    /// Swaps active states between two GameObject lists and refreshes AccessibilityTabManager + screen reader announcements.
    /// </summary>
    public class ObjectStateSwitcher : MonoBehaviour
    {
        [Header("Visibility Settings")]
        public GameObject[] objectsToDisable;
        public GameObject[] objectsToEnable;

        [Header("ADA & Events")]
        public bool syncAccessibilityFocus = true;
        public string enabledAnnouncement;
        public string disabledAnnouncement;

        public UnityEvent onSwitchedOn;
        public UnityEvent onSwitchedOff;

        public void TriggerSwitch() => SetState(true);

        public void SetState(bool state)
        {
            if (objectsToDisable != null)
            {
                foreach (GameObject obj in objectsToDisable)
                    if (obj != null) obj.SetActive(!state);
            }

            if (objectsToEnable != null)
            {
                foreach (GameObject obj in objectsToEnable)
                    if (obj != null) obj.SetActive(state);
            }

            if (syncAccessibilityFocus)
            {
                AccessibilityTabManager tabMgr = FindFirstObjectByType<AccessibilityTabManager>();
                if (tabMgr != null)
                {
                    tabMgr.ClearFocus();
                    tabMgr.RefreshNavigableItems();
                }
            }

            string msg = state ? enabledAnnouncement : disabledAnnouncement;
            if (!string.IsNullOrWhiteSpace(msg))
                AccessibleObject.Speak(msg);

            if (state) onSwitchedOn?.Invoke();
            else onSwitchedOff?.Invoke();
        }

        public void Toggle()
        {
            bool isCurrentlyActive = objectsToEnable != null && objectsToEnable.Length > 0 &&
                                     objectsToEnable[0] != null && objectsToEnable[0].activeSelf;
            SetState(!isCurrentlyActive);
        }
    }
}
