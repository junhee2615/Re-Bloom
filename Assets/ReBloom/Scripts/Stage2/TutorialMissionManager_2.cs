using Fusion;
using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// Stage2 튜토리얼 진행 관리자. Stage1의 TutorialMissionManager와 같은 구조이며
/// 단계 enum만 TutorialStep_2를 쓴다.
///
/// 흐름
///  - Spawned 직후 : None (아무 미션도 안내하지 않는 상태)
///  - initialDelay(기본 5초) 뒤 : Initial            → MISSION 1 수로 정화
///  - WaterMissionManager.MissionCleared      → WaterComplete  → MISSION 2 수생식물
///  - PlantClearSequence.MissionCleared       → PlantComplete  → MISSION 3 뿌리 찾기
///  - RootMissionManager.RootsFound           → StumpComplete  → MISSION 4 뿌리 활성화
///  - RootMissionManager.AllRootsActivated    → AllComplete    → 스테이지 종료
///
/// 상태는 [Networked]로 복제되고, 값이 바뀌는 순간 모든 머신의 Update에서
/// static 이벤트 TutorialChanged가 1회 발행된다(UIPanel / MissionOutlineHighlighter_2가 구독).
/// </summary>
public class TutorialMissionManager_2 : NetworkBehaviour
{
    public static event Action<TutorialStep_2> TutorialChanged;

    [Header("첫 튜토리얼 지연")]
    [Tooltip("씬 진입 후 MISSION 1 안내를 띄우기까지 대기(초). 그 전까지는 None 상태.")]
    [SerializeField] private float initialDelay = 5f;

    [Header("시연 모드")]
    [Tooltip("체크하면 Host 가 Stage2 진입 시 바로 시연 모드로 시작한다(에디터 테스트용). Lobby 에서 F9 로 켜도 같다.")]
    [SerializeField] private bool forceDemoMode;

    [Networked]
    public TutorialStep_2 CurrentTutorial { get; set; }

    /// <summary>시연 모드 여부. Host 가 정하고 클라이언트에 복제된다.</summary>
    [Networked]
    public NetworkBool IsDemo { get; set; }

    // 디버그 강제 클리어(연출 생략) 전용 플래그. 모든 피어가 동일하게 읽도록 네트워크 동기화한다.
    // 각 미션은 완료 처리 직후 스스로 false로 되돌려, 다음 미션에 영향을 주지 않는다.
    [Networked]
    public NetworkBool DebugSkipWaterPresentation { get; set; }

    [Networked]
    public NetworkBool DebugSkipPlantPresentation { get; set; }

    [Networked]
    public NetworkBool DebugSkipRootDiscoveryPresentation { get; set; }

    [Networked]
    public NetworkBool DebugSkipRootActivationPresentation { get; set; }

    public static TutorialMissionManager_2 Instance { get; private set; }

    // 전환음용: 마지막으로 본 IsDemo 값
    private bool demoObserved;
    private bool lastIsDemo;

    /// <summary>
    /// 시연 모드가 켜져 있는지. WaterMissionManager / PlantClearSequence 가 판정 조건을 바꿀 때 본다.
    /// 모든 머신에서 같은 값이다.
    /// </summary>
    public static bool DemoActive => Instance != null && Instance.IsReady && Instance.IsDemo;

    private TutorialStep_2 lastTutorial = TutorialStep_2.None;

    private void Awake()
    {
        WaterMissionManager.MissionCleared += ShowWaterComplete;
        PlantClearSequence.MissionCleared += ShowPlantComplete;
        RootMissionManager.RootsFound += ShowStumpComplete;
        RootMissionManager.AllRootsActivated += ShowAllComplete;
    }

    public override void Spawned()
    {
        Instance = this;

        if (HasStateAuthority)
        {
            CurrentTutorial = TutorialStep_2.None;
            IsDemo = forceDemoMode || DemoMode.Requested;
            DemoMode.Requested = IsDemo;   // Stage3 까지 이어지도록
            if (IsDemo) Debug.Log("[DemoMode] Stage2 시연 모드로 시작");
            StartCoroutine(BeginInitialAfterDelay());
        }
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        if (Instance == this) Instance = null;
    }

