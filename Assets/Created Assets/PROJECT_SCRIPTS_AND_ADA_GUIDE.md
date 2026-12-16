# Heartland Project Scripts, Auto-Setups & ADA Compliance Guide

This guide documents every custom and adapted script in `Assets/Arni Assets/`, `Assets/Arni Assets/CrossPlatform/`, `Assets/Editor/`, and `Assets/Plugins/WebGL/`.  
All runtime scripts are built to work across **PC Web Browser (WebGL)**, **WebVR / WebXR**, and **Desktop/Standalone VR**, with **ADA / WCAG 2.1 keyboard and screen-reader support**.

---

## 1. Quick-Start Workflows

### A. ADA Accessibility Setup (Start Here on Any New Scene)
1. Open your scene in Unity.
2. Open **Tools -> ADA Accessibility -> ADA Setup & Compliance Checker** (or run **Tools -> ADA Accessibility -> Auto-Setup All Buttons & Tab Order** directly).
3. Click **Auto-Setup Scene**:
   - Adds `AccessibleObject` to every `Button`, `Toggle`, `Slider`, `TMP_Dropdown`, `TMP_InputField`, and supported 3D interactables (`XRSimpleInteractable`, `CrossPlatformDoorInteractable`, `CharacterDialogueController`, `InteractableObject`).
   - Infers fallback labels from child `TMP_Text` / `Text` / GameObject names so unmapped controls never announce `null`.
   - Creates `AccessibilityTabManager` and a high-contrast `ADA_FocusIndicator` outline if missing, then builds top-to-bottom / left-to-right Tab order.
4. Click **Run ADA Audit** to flag missing `AccessibleObject`s, blank labels, small fixed fonts (`< 14pt`), or low WCAG text-to-background contrast (`< 4.5:1` normal / `< 3.0:1` large text).
5. **Runtime Dynamic Buttons**: `AccessibilityTabManager` keeps `autoAttachToUIControls` and `autoDiscoverNavigableItems` enabled by default, so buttons spawned dynamically at runtime (such as Character Creator outfit/color grids and Quiz buttons) are automatically tagged and added to `Tab` / `Shift+Tab`.

#### Keyboard & Screen Reader Controls (WebGL & Desktop)
- **`Tab` / `Shift + Tab`**: Move focus forward / backward across active UI & 3D `AccessibleObject`s (automatically scrolls parent `ScrollRect`s).
- **`Enter` / `Spacebar`**: Activate focused `Button`, `Toggle`, `TMP_Dropdown`, or 3D interactable (`OnAccessibilityActivate` / `onActivate`).
- **`Left` / `Right Arrow`**: Adjust focused `Slider` value (`10%` step or `1` on whole-number sliders) and announce percentage.
- **`Escape`**: Clear active keyboard focus outline.
- **WebGL Screen Reader**: `Assets/Plugins/WebGL/AccessibilityBridge.jslib` injects a hidden `aria-live="polite"` DOM element (`#unity-ada-live-region`) so NVDA, JAWS, and VoiceOver announce UI focus, quiz feedback, language switches, and subtitles in browser builds.

---

### B. Localization, Quiz CSVs & `OfflineDataBaker`
1. Open **Tools -> Bake Offline CSVs** (`OfflineDataBaker.cs`).
2. Either:
   - Paste your Google Sheets CSV export URLs and click **Download & Save to Resources**, **or**
   - Use **Import Text CSV / Import Quiz CSV / Import Media CSV** to copy local `.csv` files into `Assets/Resources/`.
3. Add a GameObject with `TranslationManager` to your scene:
   - Set **Text CSV Resource Name** (default `AquaData_Text`), **Quiz CSV Resource Name** (default `AquaData_Questions`), and **Media CSV Resource Name** (default `AquaData_Media`)—or drag `TextAsset` CSVs directly into **Override** fields if you prefer custom project CSV names.
   - Set **Current Language** (e.g. `en`, `it`, `fr`) matching your CSV column headers.

