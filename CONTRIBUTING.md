# Collaboration Plan & Git Workflow

This guide sets up a safe workflow for two people working on a Unity 6 project together on GitHub without breaking scenes or fighting merge conflicts.

---

## 1. Helper Onboarding Checklist

Before making changes, the collaborator should:
1. Install **Unity `6000.3.30f1`** (exact match to `ProjectSettings/ProjectVersion.txt` so `Library/` serialization and URP/XR packages do not drift).
2. Install **Git LFS** and verify binary assets downloaded properly:
   ```bash
   git lfs install
   git lfs pull
   ```
3. Confirm Git sees text/LFS settings cleanly (`git status` right after opening Unity should be clean—if Unity dirties files on open, check before committing).
4. Optional (recommended): Configure Unity's **Smart Merge (`UnityYAMLMerge`)** locally so Git uses the `merge=unityyamlmerge` rule already defined in `.gitattributes`.
5. Read [README.md](README.md) and [Assets/Heartland/STORY_MODULES_CSV_AGENT_GUIDE.txt](Assets/Heartland/STORY_MODULES_CSV_AGENT_GUIDE.txt).

---

## 2. How to Split Work (Avoid Scene Conflicts!)

In Unity, `.unity` scene files are large YAML documents. If two people edit the **same `.unity` scene** on separate branches, merging them will almost always create painful conflicts.

### Golden Rule
> **Never edit the same `.unity` scene at the same time.** One person holds the "scene lock" when editing a shared scene.

### Recommended Division of Ownership

| Work Type | Best Way to Collaborate Safely |
|---|---|
| **C# Scripts (`Assets/Heartland/Scripts/`, `Editor/`)** | Safe to edit on parallel feature branches (`git diff` merges cleanly). Keep changes modular and scoped. |
| **Story / Dialogue / Task Data (`Assets/Resources/*.csv`)** | Safe to edit on branches (`UTF-8` text). Reload via `ModuleManager`'s Inspector CSV button without changing scene refs. |
| **New UI / Props / Quiz Features** | Helper builds & tests in **Prefab Mode** or a dedicated **Helper Sandbox Scene** (`Assets/.../Test_*.unity`), then commits the prefab + scripts. Scene owner drops the prefab into the main scene when ready. |
| **Main `.unity` Scene Wiring (Anchors, Lighting, Audio Refs)** | Claim scene ownership verbally/in chat before editing (`"Taking main scene lock"`), finish quickly, push/merge, then release lock so the other person pulls `main` before touching it. |

---

## 3. Day-to-Day Git Workflow

1. **Always start from an up-to-date `main`:**
   ```bash
   git checkout main
   git pull origin main
   git checkout -b feature/short-task-name
   ```
   *(Good branch names: `fix/task-label-layout`, `feature/module2-props`, `docs/csv-module2`.)*

2. **Follow Unity `.meta` rules strictly:**
   - Always rename, move, or delete files **inside the Unity Editor Project window** (never in Windows Explorer), so `.meta` GUID files stay paired.
   - Never commit an asset without its `.meta` file, and never leave orphan `.meta` files behind.

3. **Before committing (Pre-Push Checklist):**
   - In Unity: **Save Scene (`Ctrl+S`)** and **Save Project (`File -> Save Project`)** so `.asset`/prefab changes are flushed to disk.
   - Enter Play Mode and confirm **zero red compile/runtime errors** in the Console for your change.
   - Run `git status` and `git diff --stat`:
     - Verify you did **not** accidentally modify `ProjectSettings/`, `Packages/manifest.json`, or a shared `.unity` scene you didn't mean to touch.
     - Verify no large temporary files or `Builds/`/`Library/` artifacts were staged.

4. **Small Pull Requests on GitHub:**
   - Open a PR into `main` with a short summary of:
     - What changed (scripts, prefabs, CSVs, or scene edits)
     - What was tested in Play Mode (PC vs VR)
     - Any Inspector references that need wiring in the main scene (e.g., *"Add new `DialogueThenTask` props into `ModuleManager` scene slots"*).

---

## 4. Great First Tasks for a Helper Looking at the Project

1. **Explore Read-Only First:** Open the project in Unity `6000.3.30f1`, enter Play Mode, test character customization + kitchen/task flow, and read `ModuleManager.cs`, `TaskInteractableObject.cs`, and `UnifiedQuizController.cs`.
2. **Test / Author CSV Content:** Draft new scenes or modules in a CSV following `STORY_MODULES_CSV_AGENT_GUIDE.txt` and validate loading in a duplicated test scene.
3. **Build Reusable Prefabs:** Create clean Prefabs for task props, world-space/screen-space UI panels, or quiz layouts in a separate sandbox scene before integrating into the main scene.
4. **Verify Google Sheets Telemetry:** Test `HeartlandEndpointsConfig` (`quizTelemetryUrl`, `taskTelemetryUrl`, `customizationTelemetryUrl`) against Google Apps Script and confirm expected sheet columns appear cleanly.
