using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// EnemyAISystem: Zero-GC Anti-Gank Attack Token & Engagement Ring Director.
/// - Prevents Shibahu swarm waves from hitting the player on the exact same frame by enforcing:
///   1) Simultaneous Melee & Ranged Attack Token budgets (automatically tightened when Boss Asuka is active).
///   2) Minimum Global Swing Cadence (0.45s between consecutive token grants) for readable parry/dodge rhythm.
///   3) Camera Viewport Priority (on-screen enemies attack first; off-screen enemies receive extra telegraph lead).
///   4) Outer Engagement Ring Slot Allocation so waiting mobs circle smoothly instead of dogpiling.
/// </summary>
[DefaultExecutionOrder(-100)]
public class EnemyAttackDirector : MonoBehaviour
{
    private static EnemyAttackDirector instance;
    private static bool isApplicationQuitting;

    [Header("1. Simultaneous Attack Token Budget")]
    [Tooltip("Maximum non-boss melee enemies allowed to swing concurrently in normal waves.")]
    [Min(1)] [SerializeField] private int maxMeleeTokensNormal = 2;

    [Tooltip("Maximum non-boss melee enemies allowed to swing concurrently while an Elite/Boss is alive.")]
    [Min(1)] [SerializeField] private int maxMeleeTokensDuringBoss = 1;

    [Tooltip("Maximum ranged enemies allowed to fire concurrently.")]
    [Min(1)] [SerializeField] private int maxRangedTokens = 2;

    [Header("2. Staggered Swing Cadence (Prevents Same-Frame Hits)")]
    [Tooltip("Minimum delay (seconds) between granting consecutive attack tokens to different enemies.")]
    [Min(0.15f)] [SerializeField] private float minGlobalSwingInterval = 0.45f;

    [Tooltip("Extra telegraph duration (seconds) added when an off-screen enemy is granted a token.")]
    [Min(0f)] [SerializeField] private float offScreenExtraTelegraph = 0.25f;

    [Header("3. Outer Engagement Ring (Waiting Mob Strafe)")]
    [Tooltip("Additional standoff radius beyond attackRange where mobs without a token circle smoothly.")]
    [Min(0.8f)] [SerializeField] private float orbitRingExtraRadius = 1.85f;

    [Tooltip("Angular strafe drift speed (radians/sec) for waiting mobs.")]
    [SerializeField] private float orbitStrafeSpeed = 0.45f;

    private readonly List<EnemyController> registeredEnemies = new List<EnemyController>(32);
    private readonly HashSet<EnemyController> meleeTokenHolders = new HashSet<EnemyController>();
    private readonly HashSet<EnemyController> rangedTokenHolders = new HashSet<EnemyController>();

    private float nextGlobalTokenGrantTime = 0f;
    private Camera cachedMainCamera;
    private Transform playerTransform;

    public static EnemyAttackDirector Instance => instance;
    public Transform PlayerTransform => playerTransform;

    /// <summary>
    /// Zero-race player binding invoked immediately by StagePlayerSpawner on stage load / retry.
    /// Clears stale attack tokens and camera cache cleanly.
    /// </summary>
    public void BindPlayer(Transform playerRoot)
    {
        playerTransform = playerRoot;
        cachedMainCamera = null;
        meleeTokenHolders.Clear();
        rangedTokenHolders.Clear();
        nextGlobalTokenGrantTime = 0f;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        isApplicationQuitting = false;
    }

    public static EnemyAttackDirector EnsureInstance()
    {
        if (isApplicationQuitting || !Application.isPlaying) return null;
        if (instance == null)
        {
            instance = FindAnyObjectByType<EnemyAttackDirector>();
            if (instance == null)
            {
                GameObject go = new GameObject("[EnemyAttackDirector]");
                instance = go.AddComponent<EnemyAttackDirector>();
            }
        }
        return instance;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
    }

    private void OnApplicationQuit()
    {
        isApplicationQuitting = true;
    }

    private void OnDestroy()
    {
        if (instance == this)
        {
            registeredEnemies.Clear();
            meleeTokenHolders.Clear();
            rangedTokenHolders.Clear();
            instance = null;
        }
    }

    public void RegisterEnemy(EnemyController enemy)
    {
        if (enemy == null) return;
        if (!registeredEnemies.Contains(enemy))
        {
            registeredEnemies.Add(enemy);
        }
    }

    public void UnregisterEnemy(EnemyController enemy)
    {
        if (enemy == null) return;
        registeredEnemies.Remove(enemy);
        meleeTokenHolders.Remove(enemy);
        rangedTokenHolders.Remove(enemy);
    }

    public void ReleaseAttackToken(EnemyController enemy)
    {
        if (enemy == null) return;
        meleeTokenHolders.Remove(enemy);
        rangedTokenHolders.Remove(enemy);
    }

