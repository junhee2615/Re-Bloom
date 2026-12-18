using System;
using System.Collections;
using Fusion;
using ReBloom.Solar;
using ReBloom.Water;
using UnityEngine;

/// <summary>
/// Stage3 튜토리얼 진행 관리자. Stage2 의 TutorialMissionManager_2 와 같은 구조다.
///
/// 흐름
///  - Spawned 직후 : None (아무 미션도 안내하지 않는 상태)
///  - initialDelay(기본 3초) 뒤                         : Initial
///  - SolarMissionManager.IsClear                       : PanelComplete
///  - RiverbedFlowController.onMissionComplete          : RiverbedComplete
///  - WaterValveRotate.IsCleared + PlantCoreSeedButton.IsPressed : PlantMachineComplete
///
/// 단계는 순서대로만 넘어간다. 앞 미션보다 뒤 미션을 먼저 끝냈다면, 앞 단계에 도달하는 즉시 이어서 넘어간다.
/// 상태는 [Networked] 로 복제되고 Host 만 바꾼다. 값이 바뀌는 순간 모든 머신의 Update 에서
/// static 이벤트 TutorialChanged 가 1회 발행된다(UIPanel 이 구독).
/// </summary>
public class TutorialMissionManager_3 : NetworkBehaviour
{
    public static event Action<TutorialStep_3> TutorialChanged;

    [Header("첫 튜토리얼 지연")]
    [Tooltip("씬 진입 후 MISSION 1 안내를 띄우기까지 대기(초). 그 전까지는 None 상태.")]
    [SerializeField] private float initialDelay = 3f;

    [Header("미션 (비우면 씬에서 자동으로 찾는다)")]
    [SerializeField] private SolarMissionManager solarMission;
    [SerializeField] private RiverbedFlowController riverbedMission;
    [SerializeField] private WaterValveRotate waterValve;
    [SerializeField] private PlantCoreSeedButton plantSeedButton;

    [Header("시연 모드")]
    [Tooltip("체크하면 Host 가 Stage3 진입 시 바로 시연 모드로 시작한다(에디터 테스트용). Lobby/Stage2 에서 켜 두면 자동으로 이어진다.")]
    [SerializeField] private bool forceDemoMode;

    [Networked]
    public TutorialStep_3 CurrentTutorial { get; set; }

    /// <summary>시연 모드 여부. Host 가 정하고 클라이언트에 복제된다.</summary>
    [Networked]
    public NetworkBool IsDemo { get; set; }

    /// <summary>물길 미션 완료의 영구 상태. Host 만 true 로 바꾸고 Late Join 클라이언트에 복제된다.</summary>
    [Networked]
    public NetworkBool RiverbedDone { get; set; }

    // 디버그 강제 클리어(연출 생략) 전용 플래그. 모든 피어가 동일하게 읽도록 네트워크 동기화한다.
    // 각 미션/전환은 완료 처리 직후 스스로 false로 되돌려, 다음 미션에 영향을 주지 않는다.
    [Networked]
    public NetworkBool DebugSkipSolarPresentation { get; set; }

    [Networked]
    public NetworkBool DebugSkipRiverPresentation { get; set; }

    [Networked]
    public NetworkBool DebugSkipWaterCorePresentation { get; set; }

    [Networked]
    public NetworkBool DebugSkipPlantCorePresentation { get; set; }

    [Networked]
    public NetworkBool DebugSkipEndingPresentation { get; set; }

    public static TutorialMissionManager_3 Instance { get; private set; }

    /// <summary>물길 완료 영구 상태(스폰 전이면 false).</summary>
    public static bool RiverbedStateComplete => Instance != null && Instance.IsReady && Instance.RiverbedDone;

    // 물길 상태 복원: 스폰 시점의 값(Late Join 이면 true), 처음 true 로 본 시각, 복원 완료 여부
    private bool riverInitialDone;
    private bool riverReconciled;
    private float riverSeenTime = -1f;
    private const float RiverRpcGrace = 3f;

    // 전환음용: 마지막으로 본 IsDemo 값
    private bool demoObserved;
    private bool lastIsDemo;

    /// <summary>시연 모드가 켜져 있는지. SolarMissionManager / RiverbedMissionNet 이 판정 조건을 바꿀 때 본다.</summary>
    public static bool DemoActive => Instance != null && Instance.IsReady && Instance.IsDemo;

    private TutorialStep_3 lastTutorial = TutorialStep_3.None;

    // 물길 미션은 네트워크 상태 없이 이벤트로만 끝을 알리므로, 받은 사실을 기억해 둔다.
    private bool riverbedCompleted;

    private void Awake()
    {
        if (solarMission == null) solarMission = FindFirstObjectByType<SolarMissionManager>();
        if (riverbedMission == null) riverbedMission = FindFirstObjectByType<RiverbedFlowController>();
        if (waterValve == null) waterValve = FindFirstObjectByType<WaterValveRotate>();
        if (plantSeedButton == null) plantSeedButton = FindFirstObjectByType<PlantCoreSeedButton>();

        if (riverbedMission != null)
            riverbedMission.onMissionComplete.AddListener(OnRiverbedComplete);
    }

