using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Scene 4+: Combat Battle HUD & In-Game Pause/Settings Menu
/// - Zero-GC hot paths: pooled floating damage numbers & currency popups, cached Camera, change-tracked skill cooldown text.
/// - Single Source of Truth: all HUD, Victory, Death, and Settings text templates are directly editable in the Inspector (English only).
/// - Safe Pause/Resume: cleanly locks/unlocks cursor and respects End Screens & VNManager dialogue state.
/// </summary>
public class BattleHUD : MonoBehaviour
{
    public static BattleHUD Instance { get; private set; }

    private sealed class PooledFloatingText
    {
        public GameObject GameObject;
        public RectTransform RectTransform;
        public TextMeshProUGUI Label;
    }

    [Header("1. Player Status Bars")]
    [SerializeField] private Image hpFillImage;
    [SerializeField] private Image staminaFillImage;
    [Tooltip("Tint the HP bar fill color using the player's milestone progression theme color.")]
    [SerializeField] private bool tintHpBarByMilestone = true;

    [Header("2. Boss Health & Stagger Bar")]
    [SerializeField] private GameObject bossBarContainer;
    [SerializeField] private Image bossHpFillImage;
    [SerializeField] private Image bossStaggerFillImage;
    [SerializeField] private TextMeshProUGUI bossNameText;

    [Header("3. Active Skill HUD Indicator")]
    [SerializeField] private TextMeshProUGUI executePromptText;
    [SerializeField] private float skillHudRefreshInterval = 0.1f;

    [Header("4. Cinematic Letterbox & Screen Flashes")]
    [SerializeField] private GameObject letterboxGroup;
    [SerializeField] private GameObject topBar;
    [SerializeField] private GameObject bottomBar;
    [SerializeField] private Image whiteFlashImage;
    [SerializeField] private Image damageFlashImage;

    [Header("5. Game Over / Liminal Death Screen")]
    [SerializeField] private GameObject gameOverPanel;
    [SerializeField] private Button retryButton;
    [SerializeField] private Button returnToHubButton;
    [Tooltip("Optional quote label on the death overlay. Auto-created on a black screen overlay if left empty.")]
    [SerializeField] private TextMeshProUGUI deathFloatingQuoteText;
    [Tooltip("Seconds to hold the death quote before warping or revealing Retry/Return buttons.")]
    [SerializeField] private float deathQuoteHoldDuration = 2.2f;
    [Tooltip("Automatically return to The Lobby after the death quote finishes.")]
    [SerializeField] private bool autoWarpToHubAfterDeathQuote = true;

    [Header("6. Victory / Score Summary Panel")]
    [SerializeField] private GameObject victoryPanel;
    [SerializeField] private TextMeshProUGUI scoreSummaryText;
    [SerializeField] private Button victoryRetryButton;
    [SerializeField] private Button victoryReturnButton;

    [Header("7. Economy Counter & Floating Popups (Pooled)")]
    [SerializeField] private TextMeshProUGUI starDustText;
    [SerializeField] private TextMeshProUGUI shatteredCoreText;
    [SerializeField] private RectTransform topLeftFloatingAnchor;
    [SerializeField] private int initialDamageNumberPoolSize = 16;
    [SerializeField] private int initialFeedbackPoolSize = 8;

    [Header("8. Settings / Pause Panel")]
    [SerializeField] private Button openSettingsButton;
    [SerializeField] private GameObject settingsPanel;
    [SerializeField] private Slider volumeSlider;
    [SerializeField] private TextMeshProUGUI volumeValueText;
    [Tooltip("Optional BGM volume slider (0-1).")]
    [SerializeField] private Slider bgmVolumeSlider;
    [SerializeField] private TextMeshProUGUI bgmVolumeValueText;
    [Tooltip("Optional SFX volume slider (0-1).")]
    [SerializeField] private Slider sfxVolumeSlider;
    [SerializeField] private TextMeshProUGUI sfxVolumeValueText;
    [SerializeField] private Slider sensitivitySlider;
    [SerializeField] private TextMeshProUGUI sensitivityValueText;
    [SerializeField] private Button toggleFullscreenButton;
    [SerializeField] private TextMeshProUGUI fullscreenStatusText;
    [SerializeField] private Button closeSettingsButton;
    [SerializeField] private Button exitToLobbyMidGameButton;
    [SerializeField] private Button exitToStageMapMidGameButton;
    [SerializeField] private Button exitToMainMenuMidGameButton;

    [Header("9. Scene Navigation Names")]
    [SerializeField] private string lobbySceneName = "The Lobby";
    [SerializeField] private string stageMapSceneName = "StageMap";
    [SerializeField] private string mainMenuSceneName = "MainMenu";

    [Header("10. UI Text Templates (Easily Editable in Inspector)")]
    [Tooltip("{0} = Star Dust count")]
    [SerializeField] private string starDustCounterFormat = "STAR DUST : {0}";
    [Tooltip("{0} = Shattered Core count")]
    [SerializeField] private string shatteredCoreCounterFormat = "CORE : {0}";
    [Tooltip("{0} = Icon/Category, {1} = Amount, {2} = Optional suffix")]
    [SerializeField] private string floatingGainFormat = "+ [{0}] {1}{2}";

    [Tooltip("{0} = Skill Label (Melee/Ranged)")]
    [SerializeField] private string skillReadyFormat = "<color=#FFE066>[E / F] {0} READY</color>";
    [SerializeField] private string meleeSkillLabel = "MELEE SKILL";
    [SerializeField] private string rangedSkillLabel = "RANGED SKILL";
    [Tooltip("{0:F1} = Remaining cooldown in seconds")]
    [SerializeField] private string skillCooldownFormat = "<color=#AAAAAA>SKILL CD : {0:F1}s</color>";

    [Tooltip("{0} = Volume % (0-100)")]
    [SerializeField] private string volumeValueFormat = "{0}%";
    [Tooltip("{0:F1} = Mouse sensitivity")]
    [SerializeField] private string sensitivityValueFormat = "{0:F1}x";
    [SerializeField] private string fullscreenOnText = "FULLSCREEN";
    [SerializeField] private string fullscreenOffText = "WINDOWED";

    [Tooltip("{0} = Current Rank Letter")]
    [SerializeField] private string victoryHeaderFormat = "<b>STAGE CLEAR — RANK {0}</b>";
    [Tooltip("{0} = Earned this stage, {1} = Total owned")]
    [SerializeField] private string victoryStarDustLineFormat = "<color=#FFE040>+ [STAR DUST] : {0} (TOTAL: {1})</color>";
    [Tooltip("{0} = Earned this stage, {1} = Total owned")]
    [SerializeField] private string victoryShatteredCoreLineFormat = "<color=#F259FF>+ [SHATTERED CORE] : {0} (TOTAL: {1})</color>";
    [TextArea(1, 2)]
    [Tooltip("{0} = Bonus Star Dust, {1} = Bonus Core")]
    [SerializeField] private string victoryFirstClearBonusFormat = "\n<color=#FFD700>[FIRST-CLEAR BONUS!] +{0} STAR DUST | +{1} CORE</color>";
    [TextArea(2, 3)]
    [Tooltip("{0} = New Rank Letter, {1} = Zone Name, {2} = Story Line")]
    [SerializeField] private string victoryRankPromotionFormat = "\n<color=#00FFAA>[RANK PROMOTION!] UNLOCKED RANK {0} ({1})</color>\n<color=#FF99BB>{2}</color>";
    [TextArea(2, 3)]
    [SerializeField]
    private string endgameClearBanner =
        "\n\n<color=#FFD700><b>=== STAGE CLEAR : ENDGAME UNLOCKED ===</b></color>\n" +
        "<color=#E8D8FF>Thank you for playing Stella Clash! Stage Replay is now unlocked.</color>";

