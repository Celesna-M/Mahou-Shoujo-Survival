using System;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// CameraSystem: Single Source of Truth for OS Cursor Lock/Visibility and Window Focus Hygiene.
/// - Prevents Alt-Tab cursor unlock desync in standalone builds via OnApplicationFocus / OnApplicationPause.
/// - Tracks scene type (Combat vs UI) and overlay states (Pause, VN, EndScreen, Debug) cleanly.
/// - Eliminates scattered Cursor.lockState mutations across UI, VN, and Combat scripts.
/// </summary>
[DefaultExecutionOrder(-250)]
public class CursorFocusService : MonoBehaviour
{
    private static CursorFocusService instance;
    private static bool isApplicationQuitting;

    [Header("Non-Combat UI Scenes (Cursor Always Unlocked)")]
    [Tooltip("Scene names where the OS cursor should remain unlocked and visible.")]
    [SerializeField] private string[] nonCombatSceneNames = new string[]
    {
        "MainMenu",
        "The Lobby",
        "StageMap",
        "chaBUild"
    };

    private bool isCombatScene;
    private bool isPauseOpen;
    private bool isVNActive;
    private bool isEndScreenActive;
    private bool isDebugOverlayOpen;
    private bool isFreeCamActive;
    private bool isApplicationFocused = true;

    public static CursorFocusService Instance
    {
        get
        {
            if (isApplicationQuitting) return null;
            if (instance == null)
            {
                instance = FindAnyObjectByType<CursorFocusService>();
                if (instance == null && Application.isPlaying)
                {
                    GameObject go = new GameObject("[CursorFocusService]");
                    instance = go.AddComponent<CursorFocusService>();
                }
            }
            return instance;
        }
    }

    public static bool IsCombatScene => instance != null && instance.isCombatScene;
    public static bool IsPauseOpen => instance != null && instance.isPauseOpen;
    public static bool IsVNActive => instance != null && instance.isVNActive;
    public static bool IsEndScreenActive => instance != null && instance.isEndScreenActive;
    public static bool IsFreeCamActive => instance != null && instance.isFreeCamActive;
    public static bool IsApplicationFocused => instance == null || instance.isApplicationFocused;

    /// <summary>
    /// True when gameplay actions (movement, combat, dodge) are allowed to process input.
    /// </summary>
    public static bool IsGameplayInputAllowed =>
        instance == null
        || (instance.isCombatScene
            && !instance.isPauseOpen
            && !instance.isVNActive
            && !instance.isEndScreenActive
            && !instance.isDebugOverlayOpen
            && !instance.isFreeCamActive);

    /// <summary>
    /// True when the camera should lock the OS cursor and accept free-look rotation.
    /// </summary>
    public static bool ShouldLockCursor =>
        instance != null
        && instance.isCombatScene
        && instance.isApplicationFocused
        && !instance.isPauseOpen
        && !instance.isVNActive
        && !instance.isEndScreenActive
        && !instance.isDebugOverlayOpen;

    public static event Action<bool> OnCursorLockStateChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        isApplicationQuitting = false;
        OnCursorLockStateChanged = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void AutoBootstrap()
    {
        if (isApplicationQuitting) return;
        _ = Instance;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        if (transform.parent != null)
        {
            transform.SetParent(null, false);
        }
        DontDestroyOnLoad(gameObject);

        SceneManager.sceneLoaded += OnSceneLoaded;
        EvaluateScene(SceneManager.GetActiveScene().name);
    }

    private void OnApplicationQuit()
    {
        isApplicationQuitting = true;
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive) return;

        // Reset transient stage overlays when transitioning to a new scene
        isPauseOpen = false;
        isVNActive = false;
        isEndScreenActive = false;
        isDebugOverlayOpen = false;
        isFreeCamActive = false;
        EvaluateScene(scene.name);
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        isApplicationFocused = hasFocus;
        if (hasFocus)
        {
            ApplyCursorState();
        }
    }

    private void OnApplicationPause(bool paused)
    {
        if (!paused && isApplicationFocused)
        {
            ApplyCursorState();
        }
    }

    private void EvaluateScene(string sceneName)
    {
        isCombatScene = !IsNonCombatSceneName(sceneName);
        ApplyCursorState();
    }

    private bool IsNonCombatSceneName(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName) || nonCombatSceneNames == null) return false;

        for (int i = 0; i < nonCombatSceneNames.Length; i++)
        {
            if (!string.IsNullOrEmpty(nonCombatSceneNames[i]) &&
                string.Equals(sceneName, nonCombatSceneNames[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static void SetPauseState(bool open)
    {
        var svc = Instance;
        if (svc == null) return;
        svc.isPauseOpen = open;
        svc.ApplyCursorState();
    }

    public static void SetVNState(bool playing)
    {
        var svc = Instance;
        if (svc == null) return;
        svc.isVNActive = playing;
        svc.ApplyCursorState();
    }

    public static void SetEndScreenState(bool active)
    {
        var svc = Instance;
        if (svc == null) return;
        svc.isEndScreenActive = active;
        svc.ApplyCursorState();
    }

    public static void SetDebugOverlayState(bool open)
    {
        var svc = Instance;
        if (svc == null) return;
        svc.isDebugOverlayOpen = open;
        svc.ApplyCursorState();
    }

    public static void SetFreeCamState(bool active)
    {
        var svc = Instance;
        if (svc == null) return;
        svc.isFreeCamActive = active;
        svc.ApplyCursorState();
    }

    public static void RefreshCursorState()
    {
        var svc = Instance;
        if (svc != null) svc.ApplyCursorState();
    }

    private void ApplyCursorState()
    {
        bool lockNow = ShouldLockCursor;
        CursorLockMode targetLock = lockNow ? CursorLockMode.Locked : CursorLockMode.None;
        bool targetVisible = !lockNow;

        bool changed = Cursor.lockState != targetLock || Cursor.visible != targetVisible;
        Cursor.lockState = targetLock;
        Cursor.visible = targetVisible;

        if (changed)
        {
            OnCursorLockStateChanged?.Invoke(lockNow);
        }
    }
}
