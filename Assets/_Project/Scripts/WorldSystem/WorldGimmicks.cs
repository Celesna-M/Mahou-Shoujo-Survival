using UnityEngine;

/// <summary>
/// WorldSystem (Pillar 2): Key-Gated Locked Door implementing IInteractable.
/// Unlocks smoothly when the interacting player's PlayerInventory contains a matching KeyItemSO.
/// </summary>
public class LockedDoor : MonoBehaviour, IInteractable
{
    [Header("Lock & Opening Settings")]
    [Tooltip("Key code matched against KeyItemSO.KeyCodeId in PlayerInventory.")]
    [SerializeField] private string requiredKeyId = "KEY_SHIBUYA_GATE";

    [Tooltip("Transform moved when the door unlocks (defaults to this transform).")]
    [SerializeField] private Transform doorLeafTransform;

    [Tooltip("Local position offset applied when opened.")]
    [SerializeField] private Vector3 openLocalOffset = new Vector3(0f, 3.5f, 0f);

    [Tooltip("Door open slide speed (meters/sec).")]
    [Min(0.5f)] [SerializeField] private float openSpeed = 4.0f;

    private bool isUnlocked;
    private Vector3 closedLocalPos;
    private Vector3 targetLocalPos;

    public string RequiredKeyId => requiredKeyId;
    public bool IsUnlocked => isUnlocked;
    public string InteractionPrompt => isUnlocked ? string.Empty : $"[G] Unlock ({requiredKeyId})";

    private void Awake()
    {
        if (doorLeafTransform == null) doorLeafTransform = transform;
        closedLocalPos = doorLeafTransform.localPosition;
        targetLocalPos = closedLocalPos;
    }

    private void Update()
    {
        if (!isUnlocked || doorLeafTransform == null) return;
        if ((doorLeafTransform.localPosition - targetLocalPos).sqrMagnitude > 0.0004f)
        {
            doorLeafTransform.localPosition = Vector3.MoveTowards(doorLeafTransform.localPosition, targetLocalPos, openSpeed * Time.deltaTime);
        }
    }

    public bool CanInteract(GameObject interactor)
    {
        return !isUnlocked && interactor != null;
    }

    public void Interact(GameObject interactor)
    {
        if (isUnlocked || interactor == null) return;

        bool hasKey = string.IsNullOrEmpty(requiredKeyId);
        if (!hasKey && interactor.TryGetComponent<PlayerInventory>(out var inv))
        {
            hasKey = inv.HasKeyCode(requiredKeyId);
        }

        if (!hasKey)
        {
            AudioManager.PlayUI(AudioKeys.UI_Error);
            if (BattleHUD.Instance != null)
            {
                BattleHUD.Instance.SpawnFloatingFeedback("LOCKED", $"Requires {requiredKeyId}", 0, new Color(1f, 0.35f, 0.35f, 1f), transform.position + Vector3.up * 2f);
            }
            return;
        }

        isUnlocked = true;
        targetLocalPos = closedLocalPos + openLocalOffset;
        AudioManager.PlayUI(AudioKeys.UI_Confirm);
        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SpawnFloatingFeedback("UNLOCKED", "Gate Opened", 0, new Color(0.35f, 1f, 0.72f, 1f), transform.position + Vector3.up * 2f);
        }
    }
}

/// <summary>
/// WorldSystem (Pillar 2): Interactive Checkpoint Shrine implementing IInteractable.
/// Restores Player HP & Stamina and triggers progression SaveToPrefs() (strictly blocked while IsSandboxModeActive).
/// </summary>
public class CheckpointShrine : MonoBehaviour, IInteractable
{
    [Header("Checkpoint Settings")]
    [Tooltip("Display label shown when interacting with this checkpoint.")]
    [SerializeField] private string checkpointTitle = "LIMINAL CHECKPOINT";

    [Tooltip("Cooldown (seconds) between repeated shrine activations.")]
    [Min(1f)] [SerializeField] private float reuseCooldown = 4f;

    private float nextAvailableTime;

    public string InteractionPrompt => $"[G] Rest & Save ({checkpointTitle})";

    public bool CanInteract(GameObject interactor)
    {
        return interactor != null && Time.time >= nextAvailableTime;
    }

    public void Interact(GameObject interactor)
    {
        if (interactor == null || Time.time < nextAvailableTime) return;
        nextAvailableTime = Time.time + reuseCooldown;

        if (interactor.TryGetComponent<PlayerHealth>(out var health) && !health.IsDead)
        {
            health.HealPercentage(1.0f);
        }
        if (interactor.TryGetComponent<PlayerStamina>(out var stamina))
        {
            stamina.RestoreFullStamina();
        }

        // SaveToPrefs() is strictly guarded by GameProgressionManager.IsSandboxModeActive
        if (GameProgressionManager.Instance != null)
        {
            GameProgressionManager.Instance.SaveToPrefs();
        }

        AudioManager.PlayUI(AudioKeys.UI_Confirm);
        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SpawnFloatingFeedback("SAVED", checkpointTitle, 0, new Color(0.45f, 0.92f, 1f, 1f), transform.position + Vector3.up * 2f);
        }
    }
}