#### Required CSV Formats
1. **Text CSV (`type,id,<lang1>,<lang2>,...`)**
   - `type`: `h1`/`h2`/`h3` (mapped to ADA role `Heading`), `p` (`Text`), `button` (`Button`), or `Dialog`.
   - Example:
     ```csv
     type,id,en,it,fr
     button,Quiz1,Test Your Knowledge!,Metti alla prova le tue conoscenze!,Testez vos connaissances !
     ```
2. **Quiz CSV (`id,Final Question,Answer,<lang1>,<lang2>,...`)**
   - Set `UnifiedQuizController.quizID` to the row prefix (for example `"System"` loads `"SystemQ1"`, `"SystemQ2"`, etc.).
   - Question rows leave the `Answer` column blank (`TRUE`/`FALSE` in `Final Question`).
   - Answer rows immediately follow their question row with the same ID prefix and `TRUE` or `FALSE` in the `Answer` column.
   - Example:
     ```csv
     id,Final Question,Answer,en,it,fr
     SystemQ1,FALSE,,What is the difference...?,Qual è la differenza...?,Quelle est la différence...?
     SystemQ1A1,,TRUE,Coupled systems...,I sistemi accoppiati...,Les systèmes couplés...
     SystemQ1A2,,FALSE,Coupled systems do not...,I sistemi accoppiati non...,Les systèmes couplés n'utilisent...
     ```
3. **Media Alt-Text CSV (`id,type,<lang1>,<lang2>,...`)**
   - Used by `LocalizedElement` / `AccessibleObject` when `Is Media Object` is checked.

---

### C. Character Speech, Language Switching & ID-Based Dialogue CSV
`TranslationManager`, `BoZoULipSyncBridge`, and `CharacterDialogueController` support ID-based CSV dialogue text, audio clips named by ID, multi-language switching, and natural non-creepy smiling while talking:

1. **ID-Based Dialogue CSV + Audio Named by ID (`AquaData_Dialogue.csv` or `AquaData_Text.csv`)**:
   - Put dialogue lines in **`AquaData_Dialogue.csv`** (`id, en, it, fr` or `type, id, en, it, fr`) — or in `AquaData_Text.csv` with `type = dialogue` — and bake/import via **Tools -> Bake Offline CSVs**.
   - Name your `AudioClip` or uLipSync `BakedData` assets in `Resources` after the same **ID**:
     - `Assets/Resources/BakedData/{ID}_{lang}` (or `{ID}`) for pre-baked uLipSync assets
     - `Assets/Resources/Audio/{ID}_{lang}` (or `Audio/{ID}` or `Resources/{ID}`) for `AudioClip`s
   - On `CharacterDialogueController`:
     - Either enable **`Load Dialogue From CSV`** (optionally filter by **`Csv Dialogue Prefix`** or list explicit **`Csv Dialogue IDs`**), **or** set `Translation ID` on each `DialogueLine`, **or** call `PlayLineByID("Greeting1")`.
     - Subtitles resolve from CSV and audio/BakedData loads by ID automatically!
2. **Switching Languages**:
   - Wire a button/dropdown to `TranslationManager.SwitchLanguage("it")`, `CycleLanguage()`, `SwitchLanguageByIndex(int)`, or `CharacterDialogueController.SetCharacterLanguage("it")`.
   - If the player switches languages mid-line while `updateOrReplayActiveLineOnLanguageChange` is checked, the character immediately updates subtitles and speaks in the new language.
3. **Natural Talking Smile (`BoZoULipSyncBridge`)**:
   - **`Enable Talking Smile`** applies a warm smile (`talkingSmileWeight = 45%`, `idleSmileWeight = 35%` by default, both adjustable `0–100%`) with gentle eye squint (`smileEyeSquintRatio = 0.25`) paired with lifted friendly eyebrows (`Expression_Brows_Raised_L/R` via `smileBrowRaiseRatio = 0.55` + `talkingBrowExpressiveness = 10` and `Expression_Brows_Sad_L/R` via `smileInnerBrowSoftRatio = 0.15`) while zeroing angry/lowered brows (`clearAngryBrowsOnSmile = true`), ducking smile corners when the jaw/lips open wide (`smileMouthOpenDucking = 0.55`), and clamping extreme Animator smile/grimace blendshapes during speech so visemes never stack into a creepy grin.