    [TextArea(1, 2)]
    [SerializeField]
    private string[] deathScreenQuotes =
    {
        "Another wish shattered into static...",
        "No one can hear your prayers inside this rift.",
        "A darkened Soul Gem slowly devours your name.",
        "The time loop rewinds once more, leaving deeper scars.",
        "Not even defeat can release you from this classroom."
    };

    private PlayerHealth playerHealth;
    private PlayerStamina playerStamina;
    private PlayerCombat playerCombat;
    private Canvas rootCanvas;
    private TMP_FontAsset cachedFont;
    private Camera cachedMainCamera;

    private Coroutine damageFlashCoroutine;
    private Coroutine whiteFlashCoroutine;
    private float promptCheckTimer;
    private float nextPlayerBindRetryTime;
    private int activeFloatingCount;
    private bool isSettingsOpen;
    private bool isDeathSequenceRunning;
    private bool isVictoryShown;
    private bool isLoadingScene;
    private int victoryOpenedFrame = -100;
    private int gameOverOpenedFrame = -100;
    private readonly HashSet<EnemyController> activeBosses = new HashSet<EnemyController>();
    private readonly List<EnemyController> bossPruneBuffer = new List<EnemyController>(4);

    // Zero-GC skill cooldown UI change tracking
    private int lastSkillReadyState = -1; // -1 = uninitialized, 0 = cooldown, 1 = ready
    private bool lastSkillIsRanged;
    private int lastSkillCdTenths = -1;

    // Lightweight Object Pools for floating combat UI
    private readonly Stack<PooledFloatingText> damageNumberPool = new Stack<PooledFloatingText>(24);
    private readonly Stack<PooledFloatingText> feedbackPool = new Stack<PooledFloatingText>(12);
    private readonly List<PooledFloatingText> activeDamageItems = new List<PooledFloatingText>(16);
    private readonly List<PooledFloatingText> activeFeedbackItems = new List<PooledFloatingText>(8);
    private Transform pooledFloatingContainer;

    private GameObject runtimeBlackDeathOverlay;
    private CanvasGroup runtimeBlackDeathCanvasGroup;

    public bool IsSettingsOpen => isSettingsOpen;
    public bool IsDeathSequenceRunning => isDeathSequenceRunning;
    public bool IsVictoryShown => isVictoryShown;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        rootCanvas = GetComponentInParent<Canvas>();
        if (rootCanvas == null) TryGetComponent(out rootCanvas);
        if (rootCanvas == null)
        {
            // Never accidentally grab [LockOn_ReticleCanvas] (which has no GraphicRaycaster)
            GraphicRaycaster raycaster = FindAnyObjectByType<GraphicRaycaster>();
            if (raycaster != null) rootCanvas = raycaster.GetComponent<Canvas>();
            if (rootCanvas == null) rootCanvas = FindAnyObjectByType<Canvas>();
        }

        TextMeshProUGUI anyTmp = GetComponentInChildren<TextMeshProUGUI>(true);
        if (anyTmp != null) cachedFont = anyTmp.font;

        if (topBar == null) topBar = FindOptionalChildByName("Top_Bar");
        if (bottomBar == null) bottomBar = FindOptionalChildByName("Bottom_Bar");

