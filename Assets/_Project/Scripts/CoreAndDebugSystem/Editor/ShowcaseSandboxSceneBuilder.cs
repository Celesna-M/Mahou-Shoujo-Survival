#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// CoreAndDebugSystem/Editor: 1-Click Builder for the Strictly Isolated Gameplay Showcase & Recording Sandbox.
/// - Generates and saves Assets/_Project/Scenes/ShowcaseSandbox.unity without touching any campaign scene.
/// - Explicitly guarantees ShowcaseSandbox.unity is NOT present in EditorBuildSettings.scenes.
/// - Builds a 60m x 60m studio floor on the Ground layer with BoxCollider + pre-baked NavMeshSurface,
///   high-contrast cinematic lighting + URP Bloom Volume, PlayerSpawnPoint, StagePlayerSpawner,
///   PersistentPlayerCameraRig (cM.prefab), standalone BattleHUD, EventSystem, and ShowcaseSandboxController.
/// </summary>
public static class ShowcaseSandboxSceneBuilder
{
    private const string SandboxScenePath = "Assets/_Project/Scenes/ShowcaseSandbox.unity";
    private const string MaterialsFolder = "Assets/_Project/Art/Materials";
    private const string FloorMaterialPath = MaterialsFolder + "/M_ShowcaseSandbox_Floor.mat";
    private const string FloorGridTexPath = MaterialsFolder + "/T_ShowcaseSandbox_Grid.png";

    private const string CameraRigPrefabPath = "Assets/_Project/Prefabs/cM.prefab";
    private const string RosterAssetPath = "Assets/_Project/Resources/DefaultCharacterRoster.asset";
    private const string MinionPrefabPath = "Assets/_Project/Prefabs/Shibahu_skechfab.prefab";
    private const string BossPrefabPath = "Assets/_Project/Prefabs/Asuka.prefab";
    private const string MeleeProfilePath = "Assets/_Project/Data/Combat/MeleeProfile_Default.asset";
    private const string StrikerModulePath = "Assets/_Project/Data/Combat/ArchetypeModule_FastStriker.asset";
    private const string BruiserModulePath = "Assets/_Project/Data/Combat/ArchetypeModule_HeavyBruiser.asset";
    private const string ParryModulePath = "Assets/_Project/Data/Combat/ArchetypeModule_ParrySpecialist.asset";

