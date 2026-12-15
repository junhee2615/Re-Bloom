using UnityEngine;
using Fusion;
using System.Collections;

// 구역 이동 텔레포터 (Building <-> Waterfront <-> Final 등 어디에나 사용)
// 바닥에 깔린 Collider 영역에 두 플레이어 다 들어오면 됨
// delayBeforeTransition(기본 3초) 후에 유리문이 닫히고 화면 페이드아웃, 이동 위치로 이동
// 이동이 끝나면 유리문은 원래 각도로 돌아가 다음에 다시 쓸 수 있다
// - 감지: TrainFloor와 동일하게 Host(StateAuthority)가 매 틱 각 플레이어 몸통 위치를
// 영역 AABB(+수직 허용치)로 검사
// - 페이드인: 씬 로드 시 ScreenFade가 자동으로 FadeIn

public class ZoneTeleporter : NetworkBehaviour
{
    [Header("잠금")]
    // 태양광 미션이 끝나야 전기가 흐른다 — 그 전에는 두 사람이 다 올라서도 작동하지 않는다.
    // 비워 두면 잠금 없이 항상 쓸 수 있다.
    [SerializeField] private ReBloom.Solar.SolarMissionManager requiredMission;
    [Tooltip("수변 복원 미션 클리어 후 텔레포터 안내 컷씬까지 모두 완료돼야 작동한다. " +
             "비워 두면 이 조건은 무시된다.")]
    [SerializeField] private WaterfrontTeleporterCutscene requiredWaterfrontCutscene;
    [Header("감지 영역")]
    [SerializeField] private Collider boardingZone;
    [SerializeField] private float verticalTolerance = 2f; // 수직 판정치
    [Header("이동 위치")]
    [SerializeField] private Transform waterfrontSpawnPoint;
    [Header("타이밍(초)")]
    [SerializeField] private float delayBeforeTransition = 3f; // 딜레이 시간
    [SerializeField] private float fadeDuration = 1f; // 페이드아웃 시간
    [Header("유리문")]
    [SerializeField] private Transform glassDoor; // 유리문
    [SerializeField] private float doorRotateAngle = 100f; // 각도
    [SerializeField] private float doorRotateDuration = 1.5f;
    [Header("사운드")]
    [Tooltip("텔레포트할 때 재생할 AudioSource. 비우면 이 오브젝트의 AudioSource 를 쓴다")]
    [SerializeField] private AudioSource teleportAudio;


    [Header("시연 모드")]
    [Tooltip("시연 모드에서 이 텔레포터로 이동을 마치면 demoEndingDelay 초 뒤 Host/Client 각자 Stage3EndingCutscene 을 재생한다. " +
             "WaterfrontToFinalTeleporter 에만 켜 둔다.")]
    [SerializeField] private bool playEndingInDemo;
    [SerializeField, Min(0f)] private float demoEndingDelay = 3f;

    // 시연 엔딩이 시작됐으면 모든 텔레포터의 탑승 판정을 막는다(컷씬 중 XR Origin 이 움직여 다른 텔레포터가 작동하지 않게).
    private static bool demoEndingStarted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { demoEndingStarted = false; }

    [Networked] private NetworkBool Player1On { get; set; }
    [Networked] private NetworkBool Player2On { get; set; }
    [Networked] private NetworkBool IsActivated { get; set; }
    private ScreenFade screenFade;
    private Quaternion doorInitialLocalRotation; // 유리문의 원래 각도
    private bool doorInitialCaptured;
    private ReBloom.Solar.SolarFacilityClearCutscene facilityCutscene;
    private Stage3TeleporterCutscene teleporterCutscene;
    private Stage3RiverCutscene riverCutscene;
    private WaterfrontTeleporterCutscene waterfrontTeleporterCutscene;
    private bool waterfrontCutsceneCompleted;
    // Host 전용 상태
    private int reportsReceived;
    private bool loadTriggered;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        ResolveBoardingZone();
        CaptureDoorInitialRotation();
        facilityCutscene =
            FindFirstObjectByType<ReBloom.Solar.SolarFacilityClearCutscene>();
        teleporterCutscene =
            FindFirstObjectByType<Stage3TeleporterCutscene>();
        riverCutscene =
            FindFirstObjectByType<Stage3RiverCutscene>();
        waterfrontTeleporterCutscene =
            FindFirstObjectByType<WaterfrontTeleporterCutscene>();

