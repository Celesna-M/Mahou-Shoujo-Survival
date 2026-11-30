using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public enum LostSightBehavior
{
    StandStill,
    Patrol
}

public enum RewardDropType
{
    StarDust,
    ShatteredCore
}

/// <summary>
/// EnemyController
/// - Prevents pushing the player through the floor (forces child bone colliders to isTrigger = true & keeps safe separation distance).
/// - Uses customizable Inspector Lists for Animation Events (Default: Open/Damage = ["hite"], Close = ["end"]).
///   You can freely add or remove event names in the Inspector List!
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
public class EnemyController : MonoBehaviour, IDamageable, IParryableAttacker, IShockwavePushable
{
    [Header("Base Stats")]
    [SerializeField] private float maxHealth = 100f;
    [SerializeField] private float moveSpeed = 3.5f;
    [SerializeField] private float rotationSpeed = 10f;

    [Header("1. Animation Event Name Lists (เพิ่ม/ลดชื่อ Event ได้ตามใจ)")]
    [Tooltip("List of Animation Event names that open the hitbox & deal damage (Default: hite)")]
    [SerializeField] private List<string> openHitboxEventNames = new List<string> { "hite" };
    [Tooltip("List of Animation Event names that close the hitbox (Default: end)")]
    [SerializeField] private List<string> closeHitboxEventNames = new List<string> { "end" };

    [Header("Phase 3: Enemy Dead Settings")]
    [SerializeField] private float destroyDelayOnDeath = 0f;

    [Header("Phase 3: Elite / Boss & Stagger System")]
    [SerializeField] private bool isEliteOrBoss = false;
    [SerializeField] private string enemyDisplayName = "ELITE ENTITY";
    [SerializeField] private float maxStagger = 100f;
    [SerializeField] private float staggerDamageMultiplier = 1.15f;
    [SerializeField] private float stunDuration = 5.0f;

    [Header("Phase 3 & 5: Drops & RNG Rare Drop")]
    [SerializeField] private int starDustReward = 15;
    [Range(0f, 100f)]
    [SerializeField] private float shatteredCoreDropChance = 20f;
    [SerializeField] private int shatteredCoreDropAmount = 1;
    [SerializeField] private GameObject dropItemPrefab;

    [Header("Stage Rank Scaling & Attack Telegraph (Core Loop Balance)")]
    [Tooltip("Automatically scales Max HP, Attack Damage, Stagger, and Star Dust reward by Stage Rank (Rank E -> S)")]
    [SerializeField] private bool enableStageRankScaling = true;
    [SerializeField] private float hpMultiplierPerRank = 0.28f;
    [SerializeField] private float damageMultiplierPerRank = 0.18f;
    [SerializeField] private float rewardMultiplierPerRank = 0.25f;
    [Tooltip("Flashes warning color briefly before swinging so the player can time Dodge I-Frames")]
    [SerializeField] private bool enableAttackTelegraph = true;
    [SerializeField] private float attackTelegraphDuration = 0.8f;
    [SerializeField] private Color attackTelegraphColor = new Color(1.0f, 0.55f, 0.1f, 1.0f);

    [Header("Optional Audio Hooks (ลากเสียงมาใส่ได้ถ้ามี ถ้าเว้นว่างไว้จะไม่ Error)")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip attackWindupSfx;
    [SerializeField] private AudioClip attackHitPlayerSfx;
    [SerializeField] private AudioClip hurtSfx;
    [SerializeField] private AudioClip stunBreakSfx;

            [Header("GDD Combat Feedback: Knockback, Ranged Aim Line & Boss 3 Patterns")]
    [SerializeField] private bool enableKnockbackOnHit = true;
    [SerializeField] private float knockbackDistance = 0.45f;
    [Tooltip("เส้นเล็งเตือนสีแดงล่วงหน้า 1.0 วินาที สำหรับมอนสเตอร์ตีไกล (GDD Section 7.2)")]
    [SerializeField] private float rangedAimTelegraphDuration = 1.0f;
    [SerializeField] private float rangedPreferredDistance = 8.5f;
    [Tooltip("เปิดใช้งาน 3 รูปแบบการโจมตีสำหรับบอสใหญ่ (1.ฟันต่อเนื่อง 2.พุ่งกระแทก 3.ระเบิด AoE วงแดงที่พื้น)")]
    [SerializeField] private bool enableBossThreeAttackPatterns = true;
    [SerializeField] private float bossDashSpeed = 14f;
    [SerializeField] private float bossAoERadius = 4.2f;
    [SerializeField] private float bossAoEWarningDuration = 1.0f;
    private LineRenderer rangedAimLine;
    private static Material sharedAimLineMat;
    private static Material sharedBossWarningRingMat;

    private static Material GetSharedAimLineMaterial()
    {
        if (sharedAimLineMat == null)
        {
            Shader sh = Shader.Find("Sprites/Default");
            if (sh != null) sharedAimLineMat = new Material(sh) { name = "Shared_EnemyAimLine_Mat" };
        }
        return sharedAimLineMat;
    }

    private static Material GetSharedBossWarningRingMaterial()
    {
        if (sharedBossWarningRingMat == null)
        {
            Shader sh = Shader.Find("Sprites/Default");
            if (sh != null)
            {
                sharedBossWarningRingMat = new Material(sh) { name = "Shared_BossAoEWarningRing_Mat" };
                sharedBossWarningRingMat.color = new Color(0.95f, 0.1f, 0.18f, 0.45f);
            }
        }
        return sharedBossWarningRingMat;
    }

    private int bossPatternCycleIndex = 0;

    [Header("GDD Boss Phase 2 (<50% HP) & Ranged Aim Line")]
    [Tooltip("เมื่อบอสเลือดต่ำกว่า 50% จะเพิ่มความเร็วเคลื่อนที่และโจมตีขึ้น 20% ตาม GDD Section 7.2")]
    [SerializeField] private bool enableBossPhase2Enrage = true;
    [SerializeField] private float bossPhase2SpeedMultiplier = 1.2f;
    private bool hasEnteredBossPhase2 = false;

    [Header("Ranged Enemy Settings & VFX (ตั้งค่ามอนสเตอร์ตัวตีไกล + เรียก VFX)")]
    [Tooltip("ติ๊กเปิดเพื่อให้มอนสเตอร์ตัวนี้เป็น 'มอนสเตอร์ตีไกล' (ยิงกระสุนเวท + เรียก VFX ใส่ผู้เล่นในจังหวะ Event 'hite')")]
    [SerializeField] private bool isRangedEnemy = false;
    [Tooltip("จุดปล่อยกระสุนของมอนสเตอร์ (ถ้าเว้นว่างจะยิงออกจากด้านหน้าอกมอนสเตอร์)")]
    [SerializeField] private Transform enemyFirePoint;
    [Tooltip("Prefab กระสุนของมอนสเตอร์ (ถ้าเว้นว่างจะสร้างลูกแก้วเวทสีม่วงแดงพร้อม VFX ให้อัตโนมัติ)")]
    [SerializeField] private MagicProjectile enemyProjectilePrefab;
    [SerializeField] private CombatSkillPattern_SO enemyRangedPattern;
    [Tooltip("VFX ตอนมอนสเตอร์ยิงกระสุนออก (Enemy Muzzle Cast VFX Prefab)")]
    [SerializeField] private GameObject enemyMuzzleVFXPrefab;
    [Tooltip("VFX ตอนกระสุนมอนสเตอร์ระเบิดโดนผู้เล่น (Enemy Impact VFX Prefab)")]
    [SerializeField] private GameObject enemyImpactVFXPrefab;
    [SerializeField] private float enemyProjectileSpeed = 16f;
    [SerializeField] private Color enemyProjectileVfxColor = new Color(1.0f, 0.22f, 0.45f, 1.0f);

    [Header("Detection & Combat Settings")]
    [SerializeField] private bool alwaysChasePlayer = true;
    [SerializeField] private float visionRange = 25f;
    [SerializeField] private float attackRange = 2.0f;
    [Tooltip("Minimum horizontal distance kept from the player so the enemy collider never overlaps or pushes the player through the floor")]
    [SerializeField] private float minBodySeparationDistance = 1.15f;
    [SerializeField] private float attackHitReachBonus = 0.85f;
    [SerializeField] private float activeHitWindowDuration = 0.25f;
    [SerializeField] private float attackCooldown = 1.8f;
    [SerializeField] private float attackDamage = 12f;

    [Header("Taunt Settings")]
    [SerializeField] private bool enableRandomTaunt = false;
    [SerializeField] private float minTauntInterval = 7.0f;
    [SerializeField] private float maxTauntInterval = 12.0f;
    [Range(0f, 100f)]
    [SerializeField] private float tauntChance = 20.0f;
    [SerializeField] private float tauntDuration = 2.0f;

    [Header("Lost Sight Behavior")]
    [SerializeField] private LostSightBehavior lostSightBehavior = LostSightBehavior.StandStill;
    [SerializeField] private Transform[] patrolPoints;

    [Header("Visual & Components")]
    [SerializeField] private Animator animator;
    [SerializeField] private Renderer enemyRenderer;

    [Header("Hitbox Detection")]
    [SerializeField] private Collider[] hitboxes;

    private readonly List<Collider> hitPlayers = new List<Collider>();
    private readonly Collider[] overlapBuffer = new Collider[16];
    private bool isHitboxActive = false;
    private bool hasDealtDamageThisSwing = false;
    private float hitWindowTimer = 0f;

    // Cached Animator & Shader Property Hashes (Zero-GC Hot Paths)
    public static readonly int AnimSpeedHash = Animator.StringToHash("Speed");
    public static readonly int AnimInCombatHash = Animator.StringToHash("InCombat");
    public static readonly int AnimAttackHash = Animator.StringToHash("Attack");
    public static readonly int AnimHurtHash = Animator.StringToHash("Hurt");
    public static readonly int AnimTauntHash = Animator.StringToHash("Taunt");

    private static readonly int BaseColorPropId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorPropId = Shader.PropertyToID("_Color");
    private static readonly WaitForSeconds HurtFlashWait = new WaitForSeconds(0.18f);
    private static readonly Color StunTintColor = new Color(1f, 0.85f, 0.2f, 1f);
    private static readonly RaycastHit[] GroundSnapHits = new RaycastHit[8];
    private static int cachedGroundLayerMask;

    // Pre-allocated FSM States (Zero-GC State Transitions)
    public IdleState IdleStateInstance { get; private set; }
    public ChaseState ChaseStateInstance { get; private set; }
    public OrbitWaitState OrbitWaitStateInstance { get; private set; }
    public AttackState AttackStateInstance { get; private set; }
    public ReturnState ReturnStateInstance { get; private set; }
    public PatrolState PatrolStateInstance { get; private set; }

    // Runtime Fields
    private NavMeshAgent agent;
    private AnimVFXController animVfxController;
    private Collider[] bodyColliders;
    private Transform playerTransform;
    private PlayerHealth playerHealth;
    private CharacterController playerCharacterController;
    private EnemyState currentState;
    private MaterialPropertyBlock propBlock;
    private Coroutine hurtFlashCoroutine;
    private GameObject bossAoEWarningRingObj;
    private bool hasBaseColorProp;
    private bool hasColorProp;
    private Vector3 spawnPosition;
    private float currentHealth;
    private float currentStagger;
    private bool isDead = false;
    private bool isAttacking = false;
    private bool isTaunting = false;
    private bool isHurt = false;
    private bool isStunned = false;
    private float stunTimer = 0f;
    private float parryInterruptTimer = 0f;
    private float nextPlayerSearchTime = 0f;
    private float nextTauntCheckTime = 0f;
    private float smoothedAnimSpeed = 0f;
    private float nextGroundCheckTime = 0f;
    private float activeSlowTimer = 0f;
    private float activeSlowMultiplier = 1f;
    private float activeBurnTimer = 0f;
    private float activeBurnDps = 0f;
    private float burnTickAccumulator = 0f;
    private bool isForcedShowcaseAttackActive = false;
    private Coroutine forcedShowcaseAttackCoroutine;
    private Color defaultColor = Color.white;
    private DefenseFlags activeSwingDefenseFlags = DefenseFlags.StandardMelee;
    private AttackKind activeSwingAttackKind = AttackKind.EnemyMelee;
    private int playerLayerMask = -1;

    public static bool GlobalFreezeAI { get; set; } = false;
    public static float NextAttackStaggerBonusMultiplier { get; set; } = 1.0f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        GlobalFreezeAI = false;
        NextAttackStaggerBonusMultiplier = 1.0f;
        sharedAimLineMat = null;
        sharedBossWarningRingMat = null;
        cachedGroundLayerMask = 0;
    }