4. **Stance & Facial Expression Sliders in Customizer**:
   - `HouseCustomizerAutoSetup` automatically wires `CharacterCreator.prefab`'s unwired `Stance` slider and `ExpressionSelect` scripts to `OutfitSystem`.
   - `SingleCharacterManager` automatically swaps the character's Animator to `CharacterCreatorCTRL.controller` while customizing in the Bedroom (so `Stance` and `Expression` work live) and restores your gameplay controller (e.g. `Main.controller`) when clicking **Done - Go to Kitchen**.

---

### D. Bedroom Customizer -> Kitchen Transition & House Interactions
1. **Auto-Setup in House Scene**:
   - Add `HouseCustomizerAutoSetup` to a manager GameObject, assign `OutfitSystem`, `CharacterCreator`, `XR Origin` (if VR), the Creator `Canvas`, `Bedroom Spawn`, and `Kitchen Spawn`.
   - Preserves your Canvas placement/scale, hides decals/broken alpha sliders, adds `< Rotate`, `Rotate >`, and `Done - Go to Kitchen` buttons, and keeps both mouse and XR raycasts working.
   - **Movement, Step Height, Camera & Jump Controls**:
     - PC WASD movement uses `CharacterController.Move` (or a `CapsuleCast` wall-slide sweep) so PC movement collides with house walls just like VR.
     - **`Max Step Offset`** (`0.2m` default) overrides `XR Origin`'s default `0.5m` `CharacterController.stepOffset` so you don't walk up onto chairs or low furniture while still climbing stairs.
     - Toggle **`Disable Player Movement`** (disables both PC WASD and VR locomotion), **`Disable PC Camera Movement`** (disables PC right-click camera look), **`Disable VR Jumping`**, and **`Disable PC Jumping`** (`Spacebar`, enabled/disabled just like VR jumping) in the Inspector, via **Tools -> Project Script Inspector & Tracker**, or at runtime via `SetPlayerMovementDisabled`, `SetPCCameraMovementDisabled`, `SetVRJumpingDisabled`, and `SetPCJumpingDisabled`.
2. **Inspecting Scripts & Undoing Auto-Added Items (`AutoAddedComponentTracker` & `ProjectScriptInspectorWindow`)**:
   - Open **Tools -> Project Script Inspector & Tracker**:
     - **Script Activity**: Live overview of what every custom/auto-setup script is doing in the scene (with live toggles and **Select** buttons).
     - **Tracked Additions (Undo)**: Lists everything recorded in `AutoAddedComponentTracker` with per-item, per-script, and **Undo ALL Tracked** buttons.
     - **Scan Existing Scene Once**: Scans scenes saved *before* `AutoAddedComponentTracker` existed for pre-existing auto-added objects/components so you can import them into the tracker or remove them safely.
   - You can also click **Undo Auto-Setup** in **Tools -> ADA Accessibility -> ADA Setup & Compliance Checker**, run **Tools -> ADA Accessibility -> Undo Last Auto-Setup**, or right-click **`AutoAddedComponentTracker`** -> **Undo All Tracked Additions**.
3. **Lip Sync Setup**:
   - On the BoZo character, attach `BoZoULipSyncBridge`, right-click its component header -> **Auto-Setup uLipSync Components & Wiring**.
   - Keep `syncJawWithLips = true` so `Expression_Jaw_Open` opens teeth/jaw along with `Expression_LipsA/I/U/E/O`.
4. **Clickable Character & Furniture Doors**:
   - `CharacterDialogueController` auto-configures a `CapsuleCollider` (note: **Is Trigger** can be enabled if using VR/mouse trigger interactions) + `XRSimpleInteractable` + Trigger/Grip/Mouse click.
   - Attach `CrossPlatformDoorInteractable` directly to any cabinet door or drawer mesh (no Blender hinge pivot required—choose `LeftEdge`, `RightEdge`, `BottomEdge`, `TopEdge`, or `SlideDrawer`).

---

## 2. Script Reference