/// <summary>
/// WorldSystem (Pillar 2): World Item / Liminal Clue Pickup implementing IInteractable.
/// Adds a data-driven ItemSO (BuffPotionSO or KeyItemSO) to PlayerInventory cleanly on interaction.
/// </summary>
public class LiminalCluePickup : MonoBehaviour, IInteractable
{
    [Header("Pickup Payload")]
    [Tooltip("ScriptableObject item granted to PlayerInventory on pickup.")]
    [SerializeField] private ItemSO itemAsset;

    [Tooltip("Stack quantity granted on pickup.")]
    [Min(1)] [SerializeField] private int quantity = 1;

    private bool isCollected;

    public string InteractionPrompt => itemAsset != null ? $"[G] Pick up {itemAsset.DisplayName}" : "[G] Inspect Clue";

    public bool CanInteract(GameObject interactor)
    {
        return !isCollected && itemAsset != null && interactor != null;
    }

    public void Interact(GameObject interactor)
    {
        if (isCollected || itemAsset == null || interactor == null) return;

        PlayerInventory inv = interactor.GetComponent<PlayerInventory>();
        if (inv == null) inv = interactor.AddComponent<PlayerInventory>();

        if (inv.AddItem(itemAsset, quantity))
        {
            isCollected = true;
            AudioManager.PlayUI(AudioKeys.Reward_StarDust);
            if (BattleHUD.Instance != null)
            {
                BattleHUD.Instance.SpawnFloatingFeedback("ITEM", itemAsset.DisplayName, quantity, new Color(1f, 0.85f, 0.35f, 1f), transform.position + Vector3.up * 1.5f);
            }
            gameObject.SetActive(false);
        }
    }
}

/// <summary>
/// WorldSystem (Pillar 2): Timed Hazard Spike/Rift Trap using IDamageable + StatusEffectInfo (Zero-GC).
/// Damages any Player or Enemy (IDamageable) inside its trigger collider and applies Burn or Slow.
/// </summary>
[RequireComponent(typeof(Collider))]
public class SpikeTrap : MonoBehaviour
{
    [Header("Trap Hazard Settings")]
    [Tooltip("Damage dealt per activation pulse via IDamageable.ReceiveDamage.")]
    [Min(1f)] [SerializeField] private float trapDamage = 15f;

    [Tooltip("Optional status effect applied on hit (Slow or Burn).")]
    [SerializeField] private StatusEffectType statusEffect = StatusEffectType.Burn;

    [Tooltip("Status effect duration in seconds.")]
    [Min(0.5f)] [SerializeField] private float statusDuration = 3.0f;

    [Tooltip("Slow speed multiplier (0.55) or Burn DPS (6.0).")]
    [Min(0.2f)] [SerializeField] private float statusMagnitude = 6.0f;

    [Tooltip("Minimum interval (seconds) between repeated trap triggers.")]
    [Min(0.25f)] [SerializeField] private float triggerInterval = 1.25f;

    private float nextTriggerTime;

    private void Awake()
    {
        if (TryGetComponent<Collider>(out var col))
        {
            col.isTrigger = true;
        }
    }

    private void OnTriggerStay(Collider other)
    {
        if (Time.time < nextTriggerTime || other == null) return;

        IDamageable target = other.GetComponent<IDamageable>();
        if (target == null) target = other.GetComponentInParent<IDamageable>();
        if (target == null || target.IsDead) return;

        nextTriggerTime = Time.time + triggerInterval;

        DamageInfo dmg = DamageInfo.Create(
            trapDamage,
            other.transform.position + Vector3.up * 0.5f,
            Vector3.up,
            gameObject,
            AttackKind.EnemyAoE,
            DefenseFlags.Unblockable);

        target.ReceiveDamage(in dmg);

        if (statusEffect == StatusEffectType.Slow)
        {
            StatusEffectInfo slow = StatusEffectInfo.CreateSlow(statusDuration, Mathf.Clamp(statusMagnitude, 0.25f, 0.9f), gameObject);
            target.ApplyStatusEffect(in slow);
        }
        else if (statusEffect == StatusEffectType.Burn)
        {
            StatusEffectInfo burn = StatusEffectInfo.CreateBurn(statusDuration, statusMagnitude, gameObject);
            target.ApplyStatusEffect(in burn);
        }
    }
}
