using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Bozo.ModularCharacters;
using Heartland.Core;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Heartland.Character
{
    /// <summary>
    /// Owns ONLY the 3D Sliding Preset Carousel stage:
    /// - Spawning preview slots centered on mainCharacter
    /// - Edit-Mode editable preview clones + high-poly smooth 96-segment PresetSelectionRing
    /// - Sequential BMAC_SaveSystem loading so textures never corrupt
    /// - Smooth sliding, character rotation, PresetClickProxy click/ray selection, and CharacterHoverHighlight.
    /// </summary>
    [DefaultExecutionOrder(-300)]
    public class PresetCarouselStageController : MonoBehaviour
    {
        public enum VisibleSlotCount
        {
            Two = 2,
            Three = 3,
            Four = 4
        }

        public sealed class CarouselSlot
        {
            public int presetIndex;
            public string presetName;
            public GameObject root;
            public OutfitSystem outfitSystem;
            public float yawOffset;
            public float expressionValue;
            public bool isLoaded;
            public bool isLoading;
        }

        private const string TrackerTag = nameof(PresetCarouselStageController);
        private const string DefaultCreatorCtrlPath = "Assets/BoZo_StylizedModularCharacters/Animations/CharacterCreatorCTRL.controller";

        [Header("Core References")]
        [SerializeField] private OutfitSystem mainCharacter;
        [SerializeField] private GameObject characterTemplatePrefab;
        [SerializeField] private RuntimeAnimatorController customizationAnimatorController;
        [SerializeField] private OutfitSystem.TextureSize previewTextureSize = OutfitSystem.TextureSize._512;

        [Header("3D Sliding Carousel")]
        [SerializeField] private VisibleSlotCount visiblePresetsCount = VisibleSlotCount.Three;
        [SerializeField] private float slotSpacing = 0.9f;
        [SerializeField] private float arcDepth = 0.14f;
        [SerializeField] private float selectedForwardOffset = 0.28f;
        [SerializeField] private float selectedScale = 1.07f;
        [SerializeField] private float slideSpeed = 8f;
        [SerializeField] private bool wrapAroundCarousel = true;
        [SerializeField] private float characterTurnSpeed = 120f;

        [Header("Editable Stage, Selection Disc & Manual Previews")]
        [SerializeField] private Transform carouselRoot;
        [SerializeField] private GameObject selectionRing;
        [Range(32, 128)] [SerializeField] private int selectionRingSegments = 96;
        [SerializeField] private Vector3 selectionRingScale = new Vector3(0.75f, 0.01f, 0.75f);
        [SerializeField] private Color selectionRingColor = new Color(0.22f, 0.54f, 0.92f, 1f);
        [SerializeField] private bool useManualPreviewPositionsOnPlay = false;
        [SerializeField] private List<Transform> scenePresetPreviewTransforms = new List<Transform>();

        [Header("Presets")]
        [SerializeField] private bool autoLoadPresetsIfEmpty = true;
        [SerializeField] private bool skipUndressedDefaultPresets = true;
        [SerializeField] private List<DataObject> characterPresets = new List<DataObject>();

        [Header("Hover Glow")]
        [SerializeField] private bool enableHoverGlow = true;
        [SerializeField] private Color hoverGlowColor = new Color(0.25f, 0.85f, 1.0f, 1.0f);
        [SerializeField] private bool useCapsuleOutlineOnly = false;

        public event Action<int> OnSelectionChanged;
        public event Action<OutfitSystem> OnSlotLoaded;

        private readonly List<CarouselSlot> carouselSlots = new List<CarouselSlot>();
        private readonly Dictionary<DataObject, CharacterData> cachedPresetData = new Dictionary<DataObject, CharacterData>();
        private readonly List<Vector3> cachedManualLocalPositions = new List<Vector3>();
        private readonly List<Quaternion> cachedManualLocalRotations = new List<Quaternion>();

        private Material selectionRingMaterial;
        private Mesh smoothDiscMesh;
        private Vector3 stageWorldPos;
        private Quaternion stageWorldRot = Quaternion.identity;
        private Vector3 mainCharSavedPos;
        private Quaternion mainCharSavedRot;
        private bool mainCharHiddenOffstage;
        private bool isFinalizing;

        private int selectedIndex;
        private int windowStartIndex;
        private float currentVisualWindowStart;
        private float spinDirection;
        private bool isInitialized;
        private Action<OutfitSystem> ensureClothedCallback;

        public int SelectedIndex => selectedIndex;
        public int SlotCount => carouselSlots.Count;
        public OutfitSystem MainCharacter => mainCharacter;
        public Vector3 StageWorldPos => stageWorldPos;
        public Quaternion StageWorldRot => stageWorldRot;
        public CarouselSlot SelectedSlot => (selectedIndex >= 0 && selectedIndex < carouselSlots.Count) ? carouselSlots[selectedIndex] : null;
        public OutfitSystem SelectedPreviewCharacter => SelectedSlot?.outfitSystem;

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (customizationAnimatorController == null)
                customizationAnimatorController = UnityEditor.AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(DefaultCreatorCtrlPath);
        }
#endif

        private void Awake()
        {
            ResolveReferences();
            LoadPresetsIfNeeded();
        }

        public void InitializeStage(Action<OutfitSystem> onSlotClothed = null)
        {
            ensureClothedCallback = onSlotClothed;
            isInitialized = false;
            ResolveReferences();
            LoadPresetsIfNeeded();
            SpawnCarouselSlots();
            HideMainCharacterOffstage();
            SelectPreset(0, snapPosition: true);
            UpdateCarouselSlidePositions();
        }

        public void MarkInitialized() => isInitialized = true;

        public async Task WarmupAllPresetsAsync()
        {
            await Task.Yield();
            if (this == null || carouselSlots.Count == 0) return;

            int visible = Mathf.Min(GetEffectiveVisibleCount(), carouselSlots.Count);
            var ordered = new List<int>(carouselSlots.Count);

            for (int offset = 0; offset < visible; offset++)
            {
                int idx = WrapOrClampIndex(windowStartIndex + offset);
                if (!ordered.Contains(idx)) ordered.Add(idx);
            }
            for (int i = 0; i < carouselSlots.Count; i++)
                if (!ordered.Contains(i)) ordered.Add(i);

            for (int k = 0; k < ordered.Count; k++)
            {
                int slotIdx = ordered[k];
                CarouselSlot slot = carouselSlots[slotIdx];
                if (slot == null || slot.outfitSystem == null) continue;

                while (slot.isLoading && this != null)
                    await Task.Yield();
                if (this == null) return;

                if (!slot.isLoaded)
                {
                    await EnsureSlotLoadedAsync(slot, slotIdx);
                    if (this == null) return;
                }

                if (k >= visible)
                {
                    await Task.Yield();
                    await Task.Yield();
                    await Task.Yield();
                    if (this == null) return;
                }
            }
        }

        private void Update()
        {
            if (!isInitialized || carouselSlots.Count == 0) return;
            UpdateCarouselSlidePositions();

            if (Mathf.Abs(spinDirection) > 0.01f && selectedIndex >= 0 && selectedIndex < carouselSlots.Count)
                carouselSlots[selectedIndex].yawOffset += spinDirection * characterTurnSpeed * Time.deltaTime;
        }

        private void OnDestroy()
        {
            if (mainCharHiddenOffstage && mainCharacter != null && !isFinalizing)
                mainCharacter.transform.SetPositionAndRotation(mainCharSavedPos, mainCharSavedRot);

            if (selectionRingMaterial != null) Destroy(selectionRingMaterial);
            if (smoothDiscMesh != null) Destroy(smoothDiscMesh);
            cachedPresetData.Clear();
            carouselSlots.Clear();
        }

        public void SetSpinDirection(float dir) => spinDirection = dir;
        public void SlideLeft() => StepSelection(-1);
        public void SlideRight() => StepSelection(1);

        public void SelectPreset(int index, bool snapPosition = false)
        {
            if (carouselSlots.Count == 0) return;
            selectedIndex = Mathf.Clamp(index, 0, carouselSlots.Count - 1);
            int visible = GetEffectiveVisibleCount();

            if (carouselSlots.Count <= visible) windowStartIndex = 0;
            else if (snapPosition || !IsIndexInWindow(selectedIndex, windowStartIndex, visible, carouselSlots.Count))
                windowStartIndex = WrapOrClampIndex(selectedIndex - (visible - 1) / 2);

            if (snapPosition) currentVisualWindowStart = windowStartIndex;

            if (isInitialized && !carouselSlots[selectedIndex].isLoaded && !carouselSlots[selectedIndex].isLoading)
                _ = EnsureSlotLoadedAsync(carouselSlots[selectedIndex], selectedIndex);

            OnSelectionChanged?.Invoke(selectedIndex);
        }

        public void SetSelectedExpression(float expressionIndex)
        {
            CarouselSlot slot = SelectedSlot;
            if (slot == null) return;
            slot.expressionValue = expressionIndex;
            ApplySlotExpression(slot);
        }

        public async Task ApplySelectedPresetToMainAsync(Action<OutfitSystem> ensureClothedCallback = null)
        {
            isFinalizing = true;
            try
            {
                ResolveReferences();
                if (mainCharacter != null)
                {
                    OutfitSystem chosen = SelectedPreviewCharacter;
                    CharacterData data = null;
                    float chosenExpr = SelectedSlot != null ? SelectedSlot.expressionValue : 0f;

                    if (chosen != null)
                    {
                        ensureClothedCallback?.Invoke(chosen);
                        data = BMAC_SaveSystem.GetCharacterData(chosen);
                    }
                    else if (characterPresets != null && characterPresets.Count > 0)
                    {
                        LoadPresetsIfNeeded();
                        data = GetCachedCharacterData(characterPresets[Mathf.Clamp(selectedIndex, 0, characterPresets.Count - 1)]);
                    }

                    if (mainCharHiddenOffstage)
                    {
                        mainCharacter.transform.SetPositionAndRotation(mainCharSavedPos, mainCharSavedRot);
                        mainCharHiddenOffstage = false;
                    }

                    if (data != null)
                    {
                        await LoadCharacterSafelyAsync(mainCharacter, data);
                        if (mainCharacter != null && mainCharacter.animator != null)
                            SetAnimatorFloatIfExists(mainCharacter.animator, "Expression", chosenExpr);
                    }
                }

                HideStage();
            }
            finally
            {
                isFinalizing = false;
            }
        }

        public void HideStage()
        {
            if (carouselRoot != null) carouselRoot.gameObject.SetActive(false);
            if (selectionRing != null) selectionRing.SetActive(false);
        }

        public string GetSelectedPresetLabel()
        {
            if (carouselSlots.Count == 0) return "Character Preset";
            CarouselSlot slot = carouselSlots[selectedIndex];
            return $"{slot.presetName}  ({selectedIndex + 1}/{carouselSlots.Count})";
        }

        [ContextMenu("Build Editable Preset Previews & Circle in Scene")]
        public void BuildEditableStagePreviewsInScene()
        {
            ResolveReferences();
            ClearEditModeCharacterPreviews();
            EnsureCarouselRootAndTransform(isEditModeBuild: true);
            CreateSelectionRing(isEditModeBuild: true);

            GameObject template = ResolveTemplatePrefab(out bool clonedFromMain);
            if (template == null) return;

            int visible = Mathf.Clamp((int)visiblePresetsCount, 2, 4);
            float halfSpan = (visible - 1) * 0.5f;
            scenePresetPreviewTransforms.Clear();

            for (int i = 0; i < visible; i++)
            {
                float centeredSlot = i - halfSpan;
                float normDist = halfSpan > 0.01f ? Mathf.Abs(centeredSlot) / halfSpan : 0f;
                bool isSel = i == 0;
                Vector3 localPos = new Vector3(-centeredSlot * slotSpacing, 0f, (normDist * normDist) * arcDepth + (isSel ? selectedForwardOffset : 0f));

                GameObject preview = Instantiate(template, carouselRoot);
                preview.name = $"EditPreview_Slot_{i}";
                preview.transform.localPosition = localPos;
                preview.transform.localRotation = Quaternion.identity;
                preview.transform.localScale = Vector3.one * (isSel ? selectedScale : 1f);
                StripGameplayScriptsForEditPreview(preview, clonedFromMain);

#if UNITY_EDITOR
                if (!Application.isPlaying) UnityEditor.Undo.RegisterCreatedObjectUndo(preview, "Create EditPreview_Slot");
#endif
                scenePresetPreviewTransforms.Add(preview.transform);
                if (isSel && selectionRing != null)
                {
                    float ringY = Mathf.Abs(selectionRing.transform.localPosition.y) > 0.0001f ? selectionRing.transform.localPosition.y : 0.015f;
                    selectionRing.transform.localPosition = new Vector3(localPos.x, ringY, localPos.z);
                    selectionRing.SetActive(true);
                }
            }

#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        [ContextMenu("Clear Edit-Mode Character Previews")]
        public void ClearEditModeCharacterPreviews()
        {
            for (int i = 0; i < scenePresetPreviewTransforms.Count; i++)
            {
                Transform t = scenePresetPreviewTransforms[i];
                if (t == null || (mainCharacter != null && t.gameObject == mainCharacter.gameObject)) continue;
                if (Application.isPlaying) Destroy(t.gameObject);
                else DestroyImmediate(t.gameObject);
            }
            scenePresetPreviewTransforms.Clear();

            if (carouselRoot != null)
            {
                for (int i = carouselRoot.childCount - 1; i >= 0; i--)
                {
                    Transform ch = carouselRoot.GetChild(i);
                    if (mainCharacter != null && ch.gameObject == mainCharacter.gameObject) continue;
                    if (ch.name.StartsWith("EditPreview_Slot_", StringComparison.Ordinal))
                    {
                        if (Application.isPlaying) Destroy(ch.gameObject);
                        else DestroyImmediate(ch.gameObject);
                    }
                }
            }
        }

        private void StepSelection(int delta)
        {
            if (carouselSlots.Count == 0) return;
            int visible = Mathf.Min(GetEffectiveVisibleCount(), carouselSlots.Count);
            int nextIndex = wrapAroundCarousel
                ? WrapOrClampIndex(selectedIndex + delta)
                : Mathf.Clamp(selectedIndex + delta, 0, carouselSlots.Count - 1);

            if (carouselSlots.Count > visible)
                windowStartIndex = WrapOrClampIndex(windowStartIndex + delta);

            SelectPreset(nextIndex);
        }

        private int GetEffectiveVisibleCount() =>
            (useManualPreviewPositionsOnPlay && scenePresetPreviewTransforms.Count >= 2)
                ? Mathf.Clamp(scenePresetPreviewTransforms.Count, 2, 4)
                : Mathf.Clamp((int)visiblePresetsCount, 2, 4);

        private int WrapOrClampIndex(int idx)
        {
            int count = carouselSlots.Count;
            if (count <= 0) return 0;
            return wrapAroundCarousel ? ((idx % count) + count) % count : Mathf.Clamp(idx, 0, count - 1);
        }

        private static bool IsIndexInWindow(int idx, int start, int visible, int total)
        {
            for (int offset = 0; offset < visible; offset++)
                if (((start + offset) % total) == idx) return true;
            return false;
        }

        private void ResolveReferences()
        {
            if (mainCharacter == null) mainCharacter = FindSceneMainCharacter();
            if (mainCharacter != null) { stageWorldPos = mainCharacter.transform.position; stageWorldRot = mainCharacter.transform.rotation; }
            else { stageWorldPos = transform.position; stageWorldRot = transform.rotation; }

            if (customizationAnimatorController == null)
            {
                var session = FindFirstObjectByType<CharacterCustomizationSession>();
                if (session != null) customizationAnimatorController = session.CustomizationAnimatorController;
            }
        }

        public static OutfitSystem FindSceneMainCharacter()
        {
            OutfitSystem[] all = FindObjectsByType<OutfitSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (OutfitSystem sys in all)
            {
                if (sys == null || IsPreviewClone(sys.gameObject)) continue;
                return sys;
            }
            return all.Length > 0 ? all[0] : null;
        }

        private static bool IsPreviewClone(GameObject go)
        {
            if (go == null) return false;
            string n = go.name;
            if (n.StartsWith("EditPreview_Slot_", StringComparison.Ordinal) ||
                n.StartsWith("PresetPreview_", StringComparison.Ordinal))
                return true;
            return go.transform.parent != null && string.Equals(go.transform.parent.name, "PresetCarouselStage", StringComparison.Ordinal);
        }

        private GameObject ResolveTemplatePrefab(out bool clonedFromSceneMain)
        {
            clonedFromSceneMain = false;
            GameObject template = characterTemplatePrefab != null ? characterTemplatePrefab : Resources.Load<GameObject>("BSMC_CharacterMergedBase");
            if (template == null && mainCharacter != null)
            {
                template = mainCharacter.gameObject;
                clonedFromSceneMain = mainCharacter.initalized;
            }
            return template;
        }

        private void LoadPresetsIfNeeded()
        {
            if (!autoLoadPresetsIfEmpty || characterPresets.Count > 0) return;
            DataObject[] loaded = Resources.LoadAll<DataObject>("Base");
            if (loaded == null || loaded.Length == 0) return;

            Array.Sort(loaded, (a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            foreach (DataObject preset in loaded)
            {
                if (preset == null) continue;
                if (skipUndressedDefaultPresets && !PresetHasOuterClothes(preset)) continue;
                characterPresets.Add(preset);
            }
        }

        private bool PresetHasOuterClothes(DataObject preset)
        {
            CharacterData data = GetCachedCharacterData(preset);
            if (data == null || data.outfitDatas == null) return false;

            bool hasTop = false, hasBottom = false;
            for (int i = 0; i < data.outfitDatas.Count; i++)
            {
                string path = data.outfitDatas[i].outfit;
                if (string.IsNullOrEmpty(path)) continue;
                if (path.StartsWith("Overall/", StringComparison.OrdinalIgnoreCase)) { hasTop = true; hasBottom = true; }
                else if (path.StartsWith("Top/", StringComparison.OrdinalIgnoreCase)) hasTop = true;
                else if (path.StartsWith("Bottom/", StringComparison.OrdinalIgnoreCase)) hasBottom = true;
            }
            return hasTop && hasBottom;
        }

        private CharacterData GetCachedCharacterData(DataObject preset)
        {
            if (preset == null) return null;
            if (cachedPresetData.TryGetValue(preset, out CharacterData cached)) return cached;
            CharacterData data = preset.GetCharacterData();
            cachedPresetData[preset] = data;
            return data;
        }

        private void EnsureCarouselRootAndTransform(bool isEditModeBuild)
        {
            if (carouselRoot == null)
            {
                GameObject existing = GameObject.Find("PresetCarouselStage");
                if (existing != null) carouselRoot = existing.transform;
            }

            if (carouselRoot == null)
            {
                GameObject stageObj = (!isEditModeBuild && Application.isPlaying)
                    ? HeartlandComponentTracker.CreateGameObjectTracked("PresetCarouselStage", TrackerTag)
                    : new GameObject("PresetCarouselStage");
#if UNITY_EDITOR
                if (!Application.isPlaying) UnityEditor.Undo.RegisterCreatedObjectUndo(stageObj, "Create PresetCarouselStage");
#endif
                carouselRoot = stageObj.transform;
            }
            carouselRoot.SetPositionAndRotation(stageWorldPos, stageWorldRot);
            carouselRoot.gameObject.SetActive(true);
        }

        private void SpawnCarouselSlots()
        {
            carouselSlots.Clear();
            EnsureCarouselRootAndTransform(isEditModeBuild: false);

            cachedManualLocalPositions.Clear();
            cachedManualLocalRotations.Clear();
            if (useManualPreviewPositionsOnPlay && scenePresetPreviewTransforms != null)
            {
                foreach (Transform pt in scenePresetPreviewTransforms)
                {
                    if (pt == null) continue;
                    cachedManualLocalPositions.Add(carouselRoot.InverseTransformPoint(pt.position));
                    cachedManualLocalRotations.Add(Quaternion.Inverse(carouselRoot.rotation) * pt.rotation);
                }
            }

            ClearEditModeCharacterPreviews();
            CreateSelectionRing(isEditModeBuild: false);

            GameObject template = ResolveTemplatePrefab(out bool clonedFromSceneMain);
            if (template == null) return;

            int total = Mathf.Max(characterPresets.Count, GetEffectiveVisibleCount());
            GameObject holder = new GameObject("_CarouselSpawnHolder");
            holder.SetActive(false);

            try
            {
                for (int i = 0; i < total; i++)
                {
                    string presetName = (i < characterPresets.Count && characterPresets[i] != null) ? characterPresets[i].name : $"Character {i + 1}";
                    GameObject clone = Instantiate(template, stageWorldPos, stageWorldRot, holder.transform);
                    clone.SetActive(false);
                    clone.transform.SetParent(carouselRoot, true);
                    clone.name = $"PresetPreview_{presetName}";

                    StripGameplayScriptsForPlayPreview(clone, clonedFromSceneMain);
                    OutfitSystem sys = clone.GetComponent<OutfitSystem>();
                    if (sys == null) { Destroy(clone); continue; }

                    sys.loadMode = OutfitSystem.LoadMode.Manual;
                    sys.characterData = null;
                    sys.isStatic = false;
                    sys.async = false;
                    sys.cleanAfterMerge = false;
                    sys.cleanScriptsAfterPrefab = false;
                    sys._textureSize = previewTextureSize;
                    if (mainCharacter != null && mainCharacter.mergeMaterial != null && sys.mergeMaterial == null)
                        sys.mergeMaterial = mainCharacter.mergeMaterial;
                    if (sys.animator != null && customizationAnimatorController != null)
                        sys.animator.runtimeAnimatorController = customizationAnimatorController;

                    int slotIdx = carouselSlots.Count;
                    AddClickableHandle(clone, slotIdx);

                    clone.SetActive(true);
                    CarouselSlot slot = new CarouselSlot { presetIndex = slotIdx, presetName = presetName, root = clone, outfitSystem = sys };
                    sys.OnMergeComplete.AddListener(() => ApplySlotExpression(slot));
                    sys.OnColorChanged.AddListener(() => ApplySlotExpression(slot));
                    carouselSlots.Add(slot);
                }
            }
            finally
            {
                Destroy(holder);
            }
        }

        private async Task EnsureSlotLoadedAsync(CarouselSlot slot, int presetIndex)
        {
            if (slot == null || slot.outfitSystem == null || slot.isLoaded || slot.isLoading) return;
            slot.isLoading = true;
            if (slot.root != null && !slot.root.activeSelf) slot.root.SetActive(true);

            try
            {
                if (presetIndex >= 0 && presetIndex < characterPresets.Count && characterPresets[presetIndex] != null)
                {
                    CharacterData data = GetCachedCharacterData(characterPresets[presetIndex]);
                    if (data != null)
                    {
                        await LoadCharacterSafelyAsync(slot.outfitSystem, data);
                        if (this == null || slot.outfitSystem == null) return;
                    }
                }

                if (slot.outfitSystem.animator != null && customizationAnimatorController != null)
                {
                    slot.outfitSystem.animator.runtimeAnimatorController = customizationAnimatorController;
                    slot.outfitSystem.animator.Rebind();
                    slot.outfitSystem.SetStance(slot.outfitSystem.stance);
                    ApplySlotExpression(slot);
                }

                ensureClothedCallback?.Invoke(slot.outfitSystem);
                slot.isLoaded = true;
                OnSlotLoaded?.Invoke(slot.outfitSystem);
            }
            finally
            {
                slot.isLoading = false;
            }
        }

        public async Task LoadCharacterSafelyAsync(OutfitSystem target, CharacterData data)
        {
            if (target == null || data == null) return;
            if (!target.initalized) target.Init();

            float wait = 12f;
            while (target != null && (BMAC_SaveSystem.isLoading || target.isloading || target.isMerging) && wait > 0f && this != null)
            {
                wait -= Time.deltaTime;
                await Task.Yield();
            }
            if (target == null || this == null) return;

            bool loaded = false;
            UnityAction onLoaded = () => loaded = true;
            target.OnCharacterLoaded += onLoaded;

            try
            {
                await target.LoadCharacter(data);
                if (target == null || this == null) return;

                float elapsed = 0f;
                while (target != null && !loaded && elapsed < 12f && this != null)
                {
                    if (elapsed > 0.25f && !BMAC_SaveSystem.isLoading && !target.isloading && !target.isMerging) break;
                    elapsed += Time.deltaTime;
                    await Task.Yield();
                }

                float settle = 5f;
                while (target != null && (BMAC_SaveSystem.isLoading || target.isloading || target.isMerging || target.isUpdatingTexture) && settle > 0f && this != null)
                {
                    settle -= Time.deltaTime;
                    await Task.Yield();
                }

                if (target != null && target.GetCharacterBody() != null) target.GetCharacterBody().enabled = true;
            }
            finally
            {
                if (target != null) target.OnCharacterLoaded -= onLoaded;
            }
        }

        private void UpdateCarouselSlidePositions()
        {
            int total = carouselSlots.Count;
            if (total == 0) return;
            int visible = Mathf.Min(GetEffectiveVisibleCount(), total);

            float targetWindow = windowStartIndex;
            if (wrapAroundCarousel && total > visible)
            {
                float diff = Mathf.Repeat((targetWindow - currentVisualWindowStart) + total * 0.5f, total) - total * 0.5f;
                currentVisualWindowStart = Mathf.Repeat(currentVisualWindowStart + diff * Mathf.Min(1f, Time.deltaTime * slideSpeed), total);
            }
            else
            {
                currentVisualWindowStart = Mathf.Lerp(currentVisualWindowStart, targetWindow, Time.deltaTime * slideSpeed);
            }

            bool useCustomPads = useManualPreviewPositionsOnPlay && cachedManualLocalPositions.Count >= visible;
            float halfSpan = (visible - 1) * 0.5f;

            for (int i = 0; i < total; i++)
            {
                CarouselSlot slot = carouselSlots[i];
                if (slot.root == null) continue;

                float relSlot = i - currentVisualWindowStart;
                if (wrapAroundCarousel && total > visible)
                    relSlot = Mathf.Repeat(relSlot + total * 0.5f, total) - total * 0.5f;

                bool inRange = relSlot >= -0.65f && relSlot <= (visible - 1) + 0.65f;
                bool active = inRange || slot.isLoading;
                if (slot.root.activeSelf != active) slot.root.SetActive(active);
                if (!active) continue;

                if (!inRange && slot.isLoading)
                {
                    slot.root.transform.localPosition = new Vector3(0f, -60f, 0f);
                    continue;
                }

                bool isSelected = i == selectedIndex;
                Vector3 localPos;
                Quaternion localRot;
                if (useCustomPads)
                {
                    localPos = SampleLocalPadTrack(relSlot, visible, out Quaternion padRot);
                    localRot = padRot * Quaternion.Euler(0f, slot.yawOffset, 0f);
                    if (isSelected) localPos += (padRot * Vector3.forward) * selectedForwardOffset;
                }
                else
                {
                    float centered = relSlot - halfSpan;
                    float normDist = halfSpan > 0.01f ? Mathf.Abs(centered) / halfSpan : 0f;
                    localPos = new Vector3(-centered * slotSpacing, 0f, (normDist * normDist) * arcDepth + (isSelected ? selectedForwardOffset : 0f));
                    localRot = Quaternion.Euler(0f, slot.yawOffset, 0f);
                }

                slot.root.transform.SetLocalPositionAndRotation(localPos, localRot);

                float edgeVis = relSlot < 0f ? Mathf.Clamp01(1f + relSlot / 0.65f) : (relSlot > visible - 1 ? Mathf.Clamp01(1f - (relSlot - (visible - 1)) / 0.65f) : 1f);
                slot.root.transform.localScale = Vector3.one * ((isSelected ? selectedScale : 1f) * edgeVis);

                if (isSelected && selectionRing != null)
                {
                    selectionRing.SetActive(true);
                    float ringY = Mathf.Abs(selectionRing.transform.localPosition.y) > 0.0001f ? selectionRing.transform.localPosition.y : 0.015f;
                    selectionRing.transform.localPosition = new Vector3(localPos.x, ringY, localPos.z);
                }
            }
        }

        private Vector3 SampleLocalPadTrack(float relSlot, int visible, out Quaternion localRot)
        {
            int low = Mathf.Clamp(Mathf.FloorToInt(relSlot), 0, visible - 1);
            int high = Mathf.Clamp(low + 1, 0, visible - 1);
            float frac = relSlot - low;

            localRot = Quaternion.Slerp(cachedManualLocalRotations[low], cachedManualLocalRotations[high], Mathf.Clamp01(frac));
            if (relSlot < 0f && visible >= 2) return cachedManualLocalPositions[low] + (cachedManualLocalPositions[1] - cachedManualLocalPositions[low]) * relSlot;
            if (relSlot > visible - 1 && visible >= 2)
            {
                Vector3 last = cachedManualLocalPositions[visible - 1];
                return last + (last - cachedManualLocalPositions[visible - 2]) * (relSlot - (visible - 1));
            }
            return Vector3.Lerp(cachedManualLocalPositions[low], cachedManualLocalPositions[high], frac);
        }

        private void HideMainCharacterOffstage()
        {
            if (mainCharacter == null || mainCharHiddenOffstage) return;
            mainCharSavedPos = mainCharacter.transform.position;
            mainCharSavedRot = mainCharacter.transform.rotation;
            mainCharacter.transform.position = mainCharSavedPos + new Vector3(0f, -60f, 0f);
            mainCharHiddenOffstage = true;
        }

        private void AddClickableHandle(GameObject previewObj, int slotIndex)
        {
            CapsuleCollider col = previewObj.GetComponent<CapsuleCollider>();
            if (col == null)
            {
                col = previewObj.AddComponent<CapsuleCollider>();
                col.center = new Vector3(0f, 0.9f, 0f);
                col.radius = 0.32f;
                col.height = 1.75f;
                col.isTrigger = false;
            }

            XRSimpleInteractable interactable = previewObj.GetComponent<XRSimpleInteractable>()
                ?? previewObj.AddComponent<XRSimpleInteractable>();
            if (!interactable.colliders.Contains(col))
            {
                interactable.colliders.Add(col);
                interactable.enabled = false;
                interactable.enabled = true;
            }

            PresetClickProxy proxy = previewObj.GetComponent<PresetClickProxy>()
                ?? previewObj.AddComponent<PresetClickProxy>();
            proxy.Init(this, slotIndex, interactable);

            CharacterHoverHighlight hover = previewObj.GetComponent<CharacterHoverHighlight>();
            if (enableHoverGlow)
            {
                if (hover == null) hover = previewObj.AddComponent<CharacterHoverHighlight>();
                hover.enabled = true;
                hover.Configure(hoverGlowColor, capsuleOnly: useCapsuleOutlineOnly);
            }
            else if (hover != null) hover.enabled = false;
        }

        private static void StripGameplayScriptsForEditPreview(GameObject previewObj, bool removeOutfits)
        {
            if (previewObj == null) return;
            foreach (Behaviour b in previewObj.GetComponentsInChildren<Behaviour>(true))
            {
                if (b == null || b is Animator) continue;
                string ns = b.GetType().Namespace;
                if (ns == "Bozo.ModularCharacters" || ns == "Bozo.ModularCharacters.CrossPlatform" ||
                    b is CharacterCustomizationSession ||
                    b.GetType().Name.EndsWith("DialogueController", StringComparison.Ordinal) ||
                    b.GetType().Name.EndsWith("ULipSyncBridge", StringComparison.Ordinal))
                    b.enabled = false;
            }
            if (removeOutfits)
            {
                foreach (Outfit o in previewObj.GetComponentsInChildren<Outfit>(true))
                {
                    if (Application.isPlaying) Destroy(o.gameObject);
                    else DestroyImmediate(o.gameObject);
                }
            }
        }

        private static void StripGameplayScriptsForPlayPreview(GameObject previewObj, bool removeOutfits)
        {
            if (previewObj == null) return;
            foreach (var b in previewObj.GetComponentsInChildren<Behaviour>(true))
            {
                if (b == null) continue;
                string typeName = b.GetType().Name;
                if (b is CharacterCustomizationSession ||
                    b.GetType().Namespace == "Bozo.ModularCharacters.CrossPlatform" ||
                    typeName.EndsWith("DialogueController", StringComparison.Ordinal) ||
                    typeName.EndsWith("ULipSyncBridge", StringComparison.Ordinal))
                    Destroy(b);
            }
            if (removeOutfits) foreach (Outfit o in previewObj.GetComponentsInChildren<Outfit>(true)) Destroy(o.gameObject);
            foreach (AudioSource a in previewObj.GetComponentsInChildren<AudioSource>(true)) Destroy(a);
            foreach (Collider col in previewObj.GetComponentsInChildren<Collider>(true)) Destroy(col);
        }

        public sealed class PresetClickProxy : MonoBehaviour, IPointerClickHandler
        {
            private PresetCarouselStageController owner;
            private int slotIndex;
            private XRSimpleInteractable interactable;
#if ENABLE_INPUT_SYSTEM
            private InputAction xrTriggerAction;
#endif

            public void Init(PresetCarouselStageController stage, int index, XRSimpleInteractable xrInteractable)
            {
                owner = stage;
                slotIndex = index;
                interactable = xrInteractable;

                if (interactable != null)
                {
                    interactable.selectEntered.RemoveListener(OnXRSelectEntered);
                    interactable.selectEntered.AddListener(OnXRSelectEntered);
                }

#if ENABLE_INPUT_SYSTEM
                if (xrTriggerAction == null)
                {
                    xrTriggerAction = new InputAction("XRPresetCarouselTrigger", InputActionType.Button);
                    xrTriggerAction.AddBinding("<XRController>/{TriggerButton}");
                    xrTriggerAction.AddBinding("<MetaAimHand>/indexPressed");
                    xrTriggerAction.performed += OnXRTriggerPerformed;
                    xrTriggerAction.Enable();
                }
#endif
            }

            private void OnDestroy()
            {
                if (interactable != null)
                    interactable.selectEntered.RemoveListener(OnXRSelectEntered);

#if ENABLE_INPUT_SYSTEM
                if (xrTriggerAction != null)
                {
                    xrTriggerAction.performed -= OnXRTriggerPerformed;
                    xrTriggerAction.Dispose();
                    xrTriggerAction = null;
                }
#endif
            }

            public void OnPointerClick(PointerEventData eventData) => owner?.SelectPreset(slotIndex);
            private void OnXRSelectEntered(SelectEnterEventArgs _) => owner?.SelectPreset(slotIndex);

#if ENABLE_INPUT_SYSTEM
            private void OnXRTriggerPerformed(InputAction.CallbackContext _)
            {
                if (interactable != null && interactable.isHovered)
                    owner?.SelectPreset(slotIndex);
            }
#endif
        }

        private static void ApplySlotExpression(CarouselSlot slot)
        {
            if (slot != null && slot.outfitSystem != null && slot.outfitSystem.animator != null)
                SetAnimatorFloatIfExists(slot.outfitSystem.animator, "Expression", slot.expressionValue);
        }

        private static void SetAnimatorFloatIfExists(Animator anim, string paramName, float value)
        {
            if (anim == null || string.IsNullOrEmpty(paramName)) return;
            foreach (var p in anim.parameters)
            {
                if (p.type == AnimatorControllerParameterType.Float && string.Equals(p.name, paramName, StringComparison.Ordinal))
                {
                    anim.SetFloat(paramName, value);
                    return;
                }
            }
        }

        private void CreateSelectionRing(bool isEditModeBuild)
        {
            if (selectionRing == null && carouselRoot != null)
            {
                Transform existing = carouselRoot.Find("PresetSelectionRing");
                if (existing != null) selectionRing = existing.gameObject;
            }

            bool newlyCreated = false;
            if (selectionRing == null)
            {
                selectionRing = (!isEditModeBuild && Application.isPlaying)
                    ? HeartlandComponentTracker.CreateGameObjectTracked("PresetSelectionRing", TrackerTag, typeof(MeshFilter), typeof(MeshRenderer))
                    : new GameObject("PresetSelectionRing", typeof(MeshFilter), typeof(MeshRenderer));
                newlyCreated = true;
#if UNITY_EDITOR
                if (!Application.isPlaying) UnityEditor.Undo.RegisterCreatedObjectUndo(selectionRing, "Create PresetSelectionRing");
#endif
            }

            if (selectionRing.transform.parent != carouselRoot && carouselRoot != null)
                selectionRing.transform.SetParent(carouselRoot, false);

            MeshFilter mf = selectionRing.GetComponent<MeshFilter>() ?? selectionRing.AddComponent<MeshFilter>();
            if (smoothDiscMesh == null)
            {
                smoothDiscMesh = BuildSmoothDiscMesh(Mathf.Clamp(selectionRingSegments, 32, 128), 0.5f, 1f);
                smoothDiscMesh.hideFlags = Application.isPlaying ? HideFlags.DontSave : HideFlags.None;
            }
            mf.sharedMesh = smoothDiscMesh;
            if (newlyCreated) selectionRing.transform.localScale = selectionRingScale;

            Renderer rend = selectionRing.GetComponent<MeshRenderer>() ?? selectionRing.AddComponent<MeshRenderer>();
            if (rend != null && (newlyCreated || rend.sharedMaterial == null))
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
                if (sh != null)
                {
                    selectionRingMaterial = new Material(sh) { hideFlags = Application.isPlaying ? HideFlags.DontSave : HideFlags.None };
                    selectionRingMaterial.color = selectionRingColor;
                    rend.sharedMaterial = selectionRingMaterial;
                }
            }
        }

        private static Mesh BuildSmoothDiscMesh(int segments, float radius, float height)
        {
            Mesh mesh = new Mesh { name = $"SmoothSelectionDisc_{segments}" };
            float halfH = height * 0.5f;
            int vertCount = 1 + (segments + 1) + 1 + (segments + 1) + (segments + 1) * 2;
            Vector3[] verts = new Vector3[vertCount];
            Vector3[] normals = new Vector3[vertCount];
            var tris = new List<int>(segments * 12);

            int topCenter = 0; verts[topCenter] = new Vector3(0f, halfH, 0f); normals[topCenter] = Vector3.up;
            int topRing = 1, botCenter = topRing + segments + 1, botRing = botCenter + 1, sideStart = botRing + segments + 1;
            verts[botCenter] = new Vector3(0f, -halfH, 0f); normals[botCenter] = Vector3.down;

            for (int i = 0; i <= segments; i++)
            {
                float a = (i / (float)segments) * Mathf.PI * 2f;
                float cos = Mathf.Cos(a), sin = Mathf.Sin(a);
                Vector3 radial = new Vector3(cos, 0f, sin);

                verts[topRing + i] = new Vector3(cos * radius, halfH, sin * radius); normals[topRing + i] = Vector3.up;
                verts[botRing + i] = new Vector3(cos * radius, -halfH, sin * radius); normals[botRing + i] = Vector3.down;
                verts[sideStart + i * 2] = new Vector3(cos * radius, halfH, sin * radius); normals[sideStart + i * 2] = radial;
                verts[sideStart + i * 2 + 1] = new Vector3(cos * radius, -halfH, sin * radius); normals[sideStart + i * 2 + 1] = radial;

                if (i < segments)
                {
                    tris.Add(topCenter); tris.Add(topRing + i + 1); tris.Add(topRing + i);
                    tris.Add(botCenter); tris.Add(botRing + i); tris.Add(botRing + i + 1);
                    int s0 = sideStart + i * 2, s1 = s0 + 1, s2 = sideStart + (i + 1) * 2, s3 = s2 + 1;
                    tris.Add(s0); tris.Add(s2); tris.Add(s1);
                    tris.Add(s2); tris.Add(s3); tris.Add(s1);
                }
            }

            mesh.vertices = verts; mesh.normals = normals; mesh.triangles = tris.ToArray(); mesh.RecalculateBounds();
            return mesh;
        }
    }
}
