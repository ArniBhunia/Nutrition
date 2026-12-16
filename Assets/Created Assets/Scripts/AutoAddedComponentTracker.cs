using System;
using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Tracks components, helper GameObjects, and Behaviour enabled-state overrides created
/// automatically by Editor or runtime scripts so they can be inspected and cleanly undone later.
/// </summary>
[DisallowMultipleComponent]
public class AutoAddedComponentTracker : MonoBehaviour
{
    public enum EntryKind
    {
        AddedComponent,
        CreatedGameObject,
        DisabledBehaviour
    }

    [Serializable]
    public class TrackedEntry
    {
        public string addedBy;
        public EntryKind kind;
        public UnityEngine.Object target;
        public string targetDescription;
        public bool previousEnabledState;
    }

    [Tooltip("List of components, helper GameObjects, and disabled scripts recorded by auto-setup scripts.")]
    [SerializeField] private List<TrackedEntry> entries = new List<TrackedEntry>();

    public IReadOnlyList<TrackedEntry> Entries => entries;

    /// <summary>
    /// Returns the scene's AutoAddedComponentTracker, creating one if none exists yet.
    /// </summary>
    public static AutoAddedComponentTracker GetOrCreate()
    {
        AutoAddedComponentTracker existing = FindFirstObjectByType<AutoAddedComponentTracker>(FindObjectsInactive.Include);
        if (existing != null) return existing;

        GameObject go = new GameObject("AutoAddedComponentTracker");
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            Undo.RegisterCreatedObjectUndo(go, "Create AutoAddedComponentTracker");
            return Undo.AddComponent<AutoAddedComponentTracker>(go);
        }
#endif
        return go.AddComponent<AutoAddedComponentTracker>();
    }

    /// <summary>
    /// Adds component T to target and tracks it under sourceScript so it can be undone later.
    /// </summary>
    public static T AddComponentTracked<T>(GameObject target, string sourceScript) where T : Component
    {
        if (target == null) return null;

#if UNITY_EDITOR
        T comp = !Application.isPlaying ? Undo.AddComponent<T>(target) : target.AddComponent<T>();
#else
        T comp = target.AddComponent<T>();
#endif
        Record(sourceScript, EntryKind.AddedComponent, comp, $"{target.name}/{typeof(T).Name}", false);
        return comp;
    }

    /// <summary>
    /// Adds component of runtime Type to target and tracks it under sourceScript.
    /// </summary>
    public static Component AddComponentTracked(GameObject target, Type componentType, string sourceScript)
    {
        if (target == null || componentType == null) return null;

#if UNITY_EDITOR
        Component comp = !Application.isPlaying ? Undo.AddComponent(target, componentType) : target.AddComponent(componentType);
#else
        Component comp = target.AddComponent(componentType);
#endif
        Record(sourceScript, EntryKind.AddedComponent, comp, $"{target.name}/{componentType.Name}", false);
        return comp;
    }

    /// <summary>
    /// Records an already-added component or newly created GameObject without re-adding it.
    /// </summary>
    public static void TrackExistingAddition(UnityEngine.Object target, EntryKind kind, string sourceScript, string description = null)
    {
        if (target == null) return;
        Record(sourceScript, kind, target, string.IsNullOrEmpty(description) ? target.name : description, false);
    }

    /// <summary>
    /// Creates a GameObject (with optional components) and tracks it so Undo destroys it cleanly.
    /// </summary>
    public static GameObject CreateGameObjectTracked(string name, string sourceScript, params Type[] components)
    {
        GameObject go = components != null && components.Length > 0
            ? new GameObject(name, components)
            : new GameObject(name);

#if UNITY_EDITOR
        if (!Application.isPlaying)
            Undo.RegisterCreatedObjectUndo(go, $"Create {name}");
#endif
        Record(sourceScript, EntryKind.CreatedGameObject, go, name, false);
        return go;
    }

    /// <summary>
    /// Disables a Behaviour while recording its prior enabled state so Undo restores it.
    /// </summary>
    public static void SetBehaviourEnabledTracked(Behaviour behaviour, bool enabled, string sourceScript)
    {
        if (behaviour == null) return;
        if (!enabled && behaviour.enabled)
        {
            Record(sourceScript, EntryKind.DisabledBehaviour, behaviour, $"{behaviour.gameObject.name}/{behaviour.GetType().Name}", true);
        }
#if UNITY_EDITOR
        if (!Application.isPlaying)
            Undo.RecordObject(behaviour, $"Toggle {behaviour.GetType().Name}");
#endif
        behaviour.enabled = enabled;
    }

    private static void Record(string sourceScript, EntryKind kind, UnityEngine.Object target, string description, bool prevEnabled)
    {
        if (target == null) return;
        AutoAddedComponentTracker tracker = GetOrCreate();
        if (tracker == null) return;

        // Prevent duplicate entries for the same target & kind.
        for (int i = 0; i < tracker.entries.Count; i++)
        {
            if (tracker.entries[i].target == target && tracker.entries[i].kind == kind)
                return;
        }

#if UNITY_EDITOR
        if (!Application.isPlaying)
            Undo.RecordObject(tracker, "Track Auto-Added Item");
#endif
        tracker.entries.Add(new TrackedEntry
        {
            addedBy = sourceScript,
            kind = kind,
            target = target,
            targetDescription = description,
            previousEnabledState = prevEnabled
        });
#if UNITY_EDITOR
        if (!Application.isPlaying)
            EditorUtility.SetDirty(tracker);
#endif
    }

    /// <summary>
    /// Reverts only entries recorded by the given sourceScript name (in reverse creation order).
    /// </summary>
    public static int UndoBySource(string sourceScript)
    {
        AutoAddedComponentTracker tracker = FindFirstObjectByType<AutoAddedComponentTracker>(FindObjectsInactive.Include);
        if (tracker == null) return 0;
        return tracker.UndoMatching(e => string.Equals(e.addedBy, sourceScript, StringComparison.Ordinal));
    }

    /// <summary>
    /// Reverts all tracked additions/overrides across the scene (in reverse creation order).
    /// </summary>
    [ContextMenu("Undo All Tracked Additions")]
    public void UndoAll()
    {
        int count = UndoMatching(_ => true);
        Debug.Log($"[AutoAddedComponentTracker] Reverted {count} auto-added/modified item(s).", this);
    }

    /// <summary>
    /// Reverts a single tracked entry by list index.
    /// </summary>
    public bool UndoAt(int index)
    {
        if (index < 0 || index >= entries.Count) return false;
#if UNITY_EDITOR
        if (!Application.isPlaying)
            Undo.RecordObject(this, "Undo Single Tracked Item");
#endif
        TrackedEntry entry = entries[index];
        bool reverted = RevertEntry(entry);
        entries.RemoveAt(index);
#if UNITY_EDITOR
        if (!Application.isPlaying)
            EditorUtility.SetDirty(this);
#endif
        return reverted;
    }

    private int UndoMatching(Predicate<TrackedEntry> match)
    {
        int reverted = 0;
#if UNITY_EDITOR
        if (!Application.isPlaying)
            Undo.RecordObject(this, "Undo Auto-Added Items");
#endif
        // Reverse order ensures dependent components are removed before parent GameObjects.
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            TrackedEntry entry = entries[i];
            if (!match(entry)) continue;

            if (RevertEntry(entry))
                reverted++;

            entries.RemoveAt(i);
        }

#if UNITY_EDITOR
        if (!Application.isPlaying)
            EditorUtility.SetDirty(this);
#endif
        return reverted;
    }

    private static bool RevertEntry(TrackedEntry entry)
    {
        if (entry == null || entry.target == null) return false;

        if (entry.kind == EntryKind.DisabledBehaviour && entry.target is Behaviour beh)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying) Undo.RecordObject(beh, "Restore Behaviour");
#endif
            beh.enabled = entry.previousEnabledState;
            return true;
        }

        if (entry.kind == EntryKind.AddedComponent || entry.kind == EntryKind.CreatedGameObject)
        {
            DestroyObjectSafely(entry.target);
            return true;
        }

        return false;
    }

    private static void DestroyObjectSafely(UnityEngine.Object obj)
    {
        if (obj == null) return;
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            Undo.DestroyObjectImmediate(obj);
            return;
        }
#endif
        Destroy(obj);
    }
}