### `Assets/Arni Assets/` (Core Accessibility, Localization & Quiz)
| Script | Purpose | Key Inspector Fields / Methods |
| :--- | :--- | :--- |
| **`UIThemeSettings.cs`** | Shared ScriptableObject theme asset (`Create -> Heartland -> UI Theme Settings`) controlling font, global font scale, panel/button/subtitle opacities, WCAG 2.1 contrast-safe colors, Quiz state colors, and minimum ADA font/button sizes across Customizer, Subtitles, Quiz prefabs, and future UIs. | `fontAsset`, `fontScaleMultiplier`, `enforceWCAGContrast`, `minimumReadableFontSize`, `panelOpacity`, `buttonOpacity`, `subtitleOpacity`, `quizSelectedColor`, `quizCorrectColor`, `quizIncorrectColor` |
| **`UIThemeManager.cs`** | Scene coordinator applying one `UIThemeSettings` asset to all `PresetOutfitCarouselCustomizer`, `CharacterDialogueController`, `UnifiedQuizController`, and `UIThemeApplier` components in a scene. | `activeTheme`, `applyToAllSceneUIsOnStart`, `ApplyThemeToAllSceneUIs()`, `SetTheme(UIThemeSettings)` |
| **`UIThemeApplier.cs`** | Drop-in component for Quiz prefabs or future UI panels/Canvases to automatically standardize fonts, opacity, colors, sizes, and WCAG contrast from `UIThemeSettings`. | `themeOverride`, `role`, `applyOnStart`, `scaleCanvasFromTheme`, `ApplyTheme()` |
| **`TranslationManager.cs`** | Loads Text/Quiz/Media CSVs, resolves `Resources/Audio/{id}_{lang}`, persists language in `PlayerPrefs`, fires `OnLanguageChanged`. | `currentLanguage`, `textCSVResourceName`, `quizCSVResourceName`, `SwitchLanguage(string)`, `CycleLanguage()`, `SwitchLanguageByIndex(int)`, `GetLocalizedAudioClip(id)` |
| **`AccessibleObject.cs`** | Stores ADA name, role, and usage hint; resolves CSV `targetID` or falls back to child text/object name; speaks via WebGL ARIA bridge. | `targetID`, `isMediaObject`, `fallbackName`, `fallbackRole`, `panelToMonitor`, `onActivate`, `SetFocus(bool)`, `Speak(string)` |
| **`AccessibilityTabManager.cs`** | Handles `Tab`/`Shift+Tab` cycling, `Enter`/`Spacebar` activation, `Slider` arrow keys, `ScrollRect` centering, focus outline, and runtime button auto-tagging. | `navigableItems`, `autoAttachToUIControls`, `autoDiscoverNavigableItems`, `sharedFocusIndicator`, `RefreshNavigableItems()`, `SetSilentTabIndex(...)` |
| **`LocalizedElement.cs`** | Attaches to any UI label/button/image/AudioSource to bind it to a `TranslationManager` CSV ID without overwriting placeholder text when missing. | `systemID`, `isMediaObject`, `Refresh()` |
| **`UnifiedQuizController.cs`** | Multi-question localized quiz with audio replay, ADA announcements, Tab sync, and Google Apps Script POST logging. Also works without `TranslationManager` via Inspector `questions`. | `quizID`, `questions`, `questionTitleText`, `answerButtons`, `submitButton`, `nextButton`, `RefreshQuizText()`, `PlayCurrentQuestionAudio()` |
| **`AutoAddedComponentTracker.cs`** | Records every component, helper GameObject, and disabled Behaviour added by Editor/runtime scripts so additions can be inspected and undone cleanly. | `entries`, `AddComponentTracked<T>(...)`, `UndoBySource(string)`, `UndoAll()` |
| **`ObjectStateSwitcher.cs`** | Swaps `objectsToDisable` / `objectsToEnable` and refreshes `AccessibilityTabManager` + optional screen reader announcement. | `objectsToDisable`, `objectsToEnable`, `enabledAnnouncement`, `TriggerSwitch()`, `SetState(bool)`, `Toggle()` |
| **`InteractableObject.cs`** | General 3D interactable trigger supporting Desktop mouse, VR/WebXR rays, keyboard ADA, `Animator` trigger, audio, and `UnityEvent`. | `animatorTriggerName`, `accessibilityAnnouncement`, `onInteract`, `Interact()` |

