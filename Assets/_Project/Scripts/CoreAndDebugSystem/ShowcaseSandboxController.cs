using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

/// <summary>
/// CoreAndDebugSystem: Unified Showcase & Level Design Recording Director (Universal Across ALL Combat Stages).
/// - Single consolidated system (partial class split across ShowcaseSandboxController.cs & ShowcaseSandboxController.LevelDesign.cs).
/// - Auto-bootstrapped via RuntimeInitializeOnLoadMethod(AfterSceneLoad) on EVERY combat/sandbox stage
///   (Shibuya.unity, The Action.unity, ShowcaseSandbox.unity, and any future combat scene; skipped on MainMenu, The Lobby, StageMap).
/// - STRICT NON-GAMEPLAY ISOLATION:
///   1. 100% compiled out in Release builds (#if UNITY_EDITOR || DEVELOPMENT_BUILD).
///   2. Dormant on real campaign stages until explicitly activated via F9 (or F1-F5).
///   3. One-way per-stage taint lock: once opened or any override is used, IsSandboxModeActive stays true until clean scene reload —
///      blocking PlayerPrefs.Save, Star Dust/Core rewards, stage unlocks, upgrades, and real Victory/GameOver transitions.
/// - Tab 1: Combat, Recording & Sandbox Overrides (F9/F1/F2/F3/F4/F5, FOV 45 Story Mode, God/Stam/CD, Char/Module swaps, Enemy Director).
/// - Tab 2: Level Design & Slide Showcase (Zone A/B/5-Lane LineRenderer Visualizers, 5-Lane Funnel Spawner, Twilight <-> Boss Enraged
///   Night + Neon Flicker Lighting, Micro-Flow Beats 1-4, and Cinematic B-Roll Camera Presets + 360 Auto-Orbit).
/// - Strict Unity 6.5 compliance: zero obsolete APIs, zero LINQ, zero GC allocations in Update/LateUpdate.
/// </summary>
[DefaultExecutionOrder(-150)]
public partial class ShowcaseSandboxController : MonoBehaviour
{
    public const string SandboxSceneName = "ShowcaseSandbox";
    private const string ShibuyaSceneName = "Shibuya";
    private const string ActionSceneName = "The Action";

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private static ShowcaseSandboxController activeDirectorInstance;
    private static bool isBootstrapRegistered;
    private static bool isApplicationQuitting;

    // One-way per-stage taint lock: once activated on ANY stage, remains true until a fresh scene loads
    private static bool isStageSessionTainted;
    private static bool isSandboxGodModeInternal;
    private static bool isSandboxInfiniteStaminaInternal;
    private static bool isDirectorWavesSuppressedInternal;
#endif

