using System;
using System.Collections.Generic;
using Heartland.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Heartland.World
{
    /// <summary>
    /// Non-destructive lighting, URP post-processing, and stylized soft-edge interior overhaul
    /// using Heartland/StylizedSoftInterior without modifying Blender meshes or BoZo assets.
    /// </summary>
    [DisallowMultipleComponent]
    public class HouseLightingAndStyleOverhaul : MonoBehaviour
    {
        private const string TrackerSourceTag = nameof(HouseLightingAndStyleOverhaul);
        private const string StylizedShaderName = "Heartland/StylizedSoftInterior";

        [Serializable]
        private class RendererMaterialBackup
        {
            public Renderer renderer;
            public Material[] originalMaterials;
        }

        [Header("Execution")]
        [SerializeField] private bool applyOnAwake = true;
        [SerializeField] private Transform[] environmentRoots;

        [Header("Stylized Soft Edge & Anti-Plastic Material Settings")]
        [SerializeField] private bool convertEnvironmentMaterials = true;
        [SerializeField] [Range(0f, 1f)] private float lightWrap = 0.62f;
        [SerializeField] [Range(0f, 1f)] private float shadowThreshold = 0.42f;
        [SerializeField] [Range(0.02f, 1f)] private float shadowSoftness = 0.55f;
        [SerializeField] [Range(0f, 1f)] private float rampInfluence = 0.45f;
        [SerializeField] [Range(0f, 0.5f)] private float upwardNormalBias = 0.14f;
        [SerializeField] [Range(0f, 1f)] private float receiveShadowStrength = 0.65f;
        [SerializeField] [Range(0f, 1f)] private float antiPlasticMatteFactor = 0.84f;
        [SerializeField] [Range(0f, 1f)] private float bevelEdgeSoftening = 0.24f;
        [SerializeField] [Range(0f, 1f)] private float softRimStrength = 0.16f;
        [SerializeField] private Color shadowTint = new Color(0.76f, 0.71f, 0.80f, 1f);
        [SerializeField] [Range(0f, 1f)] private float shadowTintStrength = 0.55f;
        [SerializeField] private Color skyBounceColor = new Color(1.0f, 0.96f, 0.90f, 1f);
        [SerializeField] private Color floorBounceColor = new Color(0.94f, 0.80f, 0.72f, 1f);
        [SerializeField] [Range(0f, 1.5f)] private float trilightBounceStrength = 0.26f;
        [SerializeField] private bool skipTransparentMaterials = true;
        [SerializeField] private string[] skipMaterialKeywords = { "glass", "window", "mirror", "water", "sky", "void", "dome", "fade", "cloud", "fog", "bmac", "tmp", "ui" };

        [Header("Warm Cozy Lighting & Trilight Ambient")]
        [SerializeField] private bool applyWarmLightingRig = true;
        [SerializeField] private Light mainDirectionalLight;
        [SerializeField] private Color mainLightColor = new Color(1.0f, 0.94f, 0.84f, 1f);
        [SerializeField] [Range(0.2f, 3f)] private float mainLightIntensity = 0.95f;
        [SerializeField] [Range(0f, 1f)] private float mainLightShadowStrength = 0.58f;
        [SerializeField] private Color ambientSkyColor = new Color(0.96f, 0.93f, 0.88f, 1f);
        [SerializeField] private Color ambientEquatorColor = new Color(0.84f, 0.81f, 0.78f, 1f);
        [SerializeField] private Color ambientGroundColor = new Color(0.68f, 0.58f, 0.54f, 1f);
        [SerializeField] private bool createSoftInteriorFillLights = true;
        [SerializeField] private Vector3 roomFillCenterOffset = new Vector3(0f, 2.2f, 0f);
        [SerializeField] private Color overheadFillColor = new Color(1.0f, 0.95f, 0.87f, 1f);
        [SerializeField] [Range(0f, 2f)] private float overheadFillIntensity = 0.35f;
        [SerializeField] [Range(3f, 25f)] private float overheadFillRange = 11f;

        [Header("URP Post-Processing Softness")]
        [SerializeField] private bool applyPostProcessing = true;
        [SerializeField] [Range(0f, 1f)] private float bloomIntensity = 0.14f;
        [SerializeField] [Range(0.5f, 2f)] private float bloomThreshold = 1.22f;
        [SerializeField] [Range(-30f, 30f)] private float softContrast = -6f;
        [SerializeField] [Range(-30f, 30f)] private float warmSaturation = 8f;
        [SerializeField] private Color colorFilter = new Color(1.0f, 0.985f, 0.96f, 1f);

        [Header("BoZo Character Harmony")]
        [SerializeField] private bool harmonizeBoZoCharacters = true;
        [SerializeField] private Color characterShadowColor = new Color(0.84f, 0.80f, 0.86f, 1f);
        [SerializeField] private Color characterShadowEdgeColor = new Color(1.0f, 0.90f, 0.81f, 1f);
        [SerializeField] [Range(0f, 1f)] private float characterAmbientStrength = 0.68f;
        [SerializeField] [Range(0f, 1f)] private float characterShadowSharpness = 0.35f;

        [SerializeField] [HideInInspector] private bool hasSavedBackup;
        [SerializeField] [HideInInspector] private AmbientMode savedAmbientMode;
        [SerializeField] [HideInInspector] private Color savedAmbientSky, savedAmbientEquator, savedAmbientGround;
        [SerializeField] [HideInInspector] private float savedAmbientIntensity;
        [SerializeField] [HideInInspector] private Color savedMainLightColor;
        [SerializeField] [HideInInspector] private float savedMainLightIntensity, savedMainLightShadowStrength;
        [SerializeField] [HideInInspector] private LightShadows savedMainLightShadows;
        [SerializeField] [HideInInspector] private List<RendererMaterialBackup> materialBackups = new List<RendererMaterialBackup>();

        private readonly Dictionary<Material, Material> _cache = new Dictionary<Material, Material>();
        private readonly List<Material> _runtimeGeneratedMaterials = new List<Material>();

        private void Awake() { if (applyOnAwake) ApplyFullOverhaul(); }

        [ContextMenu("Apply Full Soft Stylized Overhaul in Scene")]
        public void ApplyFullOverhaul()
        {
            CaptureBackupIfNeeded();
            if (applyWarmLightingRig) ApplySoftLighting();
            if (convertEnvironmentMaterials) ConvertEnvironmentMaterials();
            if (applyPostProcessing) ApplyPostProcessingVolume();
            if (harmonizeBoZoCharacters) HarmonizeBoZoCharacters();
        }

        [ContextMenu("Convert Environment Materials Only")]
        public void ConvertEnvironmentMaterials()
        {
            if (hasSavedBackup && materialBackups.Count > 0)
            {
                foreach (var b in materialBackups)
                    if (b?.renderer != null && b.originalMaterials != null) b.renderer.sharedMaterials = b.originalMaterials;
            }
            CaptureBackupIfNeeded();

            Shader sh = Resources.Load<Shader>("StylizedSoftInterior") ?? Shader.Find(StylizedShaderName) ?? Shader.Find("Arni/StylizedSoftInterior");
            if (sh == null) { Debug.LogWarning($"[HouseLightingAndStyleOverhaul] Could not find '{StylizedShaderName}'."); return; }

            _cache.Clear();
            foreach (MeshRenderer r in CollectEnvironmentMeshRenderers())
            {
                Material[] cur = r.sharedMaterials;
                if (cur == null || cur.Length == 0) continue;
                bool changed = false;
                Material[] updated = new Material[cur.Length];
                for (int i = 0; i < cur.Length; i++)
                {
                    if (cur[i] == null || ShouldSkipMaterial(cur[i])) { updated[i] = cur[i]; continue; }
                    updated[i] = GetOrCreateStylizedMaterial(cur[i], sh);
                    if (updated[i] != cur[i]) changed = true;
                }
                if (changed) r.sharedMaterials = updated;
            }
        }

        [ContextMenu("Revert Overhaul & Restore Originals")]
        public void RevertOverhaulAndRestoreOriginals()
        {
            foreach (var b in materialBackups)
                if (b?.renderer != null && b.originalMaterials != null) b.renderer.sharedMaterials = b.originalMaterials;

            if (hasSavedBackup)
            {
                RenderSettings.ambientMode = savedAmbientMode;
                RenderSettings.ambientSkyColor = savedAmbientSky;
                RenderSettings.ambientEquatorColor = savedAmbientEquator;
                RenderSettings.ambientGroundColor = savedAmbientGround;
                RenderSettings.ambientIntensity = savedAmbientIntensity;

                if (ResolveMainDirectionalLight() is Light dirLight)
                {
                    dirLight.color = savedMainLightColor;
                    dirLight.intensity = savedMainLightIntensity;
                    dirLight.shadowStrength = savedMainLightShadowStrength;
                    dirLight.shadows = savedMainLightShadows;
                }
            }

            HeartlandComponentTracker.UndoBySource(TrackerSourceTag);
            foreach (Material m in _runtimeGeneratedMaterials)
            {
                if (m == null) continue;
                if (Application.isPlaying) Destroy(m);
                else DestroyImmediate(m);
            }
            _runtimeGeneratedMaterials.Clear();
            _cache.Clear();
            materialBackups.Clear();
            hasSavedBackup = false;
        }

        private void ApplySoftLighting()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = ambientSkyColor;
            RenderSettings.ambientEquatorColor = ambientEquatorColor;
            RenderSettings.ambientGroundColor = ambientGroundColor;
            RenderSettings.ambientIntensity = 1.0f;

            if (ResolveMainDirectionalLight() is Light dir)
            {
                dir.color = mainLightColor; dir.intensity = mainLightIntensity;
                dir.shadows = LightShadows.Soft; dir.shadowStrength = mainLightShadowStrength;
                dir.shadowBias = Mathf.Max(dir.shadowBias, 0.03f); dir.shadowNormalBias = Mathf.Max(dir.shadowNormalBias, 0.35f);
            }

            if (createSoftInteriorFillLights)
            {
                GameObject fillGo = transform.Find("HouseLighting_WarmFill_Overhead")?.gameObject
                    ?? HeartlandComponentTracker.CreateGameObjectTracked("HouseLighting_WarmFill_Overhead", TrackerSourceTag, typeof(Light));
                fillGo.transform.SetParent(transform, true);
                fillGo.transform.position = transform.position + roomFillCenterOffset;

                Light l = fillGo.GetComponent<Light>() ?? HeartlandComponentTracker.AddComponentTracked<Light>(fillGo, TrackerSourceTag);
                l.type = LightType.Point; l.color = overheadFillColor; l.intensity = overheadFillIntensity; l.range = overheadFillRange; l.shadows = LightShadows.None;
            }
        }

        private void ApplyPostProcessingVolume()
        {
            if (Camera.main != null)
            {
                UniversalAdditionalCameraData camData = Camera.main.GetComponent<UniversalAdditionalCameraData>()
                    ?? HeartlandComponentTracker.AddComponentTracked<UniversalAdditionalCameraData>(Camera.main.gameObject, TrackerSourceTag);
                camData.renderPostProcessing = true;
            }

            GameObject volGo = transform.Find("CozyStylized_Volume")?.gameObject
                ?? HeartlandComponentTracker.CreateGameObjectTracked("CozyStylized_Volume", TrackerSourceTag, typeof(Volume));
            volGo.transform.SetParent(transform, true);

            Volume vol = volGo.GetComponent<Volume>() ?? HeartlandComponentTracker.AddComponentTracked<Volume>(volGo, TrackerSourceTag);
            vol.isGlobal = true; vol.priority = 10f;
            if (vol.sharedProfile == null)
            {
                vol.sharedProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                vol.sharedProfile.name = "CozyStylized_Profile";
            }

            if (!vol.sharedProfile.TryGet(out Tonemapping tm)) tm = vol.sharedProfile.Add<Tonemapping>(true);
            tm.active = true; tm.mode.Override(TonemappingMode.Neutral);

            if (!vol.sharedProfile.TryGet(out Bloom bloom)) bloom = vol.sharedProfile.Add<Bloom>(true);
            bloom.active = true; bloom.threshold.Override(bloomThreshold); bloom.intensity.Override(bloomIntensity); bloom.scatter.Override(0.72f);

            if (!vol.sharedProfile.TryGet(out ColorAdjustments ca)) ca = vol.sharedProfile.Add<ColorAdjustments>(true);
            ca.active = true; ca.contrast.Override(softContrast); ca.saturation.Override(warmSaturation); ca.colorFilter.Override(colorFilter);

            if (!vol.sharedProfile.TryGet(out LiftGammaGain lgg)) lgg = vol.sharedProfile.Add<LiftGammaGain>(true);
            lgg.active = true;
            lgg.lift.Override(new Vector4(1.02f, 1.01f, 1.02f, 0.025f));
            lgg.gamma.Override(new Vector4(1.01f, 1.00f, 0.985f, 0.01f));
        }

        [ContextMenu("Harmonize BoZo Characters Only")]
        public void HarmonizeBoZoCharacters()
        {
            var mpb = new MaterialPropertyBlock();
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (r == null || !IsBoZoCharacterRenderer(r) || r.sharedMaterial == null) continue;
                r.lightProbeUsage = LightProbeUsage.BlendProbes;
                r.GetPropertyBlock(mpb);
                if (r.sharedMaterial.HasProperty("_ShadowColor")) mpb.SetColor("_ShadowColor", characterShadowColor);
                if (r.sharedMaterial.HasProperty("_ShadowEdgeColor")) mpb.SetColor("_ShadowEdgeColor", characterShadowEdgeColor);
                if (r.sharedMaterial.HasProperty("_AmbiantStrength")) mpb.SetFloat("_AmbiantStrength", characterAmbientStrength);
                if (r.sharedMaterial.HasProperty("_ShadowSharpness")) mpb.SetFloat("_ShadowSharpness", characterShadowSharpness);
                r.SetPropertyBlock(mpb);
            }
        }

        private void CaptureBackupIfNeeded()
        {
            if (hasSavedBackup) return;
            savedAmbientMode = RenderSettings.ambientMode;
            savedAmbientSky = RenderSettings.ambientSkyColor; savedAmbientEquator = RenderSettings.ambientEquatorColor;
            savedAmbientGround = RenderSettings.ambientGroundColor; savedAmbientIntensity = RenderSettings.ambientIntensity;
            if (ResolveMainDirectionalLight() is Light dl)
            {
                savedMainLightColor = dl.color; savedMainLightIntensity = dl.intensity;
                savedMainLightShadowStrength = dl.shadowStrength; savedMainLightShadows = dl.shadows;
            }
            materialBackups.Clear();
            foreach (MeshRenderer r in CollectEnvironmentMeshRenderers())
            {
                Material[] copy = new Material[r.sharedMaterials.Length];
                Array.Copy(r.sharedMaterials, copy, copy.Length);
                materialBackups.Add(new RendererMaterialBackup { renderer = r, originalMaterials = copy });
            }
            hasSavedBackup = true;
        }

        private List<MeshRenderer> CollectEnvironmentMeshRenderers()
        {
            var results = new List<MeshRenderer>();
            var seen = new HashSet<MeshRenderer>();
            if (environmentRoots != null && environmentRoots.Length > 0)
            {
                foreach (Transform root in environmentRoots)
                    if (root != null)
                        foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(true))
                            TryAddRenderer(mr, seen, results);
            }
            else
            {
                foreach (MeshRenderer mr in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    TryAddRenderer(mr, seen, results);
            }
            return results;
        }

        private static void TryAddRenderer(MeshRenderer r, HashSet<MeshRenderer> seen, List<MeshRenderer> results)
        {
            if (r == null || !r.enabled || seen.Contains(r) || r.GetComponentInParent<Canvas>() != null || IsBoZoCharacterRenderer(r)) return;
            string n = r.gameObject.name;
            if (!string.IsNullOrEmpty(n) && (n.IndexOf("fade", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("void", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("dome", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("cloud", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("collider", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("trigger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("skybox", StringComparison.OrdinalIgnoreCase) >= 0)) return;
            seen.Add(r); results.Add(r);
        }

        private static bool IsBoZoCharacterRenderer(Renderer r)
        {
            if (r?.sharedMaterial?.shader != null && r.sharedMaterial.shader.name.IndexOf("BMAC", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            foreach (MonoBehaviour mb in r.GetComponentsInParent<MonoBehaviour>(true))
                if (mb != null && mb.GetType().Name.IndexOf("OutfitSystem", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private bool ShouldSkipMaterial(Material mat)
        {
            if (mat.shader == null) return true;
            if (mat.shader.name == StylizedShaderName) return false;
            if (skipTransparentMaterials)
            {
                if (mat.renderQueue >= (int)RenderQueue.AlphaTest) return true;
                string rt = mat.GetTag("RenderType", false, string.Empty);
                if (!string.IsNullOrEmpty(rt) && (rt.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0 || rt.IndexOf("Fade", StringComparison.OrdinalIgnoreCase) >= 0 || rt.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0)) return true;
                if ((mat.HasProperty("_Surface") && mat.GetFloat("_Surface") > 0.5f) ||
                    (mat.HasProperty("_AlphaClip") && mat.GetFloat("_AlphaClip") > 0.5f) ||
                    (!mat.HasProperty("_Surface") && mat.HasProperty("_Mode") && mat.GetFloat("_Mode") >= 0.5f)) return true;
                if (mat.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") || mat.IsKeywordEnabled("_ALPHATEST_ON") || mat.IsKeywordEnabled("_ALPHABLEND_ON") || mat.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON")) return true;
                Color c = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : (mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white);
                if (c.a < 0.99f) return true;
            }
            string mn = mat.name ?? string.Empty, sn = mat.shader.name ?? string.Empty;
            if (skipMaterialKeywords != null)
                foreach (string kw in skipMaterialKeywords)
                    if (!string.IsNullOrEmpty(kw) && (mn.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 || sn.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            return false;
        }

        private Material GetOrCreateStylizedMaterial(Material src, Shader sh)
        {
            if (_cache.TryGetValue(src, out Material cached)) { ApplyStyleParams(cached, src); return cached; }
            Material mat = src.shader == sh ? src : new Material(sh) { name = src.name + "_StylizedSoft" };
            if (mat != src) { CopyCommonSurfaceMaps(src, mat); _runtimeGeneratedMaterials.Add(mat); }
            ApplyStyleParams(mat, src);
            _cache[src] = mat;
            return mat;
        }

        private static void CopyCommonSurfaceMaps(Material src, Material dst)
        {
            Texture tex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : (src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null);
            if (tex != null)
            {
                dst.SetTexture("_BaseMap", tex);
                string prop = src.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex";
                dst.SetTextureScale("_BaseMap", src.GetTextureScale(prop));
                dst.SetTextureOffset("_BaseMap", src.GetTextureOffset(prop));
            }
            dst.SetColor("_BaseColor", src.HasProperty("_BaseColor") ? src.GetColor("_BaseColor") : (src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white));
            if (src.HasProperty("_BumpMap") && src.GetTexture("_BumpMap") is Texture bump)
            {
                dst.SetTexture("_BumpMap", bump);
                dst.SetFloat("_BumpScale", Mathf.Min(src.HasProperty("_BumpScale") ? src.GetFloat("_BumpScale") : 1f, 0.8f));
            }

            bool emissionOn = src.IsKeywordEnabled("_EMISSION") && (src.globalIlluminationFlags & MaterialGlobalIlluminationFlags.EmissiveIsBlack) == 0;
            if (emissionOn && src.HasProperty("_EmissionColor") && src.GetColor("_EmissionColor").maxColorComponent > 0.001f)
            {
                dst.SetColor("_EmissionColor", src.GetColor("_EmissionColor"));
                if (src.HasProperty("_EmissionMap") && src.GetTexture("_EmissionMap") is Texture em)
                { dst.SetTexture("_EmissionMap", em); dst.SetFloat("_UseEmissionMap", 1f); }
            }
            else { dst.SetColor("_EmissionColor", Color.black); dst.SetFloat("_UseEmissionMap", 0f); }
        }

        private void ApplyStyleParams(Material target, Material source)
        {
            float met = source.HasProperty("_Metallic") ? source.GetFloat("_Metallic") : 0f;
            float sm = source.HasProperty("_Smoothness") ? source.GetFloat("_Smoothness") : (source.HasProperty("_Glossiness") ? source.GetFloat("_Glossiness") : 0.25f);
            bool metal = met > 0.55f;

            target.SetFloat("_LightWrap", lightWrap); target.SetFloat("_ShadowThreshold", shadowThreshold);
            target.SetFloat("_ShadowSoftness", shadowSoftness); target.SetFloat("_RampInfluence", rampInfluence);
            target.SetFloat("_UpwardNormalBias", upwardNormalBias); target.SetFloat("_ReceiveShadowStrength", receiveShadowStrength);
            target.SetColor("_ShadowTint", shadowTint); target.SetFloat("_ShadowTintStrength", shadowTintStrength);
            target.SetColor("_BounceTopColor", skyBounceColor); target.SetColor("_BounceBottomColor", floorBounceColor);
            target.SetFloat("_BounceStrength", trilightBounceStrength);
            target.SetFloat("_Smoothness", metal ? Mathf.Lerp(0.32f, 0.52f, sm) : Mathf.Min(sm * 0.45f, 0.22f));
            target.SetFloat("_MatteSoftness", metal ? Mathf.Min(antiPlasticMatteFactor, 0.55f) : antiPlasticMatteFactor);
            target.SetFloat("_SpecularStrength", metal ? 0.36f : 0.14f);
            target.SetFloat("_EdgeSoftenStrength", bevelEdgeSoftening); target.SetFloat("_RimStrength", softRimStrength);
        }

        private Light ResolveMainDirectionalLight()
        {
            if (mainDirectionalLight != null) return mainDirectionalLight;
            if (RenderSettings.sun != null) return mainDirectionalLight = RenderSettings.sun;
            foreach (Light l in FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (l != null && l.type == LightType.Directional) return mainDirectionalLight = l;
            return null;
        }
    }
}
