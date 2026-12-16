using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Swaps active states between two GameObject lists (e.g. "Start Quiz" button -> "Quiz Controller" panel)
/// and automatically refreshes AccessibilityTabManager + screen reader announcements so keyboard/VR focus
/// stays synchronized with the newly visible UI.
/// </summary>
public class ObjectStateSwitcher : MonoBehaviour
{
    [Header("Visibility Settings")]
    public GameObject[] objectsToDisable;
    public GameObject[] objectsToEnable;

    [Header("ADA & Events")]
    [Tooltip("Re-scans dynamic controls and clears stale focus outline whenever UI state changes.")]
    public bool syncAccessibilityFocus = true;
    [Tooltip("Optional screen-reader phrase spoken when SetState(true) runs.")]
    public string enabledAnnouncement;
    [Tooltip("Optional screen-reader phrase spoken when SetState(false) runs.")]
    public string disabledAnnouncement;

    public UnityEvent onSwitchedOn;
    public UnityEvent onSwitchedOff;

    /// <summary>
    /// Activates objectsToEnable and deactivates objectsToDisable.
    /// </summary>
    public void TriggerSwitch()
    {
        SetState(true);
    }

    /// <summary>
    /// Explicitly sets panel/object visibility state (true = enable list ON, disable list OFF).
    /// </summary>
    public void SetState(bool state)
    {
        if (objectsToDisable != null)
        {
            foreach (GameObject obj in objectsToDisable)
            {
                if (obj != null) obj.SetActive(!state);
            }
        }

        if (objectsToEnable != null)
        {
            foreach (GameObject obj in objectsToEnable)
            {
                if (obj != null) obj.SetActive(state);
            }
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

    /// <summary>
    /// Flips state based on the activeSelf state of the first entry in objectsToEnable.
    /// </summary>
    public void Toggle()
    {
        bool isCurrentlyActive = false;
        if (objectsToEnable != null && objectsToEnable.Length > 0 && objectsToEnable[0] != null)
            isCurrentlyActive = objectsToEnable[0].activeSelf;

        SetState(!isCurrentlyActive);
    }
}
