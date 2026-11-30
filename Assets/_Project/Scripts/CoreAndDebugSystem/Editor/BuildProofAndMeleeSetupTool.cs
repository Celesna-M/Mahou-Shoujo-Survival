#if UNITY_EDITOR
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// CoreAndDebugSystem/Editor: 1-Click GUID-Safe Setup & Verification Tool for:
/// - Phase 1: Build-Proof Camera Rig (cM.prefab) & Player Prefabs (3.prefab & Prototype2.prefab) Cleanup.
/// - Phase 2: Modular Melee, Active Defense, and Archetype Plug-In SO Generation & Wiring.
/// - Dynamic Player Spawning: Generates Resources/DefaultCharacterRoster.asset, removes pre-placed players
///   from combat scenes (The Action.unity, Shibuya.unity), and adds clean PlayerSpawnPoint + StagePlayerSpawner.
/// - Audio Library: Registers missing Guard / Parry / Perfect Dodge / Counter / Shockwave cues.
/// </summary>
public static class BuildProofAndMeleeSetupTool
{
    private const string CombatDataFolder = "Assets/_Project/Data/Combat";
    private const string ResourcesFolder = "Assets/_Project/Resources";
    private const string RosterAssetPath = ResourcesFolder + "/DefaultCharacterRoster.asset";
    private const string MeleeProfilePath = CombatDataFolder + "/MeleeProfile_Default.asset";
    private const string DefenseProfilePath = CombatDataFolder + "/DefenseProfile_Default.asset";
    private const string StrikerModulePath = CombatDataFolder + "/ArchetypeModule_FastStriker.asset";
    private const string BruiserModulePath = CombatDataFolder + "/ArchetypeModule_HeavyBruiser.asset";
    private const string ParryModulePath = CombatDataFolder + "/ArchetypeModule_ParrySpecialist.asset";
    private const string PlayerPrefabPath = "Assets/_Project/Prefabs/3.prefab";
    private const string Prototype2PrefabPath = "Assets/_Project/Prefabs/Prototype2.prefab";
    private const string CameraRigPrefabPath = "Assets/_Project/Prefabs/cM.prefab";
    private const string AudioLibraryPath = "Assets/_Project/Resources/DefaultAudioLibrary.asset";

    private static readonly string[] CombatScenePaths =
    {
        "Assets/_Project/Scenes/The Action.unity",
        "Assets/_Project/Scenes/Shibuya.unity"
    };

    [MenuItem("Tools/StellaClash/Build-Proof Camera & Modular Melee Auto-Setup (Unity 6 Safe)")]
    public static void RunFullAutoSetup()
    {
        EnsureFolderPath(CombatDataFolder);

        MeleeCombatProfile_SO meleeProfile = GetOrCreateSO<MeleeCombatProfile_SO>(MeleeProfilePath);
        DefenseProfile_SO defenseProfile = GetOrCreateSO<DefenseProfile_SO>(DefenseProfilePath);
        StrikerModule_SO strikerModule = GetOrCreateSO<StrikerModule_SO>(StrikerModulePath);
        HeavyBruiserModule_SO bruiserModule = GetOrCreateSO<HeavyBruiserModule_SO>(BruiserModulePath);
        ParrySpecialistModule_SO parryModule = GetOrCreateSO<ParrySpecialistModule_SO>(ParryModulePath);

        if (strikerModule != null)
        {
            strikerModule.moduleDisplayName = "Fast Striker (Momentum & Shadow Counter)";
            strikerModule.moduleSummary = "Stacking hit speed + extended Hit 1 magnet + empowered Perfect Dodge Counter Slash.";
            EditorUtility.SetDirty(strikerModule);
        }

        if (bruiserModule != null)
        {
            bruiserModule.moduleDisplayName = "Heavy Bruiser (Poise & Seismic Parry)";
            bruiserModule.moduleSummary = "Finisher Hyper-Armor + wide cleave + heavy Boss Stagger + Seismic Shockwave on Perfect Parry.";
            EditorUtility.SetDirty(bruiserModule);
        }

        if (parryModule != null)
        {
            parryModule.moduleDisplayName = "Parry Specialist (Chain Deflect & Riposte)";
            parryModule.moduleSummary = "Extended Parry window + instant multi-parry cooldown reset + empowered Boss posture Riposte.";
            EditorUtility.SetDirty(parryModule);
        }

        int wiredChars = WireAllCharacterDataAssets(meleeProfile, defenseProfile, strikerModule, bruiserModule);
        bool cleanedPlayerPrefab = RepairPlayerPrefabSafe(PlayerPrefabPath, addModularComponents: true);
        bool cleanedPrototype2 = RepairPlayerPrefabSafe(Prototype2PrefabPath, addModularComponents: true);
        int addedAudioKeys = EnsureDefenseAudioCues();
        CharacterRoster_SO roster = BuildOrUpdateCharacterRoster();
        int cleanedScenes = CleanCombatScenesAndPlaceSpawnPoints(roster);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log(
            $"<color=cyan>[StellaClash Auto-Setup Complete]</color>\n" +
            $"• Combat SOs ready under {CombatDataFolder}\n" +
            $"• CharacterData_SO assets wired: {wiredChars}\n" +
            $"• 3.prefab cleaned & modularized: {cleanedPlayerPrefab}\n" +
            $"• Prototype2.prefab cleaned & modularized: {cleanedPrototype2}\n" +
            $"• DefaultCharacterRoster ready at {RosterAssetPath} ({(roster != null && roster.characters != null ? roster.characters.Length : 0)} characters)\n" +
            $"• Combat scenes migrated to Dynamic Spawning (pre-placed players removed + PlayerSpawnPoint added): {cleanedScenes}/{CombatScenePaths.Length}\n" +
            $"• Defense SFX cues added to DefaultAudioLibrary: {addedAudioKeys}");
    }

