using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// 최종 발표 시연용 모드 요청값.
///
/// - Lobby 에서 Host 가 F9 를 누르면 Requested 가 켜진다(DemoModeLobbyToggle).
///   static 이라 씬이 바뀌어도 유지된다.
/// - Stage2 의 TutorialMissionManager_2 가 Spawned 시점에 Host 의 Requested 값을
///   [Networked] IsDemo 로 옮겨 클라이언트까지 동기화한다.
/// - 실제 판정은 TutorialMissionManager_2.DemoActive 를 본다(이 값은 요청일 뿐).
/// </summary>
public static class DemoMode
{
    /// <summary>Host 쪽 요청값. 클라이언트에서 켜도 Stage2 에서는 무시된다(Host 값만 복제).</summary>
    public static bool Requested;

    /// <summary>시연 모드 토글 키(F9)가 이번 프레임에 눌렸는지.</summary>
    public static bool TogglePressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.F9);
#endif
    }

    private static DemoModeSettings settings;
    private static bool settingsLoaded;

    /// <summary>
    /// 시연 모드 전환 확인음을 이 기기에서 재생한다(2D, 위치 무관).
    /// 소리는 Resources/DemoModeSettings 의 toggleClip.
    /// </summary>
    public static void PlayToggleSound()
    {
        if (!settingsLoaded)
        {
            settingsLoaded = true;
            settings = Resources.Load<DemoModeSettings>("DemoModeSettings");
            if (settings == null)
                Debug.LogWarning("[DemoMode] Resources/DemoModeSettings 가 없어 전환음을 재생하지 못합니다.");
        }

        if (settings == null || settings.toggleClip == null)
            return;

        GameObject go = new GameObject("DemoModeToggleSound");
        Object.DontDestroyOnLoad(go);
        AudioSource src = go.AddComponent<AudioSource>();
        src.spatialBlend = 0f;
        src.playOnAwake = false;
        src.PlayOneShot(settings.toggleClip, settings.toggleVolume);
        Object.Destroy(go, settings.toggleClip.length + 0.1f);
    }

    // 도메인 리로드 비활성화 환경 대비: 재생 세션 시작 시 초기화
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Requested = false;
        settings = null;
        settingsLoaded = false;
    }
}
