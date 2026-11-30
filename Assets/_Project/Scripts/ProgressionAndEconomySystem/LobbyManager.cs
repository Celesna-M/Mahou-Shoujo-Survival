using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[System.Serializable]
public class CharacterProfileData
{
    [Tooltip("Primary Single Source of Truth. When assigned, its name, role, stats, archetype, and color automatically drive this card and combat spawn.")]
    public CharacterData_SO characterData;

    [Header("Fallback Profile (Used Only When CharacterData_SO Is Empty)")]
    public string characterId = "CHAR_01";
    public string characterName = "HIKARI";
    public CharacterCombatArchetype combatArchetype = CharacterCombatArchetype.MeleeStriker;
    [TextArea(1, 2)]
    public string characterRoleAndLore = "Balanced Striker | Fast melee combos & responsive dodge cancel.";
    public float baseMaxHealth = 110f;
    public float baseAttackDamage = 24f;
    public float baseMoveSpeed = 5.2f;
    public Color themeColor = new Color(0.92f, 0.28f, 0.58f, 1f);

    [Header("UI & 3D References")]
    public Button cardButton;
    public Image cardBackground;
    [Tooltip("Optional child TMP label on this card. If assigned, displays the character name.")]
    public TextMeshProUGUI cardLabelText;
    public GameObject characterPreviewObject;
}

public class ScrollRectDragForwarder : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
{
    private ScrollRect targetScrollRect;

    public void Initialize(ScrollRect scrollRect) => targetScrollRect = scrollRect;
    public void OnBeginDrag(PointerEventData eventData) { if (targetScrollRect != null) targetScrollRect.OnBeginDrag(eventData); }
    public void OnDrag(PointerEventData eventData) { if (targetScrollRect != null) targetScrollRect.OnDrag(eventData); }
    public void OnEndDrag(PointerEventData eventData) { if (targetScrollRect != null) targetScrollRect.OnEndDrag(eventData); }
    public void OnScroll(PointerEventData eventData) { if (targetScrollRect != null) targetScrollRect.OnScroll(eventData); }
}

/// <summary>
/// Scene 2: The Lobby / Hub Manager (Single Source of Truth, Inspector-Editable, Zero-GC Edition)
/// - Completely decoupled from hidden global text configs: all Lobby UI text templates are directly editable in this Inspector.
/// - CharacterData_SO is the Single Source of Truth for character name, role, stats, archetype, and theme color.
/// - Static scene button/header labels are never silently overwritten; edit them directly on their TMP objects.
/// </summary>
public class LobbyManager : MonoBehaviour
{
    [Header("1. Scene Navigation")]
    [Tooltip("Stage selection scene loaded when clicking Select Stage / Start Battle.")]
    [SerializeField] private string stageMapSceneName = "StageMap";
    [Tooltip("Main menu scene loaded when clicking Back to Main Menu.")]
    [SerializeField] private string mainMenuSceneName = "MainMenu";
    [Tooltip("Fallback combat scene if StageMap is not in Build Settings.")]
    [SerializeField] private string fallbackActionSceneName = "The Action";
    [SerializeField] private Button startBattleButton;
    [SerializeField] private Button backToMainMenuButton;
    [SerializeField] private Button quitButton;

    [Header("2. Economy Display")]
    [SerializeField] private TextMeshProUGUI starDustText;
    [SerializeField] private TextMeshProUGUI shatteredCoreText;

    [Header("3. Character Roster & Selection")]
    [Tooltip("Optional parallel list of CharacterData_SO (also supported directly on each card in 'characters').")]
    [SerializeField] private List<CharacterData_SO> characterDataAssets = new List<CharacterData_SO>();
    [SerializeField] private ScrollRect characterScrollRect;
    [SerializeField] private float mouseWheelScrollSensitivity = 0.15f;
    [SerializeField] private List<CharacterProfileData> characters = new List<CharacterProfileData>();
    [SerializeField] private TextMeshProUGUI selectedCharacterNameText;
    [SerializeField] private TextMeshProUGUI selectedCharacterLoreText;
    [SerializeField] private TextMeshProUGUI combinedStatsSummaryText;

    [Header("4. Hub Upgrades (Vitality / Stamina / Raw Power)")]
    [Tooltip("Use GDD scaling cost formula: BaseCost * (Level * 1.5).")]
    [SerializeField] private bool useGddUpgradeCostFormula = true;
    [SerializeField] private Button upgradeMaxHpButton;
    [SerializeField] private TextMeshProUGUI upgradeMaxHpText;
    [SerializeField] private int baseHpUpgradeCost = 30;
    [SerializeField] private int hpCostIncreasePerLevel = 15;
    [SerializeField] private float bonusMaxHpPerUpgrade = 25f;

    [SerializeField] private Button upgradeStaminaButton;
    [SerializeField] private TextMeshProUGUI upgradeStaminaText;
    [SerializeField] private int baseStaminaUpgradeCost = 25;
    [SerializeField] private int staminaCostIncreasePerLevel = 15;
    [SerializeField] private float bonusStaminaRegenPerUpgrade = 4.0f;
    [SerializeField] private float bonusDodgeReductionPerUpgrade = 1.5f;