    // 씬 진입 직후에는 아무 미션도 안내하지 않다가, initialDelay 뒤 MISSION 1을 띄운다.
    private IEnumerator BeginInitialAfterDelay()
    {
        yield return new WaitForSeconds(initialDelay);

        if (!IsReady || !HasStateAuthority)
            yield break;

        // 시연 모드는 MISSION 1 을 하지 않는다. 컷씬이 끝나면 바로 WaterComplete 로 간다.
        if (IsDemo)
            yield break;

        // 대기 중 이미 미션이 진행됐다면 덮어쓰지 않는다.
        if (CurrentTutorial != TutorialStep_2.None)
            yield break;

        CurrentTutorial = TutorialStep_2.Initial;
    }

    private void Update()
    {
        if (!IsReady)
            return;

        // 비상용: Host 가 Stage2 에서도 F9 로 시연 모드를 켜고 끌 수 있다.
        if (HasStateAuthority && DemoMode.TogglePressed())
        {
            IsDemo = !IsDemo;
            DemoMode.Requested = IsDemo;   // Stage3 까지 이어지도록
            Debug.Log($"[DemoMode] Stage2 에서 시연 모드 {(IsDemo ? "ON" : "OFF")}");
        }

        // 전환 확인음: 값이 바뀌면 Host/Client 모두에서 재생한다(클라이언트까지 전환됐는지 확인용).
        // 씬 진입 시점의 초깃값은 전환이 아니므로 울리지 않는다.
        if (!demoObserved) { demoObserved = true; lastIsDemo = IsDemo; }
        else if (IsDemo != lastIsDemo) { lastIsDemo = IsDemo; DemoMode.PlayToggleSound(); }

        if (CurrentTutorial != lastTutorial)
        {
            lastTutorial = CurrentTutorial;

            if (CurrentTutorial != TutorialStep_2.None)
            {
                TutorialChanged?.Invoke(CurrentTutorial);
            }
        }
    }

    // MISSION 1(수로 정화) 완료 → MISSION 2 안내
    public void ShowWaterComplete()
    {
        SetStep(TutorialStep_2.WaterComplete);
    }

    // MISSION 2(수생식물 되살리기) 완료 → MISSION 3 안내
    // MISSION 2(수생식물 되살리기) 완료 → MISSION 3 안내
    // 시연 모드: MISSION 3(뿌리 찾기)를 건너뛴다. PlantComplete 를 띄우지 않고,
    // 하늘 컷씬이 끝나면 세 뿌리를 모두 찾은 것으로 처리 → RootsFound → StumpComplete.
    public void ShowPlantComplete()
    {
        if (DemoActive)
        {
            if (IsReady && HasStateAuthority)
                StartCoroutine(DemoSkipRootFind());
            return;
        }

        SetStep(TutorialStep_2.PlantComplete);
    }

    // Host 만 실행. RootMissionManager 가 발견 알림을 RPC 로 모든 머신에 퍼뜨린다.
    private IEnumerator DemoSkipRootFind()
    {
        yield return null;

        Stage2SkyCutscene sky = FindFirstObjectByType<Stage2SkyCutscene>();
        while (sky != null && sky.IsPlaying)
            yield return null;

        RootMissionManager roots = FindFirstObjectByType<RootMissionManager>();
        if (roots != null)
            roots.DemoSkipFind();
        else
            Debug.LogWarning("[DemoMode] RootMissionManager 를 찾지 못해 뿌리 찾기를 건너뛸 수 없습니다.");
    }

    // MISSION 3(살아있는 뿌리 찾기) 완료 → MISSION 4 안내
    public void ShowStumpComplete()
    {
        SetStep(TutorialStep_2.StumpComplete);
    }

    // MISSION 4(뿌리 활성화) 완료 → 스테이지 종료
    public void ShowAllComplete()
    {
        SetStep(TutorialStep_2.AllComplete);
    }

    // 상태 변경은 권한자만. 클라이언트에서 호출되면 조용히 무시되고 복제된 값을 따른다.
    private void SetStep(TutorialStep_2 step)
    {
        if (!IsReady || !HasStateAuthority)
            return;

        CurrentTutorial = step;
    }

    // 스폰 전 / 디스폰 후에는 Object가 없어 네트워크 프로퍼티 접근이 불가하다.
    private bool IsReady => Object != null && Object.IsValid;

    private void OnDestroy()
    {
        WaterMissionManager.MissionCleared -= ShowWaterComplete;
        PlantClearSequence.MissionCleared -= ShowPlantComplete;
        RootMissionManager.RootsFound -= ShowStumpComplete;
        RootMissionManager.AllRootsActivated -= ShowAllComplete;
    }

    // 도메인 리로드 비활성화 환경 대비: 재생 세션 시작 전 정적 이벤트 리셋
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEvent()
    {
        TutorialChanged = null;
    }
}
