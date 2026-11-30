using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ProgressionAndEconomySystem (Pillar 2 & 3): Encapsulated ItemSO Inventory with Polymorphic ApplyEffect Dispatch.
/// - Manages ItemSO stacks (BuffPotionSO, KeyItemSO) cleanly without tightly coupling to UI.
/// - Broadcasts OnInventoryChanged for decoupled InventoryQuickBarUI updates.
/// - Supports PlayerPrefs persistence strictly guarded by GameProgressionManager.IsSandboxModeActive.
/// </summary>
public class PlayerInventory : MonoBehaviour
{
    private const string ItemQtyPrefPrefix = "MSS_ItemQty_";

    [Serializable]
    public struct InventorySlot
    {
        public ItemSO item;
        public int quantity;
    }

    [Header("Starting Items (Optional Data-Driven SOs)")]
    [Tooltip("Optional default ItemSO entries populated on Awake if inventory is empty.")]
    [SerializeField] private List<InventorySlot> slots = new List<InventorySlot>(6);

    [Tooltip("Persist item counts via PlayerPrefs (automatically skipped while IsSandboxModeActive is true).")]
    [SerializeField] private bool persistCountsToPlayerPrefs = true;

    public IReadOnlyList<InventorySlot> Slots => slots;
    public event Action OnInventoryChanged;

    private void Awake()
    {
        if (persistCountsToPlayerPrefs)
        {
            LoadPersistedSlotCounts();
        }
    }

    public bool AddItem(ItemSO item, int amount = 1)
    {
        if (item == null || amount <= 0) return false;

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].item == item)
            {
                InventorySlot updated = slots[i];
                updated.quantity = Mathf.Min(item.MaxStack, updated.quantity + amount);
                slots[i] = updated;
                SaveSlotCountIfAllowed(updated.item, updated.quantity);
                OnInventoryChanged?.Invoke();
                return true;
            }
        }

        slots.Add(new InventorySlot
        {
            item = item,
            quantity = Mathf.Min(item.MaxStack, amount)
        });
        SaveSlotCountIfAllowed(item, Mathf.Min(item.MaxStack, amount));
        OnInventoryChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Executes polymorphic ItemSO.ApplyEffect(gameObject) for the given slot index and decrements stack if consumable.
    /// </summary>
    public bool UseItem(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= slots.Count) return false;

        InventorySlot slot = slots[slotIndex];
        if (slot.item == null || slot.quantity <= 0) return false;

        bool applied = slot.item.ApplyEffect(gameObject);
        if (!applied) return false;

        if (slot.item.ConsumeOnUse)
        {
            slot.quantity = Mathf.Max(0, slot.quantity - 1);
            slots[slotIndex] = slot;
            SaveSlotCountIfAllowed(slot.item, slot.quantity);
        }

        OnInventoryChanged?.Invoke();
        return true;
    }

    public bool HasKeyCode(string keyCodeId)
    {
        if (string.IsNullOrEmpty(keyCodeId)) return true;

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].quantity > 0 && slots[i].item is KeyItemSO keyItem &&
                string.Equals(keyItem.KeyCodeId, keyCodeId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private void LoadPersistedSlotCounts()
    {
        for (int i = 0; i < slots.Count; i++)
        {
            InventorySlot slot = slots[i];
            if (slot.item == null || string.IsNullOrEmpty(slot.item.ItemID)) continue;
            string key = ItemQtyPrefPrefix + slot.item.ItemID;
            if (PlayerPrefs.HasKey(key))
            {
                slot.quantity = Mathf.Clamp(PlayerPrefs.GetInt(key, slot.quantity), 0, slot.item.MaxStack);
                slots[i] = slot;
            }
        }
    }

    private void SaveSlotCountIfAllowed(ItemSO item, int qty)
    {
        if (!persistCountsToPlayerPrefs || item == null || string.IsNullOrEmpty(item.ItemID)) return;
        if (GameProgressionManager.IsSandboxModeActive) return;

        PlayerPrefs.SetInt(ItemQtyPrefPrefix + item.ItemID, Mathf.Max(0, qty));
        PlayerPrefs.Save();
    }
}