    [SerializeField] private Button upgradeAttackButton;
    [SerializeField] private TextMeshProUGUI upgradeAttackText;
    [SerializeField] private int baseAttackCoreCost = 1;
    [SerializeField] private float bonusAttackPerUpgrade = 4f;

    [Header("5. UI Text Templates (Easily Editable in Inspector)")]
    [Tooltip("Show the player's current Rank badge next to the selected character name.")]
    [SerializeField] private bool showRankBadgeInTitle = true;
    [Tooltip("Append the current Rank story line underneath the character role description.")]
    [SerializeField] private bool showRankStoryInLore = false;
    [Tooltip("Append the milestone flavor line at the bottom of the Combined Stats Summary.")]
    [SerializeField] private bool showMilestoneInStatsSummary = false;

    [Tooltip("{0} = Star Dust count")]
    [SerializeField] private string starDustFormat = "STAR DUST : {0}";
    [Tooltip("{0} = Shattered Core count")]
    [SerializeField] private string shatteredCoreFormat = "SHATTERED CORE : {0}";
    [Tooltip("Used only if Shattered Core Text is unassigned. {0} = Star Dust, {1} = Shattered Core")]
    [SerializeField] private string combinedCurrencyFormat = "STAR DUST : {0}  |  CORE : {1}";

    [Tooltip("{0} = Character Name (used when Show Rank Badge In Title is off)")]
    [SerializeField] private string selectedCharTitleFormat = "<b>{0}</b>";
    [Tooltip("{0} = Character Name, {1} = Rank Letter")]
    [SerializeField] private string selectedCharTitleWithRankFormat = "<b>{0}</b>  <color=#FFD700>[RANK {1}]</color>";

    [Tooltip("{0} = Character Role/Lore (used when Show Rank Story In Lore is off)")]
    [SerializeField] private string selectedCharLoreFormat = "{0}";
    [Tooltip("{0} = Character Role/Lore, {1} = Rank Story Line")]
    [SerializeField] private string selectedCharLoreWithStoryFormat = "{0}\n<color=#FF99BB>{1}</color>";

    [TextArea(4, 6)]
    [Tooltip("{0}=Rank, {1}=Zone, {2}=TotalHP, {3}=BaseHP, {4}=BonusHP, {5}=HpLv, {6}=BonusStamRegen, {7}=DodgeReduce, {8}=StamLv, {9}=TotalATK, {10}=BaseATK, {11}=BonusATK, {12}=AtkLv")]
    [SerializeField]
    private string combinedStatsSummaryFormat =
        "<b>RANK {0} — STATUS SUMMARY</b>\n" +
        "HP : <b><color=#40FF80>{2:F0}</color></b> (Base {3:F0} + {4:F0} | Lv.{5})\n" +
        "STAMINA : <b><color=#66E0FF>+{6:F0}/s Regen, -{7:F1} Dodge</color></b> (Lv.{8})\n" +
        "ATK : <b><color=#FF6699>{9:F0}</color></b> (Base {10:F0} + {11:F0} | Lv.{12})";

    [TextArea(2, 3)]
    [Tooltip("{0} = Bonus HP Gain, {1} = Star Dust Cost, {2} = Current Level, {3} = Total HP")]
    [SerializeField]
    private string upgradeHpFormat =
        "<b>VITALITY (+{0:F0} MAX HP)</b>\nCost: {1} Star Dust  |  Lv.{2} ({3:F0} HP)";

    [TextArea(2, 3)]
    [Tooltip("{0} = Regen Gain, {1} = Dodge Cost Reduction, {2} = Star Dust Cost, {3} = Current Level")]
    [SerializeField]
    private string upgradeStaminaFormat =
        "<b>STAMINA (+{0:F0} Regen / -{1:F1} Dodge)</b>\nCost: {2} Star Dust  |  Lv.{3}";

    [TextArea(2, 3)]
    [Tooltip("{0} = Bonus ATK Gain, {1} = Core Cost, {2} = Current Level, {3} = Total ATK")]
    [SerializeField]
    private string upgradeAttackFormat =
        "<b>RAW POWER (+{0:F0} ATK)</b>\nCost: {1} Core  |  Lv.{2} ({3:F0} ATK)";

    [Tooltip("{0} = Volume % (0-100)")]
    [SerializeField] private string volumeValueFormat = "{0}%";
    [Tooltip("{0:F1} = Mouse Sensitivity")]
    [SerializeField] private string sensitivityValueFormat = "{0:F1}x";
    [SerializeField] private string fullscreenOnText = "FULLSCREEN";
    [SerializeField] private string fullscreenOffText = "WINDOWED";

    [Header("6. Settings Panel")]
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
    [SerializeField] private Button resetSaveDataButton;
    [SerializeField] private Button closeSettingsButton;

