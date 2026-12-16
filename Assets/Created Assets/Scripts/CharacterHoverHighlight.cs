using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Adds a clean glowing outer silhouette outline around a character when hovered with a mouse
    /// pointer or aimed at with a VR XR controller ray, masking out internal details like glasses,
    /// eyes, eyelashes, and mouths, with a glowing capsule fallback when no skinned mesh is ready.
    /// </summary>
    [DisallowMultipleComponent]
    public class CharacterHoverHighlight : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [Header("Glow Appearance")]
        [SerializeField] private Color glowColor = new Color(0.25f, 0.85f, 1.0f, 1.0f);
        [Range(0.002f, 0.04f)]
        [SerializeField] private float outlineWidth = 0.012f;
        [Range(0.2f, 5.0f)]
        [SerializeField] private float glowIntensity = 1.9f;
        [Range(0.0f, 10.0f)]
        [SerializeField] private float pulseSpeed = 3.5f;

        [Header("Detail Filtering (Ignore Small / Thin Parts)")]
        [Tooltip("Minimum bounding-box size (meters) required for unmerged renderers to generate an outline hull.")]
        [SerializeField] private float minOutlineBoundsSize = 0.28f;
        [SerializeField] private string[] ignoredDetailKeywords =
        {
            "Glass", "Eye", "Lash", "Brow", "Pupil", "Shine", "Teeth", "Mouth",
            "MakeUp", "Freckle", "FaceDetail", "Wrinkle", "HoverOutline", "HoverMask"
        };

        [Header("References & Fallback")]
        [SerializeField] private Shader maskShader;
        [SerializeField] private Shader outlineShader;
        [Tooltip("If enabled, shows a glowing capsule collider outline whenever no skinned mesh is ready (or outline shader is missing).")]
        [SerializeField] private bool allowCapsuleFallback = true;
        [Tooltip("Optional: always show the glowing capsule outline instead of the mesh silhouette.")]
        [SerializeField] private bool preferCapsuleOutlineOnly = false;

        private sealed class OverlayMeshBinding
        {
            public SkinnedMeshRenderer source;
            public SkinnedMeshRenderer maskOverlay;
            public SkinnedMeshRenderer outlineOverlay;
            public Mesh syncedMesh;
        }

        private readonly List<OverlayMeshBinding> meshOverlays = new List<OverlayMeshBinding>();
        private OutfitSystem outfitSystem;
        private XRBaseInteractable xrInteractable;
        private Material maskMaterial;
        private Material outlineMaterial;
        private Material capsuleMaterial;
        private GameObject capsuleVisual;

        private int pointerHoverCount;
        private int xrHoverCount;
        private bool isHovered;

        public void Configure(
            Color color,
            float width = 0.012f,
            float intensity = 1.9f,
            bool capsuleOnly = false)
        {
            glowColor = color;
            outlineWidth = width;
            glowIntensity = intensity;
            preferCapsuleOutlineOnly = capsuleOnly;
            ApplyMaterialProperties();
        }

        private void Awake()
        {
            outfitSystem = GetComponent<OutfitSystem>();
            xrInteractable = GetComponent<XRBaseInteractable>();
        }

        private void OnEnable()
        {
            if (outfitSystem == null) outfitSystem = GetComponent<OutfitSystem>();
            if (xrInteractable == null) xrInteractable = GetComponent<XRBaseInteractable>();

            if (outfitSystem != null)
                outfitSystem.OnMergeComplete.AddListener(HandleCharacterMerged);

            if (xrInteractable != null)
            {
                xrInteractable.hoverEntered.AddListener(OnXRHoverEntered);
                xrInteractable.hoverExited.AddListener(OnXRHoverExited);
            }
        }

        private void OnDisable()
        {
            if (outfitSystem != null)
                outfitSystem.OnMergeComplete.RemoveListener(HandleCharacterMerged);

            if (xrInteractable != null)
            {
                xrInteractable.hoverEntered.RemoveListener(OnXRHoverEntered);
                xrInteractable.hoverExited.RemoveListener(OnXRHoverExited);
            }

            pointerHoverCount = 0;
            xrHoverCount = 0;
            SetHoveredState(false);
        }

        private void OnDestroy()
        {
            ClearOverlayMeshes();
            if (capsuleVisual != null)
                Destroy(capsuleVisual);
            if (maskMaterial != null)
                Destroy(maskMaterial);
            if (outlineMaterial != null)
                Destroy(outlineMaterial);
            if (capsuleMaterial != null)
                Destroy(capsuleMaterial);
        }

        private void LateUpdate()
        {
            if (!isHovered) return;

            for (int i = 0; i < meshOverlays.Count; i++)
            {
                OverlayMeshBinding b = meshOverlays[i];
                if (b.source == null) continue;

                Mesh srcMesh = b.source.sharedMesh;
                if (srcMesh != b.syncedMesh)
                {
                    SyncMeshOverlays();
                    break;
                }

                bool sourceVisible = b.source.enabled && b.source.gameObject.activeInHierarchy && srcMesh != null;
                if (b.maskOverlay != null && b.maskOverlay.gameObject.activeSelf != sourceVisible)
                    b.maskOverlay.gameObject.SetActive(sourceVisible);
                if (b.outlineOverlay != null && b.outlineOverlay.gameObject.activeSelf != sourceVisible)
                    b.outlineOverlay.gameObject.SetActive(sourceVisible);

                if (sourceVisible && srcMesh.blendShapeCount > 0)
                {
                    int shapeCount = srcMesh.blendShapeCount;
                    for (int s = 0; s < shapeCount; s++)
                    {
                        float w = b.source.GetBlendShapeWeight(s);
                        if (b.maskOverlay != null) b.maskOverlay.SetBlendShapeWeight(s, w);
                        if (b.outlineOverlay != null) b.outlineOverlay.SetBlendShapeWeight(s, w);
                    }
                }
            }

            if (capsuleVisual != null && capsuleVisual.activeSelf && capsuleMaterial != null)
            {
                float pulse = 0.78f + 0.22f * Mathf.Sin(Time.unscaledTime * Mathf.Max(0.1f, pulseSpeed));
                Color c = glowColor;
                c.a = Mathf.Clamp01(0.32f * pulse);
                capsuleMaterial.color = c;
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            pointerHoverCount++;
            RefreshHoverState();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            pointerHoverCount = Mathf.Max(0, pointerHoverCount - 1);
            RefreshHoverState();
        }

        private void OnXRHoverEntered(HoverEnterEventArgs _)
        {
            xrHoverCount++;
            RefreshHoverState();
        }

        private void OnXRHoverExited(HoverExitEventArgs _)
        {
            xrHoverCount = Mathf.Max(0, xrHoverCount - 1);
            RefreshHoverState();
        }

        private void HandleCharacterMerged()
        {
            if (isHovered)
                SyncMeshOverlays();
        }

        private void RefreshHoverState()
        {
            SetHoveredState(pointerHoverCount > 0 || xrHoverCount > 0);
        }

        private void SetHoveredState(bool hovered)
        {
            if (isHovered == hovered) return;
            isHovered = hovered;

            if (!hovered)
            {
                for (int i = 0; i < meshOverlays.Count; i++)
                {
                    if (meshOverlays[i].maskOverlay != null)
                        meshOverlays[i].maskOverlay.gameObject.SetActive(false);
                    if (meshOverlays[i].outlineOverlay != null)
                        meshOverlays[i].outlineOverlay.gameObject.SetActive(false);
                }

                if (capsuleVisual != null)
                    capsuleVisual.SetActive(false);

                return;
            }

            EnsureMaterials();
            bool hasMeshOutline = !preferCapsuleOutlineOnly && outlineMaterial != null && SyncMeshOverlays();
            if (hasMeshOutline)
            {
                if (capsuleVisual != null)
                    capsuleVisual.SetActive(false);
            }
            else if (allowCapsuleFallback || preferCapsuleOutlineOnly)
            {
                ShowCapsuleFallback();
            }
        }

        private void EnsureMaterials()
        {
            if (maskMaterial == null)
            {
                if (maskShader == null)
                    maskShader = Resources.Load<Shader>("CharacterHoverMask");
                if (maskShader == null)
                    maskShader = Shader.Find("Arni/CharacterHoverMask");

                if (maskShader != null && maskShader.isSupported)
                {
                    maskMaterial = new Material(maskShader)
                    {
                        name = "HoverMask_RuntimeMat",
                        hideFlags = HideFlags.DontSave
                    };
                }
            }

            if (outlineMaterial == null)
            {
                if (outlineShader == null)
                    outlineShader = Resources.Load<Shader>("CharacterHoverOutline");
                if (outlineShader == null)
                    outlineShader = Shader.Find("Arni/CharacterHoverOutline");

                if (outlineShader != null && outlineShader.isSupported)
                {
                    outlineMaterial = new Material(outlineShader)
                    {
                        name = "HoverOutline_RuntimeMat",
                        hideFlags = HideFlags.DontSave
                    };
                }
            }

            ApplyMaterialProperties();
        }

        private void ApplyMaterialProperties()
        {
            if (outlineMaterial == null) return;
            outlineMaterial.SetColor("_GlowColor", glowColor);
            outlineMaterial.SetFloat("_OutlineWidth", outlineWidth);
            outlineMaterial.SetFloat("_GlowIntensity", glowIntensity);
            outlineMaterial.SetFloat("_PulseSpeed", pulseSpeed);
        }

        private bool SyncMeshOverlays()
        {
            ClearOverlayMeshes();
            if (outlineMaterial == null) return false;

            SkinnedMeshRenderer[] renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            bool anyOutlineCreated = false;

            for (int i = 0; i < renderers.Length; i++)
            {
                SkinnedMeshRenderer src = renderers[i];
                if (src == null || src.sharedMesh == null) continue;
                if (!src.enabled || !src.gameObject.activeInHierarchy) continue;
                if (src.gameObject.name.StartsWith("HoverOutlineMesh") || src.gameObject.name.StartsWith("HoverMaskMesh"))
                    continue;

                bool skipOutlineHull = ShouldSkipSmallDetailRenderer(src);

                SkinnedMeshRenderer maskDst = maskMaterial != null
                    ? CreateMirroredRenderer($"HoverMaskMesh_{i}", src, maskMaterial, allowDetailSubmeshes: true)
                    : null;

                SkinnedMeshRenderer outlineDst = !skipOutlineHull
                    ? CreateMirroredRenderer($"HoverOutlineMesh_{i}", src, outlineMaterial, allowDetailSubmeshes: false)
                    : null;

                if (maskDst == null && outlineDst == null) continue;

                meshOverlays.Add(new OverlayMeshBinding
                {
                    source = src,
                    maskOverlay = maskDst,
                    outlineOverlay = outlineDst,
                    syncedMesh = src.sharedMesh
                });

                if (outlineDst != null)
                    anyOutlineCreated = true;
            }

            return anyOutlineCreated;
        }

        private SkinnedMeshRenderer CreateMirroredRenderer(
            string goName,
            SkinnedMeshRenderer src,
            Material primaryMat,
            bool allowDetailSubmeshes)
        {
            GameObject overlayGo = new GameObject(goName)
            {
                layer = src.gameObject.layer,
                hideFlags = HideFlags.DontSave
            };
            overlayGo.transform.SetParent(src.transform.parent, false);
            overlayGo.transform.localPosition = src.transform.localPosition;
            overlayGo.transform.localRotation = src.transform.localRotation;
            overlayGo.transform.localScale = src.transform.localScale;

            SkinnedMeshRenderer dst = overlayGo.AddComponent<SkinnedMeshRenderer>();
            dst.sharedMesh = src.sharedMesh;
            dst.bones = src.bones;
            dst.rootBone = src.rootBone;
            dst.localBounds = src.localBounds;
            dst.quality = src.quality;
            dst.updateWhenOffscreen = src.updateWhenOffscreen;
            dst.shadowCastingMode = ShadowCastingMode.Off;
            dst.receiveShadows = false;
            dst.allowOcclusionWhenDynamic = false;

            int subCount = Mathf.Max(1, src.sharedMesh.subMeshCount);
            Material[] srcMats = src.sharedMaterials;
            Material[] mats = new Material[subCount];
            for (int m = 0; m < subCount; m++)
            {
                if (!allowDetailSubmeshes && m > 0 && srcMats != null && m < srcMats.Length && HasIgnoredKeyword(srcMats[m]?.name))
                {
                    mats[m] = maskMaterial;
                }
                else
                {
                    mats[m] = primaryMat;
                }
            }
            dst.sharedMaterials = mats;

            for (int s = 0; s < src.sharedMesh.blendShapeCount; s++)
                dst.SetBlendShapeWeight(s, src.GetBlendShapeWeight(s));

            return dst;
        }

        private bool ShouldSkipSmallDetailRenderer(SkinnedMeshRenderer smr)
        {
            if (smr == null || smr.sharedMesh == null) return true;

            if (HasIgnoredKeyword(smr.gameObject.name))
                return true;

            Outfit parentOutfit = smr.GetComponentInParent<Outfit>();
            if (parentOutfit != null)
            {
                if (HasIgnoredKeyword(parentOutfit.name) || HasIgnoredKeyword(parentOutfit.Type?.name))
                    return true;
            }

            float size = smr.localBounds.size.magnitude;
            if (size > 0.0001f && size < minOutlineBoundsSize)
                return true;

            return false;
        }

        private bool HasIgnoredKeyword(string value)
        {
            if (string.IsNullOrEmpty(value) || ignoredDetailKeywords == null) return false;
            for (int i = 0; i < ignoredDetailKeywords.Length; i++)
            {
                string kw = ignoredDetailKeywords[i];
                if (!string.IsNullOrEmpty(kw) && value.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private void ClearOverlayMeshes()
        {
            for (int i = 0; i < meshOverlays.Count; i++)
            {
                if (meshOverlays[i].maskOverlay != null)
                    Destroy(meshOverlays[i].maskOverlay.gameObject);
                if (meshOverlays[i].outlineOverlay != null)
                    Destroy(meshOverlays[i].outlineOverlay.gameObject);
            }
            meshOverlays.Clear();
        }

        private void ShowCapsuleFallback()
        {
            if (capsuleVisual == null)
            {
                capsuleVisual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                capsuleVisual.name = "HoverOutlineCapsuleFallback";
                capsuleVisual.hideFlags = HideFlags.DontSave;
                Collider primCol = capsuleVisual.GetComponent<Collider>();
                if (primCol != null) Destroy(primCol);

                capsuleVisual.transform.SetParent(transform, false);

                Shader sh = outlineShader != null && outlineShader.isSupported
                    ? outlineShader
                    : Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");

                if (sh != null)
                {
                    capsuleMaterial = new Material(sh) { hideFlags = HideFlags.DontSave };
                    if (sh.name == "Arni/CharacterHoverOutline")
                    {
                        capsuleMaterial.SetColor("_GlowColor", glowColor);
                        capsuleMaterial.SetFloat("_OutlineWidth", outlineWidth * 1.25f);
                        capsuleMaterial.SetFloat("_GlowIntensity", glowIntensity);
                        capsuleMaterial.SetFloat("_PulseSpeed", pulseSpeed);
                    }
                    else
                    {
                        Color translucent = glowColor;
                        translucent.a = 0.28f;
                        capsuleMaterial.color = translucent;
                    }
                    capsuleVisual.GetComponent<Renderer>().sharedMaterial = capsuleMaterial;
                }

                Renderer r = capsuleVisual.GetComponent<Renderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }

            CapsuleCollider col = GetComponent<CapsuleCollider>();
            if (col != null)
            {
                capsuleVisual.transform.localPosition = col.center;
                float dia = col.radius * 2f + outlineWidth * 2f;
                capsuleVisual.transform.localScale = new Vector3(dia, col.height * 0.5f, dia);
            }
            else
            {
                capsuleVisual.transform.localPosition = new Vector3(0f, 0.9f, 0f);
                capsuleVisual.transform.localScale = new Vector3(0.66f, 0.9f, 0.66f);
            }

            capsuleVisual.SetActive(true);
        }
    }
}