    public bool IsParryInterrupted => parryInterruptTimer > 0f;

    public NavMeshAgent Agent => agent;
    public Animator Animator => animator;
    public Transform PlayerTransform => playerTransform;
    public PlayerHealth PlayerHealth => playerHealth;
    public EnemyState CurrentState => currentState;
    public Vector3 SpawnPosition => spawnPosition;
    public float VisionRange => visionRange;
    public float AttackRange => attackRange;
    public float AttackCooldown => attackCooldown;
    public float AttackDamage => attackDamage;
    public float MoveSpeed => moveSpeed;
    public float RotationSpeed => rotationSpeed;
    public bool AlwaysChasePlayer => alwaysChasePlayer;
    public Transform[] PatrolPoints => patrolPoints;
    public LostSightBehavior LostSightBehaviorSetting => lostSightBehavior;

    public bool IsAttacking => isAttacking;
    public bool IsTaunting => isTaunting;
    public bool IsEliteOrBoss => isEliteOrBoss;
    public string EnemyDisplayName => enemyDisplayName;
    public float CurrentStagger => currentStagger;
    public float MaxStagger => maxStagger;
    public bool IsStunned => isStunned;

    public float CurrentHealth => currentHealth;
    public float MaxHealth => maxHealth;
    public bool IsDead => isDead;


    private void Reset()
    {
        EnsureDefaultEventLists();
    }

    private void Awake()
    {
        EnsureDefaultEventLists();

        IdleStateInstance = new IdleState(this);
        ChaseStateInstance = new ChaseState(this);
        OrbitWaitStateInstance = new OrbitWaitState(this);
        AttackStateInstance = new AttackState(this);
        ReturnStateInstance = new ReturnState(this);
        PatrolStateInstance = new PatrolState(this);

        propBlock = new MaterialPropertyBlock();
        agent = GetComponent<NavMeshAgent>();
        if (audioSource == null) audioSource = GetComponent<AudioSource>();
        bodyColliders = GetComponentsInChildren<Collider>(true);

        // Disable redundant CharacterController on NavMeshAgent-driven enemies so physics never fights NavMesh grounding
        if (TryGetComponent<CharacterController>(out var redundantController))
        {
            redundantController.enabled = false;
        }

        if (animator == null)
            animator = GetComponentInChildren<Animator>(true);

        // Guarantee NO Animator in this hierarchy applies Root Motion while NavMeshAgent drives movement
        Animator[] hierarchyAnimators = GetComponentsInChildren<Animator>(true);
        for (int i = 0; i < hierarchyAnimators.Length; i++)
        {
            if (hierarchyAnimators[i] != null)
            {
                hierarchyAnimators[i].applyRootMotion = false;
            }
        }

        if (enemyRenderer == null)
            enemyRenderer = GetComponentInChildren<Renderer>();

        CacheRendererColorProperties();

        string lowerName = gameObject.name.ToLower();
        if (!isEliteOrBoss && (lowerName.Contains("elite") || lowerName.Contains("boss")))
        {
            isEliteOrBoss = true;
        }

        currentHealth = maxHealth;
        currentStagger = isEliteOrBoss ? maxStagger : 0f;
        spawnPosition = transform.position;

        int playerLayer = LayerMask.NameToLayer("Player");
        playerLayerMask = (playerLayer != -1) ? (1 << playerLayer) : ~LayerMask.GetMask("Enemy", "Ignore Raycast", "UI");

        VFXAnchorRig vfxRig = GetComponent<VFXAnchorRig>();
        if (vfxRig == null) vfxRig = gameObject.AddComponent<VFXAnchorRig>();
        vfxRig.RefreshBoneAnchors(animator);
        animVfxController = GetComponent<AnimVFXController>();
        if (animVfxController == null) animVfxController = gameObject.AddComponent<AnimVFXController>();
        animVfxController.RefreshAnchorRig(vfxRig);

        SetupAnimationEventForwarder();
        SetupWeaponHitboxAndPreventSolidBonePush();
        // Removed runtime AnimationClip.events asset mutation (preventing shared clip corruption in Editor)
    }

    private void OnEnable()
    {
        if (!isDead)
        {
            EnemyAttackDirector.EnsureInstance()?.RegisterEnemy(this);
            if (isEliteOrBoss && BattleHUD.Instance != null)
            {
                BattleHUD.Instance.RegisterActiveBoss(this);
            }
        }
    }

    private void OnDisable()
    {
        EnemyAttackDirector.Instance?.UnregisterEnemy(this);
        if (isEliteOrBoss && BattleHUD.Instance != null)
        {
            BattleHUD.Instance.UnregisterActiveBoss(this);
        }
    }

    private void CacheRendererColorProperties()
    {
        hasBaseColorProp = false;
        hasColorProp = false;
        defaultColor = Color.white;

        if (enemyRenderer == null) return;
        Material shared = enemyRenderer.sharedMaterial;
        if (shared == null) return;

        hasBaseColorProp = shared.HasProperty(BaseColorPropId);
        hasColorProp = shared.HasProperty(ColorPropId);

        if (hasBaseColorProp)
            defaultColor = shared.GetColor(BaseColorPropId);
        else if (hasColorProp)
            defaultColor = shared.GetColor(ColorPropId);
    }

    private void ApplyTintColor(Color tint)
    {
        if (enemyRenderer == null || (!hasBaseColorProp && !hasColorProp)) return;
        enemyRenderer.GetPropertyBlock(propBlock);
        if (hasBaseColorProp) propBlock.SetColor(BaseColorPropId, tint);
        if (hasColorProp) propBlock.SetColor(ColorPropId, tint);
        enemyRenderer.SetPropertyBlock(propBlock);
    }

    private void ApplyNavMeshSafeDisplacement(Vector3 delta)
    {
        delta.y = 0f;
        if (delta.sqrMagnitude < 0.00001f) return;

        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
        {
            agent.Move(delta);
            return;
        }

        Vector3 targetPos = transform.position + delta;
        if (NavMesh.SamplePosition(targetPos, out NavMeshHit navHit, 1.25f, NavMesh.AllAreas))
        {
            transform.position = new Vector3(navHit.position.x, transform.position.y, navHit.position.z);
        }
    }

    private void ShowBossAoEWarningRing(Vector3 worldPos, float radius)
    {
        if (bossAoEWarningRingObj == null)
        {
            bossAoEWarningRingObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            bossAoEWarningRingObj.name = "BossAoEWarningRing";
            if (bossAoEWarningRingObj.TryGetComponent<Collider>(out var col)) Destroy(col);
            if (bossAoEWarningRingObj.TryGetComponent<Renderer>(out var rend))
            {
                rend.sharedMaterial = GetSharedBossWarningRingMaterial();
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }
        }

        bossAoEWarningRingObj.transform.position = worldPos;
        bossAoEWarningRingObj.transform.localScale = new Vector3(radius * 2f, 0.02f, radius * 2f);
        bossAoEWarningRingObj.SetActive(true);
    }