    [Header("7. Optional Mascot & Flavor UI (Leave Unassigned If Unused)")]
    [SerializeField] private TextMeshProUGUI milestoneFlavorText;
    [SerializeField] private Image[] milestoneAccentImages;
    [SerializeField] private Button mascotInteractButton;
    [SerializeField] private Image mascotPortraitImage;
    [SerializeField] private GameObject mascotDialogueBoxPanel;
    [SerializeField] private TextMeshProUGUI mascotSpeakerNameText;
    [SerializeField] private TextMeshProUGUI mascotDialogueBodyText;
    [SerializeField] private bool showMascotGreetingOnEnterHub = false;
    [SerializeField] private bool useTypewriterEffectOnDialogue = true;
    [SerializeField] private float typewriterCharInterval = 0.02f;
    [SerializeField] private string mascotSpeakerName = "KYU-DOLL";
    [TextArea(2, 3)]
    [SerializeField]
    private string[] mascotDialogues =
    {
        "\"Ready for the next rift? Check your upgrades before deploying.\"",
        "\"Star Dust reinforces your Vitality and Stamina. Shattered Cores sharpen your Attack.\"",
        "\"Every Magical Girl fights differently. Pick the archetype that matches your style.\""
    };
    [Tooltip("Disabled by default so upgrade buttons stay clean and compact.")]
    [SerializeField] private bool appendItemLoreUnderUpgrades = false;
    [SerializeField] private TextMeshProUGUI upgrade1VitalityLoreText;
    [SerializeField] private TextMeshProUGUI upgrade2StaminaLoreText;
    [SerializeField] private TextMeshProUGUI upgrade3RawPowerLoreText;
    [TextArea(1, 2)]
    [SerializeField] private string upgrade1VitalityLore = "Reinforces maximum Vitality using crystallized Star Dust.";
    [TextArea(1, 2)]
    [SerializeField] private string upgrade2StaminaLore = "Improves Stamina recovery speed and reduces Dodge cost.";
    [TextArea(1, 2)]
    [SerializeField] private string upgrade3RawPowerLore = "Channels Shattered Cores to permanently boost Attack Power.";

    private int currentCharacterIndex = 0;
    private int lastMascotQuoteIndex = -1;
    private Coroutine mascotTypewriterCoroutine;
    private WaitForSecondsRealtime cachedTypewriterWait;
    private float cachedTypewriterInterval = -1f;
    private Image cachedStartBattleImage;
    private bool isSubscribedToProgression;

    private void Reset()
    {
        EnsureDefaultCharacters();
    }

    private void Awake()
    {
        EnsureDefaultCharacters();
        if (startBattleButton != null)
            startBattleButton.TryGetComponent(out cachedStartBattleImage);
    }

    private void Start()
    {
        Time.timeScale = 1.0f;
        CursorFocusService.RefreshCursorState();

        var prog = GameProgressionManager.Instance;
        prog.LoadFromPrefs();

        ConfigureMouseScrollRect();
        BindHubListeners();
        BindSettingsPanelListeners();
        SubscribeToProgressionEvents();

        if (settingsPanel != null)
            settingsPanel.SetActive(false);

        int savedCharIdx = Mathf.Clamp(prog.SelectedCharacterIndex, 0, Mathf.Max(0, characters.Count - 1));
        SelectCharacterByIndex(savedCharIdx, playSound: false);
        RefreshSettingsUI();

        if (showMascotGreetingOnEnterHub && (mascotDialogueBodyText != null || milestoneFlavorText != null))
        {
            TriggerRandomMascotDialogue();
        }
        else if (mascotDialogueBoxPanel != null)
        {
            mascotDialogueBoxPanel.SetActive(false);
        }

        if (EventSystem.current != null && startBattleButton != null)
        {
            EventSystem.current.SetSelectedGameObject(startBattleButton.gameObject);
        }
    }

    private void OnDisable()
    {
        if (mascotTypewriterCoroutine != null)
        {
            StopCoroutine(mascotTypewriterCoroutine);
            mascotTypewriterCoroutine = null;
        }
        if (mascotDialogueBodyText != null)
            mascotDialogueBodyText.maxVisibleCharacters = int.MaxValue;
        if (milestoneFlavorText != null)
            milestoneFlavorText.maxVisibleCharacters = int.MaxValue;
    }

    private void OnDestroy()
    {
        UnsubscribeFromProgressionEvents();
    }

    private void OnValidate()
    {
        SyncCharacterCardsFromSO();
        if (Application.isPlaying)
        {
            RefreshHubUI();
            RefreshSettingsUI();
        }
    }

    [ContextMenu("Refresh Lobby UI Preview")]
    public void RefreshLobbyUIPreviewInEditor()
    {
        EnsureDefaultCharacters();
        RefreshHubUI();
        RefreshSettingsUI();
    }