    [MenuItem("Tools/StellaClash/Create & Open Showcase Sandbox Scene")]
    public static void CreateAndOpenShowcaseSandboxScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.LogWarning("[ShowcaseSandboxBuilder] Cancelled because current modified scene was not saved.");
            return;
        }

        EnsureFolderPath("Assets/_Project/Scenes");
        EnsureFolderPath(MaterialsFolder);

        // 1. Create brand-new empty isolated scene (NEVER opens or touches Shibuya / The Action / Lobby / MainMenu)
        Scene sandboxScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // 2. Studio / Cinematic Lighting & Atmosphere (high contrast so magic VFX and anime shaders pop)
        ConfigureStudioLightingAndVolume();

        // 3. Clean 60m x 60m Flat Test Arena Floor (Ground layer + BoxCollider + NavMeshSurface + Perimeter Walls)
        BuildArenaFloorAndNavMesh();

        // 4. PlayerSpawnPoint & StagePlayerSpawner (wired to DefaultCharacterRoster)
        GameObject spawnPtGo = new GameObject("PlayerSpawnPoint");
        spawnPtGo.transform.SetPositionAndRotation(new Vector3(0f, 0f, -4f), Quaternion.identity);
        PlayerSpawnPoint spawnPoint = spawnPtGo.AddComponent<PlayerSpawnPoint>();

        CharacterRoster_SO roster = AssetDatabase.LoadAssetAtPath<CharacterRoster_SO>(RosterAssetPath);
        GameObject spawnerGo = new GameObject("[StagePlayerSpawner]");
        StagePlayerSpawner spawner = spawnerGo.AddComponent<StagePlayerSpawner>();
        WireStagePlayerSpawner(spawner, spawnPoint, roster);

        // 5. PersistentPlayerCameraRig (cM.prefab)
        GameObject camPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CameraRigPrefabPath);
        if (camPrefab != null)
        {
            GameObject camInst = (GameObject)PrefabUtility.InstantiatePrefab(camPrefab);
            if (camInst != null)
            {
                camInst.name = "cM_PersistentCameraRig";
            }
        }
        else
        {
            Debug.LogWarning($"[ShowcaseSandboxBuilder] Could not find {CameraRigPrefabPath}. StagePlayerSpawner will fallback if configured.");
        }

        // 6. Standalone BattleHUD Canvas (clean recording-ready HUD without opening any campaign scene)
        BuildStandaloneBattleHUD();

        // 7. EventSystem with New Input System UI Module
        GameObject eventSysGo = new GameObject("EventSystem");
        eventSysGo.AddComponent<EventSystem>();
        eventSysGo.AddComponent<InputSystemUIInputModule>();

        // 8. Dedicated ShowcaseSandboxController (wired to roster, spawn point, Shibahu & Asuka prefabs)
        GameObject controllerGo = new GameObject("[ShowcaseSandboxController]");
        ShowcaseSandboxController controller = controllerGo.AddComponent<ShowcaseSandboxController>();
        WireSandboxController(controller, roster, spawnPoint);

        // 9. Save ShowcaseSandbox.unity & strictly guarantee it is NOT in EditorBuildSettings.scenes
        EditorSceneManager.MarkSceneDirty(sandboxScene);
        bool saved = EditorSceneManager.SaveScene(sandboxScene, SandboxScenePath);
        EnsureSandboxExcludedFromBuildSettings();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        if (saved)
        {
            Debug.Log(
                $"<color=cyan>[Showcase Sandbox & Unified Recording Director Ready]</color>\n" +
                $"• Scene saved & opened: {SandboxScenePath}\n" +
                $"• Strictly excluded from EditorBuildSettings.scenes (never ships in real builds)\n" +
                $"• 60m x 60m Ground Floor + NavMeshSurface baked + Studio Lighting + URP Post-Processing ready\n" +
                $"• Universal Director works across Shibuya, The Action, ShowcaseSandbox & future combat stages: [F9] Panel | [F1] Clean OBS HUD | [F2] Slow-Mo / Freeze | [F3] FreeCam | [F4] Gold | [F5] Crimson | [F6] TP to Cam");
        }
    }

    private static void ConfigureStudioLightingAndVolume()
    {
        RenderSettings.skybox = null;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.24f, 0.28f, 0.40f, 1f);
        RenderSettings.ambientEquatorColor = new Color(0.16f, 0.18f, 0.25f, 1f);
        RenderSettings.ambientGroundColor = new Color(0.08f, 0.09f, 0.13f, 1f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.07f, 0.09f, 0.14f, 1f);
        RenderSettings.fogDensity = 0.0045f;

        GameObject lightGroup = new GameObject("[Studio_Lighting]");

        // Key Directional Light (warm-neutral soft studio shadows)
        GameObject keyGo = new GameObject("KeyLight_Studio");
        keyGo.transform.SetParent(lightGroup.transform, false);
        keyGo.transform.rotation = Quaternion.Euler(48f, -32f, 0f);
        Light keyLight = keyGo.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.color = new Color(1.0f, 0.96f, 0.92f, 1f);
        keyLight.intensity = 1.35f;
        keyLight.shadows = LightShadows.Soft;
        keyLight.shadowStrength = 0.72f;
        RenderSettings.sun = keyLight;

        // Cool Back-Rim Directional Light (highlights anime character silhouettes & VFX edges)
        GameObject rimGo = new GameObject("RimLight_Cool");
        rimGo.transform.SetParent(lightGroup.transform, false);
        rimGo.transform.rotation = Quaternion.Euler(22f, 148f, 0f);
        Light rimLight = rimGo.AddComponent<Light>();
        rimLight.type = LightType.Directional;
        rimLight.color = new Color(0.52f, 0.76f, 1.0f, 1f);
        rimLight.intensity = 0.48f;
        rimLight.shadows = LightShadows.None;

        // URP Post-Processing Volume (reuses existing project PostProProfile / DefaultVolumeProfile for Bloom)
        VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/PostProProfile.asset");
        if (profile == null)
        {
            profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/DefaultVolumeProfile.asset");
        }

        GameObject volGo = new GameObject("GlobalVolume_Showcase");
        volGo.transform.SetParent(lightGroup.transform, false);
        Volume vol = volGo.AddComponent<Volume>();
        vol.isGlobal = true;
        vol.priority = 1f;
        vol.sharedProfile = profile;
    }

    private static void BuildArenaFloorAndNavMesh()
    {
        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer == -1) groundLayer = 0;

        int obstacleLayer = LayerMask.NameToLayer("Obstacle");
        if (obstacleLayer == -1) obstacleLayer = 0;

        GameObject arenaRoot = new GameObject("[Showcase_Arena_60x60]");

        // 60m x 60m flat floor with top walkable surface at exact Y = 0.0
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "ArenaFloor_60x60";
        floor.transform.SetParent(arenaRoot.transform, false);
        floor.transform.position = new Vector3(0f, -0.5f, 0f);
        floor.transform.localScale = new Vector3(60f, 1f, 60f);
        floor.layer = groundLayer;
        floor.isStatic = true;

        Material floorMat = CreateOrLoadStudioFloorMaterial();
        if (floorMat != null && floor.TryGetComponent<Renderer>(out var floorRend))
        {
            floorRend.sharedMaterial = floorMat;
        }

        // Invisible perimeter walls at +-30m so characters & enemies stay cleanly inside the 60x60 arena
        GameObject wallsRoot = new GameObject("[Sandbox_PerimeterWalls]");
        wallsRoot.transform.SetParent(arenaRoot.transform, false);
        CreateInvisibleWall(wallsRoot.transform, "Wall_North", new Vector3(0f, 5f, 30.5f), new Vector3(62f, 12f, 1f), obstacleLayer);
        CreateInvisibleWall(wallsRoot.transform, "Wall_South", new Vector3(0f, 5f, -30.5f), new Vector3(62f, 12f, 1f), obstacleLayer);
        CreateInvisibleWall(wallsRoot.transform, "Wall_East", new Vector3(30.5f, 5f, 0f), new Vector3(1f, 12f, 62f), obstacleLayer);
        CreateInvisibleWall(wallsRoot.transform, "Wall_West", new Vector3(-30.5f, 5f, 0f), new Vector3(1f, 12f, 62f), obstacleLayer);

        // Pre-configured & auto-baked NavMeshSurface so Shibahu & Asuka navigate immediately
        NavMeshSurface surface = floor.AddComponent<NavMeshSurface>();
        surface.collectObjects = CollectObjects.All;
        surface.layerMask = (1 << groundLayer) | (1 << 0);
        surface.useGeometry = UnityEngine.AI.NavMeshCollectGeometry.PhysicsColliders;
        surface.BuildNavMesh();
    }

    private static void CreateInvisibleWall(Transform parent, string name, Vector3 pos, Vector3 size, int layer)
    {
        GameObject wall = new GameObject(name);
        wall.transform.SetParent(parent, false);
        wall.transform.position = pos;
        wall.layer = layer;
        BoxCollider box = wall.AddComponent<BoxCollider>();
        box.size = size;
        box.isTrigger = false;
    }

    private static Material CreateOrLoadStudioFloorMaterial()
    {
        Texture2D gridTex = CreateOrLoadStudioGridTexture();

        Material existing = AssetDatabase.LoadAssetAtPath<Material>(FloorMaterialPath);
        if (existing != null)
        {
            if (gridTex != null)
            {
                if (existing.HasProperty("_BaseMap"))
                {
                    existing.SetTexture("_BaseMap", gridTex);
                    existing.SetTextureScale("_BaseMap", new Vector2(30f, 30f));
                }
                else if (existing.HasProperty("_MainTex"))
                {
                    existing.SetTexture("_MainTex", gridTex);
                    existing.SetTextureScale("_MainTex", new Vector2(30f, 30f));
                }
            }
            EditorUtility.SetDirty(existing);
            return existing;
        }

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        if (urpLit == null) urpLit = Shader.Find("Standard");
        if (urpLit == null) return null;

        Material mat = new Material(urpLit);
        mat.name = "M_ShowcaseSandbox_Floor";
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.88f, 0.90f, 0.95f, 1f));
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.28f);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.08f);
        if (gridTex != null)
        {
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", gridTex);
                mat.SetTextureScale("_BaseMap", new Vector2(30f, 30f));
            }
            else if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", gridTex);
                mat.SetTextureScale("_MainTex", new Vector2(30f, 30f));
            }
        }

        AssetDatabase.CreateAsset(mat, FloorMaterialPath);
        return mat;
    }

    private static Texture2D CreateOrLoadStudioGridTexture()
    {
        Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(FloorGridTexPath);
        if (existing != null) return existing;

        const int size = 256;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32 baseCol = new Color32(34, 38, 48, 255);
        Color32 subGridCol = new Color32(46, 52, 66, 255);
        Color32 majorGridCol = new Color32(76, 92, 118, 255);

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool isMajor = (x < 3 || y < 3 || x >= size - 2 || y >= size - 2);
                bool isSub = (Mathf.Abs(x - size / 2) <= 1 || Mathf.Abs(y - size / 2) <= 1);
                pixels[y * size + x] = isMajor ? majorGridCol : (isSub ? subGridCol : baseCol);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();

        byte[] pngBytes = tex.EncodeToPNG();
        UnityEngine.Object.DestroyImmediate(tex);

        string fullDiskPath = Path.GetFullPath(FloorGridTexPath);
        string dir = Path.GetDirectoryName(fullDiskPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
        File.WriteAllBytes(fullDiskPath, pngBytes);
        AssetDatabase.ImportAsset(FloorGridTexPath, ImportAssetOptions.ForceUpdate);

        TextureImporter importer = AssetImporter.GetAtPath(FloorGridTexPath) as TextureImporter;
        if (importer != null)
        {
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.anisoLevel = 8;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Texture2D>(FloorGridTexPath);
    }

    private static void BuildStandaloneBattleHUD()
    {
        GameObject canvasGo = new GameObject("BattleHUD_Canvas");
        Canvas canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 20;

        CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasGo.AddComponent<GraphicRaycaster>();
        BattleHUD hud = canvasGo.AddComponent<BattleHUD>();

        // Bottom-Left Player HP & Stamina Bars
        Image hpFill = CreateBar(canvasGo.transform, "PlayerHP_Bar", new Vector2(0f, 0f), new Vector2(40f, 72f), new Vector2(360f, 22f), new Color(0.92f, 0.24f, 0.42f, 1f));
        Image staminaFill = CreateBar(canvasGo.transform, "PlayerStamina_Bar", new Vector2(0f, 0f), new Vector2(40f, 44f), new Vector2(300f, 14f), new Color(0.32f, 0.84f, 1.0f, 1f));

        // Bottom-Center Skill Ready Prompt
        GameObject skillPromptGo = new GameObject("SkillPrompt_Text");
        skillPromptGo.transform.SetParent(canvasGo.transform, false);
        RectTransform skillRt = skillPromptGo.AddComponent<RectTransform>();
        skillRt.anchorMin = new Vector2(0.5f, 0f);
        skillRt.anchorMax = new Vector2(0.5f, 0f);
        skillRt.pivot = new Vector2(0.5f, 0f);
        skillRt.anchoredPosition = new Vector2(0f, 48f);
        skillRt.sizeDelta = new Vector2(420f, 36f);
        TextMeshProUGUI skillTxt = skillPromptGo.AddComponent<TextMeshProUGUI>();
        skillTxt.text = "[E / F] SKILL READY";
        skillTxt.fontSize = 22f;
        skillTxt.fontStyle = FontStyles.Bold;
        skillTxt.alignment = TextAlignmentOptions.Center;
        skillTxt.raycastTarget = false;

        // Top-Center Boss HP & Stagger Bar Container
        GameObject bossContainer = new GameObject("BossBar_Container");
        bossContainer.transform.SetParent(canvasGo.transform, false);
        RectTransform bossRt = bossContainer.AddComponent<RectTransform>();
        bossRt.anchorMin = new Vector2(0.5f, 1f);
        bossRt.anchorMax = new Vector2(0.5f, 1f);
        bossRt.pivot = new Vector2(0.5f, 1f);
        bossRt.anchoredPosition = new Vector2(0f, -58f);
        bossRt.sizeDelta = new Vector2(680f, 64f);

        GameObject bossNameGo = new GameObject("BossName_Text");
        bossNameGo.transform.SetParent(bossContainer.transform, false);
        RectTransform bossNameRt = bossNameGo.AddComponent<RectTransform>();
        bossNameRt.anchorMin = new Vector2(0f, 1f);
        bossNameRt.anchorMax = new Vector2(1f, 1f);
        bossNameRt.pivot = new Vector2(0.5f, 1f);
        bossNameRt.anchoredPosition = Vector2.zero;
        bossNameRt.sizeDelta = new Vector2(0f, 26f);
        TextMeshProUGUI bossNameTxt = bossNameGo.AddComponent<TextMeshProUGUI>();
        bossNameTxt.text = "BOSS";
        bossNameTxt.fontSize = 20f;
        bossNameTxt.fontStyle = FontStyles.Bold;
        bossNameTxt.alignment = TextAlignmentOptions.Center;
        bossNameTxt.raycastTarget = false;

        Image bossHpFill = CreateBar(bossContainer.transform, "BossHP_Bar", new Vector2(0.5f, 1f), new Vector2(0f, -34f), new Vector2(640f, 18f), new Color(0.88f, 0.16f, 0.24f, 1f), centered: true);
        Image bossStaggerFill = CreateBar(bossContainer.transform, "BossStagger_Bar", new Vector2(0.5f, 1f), new Vector2(0f, -56f), new Vector2(640f, 10f), new Color(1.0f, 0.78f, 0.22f, 1f), centered: true);
        bossContainer.SetActive(false);

        // Fullscreen Flash Overlays (transparent, non-raycast)
        Image whiteFlash = CreateFullscreenOverlay(canvasGo.transform, "WhiteFlash_Overlay", new Color(1f, 1f, 1f, 0f));
        Image dmgFlash = CreateFullscreenOverlay(canvasGo.transform, "DamageFlash_Overlay", new Color(1f, 0f, 0f, 0f));

        // Wire BattleHUD fields via SerializedObject
        SerializedObject soHud = new SerializedObject(hud);
        SetObjProp(soHud, "hpFillImage", hpFill);
        SetObjProp(soHud, "staminaFillImage", staminaFill);
        SetObjProp(soHud, "bossBarContainer", bossContainer);
        SetObjProp(soHud, "bossHpFillImage", bossHpFill);
        SetObjProp(soHud, "bossStaggerFillImage", bossStaggerFill);
        SetObjProp(soHud, "bossNameText", bossNameTxt);
        SetObjProp(soHud, "executePromptText", skillTxt);
        SetObjProp(soHud, "whiteFlashImage", whiteFlash);
        SetObjProp(soHud, "damageFlashImage", dmgFlash);
        soHud.ApplyModifiedPropertiesWithoutUndo();
    }

    private static Image CreateBar(Transform parent, string name, Vector2 anchor, Vector2 anchoredPos, Vector2 size, Color fillColor, bool centered = false)
    {
        GameObject bgGo = new GameObject(name + "_BG");
        bgGo.transform.SetParent(parent, false);
        RectTransform bgRt = bgGo.AddComponent<RectTransform>();
        bgRt.anchorMin = anchor;
        bgRt.anchorMax = anchor;
        bgRt.pivot = centered ? new Vector2(0.5f, 1f) : new Vector2(0f, 0f);
        bgRt.anchoredPosition = anchoredPos;
        bgRt.sizeDelta = size;

        Image bgImg = bgGo.AddComponent<Image>();
        bgImg.color = new Color(0.08f, 0.09f, 0.14f, 0.82f);
        bgImg.raycastTarget = false;

        GameObject fillGo = new GameObject(name + "_Fill");
        fillGo.transform.SetParent(bgGo.transform, false);
        RectTransform fillRt = fillGo.AddComponent<RectTransform>();
        fillRt.anchorMin = Vector2.zero;
        fillRt.anchorMax = Vector2.one;
        fillRt.offsetMin = new Vector2(2f, 2f);
        fillRt.offsetMax = new Vector2(-2f, -2f);

        Sprite uiFillSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd");
        if (uiFillSprite == null)
        {
            uiFillSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        }

        Image fillImg = fillGo.AddComponent<Image>();
        fillImg.sprite = uiFillSprite;
        fillImg.color = fillColor;
        fillImg.type = Image.Type.Filled;
        fillImg.fillMethod = Image.FillMethod.Horizontal;
        fillImg.fillAmount = 1f;
        fillImg.raycastTarget = false;
        return fillImg;
    }

    private static Image CreateFullscreenOverlay(Transform parent, string name, Color color)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        RectTransform rt = go.AddComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        Image img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static void WireStagePlayerSpawner(StagePlayerSpawner spawner, PlayerSpawnPoint spawnPoint, CharacterRoster_SO roster)
    {
        SerializedObject so = new SerializedObject(spawner);
        SetObjProp(so, "spawnPoint", spawnPoint);
        SetObjProp(so, "characterRoster", roster);
        if (roster != null && roster.characters != null && roster.characters.Length > 0)
        {
            SetObjProp(so, "editorFallbackCharacter", roster.characters[0]);
        }
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void WireSandboxController(ShowcaseSandboxController controller, CharacterRoster_SO roster, PlayerSpawnPoint spawnPoint)
    {
        GameObject minionPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MinionPrefabPath);
        GameObject bossPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BossPrefabPath);
        MeleeCombatProfile_SO meleeProfile = AssetDatabase.LoadAssetAtPath<MeleeCombatProfile_SO>(MeleeProfilePath);
        MeleeArchetypeModule_SO strikerMod = AssetDatabase.LoadAssetAtPath<MeleeArchetypeModule_SO>(StrikerModulePath);
        MeleeArchetypeModule_SO bruiserMod = AssetDatabase.LoadAssetAtPath<MeleeArchetypeModule_SO>(BruiserModulePath);
        MeleeArchetypeModule_SO parryMod = AssetDatabase.LoadAssetAtPath<MeleeArchetypeModule_SO>(ParryModulePath);

        SerializedObject so = new SerializedObject(controller);
        SetObjProp(so, "characterRoster", roster);
        SetObjProp(so, "playerSpawnPoint", spawnPoint);
        SetObjProp(so, "minionEnemyPrefab", minionPrefab);
        SetObjProp(so, "bossEnemyPrefab", bossPrefab);
        SetObjProp(so, "meleeProfileDefault", meleeProfile);
        SetObjProp(so, "strikerModule", strikerMod);
        SetObjProp(so, "bruiserModule", bruiserMod);
        SetObjProp(so, "parrySpecialistModule", parryMod);
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetObjProp(SerializedObject so, string propName, UnityEngine.Object value)
    {
        SerializedProperty prop = so.FindProperty(propName);
        if (prop != null && value != null)
        {
            prop.objectReferenceValue = value;
        }
    }

    private static void EnsureSandboxExcludedFromBuildSettings()
    {
        EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
        if (existing == null || existing.Length == 0) return;

        bool removedAny = false;
        var filtered = new List<EditorBuildSettingsScene>(existing.Length);
        for (int i = 0; i < existing.Length; i++)
        {
            if (existing[i] != null &&
                string.Equals(existing[i].path, SandboxScenePath, StringComparison.OrdinalIgnoreCase))
            {
                removedAny = true;
                continue;
            }
            filtered.Add(existing[i]);
        }

        if (removedAny)
        {
            EditorBuildSettings.scenes = filtered.ToArray();
            Debug.Log("[ShowcaseSandboxBuilder] Removed ShowcaseSandbox.unity from EditorBuildSettings.scenes to enforce strict build isolation.");
        }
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
