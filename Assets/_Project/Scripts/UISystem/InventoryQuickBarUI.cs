using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// UISystem (Pillar 3): Decoupled Event-Driven Inventory QuickBar UI (Zero-GC Hot Path).
/// - Binds to the active player's PlayerInventory via StagePlayerSpawner.OnPlayerSpawnedAndReady.
/// - Subscribes to PlayerInventory.OnInventoryChanged (never polls or allocates strings in Update).
/// - Supports New Input System hotkeys [1], [2], [3] and UI Button clicks to invoke polymorphic ItemSO.ApplyEffect().
/// </summary>
public class InventoryQuickBarUI : MonoBehaviour
{
    [Header("QuickBar Slot UI (Up to 3 Slots)")]
    [Tooltip("Buttons for QuickBar slots 1, 2, 3.")]
    [SerializeField] private Button[] slotButtons;

    [Tooltip("Icon images for QuickBar slots 1, 2, 3.")]
    [SerializeField] private Image[] slotIcons;

    [Tooltip("Quantity / Name labels for QuickBar slots 1, 2, 3.")]
    [SerializeField] private TextMeshProUGUI[] slotLabels;

    private PlayerInventory boundInventory;

    private void Awake()
    {
        if (slotButtons != null)
        {
            for (int i = 0; i < slotButtons.Length; i++)
            {
                if (slotButtons[i] == null) continue;
                int capturedSlot = i;
                slotButtons[i].onClick.RemoveAllListeners();
                slotButtons[i].onClick.AddListener(() => TryUseSlot(capturedSlot));
            }
        }
    }

    private void OnEnable()
    {
        StagePlayerSpawner.OnPlayerSpawnedAndReady += BindToPlayer;
        if (StagePlayerSpawner.CurrentPlayer != null)
        {
            BindToPlayer(StagePlayerSpawner.CurrentPlayer);
        }
    }

    private void OnDisable()
    {
        StagePlayerSpawner.OnPlayerSpawnedAndReady -= BindToPlayer;
        UnbindInventory();
    }

    public void BindToPlayer(GameObject player)
    {
        UnbindInventory();
        if (player == null) return;

        if (player.TryGetComponent<PlayerInventory>(out var inv))
        {
            boundInventory = inv;
            boundInventory.OnInventoryChanged += RefreshSlotsUI;
            RefreshSlotsUI();
        }
    }

    private void UnbindInventory()
    {
        if (boundInventory != null)
        {
            boundInventory.OnInventoryChanged -= RefreshSlotsUI;
            boundInventory = null;
        }
    }

    private void Update()
    {
        if (boundInventory == null || !CursorFocusService.IsGameplayInputAllowed || Time.timeScale <= 0.01f) return;

        Keyboard kb = Keyboard.current;
        if (kb == null) return;

        if (kb.digit1Key.wasPressedThisFrame) TryUseSlot(0);
        else if (kb.digit2Key.wasPressedThisFrame) TryUseSlot(1);
        else if (kb.digit3Key.wasPressedThisFrame) TryUseSlot(2);
    }

    public void TryUseSlot(int slotIndex)
    {
        if (boundInventory == null) return;
        boundInventory.UseItem(slotIndex);
    }

    private void RefreshSlotsUI()
    {
        int uiSlotCount = slotLabels != null ? slotLabels.Length : (slotButtons != null ? slotButtons.Length : 0);
        var slots = boundInventory != null ? boundInventory.Slots : null;

        for (int i = 0; i < uiSlotCount; i++)
        {
            bool hasEntry = slots != null && i < slots.Count && slots[i].item != null && slots[i].quantity > 0;

            if (slotIcons != null && i < slotIcons.Length && slotIcons[i] != null)
            {
                Sprite icon = hasEntry ? slots[i].item.Icon : null;
                slotIcons[i].sprite = icon;
                slotIcons[i].enabled = icon != null;
            }

            if (slotLabels != null && i < slotLabels.Length && slotLabels[i] != null)
            {
                slotLabels[i].text = hasEntry
                    ? $"[{i + 1}] {slots[i].item.DisplayName} x{slots[i].quantity}"
                    : $"[{i + 1}] —";
            }

            if (slotButtons != null && i < slotButtons.Length && slotButtons[i] != null)
            {
                slotButtons[i].interactable = hasEntry;
            }
        }
    }
}
