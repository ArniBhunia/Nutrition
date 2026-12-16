using Bozo.ModularCharacters;
using Heartland.Character;
using Heartland.Core;
using Heartland.Dialogue;
using Heartland.Gameplay;
using Heartland.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Heartland.Editor
{
    /// <summary>
    /// Unified Editor setup & inspector tools for the refactored Heartland architecture:
    /// wires clean CharacterSystems (without legacy CharacterCreator VR hacks), XROrigin PlayerLocomotionController,
    /// EventSystem PlatformInputRouter, and exposes 1-click Edit-Mode stage/canvas builders.
    /// </summary>
    public class HeartlandSceneSetupEditor : EditorWindow
    {
        [MenuItem("Tools/Heartland/Setup Refactored Heartland Scene")]
        public static void SetupRefactoredScene()
        {
            GameObject sysObj = GameObject.Find("CharacterSystems");
            if (sysObj == null)
            {
                sysObj = new GameObject("CharacterSystems");
                Undo.RegisterCreatedObjectUndo(sysObj, "Create CharacterSystems");
            }

            EnsureComponent<CharacterCustomizationSession>(sysObj);
            EnsureComponent<PresetCarouselStageController>(sysObj);
            EnsureComponent<WardrobePanelController>(sysObj);
            EnsureComponent<CustomizerSlidersPageController>(sysObj);
            EnsureComponent<CustomizationDataCollector>(sysObj);
            EnsureComponent<ModuleManager>(sysObj);

            GameObject xrOrigin = GameObject.Find("XR Origin (XR Rig)") ?? GameObject.Find("XR Origin");
            if (xrOrigin != null) EnsureComponent<PlayerLocomotionController>(xrOrigin);

            EventSystem es = FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include);
            if (es != null) EnsureComponent<PlatformInputRouter>(es.gameObject);

            Selection.activeGameObject = sysObj;
            EditorGUIUtility.PingObject(sysObj);
            Debug.Log("[HeartlandSceneSetup] Ready! Inspect CharacterSystems -> ModuleManager to configure locations, modules, scenes, and CSV.");
        }

        [MenuItem("Tools/Heartland/Build Editable Stage + Wardrobe UI")]
        public static void BuildEditableStageAndUI()
        {
            var stage = FindFirstObjectByType<PresetCarouselStageController>(FindObjectsInactive.Include);
            var wardrobe = FindFirstObjectByType<WardrobePanelController>(FindObjectsInactive.Include);
            stage?.BuildEditableStagePreviewsInScene();
            wardrobe?.BuildEditableCanvasInScene();
        }

        [MenuItem("Tools/Heartland/Migrate Character Components to Heartland")]
        public static void MigrateSceneCharactersToHeartland()
        {
            OutfitSystem targetChar = Selection.activeGameObject != null
                ? Selection.activeGameObject.GetComponent<OutfitSystem>()
                : null;
            if (targetChar == null)
            {
                var session = FindFirstObjectByType<CharacterCustomizationSession>(FindObjectsInactive.Include);
                if (session != null && session.Character != null) targetChar = session.Character;
                else targetChar = FindFirstObjectByType<OutfitSystem>(FindObjectsInactive.Include);
            }

            if (targetChar == null)
            {
                Debug.LogWarning("[HeartlandSceneSetup] Select BSMC_CharacterBase or place an OutfitSystem in the scene first.");
                return;
            }

            GameObject go = targetChar.gameObject;
            int migrated = 0;
            migrated += ReplaceLegacyComponent<BoZoULipSyncBridge>(go, "BoZoULipSyncBridge") ? 1 : 0;
            migrated += ReplaceLegacyComponent<CharacterHoverHighlight>(go, "CharacterHoverHighlight") ? 1 : 0;

            // Remove legacy CharacterDialogueController on character now that ModuleManager handles dialogue.
            foreach (var comp in go.GetComponents<Component>())
            {
                if (comp != null && string.Equals(comp.GetType().Name, "CharacterDialogueController", System.StringComparison.Ordinal))
                {
                    Undo.DestroyObjectImmediate(comp);
                    migrated++;
                }
            }

            ModuleManager modMgr = FindFirstObjectByType<ModuleManager>(FindObjectsInactive.Include);
            if (modMgr != null)
            {
                SerializedObject so = new SerializedObject(modMgr);
                if (so.FindProperty("characterRoot") is SerializedProperty crProp && crProp.objectReferenceValue == null)
                    crProp.objectReferenceValue = targetChar.transform;
                if (so.FindProperty("outfitSystem") is SerializedProperty osProp && osProp.objectReferenceValue == null)
                    osProp.objectReferenceValue = targetChar;
                if (so.FindProperty("uLipSyncBridge") is SerializedProperty ulProp && ulProp.objectReferenceValue == null &&
                    go.GetComponent<BoZoULipSyncBridge>() is BoZoULipSyncBridge bridge)
                    ulProp.objectReferenceValue = bridge;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(modMgr);
            }

            EditorUtility.SetDirty(go);
            Debug.Log($"[HeartlandSceneSetup] Migrated {migrated} component(s) on '{go.name}' to Heartland.* and wired ModuleManager.");
        }

        private static bool ReplaceLegacyComponent<TNew>(GameObject go, string legacySimpleName) where TNew : Component
        {
            Component legacy = null;
            foreach (var comp in go.GetComponents<Component>())
            {
                if (comp == null || comp is TNew) continue;
                if (string.Equals(comp.GetType().Name, legacySimpleName, System.StringComparison.Ordinal))
                {
                    legacy = comp;
                    break;
                }
            }
            if (legacy == null) return false;

            string json = EditorJsonUtility.ToJson(legacy);
            TNew replacement = go.GetComponent<TNew>() ?? Undo.AddComponent<TNew>(go);
            EditorJsonUtility.FromJsonOverwrite(json, replacement);
            Undo.DestroyObjectImmediate(legacy);
            return true;
        }

        [MenuItem("Tools/Heartland/Script & Scene Diagnostics")]
        public static void OpenDiagnostics() => GetWindow<HeartlandSceneSetupEditor>("Heartland Setup");

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Heartland Modular Scene Setup", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Clean separation for collaborative scenes:\n" +
                "- CharacterSystems: Session, CarouselStage, WardrobePanel, SlidersPage, DataCollector, ModuleManager (Locations + Modules + Dialogue + VR Prompts)\n" +
                "- XR Origin: PlayerLocomotionController\n" +
                "- EventSystem: PlatformInputRouter\n" +
                "- Note: Original BoZo CharacterCreator remains untouched for desktop/Editor preset authoring.",
                MessageType.Info);

            if (GUILayout.Button("Setup CharacterSystems + XR Origin + EventSystem", GUILayout.Height(34)))
                SetupRefactoredScene();

            if (GUILayout.Button("Migrate Character Scripts -> Heartland (Preserves Data)", GUILayout.Height(30)))
                MigrateSceneCharactersToHeartland();

            if (GUILayout.Button("Build Editable Stage Previews & Wardrobe Canvas", GUILayout.Height(30)))
                BuildEditableStageAndUI();
        }

        private static T EnsureComponent<T>(GameObject go) where T : Component =>
            go.GetComponent<T>() ?? Undo.AddComponent<T>(go);
    }

    [CustomEditor(typeof(WardrobePanelController))]
    public class WardrobePanelControllerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            WardrobePanelController wardrobe = (WardrobePanelController)target;
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Edit-Mode UI Preview", EditorStyles.boldLabel);
            if (GUILayout.Button("Build / Rebuild Movable UI Canvas in Scene", GUILayout.Height(28)))
            {
                Canvas c = wardrobe.BuildCanvasUIHierarchy(isEditModePreview: true);
                if (c != null) { Selection.activeGameObject = c.gameObject; EditorGUIUtility.PingObject(c.gameObject); }
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(4);
            DrawDefaultInspector();
        }
    }

    [CustomEditor(typeof(ModuleManager))]
    public class ModuleManagerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            ModuleManager mgr = (ModuleManager)target;
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("CSV Story Importer", EditorStyles.boldLabel);
            if (GUILayout.Button("Populate / Refresh Modules From CSV (Preserves Manual Scene Refs & Audio)", GUILayout.Height(28)))
            {
                Undo.RecordObject(mgr, "Load Story Modules From CSV");
                mgr.LoadModulesFromCSV();
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(4);
            DrawDefaultInspector();
        }
    }

    [CustomEditor(typeof(PresetCarouselStageController))]
    public class PresetCarouselStageControllerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            PresetCarouselStageController stage = (PresetCarouselStageController)target;
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Edit-Mode 3D Stage Preview", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Build Editable Previews + Circle", GUILayout.Height(28))) stage.BuildEditableStagePreviewsInScene();
            if (GUILayout.Button("Clear Previews", GUILayout.Height(28))) stage.ClearEditModeCharacterPreviews();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(4);
            DrawDefaultInspector();
        }
    }
}