    /// <summary>
    /// True inside ShowcaseSandbox.unity OR on any combat stage where the Unified Recording Director has been activated
    /// during the current run. Permanently locks Progression, Saves, and Victory until a clean scene reload.
    /// Always compile-time false in Release builds.
    /// </summary>
    public static bool IsSandboxModeActive
    {
        get
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return isStageSessionTainted ||
                string.Equals(SceneManager.GetActiveScene().name, SandboxSceneName, StringComparison.OrdinalIgnoreCase);
#else
            return false;
#endif
        }
    }

    public static bool IsDirectorModeActive => IsSandboxModeActive;

    public static bool IsDirectorWavesSuppressed
    {
        get
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return IsSandboxModeActive && isDirectorWavesSuppressedInternal;
#else
            return false;
#endif
        }
    }

    public static bool IsSandboxGodModeActive
    {
        get
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return IsSandboxModeActive && isSandboxGodModeInternal;
#else
            return false;
#endif
        }
    }

    public static bool IsSandboxInfiniteStaminaActive
    {
        get
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return IsSandboxModeActive && isSandboxInfiniteStaminaInternal;
#else
            return false;
#endif
        }
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [Header("1. Sandbox / Director References (Auto-Resolved Across All Stages)")]
    [Tooltip("Character roster asset used for instant CharacterData_SO hot-swapping.")]
    [SerializeField] private CharacterRoster_SO characterRoster;

    [Tooltip("Default spawn point reference used when spawning enemies or resetting player position.")]
    [SerializeField] private PlayerSpawnPoint playerSpawnPoint;

    [Tooltip("Normal minion enemy prefab (Shibahu) spawned via Director Panel (1x / 4x / 8x / 5-Lane Funnel).")]
    [SerializeField] private GameObject minionEnemyPrefab;

    [Tooltip("Boss enemy prefab (Asuka) spawned via Director Panel & Beat 3.")]
    [SerializeField] private GameObject bossEnemyPrefab;

    [Header("2. Melee Archetype Plug-In Modules (Instant Runtime Swap)")]
    [Tooltip("Base MeleeCombatProfile_SO applied alongside swapped Archetype Modules.")]
    [SerializeField] private MeleeCombatProfile_SO meleeProfileDefault;

    [Tooltip("Fast Striker Archetype Module SO (Momentum & Shadow Counter).")]
    [SerializeField] private MeleeArchetypeModule_SO strikerModule;

    [Tooltip("Heavy Bruiser Archetype Module SO (Poise & Seismic Parry).")]
    [SerializeField] private MeleeArchetypeModule_SO bruiserModule;

    [Tooltip("Parry Specialist Archetype Module SO (Chain Deflect & Riposte).")]
    [SerializeField] private MeleeArchetypeModule_SO parrySpecialistModule;

    [Header("3. Cinematic FreeCam / Story Camera Settings (F3)")]
    [Tooltip("Default FreeCam fly speed (meters/sec). Adjustable live via Mouse Scroll Wheel.")]
    [Min(1f)] [SerializeField] private float freeCamMoveSpeed = 12f;

    [Tooltip("Minimum FreeCam fly speed via Mouse Scroll Wheel.")]
    [Min(0.5f)] [SerializeField] private float freeCamMinSpeed = 1.5f;

    [Tooltip("Maximum FreeCam fly speed via Mouse Scroll Wheel.")]
    [Min(5f)] [SerializeField] private float freeCamMaxSpeed = 50f;

    [Tooltip("Speed multiplier while holding Left Shift in FreeCam.")]
    [Min(1f)] [SerializeField] private float freeCamBoostMultiplier = 2.5f;

    [Tooltip("Mouse look sensitivity in degrees per pixel while flying FreeCam.")]
    [SerializeField] private float freeCamMouseSensitivity = 0.16f;

    [Tooltip("Exponential smoothing responsiveness for cinematic FreeCam movement & rotation.")]
    [Range(4f, 30f)] [SerializeField] private float freeCamSmoothness = 14f;

    [Tooltip("Angular speed (degrees/sec) for the 360 Slow Auto-Orbit B-Roll preset.")]
    [Range(3f, 45f)] [SerializeField] private float autoOrbitDegreesPerSecond = 14f;

    [Header("4. Default Player Overrides (Director Mode Only)")]
    [Tooltip("Start with the F9 Control Panel collapsed so OBS recording begins clean.")]
    [SerializeField] private bool startPanelOpen = false;

    [Tooltip("Enable God Mode (Infinite HP; Parry/Dodge/Guard still trigger normally) when in ShowcaseSandbox.")]
    [SerializeField] private bool sandboxGodMode = true;

    [Tooltip("Enable Infinite Stamina when in ShowcaseSandbox.")]
    [SerializeField] private bool sandboxInfiniteStamina = true;

    [Tooltip("Enable Zero Skill Cooldown by default in ShowcaseSandbox.")]
    [SerializeField] private bool sandboxZeroSkillCooldown = false;

    private static readonly float[] TimeScalePresets = { 1.0f, 0.5f, 0.25f, 0.0f };
    private static readonly RaycastHit[] DirectorGroundHits = new RaycastHit[8];

    private float baseFixedDeltaTime = 0.02f;
    private int currentTimeScalePresetIndex = 0;

    private bool isPanelOpen;
    private int activeTabIndex = 0; // 0 = Tab 1 (Combat & Recording), 1 = Tab 2 (Level Design & Slides)
    private bool isCleanHudHidden;
    private bool isFreeCamActive;
    private bool isStoryFov45Active;
    private bool isEnemyAiFrozen;
    private bool isSmoothCamEnabled = true;
    private bool isAutoOrbitActive;
    private string activeModuleLabelText = "DEFAULT";
    private string currentSceneName = string.Empty;

    // Pre-Director Character Snapshot (restored on scene exit so hot-swaps never leak to Lobby)
    private bool hasSavedPreDirectorCharacter;
    private CharacterData_SO preDirectorCharacterData;
    private int preDirectorCharacterIndex;

    // FreeCam Runtime State
    private Camera freeCam;
    private GameObject freeCamObj;
    private Camera disabledGameplayMainCam;
    private Vector3 freeCamTargetPos;
    private float freeCamTargetYaw;
    private float freeCamTargetPitch;
    private float freeCamCurrentYaw;
    private float freeCamCurrentPitch;
    private float freeCamFov = 60f;
    private float preStoryFov = 60f;
    private float currentFreeCamSpeed;

    // 360 Auto-Orbit Runtime State
    private Vector3 autoOrbitPivot;
    private float autoOrbitRadius = 22f;
    private float autoOrbitHeight = 11f;
    private float autoOrbitAngleDeg;

    // Single-Frame Step State (when frozen at 0.0x)
    private Coroutine singleFrameStepCoroutine;

    // Spawned Director Enemies Tracking (Zero-GC reuse)
    private readonly List<GameObject> spawnedSandboxEnemies = new List<GameObject>(32);

    // Runtime uGUI 2-Tab Director Panel (Completely Separate from BattleHUD Pause/Settings)
    private Canvas sandboxCanvas;
    private GameObject panelRoot;
    private GameObject miniHintBadge;
    private TextMeshProUGUI miniHintBadgeLabel;
    private TextMeshProUGUI panelSubtitleLabel;
    private TextMeshProUGUI telemetryLabel;
    private GameObject tab1ContentRoot;
    private GameObject tab2ContentRoot;
    private Image tab1ButtonBg;
    private Image tab2ButtonBg;

    // Tab 1 UI References
    private Slider timeScaleSlider;
    private TextMeshProUGUI timeScaleLabel;
    private TextMeshProUGUI freeCamButtonLabel;
    private TextMeshProUGUI storyFovButtonLabel;
    private TextMeshProUGUI cleanHudButtonLabel;
    private TextMeshProUGUI wavesButtonLabel;
    private TextMeshProUGUI freezeAiButtonLabel;
    private TextMeshProUGUI godModeButtonLabel;
    private TextMeshProUGUI infStaminaButtonLabel;
    private TextMeshProUGUI zeroCdButtonLabel;
    private TextMeshProUGUI activeModuleReadout;
    private TextMeshProUGUI statusFooterLabel;

    // Cached state trackers for Zero-GC UI updates
    private int lastDisplayedTimeScalePct = -1;
    private int lastDisplayedSpeedTenths = -1;
    private int lastTelemetryPosX = int.MinValue;
    private int lastTelemetryPosY = int.MinValue;
    private int lastTelemetryPosZ = int.MinValue;
    private int lastTelemetryEnemyCount = -1;
    private float nextOverrideTickUnscaledTime;
    private float nextTelemetryTickUnscaledTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        if (isBootstrapRegistered)
        {
            SceneManager.sceneLoaded -= OnAnySceneLoadedGlobal;
            isBootstrapRegistered = false;
        }
        activeDirectorInstance = null;
        isApplicationQuitting = false;
        isStageSessionTainted = false;
        isSandboxGodModeInternal = false;
        isSandboxInfiniteStaminaInternal = false;
        isDirectorWavesSuppressedInternal = false;
        ResetLevelDesignStatics();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoBootstrapUniversalDirector()
    {
        if (isApplicationQuitting) return;

        if (!isBootstrapRegistered)
        {
            SceneManager.sceneLoaded += OnAnySceneLoadedGlobal;
            isBootstrapRegistered = true;
        }

        EnsureDirectorExistsForScene(SceneManager.GetActiveScene());
    }

    private static void OnAnySceneLoadedGlobal(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || isApplicationQuitting) return;
        EnsureDirectorExistsForScene(scene);
    }

    private static bool IsNonCombatSceneName(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName)) return true;
        return string.Equals(sceneName, "MainMenu", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sceneName, "The Lobby", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sceneName, "StageMap", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sceneName, "chaBUild", StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureDirectorExistsForScene(Scene scene)
    {
        if (!scene.IsValid() || isApplicationQuitting) return;

        bool isSandboxOrCombat = string.Equals(scene.name, SandboxSceneName, StringComparison.OrdinalIgnoreCase)
            || (!IsNonCombatSceneName(scene.name) && CursorFocusService.IsCombatScene);

        if (activeDirectorInstance == null)
        {
            ShowcaseSandboxController existing = FindAnyObjectByType<ShowcaseSandboxController>();
            if (existing != null)
            {
                activeDirectorInstance = existing;
            }
            else if (isSandboxOrCombat)
            {
                GameObject host = new GameObject("[UnifiedShowcaseDirector]");
                activeDirectorInstance = host.AddComponent<ShowcaseSandboxController>();
            }
        }

        if (activeDirectorInstance != null)
        {
            activeDirectorInstance.BindToScene(scene);
        }
    }

    private void Awake()
    {
        if (activeDirectorInstance != null && activeDirectorInstance != this)
        {
            activeDirectorInstance.AdoptSerializedReferencesFrom(this);
            Destroy(gameObject);
            return;
        }

        activeDirectorInstance = this;
        if (transform.parent != null)
        {
            transform.SetParent(null, false);
        }
        DontDestroyOnLoad(gameObject);

        baseFixedDeltaTime = Time.fixedDeltaTime > 0.0001f ? Time.fixedDeltaTime : 0.02f;
        currentFreeCamSpeed = Mathf.Clamp(freeCamMoveSpeed, freeCamMinSpeed, freeCamMaxSpeed);

        BindToScene(SceneManager.GetActiveScene());
    }

    private void OnApplicationQuit()
    {
        isApplicationQuitting = true;
    }

    private void OnDestroy()
    {
        if (activeDirectorInstance != this) return;

        RestoreCleanGameplayState(resetTaint: true);
        CleanupLevelDesignVisualizersAndLighting();

        if (freeCamObj != null)
        {
            Destroy(freeCamObj);
            freeCamObj = null;
        }
        if (sandboxCanvas != null)
        {
            Destroy(sandboxCanvas.gameObject);
            sandboxCanvas = null;
        }

        activeDirectorInstance = null;
    }

    private void AdoptSerializedReferencesFrom(ShowcaseSandboxController sceneController)
    {
        if (sceneController == null) return;

        if (sceneController.characterRoster != null) characterRoster = sceneController.characterRoster;
        if (sceneController.playerSpawnPoint != null) playerSpawnPoint = sceneController.playerSpawnPoint;
        if (sceneController.minionEnemyPrefab != null) minionEnemyPrefab = sceneController.minionEnemyPrefab;
        if (sceneController.bossEnemyPrefab != null) bossEnemyPrefab = sceneController.bossEnemyPrefab;
        if (sceneController.meleeProfileDefault != null) meleeProfileDefault = sceneController.meleeProfileDefault;
        if (sceneController.strikerModule != null) strikerModule = sceneController.strikerModule;
        if (sceneController.bruiserModule != null) bruiserModule = sceneController.bruiserModule;
        if (sceneController.parrySpecialistModule != null) parrySpecialistModule = sceneController.parrySpecialistModule;
    }

    private void BindToScene(Scene scene)
    {
        if (!scene.IsValid()) return;

        RestorePreDirectorCharacterIfNeeded();
        CleanupLevelDesignVisualizersAndLighting();
        RestoreCleanGameplayState(resetTaint: true);

        currentSceneName = scene.name;
        spawnedSandboxEnemies.Clear();

        bool isSandboxScene = string.Equals(currentSceneName, SandboxSceneName, StringComparison.OrdinalIgnoreCase);
        bool isCombatStage = isSandboxScene || (!IsNonCombatSceneName(currentSceneName) && CursorFocusService.IsCombatScene);

        if (!isCombatStage)
        {
            if (sandboxCanvas != null) sandboxCanvas.enabled = false;
            if (panelRoot != null) panelRoot.SetActive(false);
            if (miniHintBadge != null) miniHintBadge.SetActive(false);
            return;
        }

        ResolveStageReferences();
        InitializeLevelDesignStageContext();

        if (sandboxCanvas == null)
        {
            BuildUnifiedDirectorPanelUI();
        }
        else
        {
            sandboxCanvas.enabled = true;
        }

        if (isSandboxScene)
        {
            ActivateDirectorModeForCurrentStage(openPanel: startPanelOpen, enableDefaultOverrides: true);
        }
        else
        {
            // Real campaign stages (Shibuya.unity, The Action.unity, future combat stages) start 100% PURE REAL GAMEPLAY.
            isStageSessionTainted = false;
            sandboxGodMode = false;
            sandboxInfiniteStamina = false;
            sandboxZeroSkillCooldown = false;
            isSandboxGodModeInternal = false;
            isSandboxInfiniteStaminaInternal = false;
            isDirectorWavesSuppressedInternal = false;
            isPanelOpen = false;
            isCleanHudHidden = false;

            if (panelRoot != null) panelRoot.SetActive(false);
            if (miniHintBadge != null) miniHintBadge.SetActive(false);
            SyncAllToggleLabels();
        }
    }

    private void RestoreCleanGameplayState(bool resetTaint)
    {
        if (singleFrameStepCoroutine != null)
        {
            StopCoroutine(singleFrameStepCoroutine);
            singleFrameStepCoroutine = null;
        }

        isAutoOrbitActive = false;

        if (isFreeCamActive)
        {
            SetFreeCamActive(false);
        }

        if (isCleanHudHidden)
        {
            SetCleanHudHidden(false);
        }

        isPanelOpen = false;
        isStoryFov45Active = false;
        isEnemyAiFrozen = false;
        Time.timeScale = 1.0f;
        Time.fixedDeltaTime = baseFixedDeltaTime;
        PlayerLockOn.SuppressReticleForRecording = false;
        EnemyController.GlobalFreezeAI = false;
        CursorFocusService.SetFreeCamState(false);
        CursorFocusService.SetDebugOverlayState(false);

        if (resetTaint)
        {
            isStageSessionTainted = false;
            isSandboxGodModeInternal = false;
            isSandboxInfiniteStaminaInternal = false;
            isDirectorWavesSuppressedInternal = false;
        }
    }

    private void ResolveStageReferences()
    {
        if (characterRoster == null)
        {
            characterRoster = CharacterRoster_SO.LoadDefault();
        }

        playerSpawnPoint = FindAnyObjectByType<PlayerSpawnPoint>();

        WaveSpawner waveSpawner = FindAnyObjectByType<WaveSpawner>();
        if (waveSpawner != null)
        {
            if (minionEnemyPrefab == null && waveSpawner.NormalEnemyPrefab != null)
                minionEnemyPrefab = waveSpawner.NormalEnemyPrefab;
            if (bossEnemyPrefab == null && waveSpawner.EliteEnemyPrefab != null)
                bossEnemyPrefab = waveSpawner.EliteEnemyPrefab;
        }

        if (characterRoster != null && characterRoster.characters != null)
        {
            for (int i = 0; i < characterRoster.characters.Length; i++)
            {
                CharacterData_SO data = characterRoster.characters[i];
                if (data == null) continue;
                if (meleeProfileDefault == null && data.meleeProfile != null)
                    meleeProfileDefault = data.meleeProfile;
                if (strikerModule == null && data.meleeArchetypeModule is StrikerModule_SO sm)
                    strikerModule = sm;
                if (bruiserModule == null && data.meleeArchetypeModule is HeavyBruiserModule_SO bm)
                    bruiserModule = bm;
                if (parrySpecialistModule == null && data.meleeArchetypeModule is ParrySpecialistModule_SO pm)
                    parrySpecialistModule = pm;
            }
        }

#if UNITY_EDITOR
        if (minionEnemyPrefab == null)
            minionEnemyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Shibahu_skechfab.prefab");
        if (bossEnemyPrefab == null)
            bossEnemyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Asuka.prefab");
        if (meleeProfileDefault == null)
            meleeProfileDefault = AssetDatabase.LoadAssetAtPath<MeleeCombatProfile_SO>("Assets/_Project/Data/Combat/MeleeProfile_Default.asset");
        if (strikerModule == null)
            strikerModule = AssetDatabase.LoadAssetAtPath<MeleeArchetypeModule_SO>("Assets/_Project/Data/Combat/ArchetypeModule_FastStriker.asset");
        if (bruiserModule == null)
            bruiserModule = AssetDatabase.LoadAssetAtPath<MeleeArchetypeModule_SO>("Assets/_Project/Data/Combat/ArchetypeModule_HeavyBruiser.asset");
        if (parrySpecialistModule == null)
            parrySpecialistModule = AssetDatabase.LoadAssetAtPath<MeleeArchetypeModule_SO>("Assets/_Project/Data/Combat/ArchetypeModule_ParrySpecialist.asset");
#endif
    }

    /// <summary>
    /// One-way activation of the Unified Showcase Director for the current stage run.
    /// Permanently locks Progression, Saves, and Victory until a clean scene reload.
    /// </summary>
    private void ActivateDirectorModeForCurrentStage(bool openPanel, bool enableDefaultOverrides)
    {
        if (!isStageSessionTainted)
        {
            SnapshotPreDirectorCharacter();
            isStageSessionTainted = true;

            isDirectorWavesSuppressedInternal = true;
            WaveSpawner waveSpawner = FindAnyObjectByType<WaveSpawner>();
            if (waveSpawner != null)
            {
                waveSpawner.SuppressCampaignSpawningForDirector();
            }

            if (VNManager.Instance != null && VNManager.Instance.IsPlayingVN)
            {
                VNManager.Instance.ForceCancelDialogue();
            }

            if (enableDefaultOverrides)
            {
                sandboxGodMode = true;
                sandboxInfiniteStamina = true;
                isSandboxGodModeInternal = true;
                isSandboxInfiniteStaminaInternal = true;
            }
            else
            {
                isSandboxGodModeInternal = sandboxGodMode;
                isSandboxInfiniteStaminaInternal = sandboxInfiniteStamina;
            }

            Debug.Log(
                $"<color=yellow>[UnifiedShowcaseDirector]</color> Director Mode ACTIVATED on '{currentSceneName}'. " +
                $"PlayerPrefs.Save, Rewards & Victory are PERMANENTLY LOCKED until this stage is reloaded.");
        }

        if (sandboxCanvas != null)
        {
            sandboxCanvas.enabled = !isCleanHudHidden;
        }

        SyncAllToggleLabels();
        SetPanelOpen(openPanel);
        ApplyTimeScale(Time.timeScale, syncSlider: true);
    }

    private void SnapshotPreDirectorCharacter()
    {
        if (hasSavedPreDirectorCharacter || GameProgressionManager.Instance == null) return;
        hasSavedPreDirectorCharacter = true;
        preDirectorCharacterData = GameProgressionManager.Instance.ActiveCharacterData;
        preDirectorCharacterIndex = GameProgressionManager.Instance.SelectedCharacterIndex;
    }

    private void RestorePreDirectorCharacterIfNeeded()
    {
        if (!hasSavedPreDirectorCharacter) return;
        hasSavedPreDirectorCharacter = false;
        if (GameProgressionManager.Instance != null && preDirectorCharacterData != null)
        {
            bool prevTaint = isStageSessionTainted;
            isStageSessionTainted = true;
            GameProgressionManager.Instance.SetActiveCharacterData(preDirectorCharacterData, preDirectorCharacterIndex);
            isStageSessionTainted = prevTaint;
        }
        preDirectorCharacterData = null;
    }

    private void Update()
    {
        if (isApplicationQuitting) return;
        if (IsNonCombatSceneName(currentSceneName)) return;

        Keyboard kb = Keyboard.current;
        if (kb != null)
        {
            // F9: Toggle Unified Showcase Panel (unlocks cursor when open; re-locks cleanly when closed)
            if (kb.f9Key.wasPressedThisFrame)
            {
                if (!isStageSessionTainted)
                {
                    ActivateDirectorModeForCurrentStage(openPanel: true, enableDefaultOverrides: false);
                }
                else if (isCleanHudHidden)
                {
                    SetCleanHudHidden(false);
                    SetPanelOpen(true);
                }
                else
                {
                    SetPanelOpen(!isPanelOpen);
                }
            }

            // F1: Clean HUD Toggle (BattleHUD, Boss HP, Lock-On Reticle, Visualizers, and Director Panel)
            if (kb.f1Key.wasPressedThisFrame)
            {
                if (!isStageSessionTainted)
                    ActivateDirectorModeForCurrentStage(openPanel: false, enableDefaultOverrides: false);
                SetCleanHudHidden(!isCleanHudHidden);
            }

            // F2: Cycle Time-Scale / Slow-Mo (1.0x -> 0.5x -> 0.25x -> 0.0x Freeze Frame)
            if (kb.f2Key.wasPressedThisFrame)
            {
                if (!isStageSessionTainted)
                    ActivateDirectorModeForCurrentStage(openPanel: false, enableDefaultOverrides: false);
                CycleTimeScalePreset();
            }

            // F3: Toggle FreeCam / Story Camera
            if (kb.f3Key.wasPressedThisFrame)
            {
                if (!isStageSessionTainted)
                    ActivateDirectorModeForCurrentStage(openPanel: false, enableDefaultOverrides: false);
                SetFreeCamActive(!isFreeCamActive);
            }

            // F4: Force Nearest Enemy Gold Parryable Attack
            if (kb.f4Key.wasPressedThisFrame)
            {
                if (!isStageSessionTainted)
                    ActivateDirectorModeForCurrentStage(openPanel: false, enableDefaultOverrides: false);
                ForceNearestEnemyAttack(unblockableCrimson: false);
            }

            // F5: Force Nearest Enemy Crimson Unblockable Attack
            if (kb.f5Key.wasPressedThisFrame)
            {
                if (!isStageSessionTainted)
                    ActivateDirectorModeForCurrentStage(openPanel: false, enableDefaultOverrides: false);
                ForceNearestEnemyAttack(unblockableCrimson: true);
            }

            // F6: Teleport Player to FreeCam gaze/floor point while in FreeCam
            if (kb.f6Key.wasPressedThisFrame && isStageSessionTainted && isFreeCamActive)
            {
                TeleportPlayerToFreeCam();
            }
        }

        if (!isStageSessionTainted) return;

        // Zero-GC Phase Lighting Escalation & Neon Flicker tick
        TickPhaseLightingEscalation(Time.unscaledDeltaTime);

        // Throttled Zero-GC Player Override tick (10 Hz)
        if (Time.unscaledTime >= nextOverrideTickUnscaledTime)
        {
            nextOverrideTickUnscaledTime = Time.unscaledTime + 0.10f;
            TickSandboxPlayerOverrides();
        }

        // Throttled Zero-GC Telemetry refresh (4 Hz, only while panel is open)
        if (isPanelOpen && !isCleanHudHidden && Time.unscaledTime >= nextTelemetryTickUnscaledTime)
        {
            nextTelemetryTickUnscaledTime = Time.unscaledTime + 0.25f;
            RefreshTelemetryReadout();
        }
    }

    private void LateUpdate()
    {
        if (isFreeCamActive && freeCam != null)
        {
            UpdateFreeCamMovement();
        }
    }

    // =========================================================================
    // TAB 1 — RECORDING, TIME-SCALE & FREECAM / STORY CAMERA (F1 / F2 / F3 / F9)
    // =========================================================================

    public void SelectTab(int tabIndex)
    {
        activeTabIndex = tabIndex == 1 ? 1 : 0;
        if (tab1ContentRoot != null) tab1ContentRoot.SetActive(activeTabIndex == 0);
        if (tab2ContentRoot != null) tab2ContentRoot.SetActive(activeTabIndex == 1);

        if (tab1ButtonBg != null)
            tab1ButtonBg.color = activeTabIndex == 0 ? new Color(0.20f, 0.42f, 0.58f, 1f) : new Color(0.12f, 0.16f, 0.24f, 1f);
        if (tab2ButtonBg != null)
            tab2ButtonBg.color = activeTabIndex == 1 ? new Color(0.46f, 0.26f, 0.56f, 1f) : new Color(0.12f, 0.16f, 0.24f, 1f);
    }

    public void SetPanelOpen(bool open)
    {
        isPanelOpen = open;
        if (panelRoot != null)
        {
            panelRoot.SetActive(isStageSessionTainted && open && !isCleanHudHidden);
        }
        if (miniHintBadge != null)
        {
            miniHintBadge.SetActive(isStageSessionTainted && !open && !isCleanHudHidden);
        }

        CursorFocusService.SetDebugOverlayState(open && isStageSessionTainted);

        if (open && isStageSessionTainted)
        {
            RefreshTelemetryReadout(force: true);
        }
    }

    public void SetCleanHudHidden(bool hidden)
    {
        isCleanHudHidden = hidden;

        if (hidden && isPanelOpen)
        {
            isPanelOpen = false;
            CursorFocusService.SetDebugOverlayState(false);
        }

        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SetHudVisibilityForRecording(!hidden);
        }

        PlayerLockOn.SuppressReticleForRecording = hidden;
        SetLevelDesignOverlaysHiddenByCleanHud(hidden);

        if (sandboxCanvas != null)
        {
            sandboxCanvas.enabled = !hidden && isStageSessionTainted;
        }
        if (panelRoot != null)
        {
            panelRoot.SetActive(!hidden && isPanelOpen && isStageSessionTainted);
        }
        if (miniHintBadge != null)
        {
            miniHintBadge.SetActive(!hidden && !isPanelOpen && isStageSessionTainted);
        }

        SyncAllToggleLabels();
    }

    public void CycleTimeScalePreset()
    {
        currentTimeScalePresetIndex = (currentTimeScalePresetIndex + 1) % TimeScalePresets.Length;
        ApplyTimeScale(TimeScalePresets[currentTimeScalePresetIndex], syncSlider: true);
    }

    public void ApplyTimeScale(float scale, bool syncSlider)
    {
        float clamped = Mathf.Clamp(scale, 0f, 1.0f);
        Time.timeScale = clamped;
        Time.fixedDeltaTime = baseFixedDeltaTime * Mathf.Max(0.02f, clamped);

        for (int i = 0; i < TimeScalePresets.Length; i++)
        {
            if (Mathf.Abs(TimeScalePresets[i] - clamped) < 0.02f)
            {
                currentTimeScalePresetIndex = i;
                break;
            }
        }

        if (syncSlider && timeScaleSlider != null)
        {
            timeScaleSlider.SetValueWithoutNotify(clamped);
        }

        int pct = Mathf.RoundToInt(clamped * 100f);
        if (pct != lastDisplayedTimeScalePct && timeScaleLabel != null)
        {
            lastDisplayedTimeScalePct = pct;
            if (pct == 0)
                timeScaleLabel.text = "TIME SCALE [F2]: 0.00x (FREEZE)";
            else if (pct == 25)
                timeScaleLabel.text = "TIME SCALE [F2]: 0.25x (CINEMATIC)";
            else if (pct == 50)
                timeScaleLabel.text = "TIME SCALE [F2]: 0.50x (SLOW-MO)";
            else if (pct == 100)
                timeScaleLabel.text = "TIME SCALE [F2]: 1.00x (NORMAL)";
            else
                timeScaleLabel.text = $"TIME SCALE [F2]: {clamped:F2}x";
        }
    }

    public void StepSingleFrame()
    {
        if (singleFrameStepCoroutine != null)
        {
            StopCoroutine(singleFrameStepCoroutine);
        }
        singleFrameStepCoroutine = StartCoroutine(SingleFrameStepRoutine());
    }

    private IEnumerator SingleFrameStepRoutine()
    {
        Time.timeScale = 1.0f;
        Time.fixedDeltaTime = baseFixedDeltaTime;
        yield return null;
        ApplyTimeScale(0.0f, syncSlider: true);
        singleFrameStepCoroutine = null;
    }

    public void SetFreeCamActive(bool active)
    {
        if (isFreeCamActive == active) return;
        isFreeCamActive = active;
        isAutoOrbitActive = false;

        if (active)
        {
            EnterFreeCamMode();
        }
        else
        {
            ExitFreeCamMode();
        }

        SyncAllToggleLabels();
        RefreshFooterText(force: true);
    }

    public void ToggleStoryFov45Mode()
    {
        if (!isFreeCamActive)
        {
            SetFreeCamActive(true);
        }

        isStoryFov45Active = !isStoryFov45Active;
        if (isStoryFov45Active)
        {
            preStoryFov = freeCamFov > 10f ? freeCamFov : 60f;
            SetFreeCamFovInternal(45f);
        }
        else
        {
            SetFreeCamFovInternal(preStoryFov > 10f ? preStoryFov : 60f);
        }

        SyncAllToggleLabels();
    }

    private void SetFreeCamFovInternal(float fov)
    {
        freeCamFov = Mathf.Clamp(fov, 25f, 95f);
        if (freeCam != null)
        {
            freeCam.fieldOfView = freeCamFov;
        }
        isStoryFov45Active = Mathf.Abs(freeCamFov - 45f) < 0.5f;
    }

    private void EnterFreeCamMode()
    {
        EnsureFreeCamCreated();

        Camera sourceCam = (PersistentPlayerCameraRig.Instance != null && PersistentPlayerCameraRig.Instance.MainCamera != null)
            ? PersistentPlayerCameraRig.Instance.MainCamera
            : Camera.main;

        if (sourceCam != null && sourceCam != freeCam)
        {
            freeCamObj.transform.SetPositionAndRotation(sourceCam.transform.position, sourceCam.transform.rotation);
            freeCamFov = isStoryFov45Active ? 45f : sourceCam.fieldOfView;
            preStoryFov = sourceCam.fieldOfView;
            freeCam.fieldOfView = freeCamFov;
            freeCam.nearClipPlane = sourceCam.nearClipPlane;
            freeCam.farClipPlane = sourceCam.farClipPlane;
            freeCam.clearFlags = sourceCam.clearFlags;
            freeCam.backgroundColor = sourceCam.backgroundColor;

            UniversalAdditionalCameraData srcData = sourceCam.GetComponent<UniversalAdditionalCameraData>();
            UniversalAdditionalCameraData dstData = freeCam.GetComponent<UniversalAdditionalCameraData>();
            if (srcData != null && dstData != null)
            {
                dstData.renderPostProcessing = srcData.renderPostProcessing;
                dstData.antialiasing = srcData.antialiasing;
                dstData.antialiasingQuality = srcData.antialiasingQuality;
            }

            disabledGameplayMainCam = sourceCam;
            disabledGameplayMainCam.enabled = false;
        }
        else
        {
            GameObject player = StagePlayerSpawner.CurrentPlayer;
            Vector3 fallbackPos = player != null
                ? player.transform.position + Vector3.up * 2.0f - player.transform.forward * 4.5f
                : new Vector3(0f, 2.5f, -7f);
            freeCamObj.transform.position = fallbackPos;
            if (player != null)
            {
                freeCamObj.transform.LookAt(player.transform.position + Vector3.up * 1.2f);
            }
        }

        SyncFreeCamAnglesFromTransform();
        freeCamObj.SetActive(true);
        freeCam.enabled = true;

        CursorFocusService.SetFreeCamState(true);
    }

    private void SyncFreeCamAnglesFromTransform()
    {
        if (freeCamObj == null) return;
        Vector3 euler = freeCamObj.transform.eulerAngles;
        freeCamTargetPos = freeCamObj.transform.position;
        freeCamTargetYaw = euler.y;
        freeCamTargetPitch = euler.x > 180f ? euler.x - 360f : euler.x;
        freeCamTargetPitch = Mathf.Clamp(freeCamTargetPitch, -89f, 89f);
        freeCamCurrentYaw = freeCamTargetYaw;
        freeCamCurrentPitch = freeCamTargetPitch;
    }

    private void ExitFreeCamMode()
    {
        if (freeCam != null)
        {
            freeCam.enabled = false;
        }
        if (freeCamObj != null)
        {
            freeCamObj.SetActive(false);
        }

        if (disabledGameplayMainCam != null)
        {
            disabledGameplayMainCam.enabled = true;
            disabledGameplayMainCam = null;
        }
        else if (PersistentPlayerCameraRig.Instance != null && PersistentPlayerCameraRig.Instance.MainCamera != null)
        {
            PersistentPlayerCameraRig.Instance.MainCamera.enabled = true;
        }

        CursorFocusService.SetFreeCamState(false);

        if (StagePlayerSpawner.CurrentPlayer != null && PersistentPlayerCameraRig.Instance != null)
        {
            PersistentPlayerCameraRig.Instance.EnsureBoundToPlayer(StagePlayerSpawner.CurrentPlayer.transform);
        }
    }

    private void EnsureFreeCamCreated()
    {
        if (freeCamObj != null && freeCam != null) return;

        freeCamObj = new GameObject("[UnifiedDirector_FreeCam]");
        DontDestroyOnLoad(freeCamObj);
        freeCamObj.tag = "Untagged";
        freeCam = freeCamObj.AddComponent<Camera>();
        freeCam.depth = 5f;
        UniversalAdditionalCameraData urpData = freeCamObj.AddComponent<UniversalAdditionalCameraData>();
        urpData.renderPostProcessing = true;
        freeCamObj.SetActive(false);
    }

    private void UpdateFreeCamMovement()
    {
        float unscaledDt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        Transform camTr = freeCamObj.transform;
        Keyboard kb = Keyboard.current;
        Mouse mouse = Mouse.current;

        // 360 Slow Auto-Orbit B-Roll mode (cancels cleanly if WASD is pressed)
        if (isAutoOrbitActive)
        {
            if (kb != null && (kb.wKey.isPressed || kb.sKey.isPressed || kb.aKey.isPressed || kb.dKey.isPressed))
            {
                isAutoOrbitActive = false;
                SyncFreeCamAnglesFromTransform();
                SyncAllToggleLabels();
            }
            else
            {
                autoOrbitAngleDeg = (autoOrbitAngleDeg + autoOrbitDegreesPerSecond * unscaledDt) % 360f;
                float rad = autoOrbitAngleDeg * Mathf.Deg2Rad;
                Vector3 orbitPos = new Vector3(
                    autoOrbitPivot.x + Mathf.Cos(rad) * autoOrbitRadius,
                    autoOrbitPivot.y + autoOrbitHeight,
                    autoOrbitPivot.z + Mathf.Sin(rad) * autoOrbitRadius);
                Vector3 lookDir = (autoOrbitPivot + Vector3.up * 1.4f) - orbitPos;
                if (lookDir.sqrMagnitude > 0.001f)
                {
                    camTr.SetPositionAndRotation(orbitPos, Quaternion.LookRotation(lookDir.normalized, Vector3.up));
                }
                return;
            }
        }

        if (mouse != null)
        {
            float scrollY = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scrollY) > 0.01f)
            {
                float step = scrollY > 0f ? 1.15f : (1f / 1.15f);
                currentFreeCamSpeed = Mathf.Clamp(currentFreeCamSpeed * step, freeCamMinSpeed, freeCamMaxSpeed);
                RefreshFooterText(force: false);
            }

            bool canLook = (Cursor.lockState == CursorLockMode.Locked) || mouse.rightButton.isPressed;
            if (canLook && CursorFocusService.IsApplicationFocused)
            {
                Vector2 delta = mouse.delta.ReadValue();
                if (delta.sqrMagnitude > 0.0001f)
                {
                    freeCamTargetYaw += delta.x * freeCamMouseSensitivity;
                    freeCamTargetPitch = Mathf.Clamp(freeCamTargetPitch - (delta.y * freeCamMouseSensitivity), -89f, 89f);
                }
            }
        }

        if (kb != null)
        {
            float moveX = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
            float moveZ = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
            float moveY = (kb.eKey.isPressed ? 1f : 0f) - (kb.qKey.isPressed ? 1f : 0f);

            if (Mathf.Abs(moveX) > 0.001f || Mathf.Abs(moveZ) > 0.001f || Mathf.Abs(moveY) > 0.001f)
            {
                Quaternion targetRot = Quaternion.Euler(freeCamTargetPitch, freeCamTargetYaw, 0f);
                Vector3 fwd = targetRot * Vector3.forward;
                Vector3 right = targetRot * Vector3.right;
                Vector3 moveDir = (fwd * moveZ) + (right * moveX) + (Vector3.up * moveY);
                if (moveDir.sqrMagnitude > 1f) moveDir.Normalize();

                float speed = currentFreeCamSpeed * (kb.leftShiftKey.isPressed ? freeCamBoostMultiplier : 1f);
                freeCamTargetPos += moveDir * (speed * unscaledDt);
            }
        }

        if (isSmoothCamEnabled)
        {
            float t = 1f - Mathf.Exp(-freeCamSmoothness * unscaledDt);
            freeCamCurrentYaw = Mathf.LerpAngle(freeCamCurrentYaw, freeCamTargetYaw, t);
            freeCamCurrentPitch = Mathf.Lerp(freeCamCurrentPitch, freeCamTargetPitch, t);
            camTr.position = Vector3.Lerp(camTr.position, freeCamTargetPos, t);
            camTr.rotation = Quaternion.Euler(freeCamCurrentPitch, freeCamCurrentYaw, 0f);
        }
        else
        {
            freeCamCurrentYaw = freeCamTargetYaw;
            freeCamCurrentPitch = freeCamTargetPitch;
            camTr.SetPositionAndRotation(freeCamTargetPos, Quaternion.Euler(freeCamTargetPitch, freeCamTargetYaw, 0f));
        }
    }

    public void TeleportPlayerToFreeCam()
    {
        GameObject player = StagePlayerSpawner.CurrentPlayer;
        if (player == null || freeCamObj == null) return;

        Transform camTr = freeCamObj.transform;
        Vector3 targetPos = camTr.position + camTr.forward * 2.5f;

        int mask = ~LayerMask.GetMask("Player", "Enemy", "Ignore Raycast", "UI");
        if (TryFindClosestEnvironmentHit(camTr.position, camTr.forward, 45f, mask, out RaycastHit aimHit))
        {
            targetPos = aimHit.point + Vector3.up * 0.08f;
        }
        else if (TryFindClosestEnvironmentHit(camTr.position + Vector3.up * 1.0f, Vector3.down, 45f, mask, out RaycastHit downHit))
        {
            targetPos = downHit.point + Vector3.up * 0.08f;
        }

        if (ArenaPlayableBounds.ActiveBounds != null)
        {
            targetPos = ArenaPlayableBounds.ActiveBounds.ClampPositionXZ(targetPos, out _);
        }

        Vector3 lookTarget = targetPos + new Vector3(camTr.forward.x, 0f, camTr.forward.z).normalized * 3f;
        if (player.TryGetComponent<PlayerMovement>(out var pm))
        {
            pm.WarpToPositionAndLookAt(targetPos, lookTarget);
        }
        else
        {
            player.transform.position = targetPos;
        }
    }

    public void ToggleCampaignWavesSuppressed()
    {
        isDirectorWavesSuppressedInternal = !isDirectorWavesSuppressedInternal;
        WaveSpawner spawner = FindAnyObjectByType<WaveSpawner>();
        if (spawner != null)
        {
            if (isDirectorWavesSuppressedInternal)
                spawner.SuppressCampaignSpawningForDirector();
            else
                spawner.ResumeCampaignSpawningForDirector();
        }
        SyncAllToggleLabels();
    }

    public void LoadStageSceneClean(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName)) return;

        RestorePreDirectorCharacterIfNeeded();
        CleanupLevelDesignVisualizersAndLighting();
        RestoreCleanGameplayState(resetTaint: true);

        if (Application.CanStreamedLevelBeLoaded(sceneName))
        {
            SceneManager.LoadScene(sceneName);
            return;
        }

