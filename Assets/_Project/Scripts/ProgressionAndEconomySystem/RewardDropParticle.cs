using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.SceneManagement;

/// <summary>
/// ProgressionAndEconomySystem: Pooled, Zero-Material-Leak Homing Reward Orb (Star Dust / Shattered Core).
/// - Uses ObjectPool<RewardDropParticle> instead of Instantiate/Destroy per enemy death.
/// - Uses MaterialPropertyBlock on a shared Material instead of rend.material.color (eliminates GPU material leak).
/// - Uses sqrMagnitude distance check and cached Player lookup (zero per-frame Find spam).
/// </summary>
public class RewardDropParticle : MonoBehaviour
{
    private static readonly int BaseColorPropId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorPropId = Shader.PropertyToID("_Color");
    private static readonly Color CoreColor = new Color(0.95f, 0.25f, 1.0f, 1f);
    private static readonly Color DustColor = new Color(1.0f, 0.88f, 0.25f, 1f);

    private static readonly Dictionary<EntityId, ObjectPool<RewardDropParticle>> PrefabPools = new Dictionary<EntityId, ObjectPool<RewardDropParticle>>(4);
    private static ObjectPool<RewardDropParticle> proceduralPool;
    private static Material sharedOrbMaterial;
    private static Transform cachedPlayerTransform;
    private static PlayerHealth cachedPlayerHealth;

    private ObjectPool<RewardDropParticle> ownerPool;
    private RewardDropType dropType;
    private int amount;
    private Transform targetPlayer;
    private PlayerHealth playerHealth;

    private Renderer visualRenderer;
    private Transform visualSphereTransform;
    private ParticleSystem cachedParticles;
    private MaterialPropertyBlock propBlock;
    private SphereCollider triggerCollider;

    private Vector3 scatterVelocity;
    private float scatterTimer;
    private float currentHomingSpeed;
    private float maxHomingSpeed = 26f;
    private float acceleration = 32f;
    private bool isCollected;
    private float nextPlayerSearchTime;

