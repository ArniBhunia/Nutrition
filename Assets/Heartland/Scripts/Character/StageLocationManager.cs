using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Heartland.Core;
using Heartland.World;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.XR;

namespace Heartland.Character
{
    /// <summary>
    /// General multi-location fade-and-teleport manager supporting 6+ house/world locations.
    /// Replaces the 2-location BedroomToKitchenTransition with named LocationWaypoints,
    /// per-location room object toggles, player movement toggles, and customization/dialogue coordination.
    /// </summary>
    public class StageLocationManager : MonoBehaviour
    {
        [Serializable]
        public class LocationWaypoint
        {
            [Tooltip("Unique ID used by TeleportTo(\"...\") buttons and triggers (e.g. Bedroom, Kitchen, LivingRoom, Garden, Bathroom, Garage).")]
            public string locationId = "Location1";
            public string displayName = "Location 1";
            public Transform characterPoint;
            public Transform playerRigPoint;

            [Header("State On Arrival")]
            [Tooltip("True for the dressing/customization stage; false for talking/gameplay rooms.")]
            public bool isCustomizationStage = false;
            public bool allowPlayerMovement = true;
            public bool startDialogueOnArrival = false;

            [Header("Optional Room Objects")]
            public GameObject[] activateOnArrival;
            public GameObject[] deactivateOnArrival;

            [Header("Events")]
            public UnityEvent OnArrived;
        }

        [Header("Core References")]
        [SerializeField] private CharacterCustomizationSession customizationSession;
        [SerializeField] private CustomizationDataCollector dataCollector;
        [SerializeField] private PlayerLocomotionController playerLocomotion;

        [Header("Targets")]
        [SerializeField] private Transform characterRoot;
        [SerializeField] private Transform playerRig;

        [Header("Configured Locations (6+ Supported)")]
        [SerializeField] private string defaultPostCustomizationLocationId = "Kitchen";
        [SerializeField] private List<LocationWaypoint> locations = new List<LocationWaypoint>
        {
            new LocationWaypoint { locationId = "Bedroom", displayName = "Bedroom (Creator)", isCustomizationStage = true, allowPlayerMovement = false },
            new LocationWaypoint { locationId = "Kitchen", displayName = "Kitchen", isCustomizationStage = false, allowPlayerMovement = true },
            new LocationWaypoint { locationId = "LivingRoom", displayName = "Living Room", isCustomizationStage = false, allowPlayerMovement = true },
            new LocationWaypoint { locationId = "DiningRoom", displayName = "Dining Room", isCustomizationStage = false, allowPlayerMovement = true },
            new LocationWaypoint { locationId = "Bathroom", displayName = "Bathroom", isCustomizationStage = false, allowPlayerMovement = true },
            new LocationWaypoint { locationId = "Garden", displayName = "Backyard / Garden", isCustomizationStage = false, allowPlayerMovement = true }
        };

        [Header("Head-Locked Fade Settings (VR & Desktop)")]
        [SerializeField] private CanvasGroup fadeCanvasGroup;
        [SerializeField] private Color fadeColor = Color.black;
        [SerializeField] private float fadeOutDuration = 0.5f;
        [SerializeField] private float blackHoldDuration = 0.2f;
        [SerializeField] private float fadeInDuration = 0.5f;

        [Header("Events")]
        public UnityEvent<string> OnLocationChanged;

        private Canvas autoFadeCanvas;
        private bool isTransitioning;
        private int currentLocationIndex = -1;

        public string CurrentLocationId =>
            (currentLocationIndex >= 0 && currentLocationIndex < locations.Count) ? locations[currentLocationIndex].locationId : string.Empty;

        public IReadOnlyList<LocationWaypoint> Locations => locations;

        private void Awake()
        {
            if (customizationSession == null) customizationSession = FindFirstObjectByType<CharacterCustomizationSession>();
            if (dataCollector == null) dataCollector = FindFirstObjectByType<CustomizationDataCollector>();
            if (playerLocomotion == null) playerLocomotion = FindFirstObjectByType<PlayerLocomotionController>();

            if (characterRoot == null && customizationSession != null && customizationSession.Character != null)
                characterRoot = customizationSession.Character.transform;

            if (playerRig == null && playerLocomotion != null)
                playerRig = playerLocomotion.transform;

            EnsureFadeOverlay();
            SetFadeAlpha(0f);
        }

        public void CompleteCustomizationAndGoToDefault() =>
            CompleteCustomizationAndGoToDefault(null);

        public void CompleteCustomizationAndGoToDefault(Func<Task> onScreenBlackAsync, Action onFinished = null)
        {
            if (!string.IsNullOrEmpty(defaultPostCustomizationLocationId) && FindLocationIndex(defaultPostCustomizationLocationId) >= 0)
            {
                TeleportTo(defaultPostCustomizationLocationId, onScreenBlackAsync, onFinished);
                return;
            }

            for (int i = 0; i < locations.Count; i++)
            {
                if (locations[i] != null && !locations[i].isCustomizationStage)
                {
                    TeleportToIndex(i, onScreenBlackAsync, onFinished);
                    return;
                }
            }
            onFinished?.Invoke();
        }