### `Assets/Arni Assets/CrossPlatform/` (BoZo Character, VR/WebGL House Flow & Data)
| Script | Purpose | Key Inspector Fields / Methods |
| :--- | :--- | :--- |
| **`SingleCharacterManager.cs`** | Single-character persistence via `PlayerPrefs` (IndexedDB on WebGL), platform texture cap (`_1024`), and Customization <-> Talking mode switching. | `character`, `creatorUIRoot`, `EnterCustomizationMode()`, `FinishCustomization()`, `SaveCharacterToPrefs()`, `LoadCharacterFromPrefs()` |
| **`HouseCustomizerAutoSetup.cs`** | Automated Bedroom->Kitchen wiring, EventSystem mouse/XR input switching, decal/alpha cleanup, Rotate/Done bar, wall-colliding PC WASD, `stepOffset` clamping, and movement/camera/PC+VR jump toggles. | `disablePlayerMovement`, `disablePCCameraMovement`, `disableVRJumping`, `disablePCJumping`, `maxStepOffset`, `SetPCJumpingDisabled(bool)` |
| **`PresetOutfitCarouselCustomizer.cs`** | Teen-safe 3D Sliding Preset Carousel centered directly on `mainCharacter` with Edit-Mode visual preview clones & smooth 96-segment selection pad (`BuildAllEditableInScene`) + Vertical 2-Column Wardrobe UI built directly into your own `customizerCanvas` (no anchors), BoZo UI Category Icons (togglable live to Text tabs), Stance & Expression sliders, all selectable clothes/body/accessories/overlays, toggleable `None (Remove)` on core clothes (`allowRemovingCoreClothing`) & base parts (`allowRemovingBaseParts`), toggleable `Customize+` Page 2, PC camera-panning lock, ADA Simplified Mode (`PresetsOnly` / `SkipToKitchenImmediately`), camera-parallel billboard, and character hover glow. | `visiblePresetsCount`, `customizerCanvas`, `selectionRing`, `scenePresetPreviewTransforms`, `lockPCCameraDuringCustomization`, `enableAdaMode`, `adaBehavior`, `BuildAllEditableInScene()`, `ConfirmAndFinishCustomization()` |
| **`CustomizerSlidersPageController.cs`** | Toggleable Page 2 (`Customize+`) controller inside `PresetOutfitCarouselCustomizer`: Body Shapes, Face Shapes, Bone Modifiers, Patterns (multi-garment, tile scale, channels 1–3), Decals (multi-garment, `+ Add`/`< Prev`/`Next >`, anchor bones, XYZ/Yaw/Pitch/Roll, colors), `Edit Garment Color`, and `Edit Skin Tone` (`Skin Tone`, `Shade`, `Highlights`, `Sclera`, `Sclera Edge`, `Tongue`). | `showBodySection`, `showFaceSection`, `showPatternsSection`, `showDecalsSection`, `showGarmentColorSection`, `showSkinToneSection`, `SelectTab(SlidersTab)` |
| **`CanvasBillboardToMainCamera.cs`** | Aligns any World Space Canvas (`PresetClothesCustomizer_Canvas`, Subtitle Canvas, etc.) parallel/tangent to `Camera.main`'s view plane live during Play Mode, with optional live position following relative to the camera. | `billboardMode`, `yAxisOnly`, `followCameraPosition`, `preservePlacedOffsetOnStart`, `turnSpeed`, `SnapToCameraNow()` |
| **`CharacterHoverHighlight.cs`** | Adds a stencil-masked glowing outer silhouette outline (`CharacterHoverMask.shader` + `CharacterHoverOutline.shader`) that ignores internal glasses/eyes/lashes/mouths (with translucent capsule fallback) on mouse hover or VR XR ray aim. | `glowColor`, `outlineWidth`, `glowIntensity`, `minOutlineBoundsSize`, `preferCapsuleOutlineOnly` |
| **`BedroomToKitchenTransition.cs`** | Head-locked fade-to-black overlay (works in VR/WebXR and flat WebGL), teleports character and XR/desktop player from Bedroom to Kitchen. | `characterRoot`, `playerRig`, `kitchenCharacterPoint`, `kitchenPlayerPoint`, `CompleteCustomizationAndMoveToKitchen()`, `ReturnToBedroom()` |
| **`XRWebGLCreatorAdapter.cs`** | Disables BoZo's desktop `CameraController`/`CharacterSpinner` in VR/WebXR while preserving Canvas transforms unless `overrideWorldCanvasPlacement` is enabled. | `mode`, `overrideWorldCanvasPlacement`, `TurnLeftHold(bool)`, `TurnRightHold(bool)` |
| **`WorldSpaceSVPicker.cs`** | Fixes HSV color map picking on `ScreenSpaceOverlay`, `ScreenSpaceCamera`, and VR/WebXR `WorldSpace` canvases. | `colorPicker`, `pickerHandle`, `Configure(...)` |
| **`BoZoULipSyncBridge.cs`** | Re-binds `uLipSyncBlendShape` across BoZo rig rebuilds, drives `Expression_LipsA/I/U/E/O` + `Expression_Jaw_Open`, blinking, `IsTalking` animator bool, and look-at. | `phonemeBindings`, `syncJawWithLips`, `Play(BakedData)`, `PlayClipFallback(AudioClip)`, `Stop()` |
| **`CharacterDialogueController.cs`** | Click/XR-ray/ADA conversation driver with `DialogueLine`, multi-language `localizedVariants`, `translationID`, auto-created World Space subtitles (or existing scene subtitles) orbiting around the character toward the player, and `TranslationManager` integration. | `lines`, `subtitleText`, `subtitlePanel`, `autoCreateSubtitleCanvasIfEmpty`, `rotateSubtitleAroundCharacter`, `subtitleOrbitOffset`, `NextLine()`, `SayBaked(...)`, `Say(...)` |
| **`CrossPlatformDoorInteractable.cs`** | Hinges/slides furniture doors without needing mesh-edge pivots; works via PC mouse, VR/WebXR trigger & grip, and keyboard ADA. | `hingeMode`, `openAngle`, `slideDistance`, `Toggle()`, `SetOpen(bool)` |
| **`CustomizationDataCollector.cs`** | Captures outfit choices, colors, sliders, bone modifications, timings, and choice history to `PlayerPrefs`, local CSV/JSON, and Google Apps Script POST. | `googleScriptURL`, `SubmitFinalCustomization()`, `RecordChoice(...)` |
| **`HouseLightingAndStyleOverhaul.cs`** | Non-destructive stylized interior overhaul (`Arni/StylizedSoftInterior` shader in `Assets/Arni Assets/Resources/`): wrapped diffuse + `fwidth` bevel softening removes harsh low-poly edges, satin finish removes plastic glare, warm Trilight + URP `Volume` bloom/tonemapping harmonizes rooms with BoZo characters, and supports full revert. | `environmentRoots`, `lightWrap`, `bevelEdgeSoftening`, `antiPlasticMatteFactor`, `ApplyFullOverhaul()`, `RevertOverhaulAndRestoreOriginals()` |

### `Assets/Editor/` & `Assets/Plugins/WebGL/`
| File | Purpose | Menu / Access |
| :--- | :--- | :--- |
| **`ADAAccessibilityAutoSetup.cs`** | Auto-attaches `AccessibleObject` to all buttons/controls, creates Tab manager & focus outline, rebuilds Tab order, and runs WCAG contrast/label audits. | **Tools -> ADA Accessibility -> ...** |
| **`ProjectScriptInspectorWindow.cs`** | Dashboard showing what every custom/auto-setup script is doing, tracked Undo manager, and one-time scanner for pre-existing scenes. | **Tools -> Project Script Inspector & Tracker** |
| **`OfflineDataBaker.cs`** | Downloads Google Sheet CSV tabs or imports local `.csv` files directly into `Assets/Resources/` with UTF-8 encoding and timeout protection. | **Tools -> Bake Offline CSVs** |
| **`AccessibilityBridge.jslib`** | WebGL Emscripten plugin implementing `AnnounceToScreenReaderJS` via a hidden `aria-live="polite"` DOM element. | Auto-compiled into WebGL builds |
