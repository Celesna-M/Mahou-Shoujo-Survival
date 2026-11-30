using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using TMPro;

[System.Serializable]
public class WaveData
{
    public string waveName = "Stage Flow";
    public int NormalCount = 3;
    public int eliteCount = 0;
}

/// <summary>
/// WaveSpawner (Clean Collider Edition + Rank E -> S Atmosphere Switcher + GameTextMasterConfig Integration)
/// - Pulls all stage banners, boss approaching warnings, and stage clear banners directly from GameTextMasterConfig!
/// </summary>
public class WaveSpawner : MonoBehaviour
{
        [Header("GDD Data-Driven Stage & Visual Novel Integration (ArenaManager)")]
    [Tooltip("ลาก StageData_SO มาใส่ (ถ้าเว้นว่างจะใช้ค่าจาก GameProgressionManager หรือค่าเริ่มต้น)")]
    [SerializeField] private StageData_SO stageDataAsset;
    [Tooltip("Prefab มอนสเตอร์ตีไกล (Ranged Minion) สำหรับเวฟที่มีตัวยิงไกล")]
    [SerializeField] private GameObject rangedMinionPrefab;
    [Tooltip("บทสนทนา Visual Novel ก่อนเริ่มสู้ (หากไม่ได้ตั้งใน StageData_SO สามารถลากใส่ตรงนี้ได้)")]
    [SerializeField] private DialogueData_SO fallbackPreStageDialogue;
    [Tooltip("บทสนทนา Visual Novel หลังชนะด่าน")]
    [SerializeField] private DialogueData_SO fallbackPostStageDialogue;

    [Header("Enemy Prefabs")]
    [SerializeField] private GameObject NormalPrefab;
    [SerializeField] private GameObject elitePrefab;

    private GameObject gruntPrefab => NormalPrefab;
    public GameObject NormalEnemyPrefab => NormalPrefab;
    public GameObject EliteEnemyPrefab => elitePrefab;

    [Header("Spawn Locations (Uses Spawn Points or Optional Bounds)")]
    [SerializeField] private Transform[] spawnPoints;
    [SerializeField] private BoxCollider arenaBoundsCollider;
    [SerializeField] private float arenaInnerMargin = 2.0f;

    [Header("1. Rank Atmosphere & Background Progression (Rank E -> Rank S)")]
    [SerializeField] private GameObject[] rankEnvironmentSets;
    [SerializeField] private bool applyRankAtmosphereLighting = true;
    [SerializeField] private Light directionalLight;

    [Header("Continuous Spawner (Trickle Flow)")]
    [SerializeField] private bool autoStartWaves = true;
    [SerializeField] private bool useContinuousTrickleFlow = true;
    [SerializeField] private float trickleSpawnInterval = 2.2f;
    [SerializeField] private int maxConcurrentEnemies = 6;
    [Range(3.0f, 5.0f)]
    [SerializeField] private float stageClearDelay = 4.0f;

    [Header("Stage Enemy Quota")]
    [SerializeField] private float timeBetweenWaves = 2.0f;
    [SerializeField] private List<WaveData> waves = new List<WaveData>();

    [Header("UI Feedback (Optional)")]
    [SerializeField] private TextMeshProUGUI waveText;
    [SerializeField] private GameObject victoryPanel;

    private struct TrackedEnemy
    {
        public GameObject GameObject;
        public EnemyController Controller;
        public IDamageable Damageable;
    }

    private static readonly WaitForSeconds Wait025 = new WaitForSeconds(0.25f);
    private static readonly WaitForSeconds Wait035 = new WaitForSeconds(0.35f);
    private static readonly WaitForSeconds Wait050 = new WaitForSeconds(0.50f);
    private static readonly WaitForSeconds Wait180 = new WaitForSeconds(1.80f);
    private static readonly WaitForSeconds Wait220 = new WaitForSeconds(2.20f);

    private readonly List<TrackedEnemy> activeEnemies = new List<TrackedEnemy>(16);
    private PlayerHealth cachedPlayerHealth;
    private float nextPlayerSearchTime;
    private bool isSpawningInProgress = false;
    private bool allQuotaSpawned = false;
    private bool isStageCleared = false;
    private int currentWaveIndex = 0;

