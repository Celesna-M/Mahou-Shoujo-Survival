using System;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// StageAndWaveSystem: Universal Dynamic Player Spawner (Any Character, Any Stage, Zero-Race).
/// - Runs at DefaultExecutionOrder(-190) (after CursorFocusService & PersistentPlayerCameraRig, before BattleHUD/WaveSpawner/Enemies).
/// - Destroys any accidental pre-placed player instances so Retry/Reload never creates duplicate players.
/// - Reads the selected CharacterData_SO from GameProgressionManager (with CharacterRoster_SO & Editor direct-play fallback).
/// - Supports BOTH complete playable character prefabs (e.g. Prototype2 / 3) AND pure 3D visual prefabs mounted on a shell.
/// - Immediately binds PersistentPlayerCameraRig, BattleHUD, WaveSpawner, EnemyAttackDirector, existing Enemies, and CursorFocusService.
/// </summary>
[DefaultExecutionOrder(-190)]
public class StagePlayerSpawner : MonoBehaviour
{
    [Header("1. Spawn Location")]
    [Tooltip("Optional explicit PlayerSpawnPoint in this combat stage. Auto-discovered if left empty, with safe ground/NavMesh fallback at (0,0,0).")]
    [SerializeField] private PlayerSpawnPoint spawnPoint;

    [Header("2. Character Roster & Direct-Play Fallbacks")]
    [Tooltip("Optional CharacterRoster_SO override. Automatically loads Resources/DefaultCharacterRoster when empty.")]
    [SerializeField] private CharacterRoster_SO characterRoster;

    [Tooltip("Optional CharacterData_SO fallback used only when testing this stage directly in Editor with no Lobby selection.")]
    [SerializeField] private CharacterData_SO editorFallbackCharacter;

    [Tooltip("Optional Player Shell prefab override when spawning a pure 3D visual character prefab.")]
    [SerializeField] private GameObject fallbackPlayerShellPrefab;

    [Header("3. Duplicate & Scene Hygiene")]
    [Tooltip("Automatically remove any pre-placed scene Player before spawning the selected character (prevents duplicates).")]
    [SerializeField] private bool destroyPrePlacedScenePlayers = true;

    private bool hasSpawnedForThisScene;

    public static StagePlayerSpawner ActiveInstance { get; private set; }
    public static GameObject CurrentPlayer { get; private set; }
    public static event Action<GameObject> OnPlayerSpawnedAndReady;

    private static bool isSceneHookRegistered;
    private static Scene currentPlayerScene;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        if (isSceneHookRegistered)
        {
            SceneManager.sceneLoaded -= OnAnySceneLoaded;
            isSceneHookRegistered = false;
        }
        ActiveInstance = null;
        CurrentPlayer = null;
        currentPlayerScene = default;
        OnPlayerSpawnedAndReady = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterAutoCombatSceneBootstrap()
    {
        if (isSceneHookRegistered) return;
        SceneManager.sceneLoaded += OnAnySceneLoaded;
        isSceneHookRegistered = true;
    }