    /// <summary>
    /// Attempts to grant an attack token to the requesting enemy.
    /// Bosses always receive priority while still respecting global cadence so mobs don't overlap Boss hits.
    /// </summary>
    public bool TryRequestAttackToken(EnemyController enemy, out float extraTelegraphDuration)
    {
        extraTelegraphDuration = 0f;
        if (enemy == null || enemy.IsDead || enemy.IsStunned) return false;

        PruneDeadTokenHolders();

        bool isVisibleOnScreen = IsEnemyInCameraViewport(enemy.transform.position);
        if (!isVisibleOnScreen)
        {
            extraTelegraphDuration = offScreenExtraTelegraph;
        }

        // Bosses always have priority over normal minions, but still set global cadence so mobs stagger around them
        if (enemy.IsEliteOrBoss)
        {
            if (Time.time < nextGlobalTokenGrantTime && meleeTokenHolders.Count > 0 && !meleeTokenHolders.Contains(enemy))
                return false;

            meleeTokenHolders.Add(enemy);
            nextGlobalTokenGrantTime = Time.time + minGlobalSwingInterval;
            return true;
        }

        // Enforce global swing stagger interval so two mobs NEVER start/land swings on the exact same frame
        if (Time.time < nextGlobalTokenGrantTime)
            return false;

        if (enemy.IsRangedEnemy)
        {
            if (rangedTokenHolders.Contains(enemy)) return true;
            if (rangedTokenHolders.Count >= maxRangedTokens) return false;

            rangedTokenHolders.Add(enemy);
            nextGlobalTokenGrantTime = Time.time + (minGlobalSwingInterval * 0.8f);
            return true;
        }

        if (meleeTokenHolders.Contains(enemy)) return true;

        bool anyBossAlive = HasActiveEliteOrBoss();
        int maxNonBossMelee = anyBossAlive ? maxMeleeTokensDuringBoss : maxMeleeTokensNormal;
        int currentNonBossMelee = CountNonBossMeleeTokenHolders();

        if (currentNonBossMelee >= maxNonBossMelee)
            return false;

        // Off-screen mercy: if another on-screen melee mob is closer and waiting, yield the token to it
        if (!isVisibleOnScreen && HasCloserVisibleMeleeCandidate(enemy))
            return false;

        meleeTokenHolders.Add(enemy);
        nextGlobalTokenGrantTime = Time.time + minGlobalSwingInterval;
        return true;
    }

    /// <summary>
    /// Computes an evenly-spaced outer engagement ring position around the player so waiting mobs
    /// strafe cinematically instead of clumping inside each other.
    /// </summary>
    public Vector3 ComputeOrbitSlotPosition(EnemyController enemy, Transform playerTransform)
    {
        if (enemy == null || playerTransform == null)
            return enemy != null ? enemy.transform.position : Vector3.zero;

        int slotIndex = registeredEnemies.IndexOf(enemy);
        int totalSlots = Mathf.Max(1, registeredEnemies.Count);
        if (slotIndex < 0) slotIndex = 0;

        float baseAngle = (slotIndex / (float)totalSlots) * Mathf.PI * 2f;
        float swayDirection = (slotIndex % 2 == 0) ? 1f : -1f;
        float dynamicAngle = baseAngle + (Time.time * orbitStrafeSpeed * swayDirection);

        float ringRadius = Mathf.Max(2.8f, enemy.AttackRange + orbitRingExtraRadius);
        Vector3 offset = new Vector3(Mathf.Cos(dynamicAngle) * ringRadius, 0f, Mathf.Sin(dynamicAngle) * ringRadius);
        return playerTransform.position + offset;
    }

    private bool HasActiveEliteOrBoss()
    {
        for (int i = 0; i < registeredEnemies.Count; i++)
        {
            EnemyController e = registeredEnemies[i];
            if (e != null && !e.IsDead && e.IsEliteOrBoss)
                return true;
        }
        return false;
    }

    private int CountNonBossMeleeTokenHolders()
    {
        int count = 0;
        foreach (EnemyController holder in meleeTokenHolders)
        {
            if (holder != null && !holder.IsDead && !holder.IsEliteOrBoss)
                count++;
        }
        return count;
    }

    private bool HasCloserVisibleMeleeCandidate(EnemyController requester)
    {
        if (requester.PlayerTransform == null) return false;
        float reqSqrDist = (requester.transform.position - requester.PlayerTransform.position).sqrMagnitude;
        float maxCheckDist = requester.AttackRange + 2.5f;
        float maxCheckSqr = maxCheckDist * maxCheckDist;

        for (int i = 0; i < registeredEnemies.Count; i++)
        {
            EnemyController other = registeredEnemies[i];
            if (other == null || other == requester || other.IsDead || other.IsStunned || other.IsRangedEnemy)
                continue;
            if (meleeTokenHolders.Contains(other)) continue;

            float otherSqr = (other.transform.position - requester.PlayerTransform.position).sqrMagnitude;
            if (otherSqr <= maxCheckSqr && otherSqr < reqSqrDist && IsEnemyInCameraViewport(other.transform.position))
            {
                return true;
            }
        }
        return false;
    }

    private bool IsEnemyInCameraViewport(Vector3 worldPos)
    {
        if (cachedMainCamera == null)
        {
            cachedMainCamera = (PersistentPlayerCameraRig.Instance != null && PersistentPlayerCameraRig.Instance.MainCamera != null)
                ? PersistentPlayerCameraRig.Instance.MainCamera
                : Camera.main;
        }
        if (cachedMainCamera == null) return true;

        Vector3 vp = cachedMainCamera.WorldToViewportPoint(worldPos + Vector3.up * 1.0f);
        return vp.z > 0f && vp.x >= 0.02f && vp.x <= 0.98f && vp.y >= 0.02f && vp.y <= 0.98f;
    }

    private readonly List<EnemyController> pruneBuffer = new List<EnemyController>(16);

    private void PruneDeadTokenHolders()
    {
        PruneInvalidFromSet(meleeTokenHolders);
        PruneInvalidFromSet(rangedTokenHolders);
    }

    private void PruneInvalidFromSet(HashSet<EnemyController> set)
    {
        if (set.Count == 0) return;
        pruneBuffer.Clear();
        foreach (EnemyController e in set)
        {
            if (IsInvalidHolder(e))
            {
                pruneBuffer.Add(e);
            }
        }
        for (int i = 0; i < pruneBuffer.Count; i++)
        {
            set.Remove(pruneBuffer[i]);
        }
    }

    private static bool IsInvalidHolder(EnemyController e)
    {
        return e == null || e.IsDead || e.IsStunned || !e.isActiveAndEnabled;
    }
}
