using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ArniAssets.CrossPlatform
{
    /// <summary>
    /// Non-destructive lighting, post-processing, and stylized material overhaul for low-poly house/kitchen interiors.
    /// Softens hard polygon edges visually, removes standard PBR plastic glare, introduces warm trilight bounce,
    /// and harmonizes BoZo stylized characters with the environment without editing Blender meshes or BoZo assets.
    /// </summary>
    [DisallowMultipleComponent]
    public class HouseLightingAndStyleOverhaul : MonoBehaviour
    {
        private const string TrackerSourceTag = "HouseLightingAndStyleOverhaul";
        private const string StylizedShaderName = "Arni/StylizedSoftInterior";

        [Serializable]
        private class RendererMaterialBackup
        {
            public Renderer renderer;
            public Material[] originalMaterials;
        }

        [Header("Execution")]
        [Tooltip("Automatically applies the overhaul in Awake at runtime if not already baked in the scene.")]
        [SerializeField] private bool applyOnAwake = true;
        [Tooltip("Optional root objects containing the house/kitchen meshes. Leave empty to scan all non-character, non-UI MeshRenderers in the active scene.")]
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
        [Tooltip("Skip transparent/glass materials so windows and translucent props remain clear.")]
        [SerializeField] private bool skipTransparentMaterials = true;
        [Tooltip("Keywords in material or shader names that should not be converted (e.g. glass, window, water, emissive screen).")]
        [SerializeField] private string[] skipMaterialKeywords = new[] { "glass", "window", "mirror", "water", "sky", "void", "dome", "fade", "cloud", "fog", "bmac", "tmp", "ui" };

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

        [Header("Backup State (Auto-Managed for Revert)")]
        [SerializeField] [HideInInspector] private bool hasSavedBackup;
        [SerializeField] [HideInInspector] private AmbientMode savedAmbientMode;
        [SerializeField] [HideInInspector] private Color savedAmbientSky;
        [SerializeField] [HideInInspector] private Color savedAmbientEquator;
        [SerializeField] [HideInInspector] private Color savedAmbientGround;
        [SerializeField] [HideInInspector] private float savedAmbientIntensity;
        [SerializeField] [HideInInspector] private Color savedMainLightColor;
        [SerializeField] [HideInInspector] private float savedMainLightIntensity;
        [SerializeField] [HideInInspector] private float savedMainLightShadowStrength;
        [SerializeField] [HideInInspector] private LightShadows savedMainLightShadows;
        [SerializeField] [HideInInspector] private List<RendererMaterialBackup> materialBackups = new List<RendererMaterialBackup>();

        private readonly Dictionary<Material, Material> _convertedMaterialCache = new Dictionary<Material, Material>();
        private readonly List<Material> _runtimeGeneratedMaterials = new List<Material>();

        private void Awake()
        {
            if (applyOnAwake)
            {
                ApplyFullOverhaul();
            }
        }

        [ContextMenu("Apply Full Soft Stylized Overhaul in Scene")]
        public void ApplyFullOverhaul()
        {
            CaptureBackupIfNeeded();

            if (applyWarmLightingRig)
            {
                ApplySoftLighting();
            }

            if (convertEnvironmentMaterials)
            {
                ConvertEnvironmentMaterials();
            }

            if (applyPostProcessing)
            {
                ApplyPostProcessingVolume();
            }

            if (harmonizeBoZoCharacters)
            {
                HarmonizeBoZoCharacters();
            }

            Debug.Log("[HouseLightingAndStyleOverhaul] Applied cozy stylized lighting, post-processing, and soft-edge environment material overhaul.");
        }

        [ContextMenu("Convert Environment Materials Only")]
        public void ConvertEnvironmentMaterials()
        {
            // If previously applied in Edit Mode, restore original materials first so re-running always converts cleanly from originals.
            if (hasSavedBackup && materialBackups != null && materialBackups.Count > 0)
            {
                for (int i = 0; i < materialBackups.Count; i++)
                {
                    RendererMaterialBackup backup = materialBackups[i];
                    if (backup != null && backup.renderer != null && backup.originalMaterials != null)
                    {
                        backup.renderer.sharedMaterials = backup.originalMaterials;
                    }
                }
            }

            CaptureBackupIfNeeded();

            Shader stylizedShader = Shader.Find(StylizedShaderName);
            if (stylizedShader == null)
            {
                Debug.LogWarning($"[HouseLightingAndStyleOverhaul] Could not find shader '{StylizedShaderName}'. Ensure Assets/Arni Assets/Resources/StylizedSoftInterior.shader exists.");
                return;
            }

            _convertedMaterialCache.Clear();
            List<MeshRenderer> targets = CollectEnvironmentMeshRenderers();
            int convertedCount = 0;

            for (int i = 0; i < targets.Count; i++)
            {
                MeshRenderer renderer = targets[i];
                if (renderer == null)
                {
                    continue;
                }

                Material[] currentMats = renderer.sharedMaterials;
                if (currentMats == null || currentMats.Length == 0)
                {
                    continue;
                }

                bool changedAny = false;
                Material[] updatedMats = new Material[currentMats.Length];

                for (int m = 0; m < currentMats.Length; m++)
                {
                    Material sourceMat = currentMats[m];
                    if (sourceMat == null || ShouldSkipMaterial(sourceMat))
                    {
                        updatedMats[m] = sourceMat;
                        continue;
                    }

                    Material converted = GetOrCreateStylizedMaterial(sourceMat, stylizedShader);
                    updatedMats[m] = converted;
                    if (converted != sourceMat)
                    {
                        changedAny = true;
                        convertedCount++;
                    }
                }

                if (changedAny)
                {
                    renderer.sharedMaterials = updatedMats;
                }
            }

            Debug.Log($"[HouseLightingAndStyleOverhaul] Softened {convertedCount} material slots across {targets.Count} environment renderers.");
        }

        [ContextMenu("Revert Overhaul & Restore Originals")]
        public void RevertOverhaulAndRestoreOriginals()
        {
            for (int i = 0; i < materialBackups.Count; i++)
            {
                RendererMaterialBackup backup = materialBackups[i];
                if (backup != null && backup.renderer != null && backup.originalMaterials != null)
                {
                    backup.renderer.sharedMaterials = backup.originalMaterials;
                }
            }

            if (hasSavedBackup)
            {
                RenderSettings.ambientMode = savedAmbientMode;
                RenderSettings.ambientSkyColor = savedAmbientSky;
                RenderSettings.ambientEquatorColor = savedAmbientEquator;
                RenderSettings.ambientGroundColor = savedAmbientGround;
                RenderSettings.ambientIntensity = savedAmbientIntensity;

                Light dirLight = ResolveMainDirectionalLight();
                if (dirLight != null)
                {
                    dirLight.color = savedMainLightColor;
                    dirLight.intensity = savedMainLightIntensity;
                    dirLight.shadowStrength = savedMainLightShadowStrength;
                    dirLight.shadows = savedMainLightShadows;
                }
            }

            AutoAddedComponentTracker.UndoBySource(TrackerSourceTag);

            for (int i = 0; i < _runtimeGeneratedMaterials.Count; i++)
            {
                Material mat = _runtimeGeneratedMaterials[i];
                if (mat == null)
                {
                    continue;
                }

                if (Application.isPlaying)
                {
                    Destroy(mat);
                }
                else
                {
                    DestroyImmediate(mat);
                }
            }

            _runtimeGeneratedMaterials.Clear();
            _convertedMaterialCache.Clear();
            materialBackups.Clear();
            hasSavedBackup = false;

            Debug.Log("[HouseLightingAndStyleOverhaul] Reverted lighting, volumes, fill lights, and original environment materials.");
        }

        private void ApplySoftLighting()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = ambientSkyColor;
            RenderSettings.ambientEquatorColor = ambientEquatorColor;
            RenderSettings.ambientGroundColor = ambientGroundColor;
            RenderSettings.ambientIntensity = 1.0f;

            Light dirLight = ResolveMainDirectionalLight();
            if (dirLight != null)
            {
                dirLight.color = mainLightColor;
                dirLight.intensity = mainLightIntensity;
                dirLight.shadows = LightShadows.Soft;
                dirLight.shadowStrength = mainLightShadowStrength;
                dirLight.shadowBias = Mathf.Max(dirLight.shadowBias, 0.03f);
                dirLight.shadowNormalBias = Mathf.Max(dirLight.shadowNormalBias, 0.35f);
            }

            if (createSoftInteriorFillLights)
            {
                EnsureSoftFillLight(
                    "HouseLighting_WarmFill_Overhead",
                    transform.position + roomFillCenterOffset,
                    overheadFillColor,
                    overheadFillIntensity,
                    overheadFillRange);
            }
        }

        private void EnsureSoftFillLight(string objectName, Vector3 worldPos, Color color, float intensity, float range)
        {
            Transform existing = transform.Find(objectName);
            GameObject lightGo;
            if (existing != null)
            {
                lightGo = existing.gameObject;
            }
            else
            {
                lightGo = AutoAddedComponentTracker.CreateGameObjectTracked(objectName, TrackerSourceTag, typeof(Light));
                lightGo.transform.SetParent(transform, true);
            }

            lightGo.transform.position = worldPos;
            Light fillLight = lightGo.GetComponent<Light>();
            if (fillLight == null)
            {
                fillLight = AutoAddedComponentTracker.AddComponentTracked<Light>(lightGo, TrackerSourceTag);
            }

            fillLight.type = LightType.Point;
            fillLight.color = color;
            fillLight.intensity = intensity;
            fillLight.range = range;
            fillLight.shadows = LightShadows.None;
        }

        private void ApplyPostProcessingVolume()
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                UniversalAdditionalCameraData camData = cam.GetComponent<UniversalAdditionalCameraData>();
                if (camData == null)
                {
                    camData = AutoAddedComponentTracker.AddComponentTracked<UniversalAdditionalCameraData>(cam.gameObject, TrackerSourceTag);
                }

                camData.renderPostProcessing = true;
            }

            const string volumeName = "CozyStylized_Volume";
            Transform existing = transform.Find(volumeName);
            GameObject volumeGo;
            if (existing != null)
            {
                volumeGo = existing.gameObject;
            }
            else
            {
                volumeGo = AutoAddedComponentTracker.CreateGameObjectTracked(volumeName, TrackerSourceTag, typeof(Volume));
                volumeGo.transform.SetParent(transform, true);
            }

            Volume volume = volumeGo.GetComponent<Volume>();
            if (volume == null)
            {
                volume = AutoAddedComponentTracker.AddComponentTracked<Volume>(volumeGo, TrackerSourceTag);
            }

            volume.isGlobal = true;
            volume.priority = 10f;

            VolumeProfile profile = volume.sharedProfile;
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.name = "CozyStylized_Profile";
                volume.sharedProfile = profile;
            }

            if (!profile.TryGet(out Tonemapping tonemapping))
            {
                tonemapping = profile.Add<Tonemapping>(true);
            }
            tonemapping.active = true;
            tonemapping.mode.Override(TonemappingMode.Neutral);

            if (!profile.TryGet(out Bloom bloom))
            {
                bloom = profile.Add<Bloom>(true);
            }
            bloom.active = true;
            bloom.threshold.Override(bloomThreshold);
            bloom.intensity.Override(bloomIntensity);
            bloom.scatter.Override(0.72f);
            bloom.tint.Override(new Color(1.0f, 0.95f, 0.88f, 1f));

            if (!profile.TryGet(out ColorAdjustments colorAdjust))
            {
                colorAdjust = profile.Add<ColorAdjustments>(true);
            }
            colorAdjust.active = true;
            colorAdjust.contrast.Override(softContrast);
            colorAdjust.saturation.Override(warmSaturation);
            colorAdjust.colorFilter.Override(colorFilter);

            if (!profile.TryGet(out LiftGammaGain lgg))
            {
                lgg = profile.Add<LiftGammaGain>(true);
            }
            lgg.active = true;
            lgg.lift.Override(new Vector4(1.02f, 1.01f, 1.02f, 0.025f));
            lgg.gamma.Override(new Vector4(1.01f, 1.00f, 0.985f, 0.01f));
        }

        [ContextMenu("Harmonize BoZo Characters Only")]
        public void HarmonizeBoZoCharacters()
        {
            Renderer[] allRenderers = FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            int updated = 0;

            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null || !IsBoZoCharacterRenderer(r))
                {
                    continue;
                }

                Material mat = r.sharedMaterial;
                if (mat == null)
                {
                    continue;
                }

                r.lightProbeUsage = LightProbeUsage.BlendProbes;
                r.GetPropertyBlock(mpb);

                if (mat.HasProperty("_ShadowColor"))
                {
                    mpb.SetColor("_ShadowColor", characterShadowColor);
                }
                if (mat.HasProperty("_ShadowEdgeColor"))
                {
                    mpb.SetColor("_ShadowEdgeColor", characterShadowEdgeColor);
                }
                if (mat.HasProperty("_AmbiantStrength"))
                {
                    mpb.SetFloat("_AmbiantStrength", characterAmbientStrength);
                }
                if (mat.HasProperty("_ShadowSharpness"))
                {
                    mpb.SetFloat("_ShadowSharpness", characterShadowSharpness);
                }

                r.SetPropertyBlock(mpb);
                updated++;
            }

            Debug.Log($"[HouseLightingAndStyleOverhaul] Harmonized {updated} BoZo character renderers with soft warm ambient and shadow properties.");
        }

        private void CaptureBackupIfNeeded()
        {
            if (hasSavedBackup)
            {
                return;
            }

            savedAmbientMode = RenderSettings.ambientMode;
            savedAmbientSky = RenderSettings.ambientSkyColor;
            savedAmbientEquator = RenderSettings.ambientEquatorColor;
            savedAmbientGround = RenderSettings.ambientGroundColor;
            savedAmbientIntensity = RenderSettings.ambientIntensity;

            Light dirLight = ResolveMainDirectionalLight();
            if (dirLight != null)
            {
                savedMainLightColor = dirLight.color;
                savedMainLightIntensity = dirLight.intensity;
                savedMainLightShadowStrength = dirLight.shadowStrength;
                savedMainLightShadows = dirLight.shadows;
            }

            materialBackups.Clear();
            List<MeshRenderer> targets = CollectEnvironmentMeshRenderers();
            for (int i = 0; i < targets.Count; i++)
            {
                MeshRenderer renderer = targets[i];
                if (renderer == null)
                {
                    continue;
                }

                Material[] mats = renderer.sharedMaterials;
                Material[] copy = new Material[mats.Length];
                Array.Copy(mats, copy, mats.Length);
                materialBackups.Add(new RendererMaterialBackup
                {
                    renderer = renderer,
                    originalMaterials = copy
                });
            }

            hasSavedBackup = true;
        }

        private List<MeshRenderer> CollectEnvironmentMeshRenderers()
        {
            List<MeshRenderer> results = new List<MeshRenderer>();
            HashSet<MeshRenderer> seen = new HashSet<MeshRenderer>();

            if (environmentRoots != null && environmentRoots.Length > 0)
            {
                for (int i = 0; i < environmentRoots.Length; i++)
                {
                    Transform root = environmentRoots[i];
                    if (root == null)
                    {
                        continue;
                    }

                    MeshRenderer[] childRenderers = root.GetComponentsInChildren<MeshRenderer>(true);
                    for (int j = 0; j < childRenderers.Length; j++)
                    {
                        TryAddEnvironmentRenderer(childRenderers[j], seen, results);
                    }
                }
            }
            else
            {
                MeshRenderer[] sceneRenderers = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                for (int i = 0; i < sceneRenderers.Length; i++)
                {
                    TryAddEnvironmentRenderer(sceneRenderers[i], seen, results);
                }
            }

            return results;
        }

        private void TryAddEnvironmentRenderer(MeshRenderer renderer, HashSet<MeshRenderer> seen, List<MeshRenderer> results)
        {
            if (renderer == null || !renderer.enabled || seen.Contains(renderer))
            {
                return;
            }

            if (renderer.GetComponentInParent<Canvas>() != null)
            {
                return;
            }

            string goName = renderer.gameObject.name;
            if (!string.IsNullOrEmpty(goName) &&
                (goName.IndexOf("fade", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 goName.IndexOf("void", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 goName.IndexOf("dome", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 goName.IndexOf("cloud", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 goName.IndexOf("collider", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 goName.IndexOf("trigger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 goName.IndexOf("skybox", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return;
            }

            if (IsBoZoCharacterRenderer(renderer))
            {
                return;
            }

            seen.Add(renderer);
            results.Add(renderer);
        }

        private static bool IsBoZoCharacterRenderer(Renderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            if (renderer.sharedMaterial != null &&
                renderer.sharedMaterial.shader != null &&
                renderer.sharedMaterial.shader.name.IndexOf("BMAC", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            MonoBehaviour[] parents = renderer.GetComponentsInParent<MonoBehaviour>(true);
            for (int i = 0; i < parents.Length; i++)
            {
                if (parents[i] != null && parents[i].GetType().Name.IndexOf("OutfitSystem", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private bool ShouldSkipMaterial(Material mat)
        {
            if (mat.shader == null)
            {
                return true;
            }

            if (mat.shader.name == StylizedShaderName)
            {
                return false;
            }

            if (skipTransparentMaterials)
            {
                // Skip AlphaTest/Cutout (>= 2450) and Transparent/Overlay (>= 3000) so translucent windows, overlays, and foliage stay intact.
                if (mat.renderQueue >= (int)RenderQueue.AlphaTest)
                {
                    return true;
                }

                string renderType = mat.GetTag("RenderType", false, string.Empty);
                if (!string.IsNullOrEmpty(renderType) &&
                    (renderType.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     renderType.IndexOf("Fade", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     renderType.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }

                if ((mat.HasProperty("_Surface") && mat.GetFloat("_Surface") > 0.5f) ||
                    (mat.HasProperty("_AlphaClip") && mat.GetFloat("_AlphaClip") > 0.5f) ||
                    (!mat.HasProperty("_Surface") && mat.HasProperty("_Mode") && mat.GetFloat("_Mode") >= 0.5f))
                {
                    return true;
                }

                if (mat.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") ||
                    mat.IsKeywordEnabled("_ALPHATEST_ON") ||
                    mat.IsKeywordEnabled("_ALPHABLEND_ON") ||
                    mat.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON"))
                {
                    return true;
                }

                Color baseCol = mat.HasProperty("_BaseColor")
                    ? mat.GetColor("_BaseColor")
                    : (mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white);
                if (baseCol.a < 0.99f)
                {
                    return true;
                }
            }

            string matName = mat.name ?? string.Empty;
            string shaderName = mat.shader.name ?? string.Empty;
            if (skipMaterialKeywords != null)
            {
                for (int i = 0; i < skipMaterialKeywords.Length; i++)
                {
                    string kw = skipMaterialKeywords[i];
                    if (string.IsNullOrEmpty(kw))
                    {
                        continue;
                    }

                    if (matName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        shaderName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private Material GetOrCreateStylizedMaterial(Material source, Shader stylizedShader)
        {
            if (_convertedMaterialCache.TryGetValue(source, out Material cached))
            {
                ApplyStyleParametersToMaterial(cached, source);
                return cached;
            }

            Material mat = source.shader == stylizedShader
                ? source
                : new Material(stylizedShader) { name = source.name + "_StylizedSoft" };

            if (mat != source)
            {
                CopyCommonSurfaceMaps(source, mat);
                _runtimeGeneratedMaterials.Add(mat);
            }

            ApplyStyleParametersToMaterial(mat, source);
            _convertedMaterialCache[source] = mat;
            return mat;
        }

        private static void CopyCommonSurfaceMaps(Material src, Material dst)
        {
            Texture mainTex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : null;
            if (mainTex == null && src.HasProperty("_MainTex"))
            {
                mainTex = src.GetTexture("_MainTex");
            }
            if (mainTex != null)
            {
                dst.SetTexture("_BaseMap", mainTex);
                if (src.HasProperty("_BaseMap"))
                {
                    dst.SetTextureScale("_BaseMap", src.GetTextureScale("_BaseMap"));
                    dst.SetTextureOffset("_BaseMap", src.GetTextureOffset("_BaseMap"));
                }
                else if (src.HasProperty("_MainTex"))
                {
                    dst.SetTextureScale("_BaseMap", src.GetTextureScale("_MainTex"));
                    dst.SetTextureOffset("_BaseMap", src.GetTextureOffset("_MainTex"));
                }
            }

            Color baseColor = src.HasProperty("_BaseColor")
                ? src.GetColor("_BaseColor")
                : (src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white);
            dst.SetColor("_BaseColor", baseColor);

            if (src.HasProperty("_BumpMap"))
            {
                Texture bump = src.GetTexture("_BumpMap");
                if (bump != null)
                {
                    dst.SetTexture("_BumpMap", bump);
                    float bumpScale = src.HasProperty("_BumpScale") ? src.GetFloat("_BumpScale") : 1f;
                    dst.SetFloat("_BumpScale", Mathf.Min(bumpScale, 0.8f));
                }
            }

            // Unity Asset Store materials often store white in _EmissionColor even when _EMISSION is turned off.
            // Never copy _EmissionColor unless emission is actually enabled on the source material.
            bool emissionEnabled = src.IsKeywordEnabled("_EMISSION") &&
                                   (src.globalIlluminationFlags & MaterialGlobalIlluminationFlags.EmissiveIsBlack) == 0;
            if (emissionEnabled && src.HasProperty("_EmissionColor"))
            {
                Color emissionColor = src.GetColor("_EmissionColor");
                if (emissionColor.maxColorComponent > 0.001f)
                {
                    dst.SetColor("_EmissionColor", emissionColor);
                    if (src.HasProperty("_EmissionMap"))
                    {
                        Texture emTex = src.GetTexture("_EmissionMap");
                        if (emTex != null)
                        {
                            dst.SetTexture("_EmissionMap", emTex);
                            dst.SetFloat("_UseEmissionMap", 1f);
                        }
                    }
                }
            }
            else
            {
                dst.SetColor("_EmissionColor", Color.black);
                dst.SetFloat("_UseEmissionMap", 0f);
            }
        }

        private void ApplyStyleParametersToMaterial(Material target, Material source)
        {
            float sourceMetallic = source.HasProperty("_Metallic") ? source.GetFloat("_Metallic") : 0f;
            float sourceSmoothness = source.HasProperty("_Smoothness")
                ? source.GetFloat("_Smoothness")
                : (source.HasProperty("_Glossiness") ? source.GetFloat("_Glossiness") : 0.25f);

            // Preserve subtle brushed satin sheen for sinks/appliances while making walls, wood, and counters matte-soft.
            bool looksLikeMetalFixture = sourceMetallic > 0.55f;
            float clampedSmoothness = looksLikeMetalFixture ? Mathf.Lerp(0.32f, 0.52f, sourceSmoothness) : Mathf.Min(sourceSmoothness * 0.45f, 0.22f);
            float matteFactor = looksLikeMetalFixture ? Mathf.Min(antiPlasticMatteFactor, 0.55f) : antiPlasticMatteFactor;
            float specStrength = looksLikeMetalFixture ? 0.36f : 0.14f;

            target.SetFloat("_LightWrap", lightWrap);
            target.SetFloat("_ShadowThreshold", shadowThreshold);
            target.SetFloat("_ShadowSoftness", shadowSoftness);
            target.SetFloat("_RampInfluence", rampInfluence);
            target.SetFloat("_UpwardNormalBias", upwardNormalBias);
            target.SetFloat("_ReceiveShadowStrength", receiveShadowStrength);
            target.SetColor("_ShadowTint", shadowTint);
            target.SetFloat("_ShadowTintStrength", shadowTintStrength);
            target.SetColor("_BounceTopColor", skyBounceColor);
            target.SetColor("_BounceBottomColor", floorBounceColor);
            target.SetFloat("_BounceStrength", trilightBounceStrength);
            target.SetFloat("_Smoothness", clampedSmoothness);
            target.SetFloat("_MatteSoftness", matteFactor);
            target.SetFloat("_SpecularStrength", specStrength);
            target.SetFloat("_EdgeSoftenStrength", bevelEdgeSoftening);
            target.SetFloat("_RimStrength", softRimStrength);
        }

        private Light ResolveMainDirectionalLight()
        {
            if (mainDirectionalLight != null)
            {
                return mainDirectionalLight;
            }

            if (RenderSettings.sun != null)
            {
                mainDirectionalLight = RenderSettings.sun;
                return mainDirectionalLight;
            }

            Light[] lights = FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null && lights[i].type == LightType.Directional)
                {
                    mainDirectionalLight = lights[i];
                    return mainDirectionalLight;
                }
            }

            return null;
        }

        private void OnDestroy()
        {
            // Clean up runtime-created material instances only during play mode teardown.
            if (!Application.isPlaying)
            {
                return;
            }

            for (int i = 0; i < _runtimeGeneratedMaterials.Count; i++)
            {
                if (_runtimeGeneratedMaterials[i] != null)
                {
                    Destroy(_runtimeGeneratedMaterials[i]);
                }
            }

            _runtimeGeneratedMaterials.Clear();
        }
    }
}
