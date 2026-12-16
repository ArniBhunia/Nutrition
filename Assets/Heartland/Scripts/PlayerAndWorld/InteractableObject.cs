using Heartland.Accessibility;
using Heartland.Core;
using UnityEngine;
using UnityEngine.Events;

namespace Heartland.World
{
    /// <summary>
    /// General 3D interactable prop delegating mouse, VR/WebXR ray, and ADA input to WorldPointerInteractable.
    /// </summary>
    public class InteractableObject : MonoBehaviour
    {
        [Header("Animator & Audio")]
        [SerializeField] private string animatorTriggerName = "InteractTrigger";
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip interactClip;

        [Header("Interaction & Accessibility")]
        [SerializeField] private float maxClickDistance = 15f;
        [SerializeField] private bool autoSetupColliderAndXR = true;
        [SerializeField] private string accessibilityAnnouncement;

        public UnityEvent onInteract;

        private Animator anim;
        private WorldPointerInteractable pointerInteractable;

        private void Awake()
        {
            anim = GetComponent<Animator>();
            if (audioSource == null) audioSource = GetComponent<AudioSource>();

            if (autoSetupColliderAndXR)
            {
                pointerInteractable = GetComponent<WorldPointerInteractable>()
                    ?? HeartlandComponentTracker.AddComponentTracked<WorldPointerInteractable>(gameObject, nameof(InteractableObject));
                pointerInteractable.Configure(WorldPointerInteractable.AutoColliderKind.BoxProp, maxClickDistance, ignoreOverUI: true, hitRoot: transform);
            }
        }

        private void OnEnable() { if (pointerInteractable != null) pointerInteractable.Activated += Interact; }
        private void OnDisable() { if (pointerInteractable != null) pointerInteractable.Activated -= Interact; }

        public void OnAccessibilityActivate() => Interact();

        public void Interact()
        {
            if (anim != null && !string.IsNullOrEmpty(animatorTriggerName))
                anim.SetTrigger(animatorTriggerName);

            if (audioSource != null && interactClip != null)
                audioSource.PlayOneShot(interactClip);

            if (!string.IsNullOrWhiteSpace(accessibilityAnnouncement))
                AccessibleObject.Speak(accessibilityAnnouncement);

            onInteract?.Invoke();
        }
    }
}