        DisableNonInteractiveRaycasts();
        InitializeFloatingPools();
        HideUnnecessaryUI();
    }

    private GameObject FindOptionalChildByName(string objName)
    {
        Transform searchRoot = rootCanvas != null ? rootCanvas.transform : transform;
        Transform[] all = searchRoot.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].name == objName)
                return all[i].gameObject;
        }
        return GameObject.Find(objName);
    }

    private void DisableNonInteractiveRaycasts()
    {
        if (hpFillImage != null) hpFillImage.raycastTarget = false;
        if (staminaFillImage != null) staminaFillImage.raycastTarget = false;
        if (bossHpFillImage != null) bossHpFillImage.raycastTarget = false;
        if (bossStaggerFillImage != null) bossStaggerFillImage.raycastTarget = false;
        if (executePromptText != null) executePromptText.raycastTarget = false;
        if (bossNameText != null) bossNameText.raycastTarget = false;
        if (starDustText != null) starDustText.raycastTarget = false;
        if (shatteredCoreText != null) shatteredCoreText.raycastTarget = false;
        if (deathFloatingQuoteText != null) deathFloatingQuoteText.raycastTarget = false;
        if (scoreSummaryText != null) scoreSummaryText.raycastTarget = false;
    }

    private void OnEnable()
    {
        PlayerInputReader.OnPausePressedGlobal += HandleGlobalPausePressed;
        PlayerInputReader.OnUIAdvancePressedGlobal += HandleGlobalUIAdvancePressed;
        PlayerInputReader.OnUICancelPressedGlobal += HandleGlobalUICancelPressed;
        StagePlayerSpawner.OnPlayerSpawnedAndReady += BindPlayer;
    }

    private void OnDisable()
    {
        PlayerInputReader.OnPausePressedGlobal -= HandleGlobalPausePressed;
        PlayerInputReader.OnUIAdvancePressedGlobal -= HandleGlobalUIAdvancePressed;
        PlayerInputReader.OnUICancelPressedGlobal -= HandleGlobalUICancelPressed;
        StagePlayerSpawner.OnPlayerSpawnedAndReady -= BindPlayer;

        CleanupTransientVisualsAndPools();
    }

    private void CleanupTransientVisualsAndPools()
    {
        if (damageFlashCoroutine != null)
        {
            StopCoroutine(damageFlashCoroutine);
            damageFlashCoroutine = null;
        }
        if (whiteFlashCoroutine != null)
        {
            StopCoroutine(whiteFlashCoroutine);
            whiteFlashCoroutine = null;
        }
        if (damageFlashImage != null)
            damageFlashImage.color = new Color(1f, 0f, 0f, 0f);
        if (whiteFlashImage != null)
            whiteFlashImage.color = new Color(1f, 1f, 1f, 0f);

        for (int i = activeDamageItems.Count - 1; i >= 0; i--)
        {
            PooledFloatingText item = activeDamageItems[i];
            if (item != null && item.GameObject != null)
            {
                item.GameObject.SetActive(false);
                damageNumberPool.Push(item);
            }
        }
        activeDamageItems.Clear();

        for (int i = activeFeedbackItems.Count - 1; i >= 0; i--)
        {
            PooledFloatingText item = activeFeedbackItems[i];
            if (item != null && item.GameObject != null)
            {
                item.GameObject.SetActive(false);
                feedbackPool.Push(item);
            }
        }
        activeFeedbackItems.Clear();
        activeFloatingCount = 0;
    }

    private void Start()
    {
        Time.timeScale = 1.0f;

        var prog = GameProgressionManager.Instance;
        if (prog != null)
        {
            prog.LoadFromPrefs();
        }

        cachedMainCamera = Camera.main;

        if (hpFillImage != null && tintHpBarByMilestone && prog != null)
        {
            hpFillImage.color = prog.GetProgressionUiThemeColor();
        }

        TryBindPlayer();
        HideUnnecessaryUI();
        BindEndScreenButtons();
        BindSettingsPanelEvents();
        RefreshSettingsUI();
    }

    private void OnDestroy()
    {
        PlayerInputReader.OnPausePressedGlobal -= HandleGlobalPausePressed;
        PlayerInputReader.OnUIAdvancePressedGlobal -= HandleGlobalUIAdvancePressed;
        PlayerInputReader.OnUICancelPressedGlobal -= HandleGlobalUICancelPressed;

        if (Instance == this)
        {
            Instance = null;
            Time.timeScale = 1.0f;
            CursorFocusService.SetPauseState(false);
            CursorFocusService.SetEndScreenState(false);
        }

        activeBosses.Clear();

        if (playerHealth != null)
        {
            playerHealth.OnHealthChanged -= OnHealthChanged;
            playerHealth.OnCurrencyChanged -= OnCurrencyChanged;
            playerHealth.OnPlayerHurt -= TriggerDamageFlash;
            playerHealth.OnPlayerDeath -= ShowGameOverScreen;
        }

        if (playerStamina != null)
        {
            playerStamina.OnStaminaChanged -= OnStaminaChanged;
        }
    }

    private void HandleGlobalPausePressed()
    {
        if (settingsPanel != null && !IsEndScreenOrVnActive())
        {
            ToggleSettingsPanel();
        }
    }

    private void HandleGlobalUICancelPressed()
    {
        if (isSettingsOpen)
        {
            CloseSettingsPanel();
        }
    }

    private void HandleGlobalUIAdvancePressed()
    {
        if (isSettingsOpen || isLoadingScene) return;
        // Prevent Post-Stage VN closing on the exact same Space/Enter/A press from skipping Victory/Defeat!
        if (VNManager.WasFinishedThisFrame || (VNManager.Instance != null && VNManager.Instance.IsPlayingVN)) return;

        if (gameOverPanel != null && gameOverPanel.activeInHierarchy)
        {
            if (Time.frameCount <= gameOverOpenedFrame) return;
            OnRetryClicked();
        }
        else if (victoryPanel != null && victoryPanel.activeInHierarchy)
        {
            if (Time.frameCount <= victoryOpenedFrame) return;
            ReturnToLobby();
        }
    }

    private void Update()
    {
        // Fallback when no PlayerInputReader is active in scene
        if (PlayerInputReader.ActiveInstance == null)
        {
            bool pauseKey = (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                         || (Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame);
            if (pauseKey && settingsPanel != null && !IsEndScreenOrVnActive())
            {
                ToggleSettingsPanel();
                return;
            }
        }

        if (isSettingsOpen || isLoadingScene) return;

        if (playerHealth == null && Time.unscaledTime >= nextPlayerBindRetryTime)
        {
            nextPlayerBindRetryTime = Time.unscaledTime + 0.25f;
            TryBindPlayer();
        }

        promptCheckTimer -= Time.deltaTime;
        if (promptCheckTimer <= 0f)
        {
            promptCheckTimer = Mathf.Max(0.05f, skillHudRefreshInterval);
            UpdateSkillPromptVisibility();
        }

        if (PlayerInputReader.ActiveInstance == null)
        {
            bool advanceKey = (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
                           || (Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame);
            if (advanceKey)
            {
                HandleGlobalUIAdvancePressed();
            }
        }
    }

    private void TryBindPlayer()
    {
        if (playerHealth != null) return;

        GameObject player = StagePlayerSpawner.CurrentPlayer != null
            ? StagePlayerSpawner.CurrentPlayer
            : GameObject.FindGameObjectWithTag("Player");
        if (player == null) return;

        BindPlayer(player);
    }

    /// <summary>
    /// Zero-race direct player binding invoked immediately by StagePlayerSpawner (and TryBindPlayer fallback).
    /// Cleanly unsubscribes any stale player before binding the active character instance.
    /// </summary>
    public void BindPlayer(GameObject player)
    {
        if (player == null) return;

        player.TryGetComponent(out PlayerHealth newHealth);
        player.TryGetComponent(out PlayerStamina newStamina);
        player.TryGetComponent(out PlayerCombat newCombat);

        if (playerHealth == newHealth && playerStamina == newStamina && playerCombat == newCombat && playerHealth != null)
        {
            OnHealthChanged(playerHealth.CurrentHealth, playerHealth.MaxHealth);
            OnCurrencyChanged(playerHealth.StarDust, playerHealth.ShatteredCore);
            if (playerStamina != null) OnStaminaChanged(playerStamina.CurrentStamina, playerStamina.MaxStamina);
            return;
        }

        if (playerHealth != null)
        {
            playerHealth.OnHealthChanged -= OnHealthChanged;
            playerHealth.OnCurrencyChanged -= OnCurrencyChanged;
            playerHealth.OnPlayerHurt -= TriggerDamageFlash;
            playerHealth.OnPlayerDeath -= ShowGameOverScreen;
        }

        if (playerStamina != null)
        {
            playerStamina.OnStaminaChanged -= OnStaminaChanged;
        }

        playerHealth = newHealth;
        playerStamina = newStamina;
        playerCombat = newCombat;
        lastSkillReadyState = -1;
        lastSkillCdTenths = -1;

        if (playerHealth != null)
        {
            playerHealth.OnHealthChanged += OnHealthChanged;
            playerHealth.OnCurrencyChanged += OnCurrencyChanged;
            playerHealth.OnPlayerHurt += TriggerDamageFlash;
            playerHealth.OnPlayerDeath += ShowGameOverScreen;

            OnHealthChanged(playerHealth.CurrentHealth, playerHealth.MaxHealth);
            OnCurrencyChanged(playerHealth.StarDust, playerHealth.ShatteredCore);
        }

        if (playerStamina != null)
        {
            playerStamina.OnStaminaChanged += OnStaminaChanged;
            OnStaminaChanged(playerStamina.CurrentStamina, playerStamina.MaxStamina);
        }

        // Prevent stale flash overlays or uninitialized null-sprite UI Images/Toggles on spawned character prefabs
        if (whiteFlashImage != null)
        {
            whiteFlashImage.color = new Color(1f, 1f, 1f, 0f);
            whiteFlashImage.raycastTarget = false;
        }
        if (damageFlashImage != null)
        {
            damageFlashImage.color = new Color(1f, 0f, 0f, 0f);
            damageFlashImage.raycastTarget = false;
        }
        SanitizeSpawnedPlayerUI(player);

        UpdateSkillPromptVisibility();
    }

    private static void SanitizeSpawnedPlayerUI(GameObject player)
    {
        if (player == null) return;

        // Guard against any accidental world/overlay UI Image or Toggle embedded in a character prefab with sprite == null
        Image[] embeddedImages = player.GetComponentsInChildren<Image>(true);
        for (int i = 0; i < embeddedImages.Length; i++)
        {
            Image img = embeddedImages[i];
            if (img == null) continue;
            img.raycastTarget = false;
            if (img.sprite == null)
            {
                img.enabled = false;
            }
        }
    }

    private void HideUnnecessaryUI()
    {
        if (bossBarContainer != null) bossBarContainer.SetActive(false);
        if (executePromptText != null) executePromptText.gameObject.SetActive(false);
        if (letterboxGroup != null) letterboxGroup.SetActive(false);
        if (topBar != null) topBar.SetActive(false);
        if (bottomBar != null) bottomBar.SetActive(false);
        if (gameOverPanel != null) gameOverPanel.SetActive(false);
        if (victoryPanel != null) victoryPanel.SetActive(false);
        if (settingsPanel != null) settingsPanel.SetActive(false);

        if (damageFlashImage != null)
        {
            damageFlashImage.color = new Color(1f, 0f, 0f, 0f);
            damageFlashImage.raycastTarget = false;
        }

        if (whiteFlashImage != null)
        {
            whiteFlashImage.color = new Color(1f, 1f, 1f, 0f);
            whiteFlashImage.raycastTarget = false;
        }
    }

    private void BindEndScreenButtons()
    {
        BindButton(retryButton, OnRetryClicked);
        BindButton(returnToHubButton, ReturnToLobby);
        BindButton(victoryRetryButton, OnRetryClicked);
        BindButton(victoryReturnButton, ReturnToLobby);
    }

    private void BindSettingsPanelEvents()
    {
        BindButton(openSettingsButton, ToggleSettingsPanel);
        BindButton(closeSettingsButton, CloseSettingsPanel);
        BindButton(toggleFullscreenButton, OnToggleFullscreenClicked);
        BindButton(exitToLobbyMidGameButton, ReturnToLobby);
        BindButton(exitToStageMapMidGameButton, ReturnToStageMap);
        BindButton(exitToMainMenuMidGameButton, ReturnToMainMenu);

        var prog = GameProgressionManager.Instance;

        if (volumeSlider != null)
        {
            volumeSlider.onValueChanged.RemoveAllListeners();
            volumeSlider.minValue = 0f;
            volumeSlider.maxValue = 1f;
            volumeSlider.SetValueWithoutNotify(prog.MasterVolume);
            volumeSlider.onValueChanged.AddListener(OnVolumeSliderChanged);
        }

        if (bgmVolumeSlider != null)
        {
            bgmVolumeSlider.onValueChanged.RemoveAllListeners();
            bgmVolumeSlider.minValue = 0f;
            bgmVolumeSlider.maxValue = 1f;
            bgmVolumeSlider.SetValueWithoutNotify(prog.BgmVolume);
            bgmVolumeSlider.onValueChanged.AddListener(OnBgmVolumeSliderChanged);
        }

        if (sfxVolumeSlider != null)
        {
            sfxVolumeSlider.onValueChanged.RemoveAllListeners();
            sfxVolumeSlider.minValue = 0f;
            sfxVolumeSlider.maxValue = 1f;
            sfxVolumeSlider.SetValueWithoutNotify(prog.SfxVolume);
            sfxVolumeSlider.onValueChanged.AddListener(OnSfxVolumeSliderChanged);
        }

        if (sensitivitySlider != null)
        {
            sensitivitySlider.onValueChanged.RemoveAllListeners();
            sensitivitySlider.minValue = 0.2f;
            sensitivitySlider.maxValue = 3.0f;
            sensitivitySlider.SetValueWithoutNotify(prog.MouseSensitivity);
            sensitivitySlider.onValueChanged.AddListener(OnSensitivitySliderChanged);
        }
    }

    private static void BindButton(Button btn, UnityEngine.Events.UnityAction action)
    {
        if (btn == null) return;
        btn.onClick.RemoveAllListeners();
        btn.onClick.AddListener(action);
    }

    private bool IsEndScreenOrVnActive()
    {
        if (isDeathSequenceRunning || isVictoryShown) return true;
        if (gameOverPanel != null && gameOverPanel.activeInHierarchy) return true;
        if (victoryPanel != null && victoryPanel.activeInHierarchy) return true;
        if (VNManager.Instance != null && VNManager.Instance.IsPlayingVN) return true;
        return false;
    }

    // =========================================================================
    // SETTINGS / PAUSE MENU
    // =========================================================================

    public void ToggleSettingsPanel()
    {
        if (isSettingsOpen) CloseSettingsPanel();
        else OpenSettingsPanel();
    }

    public void OpenSettingsPanel()
    {
        if (settingsPanel == null || IsEndScreenOrVnActive()) return;

        AudioManager.PlayUI(AudioKeys.UI_Click);
        isSettingsOpen = true;
        settingsPanel.SetActive(true);
        settingsPanel.transform.SetAsLastSibling();
        if (executePromptText != null) executePromptText.gameObject.SetActive(false);
        if (bossBarContainer != null) bossBarContainer.SetActive(false);
        RefreshSettingsUI();

        Time.timeScale = 0f;
        CursorFocusService.SetPauseState(true);
        SelectFirstAvailableControl(closeSettingsButton != null ? closeSettingsButton.gameObject : (volumeSlider != null ? volumeSlider.gameObject : null));
    }

    public void CloseSettingsPanel()
    {
        if (settingsPanel == null) return;

        if (isSettingsOpen)
            AudioManager.PlayUI(AudioKeys.UI_Back);

        isSettingsOpen = false;
        settingsPanel.SetActive(false);

        if (!IsEndScreenOrVnActive())
        {
            Time.timeScale = 1.0f;
            if (bossBarContainer != null && HasLivingActiveBoss())
                bossBarContainer.SetActive(true);
        }
        CursorFocusService.SetPauseState(false);
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);
    }

    private static void SelectFirstAvailableControl(GameObject go)
    {
        if (go != null && go.activeInHierarchy && EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(go);
        }
    }

    public void OnVolumeSliderChanged(float val)
    {
        GameProgressionManager.Instance.SetMasterVolume(val);
        RefreshSettingsUI();
    }

    public void OnBgmVolumeSliderChanged(float val)
    {
        GameProgressionManager.Instance.SetBgmVolume(val);
        RefreshSettingsUI();
    }

    public void OnSfxVolumeSliderChanged(float val)
    {
        GameProgressionManager.Instance.SetSfxVolume(val);
        RefreshSettingsUI();
    }

    public void OnSensitivitySliderChanged(float val)
    {
        GameProgressionManager.Instance.SetMouseSensitivity(val);
        RefreshSettingsUI();
    }

    public void OnToggleFullscreenClicked()
    {
        AudioManager.PlayUI(AudioKeys.UI_Click);
        Screen.fullScreen = !Screen.fullScreen;
        RefreshSettingsUI();
    }

    private void RefreshSettingsUI()
    {
        var prog = GameProgressionManager.Instance;
        if (prog == null) return;
        if (volumeSlider != null)
            volumeSlider.SetValueWithoutNotify(prog.MasterVolume);
        if (bgmVolumeSlider != null)
            bgmVolumeSlider.SetValueWithoutNotify(prog.BgmVolume);
        if (sfxVolumeSlider != null)
            sfxVolumeSlider.SetValueWithoutNotify(prog.SfxVolume);
        if (sensitivitySlider != null)
            sensitivitySlider.SetValueWithoutNotify(prog.MouseSensitivity);

        if (volumeValueText != null)
            volumeValueText.text = SafeFormat(volumeValueFormat, Mathf.RoundToInt(prog.MasterVolume * 100f));
        if (bgmVolumeValueText != null)
            bgmVolumeValueText.text = SafeFormat(volumeValueFormat, Mathf.RoundToInt(prog.BgmVolume * 100f));
        if (sfxVolumeValueText != null)
            sfxVolumeValueText.text = SafeFormat(volumeValueFormat, Mathf.RoundToInt(prog.SfxVolume * 100f));
        if (sensitivityValueText != null)
            sensitivityValueText.text = SafeFormat(sensitivityValueFormat, prog.MouseSensitivity);
        if (fullscreenStatusText != null)
            fullscreenStatusText.text = Screen.fullScreen ? fullscreenOnText : fullscreenOffText;
    }

    // =========================================================================
    // ACTIVE SKILL COOLDOWN INDICATOR (ZERO-GC CHANGE TRACKING)
    // =========================================================================

    private void UpdateSkillPromptVisibility()
    {
        if (executePromptText == null || playerCombat == null) return;

        if (isSettingsOpen || IsEndScreenOrVnActive() || (playerHealth != null && playerHealth.IsDead))
        {
            if (executePromptText.gameObject.activeSelf)
                executePromptText.gameObject.SetActive(false);
            return;
        }

        if (!executePromptText.gameObject.activeSelf)
            executePromptText.gameObject.SetActive(true);

        bool isReady = playerCombat.IsSkillReady;
        bool isRanged = playerCombat.IsRangedArchetype;

        if (isReady)
        {
            if (lastSkillReadyState != 1 || lastSkillIsRanged != isRanged)
            {
                lastSkillReadyState = 1;
                lastSkillIsRanged = isRanged;
                lastSkillCdTenths = -1;
                string modeLabel = isRanged ? rangedSkillLabel : meleeSkillLabel;
                executePromptText.text = SafeFormat(skillReadyFormat, modeLabel);
            }
        }
        else
        {
            int cdTenths = Mathf.Max(0, Mathf.CeilToInt(playerCombat.ActiveSkillCooldownRemaining * 10f));
            if (lastSkillReadyState != 0 || lastSkillCdTenths != cdTenths)
            {
                lastSkillReadyState = 0;
                lastSkillCdTenths = cdTenths;
                executePromptText.text = SafeFormat(skillCooldownFormat, cdTenths * 0.1f);
            }
        }
    }

    // =========================================================================
    // POOLED FLOATING DAMAGE NUMBERS & CURRENCY FEEDBACK (ZERO RUNTIME GC)
    // =========================================================================

    private void InitializeFloatingPools()
    {
        if (rootCanvas == null) return;

        GameObject containerGo = new GameObject("[PooledFloatingTexts]");
        containerGo.transform.SetParent(rootCanvas.transform, false);
        RectTransform containerRt = containerGo.AddComponent<RectTransform>();
        containerRt.anchorMin = Vector2.zero;
        containerRt.anchorMax = Vector2.one;
        containerRt.offsetMin = Vector2.zero;
        containerRt.offsetMax = Vector2.zero;
        pooledFloatingContainer = containerRt;

        int dmgCount = Mathf.Clamp(initialDamageNumberPoolSize, 4, 64);
        for (int i = 0; i < dmgCount; i++)
        {
            damageNumberPool.Push(CreatePooledFloatingItem("PooledDamageText", new Vector2(180f, 50f), TextAlignmentOptions.Center));
        }

        int fbCount = Mathf.Clamp(initialFeedbackPoolSize, 2, 32);
        for (int i = 0; i < fbCount; i++)
        {
            feedbackPool.Push(CreatePooledFloatingItem("PooledFeedbackText", new Vector2(380f, 45f), TextAlignmentOptions.Left));
        }
    }

    private PooledFloatingText CreatePooledFloatingItem(string name, Vector2 size, TextAlignmentOptions alignment)
    {
        Transform parent = pooledFloatingContainer != null ? pooledFloatingContainer : (rootCanvas != null ? rootCanvas.transform : transform);
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);

        RectTransform rt = go.AddComponent<RectTransform>();
        rt.sizeDelta = size;

        TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
        if (cachedFont != null) tmp.font = cachedFont;
        tmp.fontStyle = FontStyles.Bold;
        tmp.alignment = alignment;
        tmp.raycastTarget = false;

        go.SetActive(false);

        return new PooledFloatingText
        {
            GameObject = go,
            RectTransform = rt,
            Label = tmp
        };
    }

    private Camera ResolveMainCamera()
    {
        if (cachedMainCamera == null || !cachedMainCamera.isActiveAndEnabled)
            cachedMainCamera = Camera.main;
        return cachedMainCamera;
    }

    public void SpawnFloatingDamageNumber(float damageAmount, Vector3 worldPos, bool isCriticalOrSkill = false)
    {
        if (rootCanvas == null || !isActiveAndEnabled) return;

        Camera cam = ResolveMainCamera();
        if (cam == null) return;

        Vector3 screenPos = cam.WorldToScreenPoint(worldPos + Vector3.up * 0.4f);
        if (screenPos.z <= 0f) return;

        PooledFloatingText item = damageNumberPool.Count > 0
            ? damageNumberPool.Pop()
            : CreatePooledFloatingItem("PooledDamageText", new Vector2(180f, 50f), TextAlignmentOptions.Center);

        item.RectTransform.position = screenPos + new Vector3(UnityEngine.Random.Range(-22f, 22f), UnityEngine.Random.Range(0f, 18f), 0f);
        item.Label.text = isCriticalOrSkill ? $"{Mathf.RoundToInt(damageAmount)}!" : $"{Mathf.RoundToInt(damageAmount)}";
        item.Label.fontSize = isCriticalOrSkill ? 34f : 26f;
        item.Label.color = isCriticalOrSkill ? new Color(1f, 0.85f, 0.2f, 1f) : Color.white;
        item.GameObject.SetActive(true);
        activeDamageItems.Add(item);

        StartCoroutine(AnimateDamageNumberRoutine(item));
    }

    private IEnumerator AnimateDamageNumberRoutine(PooledFloatingText item)
    {
        const float duration = 0.75f;
        float elapsed = 0f;
        Color baseColor = item.Label.color;

        while (elapsed < duration && item.GameObject != null)
        {
            if (isSettingsOpen)
            {
                yield return null;
                continue;
            }
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;
            item.RectTransform.position += Vector3.up * (75f * Time.unscaledDeltaTime);
            item.Label.color = new Color(baseColor.r, baseColor.g, baseColor.b, Mathf.Lerp(1f, 0f, t));
            yield return null;
        }

        activeDamageItems.Remove(item);
        if (item.GameObject != null)
        {
            item.GameObject.SetActive(false);
            damageNumberPool.Push(item);
        }
    }

    public void SpawnFloatingFeedback(string iconSymbol, string label, int amount, Color textColor, Vector3 worldPos, string suffix = "")
    {
        if (rootCanvas == null || !isActiveAndEnabled) return;

        PooledFloatingText item = feedbackPool.Count > 0
            ? feedbackPool.Pop()
            : CreatePooledFloatingItem("PooledFeedbackText", new Vector2(380f, 45f), TextAlignmentOptions.Left);

        float stackOffset = (activeFloatingCount % 5) * 30f;

        if (topLeftFloatingAnchor != null)
        {
            item.RectTransform.position = topLeftFloatingAnchor.position - new Vector3(0f, stackOffset, 0f);
        }
        else if (starDustText != null)
        {
            item.RectTransform.position = starDustText.rectTransform.position + new Vector3(10f, -38f - stackOffset, 0f);
        }
        else
        {
            item.RectTransform.anchorMin = new Vector2(0f, 1f);
            item.RectTransform.anchorMax = new Vector2(0f, 1f);
            item.RectTransform.pivot = new Vector2(0f, 1f);
            item.RectTransform.anchoredPosition = new Vector2(36f, -115f - stackOffset);
        }

        if (amount <= 0 && !string.IsNullOrEmpty(label))
        {
            item.Label.text = string.IsNullOrEmpty(iconSymbol) ? label : $"{iconSymbol} {label}";
        }
        else
        {
            item.Label.text = SafeFormat(floatingGainFormat, iconSymbol, amount, suffix);
        }
        item.Label.fontSize = 26f;
        item.Label.color = textColor;
        item.GameObject.SetActive(true);
        activeFeedbackItems.Add(item);

        StartCoroutine(AnimateFloatingFeedbackRoutine(item));
    }

    private IEnumerator AnimateFloatingFeedbackRoutine(PooledFloatingText item)
    {
        activeFloatingCount++;
        const float duration = 1.2f;
        const float floatSpeed = 52f;
        float elapsed = 0f;
        Color baseColor = item.Label.color;

        while (elapsed < duration && item.GameObject != null)
        {
            if (isSettingsOpen)
            {
                yield return null;
                continue;
            }
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / duration;

            item.RectTransform.position += Vector3.up * (floatSpeed * Time.unscaledDeltaTime);

            float alpha = t < 0.35f ? 1f : Mathf.Lerp(1f, 0f, (t - 0.35f) / 0.65f);
            item.Label.color = new Color(baseColor.r, baseColor.g, baseColor.b, alpha);
            yield return null;
        }

        activeFloatingCount = Mathf.Max(0, activeFloatingCount - 1);
        activeFeedbackItems.Remove(item);
        if (item.GameObject != null)
        {
            item.GameObject.SetActive(false);
            feedbackPool.Push(item);
        }
    }

    // =========================================================================
    // PLAYER & BOSS STATUS BARS
    // =========================================================================

    private void OnHealthChanged(float current, float max)
    {
        if (hpFillImage != null && max > 0f)
        {
            hpFillImage.fillAmount = Mathf.Clamp01(current / max);
            if (tintHpBarByMilestone && GameProgressionManager.Instance != null)
                hpFillImage.color = GameProgressionManager.Instance.GetProgressionUiThemeColor();
        }
    }

    private void OnStaminaChanged(float current, float max)
    {
        if (staminaFillImage != null && max > 0f)
            staminaFillImage.fillAmount = Mathf.Clamp01(current / max);
    }

    private void OnCurrencyChanged(int starDust, int shatteredCore)
    {
        if (starDustText != null)
            starDustText.text = SafeFormat(starDustCounterFormat, starDust);
        if (shatteredCoreText != null)
            shatteredCoreText.text = SafeFormat(shatteredCoreCounterFormat, shatteredCore);
    }

    public void RegisterActiveBoss(EnemyController boss)
    {
        if (boss != null && !boss.IsDead)
        {
            activeBosses.Add(boss);
        }
    }

    /// <summary>
    /// Unregisters a boss on death/disable. Returns true if another live boss still remains active.
    /// </summary>
    public bool UnregisterActiveBoss(EnemyController boss)
    {
        if (boss != null)
        {
            activeBosses.Remove(boss);
        }

        PruneDeadBosses();
        if (activeBosses.Count == 0)
        {
            HideBossBar();
            return false;
        }

        // Switch Boss Bar immediately to the next living boss (e.g. Twin-Boss wave)
        foreach (EnemyController remaining in activeBosses)
        {
            if (remaining != null && !remaining.IsDead)
            {
                ShowBossBar(remaining.EnemyDisplayName, remaining.CurrentHealth, remaining.MaxHealth, remaining.CurrentStagger, remaining.MaxStagger);
                break;
            }
        }
        return true;
    }

    private bool HasLivingActiveBoss()
    {
        PruneDeadBosses();
        return activeBosses.Count > 0;
    }

    private void PruneDeadBosses()
    {
        if (activeBosses.Count == 0) return;
        bossPruneBuffer.Clear();
        foreach (EnemyController b in activeBosses)
        {
            if (b == null || b.IsDead || !b.gameObject.activeInHierarchy)
            {
                bossPruneBuffer.Add(b);
            }
        }
        for (int i = 0; i < bossPruneBuffer.Count; i++)
        {
            activeBosses.Remove(bossPruneBuffer[i]);
        }
    }

    public void ShowBossBar(string bossName, float currentHp, float maxHp, float stagger, float maxStagger)
    {
        if (IsEndScreenOrVnActive() || isSettingsOpen) return;
        if (bossBarContainer != null) bossBarContainer.SetActive(true);
        if (bossNameText != null && !string.IsNullOrWhiteSpace(bossName)) bossNameText.text = bossName;
        UpdateBossHealth(currentHp, maxHp);
        UpdateBossStagger(stagger, maxStagger);
    }

    public void UpdateBossHealth(float currentHp, float maxHp)
    {
        if (bossHpFillImage != null && maxHp > 0f)
            bossHpFillImage.fillAmount = Mathf.Clamp01(currentHp / maxHp);
    }

    public void UpdateBossStagger(float currentStagger, float maxStagger)
    {
        if (bossStaggerFillImage != null && maxStagger > 0f)
            bossStaggerFillImage.fillAmount = Mathf.Clamp01(currentStagger / maxStagger);
    }

    public void HideBossBar()
    {
        if (bossBarContainer != null) bossBarContainer.SetActive(false);
    }

    // =========================================================================
    // CINEMATIC BARS & SCREEN FLASHES
    // =========================================================================

    public void SetCinematicBars(bool active)
    {
        if (letterboxGroup != null) letterboxGroup.SetActive(active);
        if (topBar != null) topBar.SetActive(active);
        if (bottomBar != null) bottomBar.SetActive(active);
    }

    public void TriggerWhiteFlash(float duration = 0.12f)
    {
        if (whiteFlashImage == null || !isActiveAndEnabled) return;
        if (whiteFlashCoroutine != null) StopCoroutine(whiteFlashCoroutine);
        whiteFlashCoroutine = StartCoroutine(DoWhiteFlashRoutine(Mathf.Max(0.02f, duration)));
    }

    private IEnumerator DoWhiteFlashRoutine(float duration)
    {
        whiteFlashImage.color = new Color(1f, 1f, 1f, 0.9f);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float alpha = Mathf.Lerp(0.9f, 0f, elapsed / duration);
            whiteFlashImage.color = new Color(1f, 1f, 1f, alpha);
            yield return null;
        }
        whiteFlashImage.color = new Color(1f, 1f, 1f, 0f);
        whiteFlashCoroutine = null;
    }

    public void TriggerDamageFlash()
    {
        if (damageFlashImage == null || !isActiveAndEnabled) return;
        if (damageFlashCoroutine != null) StopCoroutine(damageFlashCoroutine);
        damageFlashCoroutine = StartCoroutine(DoDamageFlashRoutine());
    }

    private IEnumerator DoDamageFlashRoutine()
    {
        damageFlashImage.color = new Color(1f, 0f, 0f, 0.35f);
        float elapsed = 0f;
        const float duration = 0.3f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float alpha = Mathf.Lerp(0.35f, 0f, elapsed / duration);
            damageFlashImage.color = new Color(1f, 0f, 0f, alpha);
            yield return null;
        }
        damageFlashImage.color = new Color(1f, 0f, 0f, 0f);
        damageFlashCoroutine = null;
    }

    // =========================================================================
    // GAME OVER & VICTORY SCREENS
    // =========================================================================

    /// <summary>
    /// Clean HUD toggle hook used by ShowcaseSandboxController (F1) to hide/show ALL BattleHUD canvases cleanly for OBS recording.
    /// </summary>
    public void SetHudVisibilityForRecording(bool visible)
    {
        if (rootCanvas != null)
        {
            rootCanvas.enabled = visible;
        }
        else
        {
            Canvas c = GetComponentInParent<Canvas>();
            if (c != null) c.enabled = visible;
        }
    }

    public void ShowGameOverScreen()
    {
        if (ShowcaseSandboxController.IsSandboxModeActive) return;
        if (isDeathSequenceRunning || isVictoryShown) return;

        isDeathSequenceRunning = true;
        if (isSettingsOpen && settingsPanel != null)
        {
            isSettingsOpen = false;
            settingsPanel.SetActive(false);
        }
        CursorFocusService.SetPauseState(false);

        if (VNManager.Instance != null && VNManager.Instance.IsPlayingVN)
        {
            VNManager.Instance.ForceCancelDialogue();
        }

        HideBossBar();
        SetCinematicBars(false);
        if (executePromptText != null) executePromptText.gameObject.SetActive(false);

        if (isActiveAndEnabled)
        {
            StartCoroutine(LiminalDeathScreenSequenceRoutine());
        }
    }

    private IEnumerator LiminalDeathScreenSequenceRoutine()
    {
        CursorFocusService.SetEndScreenState(true);
        Time.timeScale = 0.15f;

        string chosenQuote = (deathScreenQuotes != null && deathScreenQuotes.Length > 0)
            ? deathScreenQuotes[UnityEngine.Random.Range(0, deathScreenQuotes.Length)]
            : "Another wish shattered into static...";

        if (runtimeBlackDeathOverlay == null && rootCanvas != null)
        {
            runtimeBlackDeathOverlay = new GameObject("LiminalDeathBlackScreen");
            runtimeBlackDeathOverlay.transform.SetParent(rootCanvas.transform, false);
            runtimeBlackDeathOverlay.transform.SetAsLastSibling();

            RectTransform bgRt = runtimeBlackDeathOverlay.AddComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;

            Image blackImg = runtimeBlackDeathOverlay.AddComponent<Image>();
            blackImg.color = new Color(0.02f, 0.01f, 0.03f, 0.98f);
            blackImg.raycastTarget = true;

            runtimeBlackDeathCanvasGroup = runtimeBlackDeathOverlay.AddComponent<CanvasGroup>();
            runtimeBlackDeathCanvasGroup.alpha = 0f;

            if (deathFloatingQuoteText == null)
            {
                GameObject quoteGo = new GameObject("DeathFloatingQuoteText");
                quoteGo.transform.SetParent(runtimeBlackDeathOverlay.transform, false);

                RectTransform qRt = quoteGo.AddComponent<RectTransform>();
                qRt.anchorMin = new Vector2(0.1f, 0.35f);
                qRt.anchorMax = new Vector2(0.9f, 0.65f);
                qRt.offsetMin = Vector2.zero;
                qRt.offsetMax = Vector2.zero;

                deathFloatingQuoteText = quoteGo.AddComponent<TextMeshProUGUI>();
                if (cachedFont != null) deathFloatingQuoteText.font = cachedFont;
                deathFloatingQuoteText.fontSize = 34f;
                deathFloatingQuoteText.fontStyle = FontStyles.Italic;
                deathFloatingQuoteText.alignment = TextAlignmentOptions.Center;
                deathFloatingQuoteText.color = new Color(0.96f, 0.94f, 0.98f, 1f);
                deathFloatingQuoteText.raycastTarget = false;
            }
        }

        if (runtimeBlackDeathOverlay != null)
        {
            runtimeBlackDeathOverlay.SetActive(true);
            runtimeBlackDeathOverlay.transform.SetAsLastSibling();
        }

        if (deathFloatingQuoteText != null)
        {
            deathFloatingQuoteText.raycastTarget = false;
            deathFloatingQuoteText.text = chosenQuote;
            deathFloatingQuoteText.gameObject.SetActive(true);
        }

        const float fadeDuration = 0.45f;
        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            if (runtimeBlackDeathCanvasGroup != null)
                runtimeBlackDeathCanvasGroup.alpha = Mathf.Clamp01(elapsed / fadeDuration);
            yield return null;
        }
        if (runtimeBlackDeathCanvasGroup != null)
            runtimeBlackDeathCanvasGroup.alpha = 1f;

        yield return new WaitForSecondsRealtime(Mathf.Max(0.8f, deathQuoteHoldDuration));

        if (autoWarpToHubAfterDeathQuote && Application.CanStreamedLevelBeLoaded(lobbySceneName))
        {
            ReturnToLobby();
        }
        else
        {
            if (runtimeBlackDeathOverlay != null)
                runtimeBlackDeathOverlay.SetActive(false);
            if (deathFloatingQuoteText != null)
                deathFloatingQuoteText.gameObject.SetActive(false);

            Time.timeScale = 0f;
            gameOverOpenedFrame = Time.frameCount;

            if (gameOverPanel != null)
            {
                gameOverPanel.SetActive(true);
                gameOverPanel.transform.SetAsLastSibling();
            }

            SelectFirstAvailableControl(retryButton != null ? retryButton.gameObject : (returnToHubButton != null ? returnToHubButton.gameObject : null));
        }
    }

    public void ShowVictoryScreen()
    {
        if (ShowcaseSandboxController.IsSandboxModeActive) return;
        if (isVictoryShown || isDeathSequenceRunning) return;

        isVictoryShown = true;
        victoryOpenedFrame = Time.frameCount;

        if (isSettingsOpen && settingsPanel != null)
        {
            isSettingsOpen = false;
            settingsPanel.SetActive(false);
        }
        CursorFocusService.SetPauseState(false);

        HideBossBar();
        SetCinematicBars(false);
        if (executePromptText != null) executePromptText.gameObject.SetActive(false);

        SaveCurrency();
        AudioManager.PlayEndScreenStinger(true);

        if (victoryPanel != null)
        {
            victoryPanel.SetActive(true);
            victoryPanel.transform.SetAsLastSibling();
            UpdateScoreSummaryDisplay();
        }

        CursorFocusService.SetEndScreenState(true);
        Time.timeScale = 0.3f;
        SelectFirstAvailableControl(victoryReturnButton != null ? victoryReturnButton.gameObject : (victoryRetryButton != null ? victoryRetryButton.gameObject : null));
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private GameObject directorFallbackVictoryPreview;

    /// <summary>
    /// Preview-only Clear / Loot Victory Screen hook for Unified Showcase Director (Beat 4).
    /// Strictly NEVER writes PlayerPrefs, currency, or stage unlocks, and can be toggled cleanly back off.
    /// </summary>
    public void ShowVictoryPreviewForDirector(bool open)
    {
        if (!ShowcaseSandboxController.IsSandboxModeActive) return;

        if (!open)
        {
            if (victoryPanel != null) victoryPanel.SetActive(false);
            if (directorFallbackVictoryPreview != null) directorFallbackVictoryPreview.SetActive(false);
            CursorFocusService.SetEndScreenState(false);
            Time.timeScale = 1.0f;
            return;
        }

        if (isSettingsOpen && settingsPanel != null)
        {
            isSettingsOpen = false;
            settingsPanel.SetActive(false);
        }
        CursorFocusService.SetPauseState(false);
        HideBossBar();
        SetCinematicBars(false);

        AudioManager.PlayEndScreenStinger(true);

        if (victoryPanel != null)
        {
            victoryPanel.SetActive(true);
            victoryPanel.transform.SetAsLastSibling();
            UpdateScoreSummaryDisplay();
            if (scoreSummaryText != null)
            {
                scoreSummaryText.text =
                    "<b>STAGE CLEAR — RANK S</b>\n" +
                    "<color=#FFE040>+ [STAR DUST] : 420 (PREVIEW)</color>\n" +
                    "<color=#F259FF>+ [SHATTERED CORE] : 3 (PREVIEW)</color>\n" +
                    "<color=#00FFAA>[FIRST-CLEAR BONUS!] +150 STAR DUST | +1 CORE</color>\n" +
                    "<color=#AAAAAA><size=16>[DIRECTOR PREVIEW ONLY — NO SAVE DATA WRITTEN]</size></color>";
            }
        }
        else
        {
            EnsureDirectorFallbackVictoryPreview();
            if (directorFallbackVictoryPreview != null)
            {
                directorFallbackVictoryPreview.SetActive(true);
                directorFallbackVictoryPreview.transform.SetAsLastSibling();
            }
        }

        CursorFocusService.SetEndScreenState(true);
        Time.timeScale = 0.25f;
    }

    private void EnsureDirectorFallbackVictoryPreview()
    {
        if (directorFallbackVictoryPreview != null) return;
        Canvas hostCanvas = rootCanvas != null ? rootCanvas : GetComponentInParent<Canvas>();
        if (hostCanvas == null) return;

        directorFallbackVictoryPreview = new GameObject("DirectorFallback_VictoryPreview");
        directorFallbackVictoryPreview.transform.SetParent(hostCanvas.transform, false);
        RectTransform rt = directorFallbackVictoryPreview.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(720f, 320f);

        Image bg = directorFallbackVictoryPreview.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.06f, 0.14f, 0.92f);

        GameObject txtGo = new GameObject("PreviewText");
        txtGo.transform.SetParent(directorFallbackVictoryPreview.transform, false);
        RectTransform trt = txtGo.AddComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(24f, 20f);
        trt.offsetMax = new Vector2(-24f, -20f);

        TextMeshProUGUI tmp = txtGo.AddComponent<TextMeshProUGUI>();
        if (cachedFont != null) tmp.font = cachedFont;
        tmp.fontSize = 24f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;
        tmp.raycastTarget = false;
        tmp.text =
            "<b><size=32><color=#7CE8FF>STAGE CLEAR — RANK S</color></size></b>\n\n" +
            "<color=#FFE040>+ [STAR DUST] : 420 (LOOT PREVIEW)</color>\n" +
            "<color=#F259FF>+ [SHATTERED CORE] : 3 (LOOT PREVIEW)</color>\n" +
            "<color=#00FFAA>[FIRST-CLEAR BONUS!] +150 STAR DUST | +1 CORE</color>\n\n" +
            "<color=#CCCCCC><size=16>[DIRECTOR PREVIEW ONLY — NO SAVE DATA WRITTEN | Press F9 -> Close Preview]</size></color>";
    }