    private void OnEnable()
    {
        StagePlayerSpawner.OnPlayerSpawnedAndReady += BindPlayer;
        if (StagePlayerSpawner.CurrentPlayer != null)
        {
            BindPlayer(StagePlayerSpawner.CurrentPlayer);
        }
    }

    private void OnDisable()
    {
        StagePlayerSpawner.OnPlayerSpawnedAndReady -= BindPlayer;
    }

    /// <summary>
    /// Zero-race direct player binding called immediately by StagePlayerSpawner.
    /// </summary>
    public void BindPlayer(GameObject player)
    {
        if (player == null) return;
        player.TryGetComponent(out cachedPlayerHealth);
    }

    private void Start()
    {
        ApplyRankEnvironmentAndAtmosphere();

        if (waves.Count == 0)
        {
            waves.Add(new WaveData { waveName = "Phase 1", NormalCount = 3, eliteCount = 0 });
            waves.Add(new WaveData { waveName = "Phase 2", NormalCount = 5, eliteCount = 0 });
            waves.Add(new WaveData { waveName = "BOSS PHASE", NormalCount = 2, eliteCount = 1 });
        }

        if (victoryPanel != null)
            victoryPanel.SetActive(false);

        if (stageDataAsset == null && GameProgressionManager.Instance != null)
        {
            stageDataAsset = GameProgressionManager.Instance.ActiveStageData;
        }

        if (autoStartWaves)
        {
            DialogueData_SO preVN = (stageDataAsset != null && stageDataAsset.preStageDialogue != null)
                ? stageDataAsset.preStageDialogue
                : fallbackPreStageDialogue;

            if (preVN != null && preVN.lines != null && preVN.lines.Count > 0)
            {
                VNManager.EnsureInstance().StartDialogue(preVN, BeginStageCombatFlow);
            }
            else
            {
                BeginStageCombatFlow();
            }
        }
    }

    
    private void BeginStageCombatFlow()
    {
        if (stageDataAsset != null && stageDataAsset.waves != null && stageDataAsset.waves.Count > 0)
        {
            StartCoroutine(RunDataDrivenStageWavesRoutine(stageDataAsset));
        }
        else if (useContinuousTrickleFlow)
        {
            StartCoroutine(ContinuousTrickleSpawnRoutine());
        }
        else
        {
            StartCoroutine(LegacyWaveSpawnRoutine());
        }
    }

    private IEnumerator RunDataDrivenStageWavesRoutine(StageData_SO data)
    {
        isSpawningInProgress = true;
        allQuotaSpawned = false;

        if (directionalLight != null)
            directionalLight.color = data.directionalLightColor;
        RenderSettings.ambientLight = data.ambientLightColor;

        for (int wIdx = 0; wIdx < data.waves.Count; wIdx++)
        {
            StageWaveInfo wave = data.waves[wIdx];
            if (waveText != null)
            {
                waveText.text = $"{data.stageTitle}\n<size=24>{wave.waveName}</size>";
                waveText.gameObject.SetActive(true);
            }
            yield return Wait180;
            if (waveText != null) waveText.gameObject.SetActive(false);

            GameObject meleeFab = wave.customMeleePrefab != null ? wave.customMeleePrefab : NormalPrefab;
            GameObject rangedFab = wave.customRangedPrefab != null ? wave.customRangedPrefab : (rangedMinionPrefab != null ? rangedMinionPrefab : NormalPrefab);
            GameObject bossFab = wave.customBossPrefab != null ? wave.customBossPrefab : (elitePrefab != null ? elitePrefab : NormalPrefab);

            for (int i = 0; i < wave.meleeMinionCount; i++)
            {
                SpawnEnemyInArena(meleeFab, false);
                yield return Wait035;
            }

            for (int i = 0; i < wave.rangedMinionCount; i++)
            {
                SpawnRangedMinionInArena(rangedFab);
                yield return Wait035;
            }

            for (int i = 0; i < wave.bossCount; i++)
            {
                SpawnEnemyInArena(bossFab, true);
                yield return Wait050;
            }

            // Wait until every enemy in this wave is defeated before advancing to the next wave
            while (activeEnemies.Count > 0)
            {
                CleanupDeadEnemies();
                yield return Wait025;
            }
        }

        if (GameProgressionManager.Instance != null && data.goldReward > 0)
        {
            GameProgressionManager.Instance.AddGold(data.goldReward);
            if (data.shatteredCoreReward > 0)
                GameProgressionManager.Instance.AddShatteredCore(data.shatteredCoreReward);
        }

        isSpawningInProgress = false;
        allQuotaSpawned = true;
    }