    private static bool isSceneHookRegistered;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        if (isSceneHookRegistered)
        {
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            isSceneHookRegistered = false;
        }
        PrefabPools.Clear();
        proceduralPool = null;
        sharedOrbMaterial = null;
        cachedPlayerTransform = null;
        cachedPlayerHealth = null;
    }

    private static void EnsureSceneUnloadHook()
    {
        if (isSceneHookRegistered) return;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        isSceneHookRegistered = true;
    }

    private static void OnSceneUnloaded(Scene unloadedScene)
    {
        // Scene-owned orb GameObjects are destroyed on scene unload; discard stale pool references immediately.
        PrefabPools.Clear();
        proceduralPool = null;
        cachedPlayerTransform = null;
        cachedPlayerHealth = null;
    }

    public static void Spawn(Vector3 position, RewardDropType type, int amount, GameObject optionalPrefab = null)
    {
        if (!Application.isPlaying) return;
        EnsureSceneUnloadHook();

        ObjectPool<RewardDropParticle> pool = optionalPrefab != null
            ? GetOrCreatePrefabPool(optionalPrefab)
            : GetOrCreateProceduralPool();

        RewardDropParticle drop = null;
        // Guard against any destroyed pooled instance (e.g. additive unload or external Destroy)
        for (int attempt = 0; attempt < 8; attempt++)
        {
            RewardDropParticle candidate = pool.Get();
            if (candidate != null)
            {
                drop = candidate;
                break;
            }
        }

        if (drop == null)
        {
            // Pool had stale entries; recreate cleanly once
            if (optionalPrefab != null)
            {
                PrefabPools.Remove(optionalPrefab.GetEntityId());
                pool = GetOrCreatePrefabPool(optionalPrefab);
            }
            else
            {
                proceduralPool = null;
                pool = GetOrCreateProceduralPool();
            }
            drop = pool.Get();
            if (drop == null) return;
        }

        drop.ownerPool = pool;
        drop.transform.position = position;
        drop.transform.rotation = Quaternion.identity;
        drop.Initialize(type, amount);
    }

    private static ObjectPool<RewardDropParticle> GetOrCreateProceduralPool()
    {
        if (proceduralPool == null)
        {
            proceduralPool = new ObjectPool<RewardDropParticle>(
                createFunc: () =>
                {
                    GameObject go = new GameObject("PooledRewardOrb");
                    RewardDropParticle comp = go.AddComponent<RewardDropParticle>();
                    comp.BuildProceduralVisual();
                    go.SetActive(false);
                    return comp;
                },
                actionOnGet: d => { if (d != null) d.gameObject.SetActive(true); },
                actionOnRelease: d =>
                {
                    if (d != null)
                    {
                        if (d.cachedParticles != null) d.cachedParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        d.gameObject.SetActive(false);
                    }
                },
                actionOnDestroy: d => { if (d != null) Destroy(d.gameObject); },
                collectionCheck: false,
                defaultCapacity: 16,
                maxSize: 64);
        }
        return proceduralPool;
    }

    private static ObjectPool<RewardDropParticle> GetOrCreatePrefabPool(GameObject prefab)
    {
        EntityId key = prefab.GetEntityId();
        if (!PrefabPools.TryGetValue(key, out var pool))
        {
            pool = new ObjectPool<RewardDropParticle>(
                createFunc: () =>
                {
                    GameObject go = Instantiate(prefab);
                    RewardDropParticle comp = go.GetComponent<RewardDropParticle>();
                    if (comp == null) comp = go.AddComponent<RewardDropParticle>();
                    comp.CacheExistingComponents();
                    go.SetActive(false);
                    return comp;
                },
                actionOnGet: d => { if (d != null) d.gameObject.SetActive(true); },
                actionOnRelease: d =>
                {
                    if (d != null)
                    {
                        if (d.cachedParticles != null) d.cachedParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        d.gameObject.SetActive(false);
                    }
                },
                actionOnDestroy: d => { if (d != null) Destroy(d.gameObject); },
                collectionCheck: false,
                defaultCapacity: 12,
                maxSize: 48);
            PrefabPools[key] = pool;
        }
        return pool;
    }

    private static Material GetSharedOrbMaterial()
    {
        if (sharedOrbMaterial == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            if (sh != null)
            {
                sharedOrbMaterial = new Material(sh) { name = "Shared_RewardOrb_Mat" };
            }
        }
        return sharedOrbMaterial;
    }

    private void BuildProceduralVisual()
    {
        GameObject visualSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        visualSphere.name = "OrbVisual";
        visualSphere.transform.SetParent(transform, false);
        visualSphereTransform = visualSphere.transform;

        if (visualSphere.TryGetComponent<Collider>(out var col))
            Destroy(col);

        if (visualSphere.TryGetComponent<Renderer>(out visualRenderer))
        {
            Material mat = GetSharedOrbMaterial();
            if (mat != null) visualRenderer.sharedMaterial = mat;
        }

        cachedParticles = gameObject.AddComponent<ParticleSystem>();
        var main = cachedParticles.main;
        main.startLifetime = 0.35f;
        main.startSpeed = 0.4f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;

        var emission = cachedParticles.emission;
        emission.rateOverTime = 20f;

        var shape = cachedParticles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.12f;

        EnsureTriggerCollider();
    }

    private void CacheExistingComponents()
    {
        visualRenderer = GetComponentInChildren<Renderer>(true);
        cachedParticles = GetComponentInChildren<ParticleSystem>(true);
        Collider[] cols = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < cols.Length; i++)
        {
            if (cols[i] != null) cols[i].isTrigger = true;
        }
        EnsureTriggerCollider();
    }

    private void EnsureTriggerCollider()
    {
        if (triggerCollider == null)
        {
            triggerCollider = GetComponent<SphereCollider>();
            if (triggerCollider == null) triggerCollider = gameObject.AddComponent<SphereCollider>();
        }
        triggerCollider.isTrigger = true;
        triggerCollider.radius = 0.5f;
    }

    public void Initialize(RewardDropType type, int rewardAmount)
    {
        dropType = type;
        amount = rewardAmount;
        isCollected = false;
        scatterTimer = 0.32f;
        currentHomingSpeed = 7f;
        nextPlayerSearchTime = 0f;

        if (propBlock == null) propBlock = new MaterialPropertyBlock();

        Color mainColor = (type == RewardDropType.ShatteredCore) ? CoreColor : DustColor;
        if (visualSphereTransform != null)
        {
            visualSphereTransform.localScale = (type == RewardDropType.ShatteredCore) ? Vector3.one * 0.34f : Vector3.one * 0.24f;
        }

        if (visualRenderer != null)
        {
            visualRenderer.GetPropertyBlock(propBlock);
            propBlock.SetColor(BaseColorPropId, mainColor);
            propBlock.SetColor(ColorPropId, mainColor);
            visualRenderer.SetPropertyBlock(propBlock);
        }

        if (cachedParticles != null)
        {
            var main = cachedParticles.main;
            main.startColor = mainColor;
            main.startSize = (type == RewardDropType.ShatteredCore) ? 0.22f : 0.15f;
            cachedParticles.Clear();
            cachedParticles.Play();
        }

        Vector2 randCircle = Random.insideUnitCircle * 2.2f;
        scatterVelocity = new Vector3(randCircle.x, Random.Range(2.2f, 3.6f), randCircle.y);

        ResolvePlayerTarget();
    }

    private void ResolvePlayerTarget()
    {
        if (cachedPlayerTransform != null && cachedPlayerHealth != null)
        {
            targetPlayer = cachedPlayerTransform;
            playerHealth = cachedPlayerHealth;
            return;
        }

        GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
        if (playerObj == null)
        {
            PlayerHealth ph = FindAnyObjectByType<PlayerHealth>();
            if (ph != null) playerObj = ph.gameObject;
        }

        if (playerObj != null)
        {
            cachedPlayerTransform = playerObj.transform;
            cachedPlayerHealth = playerObj.GetComponent<PlayerHealth>();
            if (cachedPlayerHealth == null) cachedPlayerHealth = playerObj.GetComponentInChildren<PlayerHealth>();
            targetPlayer = cachedPlayerTransform;
            playerHealth = cachedPlayerHealth;
        }
    }

    private void Update()
    {
        if (isCollected) return;

        if (targetPlayer == null)
        {
            if (Time.time >= nextPlayerSearchTime)
            {
                nextPlayerSearchTime = Time.time + 0.4f;
                ResolvePlayerTarget();
            }
            if (targetPlayer == null) return;
        }

        float dt = Time.deltaTime;
        if (scatterTimer > 0f)
        {
            scatterTimer -= dt;
            transform.position += scatterVelocity * dt;
            float t = 1f - Mathf.Exp(-6f * dt);
            scatterVelocity = Vector3.Lerp(scatterVelocity, Vector3.zero, t);
            return;
        }

        currentHomingSpeed = Mathf.Min(maxHomingSpeed, currentHomingSpeed + acceleration * dt);
        Vector3 targetCenter = targetPlayer.position + Vector3.up * 1.0f;

        transform.position = Vector3.MoveTowards(transform.position, targetCenter, currentHomingSpeed * dt);

        if ((transform.position - targetCenter).sqrMagnitude <= 0.55f * 0.55f)
        {
            Collect();
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (isCollected || scatterTimer > 0.1f || other == null) return;

        if (other.CompareTag("Player") || (targetPlayer != null && other.transform.root == targetPlayer.root))
        {
            Collect();
        }
    }

    private void Collect()
    {
        if (isCollected) return;
        isCollected = true;

        Vector3 feedbackPos = targetPlayer != null ? targetPlayer.position + Vector3.up * 1.5f : transform.position;

        if (dropType == RewardDropType.ShatteredCore)
        {
            playerHealth?.AddShatteredCore(amount);
            if (BattleHUD.Instance != null)
            {
                BattleHUD.Instance.SpawnFloatingFeedback("CORE", "Shattered Core", amount, new Color(0.95f, 0.35f, 1f), feedbackPos);
            }
        }
        else
        {
            playerHealth?.AddStarDust(amount);
            if (BattleHUD.Instance != null)
            {
                BattleHUD.Instance.SpawnFloatingFeedback("STAR DUST", "Star Dust", amount, new Color(1f, 0.88f, 0.25f), feedbackPos);
            }
        }

        if (ownerPool != null)
            ownerPool.Release(this);
        else
            Destroy(gameObject);
    }
}
