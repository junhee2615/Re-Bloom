using UnityEngine;

namespace ReBloom.Water
{
    // 맞췄다 라는 것만 서로에게 보고하고 연출은 로컬에서 알아서. 3회 맞추면 클리어

    [AddComponentMenu("ReBloom/Riverbed Mission Net")]
    [DefaultExecutionOrder(-50)]
    public class RiverbedMissionNet : MonoBehaviour
    {
        public static RiverbedMissionNet Instance { get; private set; }

        [Header("연결")]
        public RiverbedFlowController controller;
        public RisingWater risingWater;

        [Header("시작 조건")]
        [Tooltip("두 사람이 각각 서야 하는 발판. 보통 스툴 두 개")]
        public Transform[] standPoints;

        [Tooltip("발판 중심에서 이 거리(m) 안에 있으면 올라선 것으로 본다")]
        public float standRadius = 1.6f;

        [Tooltip("둘 다 선 뒤 첫 물결까지의 뜸 (초)")]
        public float firstWaveDelay = 2.5f;

        [Header("디버그")]
        public bool logToConsole = true;

        [Tooltip("세션 없이 에디터에서 혼자 돌릴 때 사용. 컨트롤러가 단독 모드로 동작한다")]
        public bool soloFallback = true;

        int waveIndex;
        bool waveOpen;
        bool waveIsReal;
        bool mentalHit, earHit;
        float nextWaveTime;
        float waveCloseTime;
        int successCount;
        bool missionStarted, missionComplete;

        bool localStarted;
        bool warnedNoNetwork;