    private void Update()
    {
#if ENABLE_INPUT_SYSTEM
        bool toggleSettingsPressed = (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                                  || (Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame);
        if (toggleSettingsPressed && settingsPanel != null)
        {
            ToggleSettingsPanel();
            return;
        }
        if (Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame &&
            settingsPanel != null && settingsPanel.activeInHierarchy)
        {
            CloseSettingsPanel();
            return;
        }
#endif

        if (settingsPanel != null && settingsPanel.activeInHierarchy)
            return;

        HandleMouseWheelHorizontalScroll();
    }

    private GameProgressionManager cachedProgressionRef;

    private void SubscribeToProgressionEvents()
    {
        if (isSubscribedToProgression) return;
        cachedProgressionRef = GameProgressionManager.Instance;
        if (cachedProgressionRef != null)
        {
            cachedProgressionRef.OnProgressionChanged += HandleProgressionChanged;
            isSubscribedToProgression = true;
        }
    }

    private void UnsubscribeFromProgressionEvents()
    {
        if (!isSubscribedToProgression) return;
        if (cachedProgressionRef != null)
        {
            cachedProgressionRef.OnProgressionChanged -= HandleProgressionChanged;
            cachedProgressionRef = null;
        }
        isSubscribedToProgression = false;
    }

    private void HandleProgressionChanged()
    {
        RefreshHubUI();
        RefreshSettingsUI();
    }

    private void ConfigureMouseScrollRect()
    {
        if (characterScrollRect == null) return;

        characterScrollRect.horizontal = true;
        characterScrollRect.vertical = false;
        characterScrollRect.inertia = true;
        characterScrollRect.decelerationRate = 0.12f;
        characterScrollRect.scrollSensitivity = 40f;

        if (characterScrollRect.content != null && !characterScrollRect.content.TryGetComponent<Graphic>(out _))
        {
            Image raycastImg = characterScrollRect.content.gameObject.AddComponent<Image>();
            raycastImg.color = new Color(0f, 0f, 0f, 0f);
            raycastImg.raycastTarget = true;
        }

        for (int i = 0; i < characters.Count; i++)
        {
            if (characters[i] != null && characters[i].cardButton != null)
            {
                if (!characters[i].cardButton.TryGetComponent(out ScrollRectDragForwarder forwarder))
                {
                    forwarder = characters[i].cardButton.gameObject.AddComponent<ScrollRectDragForwarder>();
                }
                forwarder.Initialize(characterScrollRect);
            }
        }
    }

    private void HandleMouseWheelHorizontalScroll()
    {
        if (characterScrollRect == null) return;

#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null)
        {
            float wheel = Mouse.current.scroll.ReadValue().y;
            if (Mathf.Abs(wheel) > 0.1f)
            {
                float delta = -Mathf.Sign(wheel) * mouseWheelScrollSensitivity;
                characterScrollRect.horizontalNormalizedPosition = Mathf.Clamp01(characterScrollRect.horizontalNormalizedPosition + delta);
            }
        }
#endif
    }

    private void EnsureDefaultCharacters()
    {
        if (characters == null || characters.Count == 0)
        {
            characters = new List<CharacterProfileData>
            {
                new CharacterProfileData
                {
                    characterId = "CHAR_01",
                    characterName = "HIKARI",
                    combatArchetype = CharacterCombatArchetype.MeleeStriker,
                    characterRoleAndLore = "Balanced Striker | Fast melee combos & responsive dodge cancel.",
                    baseMaxHealth = 110f,
                    baseAttackDamage = 24f,
                    baseMoveSpeed = 5.2f,
                    themeColor = new Color(0.92f, 0.28f, 0.58f, 1f)
                },
                new CharacterProfileData
                {
                    characterId = "CHAR_02",
                    characterName = "HARU",
                    combatArchetype = CharacterCombatArchetype.RangedCaster,
                    characterRoleAndLore = "Arcane Caster | Long-range homing magic bolts & high-output laser beam.",
                    baseMaxHealth = 95f,
                    baseAttackDamage = 20f,
                    baseMoveSpeed = 5.1f,
                    themeColor = new Color(0.93f, 0.87f, 0.51f, 1f)
                }
            };
        }

        SyncCharacterCardsFromSO();
    }

    private void SyncCharacterCardsFromSO()
    {
        if (characters == null) return;

        for (int i = 0; i < characters.Count; i++)
        {
            CharacterProfileData card = characters[i];
            if (card == null) continue;

            CharacterData_SO so = ResolveCharacterDataSO(i);
            if (so != null)
            {
                card.characterData = so;
                if (!string.IsNullOrWhiteSpace(so.characterID)) card.characterId = so.characterID;
                if (!string.IsNullOrWhiteSpace(so.characterDisplayName)) card.characterName = so.characterDisplayName;
                card.combatArchetype = so.combatArchetype;
                if (!string.IsNullOrWhiteSpace(so.roleDescription)) card.characterRoleAndLore = so.roleDescription;
                card.baseMaxHealth = so.baseMaxHP;
                card.baseAttackDamage = so.baseATK;
                card.baseMoveSpeed = so.moveSpeed;
                card.themeColor = so.themeColor;
            }
            else
            {
                if (card.baseMaxHealth <= 0f) card.baseMaxHealth = 110f;
                if (card.baseAttackDamage <= 0f) card.baseAttackDamage = 24f;
                if (card.baseMoveSpeed <= 0f) card.baseMoveSpeed = 5.2f;
                if (card.themeColor.a <= 0.01f) card.themeColor = new Color(0.92f, 0.28f, 0.58f, 1f);
            }

            if (card.cardLabelText != null && !string.IsNullOrWhiteSpace(card.characterName))
            {
                card.cardLabelText.text = card.characterName;
            }
        }
    }

    private CharacterData_SO ResolveCharacterDataSO(int index)
    {
        if (characters != null && index >= 0 && index < characters.Count && characters[index] != null && characters[index].characterData != null)
            return characters[index].characterData;

        if (characterDataAssets != null && index >= 0 && index < characterDataAssets.Count && characterDataAssets[index] != null)
            return characterDataAssets[index];

        return null;
    }

    private void BindHubListeners()
    {
        BindButton(startBattleButton, OnStartBattleClicked);
        BindButton(backToMainMenuButton, OnBackToMainMenuClicked);
        BindButton(quitButton, OnQuitClicked);
        BindButton(upgradeMaxHpButton, OnUpgradeMaxHpClicked);
        BindButton(upgradeStaminaButton, OnUpgradeStaminaClicked);
        BindButton(upgradeAttackButton, OnUpgradeAttackClicked);

        if (mascotInteractButton != null)
            BindButton(mascotInteractButton, OnTalkToMascotClicked);
        else if (mascotPortraitImage != null && mascotPortraitImage.TryGetComponent(out Button portraitBtn))
            BindButton(portraitBtn, OnTalkToMascotClicked);

        for (int i = 0; i < characters.Count; i++)
        {
            int capturedIdx = i;
            if (characters[i] != null && characters[i].cardButton != null)
            {
                characters[i].cardButton.onClick.RemoveAllListeners();
                characters[i].cardButton.onClick.AddListener(() => SelectCharacterByIndex(capturedIdx, playSound: true));
            }
        }
    }

    private void BindSettingsPanelListeners()
    {
        BindButton(openSettingsButton, OpenSettingsPanel);
        BindButton(closeSettingsButton, CloseSettingsPanel);
        BindButton(toggleFullscreenButton, OnToggleFullscreenClicked);
        BindButton(resetSaveDataButton, OnResetSaveDataClicked);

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

    // =========================================================================
    // SETTINGS PANEL
    // =========================================================================

    public void ToggleSettingsPanel()
    {
        if (settingsPanel == null) return;
        if (settingsPanel.activeInHierarchy) CloseSettingsPanel();
        else OpenSettingsPanel();
    }

    public void OpenSettingsPanel()
    {
        if (settingsPanel == null) return;
        AudioManager.PlayUI(AudioKeys.UI_Click);
        settingsPanel.SetActive(true);
        settingsPanel.transform.SetAsLastSibling();
        RefreshSettingsUI();

        if (EventSystem.current != null)
        {
            GameObject first = closeSettingsButton != null ? closeSettingsButton.gameObject : (volumeSlider != null ? volumeSlider.gameObject : null);
            if (first != null) EventSystem.current.SetSelectedGameObject(first);
        }
    }

    public void CloseSettingsPanel()
    {
        if (settingsPanel == null) return;
        AudioManager.PlayUI(AudioKeys.UI_Back);
        settingsPanel.SetActive(false);

        if (EventSystem.current != null)
        {
            GameObject restore = openSettingsButton != null ? openSettingsButton.gameObject : (startBattleButton != null ? startBattleButton.gameObject : null);
            if (restore != null) EventSystem.current.SetSelectedGameObject(restore);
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

    public void OnResetSaveDataClicked()
    {
        AudioManager.PlayUI(AudioKeys.UI_Click);
        GameProgressionManager.Instance.ResetAllSaveData();
        SelectCharacterByIndex(0, playSound: false);
        RefreshSettingsUI();
    }

    private void RefreshSettingsUI()
    {
        var prog = Application.isPlaying ? GameProgressionManager.Instance : null;
        float masterVol = prog != null ? prog.MasterVolume : 0.8f;
        float bgmVol = prog != null ? prog.BgmVolume : 0.8f;
        float sfxVol = prog != null ? prog.SfxVolume : 0.8f;
        float sens = prog != null ? prog.MouseSensitivity : 1.0f;

        if (volumeSlider != null)
            volumeSlider.SetValueWithoutNotify(masterVol);
        if (bgmVolumeSlider != null)
            bgmVolumeSlider.SetValueWithoutNotify(bgmVol);
        if (sfxVolumeSlider != null)
            sfxVolumeSlider.SetValueWithoutNotify(sfxVol);
        if (sensitivitySlider != null)
            sensitivitySlider.SetValueWithoutNotify(sens);

        if (volumeValueText != null)
            volumeValueText.text = SafeFormat(volumeValueFormat, Mathf.RoundToInt(masterVol * 100f));
        if (bgmVolumeValueText != null)
            bgmVolumeValueText.text = SafeFormat(volumeValueFormat, Mathf.RoundToInt(bgmVol * 100f));
        if (sfxVolumeValueText != null)
            sfxVolumeValueText.text = SafeFormat(volumeValueFormat, Mathf.RoundToInt(sfxVol * 100f));
        if (sensitivityValueText != null)
            sensitivityValueText.text = SafeFormat(sensitivityValueFormat, sens);
        if (fullscreenStatusText != null)
            fullscreenStatusText.text = Screen.fullScreen ? fullscreenOnText : fullscreenOffText;
    }

    // =========================================================================
    // CHARACTER SELECTION & HUB UPGRADES
    // =========================================================================

    public void SelectCharacterByIndex(int index) => SelectCharacterByIndex(index, playSound: true);

    private void SelectCharacterByIndex(int index, bool playSound)
    {
        if (characters == null || characters.Count == 0) return;

        if (playSound)
            AudioManager.PlayUI(AudioKeys.UI_Click);

        currentCharacterIndex = Mathf.Clamp(index, 0, characters.Count - 1);

        CharacterProfileData selected = characters[currentCharacterIndex];
        CharacterData_SO resolvedSo = ResolveCharacterDataSO(currentCharacterIndex);

        if (Application.isPlaying)
        {
            if (resolvedSo != null)
            {
                GameProgressionManager.Instance.SetActiveCharacterData(resolvedSo, currentCharacterIndex);
            }
            else if (selected != null)
            {
                GameProgressionManager.Instance.SelectCharacter(
                    currentCharacterIndex,
                    selected.characterName,
                    selected.baseMaxHealth,
                    selected.baseAttackDamage,
                    selected.baseMoveSpeed,
                    selected.combatArchetype);
            }
        }

        for (int i = 0; i < characters.Count; i++)
        {
            CharacterProfileData card = characters[i];
            if (card == null) continue;

            bool isSelected = (i == currentCharacterIndex);
            if (card.characterPreviewObject != null)
                card.characterPreviewObject.SetActive(isSelected);

            Image bg = card.cardBackground;
            if (bg == null && card.cardButton != null)
                card.cardButton.TryGetComponent(out bg);

            if (bg != null)
            {
                Color baseCol = card.themeColor.a > 0.01f ? card.themeColor : Color.white;
                bg.color = isSelected
                    ? baseCol
                    : new Color(baseCol.r * 0.45f, baseCol.g * 0.45f, baseCol.b * 0.45f, 0.85f);
                bg.transform.localScale = isSelected ? Vector3.one * 1.06f : Vector3.one * 0.94f;
            }
        }

        RefreshHubUI();
    }

    public int GetCurrentHpUpgradeCost()
    {
        int lv = Application.isPlaying ? GameProgressionManager.Instance.HpUpgradeLevel : 0;
        if (useGddUpgradeCostFormula)
            return lv <= 0 ? baseHpUpgradeCost : Mathf.RoundToInt(baseHpUpgradeCost * (lv * 1.5f));
        return baseHpUpgradeCost + (lv * hpCostIncreasePerLevel);
    }

    public int GetCurrentStaminaUpgradeCost()
    {
        int lv = Application.isPlaying ? GameProgressionManager.Instance.StaminaUpgradeLevel : 0;
        if (useGddUpgradeCostFormula)
            return lv <= 0 ? baseStaminaUpgradeCost : Mathf.RoundToInt(baseStaminaUpgradeCost * (lv * 1.5f));
        return baseStaminaUpgradeCost + (lv * staminaCostIncreasePerLevel);
    }

    public void OnUpgradeMaxHpClicked()
    {
        if (GameProgressionManager.Instance.TryUpgradeMaxHealth(GetCurrentHpUpgradeCost(), bonusMaxHpPerUpgrade))
        {
            AudioManager.PlayUI(AudioKeys.UI_Upgrade);
            RefreshHubUI();
        }
        else
        {
            AudioManager.PlayUI(AudioKeys.UI_Error);
        }
    }

    public void OnUpgradeStaminaClicked()
    {
        if (GameProgressionManager.Instance.TryUpgradeStaminaEfficiency(GetCurrentStaminaUpgradeCost(), bonusStaminaRegenPerUpgrade, bonusDodgeReductionPerUpgrade))
        {
            AudioManager.PlayUI(AudioKeys.UI_Upgrade);
            RefreshHubUI();
        }
        else
        {
            AudioManager.PlayUI(AudioKeys.UI_Error);
        }
    }

    public void OnUpgradeAttackClicked()
    {
        if (GameProgressionManager.Instance.TryUpgradeAttack(baseAttackCoreCost, bonusAttackPerUpgrade))
        {
            AudioManager.PlayUI(AudioKeys.UI_Upgrade);
            RefreshHubUI();
        }
        else
        {
            AudioManager.PlayUI(AudioKeys.UI_Error);
        }
    }

    public void RefreshHubUI()
    {
        var prog = Application.isPlaying ? GameProgressionManager.Instance : null;

        int totalStarDust = prog != null ? prog.StarDust : 0;
        int totalShatteredCore = prog != null ? prog.ShatteredCore : 0;
        string rankLetter = prog != null ? prog.CurrentRankLetter : "E";
        string rankZone = prog != null ? prog.CurrentRankZoneName : "ABANDONED CLASSROOM";
        string rankStory = prog != null ? prog.CurrentRankStoryLine : string.Empty;
        float bonusHp = prog != null ? prog.BonusMaxHealth : 0f;
        int hpLv = prog != null ? prog.HpUpgradeLevel : 0;
        float bonusStamRegen = prog != null ? prog.BonusStaminaRegen : 0f;
        float bonusDodgeReduce = prog != null ? prog.BonusDodgeCostReduction : 0f;
        int stamLv = prog != null ? prog.StaminaUpgradeLevel : 0;
        float bonusAtk = prog != null ? prog.BonusAttackDamage : 0f;
        int atkLv = prog != null ? prog.AttackUpgradeLevel : 0;
        string milestoneText = prog != null ? prog.GetMilestoneFlavorText() : string.Empty;

        if (prog != null)
            ApplyMilestoneThemeColorShift(prog.GetProgressionUiThemeColor());

        if (starDustText != null)
        {
            if (shatteredCoreText != null)
            {
                starDustText.text = SafeFormat(starDustFormat, totalStarDust);
                shatteredCoreText.text = SafeFormat(shatteredCoreFormat, totalShatteredCore);
            }
            else
            {
                starDustText.text = SafeFormat(combinedCurrencyFormat, totalStarDust, totalShatteredCore);
            }
        }
        else if (shatteredCoreText != null)
        {
            shatteredCoreText.text = SafeFormat(shatteredCoreFormat, totalShatteredCore);
        }

        CharacterProfileData currentChar = (characters != null && characters.Count > 0)
            ? characters[Mathf.Clamp(currentCharacterIndex, 0, characters.Count - 1)]
            : null;

        float baseHp = currentChar != null ? currentChar.baseMaxHealth : 110f;
        float baseAtk = currentChar != null ? currentChar.baseAttackDamage : 24f;

        if (selectedCharacterNameText != null && currentChar != null)
        {
            selectedCharacterNameText.text = showRankBadgeInTitle
                ? SafeFormat(selectedCharTitleWithRankFormat, currentChar.characterName, rankLetter)
                : SafeFormat(selectedCharTitleFormat, currentChar.characterName);
        }

        if (selectedCharacterLoreText != null && currentChar != null)
        {
            string lore = currentChar.characterRoleAndLore ?? string.Empty;
            selectedCharacterLoreText.text = (showRankStoryInLore && !string.IsNullOrWhiteSpace(rankStory))
                ? SafeFormat(selectedCharLoreWithStoryFormat, lore, rankStory)
                : SafeFormat(selectedCharLoreFormat, lore);
        }

        float totalHp = baseHp + bonusHp;
        float totalAtk = baseAtk + bonusAtk;

        if (combinedStatsSummaryText != null)
        {
            string summary = SafeFormat(
                combinedStatsSummaryFormat,
                rankLetter,
                rankZone,
                totalHp,
                baseHp,
                bonusHp,
                hpLv,
                bonusStamRegen,
                bonusDodgeReduce,
                stamLv,
                totalAtk,
                baseAtk,
                bonusAtk,
                atkLv);

            if (showMilestoneInStatsSummary && !string.IsNullOrWhiteSpace(milestoneText))
            {
                summary = $"{summary}\n<color=#FF88AA>{milestoneText}</color>";
            }

            combinedStatsSummaryText.text = summary;
        }

        if (milestoneFlavorText != null)
        {
            milestoneFlavorText.text = !string.IsNullOrWhiteSpace(rankStory)
                ? $"{rankStory}\n{milestoneText}"
                : milestoneText;
        }

        int hpCost = GetCurrentHpUpgradeCost();
        if (upgradeMaxHpText != null)
        {
            string baseUpg1 = SafeFormat(upgradeHpFormat, bonusMaxHpPerUpgrade, hpCost, hpLv, totalHp);
            upgradeMaxHpText.text = (appendItemLoreUnderUpgrades && upgrade1VitalityLoreText == null && !string.IsNullOrWhiteSpace(upgrade1VitalityLore))
                ? $"{baseUpg1}\n<color=#B8A8C8><i>{upgrade1VitalityLore}</i></color>"
                : baseUpg1;
        }
        if (upgrade1VitalityLoreText != null)
            upgrade1VitalityLoreText.text = upgrade1VitalityLore;
        if (upgradeMaxHpButton != null)
            upgradeMaxHpButton.interactable = (totalStarDust >= hpCost);

        int stamCost = GetCurrentStaminaUpgradeCost();
        if (upgradeStaminaText != null)
        {
            string baseUpg2 = SafeFormat(upgradeStaminaFormat, bonusStaminaRegenPerUpgrade, bonusDodgeReductionPerUpgrade, stamCost, stamLv);
            upgradeStaminaText.text = (appendItemLoreUnderUpgrades && upgrade2StaminaLoreText == null && !string.IsNullOrWhiteSpace(upgrade2StaminaLore))
                ? $"{baseUpg2}\n<color=#B8A8C8><i>{upgrade2StaminaLore}</i></color>"
                : baseUpg2;
        }
        if (upgrade2StaminaLoreText != null)
            upgrade2StaminaLoreText.text = upgrade2StaminaLore;
        if (upgradeStaminaButton != null)
            upgradeStaminaButton.interactable = (totalStarDust >= stamCost);

        if (upgradeAttackText != null)
        {
            string baseUpg3 = SafeFormat(upgradeAttackFormat, bonusAttackPerUpgrade, baseAttackCoreCost, atkLv, totalAtk);
            upgradeAttackText.text = (appendItemLoreUnderUpgrades && upgrade3RawPowerLoreText == null && !string.IsNullOrWhiteSpace(upgrade3RawPowerLore))
                ? $"{baseUpg3}\n<color=#B8A8C8><i>{upgrade3RawPowerLore}</i></color>"
                : baseUpg3;
        }
        if (upgrade3RawPowerLoreText != null)
            upgrade3RawPowerLoreText.text = upgrade3RawPowerLore;
        if (upgradeAttackButton != null)
            upgradeAttackButton.interactable = (totalShatteredCore >= baseAttackCoreCost);
    }

    private void ApplyMilestoneThemeColorShift(Color milestoneColor)
    {
        if (milestoneAccentImages != null)
        {
            for (int i = 0; i < milestoneAccentImages.Length; i++)
            {
                if (milestoneAccentImages[i] != null)
                    milestoneAccentImages[i].color = milestoneColor;
            }
        }

        if (cachedStartBattleImage != null)
            cachedStartBattleImage.color = milestoneColor;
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

    // =========================================================================
    // OPTIONAL MASCOT DIALOGUE (ZERO-GC TMP maxVisibleCharacters TYPEWRITER)
    // =========================================================================

    public void OnTalkToMascotClicked() => TriggerRandomMascotDialogue();

    public void TriggerRandomMascotDialogue()
    {
        TextMeshProUGUI targetText = mascotDialogueBodyText != null ? mascotDialogueBodyText : milestoneFlavorText;
        if (targetText == null) return;

        if (mascotDialogues == null || mascotDialogues.Length == 0) return;

        int nextIdx = UnityEngine.Random.Range(0, mascotDialogues.Length);
        if (mascotDialogues.Length > 1 && nextIdx == lastMascotQuoteIndex)
            nextIdx = (nextIdx + 1) % mascotDialogues.Length;
        lastMascotQuoteIndex = nextIdx;

        string chosenLine = mascotDialogues[nextIdx];

        if (mascotDialogueBoxPanel != null)
            mascotDialogueBoxPanel.SetActive(true);
        if (mascotSpeakerNameText != null)
            mascotSpeakerNameText.text = mascotSpeakerName;

        if (mascotTypewriterCoroutine != null)
        {
            StopCoroutine(mascotTypewriterCoroutine);
            mascotTypewriterCoroutine = null;
        }

        if (useTypewriterEffectOnDialogue && gameObject.activeInHierarchy)
        {
            mascotTypewriterCoroutine = StartCoroutine(TypeMascotDialogueRoutine(targetText, chosenLine));
        }
        else
        {
            targetText.text = chosenLine;
            targetText.maxVisibleCharacters = int.MaxValue;
        }
    }

    private IEnumerator TypeMascotDialogueRoutine(TextMeshProUGUI label, string fullLine)
    {
        float safeInterval = Mathf.Max(0.005f, typewriterCharInterval);
        if (cachedTypewriterWait == null || Mathf.Abs(cachedTypewriterInterval - safeInterval) > 0.0001f)
        {
            cachedTypewriterInterval = safeInterval;
            cachedTypewriterWait = new WaitForSecondsRealtime(safeInterval);
        }

        label.text = fullLine;
        label.ForceMeshUpdate();
        int totalVisible = label.textInfo.characterCount;
        label.maxVisibleCharacters = 0;

        for (int i = 1; i <= totalVisible; i++)
        {
            label.maxVisibleCharacters = i;
            yield return cachedTypewriterWait;
        }

        label.maxVisibleCharacters = int.MaxValue;
        mascotTypewriterCoroutine = null;
    }

    // =========================================================================
    // SCENE TRANSITIONS
    // =========================================================================

    public void OnStartBattleClicked()
    {
        AudioManager.PlayUI(AudioKeys.UI_Confirm);
        if (Application.CanStreamedLevelBeLoaded(stageMapSceneName))
            SceneManager.LoadScene(stageMapSceneName);
        else
            SceneManager.LoadScene(fallbackActionSceneName);
    }

    public void OnBackToMainMenuClicked()
    {
        AudioManager.PlayUI(AudioKeys.UI_Back);
        if (Application.CanStreamedLevelBeLoaded(mainMenuSceneName))
            SceneManager.LoadScene(mainMenuSceneName);
    }

    public void OnQuitClicked()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
