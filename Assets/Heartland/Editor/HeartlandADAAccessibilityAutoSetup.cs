using System;
using System.Collections.Generic;
using Heartland.Accessibility;
using Heartland.Core;
using Heartland.Localization;
using Heartland.Theming;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Heartland.Editor
{
    using AccessibleObject = Heartland.Accessibility.AccessibleObject;
    using AccessibilityTabManager = Heartland.Accessibility.AccessibilityTabManager;
    using LocalizedElement = Heartland.Localization.LocalizedElement;
    using TranslationManager = Heartland.Localization.TranslationManager;
    using UIThemeSettings = Heartland.Theming.UIThemeSettings;
    /// <summary>
    /// Editor tool and WCAG compliance auditor for Heartland scenes: attaches AccessibleObject,
    /// configures AccessibilityTabManager + focus outline, and reuses UIThemeSettings.ContrastRatio.
    /// </summary>
    public class HeartlandADAAccessibilityAutoSetup : EditorWindow
    {
        private bool includeTogglesAndSliders = true;
        private bool includeDropdownsAndInputs = true;
        private bool include3DInteractables = true;
        private bool rebuildTabOrder = true;
        private bool createFocusIndicatorIfMissing = true;
        private Transform scopeRoot;

        private Vector2 scrollPos;
        private readonly List<(MessageType severity, string message, GameObject target)> issues = new List<(MessageType, string, GameObject)>();
        private string summaryLine = "Click 'Run ADA Audit' or 'Auto-Setup Scene' to scan.";

        [MenuItem("Tools/Heartland/ADA Setup & Compliance Checker")]
        public static void ShowWindow() => GetWindow<HeartlandADAAccessibilityAutoSetup>("Heartland ADA");

        [MenuItem("Tools/Heartland/ADA Auto-Setup All Controls & Tab Order")]
        public static void AutoSetupSceneMenu()
        {
            var win = CreateInstance<HeartlandADAAccessibilityAutoSetup>();
            win.RunAutoSetup(null);
            DestroyImmediate(win);
        }

        [MenuItem("Tools/Heartland/Undo Last ADA Auto-Setup")]
        public static void UndoLastMenu() => HeartlandComponentTracker.UndoBySource(nameof(HeartlandADAAccessibilityAutoSetup));

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Heartland ADA / WCAG 2.1 Accessibility Setup", EditorStyles.boldLabel);
            scopeRoot = (Transform)EditorGUILayout.ObjectField("Optional Root Filter", scopeRoot, typeof(Transform), true);
            includeTogglesAndSliders = EditorGUILayout.Toggle("Include Toggles & Sliders", includeTogglesAndSliders);
            includeDropdownsAndInputs = EditorGUILayout.Toggle("Include Dropdowns & Inputs", includeDropdownsAndInputs);
            include3DInteractables = EditorGUILayout.Toggle("Include 3D Interactables", include3DInteractables);
            rebuildTabOrder = EditorGUILayout.Toggle("Rebuild Tab Order", rebuildTabOrder);
            createFocusIndicatorIfMissing = EditorGUILayout.Toggle("Create Focus Outline If Missing", createFocusIndicatorIfMissing);

            EditorGUILayout.Space(8);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Auto-Setup Scene", GUILayout.Height(34))) { RunAutoSetup(scopeRoot); RunAudit(scopeRoot); }
            if (GUILayout.Button("Run ADA Audit", GUILayout.Height(34))) RunAudit(scopeRoot);
            if (GUILayout.Button("Undo Auto-Setup", GUILayout.Height(34)))
            {
                int count = HeartlandComponentTracker.UndoBySource(nameof(HeartlandADAAccessibilityAutoSetup));
                summaryLine = $"Reverted {count} tracked item(s).";
                RunAudit(scopeRoot);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField(summaryLine, EditorStyles.wordWrappedLabel);

            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);
            foreach (var issue in issues)
            {
                EditorGUILayout.BeginHorizontal("box");
                EditorGUILayout.HelpBox(issue.message, issue.severity);
                if (issue.target != null && GUILayout.Button("Select", GUILayout.Width(60), GUILayout.Height(36)))
                {
                    Selection.activeGameObject = issue.target;
                    EditorGUIUtility.PingObject(issue.target);
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        private void RunAutoSetup(Transform root)
        {
            int added = 0, updated = 0;
            Selectable[] selectables = root != null
                ? root.GetComponentsInChildren<Selectable>(true)
                : FindObjectsByType<Selectable>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            foreach (Selectable sel in selectables)
            {
                if (sel == null || !ShouldAttachTo(sel)) continue;
                AccessibleObject acc = sel.GetComponent<AccessibleObject>();
                if (acc == null) { acc = HeartlandComponentTracker.AddComponentTracked<AccessibleObject>(sel.gameObject, nameof(HeartlandADAAccessibilityAutoSetup)); added++; }
                else { Undo.RecordObject(acc, "Update AccessibleObject"); updated++; }
                acc.InferMetadataIfMissing();
                EditorUtility.SetDirty(acc);
            }

            if (include3DInteractables)
            {
                MonoBehaviour[] mbs = root != null
                    ? root.GetComponentsInChildren<MonoBehaviour>(true)
                    : FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (MonoBehaviour mb in mbs)
                {
                    if (mb == null) continue;
                    if (mb.GetType().Name is "XRSimpleInteractable" or "CrossPlatformDoorInteractable" or "CharacterDialogueController" or "InteractableObject" or "WorldPointerInteractable")
                    {
                        if (mb.GetComponent<AccessibleObject>() == null)
                        {
                            var acc = HeartlandComponentTracker.AddComponentTracked<AccessibleObject>(mb.gameObject, nameof(HeartlandADAAccessibilityAutoSetup));
                            acc.InferMetadataIfMissing();
                            EditorUtility.SetDirty(acc);
                            added++;
                        }
                    }
                }
            }

            AccessibilityTabManager mgr = FindFirstObjectByType<AccessibilityTabManager>(FindObjectsInactive.Include);
            if (mgr == null)
            {
                GameObject go = HeartlandComponentTracker.CreateGameObjectTracked("AccessibilityTabManager", nameof(HeartlandADAAccessibilityAutoSetup));
                mgr = HeartlandComponentTracker.AddComponentTracked<AccessibilityTabManager>(go, nameof(HeartlandADAAccessibilityAutoSetup));
            }
            if (createFocusIndicatorIfMissing && mgr.sharedFocusIndicator == null) EnsureFocusIndicator(mgr);
            if (rebuildTabOrder) RebuildTabOrder(mgr, root);

            summaryLine = $"Auto-Setup complete: added {added}, verified {updated}.";
        }

        private bool ShouldAttachTo(Selectable sel) =>
            sel is Button || (includeTogglesAndSliders && (sel is Toggle || sel is Slider)) || (includeDropdownsAndInputs && (sel is TMP_Dropdown || sel is TMP_InputField));

        private static void EnsureFocusIndicator(AccessibilityTabManager mgr)
        {
            Canvas canvas = FindFirstObjectByType<Canvas>(FindObjectsInactive.Include);
            if (canvas == null) return;
            Transform existing = canvas.transform.Find("ADA_FocusIndicator");
            if (existing != null) { mgr.sharedFocusIndicator = existing.GetComponent<RectTransform>(); EditorUtility.SetDirty(mgr); return; }

            GameObject ind = HeartlandComponentTracker.CreateGameObjectTracked("ADA_FocusIndicator", nameof(HeartlandADAAccessibilityAutoSetup), typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            ind.transform.SetParent(canvas.transform, false);
            Image img = ind.GetComponent<Image>(); img.raycastTarget = false; img.color = new Color(1f, 0.85f, 0.1f, 0.95f);
            mgr.sharedFocusIndicator = ind.GetComponent<RectTransform>();
            ind.SetActive(false);
            EditorUtility.SetDirty(mgr);
        }

        private static void RebuildTabOrder(AccessibilityTabManager mgr, Transform root)
        {
            Undo.RecordObject(mgr, "Rebuild ADA Tab Order");
            AccessibleObject[] all = root != null
                ? root.GetComponentsInChildren<AccessibleObject>(true)
                : FindObjectsByType<AccessibleObject>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var ordered = new List<AccessibleObject>(all);
            ordered.Sort((a, b) => Mathf.Abs(b.transform.position.y - a.transform.position.y) > 0.05f
                ? b.transform.position.y.CompareTo(a.transform.position.y)
                : a.transform.position.x.CompareTo(b.transform.position.x));
            mgr.navigableItems = ordered;
            EditorUtility.SetDirty(mgr);
        }

        private void RunAudit(Transform root)
        {
            issues.Clear();
            if (FindFirstObjectByType<AccessibilityTabManager>(FindObjectsInactive.Include) == null)
                issues.Add((MessageType.Error, "No AccessibilityTabManager found in scene.", null));
            if (FindFirstObjectByType<TranslationManager>(FindObjectsInactive.Include) == null)
                issues.Add((MessageType.Warning, "No TranslationManager found in scene.", null));

            int missingAcc = 0, badLabel = 0, contrast = 0;
            Selectable[] sels = root != null ? root.GetComponentsInChildren<Selectable>(true) : FindObjectsByType<Selectable>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (Selectable sel in sels)
            {
                if (sel == null || !ShouldAttachTo(sel)) continue;
                AccessibleObject acc = sel.GetComponent<AccessibleObject>();
                if (acc == null) { missingAcc++; issues.Add((MessageType.Warning, $"Control '{sel.name}' is missing AccessibleObject.", sel.gameObject)); continue; }
                if (string.IsNullOrEmpty(acc.targetID))
                {
                    string lbl = sel.GetComponentInChildren<TMP_Text>(true)?.text ?? sel.name;
                    if (string.IsNullOrWhiteSpace(lbl) || lbl.Equals("Button", StringComparison.OrdinalIgnoreCase))
                    { badLabel++; issues.Add((MessageType.Warning, $"'{sel.name}' has blank/generic text '{lbl}'.", sel.gameObject)); }
                }
            }

            TMP_Text[] texts = root != null ? root.GetComponentsInChildren<TMP_Text>(true) : FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (TMP_Text txt in texts)
            {
                if (txt == null) continue;
                if (!txt.enableAutoSizing && txt.fontSize < 14f)
                    issues.Add((MessageType.Warning, $"Small text ({txt.fontSize}pt, AutoSize off) on '{txt.name}'.", txt.gameObject));
                Image bg = txt.transform.parent?.GetComponent<Image>();
                if (bg != null && bg.color.a > 0.5f)
                {
                    float ratio = UIThemeSettings.ContrastRatio(txt.color, bg.color);
                    float req = txt.fontSize >= 24f ? 3.0f : 4.5f;
                    if (ratio < req) { contrast++; issues.Add((MessageType.Warning, $"Low WCAG contrast ({ratio:0.0}:1 < {req:0.0}:1) on '{txt.name}'.", txt.gameObject)); }
                }
            }
            summaryLine = $"Audit: {issues.Count} item(s) ({missingAcc} missing ADA, {badLabel} unlabeled, {contrast} contrast).";
        }
    }
}