        void Awake()
        {
            Instance = this;
            if (controller == null) controller = GetComponent<RiverbedFlowController>();
            if (risingWater == null) risingWater = GetComponent<RisingWater>();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        bool HasSession { get { return NetworkPlayer.LocalInstance != null; } }

        bool IsHost
        {
            get { return NetworkPlayer.LocalInstance != null && NetworkPlayer.LocalInstance.HasNetworkStateAuthority; }
        }

        void Start()
        {
            if (controller != null) controller.networkDriven = true;
        }

        void Update()
        {
            if (controller == null) return;

            if (!HasSession)
            {
                // 세션 밖(에디터 단독) — 컨트롤러가 예전처럼 혼자 돌게 둔다
                if (soloFallback && controller.networkDriven)
                {
                    controller.networkDriven = false;
                    if (logToConsole && !warnedNoNetwork)
                    {
                        warnedNoNetwork = true;
                        Debug.Log("[RiverbedNet] 세션 없음 - 컨트롤러 단독 모드로 전환", this);
                    }
                }
                return;
            }

            if (!controller.networkDriven) controller.networkDriven = true;

            if (IsHost) HostUpdate();
        }

        // ---------------------------------------------------------------
        void HostUpdate()
        {
            if (missionComplete) return;

            if (!missionStarted)
            {
                if (!BothPlayersStanding()) return;

                missionStarted = true;
                nextWaveTime = Time.time + firstWaveDelay;
                Broadcast_Start();
                if (logToConsole) Debug.Log("[RiverbedNet] 두 사람이 발판에 섰다 - 미션 시작", this);
                return;
            }

            // 한 명이라도 내려가면 물결을 멈춘다 (진행도는 유지)
            if (!BothPlayersStanding())
            {
                waveOpen = false;
                nextWaveTime = Time.time + firstWaveDelay;
                return;
            }

            if (!waveOpen && Time.time >= nextWaveTime)
                HostSpawnWave();

            if (waveOpen && Time.time > waveCloseTime)
            {
                waveOpen = false;
                nextWaveTime = Time.time + CurrentInterval;
                if (logToConsole && waveIsReal && !(mentalHit && earHit))
                    Debug.Log("[RiverbedNet] wave #" + waveIndex + " 실패 (mental=" + mentalHit + " ear=" + earHit + ")", this);
            }
        }

        float CurrentInterval
        {
            get
            {
                RiverbedFlowController.RoundSetup r = controller != null ? controller.CurrentRound : null;
                return r != null ? r.interval : 4f;
            }
        }

        void HostSpawnWave()
        {
            RiverbedFlowController.RoundSetup r = controller.CurrentRound;
            if (r == null) return;

            waveIndex++;
            waveIsReal = controller.DecideWaveIsReal(waveIndex, r.fakeChance);
            mentalHit = false;
            earHit = false;
            waveOpen = true;

            // 예고 구간 + 여유(ear 의 평탄 구간과 통신 지연)만큼 열어둔다
            waveCloseTime = Time.time + r.approachDuration + 1.2f;

            Broadcast_Wave(waveIndex, waveIsReal, r.approachDuration);
            ResearchRiverbedTracker.WaveStart(waveIndex, waveIsReal, r.approachDuration);   // 연구 로그
            if (logToConsole)
                Debug.Log("[RiverbedNet] wave #" + waveIndex + " (" + (waveIsReal ? "REAL" : "FAKE") + ") 송출", this);
        }

        bool BothPlayersStanding()
        {
            if (standPoints == null || standPoints.Length == 0) return true;

            NetworkPlayer mental, ear;
            if (!NetworkPlayer.TryGetByRole(Role.mental, out mental)) return false;
            if (!NetworkPlayer.TryGetByRole(Role.ear, out ear)) return false;

            return IsNearAnyStand(mental) && IsNearAnyStand(ear);
        }

        bool IsNearAnyStand(NetworkPlayer p)
        {
            if (p == null) return false;
            Transform t = p.PlayerTransform;
            if (t == null) return false;

            for (int i = 0; i < standPoints.Length; i++)
            {
                if (standPoints[i] == null) continue;
                Vector3 a = t.position;
                Vector3 b = standPoints[i].position;
                float dy = Mathf.Abs(a.y - b.y);
                a.y = 0f; b.y = 0f;
                if (dy < 3f && Vector3.Distance(a, b) <= standRadius) return true;
            }
            return false;
        }

        // 호스트가 클라이언트의 "맞췄다" 보고를 받는 곳 (NetworkPlayer RPC 가 호출)
        public static void HostReceiveHit(int index, Role role)
        {
            if (Instance != null) Instance.HostReceiveHitInternal(index, role);
        }

        void HostReceiveHitInternal(int index, Role role)
        {
            if (!IsHost || !waveOpen || index != waveIndex) return;

            if (role == Role.mental) mentalHit = true;
            else if (role == Role.ear) earHit = true;

            if (logToConsole)
                Debug.Log("[RiverbedNet] wave #" + index + " 보고 " + role + " (mental=" + mentalHit + " ear=" + earHit + ")", this);

            if (!waveIsReal)
            {
                // 페이크를 누른 순간 이번 물결은 끝
                waveOpen = false;
                nextWaveTime = Time.time + CurrentInterval;
                return;
            }

            if (!(mentalHit && earHit)) return;

            // 둘 다 맞췄다
            waveOpen = false;
            successCount++;
            ResearchRiverbedTracker.WaveSuccess(index);   // 연구 로그

            RiverbedFlowController.RoundSetup r = controller.CurrentRound;
            float baseline = r != null ? r.wetBaselineOnSuccess : 0.2f;
            Broadcast_Success(successCount, baseline);

            // 시연 모드: 물결 하나만 맞춰도 클리어.
            int required = TutorialMissionManager_3.DemoActive ? 1 : controller.rounds.Count;
            if (successCount >= required)
            {
                missionComplete = true;
                Broadcast_Complete();
                if (logToConsole) Debug.Log("[RiverbedNet] 3회 성공 - 물길이 이어졌다", this);
            }
            else
            {
                nextWaveTime = Time.time + CurrentInterval;
            }
        }

        // 각 피어에서 실행되는 로컬 연출 (NetworkPlayer RPC 가 호출)
        public static void LocalStart()
        {
            if (Instance != null) Instance.LocalStartInternal();
        }

        void LocalStartInternal()
        {
            if (localStarted) return;
            localStarted = true;
            if (controller != null) controller.BeginNetworkMission();
        }

        public static void LocalPlayWave(int index, bool isReal, float approachDuration)
        {
            if (Instance != null && Instance.controller != null)
                Instance.controller.PlayNetworkWave(index, isReal, approachDuration);
        }

        public static void LocalApplySuccess(int count, float baseline)
        {
            if (Instance != null && Instance.controller != null)
                Instance.controller.ApplyNetworkSuccess(count, baseline);
        }

        public static void LocalComplete()
        {
            if (Instance == null) return;
            if (Instance.controller != null) Instance.controller.ApplyNetworkComplete();
        }

        // ---------------- 완료 상태 복원 (Late Join / 엔딩 직전 복구) ----------------

        /// <summary>클리어가 이 피어에서 이미 처리됐는가(이벤트 경로 또는 복원).</summary>
        public static bool IsCompletionHandled
        {
            get { return Instance != null && Instance.controller != null && Instance.controller.CompletionHandled; }
        }

        /// <summary>
        /// 이미 클리어된 상태를 이벤트·컷씬 없이 즉시 복원한다. 이미 처리됐으면 아무것도 하지 않고 true.
        /// Instance 가 아직 없으면 false (호출 측이 다시 시도한다).
        /// </summary>
        public static bool ApplyRestoredCompletion(bool lateSnapshot)
        {
            RiverbedMissionNet n = Instance;
            if (n == null || n.controller == null || n.risingWater == null) return false;

            // 정상 경로(이벤트 → 패널 지연 → 컷씬 → 상승)가 이미 시작됐으면 그대로 둔다
            if (n.controller.CompletionHandled && !lateSnapshot) return true;

            n.missionComplete = true;
            n.missionStarted = true;
            n.localStarted = true;
            n.controller.RestoreCompletedState();

            // 실제로 상승 중이면 건드리지 않는다
            if (n.risingWater.IsPlaying) return true;
            if (!n.risingWater.ApplyFinalState()) return false;   // 다음에 다시 시도

            Stage3RiverCutscene cut = FindFirstObjectByType<Stage3RiverCutscene>();
            if (cut != null) cut.ConsumeForCompletedState();

            if (n.logToConsole) Debug.Log("[RiverbedNet] 완료 상태 복원 (이벤트/컷씬 없음)", n);
            return true;
        }

        /// <summary>
        /// 엔딩 director.Play 직전: 완료된 강이 최종 상태가 아니면 상태만 맞춘다(이벤트 없음).
        /// 물 상승이 진행/대기 중이면 건드리지 않는다.
        /// </summary>
        public static void RepairCompletedRiverForEnding()
        {
            if (Instance == null || Instance.risingWater == null || Instance.controller == null) return;
            if (Instance.risingWater.IsPlaying) return;

            bool completed = Instance.controller.CompletionHandled
                             || TutorialMissionManager_3.RiverbedStateComplete;
            if (!completed) return;

            // 실제로 재생 중인 컷씬은 중단하지 않는다. XR 대기 같은 미시작 요청은 무시하고 정리한다.
            Stage3RiverCutscene cut = FindFirstObjectByType<Stage3RiverCutscene>();
            if (cut != null && cut.IsPlaying) return;

            ApplyRestoredCompletion(true);
        }

        // 로컬 플레이어가 자기 기준으로 "맞췄다"고 판단했을 때 컨트롤러가 부른다
        public static void ReportLocalHit(int index)
        {
            NetworkPlayer local = NetworkPlayer.LocalInstance;
            if (local == null) return;
            local.RequestRiverbedHit(index, (int)local.AssignedRole);
        }

        // 연구 로그: 로컬 플레이어의 물결 입력 하나를 호스트에 알린다. result = ResearchRiverbedTracker.ResultHit/Wrong/Empty
        public static void ReportLocalInput(int index, Role role, float sinceWaveStart, float errorSeconds, int result)
        {
            NetworkPlayer local = NetworkPlayer.LocalInstance;
            if (local == null) return;
            local.RequestRiverbedInput(index, (int)role, sinceWaveStart, errorSeconds, result);
        }

        // 연구 로그: 호스트가 입력 보고를 받는 곳 (NetworkPlayer RPC 가 호출)
        public static void HostReceiveInput(int index, Role role, float sinceWaveStart, float errorSeconds, int result)
        {
            if (Instance == null || !Instance.IsHost) return;
            ResearchRiverbedTracker.Input(index, role, sinceWaveStart, errorSeconds, result);
        }

        void Broadcast_Start()
        {
            NetworkPlayer local = NetworkPlayer.LocalInstance;
            if (local != null) local.Rpc_RiverbedStart();
        }

        void Broadcast_Wave(int index, bool isReal, float approachDuration)
        {
            NetworkPlayer local = NetworkPlayer.LocalInstance;
            if (local != null) local.Rpc_RiverbedWave(index, isReal ? 1 : 0, approachDuration);
        }

        void Broadcast_Success(int count, float baseline)
        {
            NetworkPlayer local = NetworkPlayer.LocalInstance;
            if (local != null) local.Rpc_RiverbedSuccess(count, baseline);
        }

        void Broadcast_Complete()
        {
            NetworkPlayer local = NetworkPlayer.LocalInstance;
            if (local != null) local.Rpc_RiverbedComplete();
        }

#if UNITY_EDITOR
        /// <summary>
        /// 개발자용: RiverbedFlow 미션을 클리어 처리하고 WaterfrontToFinalTeleporter 를 바로 연다.
        /// 호스트에서 누르면 Rpc_RiverbedComplete 로 모든 피어에 클리어가 전달된다.
        /// 텔레포터는 수변/텔레포터 컷씬을 기다리지 않고 즉시 해제된다.
        /// </summary>
        [ContextMenu("Debug Clear + Activate Teleporter")]
        public void DebugClearAndActivateTeleporter()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[RiverbedNet] Play 모드에서만 실행할 수 있습니다.", this);
                return;
            }

