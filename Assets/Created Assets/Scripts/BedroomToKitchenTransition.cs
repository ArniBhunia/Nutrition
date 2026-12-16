using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.XR;

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Handles finishing character customization in the Bedroom, fading to black
    /// (on VR/WebXR headsets AND WebGL screens), relocating the character and player
    /// to the Kitchen, and fading back in.
    /// </summary>
    public class BedroomToKitchenTransition : MonoBehaviour
    {
        [Header("Managers")]
        [SerializeField] private SingleCharacterManager characterManager;
        [SerializeField] private CustomizationDataCollector dataCollector;
        [SerializeField] private CharacterDialogueController dialogueController;
        [SerializeField] private CharacterSpinner characterSpinner;
        [SerializeField] private CameraController cameraController;

        [Header("Bedroom -> Kitchen Transforms")]
        [SerializeField] private Transform characterRoot;
        [Tooltip("XR Origin / Player Rig root. If left empty, falls back to Camera.main.transform.")]
        [SerializeField] private Transform playerRig;
        [SerializeField] private Transform bedroomCharacterPoint;
        [SerializeField] private Transform bedroomPlayerPoint;
        [SerializeField] private Transform kitchenCharacterPoint;
        [SerializeField] private Transform kitchenPlayerPoint;

        [Header("Optional Room / UI Toggles")]
        [SerializeField] private GameObject[] disableOnMoveToKitchen;
        [SerializeField] private GameObject[] enableOnMoveToKitchen;

        [Header("Fade Settings")]
        [Tooltip("Optional: assign an existing CanvasGroup. Leave empty to auto-create a VR/WebXR/WebGL head-locked black fader.")]
        [SerializeField] private CanvasGroup fadeCanvasGroup;
        [SerializeField] private Color fadeColor = Color.black;
        [SerializeField] private float fadeOutDuration = 0.6f;
        [SerializeField] private float blackHoldDuration = 0.25f;
        [SerializeField] private float fadeInDuration = 0.6f;

        [Header("Kitchen Arrival")]
        [SerializeField] private bool startDialogueOnKitchenArrival = false;

        [Header("Events")]
        public UnityEvent OnTransitionStarted;
        public UnityEvent OnMovedToKitchenWhileBlack;
        public UnityEvent OnArrivedInKitchen;

        private Canvas autoFadeCanvas;
        private bool isTransitioning;

        private void Awake()
        {
            if (characterManager == null)
                characterManager = FindFirstObjectByType<SingleCharacterManager>();

            if (dataCollector == null)
                dataCollector = FindFirstObjectByType<CustomizationDataCollector>();

            if (dialogueController == null)
                dialogueController = FindFirstObjectByType<CharacterDialogueController>();

            if (characterSpinner == null)
                characterSpinner = FindFirstObjectByType<CharacterSpinner>();

            if (cameraController == null)
                cameraController = FindFirstObjectByType<CameraController>();

            if (characterRoot == null && characterManager != null && characterManager.Character != null)
                characterRoot = characterManager.Character.transform;

            EnsureFadeOverlay();
            SetFadeAlpha(0f);
        }

        /// <summary>
        /// Hook your "Finish / Done" button in the Bedroom Creator UI to this method.
        /// </summary>
        public void CompleteCustomizationAndMoveToKitchen()
        {
            if (isTransitioning) return;
            StartCoroutine(TransitionRoutine(toKitchen: true));
        }

        /// <summary>
        /// Optional: fade back to the Bedroom to re-customize the character.
        /// </summary>
        public void ReturnToBedroom()
        {
            if (isTransitioning) return;
            StartCoroutine(TransitionRoutine(toKitchen: false));
        }

        private IEnumerator TransitionRoutine(bool toKitchen)
        {
            isTransitioning = true;
            OnTransitionStarted?.Invoke();

            EnsureFadeOverlay();

            // 1. Fade to black
            yield return FadeRoutine(0f, 1f, fadeOutDuration);

            // 2. Perform state switch + teleport while screen/HMD is black
            if (toKitchen)
            {
                if (dataCollector != null)
                    dataCollector.SubmitFinalCustomization();

                if (characterManager != null)
                    characterManager.FinishCustomization();

                if (characterSpinner != null)
                {
                    characterSpinner.spinDir = 0f;
                    characterSpinner.enabled = false;
                }

                if (cameraController != null)
                    cameraController.enabled = false;

                MoveCharacterTo(kitchenCharacterPoint);
                MovePlayerTo(kitchenPlayerPoint);
                ToggleRoomObjects(enableKitchen: true);

                OnMovedToKitchenWhileBlack?.Invoke();
            }
            else
            {
                if (dialogueController != null)
                    dialogueController.EndConversation();

                if (characterManager != null)
                    characterManager.EnterCustomizationMode();

                if (characterSpinner != null)
                    characterSpinner.enabled = true;

                if (cameraController != null && !XRSettings.isDeviceActive)
                    cameraController.enabled = true;

                MoveCharacterTo(bedroomCharacterPoint);
                MovePlayerTo(bedroomPlayerPoint);
                ToggleRoomObjects(enableKitchen: false);
            }

            if (blackHoldDuration > 0f)
                yield return new WaitForSeconds(blackHoldDuration);

            // 3. Fade back in
            yield return FadeRoutine(1f, 0f, fadeInDuration);

            isTransitioning = false;

            if (toKitchen)
            {
                OnArrivedInKitchen?.Invoke();
                if (startDialogueOnKitchenArrival && dialogueController != null)
                    dialogueController.StartConversation();
            }
        }

        private void MoveCharacterTo(Transform target)
        {
            if (characterRoot == null || target == null) return;

            if (characterRoot.TryGetComponent(out CharacterController cc))
                cc.enabled = false;

            characterRoot.SetPositionAndRotation(target.position, target.rotation);

            if (cc != null)
                cc.enabled = true;
        }

        private void MovePlayerTo(Transform target)
        {
            if (target == null) return;

            Camera mainCam = Camera.main;
            Transform rig = playerRig != null ? playerRig : (mainCam != null ? mainCam.transform : null);
            if (rig == null) return;

            if (rig.TryGetComponent(out CharacterController cc))
                cc.enabled = false;

            bool isXRRig = XRSettings.isDeviceActive || (mainCam != null && mainCam.transform != rig && rig.childCount > 0);

            if (isXRRig && mainCam != null && mainCam.transform != rig)
            {
                // Rotate rig around the player's current head XZ so HMD faces target.forward
                float yawDelta = Mathf.DeltaAngle(mainCam.transform.eulerAngles.y, target.eulerAngles.y);
                rig.RotateAround(mainCam.transform.position, Vector3.up, yawDelta);

                // Offset rig so the headset ends up centered at target.position (preserving floor height)
                Vector3 headOffset = mainCam.transform.position - rig.position;
                headOffset.y = 0f;
                rig.position = target.position - headOffset + (cc != null ? Vector3.up * 0.05f : Vector3.zero);
            }
            else
            {
                rig.SetPositionAndRotation(target.position + (cc != null ? Vector3.up * 0.05f : Vector3.zero), target.rotation);
            }

            if (cc != null)
                cc.enabled = true;
        }

        private void ToggleRoomObjects(bool enableKitchen)
        {
            if (disableOnMoveToKitchen != null)
            {
                foreach (GameObject go in disableOnMoveToKitchen)
                    if (go != null) go.SetActive(!enableKitchen);
            }

            if (enableOnMoveToKitchen != null)
            {
                foreach (GameObject go in enableOnMoveToKitchen)
                    if (go != null) go.SetActive(enableKitchen);
            }
        }

        private IEnumerator FadeRoutine(float from, float to, float duration)
        {
            if (duration <= 0.001f)
            {
                SetFadeAlpha(to);
                yield break;
            }

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
                SetFadeAlpha(Mathf.Lerp(from, to, t));
                yield return null;
            }
            SetFadeAlpha(to);
        }

        private void SetFadeAlpha(float alpha)
        {
            if (fadeCanvasGroup == null) return;

            fadeCanvasGroup.alpha = alpha;
            fadeCanvasGroup.blocksRaycasts = alpha > 0.05f;

            if (autoFadeCanvas != null)
                autoFadeCanvas.enabled = alpha > 0.001f;
        }

        private void EnsureFadeOverlay()
        {
            if (fadeCanvasGroup != null) return;

            Camera mainCam = Camera.main;
            if (mainCam == null) return;

            // Create a head-locked World-Space Canvas in front of Camera.main so fading works in VR, WebXR, and WebGL.
            GameObject fadeObj = AutoAddedComponentTracker.CreateGameObjectTracked("CrossPlatform_FadeCanvas", nameof(BedroomToKitchenTransition));
            fadeObj.transform.SetParent(mainCam.transform, false);
            fadeObj.transform.localPosition = new Vector3(0f, 0f, Mathf.Max(mainCam.nearClipPlane + 0.08f, 0.25f));
            fadeObj.transform.localRotation = Quaternion.identity;
            fadeObj.transform.localScale = Vector3.one * 0.01f;

            autoFadeCanvas = fadeObj.AddComponent<Canvas>();
            autoFadeCanvas.renderMode = RenderMode.WorldSpace;
            autoFadeCanvas.worldCamera = mainCam;
            autoFadeCanvas.sortingOrder = 999;

            RectTransform canvasRect = fadeObj.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(500f, 500f);

            fadeCanvasGroup = fadeObj.AddComponent<CanvasGroup>();
            fadeCanvasGroup.interactable = false;
            fadeCanvasGroup.blocksRaycasts = false;

            GameObject imgObj = new GameObject("BlackPanel");
            imgObj.transform.SetParent(fadeObj.transform, false);
            Image img = imgObj.AddComponent<Image>();
            img.color = fadeColor;
            img.raycastTarget = false;

            RectTransform imgRect = imgObj.GetComponent<RectTransform>();
            imgRect.anchorMin = Vector2.zero;
            imgRect.anchorMax = Vector2.one;
            imgRect.offsetMin = Vector2.zero;
            imgRect.offsetMax = Vector2.zero;
        }
    }
}
