using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Cross-platform 3D object interaction trigger supporting PC Mouse (both Input Systems),
/// VR/WebXR ray pointers (via XRSimpleInteractable), and Keyboard ADA (Tab + Enter/Spacebar).
/// Fires an optional Animator trigger, AudioClip, and UnityEvent.
/// </summary>
public class InteractableObject : MonoBehaviour
{
    [Header("Animator & Audio")]
    [SerializeField] private string animatorTriggerName = "InteractTrigger";
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip interactClip;

    [Header("Cross-Platform Ray / Accessibility")]
    [SerializeField] private float maxClickDistance = 15f;
    [SerializeField] private bool autoSetupColliderAndXR = true;
    [Tooltip("Optional ADA screen reader phrase spoken when interacted with.")]
    [SerializeField] private string accessibilityAnnouncement;

    public UnityEvent onInteract;

    private Animator anim;
    private Collider targetCollider;
    private XRSimpleInteractable xrInteractable;
#if ENABLE_INPUT_SYSTEM
    private InputAction xrTriggerAction;
#endif

    private void Awake()
    {
        anim = GetComponent<Animator>();
        if (audioSource == null) audioSource = GetComponent<AudioSource>();

        if (autoSetupColliderAndXR)
            SetupXRInteraction();

#if ENABLE_INPUT_SYSTEM
        xrTriggerAction = new InputAction("InteractableObjectTrigger", InputActionType.Button);
        xrTriggerAction.AddBinding("<XRController>/{TriggerButton}");
        xrTriggerAction.AddBinding("<MetaAimHand>/indexPressed");
        xrTriggerAction.performed += OnXRTriggerPerformed;
#endif
    }

    private void OnEnable()
    {
        if (xrInteractable != null)
            xrInteractable.selectEntered.AddListener(OnXRSelectEntered);
#if ENABLE_INPUT_SYSTEM
        xrTriggerAction?.Enable();
#endif
    }

    private void OnDisable()
    {
        if (xrInteractable != null)
            xrInteractable.selectEntered.RemoveListener(OnXRSelectEntered);
#if ENABLE_INPUT_SYSTEM
        xrTriggerAction?.Disable();
#endif
    }

    private void OnDestroy()
    {
#if ENABLE_INPUT_SYSTEM
        if (xrTriggerAction != null)
        {
            xrTriggerAction.performed -= OnXRTriggerPerformed;
            xrTriggerAction.Dispose();
            xrTriggerAction = null;
        }
#endif
    }

    private void SetupXRInteraction()
    {
        targetCollider = GetComponent<Collider>();
        if (targetCollider == null)
            targetCollider = AutoAddedComponentTracker.AddComponentTracked<BoxCollider>(gameObject, nameof(InteractableObject));

        xrInteractable = GetComponent<XRSimpleInteractable>();
        if (xrInteractable == null)
            xrInteractable = AutoAddedComponentTracker.AddComponentTracked<XRSimpleInteractable>(gameObject, nameof(InteractableObject));

        if (!xrInteractable.colliders.Contains(targetCollider))
        {
            xrInteractable.colliders.Add(targetCollider);
            xrInteractable.enabled = false;
            xrInteractable.enabled = true;
        }
    }

    private void Update()
    {
        if (Camera.main == null) return;

#if ENABLE_INPUT_SYSTEM
        if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame) return;
        Vector2 screenPos = Mouse.current.position.ReadValue();
#else
        if (!Input.GetMouseButtonDown(0)) return;
        Vector2 screenPos = Input.mousePosition;
#endif
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            return;

        Ray ray = Camera.main.ScreenPointToRay(screenPos);
        if (Physics.Raycast(ray, out RaycastHit hit, maxClickDistance, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider == targetCollider || hit.collider.transform.IsChildOf(transform))
                Interact();
        }
    }

#if ENABLE_INPUT_SYSTEM
    private void OnXRTriggerPerformed(InputAction.CallbackContext _)
    {
        if (xrInteractable != null && xrInteractable.isHovered)
            Interact();
    }
#endif

    private void OnXRSelectEntered(SelectEnterEventArgs _) => Interact();

    /// <summary>
    /// Invoked by AccessibilityTabManager when the player presses Enter/Spacebar while focused.
    /// </summary>
    public void OnAccessibilityActivate() => Interact();

    /// <summary>
    /// Triggers animation, audio, ADA screen reader announcement, and UnityEvent callbacks.
    /// </summary>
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