            if (controller == null)
            {
                Debug.LogError("[RiverbedNet] RiverbedFlowController 참조가 없습니다.", this);
                return;
            }

            if (!missionComplete)
            {
                missionComplete = true;
                localStarted = true;

                if (HasSession && IsHost)
                {
                    // 실제 클리어와 같은 경로: 모든 피어에서 ApplyNetworkComplete 실행
                    Broadcast_Complete();
                }
                else
                {
                    if (HasSession)
                        Debug.LogWarning(
                            "[RiverbedNet] 클라이언트에서 실행했습니다. 클리어는 이 화면에만 적용되고, " +
                            "텔레포터 탑승은 호스트가 판정하므로 호스트에서 눌러야 실제로 열립니다.", this);
                    controller.ApplyNetworkComplete();
                }
            }
            else if (logToConsole)
            {
                Debug.Log("[RiverbedNet] 미션은 이미 완료 상태 - 텔레포터만 활성화합니다.", this);
            }

            WaterfrontTeleporterCutscene teleporterCutscene =
                FindFirstObjectByType<WaterfrontTeleporterCutscene>();
            if (teleporterCutscene == null)
            {
                Debug.LogError("[RiverbedNet] WaterfrontTeleporterCutscene 을 찾지 못해 텔레포터를 열 수 없습니다.", this);
                return;
            }