#endif

    private void UpdateScoreSummaryDisplay()
    {
        if (playerHealth == null) return;

        if (scoreSummaryText == null && victoryPanel != null)
        {
            Transform existing = victoryPanel.transform.Find("AutoScoreSummaryText");
            if (existing != null)
            {
                existing.TryGetComponent(out scoreSummaryText);
            }
            else
            {
                GameObject summaryGo = new GameObject("AutoScoreSummaryText");
                summaryGo.transform.SetParent(victoryPanel.transform, false);
                RectTransform rt = summaryGo.AddComponent<RectTransform>();
                rt.sizeDelta = new Vector2(680f, 220f);
                rt.anchoredPosition = new Vector2(0f, -20f);

                scoreSummaryText = summaryGo.AddComponent<TextMeshProUGUI>();
                if (cachedFont != null) scoreSummaryText.font = cachedFont;
                scoreSummaryText.fontSize = 22f;
                scoreSummaryText.alignment = TextAlignmentOptions.Center;
                scoreSummaryText.color = Color.white;
                scoreSummaryText.raycastTarget = false;
            }
        }

        if (scoreSummaryText == null) return;
        scoreSummaryText.raycastTarget = false;

        var prog = GameProgressionManager.Instance;
        string rankLetter = prog != null ? prog.CurrentRankLetter : "E";
        int totalStarDust = prog != null ? prog.StarDust : playerHealth.StarDust;
        int totalCore = prog != null ? prog.ShatteredCore : playerHealth.ShatteredCore;

        string firstClearLine = (prog != null && prog.LastClearWasFirstTime)
            ? SafeFormat(victoryFirstClearBonusFormat, prog.LastFirstClearStarDustBonus, prog.LastFirstClearCoreBonus)
            : string.Empty;

        string rankPromoteLine = (prog != null && !string.IsNullOrEmpty(prog.LastUnlockedRankLetter))
            ? SafeFormat(victoryRankPromotionFormat, prog.LastUnlockedRankLetter, prog.CurrentRankZoneName, prog.CurrentRankStoryLine)
            : string.Empty;

        string headerLine = SafeFormat(victoryHeaderFormat, rankLetter);
        string dustLine = SafeFormat(victoryStarDustLineFormat, playerHealth.StageStarDustEarned, totalStarDust);
        string coreLine = SafeFormat(victoryShatteredCoreLineFormat, playerHealth.StageShatteredCoreEarned, totalCore);

        bool isEndgameClear = (prog != null && prog.ActiveStageData != null && prog.ActiveStageData.isFinalBossStage)
            || (prog != null && prog.SelectedStageIndex >= Mathf.Max(0, prog.ActiveStageCount - 1));
        string endgameLine = isEndgameClear ? endgameClearBanner : string.Empty;

        scoreSummaryText.text = $"{headerLine}\n{dustLine}\n{coreLine}{firstClearLine}{rankPromoteLine}{endgameLine}";
    }

    // =========================================================================
    // SCENE TRANSITIONS
    // =========================================================================

    public void OnRetryClicked()
    {
        if (isLoadingScene) return;
        isLoadingScene = true;
        AudioManager.PlayUI(AudioKeys.UI_Confirm);
        Time.timeScale = 1.0f;
        EnemyController.GlobalFreezeAI = false;

        if (playerHealth != null)
            playerHealth.RestartStage();
        else
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    public void ReturnToStageMap()
    {
        if (isLoadingScene) return;
        string target = Application.CanStreamedLevelBeLoaded(stageMapSceneName)
            ? stageMapSceneName
            : (Application.CanStreamedLevelBeLoaded(lobbySceneName) ? lobbySceneName : null);
        if (string.IsNullOrEmpty(target)) return;

        isLoadingScene = true;
        AudioManager.PlayUI(AudioKeys.UI_Back);
        SaveCurrency();
        Time.timeScale = 1.0f;
        EnemyController.GlobalFreezeAI = false;
        SceneManager.LoadScene(target);
    }

    public void ReturnToLobby()
    {
        if (isLoadingScene) return;
        if (!Application.CanStreamedLevelBeLoaded(lobbySceneName)) return;

        isLoadingScene = true;
        AudioManager.PlayUI(AudioKeys.UI_Back);
        SaveCurrency();
        Time.timeScale = 1.0f;
        EnemyController.GlobalFreezeAI = false;
        SceneManager.LoadScene(lobbySceneName);
    }

    public void ReturnToMainMenu()
    {
        if (isLoadingScene) return;
        string target = Application.CanStreamedLevelBeLoaded(mainMenuSceneName)
            ? mainMenuSceneName
            : (Application.CanStreamedLevelBeLoaded(lobbySceneName) ? lobbySceneName : null);
        if (string.IsNullOrEmpty(target)) return;

        isLoadingScene = true;
        AudioManager.PlayUI(AudioKeys.UI_Back);
        SaveCurrency();
        Time.timeScale = 1.0f;
        EnemyController.GlobalFreezeAI = false;
        SceneManager.LoadScene(target);
    }

    private void SaveCurrency()
    {
        if (GameProgressionManager.Instance != null)
        {
            GameProgressionManager.Instance.SaveToPrefs();
        }
    }

    private static string SafeFormat(string format, params object[] args)
    {
        if (string.IsNullOrEmpty(format)) return string.Empty;
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            return format;
        }
    }
}
