using UnityEngine;

/// <summary>
/// DataSystem (Pillar 2): Abstract ScriptableObject base class for all data-driven items
/// (demonstrates OOP Inheritance, Encapsulation, and Polymorphic ApplyEffect dispatch).
/// </summary>
public abstract class ItemSO : ScriptableObject
{
    [Header("Base Item Metadata")]
    [Tooltip("Unique identifier used for Save/Load persistence and key-lock matching.")]
    [SerializeField] private string itemID = "ITEM_00";

    [Tooltip("Display name shown in Inventory QuickBar UI and pickup prompts.")]
    [SerializeField] private string displayName = "Unnamed Item";

    [TextArea(2, 3)]
    [Tooltip("Short item effect or liminal lore description.")]
    [SerializeField] private string description = "";

    [Tooltip("Optional UI sprite icon displayed in Inventory QuickBar UI.")]
    [SerializeField] private Sprite icon;

    [Tooltip("Maximum stack count allowed per inventory slot.")]
    [Min(1)] [SerializeField] private int maxStack = 9;

    public string ItemID => itemID;
    public string DisplayName => displayName;
    public string Description => description;
    public Sprite Icon => icon;
    public int MaxStack => maxStack;
    public virtual bool ConsumeOnUse => true;

    /// <summary>
    /// Polymorphic effect contract executed when the player uses this item from PlayerInventory / InventoryQuickBarUI.
    /// Returns true if the effect applied successfully.
    /// </summary>
    public abstract bool ApplyEffect(GameObject user);
}

/// <summary>
/// DataSystem (Pillar 2): Consumable Buff & Restoration Potion subclass of ItemSO.
/// Restores Player Health/Stamina and optionally grants a temporary speed boost.
/// </summary>
[CreateAssetMenu(fileName = "Item_BuffPotion", menuName = "StellaClash/Items/Buff Potion SO")]
public class BuffPotionSO : ItemSO
{
    [Header("Restoration & Buff Values")]
    [Tooltip("Percentage of Max HP restored on use (0.35 = 35% Max HP).")]
    [Range(0f, 1f)] [SerializeField] private float healHealthPercent = 0.35f;

    [Tooltip("If enabled, immediately refills PlayerStamina to 100%.")]
    [SerializeField] private bool restoreFullStamina = true;

    [Tooltip("Optional temporary movement speed multiplier (>1.0 grants speed boost).")]
    [Range(1f, 1.6f)] [SerializeField] private float speedBoostMultiplier = 1.2f;

    [Tooltip("Duration (seconds) of the temporary speed boost.")]
    [Min(0f)] [SerializeField] private float speedBoostDuration = 6f;

    public override bool ApplyEffect(GameObject user)
    {
        if (user == null) return false;

        bool applied = false;
        if (user.TryGetComponent<PlayerHealth>(out var health) && !health.IsDead)
        {
            if (healHealthPercent > 0f)
            {
                health.HealPercentage(healHealthPercent);
                applied = true;
            }
            if (speedBoostMultiplier > 1.01f && speedBoostDuration > 0.1f)
            {
                health.ApplyTemporarySpeedBuff(speedBoostMultiplier, speedBoostDuration);
                applied = true;
            }
        }

        if (restoreFullStamina && user.TryGetComponent<PlayerStamina>(out var stamina))
        {
            stamina.RestoreFullStamina();
            applied = true;
        }

        if (applied)
        {
            AudioManager.PlayUI(AudioKeys.UI_Confirm);
            if (BattleHUD.Instance != null)
            {
                BattleHUD.Instance.SpawnFloatingFeedback("+", DisplayName, 0, new Color(0.35f, 1f, 0.65f, 1f), user.transform.position + Vector3.up * 2.0f);
            }
        }

        return applied;
    }
}

/// <summary>
/// DataSystem (Pillar 2): Non-consumable Key / Liminal Clue subclass of ItemSO.
/// Unlocks matching LockedDoor world gimmicks or displays its stored Liminal Clue lore text when inspected.
/// </summary>
[CreateAssetMenu(fileName = "Item_KeyItem", menuName = "StellaClash/Items/Key Item SO")]
public class KeyItemSO : ItemSO
{
    [Header("Key / Liminal Clue Settings")]
    [Tooltip("Lock identifier matched against LockedDoor.RequiredKeyId (e.g., KEY_SHIBUYA_GATE).")]
    [SerializeField] private string keyCodeId = "KEY_DEFAULT";

    [TextArea(2, 4)]
    [Tooltip("Optional Liminal Clue message shown when the player inspects/uses this KeyItem.")]
    [SerializeField] private string liminalClueText = "A faint resonance pulses toward the sealed crossing gate.";

    public string KeyCodeId => keyCodeId;
    public string LiminalClueText => liminalClueText;
    public override bool ConsumeOnUse => false;

    public override bool ApplyEffect(GameObject user)
    {
        if (user == null) return false;

        AudioManager.PlayUI(AudioKeys.UI_Confirm);
        if (BattleHUD.Instance != null)
        {
            string msg = string.IsNullOrEmpty(liminalClueText) ? DisplayName : liminalClueText;
            BattleHUD.Instance.SpawnFloatingFeedback("KEY", msg, 0, new Color(0.55f, 0.88f, 1f, 1f), user.transform.position + Vector3.up * 2.1f);
        }
        return true;
    }
}