            teleporterCutscene.DebugForceActivate();
            Debug.Log("[RiverbedNet] <b>Debug: RiverbedFlow 클리어 + WaterfrontToFinalTeleporter 활성화</b>", this);
        }
#endif

#if UNITY_EDITOR
        [ContextMenu("Debug Clear Mission 2")]
        void DebugClearMission()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning(
                    "[RiverbedNet] Play 모드에서만 실행할 수 있습니다.", this);
                return;
            }

            if (missionComplete)
            {
                Debug.LogWarning(
                    "[RiverbedNet] 이미 미션이 완료된 상태입니다.", this);
                return;
            }

            if (controller == null)
            {
                Debug.LogError(
                    "[RiverbedNet] RiverbedFlowController 참조가 없습니다.", this);
                return;
            }

            Debug.Log(
                "[RiverbedNet] <b>Debug Clear Mission 2 — 개발자용 강제 완료</b>\n" +
                "  실행 경로: ApplyNetworkComplete → onMissionComplete → " +
                "Stage3RiverCutscene → WaterfrontTeleporterCutscene\n" +
                "  이 로그는 테스트용 강제 완료입니다. " +
                "실제 미션 성공 조건을 충족하지 않았습니다.", this);

            missionComplete = true;
            localStarted = true;

            if (HasSession && IsHost)
            {
                // 호스트는 실제 클리어와 같은 경로로 모든 피어에 전파한다(영구 상태 포함)
                Broadcast_Complete();
            }
            else
            {
                if (HasSession)
                    Debug.LogWarning("[RiverbedNet] 클라이언트에서 실행했습니다. 이 화면에만 적용됩니다. 호스트에서 실행하세요.", this);
                controller.ApplyNetworkComplete();
            }
        }
#endif

        // ---------------------------------------------------------------
        void OnDrawGizmosSelected()
        {
            if (standPoints == null) return;
            Gizmos.color = new Color(0.4f, 1f, 0.6f, 0.8f);
            for (int i = 0; i < standPoints.Length; i++)
                if (standPoints[i] != null)
                    Gizmos.DrawWireSphere(standPoints[i].position, standRadius);
        }
    }
}