    [MenuItem("Tools/StellaClash/Dynamic Player Spawning Auto-Setup (Clean Scenes & Create Roster)")]
    public static void SetupDynamicPlayerSpawningOnly()
    {
        EnsureFolderPath(ResourcesFolder);
        CharacterRoster_SO roster = BuildOrUpdateCharacterRoster();
        int cleanedScenes = CleanCombatScenesAndPlaceSpawnPoints(roster);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log(
            $"<color=cyan>[Dynamic Player Spawning Setup Complete]</color>\n" +
            $"• Roster: {RosterAssetPath} ({(roster != null && roster.characters != null ? roster.characters.Length : 0)} characters)\n" +
            $"• Combat scenes cleaned & outfitted with PlayerSpawnPoint + StagePlayerSpawner: {cleanedScenes}/{CombatScenePaths.Length}");
    }

    private static CharacterRoster_SO BuildOrUpdateCharacterRoster()
    {
        EnsureFolderPath(ResourcesFolder);
        CharacterRoster_SO roster = GetOrCreateSO<CharacterRoster_SO>(RosterAssetPath);
        if (roster == null) return null;

        string[] guids = AssetDatabase.FindAssets("t:CharacterData_SO", new[] { "Assets/_Project/Data" });
        var list = new List<CharacterData_SO>();
        for (int i = 0; i < guids.Length; i++)
        {
            string p = AssetDatabase.GUIDToAssetPath(guids[i]);
            CharacterData_SO so = AssetDatabase.LoadAssetAtPath<CharacterData_SO>(p);
            if (so != null) list.Add(so);
        }

        // Order deterministically by characterID (CHAR_01 HIKARI -> CHAR_02 HARU -> ...)
        list.Sort((a, b) => string.Compare(a.characterID, b.characterID, System.StringComparison.OrdinalIgnoreCase));

        roster.characters = list.ToArray();
        roster.defaultPlayerShellPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        roster.persistentCameraRigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CameraRigPrefabPath);
        EditorUtility.SetDirty(roster);
        return roster;
    }

    private static int CleanCombatScenesAndPlaceSpawnPoints(CharacterRoster_SO roster)
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.LogWarning("[BuildProofAndMeleeSetupTool] Scene migration skipped because current modified scene was not saved.");
            return 0;
        }

        string originalScenePath = SceneManager.GetActiveScene().path;
        int migrated = 0;

        for (int i = 0; i < CombatScenePaths.Length; i++)
        {
            string scenePath = CombatScenePaths[i];
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null) continue;

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid()) continue;

            Vector3 capturedPos = Vector3.zero;
            Quaternion capturedRot = Quaternion.identity;
            bool capturedFromPrePlaced = false;

            // 1. Find and remove all pre-placed player roots in this combat scene
            var toDelete = new List<GameObject>();
            PlayerMovement[] movements = Object.FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include);
            for (int m = 0; m < movements.Length; m++)
            {
                if (movements[m] == null) continue;
                GameObject root = movements[m].gameObject;
                if (!capturedFromPrePlaced)
                {
                    capturedPos = root.transform.position;
                    capturedRot = root.transform.rotation;
                    capturedFromPrePlaced = true;
                }
                if (!toDelete.Contains(root)) toDelete.Add(root);
            }

            GameObject[] tagged = GameObject.FindGameObjectsWithTag("Player");
            for (int t = 0; t < tagged.Length; t++)
            {
                GameObject go = tagged[t];
                if (go == null) continue;
                if (!capturedFromPrePlaced)
                {
                    capturedPos = go.transform.position;
                    capturedRot = go.transform.rotation;
                    capturedFromPrePlaced = true;
                }
                if (!toDelete.Contains(go)) toDelete.Add(go);
            }

            for (int d = 0; d < toDelete.Count; d++)
            {
                if (toDelete[d] != null)
                {
                    Object.DestroyImmediate(toDelete[d]);
                }
            }

            // 2. Ensure a clean PlayerSpawnPoint exists at the captured pose
            PlayerSpawnPoint spawnPt = Object.FindAnyObjectByType<PlayerSpawnPoint>(FindObjectsInactive.Include);
            if (spawnPt == null)
            {
                GameObject ptGo = new GameObject("PlayerSpawnPoint");
                ptGo.transform.SetPositionAndRotation(capturedPos, capturedRot);
                spawnPt = ptGo.AddComponent<PlayerSpawnPoint>();
            }
            else if (capturedFromPrePlaced)
            {
                spawnPt.transform.SetPositionAndRotation(capturedPos, capturedRot);
            }

            // 3. Ensure a [StagePlayerSpawner] exists and is wired to PlayerSpawnPoint + DefaultCharacterRoster
            StagePlayerSpawner spawner = Object.FindAnyObjectByType<StagePlayerSpawner>(FindObjectsInactive.Include);
            if (spawner == null)
            {
                GameObject spGo = new GameObject("[StagePlayerSpawner]");
                spawner = spGo.AddComponent<StagePlayerSpawner>();
            }

            SerializedObject soSpawner = new SerializedObject(spawner);
            SerializedProperty spProp = soSpawner.FindProperty("spawnPoint");
            if (spProp != null) spProp.objectReferenceValue = spawnPt;
            SerializedProperty rosterProp = soSpawner.FindProperty("characterRoster");
            if (rosterProp != null && roster != null) rosterProp.objectReferenceValue = roster;
            SerializedProperty fallbackCharProp = soSpawner.FindProperty("editorFallbackCharacter");
            if (fallbackCharProp != null && roster != null && roster.characters != null && roster.characters.Length > 0)
            {
                fallbackCharProp.objectReferenceValue = roster.characters[0];
            }
            soSpawner.ApplyModifiedPropertiesWithoutUndo();

            // 4. Bake Shibuya map floor/sidewalk/obstacle/perimeter colliders & NavMeshSurface directly into the scene if present
            ShibuyaArenaColliderSetup shibuyaColliders = Object.FindAnyObjectByType<ShibuyaArenaColliderSetup>(FindObjectsInactive.Include);
            if (shibuyaColliders != null)
            {
                shibuyaColliders.ApplyArenaColliders();
            }

            // 5. Ensure The Action has hard XZ playable bounds + solid perimeter walls (and trigger-safe room bounds collider)
            if (scene.name == "The Action")
            {
                ArenaPlayableBounds arenaBounds = Object.FindAnyObjectByType<ArenaPlayableBounds>(FindObjectsInactive.Include);
                if (arenaBounds == null)
                {
                    GameObject boundsGo = new GameObject("[TheAction_PlayableBounds]");
                    int obstacleLayer = LayerMask.NameToLayer("Obstacle");
                    boundsGo.layer = obstacleLayer != -1 ? obstacleLayer : 0;
                    arenaBounds = boundsGo.AddComponent<ArenaPlayableBounds>();
                }
                arenaBounds.RefreshBoundsAndWalls();
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            migrated++;
        }

        if (!string.IsNullOrEmpty(originalScenePath) && AssetDatabase.LoadAssetAtPath<SceneAsset>(originalScenePath) != null)
        {
            EditorSceneManager.OpenScene(originalScenePath, OpenSceneMode.Single);
        }

        return migrated;
    }

    private static int WireAllCharacterDataAssets(
        MeleeCombatProfile_SO meleeProfile,
        DefenseProfile_SO defenseProfile,
        StrikerModule_SO strikerModule,
        HeavyBruiserModule_SO bruiserModule)
    {
        string[] guids = AssetDatabase.FindAssets("t:CharacterData_SO", new[] { "Assets/_Project/Data" });
        int count = 0;

        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            CharacterData_SO data = AssetDatabase.LoadAssetAtPath<CharacterData_SO>(path);
            if (data == null) continue;

            bool dirty = false;
            if (data.defenseProfile == null && defenseProfile != null)
            {
                data.defenseProfile = defenseProfile;
                dirty = true;
            }

            if (data.combatArchetype != CharacterCombatArchetype.RangedCaster)
            {
                if (data.meleeProfile == null && meleeProfile != null)
                {
                    data.meleeProfile = meleeProfile;
                    dirty = true;
                }

                if (data.meleeArchetypeModule == null)
                {
                    data.meleeArchetypeModule = data.combatArchetype == CharacterCombatArchetype.HeavyBreaker
                        ? (MeleeArchetypeModule_SO)bruiserModule
                        : strikerModule;
                    dirty = true;
                }
            }

            if (dirty)
            {
                EditorUtility.SetDirty(data);
                count++;
            }
        }

        return count;
    }

    private static bool RepairPlayerPrefabSafe(string prefabPath, bool addModularComponents)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
            return false;

        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        if (root == null) return false;

        try
        {
            // 1. Remove Missing Scripts (e.g. deleted PlayerExecution) safely
            GameObjectUtility.RemoveMonoBehavioursWithMissingScript(root);
            Transform[] children = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(children[i].gameObject);
            }

            if (addModularComponents)
            {
                // 2. Deduplicate stacked CinemachineImpulseSource components down to 1
                CinemachineImpulseSource[] impulses = root.GetComponents<CinemachineImpulseSource>();
                for (int i = 1; i < impulses.Length; i++)
                {
                    Object.DestroyImmediate(impulses[i], true);
                }

                // 3. Ensure modular components are attached
                GetOrAdd<PlayerInputReader>(root);
                GetOrAdd<MeleeComboExecutor>(root);
                GetOrAdd<PlayerDefenseController>(root);

                // 4. Ensure PlayerLockOn.obstacleLayers includes Default (0) | Obstacle (6) AND parity with 3.prefab reticle sprite
                PlayerLockOn lockOn = root.GetComponent<PlayerLockOn>();
                if (lockOn != null)
                {
                    SerializedObject so = new SerializedObject(lockOn);
                    SerializedProperty obsProp = so.FindProperty("obstacleLayers");
                    if (obsProp != null)
                    {
                        int obsLayer = LayerMask.NameToLayer("Obstacle");
                        int mask = (1 << 0) | (obsLayer != -1 ? (1 << obsLayer) : 0);
                        obsProp.intValue = mask;
                    }

                    // Sync lockOnReticleSprite from default shell (3.prefab) so non-default characters never show a white square
                    SerializedProperty spriteProp = so.FindProperty("lockOnReticleSprite");
                    if (spriteProp != null && spriteProp.objectReferenceValue == null)
                    {
                        GameObject defaultShell = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
                        if (defaultShell != null && defaultShell.TryGetComponent<PlayerLockOn>(out var defaultLockOn) && defaultLockOn.LockOnReticleSprite != null)
                        {
                            spriteProp.objectReferenceValue = defaultLockOn.LockOnReticleSprite;
                        }
                    }

                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                // 5. Disable any broken TrailRenderer with missing material (prevents magenta ribbon artifacts)
                TrailRenderer[] trails = root.GetComponentsInChildren<TrailRenderer>(true);
                for (int i = 0; i < trails.Length; i++)
                {
                    if (trails[i] != null && trails[i].sharedMaterial == null)
                    {
                        trails[i].enabled = false;
                    }
                }
            }

            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static int EnsureDefenseAudioCues()
    {
        AudioLibrary_SO lib = AssetDatabase.LoadAssetAtPath<AudioLibrary_SO>(AudioLibraryPath);
        if (lib == null) return 0;

        if (lib.sfxCues == null) lib.sfxCues = new List<SFXCueEntry>();

        AudioClip heavyHitFallback = FindExistingClip(lib, AudioKeys.Combat_HeavyHit);
        AudioClip hitFallback = FindExistingClip(lib, AudioKeys.Combat_HitImpact);
        AudioClip dodgeFallback = FindExistingClip(lib, AudioKeys.Combat_Dodge);
        AudioClip stunFallback = FindExistingClip(lib, AudioKeys.Combat_BossStun);
        AudioClip skillFallback = FindExistingClip(lib, AudioKeys.Combat_SkillCast);

        int added = 0;
        added += EnsureCue(lib, AudioKeys.Combat_GuardBlock, hitFallback, 0.85f, 0.78f, 0.86f, 0.04f, false);
        added += EnsureCue(lib, AudioKeys.Combat_Parry, stunFallback != null ? stunFallback : heavyHitFallback, 1.0f, 1.15f, 1.25f, 0.05f, true);
        added += EnsureCue(lib, AudioKeys.Combat_PerfectDodge, dodgeFallback, 0.95f, 1.22f, 1.32f, 0.08f, true);
        added += EnsureCue(lib, AudioKeys.Combat_CounterSlash, heavyHitFallback != null ? heavyHitFallback : hitFallback, 1.0f, 1.05f, 1.12f, 0.05f, false);
        added += EnsureCue(lib, AudioKeys.Combat_ShockwaveBreak, skillFallback != null ? skillFallback : heavyHitFallback, 1.0f, 0.85f, 0.95f, 0.08f, false);

        if (added > 0)
        {
            EditorUtility.SetDirty(lib);
        }
        return added;
    }

    private static AudioClip FindExistingClip(AudioLibrary_SO lib, string key)
    {
        if (lib == null || lib.sfxCues == null) return null;
        for (int i = 0; i < lib.sfxCues.Count; i++)
        {
            var entry = lib.sfxCues[i];
            if (entry != null && string.Equals(entry.key, key, System.StringComparison.OrdinalIgnoreCase) &&
                entry.clips != null && entry.clips.Length > 0 && entry.clips[0] != null)
            {
                return entry.clips[0];
            }
        }
        return null;
    }

    private static int EnsureCue(
        AudioLibrary_SO lib,
        string key,
        AudioClip clip,
        float volume,
        float minPitch,
        float maxPitch,
        float cooldown,
        bool is2D)
    {
        for (int i = 0; i < lib.sfxCues.Count; i++)
        {
            if (lib.sfxCues[i] != null && string.Equals(lib.sfxCues[i].key, key, System.StringComparison.OrdinalIgnoreCase))
                return 0;
        }

        lib.sfxCues.Add(new SFXCueEntry
        {
            key = key,
            clips = clip != null ? new[] { clip } : System.Array.Empty<AudioClip>(),
            volume = volume,
            minPitch = minPitch,
            maxPitch = maxPitch,
            minCooldown = cooldown,
            is2D = is2D,
            spatialBlend = is2D ? 0f : 0.65f,
            minDistance = 4f,
            maxDistance = 35f
        });
        return 1;
    }

    private static T GetOrCreateSO<T>(string assetPath) where T : ScriptableObject
    {
        T existing = AssetDatabase.LoadAssetAtPath<T>(assetPath);
        if (existing != null) return existing;

        T created = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(created, assetPath);
        return created;
    }

    private static T GetOrAdd<T>(GameObject go) where T : Component
    {
        T comp = go.GetComponent<T>();
        return comp != null ? comp : go.AddComponent<T>();
    }

    private static void EnsureFolderPath(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath)) return;
        string[] parts = folderPath.Split('/');
        string current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next))
            {
                AssetDatabase.CreateFolder(current, parts[i]);
            }
            current = next;
        }
    }
}
#endif