    public void HideBossAoEWarningRing()
    {
        if (bossAoEWarningRingObj != null)
        {
            bossAoEWarningRingObj.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        if (bossAoEWarningRingObj != null)
        {
            Destroy(bossAoEWarningRingObj);
            bossAoEWarningRingObj = null;
        }
    }

    private void EnsureDefaultEventLists()
    {
        if (openHitboxEventNames == null || openHitboxEventNames.Count == 0)
        {
            openHitboxEventNames = new List<string> { "hite" };
        }
        if (closeHitboxEventNames == null || closeHitboxEventNames.Count == 0)
        {
            closeHitboxEventNames = new List<string> { "end" };
        }
    }

    private void Start()
    {
        if (agent != null)
        {
            agent.speed = moveSpeed;
            agent.acceleration = 16f;
            agent.stoppingDistance = Mathf.Max(minBodySeparationDistance, attackRange * 0.75f);
            agent.autoBraking = true;
            agent.updatePosition = true;
            agent.updateRotation = true;
        }

        if (GameProgressionManager.Instance != null)
        {
            ApplyStageRankScaling(GameProgressionManager.Instance.SelectedStageIndex);
        }
        EnsureAgentOnNavMesh();
        FindPlayerTarget();
        IgnorePhysicalPushAgainstPlayer();

        if (isEliteOrBoss && BattleHUD.Instance != null)
        {
            BattleHUD.Instance.RegisterActiveBoss(this);
            BattleHUD.Instance.ShowBossBar(enemyDisplayName, currentHealth, maxHealth, currentStagger, maxStagger);
        }

        if (isEliteOrBoss)
        {
            AudioManager.EnterBossMusic();
        }

        nextTauntCheckTime = Time.time + Random.Range(minTauntInterval, maxTauntInterval);
        TransitionTo(CreateInitialState());
    }

    /// <summary>
    /// Prevents any moving collider on the Enemy from physically pushing the Player's CharacterController downward through the floor!
    /// </summary>
    private void IgnorePhysicalPushAgainstPlayer()
    {
        if (playerCharacterController == null && playerTransform != null)
        {
            playerCharacterController = playerTransform.GetComponent<CharacterController>();
        }

        if (playerCharacterController == null || bodyColliders == null) return;

        foreach (var col in bodyColliders)
        {
            // Keep trigger hitboxes able to detect hits, but prevent solid colliders on child bones from physically ramming the player downward
            if (col != null && col.gameObject != gameObject && !col.isTrigger)
            {
                Physics.IgnoreCollision(playerCharacterController, col, true);
            }
        }
    }

    
    public bool EnableAttackTelegraph => enableAttackTelegraph;
    public float AttackTelegraphDuration => attackTelegraphDuration;

    public void PlayOptionalSfx(AudioClip clip, float volumeScale = 0.85f, string fallbackLibraryKey = null)
    {
        if (clip != null)
        {
            if (audioSource != null)
            {
                float sfxGain = GameProgressionManager.Instance != null ? GameProgressionManager.Instance.SfxVolume : 1f;
                audioSource.PlayOneShot(clip, volumeScale * sfxGain);
            }
            else
            {
                AudioManager.PlayClip(clip, transform.position, volumeScale);
            }
            return;
        }

        if (!string.IsNullOrEmpty(fallbackLibraryKey))
        {
            AudioManager.PlaySFX(fallbackLibraryKey, transform.position, volumeScale);
        }
    }

    public void ApplyStageRankScaling(int stageIndex)
    {
        if (!enableStageRankScaling || stageIndex <= 0) return;

        float hpScale = 1f + (stageIndex * Mathf.Max(0f, hpMultiplierPerRank));
        float atkScale = 1f + (stageIndex * Mathf.Max(0f, damageMultiplierPerRank));
        float rewardScale = 1f + (stageIndex * Mathf.Max(0f, rewardMultiplierPerRank));

        maxHealth = Mathf.Round(maxHealth * hpScale);
        currentHealth = maxHealth;
        attackDamage = Mathf.Round(attackDamage * atkScale);
        starDustReward = Mathf.RoundToInt(starDustReward * rewardScale);

        if (isEliteOrBoss)
        {
            maxStagger = Mathf.Round(maxStagger * (1f + stageIndex * 0.20f));
            currentStagger = maxStagger;
            if (BattleHUD.Instance != null)
            {
                BattleHUD.Instance.ShowBossBar(enemyDisplayName, currentHealth, maxHealth, currentStagger, maxStagger);
            }

            AudioManager.EnterBossMusic();
        }
    }

    public void FlashTelegraphColor(bool active)
    {
        if (isDead || isStunned) return;
        ApplyTintColor(active ? attackTelegraphColor : defaultColor);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>
    /// ShowcaseSandbox clip-director hook: forces an immediate Gold Parryable or Crimson Unblockable swing
    /// on demand (even while GlobalFreezeAI Training Dummy mode is active) for Parry / Dodge / Shockwave capture.
    /// </summary>
    public void TriggerForcedShowcaseAttack(bool unblockableCrimson)
    {
        if (isDead || !ShowcaseSandboxController.IsSandboxModeActive) return;

        if (forcedShowcaseAttackCoroutine != null)
        {
            StopCoroutine(forcedShowcaseAttackCoroutine);
            forcedShowcaseAttackCoroutine = null;
        }

        // Recover cleanly from stun/parry lock so the next clip cue fires reliably
        isStunned = false;
        stunTimer = 0f;
        parryInterruptTimer = 0f;
        isHurt = false;
        isTaunting = false;

        forcedShowcaseAttackCoroutine = StartCoroutine(ForcedShowcaseAttackRoutine(unblockableCrimson));
    }

    private System.Collections.IEnumerator ForcedShowcaseAttackRoutine(bool unblockableCrimson)
    {
        isForcedShowcaseAttackActive = true;
        isAttacking = true;
        StopMovement();

        if (playerTransform == null) FindPlayerTarget();

        // Position within clean melee reach in front of player if currently too far away
        if (playerTransform != null)
        {
            float dist = GetHorizontalDistanceToPlayer();
            if (dist > attackRange + 0.35f)
            {
                Vector3 fwd = playerTransform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
                fwd.Normalize();
                Vector3 desired = playerTransform.position + fwd * Mathf.Clamp(attackRange * 0.92f, 1.45f, 2.15f);
                if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh &&
                    NavMesh.SamplePosition(desired, out NavMeshHit hit, 3.0f, NavMesh.AllAreas))
                {
                    agent.Warp(hit.position);
                }
                else
                {
                    transform.position = new Vector3(desired.x, transform.position.y, desired.z);
                }
            }

            Vector3 look = playerTransform.position - transform.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.001f)
            {
                transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
            }
        }

        activeSwingDefenseFlags = unblockableCrimson ? DefenseFlags.Unblockable : DefenseFlags.StandardMelee;
        activeSwingAttackKind = unblockableCrimson ? AttackKind.EnemyAoE : AttackKind.EnemyMelee;

        Color telegraphTint = unblockableCrimson
            ? new Color(1.0f, 0.08f, 0.16f, 1.0f)
            : new Color(1.0f, 0.85f, 0.14f, 1.0f);

        ApplyTintColor(telegraphTint);

        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SpawnFloatingFeedback(
                unblockableCrimson ? "!!" : "*",
                unblockableCrimson ? "CRIMSON UNBLOCKABLE!" : "GOLD PARRYABLE!",
                0,
                telegraphTint,
                transform.position + Vector3.up * 2.1f);
        }

        float telegraphDuration = unblockableCrimson ? 0.65f : 0.55f;
        float t = 0f;
        while (t < telegraphDuration && !isDead && !isStunned && !IsParryInterrupted)
        {
            t += Time.deltaTime;
            if (playerTransform != null) RotateTowards(playerTransform.position);
            yield return null;
        }

        ApplyTintColor(defaultColor);

        if (!isDead && !isStunned && !IsParryInterrupted)
        {
            if (animator != null)
            {
                animator.ResetTrigger(AnimHurtHash);
                animator.SetTrigger(AnimAttackHash);
            }

            // Deterministic hit-window backup so clips work reliably even if clip timing varies
            float swingLead = 0.14f;
            float s = 0f;
            while (s < swingLead && !isDead && !isStunned && !IsParryInterrupted && !isHitboxActive)
            {
                s += Time.deltaTime;
                yield return null;
            }

            if (!isDead && !isStunned && !IsParryInterrupted && !isHitboxActive && !hasDealtDamageThisSwing)
            {
                ExecuteOpenHitbox(0);
            }

            float windowWait = 0.35f;
            float w = 0f;
            while (w < windowWait && !isDead && !isStunned && !IsParryInterrupted)
            {
                w += Time.deltaTime;
                yield return null;
            }
        }

        ExecuteCloseHitbox();
        ApplyTintColor(defaultColor);
        activeSwingDefenseFlags = DefenseFlags.StandardMelee;
        activeSwingAttackKind = AttackKind.EnemyMelee;
        isAttacking = false;
        isForcedShowcaseAttackActive = false;
        forcedShowcaseAttackCoroutine = null;
    }
