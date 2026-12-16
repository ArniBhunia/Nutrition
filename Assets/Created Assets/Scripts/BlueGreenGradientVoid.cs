using UnityEngine;
using UnityEngine.Rendering;

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Renders a seamless 360-degree blue-and-green gradient background surrounding all sides of the player
    /// (for Desktop, WebGL, and VR headsets) PLUS an optional visible VR grounding floor with subtle grid & rings,
    /// without altering scene lighting unless explicitly opted in.
    /// </summary>
    [DisallowMultipleComponent]
    public class BlueGreenGradientVoid : MonoBehaviour
    {
        [Header("Gradient Colors")]
        [SerializeField] private Color zenithBlue = new Color(0.04f, 0.16f, 0.36f, 1f);
        [SerializeField] private Color upperOceanBlue = new Color(0.08f, 0.38f, 0.68f, 1f);
        [SerializeField] private Color horizonTeal = new Color(0.08f, 0.62f, 0.56f, 1f);
        [SerializeField] private Color lowerEmeraldGreen = new Color(0.05f, 0.44f, 0.32f, 1f);
        [SerializeField] private Color nadirDeepTeal = new Color(0.02f, 0.18f, 0.20f, 1f);
        [Range(0f, 0.5f)]
        [SerializeField] private float azimuthShimmer = 0.16f;
        [Range(-0.4f, 0.4f)]
        [SerializeField] private float horizonOffset = -0.02f;

        [Header("VR 360 Background Dome (Leaves Scene Lighting Untouched)")]
        [Tooltip("Keep OFF so scene Skybox & character lighting stay unchanged; the Void Dome renders the 360 background gradient cleanly.")]
        [SerializeField] private bool applyToSkybox = false;
        [Tooltip("Creates an inward-facing surrounding sphere dome around Camera.main/stage so the gradient surrounds all sides.")]
        [SerializeField] private bool createSurroundingVoidDome = true;
        [Tooltip("Editable scene reference for the Void Dome. Right-click -> Build Editable Void Dome & Floor in Scene to generate and position it manually.")]
        [SerializeField] private GameObject voidDomeObj;
        [SerializeField] private float voidDomeRadius = 60f;
        [Tooltip("If checked, moves the Void Dome to follow Camera.main every frame. Leave OFF to keep your manually placed Dome position.")]
        [SerializeField] private bool followMainCameraPosition = false;
        [Tooltip("Keep OFF to preserve original scene ambient lighting on characters and props.")]
        [SerializeField] private bool applyMatchingTrilightAmbient = false;

        [Header("Visible VR Grounding Floor")]
        [Tooltip("Creates a circular studio floor with subtle meter grid & rings so VR players remain grounded and oriented.")]
        [SerializeField] private bool createVisibleStudioFloor = true;
        [Tooltip("Editable scene reference for the VR Grounding Floor. Move/scale it freely in Edit Mode.")]
        [SerializeField] private GameObject studioFloorObj;
        [SerializeField] private float floorYOffset = -0.005f;
        [SerializeField] private float floorRadius = 12f;
        [SerializeField] private Color floorInnerColor = new Color(0.06f, 0.22f, 0.28f, 0.94f);
        [SerializeField] private Color floorOuterColor = new Color(0.04f, 0.34f, 0.30f, 0.0f);
        [SerializeField] private Color floorGridColor = new Color(0.18f, 0.68f, 0.62f, 0.30f);
        [SerializeField] private Color floorRingColor = new Color(0.24f, 0.78f, 0.86f, 0.45f);
        [SerializeField] private float floorGridSpacing = 1.0f;
        [SerializeField] private float floorRingSpacing = 2.0f;
        [SerializeField] private bool addFloorCollider = true;

        private Transform fallbackFloorAnchor;
        private Material skyboxMaterial;
        private Material domeMaterial;
        private Material floorMaterial;
        private bool runtimeCreatedDome;
        private bool runtimeCreatedFloor;

        private bool hasSavedRenderState;
        private Material savedSkybox;
        private AmbientMode savedAmbientMode;
        private Color savedSkyColor;
        private Color savedEquatorColor;
        private Color savedGroundColor;
        private CameraClearFlags savedClearFlags;
        private Camera modifiedCamera;

        private void OnEnable()
        {
            ActivateVoid();
        }

        private void OnDisable()
        {
            DeactivateVoid();
        }

        private void OnDestroy()
        {
            if (runtimeCreatedDome && voidDomeObj != null) Destroy(voidDomeObj);
            if (runtimeCreatedFloor && studioFloorObj != null) Destroy(studioFloorObj);
            if (skyboxMaterial != null) Destroy(skyboxMaterial);
            if (domeMaterial != null) Destroy(domeMaterial);
            if (floorMaterial != null) Destroy(floorMaterial);
        }

        public void SetFloorReferenceAnchor(Transform anchor)
        {
            fallbackFloorAnchor = anchor;
        }

        [ContextMenu("Build Editable Void Dome & Floor in Scene")]
        public void BuildEditableEnvironmentInScene()
        {
            Shader voidShader = Resources.Load<Shader>("BlueGreenGradientVoid")
                ?? Shader.Find("Arni/BlueGreenGradientVoid");
            if (voidShader != null && createSurroundingVoidDome)
            {
                EnsureVoidDome(voidShader, isEditModeBuild: true);
                if (voidDomeObj != null) voidDomeObj.SetActive(true);
            }
            if (createVisibleStudioFloor)
            {
                EnsureStudioFloor(isEditModeBuild: true);
                if (studioFloorObj != null) studioFloorObj.SetActive(true);
            }
#if UNITY_EDITOR
            if (!Application.isPlaying)
                UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        private void LateUpdate()
        {
            if (voidDomeObj != null && voidDomeObj.activeSelf && followMainCameraPosition && Camera.main != null)
            {
                voidDomeObj.transform.position = Camera.main.transform.position;
            }
        }

        public void ActivateVoid()
        {
            Shader voidShader = Resources.Load<Shader>("BlueGreenGradientVoid")
                ?? Shader.Find("Arni/BlueGreenGradientVoid");
            if (voidShader == null || !voidShader.isSupported)
                return;

            if (applyToSkybox || applyMatchingTrilightAmbient)
                SaveCurrentRenderSettingsIfNeeded();

            if (applyToSkybox)
            {
                if (skyboxMaterial == null)
                    skyboxMaterial = new Material(voidShader) { name = "BlueGreenVoid_SkyboxMat", hideFlags = HideFlags.DontSave };
                ApplyProperties(skyboxMaterial, cullMode: 0f, zWrite: 0f);
                RenderSettings.skybox = skyboxMaterial;

                Camera cam = Camera.main;
                if (cam != null)
                {
                    modifiedCamera = cam;
                    cam.clearFlags = CameraClearFlags.Skybox;
                }
            }

            if (createSurroundingVoidDome)
            {
                EnsureVoidDome(voidShader, isEditModeBuild: false);
                if (voidDomeObj != null)
                    voidDomeObj.SetActive(true);
            }

            if (createVisibleStudioFloor)
            {
                EnsureStudioFloor(isEditModeBuild: false);
                if (studioFloorObj != null)
                    studioFloorObj.SetActive(true);
            }

            if (applyMatchingTrilightAmbient)
            {
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = upperOceanBlue * 1.15f;
                RenderSettings.ambientEquatorColor = horizonTeal * 0.95f;
                RenderSettings.ambientGroundColor = lowerEmeraldGreen * 0.75f;
            }

            if (applyToSkybox || applyMatchingTrilightAmbient)
                DynamicGI.UpdateEnvironment();
        }

        public void DeactivateVoid()
        {
            if (voidDomeObj != null)
                voidDomeObj.SetActive(false);

            if (studioFloorObj != null)
                studioFloorObj.SetActive(false);

            if (!hasSavedRenderState) return;

            RenderSettings.skybox = savedSkybox;
            RenderSettings.ambientMode = savedAmbientMode;
            RenderSettings.ambientSkyColor = savedSkyColor;
            RenderSettings.ambientEquatorColor = savedEquatorColor;
            RenderSettings.ambientGroundColor = savedGroundColor;

            if (modifiedCamera != null)
                modifiedCamera.clearFlags = savedClearFlags;

            hasSavedRenderState = false;
            DynamicGI.UpdateEnvironment();
        }

        private void SaveCurrentRenderSettingsIfNeeded()
        {
            if (hasSavedRenderState) return;
            savedSkybox = RenderSettings.skybox;
            savedAmbientMode = RenderSettings.ambientMode;
            savedSkyColor = RenderSettings.ambientSkyColor;
            savedEquatorColor = RenderSettings.ambientEquatorColor;
            savedGroundColor = RenderSettings.ambientGroundColor;

            Camera cam = Camera.main;
            if (cam != null)
            {
                modifiedCamera = cam;
                savedClearFlags = cam.clearFlags;
            }
            hasSavedRenderState = true;
        }

        private void EnsureVoidDome(Shader voidShader, bool isEditModeBuild)
        {
            bool newlyCreated = false;
            if (voidDomeObj == null)
                voidDomeObj = GameObject.Find("VR360_BlueGreenGradientVoidDome");

            if (voidDomeObj == null)
            {
                voidDomeObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                voidDomeObj.name = "VR360_BlueGreenGradientVoidDome";
                newlyCreated = true;
                if (!isEditModeBuild && Application.isPlaying)
                {
                    voidDomeObj.hideFlags = HideFlags.DontSave;
                    runtimeCreatedDome = true;
                }
                else
                {
                    runtimeCreatedDome = false;
#if UNITY_EDITOR
                    if (!Application.isPlaying)
                        UnityEditor.Undo.RegisterCreatedObjectUndo(voidDomeObj, "Create VR360_BlueGreenGradientVoidDome");
#endif
                }

                Collider col = voidDomeObj.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }

                Renderer rend = voidDomeObj.GetComponent<Renderer>();
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
                rend.lightProbeUsage = LightProbeUsage.Off;
                rend.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            if (domeMaterial == null)
            {
                domeMaterial = new Material(voidShader)
                {
                    name = "BlueGreenVoid_DomeMat",
                    hideFlags = Application.isPlaying ? HideFlags.DontSave : HideFlags.None
                };
            }

            ApplyProperties(domeMaterial, cullMode: 1f, zWrite: 1f); // Cull Front + ZWrite On renders inward across all 360 sides over skybox without altering lighting
            voidDomeObj.GetComponent<Renderer>().sharedMaterial = domeMaterial;

            if (newlyCreated || (followMainCameraPosition && Application.isPlaying))
            {
                float d = Mathf.Max(6f, voidDomeRadius) * 2f;
                voidDomeObj.transform.localScale = new Vector3(d, d, d);
                voidDomeObj.transform.position = (followMainCameraPosition && Camera.main != null)
                    ? Camera.main.transform.position
                    : transform.position;
            }
        }

        private void EnsureStudioFloor(bool isEditModeBuild)
        {
            Shader floorShader = Resources.Load<Shader>("BlueGreenStudioFloor")
                ?? Shader.Find("Arni/BlueGreenStudioFloor");
            if (floorShader == null || !floorShader.isSupported)
                return;

            bool newlyCreated = false;
            if (studioFloorObj == null)
                studioFloorObj = GameObject.Find("VRStudio_GroundingFloor");

            if (studioFloorObj == null)
            {
                studioFloorObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
                studioFloorObj.name = "VRStudio_GroundingFloor";
                newlyCreated = true;
                if (!isEditModeBuild && Application.isPlaying)
                {
                    studioFloorObj.hideFlags = HideFlags.DontSave;
                    runtimeCreatedFloor = true;
                }
                else
                {
                    runtimeCreatedFloor = false;
#if UNITY_EDITOR
                    if (!Application.isPlaying)
                        UnityEditor.Undo.RegisterCreatedObjectUndo(studioFloorObj, "Create VRStudio_GroundingFloor");
#endif
                }

                Collider existingCol = studioFloorObj.GetComponent<Collider>();
                if (existingCol != null)
                {
                    if (Application.isPlaying) Destroy(existingCol);
                    else DestroyImmediate(existingCol);
                }

                if (addFloorCollider)
                {
                    BoxCollider box = studioFloorObj.AddComponent<BoxCollider>();
                    box.size = new Vector3(1f, 1f, 0.04f);
                    box.center = new Vector3(0f, 0f, 0.02f);
                }

                Renderer rend = studioFloorObj.GetComponent<Renderer>();
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
                rend.lightProbeUsage = LightProbeUsage.Off;
                rend.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            if (floorMaterial == null)
            {
                floorMaterial = new Material(floorShader)
                {
                    name = "BlueGreenStudioFloorMat",
                    hideFlags = Application.isPlaying ? HideFlags.DontSave : HideFlags.None
                };
            }

            floorMaterial.SetColor("_InnerColor", floorInnerColor);
            floorMaterial.SetColor("_OuterColor", floorOuterColor);
            floorMaterial.SetColor("_GridColor", floorGridColor);
            floorMaterial.SetColor("_RingColor", floorRingColor);
            floorMaterial.SetFloat("_FloorRadius", Mathf.Max(2f, floorRadius));
            floorMaterial.SetFloat("_GridSpacing", Mathf.Max(0.2f, floorGridSpacing));
            floorMaterial.SetFloat("_RingSpacing", Mathf.Max(0.5f, floorRingSpacing));
            studioFloorObj.GetComponent<Renderer>().sharedMaterial = floorMaterial;

            if (newlyCreated)
                PositionStudioFloor();
        }

        private void PositionStudioFloor()
        {
            if (studioFloorObj == null) return;
            Vector3 anchorPos = fallbackFloorAnchor != null
                ? fallbackFloorAnchor.position
                : (Camera.main != null ? new Vector3(Camera.main.transform.position.x, 0f, Camera.main.transform.position.z) : transform.position);

            float size = Mathf.Max(2f, floorRadius) * 2f;
            studioFloorObj.transform.position = new Vector3(anchorPos.x, anchorPos.y + floorYOffset, anchorPos.z);
            studioFloorObj.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            studioFloorObj.transform.localScale = new Vector3(size, size, 1f);
        }

        private void ApplyProperties(Material mat, float cullMode, float zWrite)
        {
            if (mat == null) return;
            mat.SetColor("_TopBlue", zenithBlue);
            mat.SetColor("_UpperBlue", upperOceanBlue);
            mat.SetColor("_HorizonTeal", horizonTeal);
            mat.SetColor("_LowerGreen", lowerEmeraldGreen);
            mat.SetColor("_BottomDeepGreen", nadirDeepTeal);
            mat.SetFloat("_SideBlendStrength", azimuthShimmer);
            mat.SetFloat("_HorizonHeight", horizonOffset);
            mat.SetFloat("_CullMode", cullMode);
            if (mat.HasProperty("_ZWrite"))
                mat.SetFloat("_ZWrite", zWrite);
        }
    }
}