    /// <summary>
    /// Halts campaign wave spawning and permanently disables stage-clear progression for the current run
    /// whenever the Unified Recording Director is activated on a combat stage (Editor / Dev Build only).
    /// </summary>
    public void SuppressCampaignSpawningForDirector()
    {
        StopAllCoroutines();
        isSpawningInProgress = false;
        allQuotaSpawned = false;
        isStageCleared = false;
        if (waveText != null)
        {
            waveText.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// Allows the Unified Recording Director to resume wave streaming for live action trailer capture
    /// while Victory, Rewards, and PlayerPrefs saves remain permanently locked for the tainted session.
    /// </summary>
    public void ResumeCampaignSpawningForDirector()
    {
        if (isSpawningInProgress || ShowcaseSandboxController.IsDirectorWavesSuppressed) return;
        BeginStageCombatFlow();
    }

    private void SpawnRangedMinionInArena(GameObject prefab)
    {
        if (prefab == null || ShowcaseSandboxController.IsDirectorWavesSuppressed) return;
        Vector3 spawnPos = GetRandomSpawnPoint();
        GameObject enemy = Instantiate(prefab, spawnPos, Quaternion.identity);
        enemy.TryGetComponent<EnemyController>(out var ec);
        SnapSpawnedEnemyToNavMesh(enemy, ec, spawnPos);
        if (ec != null)
        {
            ec.ConfigureAsRangedMinion(10.5f);
        }
        TrackSpawnedEnemy(enemy, ec);
    }

    private void TrackSpawnedEnemy(GameObject enemy, EnemyController ec)
    {
        if (enemy == null) return;
        enemy.TryGetComponent<IDamageable>(out var dmg);
        activeEnemies.Add(new TrackedEnemy
        {
            GameObject = enemy,
            Controller = ec,
            Damageable = dmg
        });
    }

    public void ApplyRankEnvironmentAndAtmosphere()
    {
        int stageIdx = GameProgressionManager.Instance != null ? GameProgressionManager.Instance.SelectedStageIndex : 0;

        if (rankEnvironmentSets != null && rankEnvironmentSets.Length > 0)
        {
            int activeEnvIdx = Mathf.Clamp(stageIdx, 0, rankEnvironmentSets.Length - 1);
            for (int i = 0; i < rankEnvironmentSets.Length; i++)
            {
                if (rankEnvironmentSets[i] != null)
                {
                    rankEnvironmentSets[i].SetActive(i == activeEnvIdx);
                }
            }
        }

        if (!applyRankAtmosphereLighting) return;

        if (directionalLight == null)
        {
            Light[] lights = FindObjectsByType<Light>();
            foreach (var l in lights)
            {
                if (l != null && l.type == LightType.Directional)
                {
                    directionalLight = l;
                    break;
                }
            }
        }

        Color lightColor;
        Color ambientColor;
        switch (Mathf.Clamp(stageIdx, 0, 5))
        {
            case 0:
                lightColor = new Color(1.0f, 0.88f, 0.78f);
                ambientColor = new Color(0.24f, 0.20f, 0.28f);
                break;
            case 1:
                lightColor = new Color(1.0f, 0.72f, 0.62f);
                ambientColor = new Color(0.28f, 0.16f, 0.22f);
                break;
            case 2:
                lightColor = new Color(0.75f, 0.78f, 1.0f);
                ambientColor = new Color(0.16f, 0.18f, 0.30f);
                break;
            case 3:
                lightColor = new Color(0.96f, 0.64f, 0.82f);
                ambientColor = new Color(0.26f, 0.14f, 0.24f);
                break;
            case 4:
                lightColor = new Color(1.0f, 0.50f, 0.58f);
                ambientColor = new Color(0.30f, 0.10f, 0.16f);
                break;
            default:
                lightColor = new Color(1.0f, 0.38f, 0.45f);
                ambientColor = new Color(0.35f, 0.06f, 0.12f);
                break;
        }

        if (directionalLight != null)
        {
            directionalLight.color = lightColor;
        }
        RenderSettings.ambientLight = ambientColor;
    }

    private static readonly RaycastHit[] EnemyGroundSnapHits = new RaycastHit[8];

    private static Vector3 SnapSpawnPositionToFloor(Vector3 rawPos)
    {
        int mask = ~LayerMask.GetMask("Player", "Enemy", "Ignore Raycast", "UI");
        Vector3 rayOrigin = new Vector3(rawPos.x, rawPos.y + 3.5f, rawPos.z);
        int hits = Physics.RaycastNonAlloc(rayOrigin, Vector3.down, EnemyGroundSnapHits, 14f, mask, QueryTriggerInteraction.Ignore);
        float closestDist = float.MaxValue;
        Vector3 best = rawPos;
        for (int i = 0; i < hits; i++)
        {
            RaycastHit h = EnemyGroundSnapHits[i];
            if (h.collider == null) continue;
            if (h.collider.CompareTag("Player") || h.collider.CompareTag("Enemy")) continue;
            if (h.distance < closestDist)
            {
                closestDist = h.distance;
                best = h.point;
            }
        }

        if (NavMesh.SamplePosition(best, out NavMeshHit navHit, 12.0f, NavMesh.AllAreas))
        {
            return navHit.position;
        }
        return best;
    }

    private static void SnapSpawnedEnemyToNavMesh(GameObject enemy, EnemyController ec, Vector3 spawnPos)
    {
        if (enemy == null) return;

        if (ec != null && ec.SnapToNavMeshImmediate(12.0f))
        {
            return;
        }

        if (enemy.TryGetComponent<NavMeshAgent>(out var agent) && agent.isActiveAndEnabled)
        {
            if (NavMesh.SamplePosition(spawnPos, out NavMeshHit navHit, 12.0f, NavMesh.AllAreas))
            {
                agent.Warp(navHit.position);
            }
        }
    }

    public Vector3 GetRandomSpawnPoint()
    {
        Vector3 rawPos;
        if (spawnPoints != null && spawnPoints.Length > 0)
        {
            Transform pt = spawnPoints[Random.Range(0, spawnPoints.Length)];
            if (pt != null)
            {
                rawPos = pt.position + new Vector3(Random.Range(-1.0f, 1.0f), 0f, Random.Range(-1.0f, 1.0f));
                return SnapSpawnPositionToFloor(rawPos);
            }
        }

        if (arenaBoundsCollider != null)
        {
            Bounds b = arenaBoundsCollider.bounds;
            float marginX = Mathf.Min(arenaInnerMargin, b.extents.x * 0.5f);
            float marginZ = Mathf.Min(arenaInnerMargin, b.extents.z * 0.5f);
            float randomX = Random.Range(b.min.x + marginX, b.max.x - marginX);
            float randomZ = Random.Range(b.min.z + marginZ, b.max.z - marginZ);
            rawPos = new Vector3(randomX, transform.position.y, randomZ);
            return SnapSpawnPositionToFloor(rawPos);
        }

        rawPos = transform.position + new Vector3(Random.Range(-3.0f, 3.0f), 0f, Random.Range(-3.0f, 3.0f));
        return SnapSpawnPositionToFloor(rawPos);
    }

    private void Update()
    {
        if (ShowcaseSandboxController.IsSandboxModeActive) return;
        if (isStageCleared || (!isSpawningInProgress && !allQuotaSpawned)) return;
        if (IsPlayerDeadOrEnding()) return;

        CleanupDeadEnemies();

        if (allQuotaSpawned && activeEnemies.Count == 0 && !isStageCleared)
        {
            isStageCleared = true;
            StartCoroutine(StageClearDelayRoutine());
        }
    }

    private bool IsPlayerDeadOrEnding()
    {
        if (BattleHUD.Instance != null && BattleHUD.Instance.IsDeathSequenceRunning) return true;
        if (cachedPlayerHealth == null && Time.unscaledTime >= nextPlayerSearchTime)
        {
            nextPlayerSearchTime = Time.unscaledTime + 0.5f;
            GameObject player = StagePlayerSpawner.CurrentPlayer != null
                ? StagePlayerSpawner.CurrentPlayer
                : GameObject.FindGameObjectWithTag("Player");
            if (player != null) player.TryGetComponent(out cachedPlayerHealth);
        }
        return cachedPlayerHealth != null && cachedPlayerHealth.IsDead;
    }

    private static string SafeFormat(string format, params object[] args)
    {
        if (string.IsNullOrEmpty(format)) return string.Empty;
        try
        {
            return string.Format(format, args);
        }
        catch (System.FormatException)
        {
            return format;
        }
    }

    private void CleanupDeadEnemies()
    {
        for (int i = activeEnemies.Count - 1; i >= 0; i--)
        {
            TrackedEnemy entry = activeEnemies[i];
            if (entry.GameObject == null || !entry.GameObject.activeInHierarchy ||
                (entry.Controller != null && entry.Controller.IsDead) ||
                (entry.Damageable != null && entry.Damageable.CurrentHealth <= 0f))
            {
                activeEnemies.RemoveAt(i);
            }
        }
    }

    private IEnumerator ContinuousTrickleSpawnRoutine()
    {
        isSpawningInProgress = true;
        allQuotaSpawned = false;

        int totalNormals = 0;
        int totalElites = 0;
        string bannerTitle = GameTextMasterConfig.Action_DefaultStageBanner;

        if (GameProgressionManager.Instance != null && GameProgressionManager.Instance.HasSelectedStageFromMap)
        {
            totalNormals = GameProgressionManager.Instance.SelectedStageNormalCount;
            totalElites = GameProgressionManager.Instance.SelectedStageEliteCount;
            bannerTitle = GameProgressionManager.Instance.SelectedStageTitle;
        }
        else
        {
            foreach (var w in waves)
            {
                totalNormals += Mathf.Max(0, w.NormalCount);
                totalElites += Mathf.Max(0, w.eliteCount);
            }
        }

        if (totalNormals == 0 && totalElites == 0)
        {
            totalNormals = 8;
            totalElites = 1;
        }

        if (waveText != null)
        {
            int stageIdx = GameProgressionManager.Instance != null ? GameProgressionManager.Instance.SelectedStageIndex : 0;
            string storySub = GameProgressionManager.GetStoryLogForStage(stageIdx);
            waveText.text = SafeFormat(GameTextMasterConfig.Action_StageStartBannerFormat, bannerTitle, storySub);
            waveText.gameObject.SetActive(true);
        }

        yield return Wait220;

        if (waveText != null)
            waveText.gameObject.SetActive(false);

        int spawnedNormals = 0;
        while (spawnedNormals < totalNormals)
        {
            CleanupDeadEnemies();

            if (activeEnemies.Count < maxConcurrentEnemies)
            {
                SpawnEnemyInArena(NormalPrefab, false);
                spawnedNormals++;
                yield return new WaitForSeconds(trickleSpawnInterval);
            }
            else
            {
                yield return Wait050;
            }
        }

        int spawnedElites = 0;
        if (totalElites > 0 && waveText != null)
        {
            string rankCode = GameProgressionManager.Instance != null
                ? GameProgressionManager.GetRankLetterForStage(GameProgressionManager.Instance.SelectedStageIndex)
                : GameTextMasterConfig.RankLetters[0];
            waveText.text = SafeFormat(GameTextMasterConfig.Action_BossApproachingBannerFormat, rankCode);
            waveText.gameObject.SetActive(true);
            yield return Wait180;
            waveText.gameObject.SetActive(false);
        }

        while (spawnedElites < totalElites)
        {
            GameObject bossPrefab = elitePrefab != null ? elitePrefab : NormalPrefab;
            SpawnEnemyInArena(bossPrefab, true);
            spawnedElites++;

            if (spawnedElites < totalElites)
                yield return new WaitForSeconds(trickleSpawnInterval * 1.5f);
        }

        isSpawningInProgress = false;
        allQuotaSpawned = true;
    }

    private IEnumerator LegacyWaveSpawnRoutine()
    {
        isSpawningInProgress = true;
        allQuotaSpawned = false;

        for (currentWaveIndex = 0; currentWaveIndex < waves.Count; currentWaveIndex++)
        {
            WaveData currentWave = waves[currentWaveIndex];

            if (waveText != null)
            {
                waveText.text = currentWave.waveName;
                waveText.gameObject.SetActive(true);
            }

            yield return new WaitForSeconds(timeBetweenWaves);

            if (waveText != null)
                waveText.gameObject.SetActive(false);

            for (int i = 0; i < currentWave.NormalCount; i++)
            {
                SpawnEnemyInArena(NormalPrefab, false);
                yield return Wait035;
            }

            for (int i = 0; i < currentWave.eliteCount; i++)
            {
                SpawnEnemyInArena(elitePrefab != null ? elitePrefab : NormalPrefab, true);
                yield return Wait035;
            }

            while (activeEnemies.Count > 0)
            {
                CleanupDeadEnemies();
                yield return Wait025;
            }
        }

        isSpawningInProgress = false;
        allQuotaSpawned = true;
    }

    private void SpawnEnemyInArena(GameObject prefab, bool isEliteBoss)
    {
        if (prefab == null || ShowcaseSandboxController.IsDirectorWavesSuppressed) return;

        Vector3 spawnPos = GetRandomSpawnPoint();
        GameObject enemy = Instantiate(prefab, spawnPos, Quaternion.identity);

        enemy.TryGetComponent<EnemyController>(out var ec);
        SnapSpawnedEnemyToNavMesh(enemy, ec, spawnPos);
        if (isEliteBoss && ec != null)
        {
            string rankCode = GameProgressionManager.Instance != null
                ? GameProgressionManager.GetRankLetterForStage(GameProgressionManager.Instance.SelectedStageIndex)
                : GameTextMasterConfig.RankLetters[0];
            ec.ConfigureAsEliteOrBoss(true, SafeFormat(GameTextMasterConfig.Enemy_DefaultBossNameFormat, rankCode));
        }

        TrackSpawnedEnemy(enemy, ec);
    }

    private IEnumerator StageClearDelayRoutine()
    {
        if (ShowcaseSandboxController.IsSandboxModeActive) yield break;
        if (IsPlayerDeadOrEnding()) yield break;

        if (GameProgressionManager.Instance != null)
        {
            GameProgressionManager.Instance.MarkCurrentStageCleared();
        }

        if (waveText != null)
        {
            var prog = GameProgressionManager.Instance;
            if (prog != null && prog.LastClearWasFirstTime)
            {
                waveText.text = SafeFormat(GameTextMasterConfig.Action_StageClearFirstTimeBannerFormat, prog.LastFirstClearStarDustBonus, prog.LastFirstClearCoreBonus);
            }
            else
            {
                waveText.text = GameTextMasterConfig.Action_StageClearBanner;
            }
            waveText.gameObject.SetActive(true);
        }

        // Wait cleanly using scaled gameplay time (never clobber Pause timeScale=0 or Death slowmo!)
        yield return new WaitForSeconds(stageClearDelay);

        // If Pause or VN opened during the clear delay, wait until gameplay resumes
        while (CursorFocusService.IsPauseOpen || CursorFocusService.IsVNActive)
        {
            if (IsPlayerDeadOrEnding())
            {
                if (waveText != null) waveText.gameObject.SetActive(false);
                yield break;
            }
            yield return null;
        }

        if (waveText != null)
            waveText.gameObject.SetActive(false);

        if (IsPlayerDeadOrEnding()) yield break;

        TriggerVictory();
    }

    private void TriggerVictory()
    {
        if (ShowcaseSandboxController.IsSandboxModeActive) return;

        DialogueData_SO postVN = (stageDataAsset != null && stageDataAsset.postStageDialogue != null)
            ? stageDataAsset.postStageDialogue
            : fallbackPostStageDialogue;

        if (postVN != null && postVN.lines != null && postVN.lines.Count > 0)
        {
            VNManager.EnsureInstance().StartDialogue(postVN, ShowVictorySummaryUI);
        }
        else
        {
            ShowVictorySummaryUI();
        }
    }

    private void ShowVictorySummaryUI()
    {
        if (ShowcaseSandboxController.IsSandboxModeActive) return;

        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.ShowVictoryScreen();
        }
        else if (victoryPanel != null)
        {
            victoryPanel.SetActive(true);
            CursorFocusService.SetEndScreenState(true);
        }
    }

    private void OnDestroy()
    {
        activeEnemies.Clear();
    }
}


/* ============================================================================
 * คำอธิบายการทำงานของโค้ดและฟังก์ชันทั้งหมดใน WaveSpawner.cs
 * (ส่วนนี้เป็น Comment ล้วน 100% — คอมไพเลอร์และระบบเกมจะไม่นำไปรันเด็ดขาด)
 * ============================================================================
 *
 * 1. ApplyRankEnvironmentAndAtmosphere()
 *    - สลับชุดฉากหลัง (rankEnvironmentSets) และเปลี่ยนสีแสงไฟบรรยากาศในฉากต่อสู้ (Directional Light & Ambient Light)
 *      ตามระดับ Rank ของด่านที่เลือก (ตั้งแต่แสงสลัวห้องเรียนร้าง Rank E ไปจนถึงสีแดงเข้มแห่งห้วงลึก Rank S)
 *      โดยไม่ยุ่งหรือแก้ไข Collider ใดๆ ในฉาก
 *
 * 2. ContinuousTrickleSpawnRoutine()
 *    - ระบบทยอยปล่อยมอนสเตอร์อย่างต่อเนื่องตามโควตาของด่านที่เลือกจาก StageMap
 *    - รักษาจำนวนมอนสเตอร์ในฉากไม่ให้เกิน maxConcurrentEnemies และปล่อยบอสประจำ Rank ออกมาในช่วงท้าย
 *
 * 3. GetRandomSpawnPoint() & SpawnEnemyInArena()
 *    - สุ่มจุดเกิดของมอนสเตอร์จากอาร์เรย์ spawnPoints (หรือภายในขอบเขต arenaBoundsCollider ถ้ากำหนดไว้)
 *    - ตั้งค่าบอสให้เปิดระบบเกจ Stagger และแสดงชื่อบอสประจำ Rank บนหลอดเลือดด้านบนจอ
 *
 * 4. Update(), CleanupDeadEnemies() & StageClearDelayRoutine()
 *    - ตรวจสอบสถานะมอนสเตอร์ในฉากทุกเฟรม เมื่อมอนสเตอร์และบอสถูกกำจัดครบตามโควตาแล้ว
 *      จะสั่งบันทึกการผ่านด่าน (MarkCurrentStageCleared) แสดงป้าย STAGE CLEAR! พร้อมโบนัสเคลียร์ครั้งแรก
 *      แล้วเปิดหน้าจอสรุปผลชนะ (Victory Screen)
 *
 * 5. GDD ArenaManager & Visual Novel Hooks (stageDataAsset, BeginStageCombatFlow, TriggerVictory)
 *    - รองรับ StageData_SO และสั่งเล่นฉากสนทนา Visual Novel (Pre-Stage VN) ก่อนปล่อยศัตรูเวฟแรก
 *      รวมถึงเล่นฉากสนทนาหลังจบด่าน (Post-Stage VN) ก่อนเปิดหน้าสรุปผลชนะ (Stage Summary)
 * ============================================================================ */