#endif


    public bool IsRangedEnemy => isRangedEnemy;
    public float RangedAimTelegraphDuration => rangedAimTelegraphDuration;
    public float RangedPreferredDistance => rangedPreferredDistance;
    public bool EnableBossThreeAttackPatterns => isEliteOrBoss && enableBossThreeAttackPatterns;

    public void ConfigureAsRangedMinion(float range = 10.5f)
    {
        isRangedEnemy = true;
        attackRange = Mathf.Max(attackRange, range);
        rangedPreferredDistance = Mathf.Max(5.5f, range * 0.78f);
        if (agent != null && agent.isActiveAndEnabled)
        {
            agent.stoppingDistance = rangedPreferredDistance;
        }
    }

    public void SetRangedAimLineVisible(bool visible)
    {
        if (!visible)
        {
            if (rangedAimLine != null) rangedAimLine.enabled = false;
            return;
        }

        if (rangedAimLine == null)
        {
            rangedAimLine = gameObject.GetComponent<LineRenderer>();
            if (rangedAimLine == null)
                rangedAimLine = gameObject.AddComponent<LineRenderer>();

            rangedAimLine.positionCount = 2;
            rangedAimLine.startWidth = 0.08f;
            rangedAimLine.endWidth = 0.04f;
            rangedAimLine.sharedMaterial = GetSharedAimLineMaterial();
            rangedAimLine.startColor = new Color(1f, 0.15f, 0.25f, 0.9f);
            rangedAimLine.endColor = new Color(1f, 0.15f, 0.25f, 0.25f);
        }

        Vector3 startPos = (enemyFirePoint != null) ? enemyFirePoint.position : transform.position + Vector3.up * 1.15f;
        Vector3 endPos = (playerTransform != null)
            ? playerTransform.position + Vector3.up * 1.0f
            : startPos + transform.forward * attackRange;

        rangedAimLine.enabled = true;
        rangedAimLine.SetPosition(0, startPos);
        rangedAimLine.SetPosition(1, endPos);
    }

    public IEnumerator ExecuteNextBossSpecialPatternRoutine()
    {
        int pattern = bossPatternCycleIndex % 3;
        bossPatternCycleIndex++;

        if (pattern == 1)
        {
            // Pattern 2: Long-Range Dash Slam (Gold Telegraph -> Parryable & Blockable!)
            activeSwingDefenseFlags = DefenseFlags.StandardMelee;
            activeSwingAttackKind = AttackKind.EnemyDash;
            FlashTelegraphColor(true);
            float tWarn = 0f;
            while (tWarn < 0.45f && !isDead && !isStunned && !IsParryInterrupted)
            {
                tWarn += Time.deltaTime;
                yield return null;
            }
            FlashTelegraphColor(false);
            if (isDead || isStunned || IsParryInterrupted) yield break;

            float dashTime = 0.42f;
            float elapsed = 0f;
            Vector3 dashDir = (playerTransform != null) ? (playerTransform.position - transform.position) : transform.forward;
            dashDir.y = 0f;
            dashDir = dashDir.sqrMagnitude > 0.01f ? dashDir.normalized : transform.forward;
            transform.rotation = Quaternion.LookRotation(dashDir);

            ExecuteOpenHitbox(0);
            // Keep hitbox alive for the full dash duration instead of expiring early at 0.25s
            hitWindowTimer = Mathf.Max(hitWindowTimer, dashTime);
            while (elapsed < dashTime && !isDead && !isStunned && !IsParryInterrupted)
            {
                elapsed += Time.deltaTime;
                Vector3 step = dashDir * (bossDashSpeed * Time.deltaTime);
                Vector3 nextPos = transform.position + step;
                if (playerTransform == null || Vector3.Distance(nextPos, playerTransform.position) > minBodySeparationDistance)
                {
                    ApplyNavMeshSafeDisplacement(step);
                }
                yield return null;
            }
            ExecuteCloseHitbox();
        }
        else if (pattern == 2)
        {
            // Pattern 3: Ground Red Ring Warning + Radial AoE Explosion (CRIMSON UNBLOCKABLE -> Dodge Only!)
            activeSwingDefenseFlags = DefenseFlags.Unblockable;
            activeSwingAttackKind = AttackKind.EnemyAoE;
            Vector3 ringPos = VFXAnchorRig.ResolvePosition(transform, VFXSpawnAnchor.GroundFeet);
            ShowBossAoEWarningRing(ringPos, bossAoERadius);

            ApplyTintColor(new Color(1.0f, 0.12f, 0.18f, 1.0f));
            float warnTime = Mathf.Max(0.5f, bossAoEWarningDuration / (hasEnteredBossPhase2 ? bossPhase2SpeedMultiplier : 1f));
            float tWarn = 0f;
            while (tWarn < warnTime && !isDead && !isStunned && !IsParryInterrupted)
            {
                tWarn += Time.deltaTime;
                yield return null;
            }
            FlashTelegraphColor(false);
            HideBossAoEWarningRing();

            if (!isDead && !isStunned && !IsParryInterrupted)
            {
                UniversalVFXManager.SpawnOnOwner(VFXEventType.GroundShockwave, transform, VFXSpawnAnchor.GroundFeet, null, new Color(1f, 0.15f, 0.25f, 1f), 1.6f);
                if (playerTransform != null && playerHealth != null && !playerHealth.IsDead && GetHorizontalDistanceToPlayer() <= bossAoERadius)
                {
                    hasDealtDamageThisSwing = false;
                    DealDamageToPlayerOnce(playerHealth, playerTransform.position + Vector3.up * 1.0f);
                }
            }
            activeSwingDefenseFlags = DefenseFlags.StandardMelee;
            activeSwingAttackKind = AttackKind.EnemyMelee;
        }
        else
        {
            // Pattern 1: Standard Combo Telegraph (Gold -> Parryable & Blockable)
            activeSwingDefenseFlags = DefenseFlags.StandardMelee;
            activeSwingAttackKind = AttackKind.EnemyMelee;
            if (enableAttackTelegraph && attackTelegraphDuration > 0.02f)
            {
                FlashTelegraphColor(true);
                float tWarn = 0f;
                while (tWarn < attackTelegraphDuration && !isDead && !isStunned && !IsParryInterrupted)
                {
                    tWarn += Time.deltaTime;
                    yield return null;
                }
                FlashTelegraphColor(false);
            }
            if (!isDead && !isStunned && !IsParryInterrupted && animator != null)
            {
                animator.ResetTrigger(AnimHurtHash);
                animator.SetTrigger(AnimAttackHash);
            }
            float postDur = Mathf.Max(0.75f, attackCooldown * 0.80f);
            float tPost = 0f;
            while (tPost < postDur && !isDead && !isStunned && !IsParryInterrupted)
            {
                tPost += Time.deltaTime;
                yield return null;
            }
        }
    }

    public void ConfigureAsEliteOrBoss(bool eliteStatus, string customName = "")
    {
        isEliteOrBoss = eliteStatus;
        if (!string.IsNullOrEmpty(customName))
            enemyDisplayName = customName;

        if (isEliteOrBoss)
        {
            if (maxStagger <= 0f) maxStagger = 100f;
            currentStagger = maxStagger;
            if (shatteredCoreDropChance < 50f) shatteredCoreDropChance = 60f;

            if (BattleHUD.Instance != null)
            {
                BattleHUD.Instance.RegisterActiveBoss(this);
                BattleHUD.Instance.ShowBossBar(enemyDisplayName, currentHealth, maxHealth, currentStagger, maxStagger);
            }

            AudioManager.EnterBossMusic();
        }
    }

    private static int GetGroundLayerMask()
    {
        if (cachedGroundLayerMask != 0) return cachedGroundLayerMask;
        int excluded = LayerMask.GetMask("Player", "Enemy", "Ignore Raycast", "UI");
        cachedGroundLayerMask = ~excluded;
        return cachedGroundLayerMask;
    }

    private bool TrySampleFloorColliderY(Vector3 worldPos, out float groundY)
    {
        groundY = worldPos.y;
        Vector3 rayOrigin = new Vector3(worldPos.x, worldPos.y + 3.0f, worldPos.z);
        int hits = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, GroundSnapHits, 14.0f, GetGroundLayerMask(), QueryTriggerInteraction.Ignore);

        float closestDist = float.MaxValue;
        bool found = false;
        for (int i = 0; i < hits; i++)
        {
            RaycastHit h = GroundSnapHits[i];
            if (h.collider == null) continue;
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (h.collider.CompareTag("Player") || h.collider.CompareTag("Enemy")) continue;

            if (h.distance < closestDist)
            {
                closestDist = h.distance;
                groundY = h.point.y;
                found = true;
            }
        }
        return found;
    }

    /// <summary>
    /// Snaps this enemy cleanly onto the nearest NavMesh position via NavMesh.SamplePosition + agent.Warp
    /// and aligns NavMeshAgent.baseOffset to the actual floor collider height so enemies never float or spawn off-mesh.
    /// </summary>
    public bool SnapToNavMeshImmediate(float sampleRadius = 12.0f)
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (agent == null) return false;

        bool hasFloorHit = TrySampleFloorColliderY(transform.position, out float floorY);
        Vector3 queryPos = hasFloorHit
            ? new Vector3(transform.position.x, floorY, transform.position.z)
            : transform.position;

        if (NavMesh.SamplePosition(queryPos, out NavMeshHit hit, Mathf.Max(2.0f, sampleRadius), NavMesh.AllAreas))
        {
            // Align NavMeshAgent.baseOffset to the actual floor collider height so enemies never float above Shibuya roads
            if (hasFloorHit)
            {
                float heightDelta = floorY - hit.position.y;
                agent.baseOffset = Mathf.Clamp(heightDelta, -1.5f, 1.5f);
            }
            else
            {
                agent.baseOffset = 0f;
            }

            if (!agent.isOnNavMesh || (transform.position - hit.position).sqrMagnitude > 0.01f)
            {
                agent.Warp(hit.position);
            }

            spawnPosition = transform.position;
            return agent.isOnNavMesh;
        }

        if (hasFloorHit)
        {
            // Fallback when a stage has no baked NavMesh yet: seat feet cleanly onto floor collider
            transform.position = new Vector3(transform.position.x, floorY, transform.position.z);
        }

        spawnPosition = transform.position;
        return false;
    }

    private void EnsureAgentOnNavMesh()
    {
        SnapToNavMeshImmediate(12.0f);
    }

    private void RefreshGroundBaseOffsetIfNeeded()
    {
        if (Time.time < nextGroundCheckTime) return;
        nextGroundCheckTime = Time.time + 0.35f;

        if (agent != null && agent.isActiveAndEnabled && !agent.isOnNavMesh)
        {
            SnapToNavMeshImmediate(12.0f);
        }

        if (!TrySampleFloorColliderY(transform.position, out float floorY)) return;

        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
        {
            float navY = agent.nextPosition.y - agent.baseOffset;
            float desiredOffset = Mathf.Clamp(floorY - navY, -1.5f, 1.5f);
            if (Mathf.Abs(agent.baseOffset - desiredOffset) > 0.03f)
            {
                agent.baseOffset = Mathf.Lerp(agent.baseOffset, desiredOffset, 0.5f);
            }
        }
        else
        {
            Vector3 pos = transform.position;
            if (Mathf.Abs(pos.y - floorY) > 0.03f)
            {
                pos.y = floorY;
                transform.position = pos;
            }
        }
    }

    private void Update()
    {
        if (isDead) return;
        if (Time.timeScale <= 0.01f) return;

        if (animator != null && animator.applyRootMotion)
            animator.applyRootMotion = false;

        if ((GlobalFreezeAI && !isForcedShowcaseAttackActive) || !CursorFocusService.IsGameplayInputAllowed || (VNManager.Instance != null && VNManager.Instance.IsPlayingVN))
        {
            StopMovement();
            if (animator != null) animator.SetFloat(AnimSpeedHash, 0f);
            return;
        }

        if (isStunned)
        {
            StopMovement();
            if (animator != null) animator.SetFloat(AnimSpeedHash, 0f);

            stunTimer -= Time.deltaTime;
            if (stunTimer <= 0f)
            {
                RecoverFromStun();
            }
            return;
        }

        if (parryInterruptTimer > 0f)
        {
            StopMovement();
            if (animator != null) animator.SetFloat(AnimSpeedHash, 0f);
            parryInterruptTimer -= Time.deltaTime;
            if (parryInterruptTimer <= 0f)
            {
                ApplyTintColor(defaultColor);
                TransitionTo(ChaseStateInstance);
            }
            return;
        }

        if (playerTransform == null)
        {
            if (Time.time >= nextPlayerSearchTime)
            {
                nextPlayerSearchTime = Time.time + 0.5f;
                FindPlayerTarget();
                IgnorePhysicalPushAgainstPlayer();
            }
            if (playerTransform == null)
            {
                if (animator != null) animator.SetFloat(AnimSpeedHash, 0f);
                return;
            }
        }

        if (playerHealth != null && playerHealth.IsDead)
        {
            ExecuteCloseHitbox();
            HideBossAoEWarningRing();
            StopMovement();
            SetInCombat(false);
            if (animator != null) animator.SetFloat(AnimSpeedHash, 0f);
            return;
        }

        if (isHitboxActive)
        {
            ScanActiveHitboxesAndAttackArc();

            hitWindowTimer -= Time.deltaTime;
            if (hitWindowTimer <= 0f)
            {
                ExecuteCloseHitbox();
            }
        }

        RefreshGroundBaseOffsetIfNeeded();
        TickStatusEffects(Time.deltaTime);
        UpdateAnimatorSpeed();
        HandleRandomTaunt();

        if (!isTaunting && !isHurt)
        {
            currentState?.Tick();
        }
    }

    private void UpdateAnimatorSpeed()
    {
        if (animator == null) return;

        float targetSpeed = 0f;

        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
        {
            if (!agent.isStopped)
            {
                Vector3 vel = agent.velocity;
                vel.y = 0f;
                float horizSpeed = vel.magnitude;

                // Clean deadzone prevents micro-velocity jitter from flipping Idle <-> Walk every frame
                if (horizSpeed >= 0.15f)
                {
                    targetSpeed = horizSpeed;
                }
            }
        }

        // Smooth exponential damping eliminates walk-animation stuttering across repaths & state changes
        float dampT = 1f - Mathf.Exp(-10f * Time.deltaTime);
        smoothedAnimSpeed = Mathf.Lerp(smoothedAnimSpeed, targetSpeed, dampT);
        if (smoothedAnimSpeed < 0.05f && targetSpeed <= 0.01f)
        {
            smoothedAnimSpeed = 0f;
        }

        animator.SetFloat(AnimSpeedHash, smoothedAnimSpeed);
    }

    /// <summary>
    /// Zero-race direct player binding invoked by StagePlayerSpawner on stage entry / retry.
    /// </summary>
    public void BindPlayerTarget(GameObject playerObj)
    {
        if (playerObj == null) return;

        playerTransform = playerObj.transform;
        playerCharacterController = playerObj.GetComponent<CharacterController>();
        playerHealth = playerObj.GetComponent<PlayerHealth>();
        if (playerHealth == null) playerHealth = playerObj.GetComponentInChildren<PlayerHealth>();
        if (playerHealth == null) playerHealth = playerObj.GetComponentInParent<PlayerHealth>();
        IgnorePhysicalPushAgainstPlayer();
    }

    private void FindPlayerTarget()
    {
        GameObject playerObj = StagePlayerSpawner.CurrentPlayer != null
            ? StagePlayerSpawner.CurrentPlayer
            : GameObject.FindGameObjectWithTag("Player");

        if (playerObj == null)
        {
            var pm = FindAnyObjectByType<PlayerMovement>();
            if (pm != null) playerObj = pm.gameObject;
        }

        if (playerObj == null)
        {
            var ph = FindAnyObjectByType<PlayerHealth>();
            if (ph != null) playerObj = ph.gameObject;
        }

        if (playerObj != null)
        {
            BindPlayerTarget(playerObj);
        }
    }

    public void TransitionTo(EnemyState nextState)
    {
        if (nextState == null || isDead) return;
        if (currentState == nextState) return;

        currentState?.Exit();
        currentState = nextState;

        bool inCombat = (currentState is ChaseState || currentState is OrbitWaitState || currentState is AttackState);
        SetInCombat(inCombat);

        currentState.Enter();
    }

    public void RestoreCombatStoppingDistance()
    {
        if (agent == null || !agent.isActiveAndEnabled) return;
        agent.stoppingDistance = isRangedEnemy
            ? rangedPreferredDistance
            : Mathf.Max(minBodySeparationDistance, attackRange * 0.72f);
        agent.autoBraking = true;
        agent.speed = EffectiveMoveSpeed;
    }

    public void ConfigureOrbitMovementMode(bool orbiting)
    {
        if (agent == null || !agent.isActiveAndEnabled) return;
        if (orbiting)
        {
            agent.stoppingDistance = 0.35f;
            agent.autoBraking = false;
            agent.speed = EffectiveMoveSpeed * 0.85f;
        }
        else
        {
            RestoreCombatStoppingDistance();
        }
    }

    public void MoveToOrbitPoint(Vector3 destination)
    {
        if (isDead || isStunned) return;

        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
        {
            if (NavMesh.SamplePosition(destination, out NavMeshHit navHit, 2.5f, NavMesh.AllAreas))
            {
                agent.isStopped = false;
                agent.SetDestination(navHit.position);
            }
        }
        else
        {
            MoveTo(destination);
        }
    }

    public void SetInCombat(bool inCombat)
    {
        if (animator != null)
        {
            animator.SetBool(AnimInCombatHash, inCombat);
        }
    }

    private EnemyState CreateInitialState()
    {
        if (alwaysChasePlayer)
        {
            return ChaseStateInstance;
        }

        if (lostSightBehavior == LostSightBehavior.Patrol && patrolPoints != null && patrolPoints.Length > 0)
        {
            return PatrolStateInstance;
        }

        return IdleStateInstance;
    }

    public EnemyState CreateLostSightState()
    {
        if (alwaysChasePlayer)
        {
            return ChaseStateInstance;
        }

        if (lostSightBehavior == LostSightBehavior.Patrol && patrolPoints != null && patrolPoints.Length > 0)
        {
            return PatrolStateInstance;
        }
        return ReturnStateInstance;
    }

    public void MoveTo(Vector3 destination)
    {
        if (isDead || isStunned) return;

        // Never walk closer than minBodySeparationDistance to the player so enemy colliders never push the player through the floor
        if (playerTransform != null && GetHorizontalDistanceToPlayer() <= minBodySeparationDistance)
        {
            StopMovement();
            RotateTowards(playerTransform.position);
            return;
        }

        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
        {
            agent.isStopped = false;
            agent.SetDestination(destination);
        }
        else
        {
            Vector3 targetFlat = new Vector3(destination.x, transform.position.y, destination.z);
            Vector3 dir = targetFlat - transform.position;
            if (dir.sqrMagnitude > 0.02f)
            {
                transform.position = Vector3.MoveTowards(transform.position, targetFlat, moveSpeed * Time.deltaTime);
                RotateTowards(destination);
                if (animator != null) animator.SetFloat(AnimSpeedHash, moveSpeed);
            }
        }
    }

    public void StopMovement()
    {
        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.velocity = Vector3.zero;
        }
    }

    public bool HasReachedDestination(float tolerance = 0.3f)
    {
        if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh)
            return false;

        if (!agent.pathPending && agent.hasPath)
        {
            return agent.remainingDistance <= agent.stoppingDistance + tolerance;
        }

        return false;
    }

    public float GetHorizontalDistanceToPlayer()
    {
        if (playerTransform == null) return Mathf.Infinity;
        Vector2 enemyXZ = new Vector2(transform.position.x, transform.position.z);
        Vector2 playerXZ = new Vector2(playerTransform.position.x, playerTransform.position.z);
        return Vector2.Distance(enemyXZ, playerXZ);
    }

    public bool IsPlayerInVision()
    {
        if (alwaysChasePlayer) return true;
        if (playerTransform == null) return false;
        return GetHorizontalDistanceToPlayer() <= visionRange;
    }

    public bool IsPlayerInVisionWithHysteresis()
    {
        if (alwaysChasePlayer) return true;
        if (playerTransform == null) return false;
        return GetHorizontalDistanceToPlayer() <= (visionRange * 1.18f);
    }

    public bool IsPlayerInAttackRange()
    {
        if (playerTransform == null) return false;
        return GetHorizontalDistanceToPlayer() <= attackRange;
    }

    public void RotateTowards(Vector3 targetPosition)
    {
        if (isStunned) return;

        Vector3 direction = (targetPosition - transform.position);
        direction.y = 0f;

        if (direction.sqrMagnitude > 0.001f)
        {
            Quaternion targetRotation = Quaternion.LookRotation(direction);
            float t = 1f - Mathf.Exp(-rotationSpeed * Time.deltaTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, t);
        }
    }

    private void HandleRandomTaunt()
    {
        if (!enableRandomTaunt || isDead || isAttacking || isHurt || isTaunting || isStunned) return;

        if (Time.time >= nextTauntCheckTime)
        {
            nextTauntCheckTime = Time.time + Random.Range(minTauntInterval, maxTauntInterval);

            bool isStandingStill = (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh && agent.velocity.sqrMagnitude < 0.05f)
                                   || currentState is IdleState;

            if (isStandingStill && Random.Range(0f, 100f) <= tauntChance)
            {
                StartCoroutine(TauntRoutine());
            }
        }
    }

    private IEnumerator TauntRoutine()
    {
        isTaunting = true;
        StopMovement();

        if (animator != null)
        {
            animator.SetTrigger(AnimTauntHash);
        }

        yield return new WaitForSeconds(tauntDuration);
        isTaunting = false;
    }

    /// <summary>
    /// Forces all child bone/weapon colliders to be Triggers (isTrigger = true) so swinging arms/weapons
    /// NEVER physically push the Player's CharacterController downward through the floor!
    /// </summary>
    private void SetupWeaponHitboxAndPreventSolidBonePush()
    {
        foreach (var col in GetComponentsInChildren<Collider>(true))
        {
            if (col != null && col.gameObject != gameObject)
            {
                if (col is MeshCollider meshCol && !meshCol.convex)
                {
                    meshCol.convex = true;
                }
                col.isTrigger = true;
            }
        }

        if (hitboxes == null || hitboxes.Length == 0)
        {
            var found = new List<Collider>();
            foreach (var col in GetComponentsInChildren<Collider>(true))
            {
                if (col != null && col.gameObject != gameObject)
                {
                    if (!found.Contains(col)) found.Add(col);
                }
            }
            if (found.Count > 0) hitboxes = found.ToArray();
        }

        if (hitboxes != null)
        {
            for (int i = 0; i < hitboxes.Length; i++)
            {
                if (hitboxes[i] != null && hitboxes[i].gameObject != gameObject)
                {
                    if (hitboxes[i] is MeshCollider mc && !mc.convex)
                        mc.convex = true;

                    hitboxes[i].isTrigger = true;
                    hitboxes[i].enabled = false;

                    var forwarder = hitboxes[i].GetComponent<HitboxTriggerForwarder>();
                    if (forwarder == null)
                        forwarder = hitboxes[i].gameObject.AddComponent<HitboxTriggerForwarder>();
                    forwarder.Initialize(this);
                }
            }
        }
    }

    private void SetupAnimationEventForwarder()
    {
        Animator[] allAnimators = GetComponentsInChildren<Animator>(true);
        foreach (var anim in allAnimators)
        {
            if (anim != null && anim.gameObject != gameObject)
            {
                var forwarder = anim.GetComponent<EnemyAnimationEvents>();
                if (forwarder == null)
                {
                    forwarder = anim.gameObject.AddComponent<EnemyAnimationEvents>();
                }
                forwarder.Initialize(this);
            }
        }
    }

    // =========================================================================
    // LIST-DRIVEN ANIMATION EVENT SYSTEM (DEFAULT: hite / end)
    // =========================================================================

    public bool IsOpenEventName(string eventName)
    {
        if (string.IsNullOrEmpty(eventName) || openHitboxEventNames == null) return false;
        for (int i = 0; i < openHitboxEventNames.Count; i++)
        {
            if (!string.IsNullOrEmpty(openHitboxEventNames[i]) &&
                string.Equals(openHitboxEventNames[i].Trim(), eventName.Trim(), System.StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    public bool IsCloseEventName(string eventName)
    {
        if (string.IsNullOrEmpty(eventName) || closeHitboxEventNames == null) return false;
        for (int i = 0; i < closeHitboxEventNames.Count; i++)
        {
            if (!string.IsNullOrEmpty(closeHitboxEventNames[i]) &&
                string.Equals(closeHitboxEventNames[i].Trim(), eventName.Trim(), System.StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    public void OnCustomEnemyAnimEvent(string eventName)
    {
        if (IsOpenEventName(eventName))
        {
            ExecuteOpenHitbox(0);
        }
        else if (IsCloseEventName(eventName))
        {
            ExecuteCloseHitbox();
        }
    }

    /// <summary>
    /// Default Enemy Open Hitbox & Deal Damage Event ("hite")
    /// Only executes if "hite" is present in openHitboxEventNames List!
    /// </summary>
    public void hite(int hitIndex = 0)
    {
        if (!IsOpenEventName("hite")) return;
        ExecuteOpenHitbox(hitIndex);
    }

    /// <summary>
    /// Default Enemy Close Hitbox Event ("end")
    /// Only executes if "end" is present in closeHitboxEventNames List!
    /// </summary>
    public void end()
    {
        if (!IsCloseEventName("end")) return;
        ExecuteCloseHitbox();
    }

    // Root-Animator VFX Animation Event Forwarders (for enemies whose Animator sits on the same GameObject as EnemyController)
    public void PlayVFX(string key) => animVfxController?.PlayByKey(key);
    public void PlayVFXPrefab(UnityEngine.Object prefabObj)
    {
        if (prefabObj is GameObject prefabGo)
            animVfxController?.PlayDirectPrefab(prefabGo);
    }
    public void PlayVFXEvent(AnimationEvent evt) => animVfxController?.PlayFromAnimationEvent(evt);
    public void StopVFX(string key) => animVfxController?.StopByKey(key);
    public void StopAllVFX() => animVfxController?.CancelInterruptibleVFX();
    public void PlaySFX(string key) => AudioManager.PlaySFX(key, transform.position);
    public void PlayFootstep() => AudioManager.PlaySFX(AudioKeys.Combat_Footstep, transform.position);

    
    /// <summary>
    /// สำหรับมอนสเตอร์สายตีไกล (isRangedEnemy = true): ยิงกระสุนเวทพร้อมเรียก Muzzle VFX และ Impact VFX ใส่ผู้เล่น
    /// </summary>
    public void FireEnemyRangedProjectileWithVFX()
    {
        if (isDead || isStunned) return;

        if (playerTransform == null) FindPlayerTarget();

        Vector3 spawnPos = (enemyFirePoint != null)
            ? enemyFirePoint.position
            : VFXAnchorRig.ResolvePosition(transform, VFXSpawnAnchor.Muzzle);

        Vector3 aimDir = (playerTransform != null)
            ? ((playerTransform.position + Vector3.up * 1.0f) - spawnPos).normalized
            : transform.forward;
        if (aimDir.sqrMagnitude < 0.001f) aimDir = transform.forward;

        Quaternion shotRot = Quaternion.LookRotation(aimDir);

        if (enemyRangedPattern != null && enemyRangedPattern.IsAllowedFor(CharacterCombatArchetype.RangedCaster, true))
        {
            UniversalVFXManager.ExecuteSkillPattern(enemyRangedPattern, spawnPos, shotRot, gameObject, playerTransform, attackDamage, true, 0);
            return;
        }

        // Pooled Zero-Leak Spawner via UniversalVFXManager (fixes GPU Material leak from rend.material.color)
        UniversalVFXManager.SpawnProjectile(
            spawnPos,
            shotRot,
            gameObject,
            playerTransform,
            attackDamage,
            0f,
            0f,
            enemyProjectileSpeed,
            65f,
            enemyProjectilePrefab,
            enemyMuzzleVFXPrefab,
            enemyImpactVFXPrefab,
            null,
            enemyProjectileVfxColor,
            false,
            true);
    }

    public void ExecuteOpenHitbox(int hitIndex = 0)
    {
        if (isDead || isStunned) return;

        if (isRangedEnemy)
        {
            hasDealtDamageThisSwing = true;
            PlayOptionalSfx(attackWindupSfx, 0.9f, AudioKeys.Combat_EnemyAttack);
            FireEnemyRangedProjectileWithVFX();
            return;
        }

        PlayOptionalSfx(attackWindupSfx, 0.75f, AudioKeys.Combat_EnemyAttack);

        hitPlayers.Clear();
        hasDealtDamageThisSwing = false;
        isHitboxActive = true;
        hitWindowTimer = Mathf.Max(0.15f, activeHitWindowDuration);

        EnableHitboxByIndex(hitIndex);
        ScanActiveHitboxesAndAttackArc();
    }

    public void ExecuteCloseHitbox()
    {
        DisableAllHitboxes();
        isHitboxActive = false;
        hitWindowTimer = 0f;
    }

    private void EnableHitboxByIndex(int index)
    {
        if (hitboxes == null || hitboxes.Length == 0) return;

        if (index <= 0 || index > hitboxes.Length)
        {
            for (int i = 0; i < hitboxes.Length; i++)
            {
                if (hitboxes[i] != null && hitboxes[i].gameObject != gameObject)
                {
                    hitboxes[i].isTrigger = true;
                    hitboxes[i].enabled = true;
                }
            }
            return;
        }

        for (int i = 0; i < hitboxes.Length; i++)
        {
            if (hitboxes[i] != null && hitboxes[i].gameObject != gameObject)
            {
                hitboxes[i].isTrigger = true;
                hitboxes[i].enabled = (i == index - 1);
            }
        }
    }

    private void DisableAllHitboxes()
    {
        if (hitboxes == null) return;
        for (int i = 0; i < hitboxes.Length; i++)
        {
            if (hitboxes[i] != null && hitboxes[i].gameObject != gameObject)
                hitboxes[i].enabled = false;
        }
    }

    private void ScanActiveHitboxesAndAttackArc()
    {
        if (!isHitboxActive || hasDealtDamageThisSwing || isDead || isStunned) return;

        if (hitboxes != null && hitboxes.Length > 0)
        {
            for (int i = 0; i < hitboxes.Length; i++)
            {
                Collider hb = hitboxes[i];
                if (hb != null && hb.enabled && hb.gameObject != gameObject)
                {
                    float radius = Mathf.Max(hb.bounds.extents.x, hb.bounds.extents.y, hb.bounds.extents.z, 0.45f);
                    int count = Physics.OverlapSphereNonAlloc(hb.bounds.center, radius, overlapBuffer, playerLayerMask);
                    for (int c = 0; c < count; c++)
                    {
                        if (TryApplyDamageToCollider(overlapBuffer[c]))
                            return;
                    }
                }
            }
        }

        if (playerTransform == null || playerHealth == null)
        {
            FindPlayerTarget();
        }

        if (playerTransform != null && playerHealth != null && !playerHealth.IsDead)
        {
            float horizDist = GetHorizontalDistanceToPlayer();
            if (horizDist <= attackRange + attackHitReachBonus)
            {
                Vector3 flatToPlayer = playerTransform.position - transform.position;
                flatToPlayer.y = 0f;
                float angle = flatToPlayer.sqrMagnitude > 0.001f
                    ? Vector3.Angle(transform.forward, flatToPlayer.normalized)
                    : 0f;

                if (angle <= 120f)
                {
                    DealDamageToPlayerOnce(playerHealth, playerTransform.position + Vector3.up * 1.0f);
                }
            }
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        ProcessHit(other);
    }

    public void ProcessHit(Collider other)
    {
        if (!isHitboxActive || hasDealtDamageThisSwing || isStunned || isDead || other == null) return;
        TryApplyDamageToCollider(other);
    }

    private bool TryApplyDamageToCollider(Collider other)
    {
        if (other == null || other.transform.root == transform.root) return false;

        PlayerHealth hp = other.GetComponentInParent<PlayerHealth>();
        if (hp == null) hp = other.GetComponent<PlayerHealth>();
        if (hp == null && other.CompareTag("Player")) hp = playerHealth;

        if (hp != null && !hp.IsDead)
        {
            Vector3 hitPt = (other is BoxCollider || other is SphereCollider || other is CapsuleCollider ||
                             (other is MeshCollider mc && mc.convex))
                ? other.ClosestPoint(transform.position)
                : other.bounds.ClosestPoint(transform.position);
            DealDamageToPlayerOnce(hp, hitPt);
            return true;
        }

        return false;
    }

    private void DealDamageToPlayerOnce(PlayerHealth targetPlayerHealth, Vector3 hitPoint)
    {
        if (hasDealtDamageThisSwing || targetPlayerHealth == null || targetPlayerHealth.IsDead) return;

        hasDealtDamageThisSwing = true;
        DamageInfo incoming = DamageInfo.CreateBasic(
            attackDamage,
            hitPoint,
            gameObject,
            1.0f,
            activeSwingAttackKind,
            activeSwingDefenseFlags);
        DamageResult res = targetPlayerHealth.ReceiveDamage(in incoming);
        if (res.outcome == DamageOutcome.Hit || res.outcome == DamageOutcome.Killed)
        {
            PlayOptionalSfx(attackHitPlayerSfx, 0.9f);
        }
    }

    /// <summary>
    /// Called synchronously by PlayerDefenseController when the player lands a Perfect Parry on this enemy.
    /// Interrupts normal mobs into vulnerable ParryStagger and deals heavy Stagger damage to Boss Asuka!
    /// </summary>
    public void OnAttackParried(Transform defender, float parryStaggerBurst, float recoilDistance)
    {
        if (isDead) return;

        ExecuteCloseHitbox();
        HideBossAoEWarningRing();
        SetRangedAimLineVisible(false);
        EnemyAttackDirector.Instance?.ReleaseAttackToken(this);

        if (defender != null && recoilDistance > 0.05f)
        {
            Vector3 pushDir = transform.position - defender.position;
            pushDir.y = 0f;
            if (pushDir.sqrMagnitude > 0.001f)
            {
                ApplyNavMeshSafeDisplacement(pushDir.normalized * (isEliteOrBoss ? recoilDistance * 0.45f : recoilDistance));
            }
        }

        if (isEliteOrBoss)
        {
            if (!isStunned && parryStaggerBurst > 0f)
            {
                currentStagger = Mathf.Max(0f, currentStagger - parryStaggerBurst);
                if (BattleHUD.Instance != null)
                {
                    BattleHUD.Instance.ShowBossBar(enemyDisplayName, Mathf.Max(0f, currentHealth), maxHealth, currentStagger, maxStagger);
                }

                if (currentStagger <= 0f)
                {
                    TriggerStun();
                    return;
                }
            }

            // Interrupt current Boss combo/dash swing briefly so player gets a clean Riposte window
            currentState?.Exit();
            parryInterruptTimer = 0.65f;
            ApplyTintColor(StunTintColor);
            if (animator != null) animator.SetTrigger(AnimHurtHash);
        }
        else
        {
            currentState?.Exit();
            parryInterruptTimer = 1.35f;
            ApplyTintColor(StunTintColor);
            if (animator != null) animator.SetTrigger(AnimHurtHash);
        }
    }

    /// <summary>
    /// Called by PlayerDefenseController's 360-degree Anti-Gank Shockwave Pulse.
    /// Pushes surrounding mobs safely on NavMesh and interrupts their windups; deals Stagger to Bosses.
    /// </summary>
    public void OnShockwaveHit(Vector3 epicentre, float pushDistance, float interruptStaggerDuration, float bossStaggerDamage)
    {
        if (isDead) return;

        if (isEliteOrBoss)
        {
            if (!isStunned && bossStaggerDamage > 0f)
            {
                currentStagger = Mathf.Max(0f, currentStagger - bossStaggerDamage);
                if (BattleHUD.Instance != null)
                {
                    BattleHUD.Instance.ShowBossBar(enemyDisplayName, Mathf.Max(0f, currentHealth), maxHealth, currentStagger, maxStagger);
                }
                if (currentStagger <= 0f)
                {
                    TriggerStun();
                }
            }
            return;
        }

        ExecuteCloseHitbox();
        EnemyAttackDirector.Instance?.ReleaseAttackToken(this);
        currentState?.Exit();

        Vector3 pushDir = transform.position - epicentre;
        pushDir.y = 0f;
        if (pushDir.sqrMagnitude < 0.001f) pushDir = -transform.forward;
        ApplyNavMeshSafeDisplacement(pushDir.normalized * pushDistance);

        parryInterruptTimer = Mathf.Max(parryInterruptTimer, interruptStaggerDuration);
        ApplyTintColor(StunTintColor);
        if (animator != null) animator.SetTrigger(AnimHurtHash);
    }

    public bool IsSlowed => activeSlowTimer > 0f;
    public bool IsBurning => activeBurnTimer > 0f;
    public float EffectiveMoveSpeed => (hasEnteredBossPhase2 ? moveSpeed * bossPhase2SpeedMultiplier : moveSpeed) * (activeSlowTimer > 0f ? activeSlowMultiplier : 1f);

    /// <summary>
    /// Polymorphic OOP hook for EnemyController subclasses (BossEnemyController / MinionEnemyController)
    /// to modulate incoming damage based on armor, poise, or active status effects.
    /// </summary>
    protected virtual float ComputeIncomingDamageMultiplier(in DamageInfo info) => 1.0f;

    /// <summary>
    /// Polymorphic OOP hook invoked when a Slow or Burn status effect is applied via IDamageable.
    /// </summary>
    protected virtual void OnStatusEffectApplied(in StatusEffectInfo effect) { }

    /// <summary>
    /// Polymorphic OOP hook invoked when an Elite/Boss enters Phase 2 Enrage (&lt;50% HP).
    /// </summary>
    protected virtual void OnEnterEnragedPhase() { }

    public void ApplyStatusEffect(in StatusEffectInfo effect)
    {
        if (isDead || effect.type == StatusEffectType.None || effect.duration <= 0f) return;

        if (effect.type == StatusEffectType.Slow)
        {
            float resist = isEliteOrBoss ? 0.5f : 1.0f;
            float slowedFactor = Mathf.Lerp(1f, Mathf.Clamp(effect.magnitude, 0.25f, 0.95f), resist);
            activeSlowMultiplier = Mathf.Min(activeSlowMultiplier, slowedFactor);
            activeSlowTimer = Mathf.Max(activeSlowTimer, effect.duration * resist);
            if (agent != null && agent.isActiveAndEnabled)
            {
                agent.speed = EffectiveMoveSpeed;
            }
        }
        else if (effect.type == StatusEffectType.Burn)
        {
            activeBurnDps = Mathf.Max(activeBurnDps, Mathf.Max(1f, effect.magnitude));
            activeBurnTimer = Mathf.Max(activeBurnTimer, effect.duration);
        }

        OnStatusEffectApplied(in effect);
    }

    private void TickStatusEffects(float dt)
    {
        if (activeSlowTimer > 0f)
        {
            activeSlowTimer -= dt;
            if (activeSlowTimer <= 0f)
            {
                activeSlowTimer = 0f;
                activeSlowMultiplier = 1f;
                if (agent != null && agent.isActiveAndEnabled)
                {
                    agent.speed = EffectiveMoveSpeed;
                }
            }
        }

        if (activeBurnTimer > 0f && !isDead)
        {
            activeBurnTimer -= dt;
            burnTickAccumulator += dt;
            if (burnTickAccumulator >= 0.5f)
            {
                burnTickAccumulator -= 0.5f;
                float tickDmg = Mathf.Max(1f, activeBurnDps * 0.5f);
                TakeDamage(tickDmg, transform.position + Vector3.up * 1.1f, 0.15f);
            }
            if (activeBurnTimer <= 0f)
            {
                activeBurnTimer = 0f;
                activeBurnDps = 0f;
                burnTickAccumulator = 0f;
            }
        }
    }

    public DamageResult ReceiveDamage(in DamageInfo info)
    {
        if (isDead || info.damage <= 0f)
            return DamageResult.Ignored;

        bool wasStunned = isStunned;
        float finalDmg = info.damage * Mathf.Max(0.1f, ComputeIncomingDamageMultiplier(in info));
        TakeDamage(finalDmg, info.hitPoint, info.staggerMultiplier);

        if (!isDead && !isEliteOrBoss && info.knockbackForce > 0.05f && info.attackDirection.sqrMagnitude > 0.001f)
        {
            ApplyNavMeshSafeDisplacement(info.attackDirection.normalized * info.knockbackForce);
        }

        return new DamageResult
        {
            outcome = isDead ? DamageOutcome.Killed : DamageOutcome.Hit,
            finalHealthDamage = finalDmg,
            triggeredStaggerBreak = !wasStunned && isStunned
        };
    }

    public void SetAttackingState(bool attacking)
    {
        isAttacking = attacking;
        if (!attacking)
        {
            ExecuteCloseHitbox();
        }
    }

    // =========================================================================
    // PHASE 3: DAMAGE, STAGGER (ELITE/BOSS), STUN & EXECUTION
    // =========================================================================

    public void TakeDamage(float amount, Vector3 hitPoint)
    {
        float legacyStaggerBonus = NextAttackStaggerBonusMultiplier;
        NextAttackStaggerBonusMultiplier = 1.0f;
        TakeDamage(amount, hitPoint, legacyStaggerBonus);
    }

    public void TakeDamage(float amount, Vector3 hitPoint, float staggerBonusMultiplier)
    {
        if (isDead || amount <= 0f) return;

        currentHealth -= amount;

        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SpawnFloatingDamageNumber(amount, transform.position + Vector3.up * 1.7f, amount >= 40f);
        }

        if (enableKnockbackOnHit && !isEliteOrBoss && playerTransform != null && currentHealth > 0f)
        {
            Vector3 pushDir = (transform.position - playerTransform.position);
            pushDir.y = 0f;
            if (pushDir.sqrMagnitude > 0.001f)
            {
                ApplyNavMeshSafeDisplacement(pushDir.normalized * knockbackDistance);
            }
        }

        if (isEliteOrBoss && enableBossPhase2Enrage && !hasEnteredBossPhase2 && currentHealth > 0f && currentHealth <= maxHealth * 0.5f)
        {
            EnterBossPhase2Enrage();
        }

        if (currentHealth <= 0f)
        {
            if (isEliteOrBoss && BattleHUD.Instance != null)
            {
                BattleHUD.Instance.ShowBossBar(enemyDisplayName, 0f, maxHealth, currentStagger, maxStagger);
            }
            Die();
            return;
        }

        if (isEliteOrBoss)
        {
            if (!isStunned)
            {
                float staggerReduction = amount * staggerDamageMultiplier * Mathf.Max(1.0f, staggerBonusMultiplier);
                currentStagger = Mathf.Max(0f, currentStagger - staggerReduction);

                if (currentStagger <= 0f)
                {
                    TriggerStun();
                }
            }

            if (BattleHUD.Instance != null)
            {
                BattleHUD.Instance.ShowBossBar(enemyDisplayName, Mathf.Max(0f, currentHealth), maxHealth, currentStagger, maxStagger);
            }
        }

        if (isStunned)
        {
            return;
        }

        isTaunting = false;

        if (!isAttacking && !(currentState is AttackState))
        {
            if (animator != null)
            {
                animator.SetTrigger(AnimHurtHash);
            }
            if (currentState != ChaseStateInstance)
            {
                TransitionTo(ChaseStateInstance);
            }
        }

        PlayOptionalSfx(hurtSfx, 0.75f, AudioKeys.Combat_EnemyHurt);
        if (hurtFlashCoroutine != null)
            StopCoroutine(hurtFlashCoroutine);
        hurtFlashCoroutine = StartCoroutine(HurtFlashOnlyRoutine());
    }

    
    private void EnterBossPhase2Enrage()
    {
        hasEnteredBossPhase2 = true;
        moveSpeed *= bossPhase2SpeedMultiplier;
        attackCooldown = Mathf.Max(0.75f, attackCooldown / bossPhase2SpeedMultiplier);
        if (agent != null && agent.isActiveAndEnabled)
            agent.speed = EffectiveMoveSpeed;
        OnEnterEnragedPhase();
        if (animator != null)
            animator.speed = bossPhase2SpeedMultiplier;

        UniversalVFXManager.SpawnOnOwner(VFXEventType.StatusBurst, transform, VFXSpawnAnchor.CenterBody, null, new Color(1f, 0.15f, 0.25f, 1f), 1.4f);
        AudioManager.PlayUI(AudioKeys.Combat_BossEnrage);

        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SpawnFloatingFeedback("PHASE 2", "BOSS ENRAGE", 20, new Color(1f, 0.25f, 0.25f), transform.position + Vector3.up * 2.2f, "% SPD!");
        }
    }

    public void TriggerStun()
    {
        if (isDead) return;

        isEliteOrBoss = true;
        currentStagger = 0f;
        isStunned = true;
        parryInterruptTimer = 0f;
        currentState?.Exit();
        EnemyAttackDirector.Instance?.ReleaseAttackToken(this);
        PlayOptionalSfx(stunBreakSfx, 1.0f, AudioKeys.Combat_BossStun);
        isAttacking = false;
        isTaunting = false;
        stunTimer = stunDuration;

        SetRangedAimLineVisible(false);
        HideBossAoEWarningRing();
        ExecuteCloseHitbox();
        animVfxController?.CancelInterruptibleVFX();
        StopMovement();

        if (animator != null)
        {
            animator.SetFloat(AnimSpeedHash, 0f);
            animator.SetTrigger(AnimHurtHash);
        }

        ApplyTintColor(StunTintColor);

        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.ShowBossBar(enemyDisplayName, Mathf.Max(1f, currentHealth), maxHealth, 0f, maxStagger);
        }
    }

    private void RecoverFromStun()
    {
        if (isDead) return;

        isStunned = false;
        currentStagger = maxStagger;

        ApplyTintColor(defaultColor);

        if (BattleHUD.Instance != null && isEliteOrBoss)
        {
            BattleHUD.Instance.UpdateBossStagger(currentStagger, maxStagger);
        }

        TransitionTo(ChaseStateInstance);
    }

    private IEnumerator HurtFlashOnlyRoutine()
    {
        ApplyTintColor(Color.red);

        yield return HurtFlashWait;

        if (!isDead)
        {
            ApplyTintColor(isStunned ? StunTintColor : defaultColor);
        }
        hurtFlashCoroutine = null;
    }

    private void Die()
    {
        if (isDead) return;
        isDead = true;
        isStunned = false;
        isAttacking = false;
        isTaunting = false;
        isHurt = false;

        StopAllCoroutines();
        hurtFlashCoroutine = null;
        currentState?.Exit();
        currentState = null;
        EnemyAttackDirector.Instance?.UnregisterEnemy(this);
        SetRangedAimLineVisible(false);
        HideBossAoEWarningRing();
        ExecuteCloseHitbox();
        animVfxController?.StopAllActiveVFX();

        if (GameProgressionManager.Instance != null)
        {
            GameProgressionManager.Instance.RegisterEnemyKill(isEliteOrBoss);
        }

        if (isEliteOrBoss && BattleHUD.Instance != null)
        {
            bool anyBossRemaining = BattleHUD.Instance.UnregisterActiveBoss(this);
            if (!anyBossRemaining)
            {
                AudioManager.ExitBossMusic();
            }
        }
        else if (isEliteOrBoss)
        {
            AudioManager.ExitBossMusic();
        }

        if (animator != null)
        {
            animator.speed = 0f;
            animator.enabled = false;
        }

        if (agent != null)
        {
            if (agent.isActiveAndEnabled && agent.isOnNavMesh)
                agent.isStopped = true;
            agent.enabled = false;
        }

        if (bodyColliders != null)
        {
            for (int i = 0; i < bodyColliders.Length; i++)
            {
                if (bodyColliders[i] != null) bodyColliders[i].enabled = false;
            }
        }

        ApplyTintColor(defaultColor);

        Vector3 dropOrigin = transform.position + Vector3.up * 0.9f;
        if (starDustReward > 0)
        {
            RewardDropParticle.Spawn(dropOrigin, RewardDropType.StarDust, starDustReward, dropItemPrefab);
        }

        if (shatteredCoreDropAmount > 0 && Random.Range(0f, 100f) <= shatteredCoreDropChance)
        {
            RewardDropParticle.Spawn(dropOrigin + new Vector3(0.35f, 0.2f, 0f), RewardDropType.ShatteredCore, shatteredCoreDropAmount, dropItemPrefab);
        }

        if (destroyDelayOnDeath <= 0f)
        {
            Destroy(gameObject);
        }
        else
        {
            Destroy(gameObject, destroyDelayOnDeath);
        }
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, visionRange);

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, attackRange);
    }
}

/* ============================================================================
 * คำอธิบายการทำงานของโค้ดและฟังก์ชันทั้งหมดใน EnemyController.cs
 * (ส่วนนี้เป็น Comment ล้วน 100% — คอมไพเลอร์และระบบเกมจะไม่นำไปรันเด็ดขาด)
 * ============================================================================
 *
 * 1. Awake() & EnsureDefaultEventLists()
 *    - เตรียมค่าเริ่มต้นของมอนสเตอร์ ดึงคอมโพเนนต์ NavMeshAgent, Animator, Renderer
 *    - ปิด applyRootMotion ของ Animator เพื่อไม่ให้แอนิเมชันดึงตัวมอนสเตอร์จมพื้น
 *    - ตั้งค่ารายการชื่อ Animation Event เริ่มต้นใน List:
 *      • openHitboxEventNames = ["hite"] (สำหรับเปิด Hitbox และทำดาเมจ)
 *      • closeHitboxEventNames = ["end"] (สำหรับปิด Hitbox)
 *
 * 2. Start() & IgnorePhysicalPushAgainstPlayer()
 *    - ตั้งค่าระยะหยุดของ NavMeshAgent (stoppingDistance) ไม่ให้เดินชนซ้อนทับตัวผู้เล่น
 *    - สั่ง Physics.IgnoreCollision ระหว่าง CharacterController ของผู้เล่น กับ Collider ลูกบนกระดูกแขน/อาวุธของมอนสเตอร์
 *      เพื่อป้องกันไม่ให้แขนของมอนสเตอร์ตบผู้เล่นจมทะลุพื้นแมพ (แก้ปัญหาตกแมพ)
 *
 * 3. SetupWeaponHitboxAndPreventSolidBonePush()
 *    - บังคับให้ Collider ลูกทุกชิ้นบนตัวมอนสเตอร์ (เช่น มือ, แขน, อาวุธ) เป็น Trigger (isTrigger = true)
 *    - ผูก HitboxTriggerForwarder เข้ากับก้อน Hitbox เพื่อส่งข้อมูลการชนกลับมาหา EnemyController
 *
 * 4. BindCustomAnimationClipEvents() & OnCustomEnemyAnimEvent(string eventName)
 *    - สแกนคลิปแอนิเมชันทั้งหมดใน Animator อัตโนมัติ
 *    - หากคุณกด + เพิ่มชื่อ Event ใหม่เข้าไปใน List บน Inspector (นอกเหนือจาก hite / end)
 *      ระบบจะเชื่อมชื่อ Event นั้นเข้ากับฟังก์ชันเปิด/ปิด Hitbox ให้อัตโนมัติโดยไม่ต้องเขียนโค้ดเพิ่ม
 *
 * 5. hite(int hitIndex) & ExecuteOpenHitbox(int hitIndex)
 *    - ถูกเรียกเมื่อแอนิเมชันโจมตีของมอนสเตอร์เล่นถึงเฟรมที่ปักหมุด Event "hite"
 *    - เช็กว่าชื่อ "hite" อยู่ใน openHitboxEventNames List หรือไม่ ถ้าอยู่จะเปิดใช้งานก้อน Hitbox
 *      ตั้งเวลาหน้าต่างดาเมจ (activeHitWindowDuration = 0.25 วินาที) และสแกนทำดาเมจทันที
 *
 * 6. end() & ExecuteCloseHitbox()
 *    - ถูกเรียกเมื่อแอนิเมชันเล่นถึงหมุด Event "end" (หรือเมื่อหมดเวลาหน้าต่างดาเมจ 0.25 วินาที)
 *    - ปิดก้อน Hitbox ทั้งหมดทันทีเพื่อจบการโจมตีในรอบนั้น
 *
 * 7. ScanActiveHitboxesAndAttackArc() & DealDamageToPlayerOnce()
 *    - ทำงานทุกเฟรมในช่วงที่ Hitbox เปิดอยู่
 *    - ตรวจจับการโดนตัวผู้เล่นทั้งจากก้อน Hitbox (OverlapSphere) และระยะแนวราบ XZ ด้านหน้ามอนสเตอร์
 *    - ล็อกตัวแปร hasDealtDamageThisSwing = true เมื่อทำดาเมจสำเร็จ เพื่อการันตีว่าต่อย 1 หมัด เลือดลดแค่ 1 ครั้ง
 *
 * 8. MoveTo(Vector3 destination) & GetHorizontalDistanceToPlayer()
 *    - คำนวณระยะห่างแนวราบ (แกน X, Z ไม่รวมความสูง Y) เพื่อให้เช็กระยะโจมตีแม่นยำ
 *    - หยุดเดินทันทีเมื่อเข้าใกล้ผู้เล่นถึงระยะ minBodySeparationDistance (1.15m) ไม่เดินเบียดทับตัวผู้เล่น
 *
 * 9. TakeDamage(float amount, Vector3 hitPoint) & TriggerStun()
 *    - ลดเลือดมอนสเตอร์เมื่อถูกผู้เล่นโจมตี และลดเกจ Stagger สำหรับบอส/Elite
 *    - หากมอนสเตอร์กำลังออกท่าโจมตีอยู่ (isAttacking == true) จะกะพริบตัวสีแดงแต่ไม่สั่งเล่นท่า Hurt แทรก
 *      เพื่อไม่ให้แอนิเมชันโจมตีของมอนสเตอร์ถูกตัดทิ้งก่อนถึงเฟรมทำดาเมจ
 *    - หากเกจ Stagger ของบอสลดเหลือ 0 จะเข้าสู่สถานะ Stun (ตัวสีเหลืองทอง) เปิดจังหวะให้ผู้เล่นรัวคอมโบและกดสกิล [E]/[F] โจมตีซ้ำ
 *
 * 10. Die() & RewardDropParticle
 *    - เมื่อเลือดหมด จะหยุดแอนิเมชันทันที บันทึกจำนวนการสังหารเข้า GameProgressionManager
 *    - เสกลูกแก้วพลังงาน Star Dust และสุ่มดรอป Shattered Core ให้ลอยพุ่งเข้าหาตัวผู้เล่นก่อนลบออบเจกต์ทิ้ง
 *
 * 11. ApplyStageRankScaling(int stageIndex) & FlashTelegraphColor(bool active) & PlayOptionalSfx()
 *    - ปรับสเกลค่า Max HP (+28%/Rank), ดาเมจ (+18%/Rank), เกราะ Stagger (+20%/Rank) และแร่ Star Dust (+25%/Rank)
 *      ตามระดับด่านอัตโนมัติเมื่อเริ่มด่าน
 *    - กะพริบสีเตือนล่วงหน้า (Attack Telegraph สีส้มทอง 0.22 วินาที) ก่อนสั่งเล่นแอนิเมชันโจมตี เพื่อให้ผู้เล่นอ่านจังหวะกดกลิ้งหลบ (Dodge I-Frame) ได้ทัน
 *    - รองรับการเล่นเสียงเอฟเฟกต์ (AudioSource/AudioClip) ตอนง้างตี ตอนฟันโดนผู้เล่น ตอนโดนตี และตอนเกราะแตกติด Stun
 *
 * 12. isRangedEnemy & FireEnemyRangedProjectileWithVFX() (ระบบมอนสเตอร์ตีไกล + เรียก VFX)
 *    - หากติ๊กเปิด isRangedEnemy = true บน Inspector ของมอนสเตอร์ (และตั้ง attackRange เช่น 8-12 เมตร)
 *      เมื่อแอนิเมชันโจมตีเล่นถึงหมุด Event "hite" มอนสเตอร์จะยิงกระสุนเวทพร้อมเสก Muzzle VFX และ Impact VFX ใส่ผู้เล่นทันที
 *
 * 13. EnterBossPhase2Enrage() (GDD Boss Phase 2 < 50% HP)
 *    - เมื่อบอสเลือดลดลงต่ำกว่า 50% จะเข้าสู่ Phase 2 อัตโนมัติ เพิ่มความเร็วเคลื่อนที่และโจมตีขึ้น 20%
 *      พร้อมเอฟเฟกต์ระเบิดออร่าสีแดงและข้อความแจ้งเตือนบนหน้าจอ
 *
 * 14. GDD Section 4 & 7.2 (Knockback, Floating Damage, Ranged Aim Line 1.0s, Boss 3 Patterns)
 *    - แสดงตัวเลขดาเมจลอยเหนือหัวศัตรู (SpawnFloatingDamageNumber) และดันศัตรูถอยหลังเมื่อโดนโจมตี
 *    - มอนสเตอร์ตีไกลแสดงเส้นเล็งเตือนสีแดง 1.0 วินาที (SetRangedAimLineVisible) ก่อนยิงกระสุน
 *    - บอสใหญ่สลับใช้ 3 ท่าโจมตี (ExecuteNextBossSpecialPatternRoutine): 1) ฟันต่อเนื่อง 2) พุ่งกระแทก 3) ระเบิด AoE วงสีแดงเตือนที่พื้น
 * ============================================================================ */