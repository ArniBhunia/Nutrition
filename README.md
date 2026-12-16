# Heartland Nutrition (Unity 6)

Cross-platform Desktop (PC) and VR (OpenXR / XR Interaction Toolkit) nutrition education experience built with Unity 6 (`6000.3.30f1`), Universal Render Pipeline (URP), BoZo Stylized Modular Characters, CSV-driven story/task modules, quizzes, and Google Sheets telemetry.

For team workflow, branching, and avoiding Unity scene merge conflicts, see [CONTRIBUTING.md](CONTRIBUTING.md).

---

## Requirements & Key Packages

- **Unity Editor:** `6000.3.30f1` (exact version in `ProjectSettings/ProjectVersion.txt`)
- **Git & Git LFS:** Required (`git lfs install` before cloning — `.gitattributes` tracks 3D models, textures, audio, video, fonts, cubemaps, and binaries with LFS)
- **Key UPM Packages (`Packages/manifest.json`):**
  - `com.unity.render-pipelines.universal` (`17.3.0`)
  - `com.unity.xr.interaction.toolkit` (`3.3.2`), `com.unity.xr.openxr` (`1.16.1`), `com.unity.xr.management` (`4.6.1`)
  - `com.unity.inputsystem` (`1.20.2`)
  - `com.unity.ugui` (`2.0.0`)
  - `com.unity.ai.navigation` (`2.0.17`)
  - `com.unity.modules.accessibility` (`1.0.0`)

---

## Getting Started (Local Setup)

1. Install **Unity Hub** and **Unity `6000.3.30f1`** (with Windows/Android/OpenXR build support as needed).
2. Install **Git** and **Git LFS**, then run:
   ```bash
   git lfs install
   git clone <YOUR_GITHUB_REPO_URL>
   ```
   *(If you already cloned without Git LFS installed, run `git lfs install` and `git lfs pull` inside the repo.)*
3. Add the project folder in Unity Hub and open it with **`6000.3.30f1`**. First launch will generate `Library/` locally (this folder is gitignored).
4. **Endpoints / Google Sheets (Optional):**
   Create or edit `Assets/Resources/HeartlandEndpointsConfig.asset` (`Create -> Heartland -> Endpoints Config`) to configure:
   - `quizTelemetryUrl`
   - `taskTelemetryUrl`
   - `customizationTelemetryUrl`
   - Offline CSV export URLs (`textCsvExportUrl`, `quizCsvExportUrl`, `mediaCsvExportUrl`, `dialogueCsvExportUrl`)

---

## Core Architecture (`Assets/Heartland/`)

The refactored Heartland runtime lives under `Assets/Heartland/` and keeps scene responsibilities modular across desktop and VR:

- **Story Modules, Locations, Dialogue & Tasks:**
  - `Assets/Heartland/Scripts/Gameplay/ModuleManager.cs` — Unified controller driving CSV-loaded Modules -> Scenes -> Activities (`DialogueThenButton`, `DialogueThenTask`, `DialogueThenQuiz`), black-fade location/anchor teleportation, PC fixed camera framing, VR directional look-at reminders, continuous dialogue + uLipSync + subtitles, character click-to-skip, and task selection Google Sheets telemetry.
  - `Assets/Heartland/Scripts/Gameplay/TaskInteractableObject.cs` — Runtime handler attached to task props for hover glow, floating labels, desktop click + `< > ^ v` rotation buttons, and VR `XRGrabInteractable` pickup/rotation.
- **Character Customization & Visuals:**
  - `CharacterSystems` components (`CharacterCustomizationSession`, `PresetCarouselStageController`, `WardrobePanelController`, `CustomizerSlidersPageController`, `CustomizationDataCollector`)
  - `Assets/Heartland/Scripts/Character/CharacterHoverHighlight.cs` — Stencil-masked silhouette hover highlight for characters and task props.
  - `Assets/Heartland/Scripts/DialogueAndLipSync/BoZoULipSyncBridge.cs` — Bridges `uLipSync` (`BakedData` + `AudioClip` fallback), jaw sync, blinking, look-at, and natural talking/idle smile.
- **Cross-Platform Input & Telemetry:**
  - `Assets/Heartland/Scripts/Core/WorldPointerInteractable.cs` — Unified desktop raycast + XR ray/trigger + keyboard accessibility activation.
  - `Assets/Heartland/Scripts/Core/HeartlandEndpointsConfig.cs` & `GoogleSheetsTelemetryClient.cs` — Shared HTTP JSON telemetry client.
  - `Assets/Heartland/Scripts/Quiz/UnifiedQuizController.cs` — Quiz flow and telemetry reporting.
  - `XR Origin` (`PlayerLocomotionController`) & `EventSystem` (`PlatformInputRouter`).

---

## CSV Story & Task Authoring

Story modules, scenes, dialogue lines, and task objects are loaded from CSV resources (for example `Assets/Resources/Module1_SugarReduction.csv`).

- Full CSV schema and authoring rules: [Assets/Heartland/STORY_MODULES_CSV_AGENT_GUIDE.txt](Assets/Heartland/STORY_MODULES_CSV_AGENT_GUIDE.txt)
- Inside Unity, select `ModuleManager` and click **"Populate / Refresh Modules From CSV (Preserves Manual Scene Refs & Audio)"** to reload CSV text/settings without overwriting manually wired scene anchors, props, or audio clips.

---

## Useful Unity Editor Tools

Implemented in [Assets/Heartland/Editor/HeartlandSceneSetupEditor.cs](Assets/Heartland/Editor/HeartlandSceneSetupEditor.cs):

- `Tools -> Heartland -> Setup Refactored Heartland Scene` — Creates/wires `CharacterSystems`, `PlayerLocomotionController` on `XR Origin`, and `PlatformInputRouter` on `EventSystem`.
- `Tools -> Heartland -> Migrate Character Scripts -> Heartland (Preserves Data)` — Upgrades legacy character components onto `Heartland.*` equivalents and wires references on `ModuleManager`.
- `Tools -> Heartland -> Build Editable Stage + Wardrobe UI` — Builds editable scene previews for presets and the wardrobe canvas.
- `Tools -> Heartland -> Script & Scene Diagnostics` — Opens the Heartland Setup helper window.

---

## Repository Hygiene Notes

- `ProjectSettings/EditorSettings.asset` uses **Force Text** serialization (`m_SerializationMode: 2`).
- `.gitignore` excludes `Library/`, `Temp/`, `Obj/`, `Build/`, `Builds/`, `Logs/`, `UserSettings/`, `.vs/`, and generated `.csproj`/`.sln` files.
- `.gitattributes` enables `unityyamlmerge` for Unity YAML assets and Git LFS for binary media/models.
