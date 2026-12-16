using System;
using Heartland.Accessibility;
using Heartland.Character;
using Heartland.Core;
using Heartland.Theming;
using Heartland.World;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace Heartland.Gameplay
{
    using AccessibleObject = Heartland.Accessibility.AccessibleObject;
    using CanvasBillboardToMainCamera = Heartland.World.CanvasBillboardToMainCamera;
    using CharacterHoverHighlight = Heartland.Character.CharacterHoverHighlight;
    using UIThemeSettings = Heartland.Theming.UIThemeSettings;

    /// <summary>
    /// Runtime handler attached/configured automatically by ModuleManager for any task prop:
    /// - Hover glow matching character glow (CharacterHoverHighlight on MeshRenderer / SkinnedMeshRenderer)
    /// - Click / VR select / VR grab -> ModuleManager verbal feedback
    /// - Floating billboard UI text label (no connecting line)
    /// - Inspection rotation: PC UI buttons on desktop, XRGrabInteractable pickup on VR.
    /// </summary>
    public class TaskInteractableObject : MonoBehaviour, IThemeableUI
    {
        [Header("Standalone Fallback Config (Auto-Overwritten By ModuleManager)")]
        [SerializeField] private string objectTitle = "Task Object";
        [SerializeField] private bool showFloatingLabel = true;
        [SerializeField] private Vector3 labelOffset = new Vector3(0f, 0.32f, 0f);
        [SerializeField] private Vector2 autoLabelSize = new Vector2(280f, 70f);
        [SerializeField] private float autoLabelScale = 0.0011f;
        [SerializeField] private Canvas customLabelCanvas;
        [SerializeField] private TMP_Text customLabelText;
        [SerializeField] private bool enableHoverGlow = true;
        [SerializeField] private Color hoverGlowColor = new Color(0.25f, 0.85f, 1.0f, 1.0f);
        [SerializeField] private float glowOutlineWidth = 0.01f;
        [SerializeField] private ModuleManager moduleManager;
        [SerializeField] private ModuleManager.DialogueLine feedbackDialogue;
        [SerializeField] private bool enableInspectionRotation = false;
        [SerializeField] private float pcRotateStepDegrees = 30f;
        [SerializeField] private float pcHoldRotateSpeed = 95f;
        [SerializeField] private bool returnToStartPoseOnVRRelease = true;
        [SerializeField] private GameObject customPCRotationPanel;
        [SerializeField] private bool autoCreatePCRotationButtonsIfEmpty = true;
        [SerializeField] private UIThemeSettings uiTheme;

        public UnityEvent OnObjectSelected;

        private WorldPointerInteractable pointerInteractable;
        private CharacterHoverHighlight hoverHighlight;
        private XRGrabInteractable grabInteractable;
        private Rigidbody rb;
        private Canvas activeLabelCanvas;
        private TMP_Text activeLabelText;
        private GameObject labelCardObject;
        private GameObject autoPCRotatePanel;

        private Vector3 startLocalPos;
        private Quaternion startLocalRot;
        private bool startPoseCaptured;
        private bool initialized;
        private float holdYawDir;
        private float holdPitchDir;
        private bool isTaskActive;
        private bool isInteractionUnlocked = true;
        private bool isSelected;
        private Action<TaskInteractableObject> onInspectedCallback;

        public bool IsInspected { get; private set; }
        public string ObjectTitle => objectTitle;
        public ModuleManager.DialogueLine FeedbackDialogue => feedbackDialogue;

        private void Awake() => CaptureStartPose();

        private void Start()
        {
            if (!initialized)
                EnsureInitialized();
        }

        private void OnDestroy()
        {
            if (grabInteractable != null)
            {
                grabInteractable.selectEntered.RemoveListener(OnVRGrabbed);
                grabInteractable.selectExited.RemoveListener(OnVRReleased);
            }
        }

        public void ApplyConfiguration(
            ModuleManager.TaskObjectConfig cfg,
            ModuleManager.SharedObjectVisualSettings defaults,
            ModuleManager manager)
        {
            CaptureStartPose();

            if (cfg != null)
            {
                objectTitle = !string.IsNullOrEmpty(cfg.objectTitle) ? cfg.objectTitle : gameObject.name;
                feedbackDialogue = cfg.feedbackDialogue;
                enableInspectionRotation = cfg.enableInspectionRotation;
                showFloatingLabel = cfg.showFloatingLabel;
                labelOffset = cfg.labelOffset;
                customLabelCanvas = cfg.customLabelCanvas;
                customLabelText = cfg.customLabelText;
                customPCRotationPanel = cfg.customPCRotationPanel;
            }

            if (defaults != null)
            {
                enableHoverGlow = defaults.enableHoverGlow;
                hoverGlowColor = defaults.hoverGlowColor;
                glowOutlineWidth = defaults.glowOutlineWidth;
                autoLabelSize = defaults.autoLabelSize;
                autoLabelScale = defaults.autoLabelScale;
                pcRotateStepDegrees = defaults.pcRotateStepDegrees;
                pcHoldRotateSpeed = defaults.pcHoldRotateSpeed;
                returnToStartPoseOnVRRelease = defaults.returnToStartPoseOnVRRelease;
                autoCreatePCRotationButtonsIfEmpty = defaults.autoCreatePCRotationButtonsIfEmpty;
                if (defaults.uiTheme != null) uiTheme = defaults.uiTheme;
            }

            if (manager != null) moduleManager = manager;

            EnsureInitialized();
            if (activeLabelText != null) activeLabelText.text = objectTitle;
            ApplyTheme(uiTheme);
        }

        private void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;

            if (moduleManager == null)
                moduleManager = FindFirstObjectByType<ModuleManager>(FindObjectsInactive.Include);

            SetupInteractionAndGlow();
            SetupFloatingLabel();
            SetupRotationModeForPlatform();
        }

        private void CaptureStartPose()
        {
            if (startPoseCaptured) return;
            startLocalPos = transform.localPosition;
            startLocalRot = transform.localRotation;
            startPoseCaptured = true;
        }

        public void SetTaskActive(bool active, Action<TaskInteractableObject> inspectedCallback = null, bool interactable = true)
        {
            EnsureInitialized();
            isTaskActive = active;
            isInteractionUnlocked = active && interactable;
            onInspectedCallback = inspectedCallback;

            if (!active)
            {
                IsInspected = false;
                SetSelected(false);
                ResetObjectPose();
            }

            gameObject.SetActive(active);
            if (active) SetupRotationModeForPlatform();
            if (pointerInteractable != null) pointerInteractable.enabled = isInteractionUnlocked;
            if (hoverHighlight != null) hoverHighlight.enabled = isInteractionUnlocked;
            RefreshCanvasVisibility();
        }

        public void SetSelected(bool selected)
        {
            isSelected = selected;
            RefreshPCRotationPanelVisibility();
            RefreshCanvasVisibility();
        }

        public void SelectObject()
        {
            if (!isInteractionUnlocked || (!isTaskActive && !gameObject.activeInHierarchy)) return;

            IsInspected = true;
            SetSelected(true);

            if (moduleManager == null)
                moduleManager = FindFirstObjectByType<ModuleManager>(FindObjectsInactive.Include);

            if (onInspectedCallback == null &&
                moduleManager != null &&
                (!string.IsNullOrEmpty(feedbackDialogue.translationID) ||
                 !string.IsNullOrEmpty(feedbackDialogue.text) ||
                 feedbackDialogue.bakedLipSync != null ||
                 feedbackDialogue.voiceClip != null))
            {
                moduleManager.PlayDialogueLine(feedbackDialogue);
            }

            AccessibleObject.Speak($"Selected {objectTitle}");
            OnObjectSelected?.Invoke();
            onInspectedCallback?.Invoke(this);
        }

        private void Update()
        {
            if (!isTaskActive || !isInteractionUnlocked || !enableInspectionRotation || XRSettings.isDeviceActive) return;

            if (Mathf.Abs(holdYawDir) > 0.01f)
                transform.Rotate(Vector3.up, holdYawDir * pcHoldRotateSpeed * Time.deltaTime, Space.World);
            if (Mathf.Abs(holdPitchDir) > 0.01f)
            {
                Camera cam = Camera.main;
                Vector3 axis = cam != null ? cam.transform.right : Vector3.right;
                transform.Rotate(axis, holdPitchDir * pcHoldRotateSpeed * Time.deltaTime, Space.World);
            }
        }

        private void LateUpdate()
        {
            if (!gameObject.activeInHierarchy) return;
            if (activeLabelCanvas != null && customLabelCanvas == null)
                activeLabelCanvas.transform.position = transform.position + labelOffset;
        }

        public void RotateLeft() => transform.Rotate(Vector3.up, pcRotateStepDegrees, Space.World);
        public void RotateRight() => transform.Rotate(Vector3.up, -pcRotateStepDegrees, Space.World);
        public void RotateUp()
        {
            Vector3 axis = Camera.main != null ? Camera.main.transform.right : Vector3.right;
            transform.Rotate(axis, pcRotateStepDegrees, Space.World);
        }
        public void RotateDown()
        {
            Vector3 axis = Camera.main != null ? Camera.main.transform.right : Vector3.right;
            transform.Rotate(axis, -pcRotateStepDegrees, Space.World);
        }
        public void SetHoldRotate(float yawDir, float pitchDir) { holdYawDir = yawDir; holdPitchDir = pitchDir; }
        public void StopHoldRotate() { holdYawDir = 0f; holdPitchDir = 0f; }

        public void ResetObjectPose()
        {
            CaptureStartPose();
            transform.SetLocalPositionAndRotation(startLocalPos, startLocalRot);
        }

        private void SetupInteractionAndGlow()
        {
            if (Camera.main != null && Camera.main.GetComponent<PhysicsRaycaster>() == null)
                Camera.main.gameObject.AddComponent<PhysicsRaycaster>();

            Collider existingCol = GetComponent<Collider>();
            if (existingCol == null) existingCol = GetComponentInChildren<Collider>();
            if (existingCol == null) gameObject.AddComponent<BoxCollider>();

            bool useXRGrabInsteadOfSimple = XRSettings.isDeviceActive && enableInspectionRotation;

            pointerInteractable = GetComponent<WorldPointerInteractable>();
            if (pointerInteractable == null) pointerInteractable = gameObject.AddComponent<WorldPointerInteractable>();
            pointerInteractable.Configure(
                WorldPointerInteractable.AutoColliderKind.BoxProp,
                100f,
                ignoreOverUI: true,
                hitRoot: transform,
                activationGuard: () => isInteractionUnlocked,
                ensureXRInteractable: !useXRGrabInsteadOfSimple);
            pointerInteractable.enabled = isInteractionUnlocked;
            pointerInteractable.Activated -= SelectObject;
            pointerInteractable.Activated += SelectObject;

            if (enableHoverGlow)
            {
                hoverHighlight = GetComponent<CharacterHoverHighlight>();
                if (hoverHighlight == null) hoverHighlight = gameObject.AddComponent<CharacterHoverHighlight>();
                hoverHighlight.Configure(hoverGlowColor, glowOutlineWidth, 1.9f, capsuleOnly: false, allowCapsule: false, filterSmallMeshes: false);
                hoverHighlight.enabled = isInteractionUnlocked;
            }

            AccessibleObject acc = GetComponent<AccessibleObject>();
            if (acc == null) acc = gameObject.AddComponent<AccessibleObject>();
            if (string.IsNullOrEmpty(acc.accessibleName)) acc.accessibleName = objectTitle;
            if (string.IsNullOrEmpty(acc.accessibleRole)) acc.accessibleRole = "Button";
            if (string.IsNullOrEmpty(acc.accessibleFunction)) acc.accessibleFunction = $"Select {objectTitle}";
        }

        private void SetupRotationModeForPlatform()
        {
            if (!enableInspectionRotation)
            {
                if (customPCRotationPanel != null) customPCRotationPanel.SetActive(false);
                if (autoPCRotatePanel != null) autoPCRotatePanel.SetActive(false);
                return;
            }

            if (XRSettings.isDeviceActive)
            {
                rb = GetComponent<Rigidbody>();
                if (rb == null) rb = gameObject.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;

                grabInteractable = GetComponent<XRGrabInteractable>();
                if (grabInteractable == null)
                {
                    grabInteractable = gameObject.AddComponent<XRGrabInteractable>();
                    grabInteractable.movementType = XRBaseInteractable.MovementType.Instantaneous;
                    grabInteractable.useDynamicAttach = true;
                    grabInteractable.throwOnDetach = false;
                }

                grabInteractable.enabled = isInteractionUnlocked;
                grabInteractable.selectEntered.RemoveListener(OnVRGrabbed);
                grabInteractable.selectEntered.AddListener(OnVRGrabbed);
                grabInteractable.selectExited.RemoveListener(OnVRReleased);
                grabInteractable.selectExited.AddListener(OnVRReleased);
                hoverHighlight?.RefreshInteractableBinding();
            }
            else if (grabInteractable != null)
            {
                grabInteractable.enabled = false;
            }

            RefreshPCRotationPanelVisibility();
        }

        private void OnVRGrabbed(SelectEnterEventArgs _) => SelectObject();

        private void OnVRReleased(SelectExitEventArgs _)
        {
            if (returnToStartPoseOnVRRelease) ResetObjectPose();
        }

        private void RefreshCanvasVisibility()
        {
            if (activeLabelCanvas == null) return;
            bool showPCRotate = !XRSettings.isDeviceActive && enableInspectionRotation && isTaskActive && isInteractionUnlocked && isSelected;
            bool showCanvas = isTaskActive && (showFloatingLabel || (showPCRotate && customPCRotationPanel == null));
            activeLabelCanvas.gameObject.SetActive(showCanvas);
            if (labelCardObject != null)
                labelCardObject.SetActive(showFloatingLabel);
        }

        private void RefreshPCRotationPanelVisibility()
        {
            bool showPC = !XRSettings.isDeviceActive && enableInspectionRotation && isTaskActive && isInteractionUnlocked && isSelected;
            if (customPCRotationPanel != null)
            {
                customPCRotationPanel.SetActive(showPC);
                return;
            }

            if (showPC && autoPCRotatePanel == null && autoCreatePCRotationButtonsIfEmpty)
            {
                EnsureAutoWorldCanvas();
                if (activeLabelCanvas != null) BuildAutoPCRotationButtons(activeLabelCanvas.transform);
            }

            if (autoPCRotatePanel != null)
                autoPCRotatePanel.SetActive(showPC);
        }

        private void SetupFloatingLabel()
        {
            if (!showFloatingLabel && !(enableInspectionRotation && autoCreatePCRotationButtonsIfEmpty && customPCRotationPanel == null))
                return;

            EnsureAutoWorldCanvas();

            if (activeLabelText != null && string.IsNullOrEmpty(activeLabelText.text))
                activeLabelText.text = objectTitle;
            if (labelCardObject != null)
                labelCardObject.SetActive(showFloatingLabel);
        }

        private void EnsureAutoWorldCanvas()
        {
            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);
            if (customLabelCanvas != null)
            {
                activeLabelCanvas = customLabelCanvas;
                activeLabelText = customLabelText != null ? customLabelText : customLabelCanvas.GetComponentInChildren<TMP_Text>(true);
                return;
            }

            if (activeLabelCanvas != null) return;

            GameObject cObj = new GameObject($"{name}_FloatingLabelCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            cObj.transform.SetParent(transform.parent, false);
            cObj.transform.position = transform.position + labelOffset;

            activeLabelCanvas = cObj.GetComponent<Canvas>();
            activeLabelCanvas.renderMode = RenderMode.WorldSpace;
            activeLabelCanvas.worldCamera = Camera.main;
            activeLabelCanvas.sortingOrder = 50;

            RectTransform autoLabelRect = cObj.GetComponent<RectTransform>();
            autoLabelRect.sizeDelta = autoLabelSize;
            autoLabelRect.localScale = Vector3.one * autoLabelScale;

            CanvasBillboardToMainCamera bb = cObj.AddComponent<CanvasBillboardToMainCamera>();
            bb.Configure(CanvasBillboardToMainCamera.BillboardMode.ParallelToCamera, uprightYOnly: true, followPosition: false, rotationSmoothing: 14f);

            GameObject card = new GameObject("LabelCard", typeof(RectTransform), typeof(Image));
            card.transform.SetParent(cObj.transform, false);
            RectTransform cr = card.GetComponent<RectTransform>();
            cr.anchorMin = Vector2.zero; cr.anchorMax = Vector2.one;
            cr.offsetMin = Vector2.zero; cr.offsetMax = Vector2.zero;
            Color bg = theme.GetCardBackground();
            Image cardImg = card.GetComponent<Image>();
            cardImg.color = bg;
            cardImg.raycastTarget = false;
            labelCardObject = card;

            GameObject txtGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtGo.transform.SetParent(card.transform, false);
            RectTransform tr = txtGo.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(10f, 6f); tr.offsetMax = new Vector2(-10f, -6f);

            TextMeshProUGUI tmp = txtGo.GetComponent<TextMeshProUGUI>();
            tmp.text = objectTitle;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            theme.ApplyTextStyle(tmp, 22f, theme.headingFontStyle, bg, theme.primaryTextColor, configureAutoSizing: true, autoSizeMin: 12f);
            activeLabelText = tmp;
        }

        private void BuildAutoPCRotationButtons(Transform canvasParent)
        {
            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);
            autoPCRotatePanel = new GameObject("PCRotationButtons", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
            autoPCRotatePanel.transform.SetParent(canvasParent, false);
            Image panelCatcher = autoPCRotatePanel.GetComponent<Image>();
            panelCatcher.color = new Color(0f, 0f, 0f, 0.01f);
            panelCatcher.raycastTarget = true;
            RectTransform rt = autoPCRotatePanel.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(0f, -52f); rt.offsetMax = new Vector2(0f, -6f);

            HorizontalLayoutGroup hlg = autoPCRotatePanel.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f; hlg.childControlWidth = true; hlg.childControlHeight = true; hlg.childForceExpandWidth = true; hlg.childForceExpandHeight = true;

            CustomizerUIFactory.CreateStyledButton(autoPCRotatePanel.transform, "RotLeft", "<", theme.buttonNormalColor, 18f, theme).onClick.AddListener(RotateLeft);
            CustomizerUIFactory.CreateStyledButton(autoPCRotatePanel.transform, "RotRight", ">", theme.buttonNormalColor, 18f, theme).onClick.AddListener(RotateRight);
            CustomizerUIFactory.CreateStyledButton(autoPCRotatePanel.transform, "RotUp", "^", theme.buttonNormalColor, 18f, theme).onClick.AddListener(RotateUp);
            CustomizerUIFactory.CreateStyledButton(autoPCRotatePanel.transform, "RotDown", "v", theme.buttonNormalColor, 18f, theme).onClick.AddListener(RotateDown);
        }

        public void ApplyTheme(UIThemeSettings overrideSettings)
        {
            if (overrideSettings != null) uiTheme = overrideSettings;
            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);
            if (theme == null || activeLabelText == null) return;
            Color bg = theme.GetCardBackground();
            if (activeLabelCanvas != null && activeLabelCanvas.transform.Find("LabelCard")?.GetComponent<Image>() is Image img)
                img.color = bg;
            theme.ApplyTextStyle(activeLabelText, 22f, theme.headingFontStyle, bg, theme.primaryTextColor, configureAutoSizing: true, autoSizeMin: 12f);
        }
    }
}