        public void ReturnToCustomizationStage()
        {
            for (int i = 0; i < locations.Count; i++)
            {
                if (locations[i] != null && locations[i].isCustomizationStage)
                {
                    TeleportToIndex(i);
                    return;
                }
            }
        }

        public void TeleportTo(string locationId) => TeleportTo(locationId, null, null);

        public void TeleportTo(string locationId, Func<Task> onScreenBlackAsync, Action onFinished = null)
        {
            int idx = FindLocationIndex(locationId);
            if (idx < 0)
            {
                Debug.LogWarning($"[StageLocationManager] Unknown locationId '{locationId}'.", this);
                onFinished?.Invoke();
                return;
            }
            TeleportToIndex(idx, onScreenBlackAsync, onFinished);
        }

        public void TeleportToNextLocation()
        {
            if (locations.Count == 0) return;
            TeleportToIndex((currentLocationIndex + 1) % locations.Count);
        }

        public void TeleportToPreviousLocation()
        {
            if (locations.Count == 0) return;
            int prev = currentLocationIndex <= 0 ? locations.Count - 1 : currentLocationIndex - 1;
            TeleportToIndex(prev);
        }

        public void TeleportToIndex(int index) => TeleportToIndex(index, null, null);

        public void TeleportToIndex(int index, Func<Task> onScreenBlackAsync, Action onFinished = null)
        {
            if (isTransitioning || index < 0 || index >= locations.Count || locations[index] == null)
            {
                onFinished?.Invoke();
                return;
            }
            StartCoroutine(TransitionRoutine(index, onScreenBlackAsync, onFinished));
        }

        /// <summary>
        /// Reusable fade-and-teleport helper for multi-anchor task sequences.
        /// Moves both character and player behind the black fade without altering location waypoint lists.
        /// </summary>
        public void TeleportToAnchors(
            Transform characterAnchor,
            Transform playerAnchor,
            bool allowPlayerMovement,
            Action onScreenBlack = null,
            Action onFadeInComplete = null)
        {
            if (isTransitioning) return;
            StartCoroutine(DirectAnchorTransitionRoutine(characterAnchor, playerAnchor, allowPlayerMovement, onScreenBlack, onFadeInComplete));
        }

        private IEnumerator DirectAnchorTransitionRoutine(
            Transform characterAnchor,
            Transform playerAnchor,
            bool allowPlayerMovement,
            Action onScreenBlack,
            Action onFadeInComplete)
        {
            isTransitioning = true;
            EnsureFadeOverlay();
            yield return FadeRoutine(0f, 1f, fadeOutDuration);

            MoveCharacterTo(characterAnchor);
            MovePlayerTo(playerAnchor);

            if (playerLocomotion != null)
                playerLocomotion.SetPlayerMovementDisabled(!allowPlayerMovement);

            onScreenBlack?.Invoke();

            if (blackHoldDuration > 0f)
                yield return new WaitForSeconds(blackHoldDuration);

            yield return FadeRoutine(1f, 0f, fadeInDuration);
            isTransitioning = false;
            onFadeInComplete?.Invoke();
        }

