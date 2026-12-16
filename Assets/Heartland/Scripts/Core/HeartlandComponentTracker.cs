using System;
using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Heartland.Core
{
    /// <summary>
    /// Tracks components, helper GameObjects, and Behaviour enabled-state overrides
    /// created automatically by Editor or runtime scripts so they can be inspected and cleanly undone.
    /// </summary>
    [DisallowMultipleComponent]
    public class HeartlandComponentTracker : MonoBehaviour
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

        [SerializeField] private List<TrackedEntry> entries = new List<TrackedEntry>();

        public IReadOnlyList<TrackedEntry> Entries => entries;

        public static HeartlandComponentTracker GetOrCreate()
        {
            HeartlandComponentTracker existing = FindFirstObjectByType<HeartlandComponentTracker>(FindObjectsInactive.Include);
            if (existing != null) return existing;

            GameObject go = new GameObject("HeartlandComponentTracker");
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                Undo.RegisterCreatedObjectUndo(go, "Create HeartlandComponentTracker");
                return Undo.AddComponent<HeartlandComponentTracker>(go);
            }
#endif
            return go.AddComponent<HeartlandComponentTracker>();
        }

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

        public static void SetBehaviourEnabledTracked(Behaviour behaviour, bool enabled, string sourceScript)
        {
            if (behaviour == null) return;
            bool prev = behaviour.enabled;
            if (prev == enabled) return;

#if UNITY_EDITOR
            if (!Application.isPlaying)
                Undo.RecordObject(behaviour, $"Toggle {behaviour.GetType().Name}");
#endif
            behaviour.enabled = enabled;
            Record(sourceScript, EntryKind.DisabledBehaviour, behaviour, $"{behaviour.gameObject.name}/{behaviour.GetType().Name}", prev);
        }

        private static void Record(string sourceScript, EntryKind kind, UnityEngine.Object target, string description, bool prevEnabled)
        {
            if (target == null) return;
            HeartlandComponentTracker tracker = GetOrCreate();
            if (tracker == null) return;

            for (int i = 0; i < tracker.entries.Count; i++)
            {
                if (tracker.entries[i].target == target && tracker.entries[i].kind == kind)
                    return;
            }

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

        public static int UndoBySource(string sourceScript)
        {
            HeartlandComponentTracker tracker = FindFirstObjectByType<HeartlandComponentTracker>(FindObjectsInactive.Include);
            if (tracker == null) return 0;

            int reverted = 0;
            for (int i = tracker.entries.Count - 1; i >= 0; i--)
            {
                TrackedEntry entry = tracker.entries[i];
                if (!string.Equals(entry.addedBy, sourceScript, StringComparison.Ordinal))
                    continue;

                RevertEntry(entry);
                tracker.entries.RemoveAt(i);
                reverted++;
            }

#if UNITY_EDITOR
            if (!Application.isPlaying && tracker != null)
                EditorUtility.SetDirty(tracker);
#endif
            return reverted;
        }

        [ContextMenu("Undo All Tracked Additions")]
        public int UndoAll()
        {
            int count = 0;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                RevertEntry(entries[i]);
                count++;
            }
            entries.Clear();

#if UNITY_EDITOR
            if (!Application.isPlaying)
                EditorUtility.SetDirty(this);
#endif
            return count;
        }

        private static void RevertEntry(TrackedEntry entry)
        {
            if (entry == null || entry.target == null) return;

            if (entry.kind == EntryKind.DisabledBehaviour && entry.target is Behaviour beh)
            {
                beh.enabled = entry.previousEnabledState;
                return;
            }

            if (Application.isPlaying)
                Destroy(entry.target);
            else
                DestroyImmediate(entry.target);
        }
    }
}