        if (requiredWaterfrontCutscene != null)
            WaterfrontTeleporterCutscene.CutsceneFinished += OnWaterfrontCutsceneFinished;

        if (teleportAudio == null)
            teleportAudio = GetComponent<AudioSource>();
    }

    private void CaptureDoorInitialRotation()
    {
        if (doorInitialCaptured || glassDoor == null)
            return;

        doorInitialLocalRotation = glassDoor.localRotation;
        doorInitialCaptured = true;
    }

    // 유리문을 원래 각도로 되돌린다
    private void ResetDoor()
    {
        if (glassDoor != null && doorInitialCaptured)
            glassDoor.localRotation = doorInitialLocalRotation;
    }

    private void OnDestroy()
    {
        if (requiredWaterfrontCutscene != null)
            WaterfrontTeleporterCutscene.CutsceneFinished -= OnWaterfrontCutsceneFinished;
    }

    private void OnWaterfrontCutsceneFinished()
    {
        waterfrontCutsceneCompleted = true;
    }

    private void ResolveBoardingZone()
    {
        if (boardingZone != null)
            return;

        foreach (Collider c in GetComponents<Collider>())
        {
            if (c.isTrigger)
            {
                boardingZone = c;
                return;
            }
        }
        boardingZone = GetComponent<Collider>();
    }

    /// <summary>지금 이 텔레포터를 쓸 수 있는가. 잠금 대상 미션/컷씬이 없거나 끝났으면 true.</summary>
    public bool IsUnlocked =>
        (requiredMission == null || requiredMission.IsClear) &&
        (requiredWaterfrontCutscene == null || waterfrontCutsceneCompleted);

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority)
            return;

        if (demoEndingStarted)
        {
            Player1On = false;
            Player2On = false;
            return;
        }

        if ((facilityCutscene != null && facilityCutscene.IsPlaying) ||
            (teleporterCutscene != null && teleporterCutscene.IsPlaying) ||
            (riverCutscene != null && riverCutscene.IsPlaying) ||
            (waterfrontTeleporterCutscene != null && waterfrontTeleporterCutscene.IsPlaying))
        {
            Player1On = false;
            Player2On = false;
            return;
        }

        // 잠겨 있으면 탑승 판정 자체를 하지 않는다. 해제 뒤 이미 올라서 있던 사람도
        // 다음 틱에 정상적으로 잡히므로 따로 처리할 게 없다.
        if (!IsUnlocked)
        {
            Player1On = false;
            Player2On = false;
            return;
        }

        UpdateBoardingState();

        if (Player1On && Player2On && !IsActivated)
        {
            IsActivated = true;
            StartCoroutine(BeginTeleportAfterDelay());
        }
    }

    private void UpdateBoardingState()
    {
        bool p1 = false;
        bool p2 = false;

        NetworkPlayer[] players =
            FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None);

        foreach (NetworkPlayer player in players)
        {
            if (player.Object == null)
                continue;

            Transform body = player.PlayerTransform != null
                ? player.PlayerTransform
                : player.transform;

            if (!IsInsideZone(body.position))
                continue;

            int id = player.Object.InputAuthority.PlayerId;

            if (id == 1)
                p1 = true;
            else if (id == 2)
                p2 = true;
        }

        Player1On = p1;
        Player2On = p2;
    }

    private bool IsInsideZone(Vector3 p)
    {
        if (boardingZone == null)
            return false;

        Bounds b = boardingZone.bounds;

        if (p.x < b.min.x || p.x > b.max.x)
            return false;

        if (p.z < b.min.z || p.z > b.max.z)
            return false;

        if (Mathf.Abs(p.y - b.center.y) > verticalTolerance)
            return false;

        return true;
    }

    private IEnumerator BeginTeleportAfterDelay()
    {
        yield return new WaitForSeconds(delayBeforeTransition);

        RPC_BeginTeleport();
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_BeginTeleport()
    {
        StartCoroutine(TeleportRoutine());
    }

    private IEnumerator TeleportRoutine()
    {
        if (screenFade == null)
            screenFade = FindFirstObjectByType<ScreenFade>();

        // 1. 유리문 닫기
        yield return StartCoroutine(RotateDoor());

        // 2. 텔레포트 사운드 + 페이드아웃
        if (teleportAudio != null)
            teleportAudio.Play();

        if (screenFade != null)
        {
            yield return StartCoroutine(
                screenFade.FadeOut(fadeDuration)
            );
        }

        // 3. 두 플레이어 이동
        if (HasStateAuthority)
        {
            TeleportPlayers();
        }

        // 화면이 가려진 동안 유리문을 원래 각도로 되돌린다 (다음 이동 때 같은 각도에서 다시 닫히도록)
        ResetDoor();

        // 4. 모든 피어에서 페이드인
        if (screenFade != null)
        {
            yield return StartCoroutine(
                screenFade.FadeIn(fadeDuration)
            );
        }

        // 시연 모드: Final 로 이동을 마친 뒤 엔딩 컷씬. 이 루틴은 RPC 로 모든 피어에서 돈다.
        if (playEndingInDemo && !demoEndingStarted && TutorialMissionManager_3.DemoActive)
        {
            demoEndingStarted = true;
            StartCoroutine(PlayEndingAfterDelay());
        }

        // 5. 다음 이동을 다시 사용할 수 있도록 초기화
        if (HasStateAuthority)
        {
            IsActivated = false;
        }
    }

    // 각 피어가 자기 화면에서 엔딩을 재생한다(Stage3EndingCutscene 은 로컬 재생 구조).
    private IEnumerator PlayEndingAfterDelay()
    {
        if (demoEndingDelay > 0f)
            yield return new WaitForSeconds(demoEndingDelay);

        Stage3EndingCutscene ending = FindFirstObjectByType<Stage3EndingCutscene>();
        if (ending == null)
        {
            Debug.LogWarning("[DemoMode] Stage3EndingCutscene 을 찾지 못해 엔딩을 재생하지 못했습니다.", this);
            yield break;
        }

        Debug.Log("[DemoMode] Final 도착 → 엔딩 컷씬 재생", this);
        ending.Play();
    }


    private void TeleportPlayers()
    {
        if (waterfrontSpawnPoint == null) { return; }
        RPC_TeleportPlayers(waterfrontSpawnPoint.position, waterfrontSpawnPoint.rotation);
    }

    private IEnumerator RotateDoor()
    {
        if (glassDoor == null)
            yield break;

        // 항상 원래 각도에서 시작한다 (여러 번 써도 각도가 누적되지 않게)
        CaptureDoorInitialRotation();
        Quaternion startRotation = doorInitialLocalRotation;
        Quaternion targetRotation = startRotation * Quaternion.Euler(0f, doorRotateAngle, 0f);

        float elapsed = 0f;

        while (elapsed < doorRotateDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / doorRotateDuration);
            // 부드럽게 회전
            t = Mathf.SmoothStep(0f, 1f, t);

            glassDoor.localRotation = Quaternion.Slerp(startRotation, targetRotation, t);

            yield return null;
        }
        glassDoor.localRotation = targetRotation;
    }

#if UNITY_EDITOR
    /// <summary>Editor: forces zone teleport regardless of player zone position.</summary>
    public void EditorForceTeleport()
    {
        if (!Application.isPlaying || Object == null || !Object.IsValid || !HasStateAuthority || !Runner.IsRunning) return;
        if (IsActivated) return;
        if (requiredWaterfrontCutscene != null && !waterfrontCutsceneCompleted)
            waterfrontCutsceneCompleted = true;
        IsActivated = true;
        RPC_BeginTeleport();
    }
#endif

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_TeleportPlayers(Vector3 position, Quaternion rotation)
    {
        NetworkPlayer local = NetworkPlayer.LocalInstance;
        if (local == null || local.HardwareRig == null) return;
        
        local.HardwareRig.transform.SetPositionAndRotation(position, rotation);
    }
}
