using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 수로 장애물 미션 완료 처리.
/// 모든 장애물(돌·나무·흙)이 치워지면 → 지정 오브젝트 활성화 + WaterPurify.StartPurify() 호출.
///
/// - 돌·나무: 콜라이더가 수로 영역(<see cref="waterwayZone"/>)과 더 이상 겹치지 않으면 치워진 것으로 판정한다
/// - 흙(<see cref="SoilLump"/>): 조각을 다 떠내 Despawn 되면 치워진 것으로 본다.
/// </summary>
public class WaterMissionManager : MonoBehaviour
{
    [Header("완료 조건 — 돌·나무")]
    [Tooltip("수로 입구 영역 콜라이더. 장애물의 콜라이더가 이 영역과 더 이상 겹치지 않으면 치워진 것으로 판정.")]
    [SerializeField] private Collider waterwayZone;
    [Tooltip("장애물 그룹의 부모들.")]
    [SerializeField] private List<Transform> obstacleRoots = new List<Transform>();
    
    private readonly List<WaterMissionObstacle> obstacles = new List<WaterMissionObstacle>();

    [Header("완료 조건 — 흙")]
    [Tooltip("흙 덩이 그룹의 부모.")]
    [SerializeField] private Transform soilRoot;

    private readonly List<SoilLump> soilLumps = new List<SoilLump>();

    [Header("완료 연출")]
    [Tooltip("클리어 시 활성화할 오브젝트들.")]
    [SerializeField] private List<GameObject> objectsToActivate = new List<GameObject>();
    [SerializeField] private Transform dirtyToCleanWaterRoot;
    [SerializeField] private Mission1ClearCutscene mission1ClearCutscene;
    /// <summary>수로 정화 미션(MISSION 1) 완료. 모든 머신에서 로컬로 1회 발행된다.</summary>
    public static event System.Action MissionCleared;

    private bool completed;

    // 시연 모드: DemoAutoClear 참고 (MISSION 1 을 건너뛰고 물이 차 있는 상태로 시작)
    
    [Header("물 차오르기")]
    [SerializeField] private Transform cleanWater;
    [SerializeField] private float waterStartY = -0.81f;
    [SerializeField] private float waterEndY = 0.30696f;
    [SerializeField] private float waterRiseDuration = 5f;

    [Header("물 상승 완료 후 활성화")]
    [Tooltip("물이 완전히 차오른 뒤에 활성화할 오브젝트들 (FloatingPlant 등). objectsToActivate와 달리 물 상승 애니메이션이 끝난 직후 활성화된다.")]
    [SerializeField] private List<GameObject> objectsToActivateAfterWaterRise = new List<GameObject>();

    private void Awake()
    {
        foreach (Transform root in obstacleRoots)
        {
            if (root == null) continue;
            obstacles.AddRange(root.GetComponentsInChildren<WaterMissionObstacle>(true));
        }

        if (soilRoot != null)
            soilLumps.AddRange(soilRoot.GetComponentsInChildren<SoilLump>(true));
    }

    private void Start()
    {
        StartCoroutine(DemoAutoClear());
    }

    // 시연 모드: 씬에 들어오면 장애물을 치우지 않아도 각 기기에서 바로 클리어 연출을 재생한다.
    // 컷씬이 끝나면 MissionCleared → TutorialMissionManager_2 가 WaterComplete 로 넘긴다.
    // 시연 모드가 아니면 기다리기만 한다(도중에 F9 로 켜면 그때 재생).
    // 시연 모드: MISSION 1 을 하지 않는다. 컷씬 없이 컷씬이 끝난 뒤의 상태(물이 차 있는 상태)로 바로 시작한다.
    // 시연 모드 값은 네트워크로 받으므로 TutorialMissionManager_2 가 스폰될 때까지 기다린다.
    // 시연 모드가 아니면 기다리기만 한다(도중에 F9 로 켜면 그때 적용).
    private IEnumerator DemoAutoClear()
    {
        while (!completed)
        {
            // Editor presentation previews must not advance demo-mode missions either.
            if (ReBloom.Cutscenes.CutscenePreviewContext.IsActive) { yield return null; continue; }
            if (TutorialMissionManager_2.DemoActive)
            {
                Debug.Log("[DemoMode] MISSION 1 건너뜀 → 물이 차 있는 상태로 시작");
                ApplyClearedStateInstant();
                yield break;
            }

            yield return null;
        }
    }

    // PlaySequence 를 컷씬 없이 끝까지 진행한 것과 같은 상태를 즉시 만든다.
    private void ApplyClearedStateInstant()
    {
        if (completed) return;
        completed = true;

        foreach (GameObject go in objectsToActivate)
            if (go != null) go.SetActive(true);

        if (mission1ClearCutscene != null)
        {
            // 컷씬 경로와 같은 수면들을 최종 상태로
            mission1ClearCutscene.ApplyFinalStateInstant();
        }
        else
        {
            // 컷씬이 없을 때의 경로(StartPurify + RiseWater)와 같은 최종 상태
            if (dirtyToCleanWaterRoot != null)
                foreach (WaterPurify wp in dirtyToCleanWaterRoot.GetComponentsInChildren<WaterPurify>(true))
                    wp.SnapToPurified();

            if (cleanWater != null)
            {
                cleanWater.gameObject.SetActive(true);
                Vector3 p = cleanWater.localPosition;
                p.y = waterEndY;
                cleanWater.localPosition = p;
            }
        }

        ActivateAfterWaterRise();
        NotifyMissionCleared();   // → WaterComplete
    }