    private static void OnAnySceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive) return;

        // Only clear CurrentPlayer if it belonged to a PREVIOUS scene — NEVER wipe a player just spawned by Awake() for this scene!
        if (CurrentPlayer == null || !currentPlayerScene.IsValid() || currentPlayerScene != scene || CurrentPlayer.scene != scene)
        {
            CurrentPlayer = null;
            currentPlayerScene = default;
        }

        if (!CursorFocusService.IsCombatScene) return;

        // If the combat scene already placed a StagePlayerSpawner, its Awake() already ran or will run.
        // If a future combat scene forgot to place one, auto-create a lightweight scene-local spawner!
        StagePlayerSpawner existingSpawner = FindAnyObjectByType<StagePlayerSpawner>();
        if (existingSpawner == null)
        {
            GameObject spawnerGo = new GameObject("[StagePlayerSpawner_Auto]");
            existingSpawner = spawnerGo.AddComponent<StagePlayerSpawner>();
        }

        if (existingSpawner != null && !existingSpawner.hasSpawnedForThisScene)
        {
            existingSpawner.SpawnSelectedPlayerForCurrentStage();
        }
        else if (CurrentPlayer != null && PersistentPlayerCameraRig.Instance != null)
        {
            // Belt-and-suspenders: guarantee camera stays bound after SceneManager.sceneLoaded finishes
            PersistentPlayerCameraRig.Instance.EnsureBoundToPlayer(CurrentPlayer.transform);
        }
    }

    private void Awake()
    {
        if (ActiveInstance != null && ActiveInstance != this)
        {
            Destroy(gameObject);
            return;
        }
        ActiveInstance = this;

        if (CursorFocusService.IsCombatScene)
        {
            SpawnSelectedPlayerForCurrentStage();
        }
    }

    private void OnDestroy()
    {
        if (ActiveInstance == this)
        {
            ActiveInstance = null;
        }
    }

    /// <summary>
    /// Spawns the active character cleanly at PlayerSpawnPoint and immediately binds every combat/UI/camera system.
    /// Safe to invoke once per scene load; ignores duplicate calls.
    /// </summary>
    public GameObject SpawnSelectedPlayerForCurrentStage()
    {
        if (hasSpawnedForThisScene && CurrentPlayer != null)
        {
            return CurrentPlayer;
        }
        hasSpawnedForThisScene = true;

        // 0. Guarantee map floor/arena colliders exist BEFORE raycasting the safe spawn pose (prevents fall-through)
        ShibuyaArenaColliderSetup shibuyaColliders = FindAnyObjectByType<ShibuyaArenaColliderSetup>();
        if (shibuyaColliders != null)
        {
            shibuyaColliders.ApplyArenaColliders();
        }

        // 1. Resolve spawn pose BEFORE removing pre-placed players (so we can inherit their pose if no PlayerSpawnPoint exists yet)
        ResolveSpawnPose(out Vector3 spawnPos, out Quaternion spawnRot);

        // 2. Eliminate any accidental pre-placed / leftover players in this scene
        if (destroyPrePlacedScenePlayers)
        {
            CleanupPrePlacedScenePlayers();
        }
        else
        {
            PlayerMovement preExisting = FindAnyObjectByType<PlayerMovement>();
            if (preExisting != null)
            {
                CurrentPlayer = preExisting.gameObject;
                BindAllSystemsToPlayer(CurrentPlayer);
                return CurrentPlayer;
            }
        }

        // 3. Resolve CharacterRoster_SO and the active CharacterData_SO from GameProgressionManager
        CharacterRoster_SO roster = ResolveRoster();
        CharacterData_SO selectedData = ResolveCharacterData(roster, out bool preserveLobbyStats);

        // 4. Ensure PersistentPlayerCameraRig exists even when pressing Play directly inside a combat scene
        EnsurePersistentCameraRig(roster);

        // 5. Instantiate the character (supports BOTH complete playable prefabs and pure 3D visual prefabs)
        GameObject spawnedPlayer = InstantiateCharacterSafely(selectedData, roster, spawnPos, spawnRot, preserveLobbyStats);
        if (spawnedPlayer == null)
        {
            Debug.LogError("[StagePlayerSpawner] Failed to spawn player: no valid CharacterData_SO or fallback shell prefab could be resolved!");
            return null;
        }

        CurrentPlayer = spawnedPlayer;
        currentPlayerScene = spawnedPlayer.scene;

        // Explicitly bind PersistentPlayerCameraRig immediately after Instantiate + ground-snap
        PersistentPlayerCameraRig rig = PersistentPlayerCameraRig.Instance != null
            ? PersistentPlayerCameraRig.Instance
            : FindAnyObjectByType<PersistentPlayerCameraRig>(FindObjectsInactive.Include);
        if (rig != null)
        {
            rig.BindToPlayer(spawnedPlayer.transform);
        }

        // 6. Zero-Race Immediate Re-Binding across Camera, HUD, Spawner, AI Director, Enemies, and Input/Cursor
        BindAllSystemsToPlayer(spawnedPlayer);
        return spawnedPlayer;
    }

    private void ResolveSpawnPose(out Vector3 spawnPos, out Quaternion spawnRot)
    {
        if (spawnPoint == null)
        {
            spawnPoint = FindAnyObjectByType<PlayerSpawnPoint>();
        }

        if (spawnPoint != null)
        {
            spawnPoint.ResolveSafeSpawnPose(out spawnPos, out spawnRot);
            return;
        }

        // Fallback: if an old scene still had a named "PlayerSpawnPoint" transform without the component, use it
        GameObject namedPoint = GameObject.Find("PlayerSpawnPoint");
        if (namedPoint != null)
        {
            PlayerSpawnPoint.ResolveSafeFallbackPose(namedPoint.transform.position, namedPoint.transform.rotation, out spawnPos, out spawnRot);
            return;
        }

        // Fallback: inherit pose of a pre-placed player if present before cleanup, else origin (0, 0, 0)
        PlayerMovement existing = FindAnyObjectByType<PlayerMovement>();
        if (existing != null)
        {
            PlayerSpawnPoint.ResolveSafeFallbackPose(existing.transform.position, existing.transform.rotation, out spawnPos, out spawnRot);
            return;
        }

        PlayerSpawnPoint.ResolveSafeFallbackPose(Vector3.zero, Quaternion.identity, out spawnPos, out spawnRot);
    }

    private void CleanupPrePlacedScenePlayers()
    {
        PlayerMovement[] existingMovements = FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include);
        for (int i = 0; i < existingMovements.Length; i++)
        {
            if (existingMovements[i] == null) continue;
            GameObject go = existingMovements[i].gameObject;
            if (go == CurrentPlayer) continue;
            go.SetActive(false);
            Destroy(go);
        }

        GameObject[] taggedPlayers = GameObject.FindGameObjectsWithTag("Player");
        for (int i = 0; i < taggedPlayers.Length; i++)
        {
            GameObject go = taggedPlayers[i];
            if (go == null || go == CurrentPlayer) continue;
            go.SetActive(false);
            Destroy(go);
        }
    }

    private CharacterRoster_SO ResolveRoster()
    {
        if (characterRoster != null) return characterRoster;
        characterRoster = CharacterRoster_SO.LoadDefault();
        return characterRoster;
    }

    private CharacterData_SO ResolveCharacterData(CharacterRoster_SO roster, out bool preserveLobbyStats)
    {
        preserveLobbyStats = false;
        GameProgressionManager prog = GameProgressionManager.Instance;

        if (prog != null)
        {
            // 1. Exact CharacterData_SO selected in The Lobby (survives StageMap, Retry, Scene reloads)
            if (prog.ActiveCharacterData != null)
            {
                return prog.ActiveCharacterData;
            }

            // 2. Match saved Lobby slot index / character ID in the Roster SO
            if (roster != null)
            {
                CharacterData_SO fromRoster = roster.ResolveCharacter(prog.SelectedCharacterIndex, prog.SelectedCharacterId);
                if (fromRoster != null)
                {
                    if (!prog.HasSelectedCharacter)
                    {
                        prog.SetActiveCharacterData(fromRoster, prog.SelectedCharacterIndex);
                    }
                    else
                    {
                        preserveLobbyStats = true;
                    }
                    return fromRoster;
                }
            }
        }

        // 3. Explicit Editor/Stage fallback
        if (editorFallbackCharacter != null)
        {
            if (prog != null && !prog.HasSelectedCharacter)
            {
                prog.SetActiveCharacterData(editorFallbackCharacter);
            }
            return editorFallbackCharacter;
        }

        // 4. First valid character in Roster SO
        if (roster != null)
        {
            CharacterData_SO first = roster.ResolveCharacter(0);
            if (first != null)
            {
                if (prog != null && !prog.HasSelectedCharacter)
                {
                    prog.SetActiveCharacterData(first, 0);
                }
                return first;
            }
        }

#if UNITY_EDITOR
        // 5. Editor Direct-Play safety net (works even before DefaultCharacterRoster.asset is created)
        CharacterData_SO editorAsset = LoadEditorFallbackCharacterData(prog != null ? prog.SelectedCharacterIndex : 0);
        if (editorAsset != null)
        {
            if (prog != null && !prog.HasSelectedCharacter)
            {
                prog.SetActiveCharacterData(editorAsset);
            }
            return editorAsset;
        }
#endif

        return null;
    }

    private void EnsurePersistentCameraRig(CharacterRoster_SO roster)
    {
        if (PersistentPlayerCameraRig.Instance != null) return;

        PersistentPlayerCameraRig existingRig = FindAnyObjectByType<PersistentPlayerCameraRig>(FindObjectsInactive.Include);
        if (existingRig != null) return;

        GameObject camPrefab = roster != null ? roster.persistentCameraRigPrefab : null;
#if UNITY_EDITOR
        if (camPrefab == null)
        {
            camPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/cM.prefab");
        }
#endif
        if (camPrefab != null)
        {
            GameObject rigObj = Instantiate(camPrefab);
            rigObj.name = "cM_PersistentCameraRig";
        }
    }

    private GameObject InstantiateCharacterSafely(
        CharacterData_SO data,
        CharacterRoster_SO roster,
        Vector3 spawnPos,
        Quaternion spawnRot,
        bool preserveLobbyStats)
    {
        GameObject candidatePrefab = data != null ? data.characterPrefab : null;
        bool isCompletePlayablePrefab = IsCompletePlayablePlayerPrefab(candidatePrefab);

        if (isCompletePlayablePrefab)
        {
            // Prevent any PlayerCharacterLoader attached on the complete prefab from spawning a nested duplicate of itself!
            PlayerCharacterLoader.SuppressNextAutoSwap = true;
            GameObject instance = Instantiate(candidatePrefab, spawnPos, spawnRot);
            PlayerCharacterLoader.SuppressNextAutoSwap = false;

            instance.name = data != null ? $"Player_{data.characterDisplayName}" : "Player_Spawned";
            EnsurePlayerTagAndCoreComponents(instance);
            ApplyCharacterDataToPlayableInstance(instance, data, preserveLobbyStats);
            return instance;
        }

        // Pure 3D Visual Model (or null prefab) -> mount inside universal Player Shell prefab
        GameObject shellPrefab = fallbackPlayerShellPrefab != null
            ? fallbackPlayerShellPrefab
            : (roster != null ? roster.defaultPlayerShellPrefab : null);

#if UNITY_EDITOR
        if (shellPrefab == null)
        {
            shellPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/3.prefab");
            if (shellPrefab == null)
                shellPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Prototype2.prefab");
        }
#endif

        if (shellPrefab == null) return null;

        PlayerCharacterLoader.SuppressNextAutoSwap = true;
        GameObject shellInstance = Instantiate(shellPrefab, spawnPos, spawnRot);
        PlayerCharacterLoader.SuppressNextAutoSwap = false;

        shellInstance.name = data != null ? $"Player_{data.characterDisplayName}" : "Player_Spawned";
        EnsurePlayerTagAndCoreComponents(shellInstance);

        if (data != null)
        {
            if (data.characterPrefab != null)
            {
                PlayerCharacterLoader loader = shellInstance.GetComponent<PlayerCharacterLoader>();
                if (loader == null) loader = shellInstance.AddComponent<PlayerCharacterLoader>();
                loader.ApplyCharacterDataToShell(data, preserveLobbyStats);
            }
            else
            {
                ApplyCharacterDataToPlayableInstance(shellInstance, data, preserveLobbyStats);
            }
        }

        return shellInstance;
    }

    private static bool IsCompletePlayablePlayerPrefab(GameObject prefab)
    {
        if (prefab == null) return false;
        return prefab.GetComponent<PlayerMovement>() != null || prefab.GetComponent<CharacterController>() != null;
    }

    private static void EnsurePlayerTagAndCoreComponents(GameObject playerGo)
    {
        if (playerGo == null) return;
        if (!playerGo.CompareTag("Player"))
        {
            playerGo.tag = "Player";
        }

        GetOrAdd<PlayerInputReader>(playerGo);
        GetOrAdd<PlayerStateMachine>(playerGo);
        GetOrAdd<MeleeComboExecutor>(playerGo);
        GetOrAdd<PlayerDefenseController>(playerGo);

        VFXAnchorRig rig = GetOrAdd<VFXAnchorRig>(playerGo);
        AnimVFXController animVfx = GetOrAdd<AnimVFXController>(playerGo);
        Animator anim = playerGo.GetComponentInChildren<Animator>(true);
        if (anim != null)
        {
            anim.applyRootMotion = false;
            if (anim.GetComponent<PlayerAnimationEvents>() == null)
                anim.gameObject.AddComponent<PlayerAnimationEvents>();
        }
        rig.RefreshBoneAnchors(anim);
        animVfx.RefreshAnchorRig(rig);
    }

    private static void ApplyCharacterDataToPlayableInstance(GameObject playerGo, CharacterData_SO data, bool preserveLobbyStats)
    {
        if (playerGo == null || data == null) return;

        Animator anim = playerGo.GetComponentInChildren<Animator>(true);
        Renderer rend = playerGo.GetComponentInChildren<Renderer>(true);

        if (anim != null && data.animatorControllerOverride != null)
        {
            anim.runtimeAnimatorController = data.animatorControllerOverride;
            anim.applyRootMotion = false;
        }

        AnimVFXController animVfx = playerGo.GetComponent<AnimVFXController>();
        if (animVfx != null && data.animVFXLibrary != null)
        {
            animVfx.SetLibrary(data.animVFXLibrary);
        }

        GameProgressionManager prog = GameProgressionManager.Instance;
        float resolvedSpeed = (preserveLobbyStats && prog != null && prog.SelectedCharacterMoveSpeed > 0.1f)
            ? prog.SelectedCharacterMoveSpeed
            : data.moveSpeed;
        float resolvedHp = (preserveLobbyStats && prog != null && prog.SelectedCharacterBaseHp > 1f)
            ? prog.SelectedCharacterBaseHp
            : data.baseMaxHP;

        PlayerMovement movement = playerGo.GetComponent<PlayerMovement>();
        if (movement != null)
        {
            movement.ConfigureCharacterStats(anim, resolvedSpeed);
        }

        PlayerHealth health = playerGo.GetComponent<PlayerHealth>();
        if (health != null)
        {
            health.ConfigureVisualsAndBaseHp(anim, rend, resolvedHp);
        }

        PlayerCombat combat = playerGo.GetComponent<PlayerCombat>();
        if (combat != null)
        {
            Transform rightHand = (anim != null && anim.isHuman) ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
            combat.ConfigureVisualReferences(anim, rightHand, preserveLobbyStats && prog != null ? prog.SelectedCharacterBaseAtk : -1f);

            if (!preserveLobbyStats)
            {
                combat.ApplyCharacterData(data);
            }
            else
            {
                MeleeComboExecutor meleeExec = playerGo.GetComponent<MeleeComboExecutor>();
                PlayerDefenseController defenseCtrl = playerGo.GetComponent<PlayerDefenseController>();
                meleeExec?.ApplyCharacterProfiles(data.meleeProfile, data.meleeArchetypeModule, data.themeColor);
                defenseCtrl?.ApplyDefenseProfile(data.defenseProfile, anim);
            }
        }
    }

    private void BindAllSystemsToPlayer(GameObject playerGo)
    {
        if (playerGo == null) return;

        // 1. Camera Rig (cM / CM_FreeLook / CM_LockOn / PlayerMovement / PlayerStateMachine / PlayerLockOn)
        PersistentPlayerCameraRig.BindPlayer(playerGo.transform);

        // 2. BattleHUD (HP / Stamina / Currency / Skill Ready / Death Screen)
        BattleHUD hud = BattleHUD.Instance != null ? BattleHUD.Instance : FindAnyObjectByType<BattleHUD>();
        if (hud != null)
        {
            hud.BindPlayer(playerGo);
        }

        // 3. WaveSpawner
        WaveSpawner spawner = FindAnyObjectByType<WaveSpawner>();
        if (spawner != null)
        {
            spawner.BindPlayer(playerGo);
        }

        // 4. EnemyAttackDirector
        EnemyAttackDirector director = EnemyAttackDirector.EnsureInstance();
        if (director != null)
        {
            director.BindPlayer(playerGo.transform);
        }

        // 5. Any pre-placed enemies already active in the scene
        EnemyController[] existingEnemies = FindObjectsByType<EnemyController>();
        for (int i = 0; i < existingEnemies.Length; i++)
        {
            if (existingEnemies[i] != null && !existingEnemies[i].IsDead)
            {
                existingEnemies[i].BindPlayerTarget(playerGo);
            }
        }

        // 6. Input & Cursor hygiene
        PlayerInputReader reader = playerGo.GetComponent<PlayerInputReader>();
        if (reader != null && !reader.enabled)
        {
            reader.enabled = true;
        }
        CursorFocusService.RefreshCursorState();

        // 7. Broadcast to any external listeners (including systems whose Start() hasn't run yet)
        OnPlayerSpawnedAndReady?.Invoke(playerGo);
    }

    private static T GetOrAdd<T>(GameObject go) where T : Component
    {
        T comp = go.GetComponent<T>();
        return comp != null ? comp : go.AddComponent<T>();
    }

#if UNITY_EDITOR
    private static CharacterData_SO LoadEditorFallbackCharacterData(int slotIndex)
    {
        string[] guids = AssetDatabase.FindAssets("t:CharacterData_SO", new[] { "Assets/_Project/Data" });
        if (guids == null || guids.Length == 0) return null;

        CharacterData_SO firstFound = null;
        string targetId = $"CHAR_0{Mathf.Max(0, slotIndex) + 1}";

        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            CharacterData_SO so = AssetDatabase.LoadAssetAtPath<CharacterData_SO>(path);
            if (so == null) continue;
            if (firstFound == null) firstFound = so;

            if (string.Equals(so.characterID, targetId, StringComparison.OrdinalIgnoreCase))
            {
                return so;
            }
        }

        return firstFound;
    }
#endif
}