#if UNITY_EDITOR
        string editorScenePath = $"Assets/_Project/Scenes/{sceneName}.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(editorScenePath) != null)
        {
            EditorSceneManager.LoadSceneInPlayMode(editorScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            return;
        }
#endif

        Debug.LogWarning($"[UnifiedShowcaseDirector] Scene '{sceneName}' is not available in Build Settings.");
    }

    // =========================================================================
    // TAB 1 — LIVE COMBAT TWEAKER & ENEMY DIRECTOR
    // =========================================================================

    public void ToggleSandboxGodMode()
    {
        if (!isStageSessionTainted) return;
        sandboxGodMode = !sandboxGodMode;
        isSandboxGodModeInternal = sandboxGodMode;
        SyncAllToggleLabels();
        if (sandboxGodMode) TickSandboxPlayerOverrides();
    }

    public void ToggleSandboxInfiniteStamina()
    {
        if (!isStageSessionTainted) return;
        sandboxInfiniteStamina = !sandboxInfiniteStamina;
        isSandboxInfiniteStaminaInternal = sandboxInfiniteStamina;
        SyncAllToggleLabels();
        if (sandboxInfiniteStamina) TickSandboxPlayerOverrides();
    }

    public void ToggleSandboxZeroSkillCooldown()
    {
        if (!isStageSessionTainted) return;
        sandboxZeroSkillCooldown = !sandboxZeroSkillCooldown;
        SyncAllToggleLabels();
        if (sandboxZeroSkillCooldown) TickSandboxPlayerOverrides();
    }

    public void SwapCharacterByIndex(int rosterIndex)
    {
        if (!isStageSessionTainted) return;
        if (characterRoster == null || characterRoster.characters == null || characterRoster.characters.Length == 0)
            return;

        int clampedIdx = Mathf.Clamp(rosterIndex, 0, characterRoster.characters.Length - 1);
        CharacterData_SO targetData = characterRoster.characters[clampedIdx];
        if (targetData == null) return;

        Vector3 spawnPos = playerSpawnPoint != null ? playerSpawnPoint.transform.position : Vector3.zero;
        Quaternion spawnRot = playerSpawnPoint != null ? playerSpawnPoint.transform.rotation : Quaternion.identity;

        GameObject oldPlayer = StagePlayerSpawner.CurrentPlayer;
        if (oldPlayer != null)
        {
            spawnPos = oldPlayer.transform.position;
            spawnRot = oldPlayer.transform.rotation;
        }

        if (GameProgressionManager.Instance != null)
        {
            GameProgressionManager.Instance.SetActiveCharacterData(targetData, clampedIdx);
        }

        if (playerSpawnPoint != null)
        {
            playerSpawnPoint.transform.SetPositionAndRotation(spawnPos, spawnRot);
        }

        if (oldPlayer != null)
        {
            oldPlayer.tag = "Untagged";
            oldPlayer.SetActive(false);
            Destroy(oldPlayer);
        }

        StagePlayerSpawner oldSpawner = StagePlayerSpawner.ActiveInstance != null
            ? StagePlayerSpawner.ActiveInstance
            : FindAnyObjectByType<StagePlayerSpawner>();

        if (oldSpawner != null)
        {
            Destroy(oldSpawner.gameObject);
        }

        GameObject spawnerHost = new GameObject("[StagePlayerSpawner_DirectorSwap]");
        spawnerHost.transform.SetPositionAndRotation(spawnPos, spawnRot);
        StagePlayerSpawner newSpawner = spawnerHost.AddComponent<StagePlayerSpawner>();
        if (StagePlayerSpawner.CurrentPlayer == null || StagePlayerSpawner.CurrentPlayer == oldPlayer)
        {
            newSpawner.SpawnSelectedPlayerForCurrentStage();
        }

        activeModuleLabelText = targetData.meleeArchetypeModule != null
            ? targetData.meleeArchetypeModule.moduleDisplayName
            : targetData.combatArchetype.ToString();
        UpdateModuleReadoutLabel();

        if (isCleanHudHidden && BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SetHudVisibilityForRecording(false);
        }
    }

    public void SwapMeleeArchetypeModule(MeleeArchetypeModule_SO moduleSO, string fallbackName)
    {
        if (!isStageSessionTainted) return;
        GameObject player = StagePlayerSpawner.CurrentPlayer;
        if (player == null) return;

        MeleeComboExecutor meleeExec = player.GetComponent<MeleeComboExecutor>();
        if (meleeExec == null) meleeExec = player.AddComponent<MeleeComboExecutor>();

        Color themeCol = Color.cyan;
        if (GameProgressionManager.Instance != null && GameProgressionManager.Instance.ActiveCharacterData != null)
        {
            themeCol = GameProgressionManager.Instance.ActiveCharacterData.themeColor;
        }

        MeleeCombatProfile_SO profileToUse = meleeExec.Profile != null ? meleeExec.Profile : meleeProfileDefault;
        meleeExec.ApplyCharacterProfiles(profileToUse, moduleSO, themeCol);

        activeModuleLabelText = (moduleSO != null && !string.IsNullOrEmpty(moduleSO.moduleDisplayName))
            ? moduleSO.moduleDisplayName
            : fallbackName;
        UpdateModuleReadoutLabel();

        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.SpawnFloatingFeedback("*", $"MODULE: {activeModuleLabelText}", 0, new Color(0.45f, 0.92f, 1f, 1f), player.transform.position + Vector3.up * 2.1f);
        }
    }

    private void UpdateModuleReadoutLabel()
    {
        if (activeModuleReadout != null)
        {
            activeModuleReadout.text = $"ACTIVE MODULE: {activeModuleLabelText}";
        }
    }

    private void TickSandboxPlayerOverrides()
    {
        if (!isStageSessionTainted) return;

        GameObject player = StagePlayerSpawner.CurrentPlayer;
        if (player == null) return;

        if (sandboxGodMode && player.TryGetComponent<PlayerHealth>(out var health) && !health.IsDead)
        {
            if (health.CurrentHealth < health.MaxHealth * 0.99f)
            {
                health.HealPercentage(1.0f);
            }
        }

        if (sandboxInfiniteStamina && player.TryGetComponent<PlayerStamina>(out var stamina))
        {
            if (stamina.CurrentStamina < stamina.MaxStamina * 0.99f)
            {
                stamina.RestoreFullStamina();
            }
        }

        if (sandboxZeroSkillCooldown && player.TryGetComponent<PlayerCombat>(out var combat))
        {
            if (combat.ActiveSkillCooldownRemaining > 0.01f)
            {
                combat.ResetSkillCooldown();
            }
        }
    }

    public void SpawnSandboxShibahuWave(int count)
    {
        if (!isStageSessionTainted) return;
        if (minionEnemyPrefab == null)
        {
            Debug.LogWarning("[UnifiedShowcaseDirector] Minion enemy prefab (Shibahu) is not assigned.");
            return;
        }

        int clampedCount = Mathf.Clamp(count, 1, 16);
        Transform refTr = StagePlayerSpawner.CurrentPlayer != null
            ? StagePlayerSpawner.CurrentPlayer.transform
            : (playerSpawnPoint != null ? playerSpawnPoint.transform : transform);

        Vector3 flatFwd = refTr.forward;
        flatFwd.y = 0f;
        if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;
        flatFwd.Normalize();

        float arcSpreadDeg = clampedCount == 1 ? 0f : (clampedCount <= 4 ? 75f : 150f);
        float baseRadius = clampedCount == 1 ? 5.0f : (clampedCount <= 4 ? 6.0f : 7.5f);

        for (int i = 0; i < clampedCount; i++)
        {
            float t = clampedCount == 1 ? 0.5f : (float)i / (clampedCount - 1);
            float angleDeg = Mathf.Lerp(-arcSpreadDeg * 0.5f, arcSpreadDeg * 0.5f, t);
            float radiusJitter = clampedCount > 4 ? ((i % 2 == 0) ? 0f : 2.0f) : 0f;

            Vector3 dir = Quaternion.Euler(0f, angleDeg, 0f) * flatFwd;
            Vector3 desiredPos = ResolveSafeEnemySpawnPosition(refTr.position + dir * (baseRadius + radiusJitter));
            SpawnTrackedEnemyAt(minionEnemyPrefab, desiredPos, refTr.position, isBoss: false);
        }
    }

    public void SpawnSandboxBossAsuka()
    {
        if (!isStageSessionTainted) return;
        if (bossEnemyPrefab == null)
        {
            Debug.LogWarning("[UnifiedShowcaseDirector] Boss enemy prefab (Asuka) is not assigned.");
            return;
        }

        Transform refTr = StagePlayerSpawner.CurrentPlayer != null
            ? StagePlayerSpawner.CurrentPlayer.transform
            : (playerSpawnPoint != null ? playerSpawnPoint.transform : transform);

        Vector3 flatFwd = refTr.forward;
        flatFwd.y = 0f;
        if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;
        flatFwd.Normalize();

        Vector3 desiredPos = ResolveSafeEnemySpawnPosition(refTr.position + flatFwd * 7.5f);
        SpawnTrackedEnemyAt(bossEnemyPrefab, desiredPos, refTr.position, isBoss: true);
    }

    private GameObject SpawnTrackedEnemyAt(GameObject prefab, Vector3 worldPos, Vector3 faceTargetPos, bool isBoss)
    {
        if (prefab == null) return null;

        Vector3 toTarget = faceTargetPos - worldPos;
        toTarget.y = 0f;
        Quaternion rot = toTarget.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(toTarget.normalized, Vector3.up)
            : Quaternion.identity;

        GameObject enemy = Instantiate(prefab, worldPos, rot);
        spawnedSandboxEnemies.Add(enemy);

        if (enemy.TryGetComponent<EnemyController>(out var ec))
        {
            ec.SnapToNavMeshImmediate(14.0f);
            if (isBoss)
            {
                ec.ConfigureAsEliteOrBoss(true, "ASUKA — BOSS ENRAGED");
            }
            if (StagePlayerSpawner.CurrentPlayer != null)
            {
                ec.BindPlayerTarget(StagePlayerSpawner.CurrentPlayer);
            }
        }

        return enemy;
    }

    private static Vector3 ResolveSafeEnemySpawnPosition(Vector3 rawPos)
    {
        if (ArenaPlayableBounds.ActiveBounds != null)
        {
            rawPos = ArenaPlayableBounds.ActiveBounds.ClampPositionXZ(rawPos, out _);
        }

        int mask = ~LayerMask.GetMask("Player", "Enemy", "Ignore Raycast", "UI");
        Vector3 grounded = rawPos;
        if (TryFindClosestEnvironmentHit(new Vector3(rawPos.x, rawPos.y + 6.0f, rawPos.z), Vector3.down, 20.0f, mask, out RaycastHit hit))
        {
            grounded = hit.point;
        }

        if (NavMesh.SamplePosition(grounded, out NavMeshHit navHit, 14.0f, NavMesh.AllAreas))
        {
            Vector3 navPos = navHit.position;
            if (ArenaPlayableBounds.ActiveBounds != null)
            {
                navPos = ArenaPlayableBounds.ActiveBounds.ClampPositionXZ(navPos, out _);
            }
            return navPos;
        }

        return grounded;
    }

    private static bool TryFindClosestEnvironmentHit(Vector3 origin, Vector3 dir, float maxDist, int mask, out RaycastHit bestHit)
    {
        bestHit = default;
        int count = Physics.RaycastNonAlloc(origin, dir, DirectorGroundHits, maxDist, mask, QueryTriggerInteraction.Ignore);
        float bestDist = float.MaxValue;
        bool found = false;

        for (int i = 0; i < count; i++)
        {
            RaycastHit h = DirectorGroundHits[i];
            if (h.collider == null) continue;
            if (h.collider.CompareTag("Player") || h.collider.CompareTag("Enemy")) continue;
            if (h.distance < bestDist)
            {
                bestDist = h.distance;
                bestHit = h;
                found = true;
            }
        }
        return found;
    }

    public void ForceNearestEnemyAttack(bool unblockableCrimson)
    {
        if (!isStageSessionTainted) return;

        EnemyController targetEnemy = FindNearestAliveEnemy();
        if (targetEnemy == null)
        {
            SpawnSandboxShibahuWave(1);
            targetEnemy = FindNearestAliveEnemy();
        }

        if (targetEnemy == null) return;

        if (isPanelOpen)
        {
            SetPanelOpen(false);
        }

        targetEnemy.TriggerForcedShowcaseAttack(unblockableCrimson);
    }

    private EnemyController FindNearestAliveEnemy()
    {
        Vector3 refPos = StagePlayerSpawner.CurrentPlayer != null
            ? StagePlayerSpawner.CurrentPlayer.transform.position
            : Vector3.zero;

        EnemyController best = null;
        float bestSqr = float.MaxValue;

        for (int i = spawnedSandboxEnemies.Count - 1; i >= 0; i--)
        {
            GameObject go = spawnedSandboxEnemies[i];
            if (go == null)
            {
                spawnedSandboxEnemies.RemoveAt(i);
                continue;
            }
            if (go.TryGetComponent<EnemyController>(out var ec) && !ec.IsDead)
            {
                float sqr = (ec.transform.position - refPos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = ec;
                }
            }
        }

        if (best != null) return best;

        EnemyController[] any = FindObjectsByType<EnemyController>();
        for (int i = 0; i < any.Length; i++)
        {
            EnemyController ec = any[i];
            if (ec == null || ec.IsDead) continue;
            float sqr = (ec.transform.position - refPos).sqrMagnitude;
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                best = ec;
            }
        }

        return best;
    }

    public void ClearAllSandboxEnemies()
    {
        if (!isStageSessionTainted) return;

        for (int i = spawnedSandboxEnemies.Count - 1; i >= 0; i--)
        {
            if (spawnedSandboxEnemies[i] != null)
            {
                Destroy(spawnedSandboxEnemies[i]);
            }
        }
        spawnedSandboxEnemies.Clear();

        EnemyController[] anyRemaining = FindObjectsByType<EnemyController>();
        for (int i = 0; i < anyRemaining.Length; i++)
        {
            if (anyRemaining[i] != null)
            {
                Destroy(anyRemaining[i].gameObject);
            }
        }

        if (BattleHUD.Instance != null)
        {
            BattleHUD.Instance.HideBossBar();
        }
    }

    public void ToggleFreezeEnemyAI()
    {
        if (!isStageSessionTainted) return;
        isEnemyAiFrozen = !isEnemyAiFrozen;
        EnemyController.GlobalFreezeAI = isEnemyAiFrozen;
        SyncAllToggleLabels();
    }

    private void SyncAllToggleLabels()
    {
        if (panelSubtitleLabel != null)
            panelSubtitleLabel.text = $"STAGE: {currentSceneName}  —  PROGRESSION & SAVES LOCKED";
        if (miniHintBadgeLabel != null)
            miniHintBadgeLabel.text = $"DIRECTOR ({currentSceneName})  |  [F9] Panel  [F1] Clean OBS  [F2] Slow-Mo  [F3] FreeCam  [F4] Gold  [F5] Crimson";
        if (godModeButtonLabel != null)
            godModeButtonLabel.text = sandboxGodMode ? "GOD HP: ON" : "GOD HP: OFF";
        if (infStaminaButtonLabel != null)
            infStaminaButtonLabel.text = sandboxInfiniteStamina ? "INF STAM: ON" : "INF STAM: OFF";
        if (zeroCdButtonLabel != null)
            zeroCdButtonLabel.text = sandboxZeroSkillCooldown ? "ZERO CD: ON" : "ZERO CD: OFF";
        if (freezeAiButtonLabel != null)
            freezeAiButtonLabel.text = isEnemyAiFrozen ? "AI: FROZEN" : "AI: ACTIVE";
        if (wavesButtonLabel != null)
            wavesButtonLabel.text = isDirectorWavesSuppressedInternal ? "WAVES: PAUSED" : "WAVES: ON";
        if (freeCamButtonLabel != null)
            freeCamButtonLabel.text = isFreeCamActive ? "FREECAM [F3]: ON" : "FREECAM [F3]: OFF";
        if (storyFovButtonLabel != null)
            storyFovButtonLabel.text = isStoryFov45Active ? "FOV 45 STORY: ON" : "FOV 45 STORY: OFF";
        if (cleanHudButtonLabel != null)
            cleanHudButtonLabel.text = isCleanHudHidden ? "CLEAN HUD [F1]: HIDDEN" : "CLEAN HUD [F1]: VISIBLE";

        SyncLevelDesignLabels();
    }

    private void RefreshTelemetryReadout(bool force = false)
    {
        if (telemetryLabel == null) return;

        GameObject player = StagePlayerSpawner.CurrentPlayer;
        Vector3 pos = player != null ? player.transform.position : Vector3.zero;
        int px = Mathf.RoundToInt(pos.x * 10f);
        int py = Mathf.RoundToInt(pos.y * 10f);
        int pz = Mathf.RoundToInt(pos.z * 10f);

        int aliveTracked = 0;
        for (int i = spawnedSandboxEnemies.Count - 1; i >= 0; i--)
        {
            if (spawnedSandboxEnemies[i] == null) spawnedSandboxEnemies.RemoveAt(i);
            else aliveTracked++;
        }

        if (!force && px == lastTelemetryPosX && py == lastTelemetryPosY && pz == lastTelemetryPosZ && aliveTracked == lastTelemetryEnemyCount)
            return;

        lastTelemetryPosX = px;
        lastTelemetryPosY = py;
        lastTelemetryPosZ = pz;
        lastTelemetryEnemyCount = aliveTracked;

        bool onNav = NavMesh.SamplePosition(pos, out _, 3.0f, NavMesh.AllAreas);
        telemetryLabel.text = $"POS: ({pos.x:F1}, {pos.y:F1}, {pos.z:F1})  |  NAVMESH: {(onNav ? "OK" : "OFF")}  |  ENEMIES: {aliveTracked}";
    }

    private void RefreshFooterText(bool force)
    {
        if (statusFooterLabel == null) return;
        int speedTenths = Mathf.RoundToInt(currentFreeCamSpeed * 10f);
        if (!force && speedTenths == lastDisplayedSpeedTenths) return;
        lastDisplayedSpeedTenths = speedTenths;

        statusFooterLabel.text = isFreeCamActive
            ? $"FreeCam: WASD+Mouse | Q/E Up/Dn | Scroll ({currentFreeCamSpeed:F1}m/s) | Shift Boost | [F6] TP Player"
            : "[F9] Panel | [F1] Clean OBS | [F2] Slow-Mo | [F3] FreeCam | [F4] Gold | [F5] Crimson";
    }

    // =========================================================================
    // 2-TAB UNIFIED DIRECTOR CONTROL PANEL UI (ISOLATED FROM BATTLEHUD PAUSE)
    // =========================================================================

    private void BuildUnifiedDirectorPanelUI()
    {
        GameObject canvasGo = new GameObject("[UnifiedShowcaseDirector_UI]");
        DontDestroyOnLoad(canvasGo);
        sandboxCanvas = canvasGo.AddComponent<Canvas>();
        sandboxCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        sandboxCanvas.sortingOrder = 160;

        CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasGo.AddComponent<GraphicRaycaster>();

        // Compact non-intrusive badge when Director Mode is active & collapsed (hidden by F1 Clean HUD)
        miniHintBadge = new GameObject("DirectorHintBadge");
        miniHintBadge.transform.SetParent(canvasGo.transform, false);
        RectTransform badgeRt = miniHintBadge.AddComponent<RectTransform>();
        badgeRt.anchorMin = new Vector2(0f, 1f);
        badgeRt.anchorMax = new Vector2(0f, 1f);
        badgeRt.pivot = new Vector2(0f, 1f);
        badgeRt.anchoredPosition = new Vector2(16f, -16f);
        badgeRt.sizeDelta = new Vector2(820f, 34f);

        Image badgeBg = miniHintBadge.AddComponent<Image>();
        badgeBg.color = new Color(0.08f, 0.06f, 0.14f, 0.78f);
        badgeBg.raycastTarget = false;

        miniHintBadgeLabel = CreateLabel(
            miniHintBadge.transform,
            "DIRECTOR MODE  |  [F9] Panel  [F1] Clean OBS  [F2] Slow-Mo  [F3] FreeCam  [F4] Gold  [F5] Crimson",
            13.5f,
            new Color(1f, 0.88f, 0.55f, 0.96f),
            TextAlignmentOptions.Center);
        StretchFull(miniHintBadgeLabel.rectTransform, 8f, 2f);

        // Main F9 Unified Showcase & Level Design Director Drawer
        panelRoot = new GameObject("UnifiedDirectorPanel");
        panelRoot.transform.SetParent(canvasGo.transform, false);
        RectTransform panelRt = panelRoot.AddComponent<RectTransform>();
        panelRt.anchorMin = new Vector2(0f, 1f);
        panelRt.anchorMax = new Vector2(0f, 1f);
        panelRt.pivot = new Vector2(0f, 1f);
        panelRt.anchoredPosition = new Vector2(14f, -14f);
        panelRt.sizeDelta = new Vector2(455f, 940f);

        Image panelBg = panelRoot.AddComponent<Image>();
        panelBg.color = new Color(0.04f, 0.06f, 0.11f, 0.94f);
        panelBg.raycastTarget = true;

        VerticalLayoutGroup vlg = panelRoot.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(12, 12, 10, 10);
        vlg.spacing = 5f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        ContentSizeFitter fitter = panelRoot.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Header + Anti-Cheat Lock Banner + Telemetry
        TextMeshProUGUI title = CreateLabel(panelRoot.transform, "UNIFIED SHOWCASE & LEVEL DESIGN DIRECTOR", 16f, new Color(0.45f, 0.90f, 1f, 1f), TextAlignmentOptions.Left);
        title.fontStyle = FontStyles.Bold;
        AddLayoutHeight(title.gameObject, 21f);

        panelSubtitleLabel = CreateLabel(panelRoot.transform, "PROGRESSION & SAVES LOCKED (RELOAD FOR REAL PLAY)", 11.5f, new Color(1f, 0.78f, 0.34f, 0.96f), TextAlignmentOptions.Left);
        AddLayoutHeight(panelSubtitleLabel.gameObject, 16f);

        telemetryLabel = CreateLabel(panelRoot.transform, "POS: (0.0, 0.0, 0.0) | NAVMESH: OK", 11f, new Color(0.70f, 0.92f, 0.78f, 0.92f), TextAlignmentOptions.Left);
        AddLayoutHeight(telemetryLabel.gameObject, 16f);

        // Quick Stage Bar
        Transform stageRow = CreateHorizontalRow(panelRoot.transform, 26f, 5f);
        CreateButton(stageRow, "SHIBUYA", new Color(0.18f, 0.24f, 0.40f, 1f), () => LoadStageSceneClean(ShibuyaSceneName));
        CreateButton(stageRow, "THE ACTION", new Color(0.24f, 0.20f, 0.38f, 1f), () => LoadStageSceneClean(ActionSceneName));
        CreateButton(stageRow, "SANDBOX", new Color(0.16f, 0.28f, 0.36f, 1f), () => LoadStageSceneClean(SandboxSceneName));
        CreateButton(stageRow, "RELOAD CLEAN", new Color(0.14f, 0.34f, 0.24f, 1f), () => LoadStageSceneClean(currentSceneName));

        // Tab Bar: Tab 1 (Combat & Recording) | Tab 2 (Level Design & Slides)
        Transform tabBar = CreateHorizontalRow(panelRoot.transform, 32f, 6f);
        CreateButtonWithBg(tabBar, "TAB 1: COMBAT & RECORDING", new Color(0.20f, 0.42f, 0.58f, 1f), () => SelectTab(0), out tab1ButtonBg);
        CreateButtonWithBg(tabBar, "TAB 2: LEVEL DESIGN & SLIDES", new Color(0.12f, 0.16f, 0.24f, 1f), () => SelectTab(1), out tab2ButtonBg);

        // --- TAB 1 CONTAINER ---
        tab1ContentRoot = CreateTabContentContainer(panelRoot.transform, "Tab1_CombatRecording");
        BuildTab1CombatRecordingUI(tab1ContentRoot.transform);

        // --- TAB 2 CONTAINER ---
        tab2ContentRoot = CreateTabContentContainer(panelRoot.transform, "Tab2_LevelDesignSlides");
        BuildTab2LevelDesignUI(tab2ContentRoot.transform);

        // Shared Close + Footer
        CreateButton(panelRoot.transform, "CLOSE PANEL [F9]", new Color(0.24f, 0.24f, 0.28f, 1f), () => SetPanelOpen(false));

        statusFooterLabel = CreateLabel(panelRoot.transform, "", 10.5f, new Color(0.76f, 0.82f, 0.92f, 0.88f), TextAlignmentOptions.Left);
        AddLayoutHeight(statusFooterLabel.gameObject, 22f);

        SelectTab(0);
        SyncAllToggleLabels();
        RefreshFooterText(force: true);
    }

    private void BuildTab1CombatRecordingUI(Transform parent)
    {
        // Recording & Camera Toggles
        Transform recRow = CreateHorizontalRow(parent, 29f, 5f);
        cleanHudButtonLabel = CreateButton(recRow, "CLEAN HUD [F1]: VISIBLE", new Color(0.16f, 0.24f, 0.36f, 1f), () => SetCleanHudHidden(!isCleanHudHidden));
        freeCamButtonLabel = CreateButton(recRow, "FREECAM [F3]: OFF", new Color(0.18f, 0.28f, 0.42f, 1f), () => SetFreeCamActive(!isFreeCamActive));

        Transform storyRow = CreateHorizontalRow(parent, 27f, 5f);
        storyFovButtonLabel = CreateButton(storyRow, "FOV 45 STORY: OFF", new Color(0.22f, 0.26f, 0.44f, 1f), ToggleStoryFov45Mode);
        CreateButton(storyRow, "TP TO CAM [F6]", new Color(0.18f, 0.30f, 0.36f, 1f), TeleportPlayerToFreeCam);
        wavesButtonLabel = CreateButton(storyRow, "WAVES: PAUSED", new Color(0.34f, 0.24f, 0.16f, 1f), ToggleCampaignWavesSuppressed);

        // Time-Scale & Single-Frame Step
        timeScaleLabel = CreateLabel(parent, "TIME SCALE [F2]: 1.00x (NORMAL)", 12f, Color.white, TextAlignmentOptions.Left);
        AddLayoutHeight(timeScaleLabel.gameObject, 17f);
        timeScaleSlider = CreateSlider(parent, 0f, 1f, 1f, val => ApplyTimeScale(val, syncSlider: false));

        Transform presetRow = CreateHorizontalRow(parent, 27f, 5f);
        CreateButton(presetRow, "0.0x", new Color(0.28f, 0.16f, 0.26f, 1f), () => ApplyTimeScale(0.0f, true));
        CreateButton(presetRow, "+1 FRAME", new Color(0.36f, 0.24f, 0.16f, 1f), StepSingleFrame);
        CreateButton(presetRow, "0.25x", new Color(0.22f, 0.20f, 0.34f, 1f), () => ApplyTimeScale(0.25f, true));
        CreateButton(presetRow, "0.5x", new Color(0.18f, 0.24f, 0.36f, 1f), () => ApplyTimeScale(0.5f, true));
        CreateButton(presetRow, "1.0x", new Color(0.16f, 0.30f, 0.28f, 1f), () => ApplyTimeScale(1.0f, true));

        // Player Overrides
        TextMeshProUGUI overrideHeader = CreateLabel(parent, "PLAYER OVERRIDES (DIRECTOR ONLY)", 11.5f, new Color(0.75f, 0.85f, 1f, 0.9f), TextAlignmentOptions.Left);
        AddLayoutHeight(overrideHeader.gameObject, 16f);

        Transform overrideRow = CreateHorizontalRow(parent, 28f, 5f);
        godModeButtonLabel = CreateButton(overrideRow, sandboxGodMode ? "GOD HP: ON" : "GOD HP: OFF", new Color(0.16f, 0.32f, 0.24f, 1f), ToggleSandboxGodMode);
        infStaminaButtonLabel = CreateButton(overrideRow, sandboxInfiniteStamina ? "INF STAM: ON" : "INF STAM: OFF", new Color(0.16f, 0.28f, 0.36f, 1f), ToggleSandboxInfiniteStamina);
        zeroCdButtonLabel = CreateButton(overrideRow, sandboxZeroSkillCooldown ? "ZERO CD: ON" : "ZERO CD: OFF", new Color(0.28f, 0.22f, 0.38f, 1f), ToggleSandboxZeroSkillCooldown);

        // Instant Character & Melee Archetype Swap
        if (characterRoster != null && characterRoster.characters != null && characterRoster.characters.Length > 0)
        {
            TextMeshProUGUI charHeader = CreateLabel(parent, "CHARACTER & ARCHETYPE HOT-SWAP", 11.5f, new Color(0.75f, 0.85f, 1f, 0.9f), TextAlignmentOptions.Left);
            AddLayoutHeight(charHeader.gameObject, 16f);

            Transform charRow = CreateHorizontalRow(parent, 28f, 5f);
            for (int i = 0; i < characterRoster.characters.Length; i++)
            {
                CharacterData_SO data = characterRoster.characters[i];
                if (data == null) continue;
                int capturedIdx = i;
                string btnLabel = string.IsNullOrEmpty(data.characterDisplayName) ? $"CHAR {i + 1}" : data.characterDisplayName;
                CreateButton(charRow, btnLabel, new Color(0.26f, 0.20f, 0.38f, 1f), () => SwapCharacterByIndex(capturedIdx));
            }
        }

        activeModuleReadout = CreateLabel(parent, $"ACTIVE MODULE: {activeModuleLabelText}", 11.5f, new Color(0.75f, 0.95f, 1f, 0.92f), TextAlignmentOptions.Left);
        AddLayoutHeight(activeModuleReadout.gameObject, 16f);

        Transform modRow = CreateHorizontalRow(parent, 28f, 5f);
        CreateButton(modRow, "STRIKER", new Color(0.20f, 0.30f, 0.44f, 1f), () => SwapMeleeArchetypeModule(strikerModule, "Fast Striker"));
        CreateButton(modRow, "BRUISER", new Color(0.38f, 0.22f, 0.16f, 1f), () => SwapMeleeArchetypeModule(bruiserModule, "Heavy Bruiser"));
        CreateButton(modRow, "PARRY SPEC", new Color(0.34f, 0.28f, 0.14f, 1f), () => SwapMeleeArchetypeModule(parrySpecialistModule, "Parry Specialist"));

        // Enemy Spawner & Forced Clip Cues
        TextMeshProUGUI enemyHeader = CreateLabel(parent, "ENEMY SPAWNER & FORCED CLIP CUES", 11.5f, new Color(1f, 0.85f, 0.45f, 0.95f), TextAlignmentOptions.Left);
        AddLayoutHeight(enemyHeader.gameObject, 16f);

        Transform shibahuRow = CreateHorizontalRow(parent, 28f, 5f);
        CreateButton(shibahuRow, "SHIBAHU 1x", new Color(0.32f, 0.22f, 0.18f, 1f), () => SpawnSandboxShibahuWave(1));
        CreateButton(shibahuRow, "SHIBAHU 4x", new Color(0.36f, 0.22f, 0.16f, 1f), () => SpawnSandboxShibahuWave(4));
        CreateButton(shibahuRow, "SHIBAHU 8x", new Color(0.42f, 0.20f, 0.14f, 1f), () => SpawnSandboxShibahuWave(8));

        Transform bossRow = CreateHorizontalRow(parent, 28f, 5f);
        CreateButton(bossRow, "+ BOSS ASUKA", new Color(0.44f, 0.16f, 0.22f, 1f), SpawnSandboxBossAsuka);
        freezeAiButtonLabel = CreateButton(bossRow, "AI: ACTIVE", new Color(0.22f, 0.24f, 0.34f, 1f), ToggleFreezeEnemyAI);
        CreateButton(bossRow, "CLEAR ALL", new Color(0.36f, 0.14f, 0.14f, 1f), ClearAllSandboxEnemies);

        Transform forceRow = CreateHorizontalRow(parent, 30f, 5f);
        CreateButton(forceRow, "GOLD PARRY [F4]", new Color(0.54f, 0.40f, 0.08f, 1f), () => ForceNearestEnemyAttack(unblockableCrimson: false));
        CreateButton(forceRow, "CRIMSON DODGE [F5]", new Color(0.56f, 0.10f, 0.16f, 1f), () => ForceNearestEnemyAttack(unblockableCrimson: true));
    }

    private static GameObject CreateTabContentContainer(Transform parent, string objName)
    {
        GameObject container = new GameObject(objName);
        container.transform.SetParent(parent, false);
        container.AddComponent<RectTransform>();
        VerticalLayoutGroup vlg = container.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 5f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        return container;
    }

    private static Transform CreateHorizontalRow(Transform parent, float height, float spacing)
    {
        GameObject row = new GameObject("Row");
        row.transform.SetParent(parent, false);
        row.AddComponent<RectTransform>();
        HorizontalLayoutGroup hlg = row.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = spacing;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = true;
        hlg.childForceExpandHeight = true;
        AddLayoutHeight(row, height);
        return row.transform;
    }

    private static TextMeshProUGUI CreateButton(Transform parent, string label, Color bgColor, UnityEngine.Events.UnityAction onClick)
    {
        return CreateButtonWithBg(parent, label, bgColor, onClick, out _);
    }

    private static TextMeshProUGUI CreateButtonWithBg(Transform parent, string label, Color bgColor, UnityEngine.Events.UnityAction onClick, out Image bgImage)
    {
        GameObject btnGo = new GameObject("Btn_" + label);
        btnGo.transform.SetParent(parent, false);
        btnGo.AddComponent<RectTransform>();
        Image img = btnGo.AddComponent<Image>();
        img.color = bgColor;
        bgImage = img;

        Button btn = btnGo.AddComponent<Button>();
        btn.targetGraphic = img;
        ColorBlock cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(1.18f, 1.18f, 1.22f, 1f);
        cb.pressedColor = new Color(0.82f, 0.82f, 0.88f, 1f);
        btn.colors = cb;
        btn.onClick.AddListener(onClick);

        AddLayoutHeight(btnGo, 28f);

        TextMeshProUGUI txt = CreateLabel(btnGo.transform, label, 11.2f, Color.white, TextAlignmentOptions.Center);
        txt.fontStyle = FontStyles.Bold;
        StretchFull(txt.rectTransform, 3f, 2f);
        return txt;
    }

    private static Slider CreateSlider(Transform parent, float min, float max, float initial, UnityEngine.Events.UnityAction<float> onValueChanged)
    {
        GameObject sliderGo = new GameObject("DirectorSlider");
        sliderGo.transform.SetParent(parent, false);
        sliderGo.AddComponent<RectTransform>();
        AddLayoutHeight(sliderGo, 20f);

        GameObject bgGo = new GameObject("Background");
        bgGo.transform.SetParent(sliderGo.transform, false);
        Image bgImg = bgGo.AddComponent<Image>();
        bgImg.color = new Color(0.14f, 0.18f, 0.26f, 1f);
        RectTransform bgRt = bgGo.GetComponent<RectTransform>();
        bgRt.anchorMin = new Vector2(0f, 0.3f);
        bgRt.anchorMax = new Vector2(1f, 0.7f);
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;

        GameObject fillArea = new GameObject("Fill Area");
        fillArea.transform.SetParent(sliderGo.transform, false);
        RectTransform fillAreaRt = fillArea.AddComponent<RectTransform>();
        fillAreaRt.anchorMin = new Vector2(0f, 0.3f);
        fillAreaRt.anchorMax = new Vector2(1f, 0.7f);
        fillAreaRt.offsetMin = Vector2.zero;
        fillAreaRt.offsetMax = Vector2.zero;

        GameObject fillGo = new GameObject("Fill");
        fillGo.transform.SetParent(fillArea.transform, false);
        Image fillImg = fillGo.AddComponent<Image>();
        fillImg.color = new Color(0.35f, 0.82f, 1f, 1f);
        RectTransform fillRt = fillGo.GetComponent<RectTransform>();
        fillRt.anchorMin = Vector2.zero;
        fillRt.anchorMax = Vector2.one;
        fillRt.offsetMin = Vector2.zero;
        fillRt.offsetMax = Vector2.zero;

        GameObject handleArea = new GameObject("Handle Slide Area");
        handleArea.transform.SetParent(sliderGo.transform, false);
        RectTransform handleAreaRt = handleArea.AddComponent<RectTransform>();
        handleAreaRt.anchorMin = Vector2.zero;
        handleAreaRt.anchorMax = Vector2.one;
        handleAreaRt.offsetMin = new Vector2(8f, 0f);
        handleAreaRt.offsetMax = new Vector2(-8f, 0f);

        GameObject handleGo = new GameObject("Handle");
        handleGo.transform.SetParent(handleArea.transform, false);
        Image handleImg = handleGo.AddComponent<Image>();
        handleImg.color = Color.white;
        RectTransform handleRt = handleGo.GetComponent<RectTransform>();
        handleRt.sizeDelta = new Vector2(14f, 18f);

        Slider slider = sliderGo.AddComponent<Slider>();
        slider.minValue = min;
        slider.maxValue = max;
        slider.value = initial;
        slider.fillRect = fillRt;
        slider.handleRect = handleRt;
        slider.targetGraphic = handleImg;
        slider.onValueChanged.AddListener(onValueChanged);
        return slider;
    }

    private static TextMeshProUGUI CreateLabel(Transform parent, string text, float fontSize, Color color, TextAlignmentOptions align)
    {
        GameObject go = new GameObject("Label");
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = align;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        return tmp;
    }

    private static void StretchFull(RectTransform rt, float padX, float padY)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(padX, padY);
        rt.offsetMax = new Vector2(-padX, -padY);
    }

    private static void AddLayoutHeight(GameObject go, float height)
    {
        LayoutElement le = go.GetComponent<LayoutElement>();
        if (le == null) le = go.AddComponent<LayoutElement>();
        le.minHeight = height;
        le.preferredHeight = height;
    }
#endif
}
