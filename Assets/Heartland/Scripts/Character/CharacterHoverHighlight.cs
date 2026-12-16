using System;
using System.Collections.Generic;
using Bozo.ModularCharacters;
using Heartland.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace Heartland.Character
{
    /// <summary>
    /// Adds a stencil-masked glowing outer silhouette outline around a character when hovered
    /// with a mouse pointer or aimed at with a VR XR ray, ignoring internal glasses/eyes/lashes/mouths.
    /// </summary>
    [DisallowMultipleComponent]
    public class CharacterHoverHighlight : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [Header("Glow Appearance")]
        [SerializeField] private Color glowColor = new Color(0.25f, 0.85f, 1.0f, 1.0f);
        [Range(0.002f, 0.04f)] [SerializeField] private float outlineWidth = 0.012f;
        [Range(0.2f, 5.0f)] [SerializeField] private float glowIntensity = 1.9f;
        [Range(0.0f, 10.0f)] [SerializeField] private float pulseSpeed = 3.5f;

        [Header("Detail Filtering")]
        [SerializeField] private bool filterSmallDetailMeshes = true;
        [SerializeField] private float minOutlineBoundsSize = 0.28f;
        [SerializeField] private string[] ignoredDetailKeywords =
        {
            "Glass", "Eye", "Lash", "Brow", "Pupil", "Shine", "Teeth", "Mouth",
            "MakeUp", "Freckle", "FaceDetail", "Wrinkle", "HoverOutline", "HoverMask"
        };

        [Header("References & Fallback")]
        [SerializeField] private Shader maskShader;
        [SerializeField] private Shader outlineShader;
        [SerializeField] private bool allowCapsuleFallback = true;
        [SerializeField] private bool preferCapsuleOutlineOnly = false;

        private sealed class OverlayMeshBinding
        {
            public SkinnedMeshRenderer source;
            public SkinnedMeshRenderer maskOverlay;
            public SkinnedMeshRenderer outlineOverlay;
            public Mesh syncedMesh;
        }

        private sealed class StaticMeshBinding
        {
            public MeshRenderer source;
            public MeshFilter sourceFilter;
            public MeshRenderer maskOverlay;
            public MeshRenderer outlineOverlay;
            public Mesh syncedMesh;
        }

        private readonly List<OverlayMeshBinding> meshOverlays = new List<OverlayMeshBinding>();
        private readonly List<StaticMeshBinding> staticMeshOverlays = new List<StaticMeshBinding>();
        private OutfitSystem outfitSystem;
        private XRBaseInteractable xrInteractable;
        private WorldPointerInteractable pointerInteractable;
        private Material maskMaterial;
        private Material outlineMaterial;
        private Material capsuleMaterial;
        private GameObject capsuleVisual;
        private int pointerHoverCount;
        private int xrHoverCount;
        private bool externalDesktopHover;
        private bool isHovered;

        public void Configure(Color color, float width = 0.012f, float intensity = 1.9f, bool capsuleOnly = false, bool allowCapsule = true, bool filterSmallMeshes = true)
        {
            glowColor = color;
            outlineWidth = width;
            glowIntensity = intensity;
            preferCapsuleOutlineOnly = capsuleOnly;
            allowCapsuleFallback = allowCapsule;
            filterSmallDetailMeshes = filterSmallMeshes;
            ApplyMaterialProperties();
        }

        public void RefreshInteractableBinding()
        {
            XRBaseInteractable found = GetComponent<XRBaseInteractable>();
            if (found != xrInteractable)
            {
                if (xrInteractable != null)
                {
                    xrInteractable.hoverEntered.RemoveListener(OnXRHoverEntered);
                    xrInteractable.hoverExited.RemoveListener(OnXRHoverExited);
                }
                xrInteractable = found;
                if (isActiveAndEnabled && xrInteractable != null)
                {
                    xrInteractable.hoverEntered.AddListener(OnXRHoverEntered);
                    xrInteractable.hoverExited.AddListener(OnXRHoverExited);
                }
            }

            WorldPointerInteractable foundPointer = GetComponent<WorldPointerInteractable>();
            if (foundPointer != pointerInteractable)
            {
                if (pointerInteractable != null)
                    pointerInteractable.DesktopHoverChanged -= OnDesktopPointerHoverChanged;
                pointerInteractable = foundPointer;
                if (isActiveAndEnabled && pointerInteractable != null)
                {
                    pointerInteractable.DesktopHoverChanged += OnDesktopPointerHoverChanged;
                    externalDesktopHover = pointerInteractable.IsDesktopHovered;
                    RefreshHoverState();
                }
            }
        }

        private void Awake()
        {
            outfitSystem = GetComponent<OutfitSystem>();
            xrInteractable = GetComponent<XRBaseInteractable>();
            pointerInteractable = GetComponent<WorldPointerInteractable>();
        }

        private void OnEnable()
        {
            if (outfitSystem == null) outfitSystem = GetComponent<OutfitSystem>();
            if (xrInteractable == null) xrInteractable = GetComponent<XRBaseInteractable>();
            if (pointerInteractable == null) pointerInteractable = GetComponent<WorldPointerInteractable>();
            if (outfitSystem != null) outfitSystem.OnMergeComplete.AddListener(HandleCharacterMerged);
            if (xrInteractable != null)
            {
                xrInteractable.hoverEntered.AddListener(OnXRHoverEntered);
                xrInteractable.hoverExited.AddListener(OnXRHoverExited);
            }
            if (pointerInteractable != null)
            {
                pointerInteractable.DesktopHoverChanged -= OnDesktopPointerHoverChanged;
                pointerInteractable.DesktopHoverChanged += OnDesktopPointerHoverChanged;
                externalDesktopHover = pointerInteractable.IsDesktopHovered;
            }
        }

        private void OnDisable()
        {
            if (outfitSystem != null) outfitSystem.OnMergeComplete.RemoveListener(HandleCharacterMerged);
            if (xrInteractable != null)
            {
                xrInteractable.hoverEntered.RemoveListener(OnXRHoverEntered);
                xrInteractable.hoverExited.RemoveListener(OnXRHoverExited);
            }
            if (pointerInteractable != null)
                pointerInteractable.DesktopHoverChanged -= OnDesktopPointerHoverChanged;
            pointerHoverCount = xrHoverCount = 0;
            externalDesktopHover = false;
            SetHoveredState(false);
        }

        private void OnDestroy()
        {
            ClearOverlayMeshes();
            if (capsuleVisual != null) Destroy(capsuleVisual);
            if (maskMaterial != null) Destroy(maskMaterial);
            if (outlineMaterial != null) Destroy(outlineMaterial);
            if (capsuleMaterial != null) Destroy(capsuleMaterial);
        }

        public void OnPointerEnter(PointerEventData _) { pointerHoverCount++; RefreshHoverState(); }
        public void OnPointerExit(PointerEventData _) { pointerHoverCount = Mathf.Max(0, pointerHoverCount - 1); RefreshHoverState(); }
        private void OnDesktopPointerHoverChanged(bool hovered) { externalDesktopHover = hovered; RefreshHoverState(); }
        private void OnXRHoverEntered(HoverEnterEventArgs _) { xrHoverCount++; RefreshHoverState(); }
        private void OnXRHoverExited(HoverExitEventArgs _) { xrHoverCount = Mathf.Max(0, xrHoverCount - 1); RefreshHoverState(); }
        private void HandleCharacterMerged() { if (isHovered) RebuildVisuals(); }

        private void RefreshHoverState() => SetHoveredState(pointerHoverCount > 0 || xrHoverCount > 0 || externalDesktopHover);

        private void SetHoveredState(bool hovered)
        {
            if (isHovered == hovered) return;
            isHovered = hovered;
            if (!isHovered)
            {
                foreach (var b in meshOverlays)
                {
                    if (b.maskOverlay != null) b.maskOverlay.gameObject.SetActive(false);
                    if (b.outlineOverlay != null) b.outlineOverlay.gameObject.SetActive(false);
                }
                foreach (var sb in staticMeshOverlays)
                {
                    if (sb.maskOverlay != null) sb.maskOverlay.gameObject.SetActive(false);
                    if (sb.outlineOverlay != null) sb.outlineOverlay.gameObject.SetActive(false);
                }
                if (capsuleVisual != null) capsuleVisual.SetActive(false);
                return;
            }
            RebuildVisuals();
        }

        private void RebuildVisuals()
        {
            EnsureMaterials();
            ApplyMaterialProperties();

            if (!preferCapsuleOutlineOnly && outlineMaterial != null && maskMaterial != null &&
                (TryBuildOrSyncSkinnedOverlays() || TryBuildOrSyncStaticMeshOverlays()))
            {
                if (capsuleVisual != null) capsuleVisual.SetActive(false);
                return;
            }

            if (allowCapsuleFallback && capsuleMaterial != null)
                ShowCapsuleFallback();
        }

        private void EnsureMaterials()
        {
            if (maskShader == null)
                maskShader = Resources.Load<Shader>("CharacterHoverMask") ?? Shader.Find("Heartland/CharacterHoverMask") ?? Shader.Find("Arni/CharacterHoverMask");
            if (outlineShader == null)
                outlineShader = Resources.Load<Shader>("CharacterHoverOutline") ?? Shader.Find("Heartland/CharacterHoverOutline") ?? Shader.Find("Arni/CharacterHoverOutline");

            if (maskMaterial == null && maskShader != null && maskShader.isSupported)
                maskMaterial = new Material(maskShader) { hideFlags = HideFlags.DontSave };
            if (outlineMaterial == null && outlineShader != null && outlineShader.isSupported)
                outlineMaterial = new Material(outlineShader) { hideFlags = HideFlags.DontSave };
            if (capsuleMaterial == null)
            {
                Shader fallbackShader = outlineShader != null && outlineShader.isSupported ? outlineShader : Shader.Find("Universal Render Pipeline/Unlit");
                if (fallbackShader != null) capsuleMaterial = new Material(fallbackShader) { hideFlags = HideFlags.DontSave };
            }
        }

        private void ApplyMaterialProperties()
        {
            foreach (Material m in new[] { outlineMaterial, capsuleMaterial })
            {
                if (m == null) continue;
                if (m.HasProperty("_GlowColor")) m.SetColor("_GlowColor", glowColor);
                if (m.HasProperty("_Color")) m.SetColor("_Color", new Color(glowColor.r, glowColor.g, glowColor.b, 0.25f));
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(glowColor.r, glowColor.g, glowColor.b, 0.25f));
                if (m.HasProperty("_OutlineWidth")) m.SetFloat("_OutlineWidth", outlineWidth);
                if (m.HasProperty("_GlowIntensity")) m.SetFloat("_GlowIntensity", glowIntensity);
                if (m.HasProperty("_PulseSpeed")) m.SetFloat("_PulseSpeed", pulseSpeed);
            }
        }

        private bool TryBuildOrSyncSkinnedOverlays()
        {
            var sources = new List<SkinnedMeshRenderer>();
            foreach (SkinnedMeshRenderer smr in GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (smr == null || smr.sharedMesh == null || IsIgnoredDetailRenderer(smr)) continue;
                sources.Add(smr);
            }
            if (sources.Count == 0) return false;

            bool needsRebuild = meshOverlays.Count != sources.Count;
            if (!needsRebuild)
            {
                for (int i = 0; i < sources.Count; i++)
                {
                    if (meshOverlays[i].source != sources[i] || meshOverlays[i].syncedMesh != sources[i].sharedMesh) { needsRebuild = true; break; }
                }
            }

            if (needsRebuild)
            {
                ClearOverlayMeshes();
                foreach (SkinnedMeshRenderer src in sources)
                {
                    meshOverlays.Add(new OverlayMeshBinding
                    {
                        source = src,
                        syncedMesh = src.sharedMesh,
                        maskOverlay = CreateOverlaySkinnedMesh(src, "HoverMaskOverlay", maskMaterial),
                        outlineOverlay = CreateOverlaySkinnedMesh(src, "HoverOutlineOverlay", outlineMaterial)
                    });
                }
            }

            for (int i = 0; i < meshOverlays.Count; i++)
            {
                var b = meshOverlays[i];
                if (b.maskOverlay != null) b.maskOverlay.gameObject.SetActive(true);
                if (b.outlineOverlay != null) b.outlineOverlay.gameObject.SetActive(true);
                SyncBlendShapes(b.source, b.maskOverlay);
                SyncBlendShapes(b.source, b.outlineOverlay);
            }
            return true;
        }

        private bool TryBuildOrSyncStaticMeshOverlays()
        {
            var sources = new List<(MeshRenderer mr, MeshFilter mf)>();
            foreach (MeshRenderer mr in GetComponentsInChildren<MeshRenderer>(false))
            {
                if (mr == null) continue;
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || IsIgnoredRenderer(mr.gameObject, mr.localBounds.size)) continue;
                sources.Add((mr, mf));
            }
            if (sources.Count == 0) return false;

            bool needsRebuild = staticMeshOverlays.Count != sources.Count;
            if (!needsRebuild)
            {
                for (int i = 0; i < sources.Count; i++)
                {
                    if (staticMeshOverlays[i].source != sources[i].mr || staticMeshOverlays[i].syncedMesh != sources[i].mf.sharedMesh)
                    {
                        needsRebuild = true;
                        break;
                    }
                }
            }

            if (needsRebuild)
            {
                ClearStaticOverlays();
                foreach (var src in sources)
                {
                    staticMeshOverlays.Add(new StaticMeshBinding
                    {
                        source = src.mr,
                        sourceFilter = src.mf,
                        syncedMesh = src.mf.sharedMesh,
                        maskOverlay = CreateOverlayStaticMesh(src.mr, src.mf, "HoverMaskOverlay", maskMaterial),
                        outlineOverlay = CreateOverlayStaticMesh(src.mr, src.mf, "HoverOutlineOverlay", outlineMaterial)
                    });
                }
            }

            for (int i = 0; i < staticMeshOverlays.Count; i++)
            {
                var sb = staticMeshOverlays[i];
                if (sb.maskOverlay != null) sb.maskOverlay.gameObject.SetActive(true);
                if (sb.outlineOverlay != null) sb.outlineOverlay.gameObject.SetActive(true);
            }
            return true;
        }

        private static MeshRenderer CreateOverlayStaticMesh(MeshRenderer src, MeshFilter srcFilter, string suffix, Material mat)
        {
            GameObject overlayObj = new GameObject($"{src.gameObject.name}_{suffix}");
            overlayObj.transform.SetParent(src.transform, false);
            overlayObj.transform.localPosition = Vector3.zero;
            overlayObj.transform.localRotation = Quaternion.identity;
            overlayObj.transform.localScale = Vector3.one;
            overlayObj.layer = src.gameObject.layer;

            MeshFilter mf = overlayObj.AddComponent<MeshFilter>();
            mf.sharedMesh = srcFilter.sharedMesh;

            MeshRenderer overlay = overlayObj.AddComponent<MeshRenderer>();
            overlay.shadowCastingMode = ShadowCastingMode.Off;
            overlay.receiveShadows = false;
            overlay.lightProbeUsage = LightProbeUsage.Off;
            overlay.reflectionProbeUsage = ReflectionProbeUsage.Off;

            int subCount = Mathf.Max(1, srcFilter.sharedMesh.subMeshCount);
            Material[] mats = new Material[subCount];
            for (int m = 0; m < subCount; m++) mats[m] = mat;
            overlay.sharedMaterials = mats;
            return overlay;
        }

        private bool IsIgnoredDetailRenderer(SkinnedMeshRenderer smr) =>
            IsIgnoredRenderer(smr.gameObject, smr.localBounds.size);

        private bool IsIgnoredRenderer(GameObject go, Vector3 localBoundsSize)
        {
            string goName = go.name;
            if (goName.EndsWith("_HoverMaskOverlay", StringComparison.Ordinal) ||
                goName.EndsWith("_HoverOutlineOverlay", StringComparison.Ordinal))
                return true;

            if (!filterSmallDetailMeshes) return false;
            if (ignoredDetailKeywords != null)
            {
                for (int i = 0; i < ignoredDetailKeywords.Length; i++)
                {
                    if (!string.IsNullOrEmpty(ignoredDetailKeywords[i]) && goName.IndexOf(ignoredDetailKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            return Mathf.Max(localBoundsSize.x, Mathf.Max(localBoundsSize.y, localBoundsSize.z)) < minOutlineBoundsSize;
        }

        private static SkinnedMeshRenderer CreateOverlaySkinnedMesh(SkinnedMeshRenderer src, string suffix, Material mat)
        {
            GameObject overlayObj = new GameObject($"{src.gameObject.name}_{suffix}");
            overlayObj.transform.SetParent(src.transform.parent, false);
            overlayObj.transform.SetPositionAndRotation(src.transform.position, src.transform.rotation);
            overlayObj.transform.localScale = src.transform.localScale;
            overlayObj.layer = src.gameObject.layer;

            SkinnedMeshRenderer overlay = overlayObj.AddComponent<SkinnedMeshRenderer>();
            overlay.sharedMesh = src.sharedMesh;
            overlay.bones = src.bones;
            overlay.rootBone = src.rootBone;
            overlay.localBounds = src.localBounds;
            overlay.updateWhenOffscreen = true;
            overlay.shadowCastingMode = ShadowCastingMode.Off;
            overlay.receiveShadows = false;
            overlay.lightProbeUsage = LightProbeUsage.Off;
            overlay.reflectionProbeUsage = ReflectionProbeUsage.Off;

            int subCount = Mathf.Max(1, src.sharedMesh.subMeshCount);
            Material[] mats = new Material[subCount];
            for (int m = 0; m < subCount; m++) mats[m] = mat;
            overlay.sharedMaterials = mats;
            return overlay;
        }

        private static void SyncBlendShapes(SkinnedMeshRenderer src, SkinnedMeshRenderer dst)
        {
            if (src == null || dst == null || src.sharedMesh == null) return;
            int count = src.sharedMesh.blendShapeCount;
            for (int i = 0; i < count; i++) dst.SetBlendShapeWeight(i, src.GetBlendShapeWeight(i));
        }

        private void ClearOverlayMeshes()
        {
            foreach (var b in meshOverlays)
            {
                if (b.maskOverlay != null) Destroy(b.maskOverlay.gameObject);
                if (b.outlineOverlay != null) Destroy(b.outlineOverlay.gameObject);
            }
            meshOverlays.Clear();
            ClearStaticOverlays();
        }

        private void ClearStaticOverlays()
        {
            foreach (var sb in staticMeshOverlays)
            {
                if (sb.maskOverlay != null) Destroy(sb.maskOverlay.gameObject);
                if (sb.outlineOverlay != null) Destroy(sb.outlineOverlay.gameObject);
            }
            staticMeshOverlays.Clear();
        }

        private void ShowCapsuleFallback()
        {
            if (capsuleVisual == null)
            {
                capsuleVisual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                capsuleVisual.name = "CharacterHoverCapsuleOutline";
                capsuleVisual.transform.SetParent(transform, false);
                if (capsuleVisual.GetComponent<Collider>() is Collider col) Destroy(col);
                var r = capsuleVisual.GetComponent<Renderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sharedMaterial = capsuleMaterial;
            }
            capsuleVisual.transform.localPosition = new Vector3(0f, 0.92f, 0f);
            capsuleVisual.transform.localRotation = Quaternion.identity;
            capsuleVisual.transform.localScale = new Vector3(0.76f, 0.96f, 0.76f);
            capsuleVisual.SetActive(true);
        }
    }
}