    private void Update()
    {
        if (ReBloom.Cutscenes.CutscenePreviewContext.IsActive) return;
        if (completed) return;
        if (obstacles.Count == 0 && soilLumps.Count == 0) return;

        JudgeOnAuthority();

        if (AllCleared())
        {
            // DebugSkipWaterPresentation(연출 없이 강제 클리어)이 켜져 있으면 모든 피어가
            // 컷씬 대신 ApplyClearedStateInstant()의 최종 상태로 바로 완료한다.
            if (TutorialMissionManager_2.Instance != null && TutorialMissionManager_2.Instance.DebugSkipWaterPresentation)
            {
                ApplyClearedStateInstant();
                if (TutorialMissionManager_2.Instance.HasStateAuthority)
                    TutorialMissionManager_2.Instance.DebugSkipWaterPresentation = false;
            }
            else
                PlaySequence();
        }
    }

    // 판정은 호스트에서만: 수로 영역(zone) 밖으로 나간 돌·뿌리를 치워짐으로 표시.
    private void JudgeOnAuthority()
    {
        if (waterwayZone == null) return;

        foreach (WaterMissionObstacle o in obstacles)
        {
            if (o == null || o.IsCleared) continue;
            if (o.Object == null || !o.Object.IsValid || !o.HasStateAuthority) continue;

            // 수로 존 밖으로 나가면 치워진 것으로 판정.
            if (!OverlapsZone(waterwayZone, o))
                o.HostMarkCleared();
        }
    }

    // 장애물이 수로 존과 실제로 겹쳐 있으면 true.
    // ComputePenetration은 형상만 비교한다.
    // 양쪽 모두 convex여야 한다.
    private static bool OverlapsZone(Collider zone, WaterMissionObstacle o)
    {
        Collider[] cols = o.BodyColliders;
        if (cols == null) return false;

        foreach (Collider c in cols)
        {
            if (c == null || !c.enabled || c.isTrigger) continue;

            if (Physics.ComputePenetration(
                    c, c.transform.position, c.transform.rotation,
                    zone, zone.transform.position, zone.transform.rotation,
                    out _, out _))
                return true;
        }

        return false;
    }

    private bool AllCleared()
    {
        // 시연 모드: 아무 돌 하나만 수로 존 밖으로 치워도 클리어.
        // Cleared 는 [Networked] 라 Host/Client 가 같은 순간 각자 로컬에서 컷씬을 재생한다.
        if (TutorialMissionManager_2.DemoActive)
            return AnyStoneCleared();

        foreach (WaterMissionObstacle o in obstacles)
            if (o != null && !o.IsCleared) return false;

        foreach (SoilLump s in soilLumps)
            if (s != null) return false;

        return true;
    }

    private bool AnyStoneCleared()
    {
        foreach (WaterMissionObstacle o in obstacles)
            if (o is StoneObstacle && o.IsCleared) return true;

        return false;
    }

    [ContextMenu("Play Sequence")]
    public void PlaySequence()
    {
        if (completed) return;
        completed = true;
        
        foreach (GameObject go in objectsToActivate) // 지정 오브젝트 활성화
            if (go != null) go.SetActive(true);
        
        bool cutsceneStarted =
            mission1ClearCutscene != null &&
            mission1ClearCutscene.TryPlay(() =>
            {
                ActivateAfterWaterRise();
                NotifyMissionCleared();
            });

        if (!cutsceneStarted)
        {
            if (dirtyToCleanWaterRoot != null) // 물 정화 (DirtyToCleanWater → M_CleanWater)
                foreach (WaterPurify wp in dirtyToCleanWaterRoot.GetComponentsInChildren<WaterPurify>())
                    wp.StartPurify();

            if (cleanWater != null)
                StartCoroutine(RiseWater());
            else
                StartCoroutine(ActivateAfterPurify());

            NotifyMissionCleared();
        }

        return;
    }

    private void NotifyMissionCleared()
    {
        // 튜토리얼 진행 알림 (TutorialMissionManager_2가 구독)
        MissionCleared?.Invoke();
    }
    // 도메인 리로드 비활성화 환경 대비: 재생 세션 시작 전 정적 이벤트 리셋
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        MissionCleared = null;
    }

    
    private IEnumerator RiseWater()
    {
        cleanWater.gameObject.SetActive(true);

        Vector3 p = cleanWater.localPosition;
        p.y = waterStartY;
        cleanWater.localPosition = p;

        float t = 0f;
        while (t < waterRiseDuration)
        {
            t += Time.deltaTime;
            float y = Mathf.Lerp(waterStartY, waterEndY, Mathf.Clamp01(t / waterRiseDuration));
            Vector3 cur = cleanWater.localPosition;
            cur.y = y;
            cleanWater.localPosition = cur;
            yield return null;
        }

        Vector3 end = cleanWater.localPosition;
        end.y = waterEndY;
        cleanWater.localPosition = end;

        ActivateAfterWaterRise();
    }

    private IEnumerator ActivateAfterPurify()
    {
        float maxDuration = 0f;
        if (dirtyToCleanWaterRoot != null)
            foreach (WaterPurify wp in dirtyToCleanWaterRoot.GetComponentsInChildren<WaterPurify>())
                if (wp != null)
                    maxDuration = Mathf.Max(maxDuration, wp.purifyDuration);

        if (maxDuration > 0f)
            yield return new WaitForSeconds(maxDuration);

        ActivateAfterWaterRise();
    }

    private void ActivateAfterWaterRise()
    {
        foreach (GameObject go in objectsToActivateAfterWaterRise)
            if (go != null) go.SetActive(true);
    }
}