        private int FindLocationIndex(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return -1;
            for (int i = 0; i < locations.Count; i++)
            {
                if (locations[i] != null && string.Equals(locations[i].locationId, id.Trim(), StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        private IEnumerator TransitionRoutine(int targetIndex, Func<Task> onScreenBlackAsync = null, Action onFinished = null)
        {
            isTransitioning = true;
            LocationWaypoint dest = locations[targetIndex];
            bool leavingCustomization = customizationSession != null && customizationSession.IsCustomizing && !dest.isCustomizationStage;

            EnsureFadeOverlay();
            yield return FadeRoutine(0f, 1f, fadeOutDuration);

            // Execute customization finalization & UI/stage hiding ONLY while screen is fully black.
            if (onScreenBlackAsync != null)
            {
                Task t = onScreenBlackAsync();
                while (t != null && !t.IsCompleted)
                    yield return null;
            }

            if (leavingCustomization)
            {
                dataCollector?.SubmitFinalCustomization();
                customizationSession?.FinishCustomization();
            }
            else if (dest.isCustomizationStage)
            {
                if (characterRoot != null) characterRoot.SendMessage("EndConversation", SendMessageOptions.DontRequireReceiver);
                customizationSession?.EnterCustomizationMode();
            }

            MoveCharacterTo(dest.characterPoint);
            MovePlayerTo(dest.playerRigPoint);
            ApplyWaypointRoomState(dest);

            if (playerLocomotion != null)
            {
                playerLocomotion.SetPlayerMovementDisabled(!dest.allowPlayerMovement);
                if (!dest.isCustomizationStage)
                    playerLocomotion.SetPCCameraMovementDisabled(false);
            }

            currentLocationIndex = targetIndex;

            if (blackHoldDuration > 0f)
                yield return new WaitForSeconds(blackHoldDuration);

            yield return FadeRoutine(1f, 0f, fadeInDuration);
            isTransitioning = false;
            onFinished?.Invoke();

            dest.OnArrived?.Invoke();
            OnLocationChanged?.Invoke(dest.locationId);

            if (!dest.isCustomizationStage && dest.startDialogueOnArrival && characterRoot != null)
                characterRoot.SendMessage("StartConversation", SendMessageOptions.DontRequireReceiver);
        }

        private void ApplyWaypointRoomState(LocationWaypoint dest)
        {
            if (dest.deactivateOnArrival != null)
            {
                foreach (GameObject go in dest.deactivateOnArrival)
                    if (go != null) go.SetActive(false);
            }

            if (dest.activateOnArrival != null)
            {
                foreach (GameObject go in dest.activateOnArrival)
                    if (go != null) go.SetActive(true);
            }
        }

        private void MoveCharacterTo(Transform target)
        {
            if (characterRoot == null || target == null) return;
            if (characterRoot.TryGetComponent(out CharacterController cc)) cc.enabled = false;
            characterRoot.SetPositionAndRotation(target.position, target.rotation);
            if (cc != null) cc.enabled = true;
        }

        private void MovePlayerTo(Transform target)
        {
            if (target == null) return;
            Camera mainCam = Camera.main;
            Transform rig = playerRig != null ? playerRig : (mainCam != null ? mainCam.transform : null);
            if (rig == null) return;

            if (rig.TryGetComponent(out CharacterController cc)) cc.enabled = false;

            bool isXRRig = XRSettings.isDeviceActive || (mainCam != null && mainCam.transform != rig && rig.childCount > 0);
            if (isXRRig && mainCam != null && mainCam.transform != rig)
            {
                float yawDelta = Mathf.DeltaAngle(mainCam.transform.eulerAngles.y, target.eulerAngles.y);
                rig.RotateAround(mainCam.transform.position, Vector3.up, yawDelta);

                Vector3 headOffset = mainCam.transform.position - rig.position;
                headOffset.y = 0f;
                rig.position = target.position - headOffset + (cc != null ? Vector3.up * 0.05f : Vector3.zero);
            }
            else
            {
                rig.SetPositionAndRotation(target.position + (cc != null ? Vector3.up * 0.05f : Vector3.zero), target.rotation);
            }

            if (cc != null) cc.enabled = true;
            playerLocomotion?.SyncLookAnglesFromRig();
        }

        private IEnumerator FadeRoutine(float from, float to, float duration)
        {
            if (duration <= 0.001f) { SetFadeAlpha(to); yield break; }
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                SetFadeAlpha(Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration))));
                yield return null;
            }
            SetFadeAlpha(to);
        }

        private void SetFadeAlpha(float alpha)
        {
            if (fadeCanvasGroup == null) return;
            fadeCanvasGroup.alpha = alpha;
            fadeCanvasGroup.blocksRaycasts = alpha > 0.05f;
            if (autoFadeCanvas != null) autoFadeCanvas.enabled = alpha > 0.001f;
        }

        private void EnsureFadeOverlay()
        {
            if (fadeCanvasGroup != null) return;
            Camera mainCam = Camera.main;
            if (mainCam == null) return;

            GameObject fadeObj = HeartlandComponentTracker.CreateGameObjectTracked("Heartland_FadeCanvas", nameof(StageLocationManager));
            fadeObj.transform.SetParent(mainCam.transform, false);
            fadeObj.transform.localPosition = new Vector3(0f, 0f, Mathf.Max(mainCam.nearClipPlane + 0.08f, 0.25f));
            fadeObj.transform.localRotation = Quaternion.identity;
            fadeObj.transform.localScale = Vector3.one * 0.01f;

            autoFadeCanvas = fadeObj.AddComponent<Canvas>();
            autoFadeCanvas.renderMode = RenderMode.WorldSpace;
            autoFadeCanvas.worldCamera = mainCam;
            autoFadeCanvas.sortingOrder = 999;
            fadeObj.GetComponent<RectTransform>().sizeDelta = new Vector2(500f, 500f);

            fadeCanvasGroup = fadeObj.AddComponent<CanvasGroup>();
            fadeCanvasGroup.interactable = false;
            fadeCanvasGroup.blocksRaycasts = false;

            GameObject imgObj = new GameObject("BlackPanel", typeof(RectTransform), typeof(Image));
            imgObj.transform.SetParent(fadeObj.transform, false);
            Image img = imgObj.GetComponent<Image>();
            img.color = fadeColor;
            img.raycastTarget = false;

            RectTransform imgRect = imgObj.GetComponent<RectTransform>();
            imgRect.anchorMin = Vector2.zero; imgRect.anchorMax = Vector2.one;
            imgRect.offsetMin = Vector2.zero; imgRect.offsetMax = Vector2.zero;
        }
    }
}
