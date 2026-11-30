using UnityEngine;

/// <summary>
/// CombatSystem: Zero-GC Pause-Safe Hit-Stop & Vital-View Time-Dilation Manager.
/// - Replaces per-hit StartCoroutine + new WaitForSecondsRealtime allocations with a pure unscaled timer in Update().
/// - Safely skips restoring Time.timeScale if Pause Menu, VN Dialogue, or End Screen owns timeScale.
/// - Supports Domain Reload disabled via SubsystemRegistration reset.
/// </summary>
public class HitStopManager : MonoBehaviour
{
    private static HitStopManager instance;
    private static bool isApplicationQuitting;

    private bool isHitStopActive;
    private float hitStopRemainingUnscaled;
    private float activeHitStopScale = 1.0f;

    public static bool IsActive => instance != null && instance.isHitStopActive;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        isApplicationQuitting = false;
    }

    public static HitStopManager Instance
    {
        get
        {
            if (isApplicationQuitting) return null;
            if (instance == null)
            {
                instance = FindAnyObjectByType<HitStopManager>();
                if (instance == null && Application.isPlaying)
                {
                    GameObject go = new GameObject("[HitStopManager]");
                    instance = go.AddComponent<HitStopManager>();
                }
            }
            return instance;
        }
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
            RestoreTimeScaleIfSafe();
            instance = null;
        }
    }

    private void Update()
    {
        if (!isHitStopActive) return;

        // If an overlay (Pause/VN) paused the game externally, yield immediately without restoring timeScale to 1
        if (IsExternallyPaused())
        {
            isHitStopActive = false;
            hitStopRemainingUnscaled = 0f;
            return;
        }

        hitStopRemainingUnscaled -= Time.unscaledDeltaTime;
        if (hitStopRemainingUnscaled <= 0f)
        {
            isHitStopActive = false;
            hitStopRemainingUnscaled = 0f;
            RestoreTimeScaleIfSafe();
        }
    }

    public static void Trigger(float duration, float timeScale = 0.08f)
    {
        if (duration <= 0.001f || !Application.isPlaying) return;
        var mgr = Instance;
        if (mgr != null) mgr.PlayHitStop(duration, timeScale);
    }

    /// <summary>
    /// Backward-compatible instance alias used by MagicProjectile and legacy callers.
    /// </summary>
    public void TriggerHitStop(float duration, float timeScale = 0.08f)
    {
        PlayHitStop(duration, timeScale);
    }

    public void PlayHitStop(float duration, float timeScale = 0.08f)
    {
        if (IsExternallyPaused()) return;
        if (!isHitStopActive && Time.timeScale <= 0.01f) return;

        float clampedScale = Mathf.Clamp(timeScale, 0.02f, 1.0f);
        if (isHitStopActive)
        {
            // Keep the stronger slow-mo and longer remaining duration (zero GC, zero coroutine restart)
            activeHitStopScale = Mathf.Min(activeHitStopScale, clampedScale);
            hitStopRemainingUnscaled = Mathf.Max(hitStopRemainingUnscaled, duration);
        }
        else
        {
            activeHitStopScale = clampedScale;
            hitStopRemainingUnscaled = duration;
            isHitStopActive = true;
        }

        Time.timeScale = activeHitStopScale;
    }

    private static bool IsExternallyPaused()
    {
        if (CursorFocusService.IsPauseOpen || CursorFocusService.IsVNActive || CursorFocusService.IsEndScreenActive)
            return true;
        if (BattleHUD.Instance != null && BattleHUD.Instance.IsSettingsOpen)
            return true;
        if (VNManager.Instance != null && VNManager.Instance.IsPlayingVN)
            return true;
        return false;
    }

    private void RestoreTimeScaleIfSafe()
    {
        if (!IsExternallyPaused())
        {
            Time.timeScale = 1.0f;
        }
    }
}