    public override void Spawned()
    {
        Instance = this;
        riverInitialDone = RiverbedDone;

        if (HasStateAuthority)
        {
            CurrentTutorial = TutorialStep_3.None;
            IsDemo = forceDemoMode || DemoMode.Requested;
            if (IsDemo) Debug.Log("[DemoMode] Stage3 시연 모드로 시작");
            StartCoroutine(BeginInitialAfterDelay());
        }
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        if (Instance == this) Instance = null;
    }

    // 씬 진입 직후에는 아무 미션도 안내하지 않다가, initialDelay 뒤 MISSION 1 을 띄운다.
    private IEnumerator BeginInitialAfterDelay()
    {
        yield return new WaitForSeconds(initialDelay);

        if (!IsReady || !HasStateAuthority)
            yield break;

        if (CurrentTutorial == TutorialStep_3.None)
            CurrentTutorial = TutorialStep_3.Initial;
    }

    // Host 만 미션 상태를 보고 다음 단계로 넘긴다.
    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority)
            return;

        if (riverbedCompleted && !RiverbedDone)
            RiverbedDone = true;

        switch (CurrentTutorial)
        {
            case TutorialStep_3.Initial:
                if (IsSpawned(solarMission) && solarMission.IsClear)
                    CurrentTutorial = TutorialStep_3.PanelComplete;
                break;

            case TutorialStep_3.PanelComplete:
                if (riverbedCompleted)
                    CurrentTutorial = TutorialStep_3.RiverbedComplete;
                break;

            case TutorialStep_3.RiverbedComplete:
                if (IsSpawned(waterValve) && waterValve.IsCleared &&
                    IsSpawned(plantSeedButton) && plantSeedButton.IsPressed)
                    CurrentTutorial = TutorialStep_3.PlantMachineComplete;
                break;
        }
    }

    private void Update()
    {
        if (!IsReady)
            return;

        // 비상용: Host 가 Stage3 에서도 F9 로 시연 모드를 켜고 끌 수 있다.
        if (HasStateAuthority && DemoMode.TogglePressed())
        {
            IsDemo = !IsDemo;
            DemoMode.Requested = IsDemo;
            Debug.Log($"[DemoMode] Stage3 에서 시연 모드 {(IsDemo ? "ON" : "OFF")}");
        }

        // 전환 확인음: 값이 바뀌면 Host/Client 모두에서 재생한다(클라이언트까지 전환됐는지 확인용).
        // 씬 진입 시점의 초깃값은 전환이 아니므로 울리지 않는다.
        if (!demoObserved) { demoObserved = true; lastIsDemo = IsDemo; }
        else if (IsDemo != lastIsDemo) { lastIsDemo = IsDemo; DemoMode.PlayToggleSound(); }

        ReconcileRiver();

        if (CurrentTutorial != lastTutorial)
        {
            lastTutorial = CurrentTutorial;

            if (CurrentTutorial != TutorialStep_3.None)
                TutorialChanged?.Invoke(CurrentTutorial);
        }
    }

    private void OnRiverbedComplete()
    {
        riverbedCompleted = true;

        // Host 만 영구 상태를 기록한다(클라이언트는 쓰지 않는다)
        if (IsReady && HasStateAuthority && !RiverbedDone)
            RiverbedDone = true;
    }

    // 영구 상태가 true 인데 이 피어가 아직 클리어를 처리하지 않았다면 이벤트 없이 최종 상태로 맞춘다.
    //  - 스폰 시점부터 true (Late Join): 즉시 복원.
    //  - 도중에 true 로 바뀜: 정상 경로는 RPC → 이벤트 → 컷씬이 처리하므로 grace 동안 기다리고,
    //    그래도 처리되지 않았을 때(RPC 유실)만 복원한다. 진행 중/대기 중인 상승 연출은 건드리지 않는다.
    private void ReconcileRiver()
    {
        if (riverReconciled || !RiverbedDone)
            return;

        if (riverSeenTime < 0f)
            riverSeenTime = Time.time;

        if (!riverInitialDone && Time.time - riverSeenTime < RiverRpcGrace)
            return;

        // Instance 가 아직 없으면 false → 다음 프레임에 다시 시도
        if (RiverbedMissionNet.ApplyRestoredCompletion(riverInitialDone))
            riverReconciled = true;
    }

    // 스폰 전 / 디스폰 후에는 Object 가 없어 네트워크 프로퍼티 접근이 불가하다.
    private bool IsReady => Object != null && Object.IsValid;

    private static bool IsSpawned(NetworkBehaviour behaviour) =>
        behaviour != null && behaviour.Object != null && behaviour.Object.IsValid;

    private void OnDestroy()
    {
        if (riverbedMission != null)
            riverbedMission.onMissionComplete.RemoveListener(OnRiverbedComplete);
    }

    // 도메인 리로드 비활성화 환경 대비: 재생 세션 시작 전 정적 이벤트 리셋
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEvent()
    {
        TutorialChanged = null;
    }
}
