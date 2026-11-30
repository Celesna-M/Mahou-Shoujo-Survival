using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// WorldSystem (Pillar 2): Decoupled World Interaction Interface implemented by LockedDoor,
/// CheckpointShrine, LiminalCluePickup, and any future interactive world gimmick.
/// </summary>
public interface IInteractable
{
    string InteractionPrompt { get; }
    bool CanInteract(GameObject interactor);
    void Interact(GameObject interactor);
}

/// <summary>
/// WorldSystem (Pillar 2): Zero-GC Player Proximity Interactor (Physics.OverlapSphereNonAlloc).
/// Scans nearby IInteractable objects at a throttled cadence and triggers Interact() on [F] / [G] press.
/// </summary>
public class PlayerInteractor : MonoBehaviour
{
    [Header("Interaction Scan Settings")]
    [Tooltip("Radius (meters) around the player checked for nearby IInteractable objects.")]
    [Min(0.5f)] [SerializeField] private float interactRadius = 2.6f;

    [Tooltip("Layer mask scanned for world interactables (defaults to all layers except Player/Enemy/UI when 0).")]
    [SerializeField] private LayerMask interactableLayers;

    [Tooltip("Scan interval in seconds (Zero-GC throttled polling).")]
    [Range(0.05f, 0.35f)] [SerializeField] private float scanInterval = 0.12f;

    private readonly Collider[] overlapBuffer = new Collider[12];
    private IInteractable currentInteractable;
    private float nextScanTime;

    public IInteractable CurrentInteractable => currentInteractable;
    public event Action<IInteractable> OnInteractableFocusChanged;

    private void Awake()
    {
        if (interactableLayers.value == 0)
        {
            interactableLayers = ~LayerMask.GetMask("Player", "Enemy", "UI");
        }
    }

    private void Update()
    {
        if (!CursorFocusService.IsGameplayInputAllowed || Time.timeScale <= 0.01f) return;

        if (Time.time >= nextScanTime)
        {
            nextScanTime = Time.time + scanInterval;
            ScanNearestInteractable();
        }

        Keyboard kb = Keyboard.current;
        if (kb != null && kb.gKey.wasPressedThisFrame && currentInteractable != null)
        {
            if (currentInteractable.CanInteract(gameObject))
            {
                currentInteractable.Interact(gameObject);
                ScanNearestInteractable();
            }
        }
    }

    private void ScanNearestInteractable()
    {
        int count = Physics.OverlapSphereNonAlloc(
            transform.position + Vector3.up * 0.9f,
            interactRadius,
            overlapBuffer,
            interactableLayers,
            QueryTriggerInteraction.Collide);

        IInteractable nearest = null;
        float bestSqr = float.MaxValue;
        Vector3 origin = transform.position;

        for (int i = 0; i < count; i++)
        {
            Collider col = overlapBuffer[i];
            if (col == null) continue;
            if (!col.TryGetComponent<IInteractable>(out var interactable))
            {
                interactable = col.GetComponentInParent<IInteractable>();
            }
            if (interactable == null || !interactable.CanInteract(gameObject)) continue;

            float sqr = (col.transform.position - origin).sqrMagnitude;
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                nearest = interactable;
            }
        }

        if (!ReferenceEquals(nearest, currentInteractable))
        {
            currentInteractable = nearest;
            OnInteractableFocusChanged?.Invoke(currentInteractable);
        }
    }
}
