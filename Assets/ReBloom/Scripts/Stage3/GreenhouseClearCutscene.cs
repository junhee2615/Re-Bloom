using System;
using System.Collections;
using ReBloom.Electricity;
using ReBloom.Water;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Mission 3-3 전기 코어 클리어 후 온실 복구 카메라 컷씬.
/// 전기 코어 → 물 상승 → 꽃 개화 → 중앙 나무 성장 → 온실 전체 풀백 순으로 순차 이동.
///
/// XR Origin 기반 위치 조정 — Main Camera 직접 이동 금지.
/// PlantCoreClearCutscene 구조를 참고한 직선 보간 방식 (Yaw-only 회전).
///
/// <see cref="ElectricityCoreMission.Cleared"/>를 받아 각 피어가 로컬에서 재생한다.
/// 끝나면 <see cref="Finished"/>를 쏘고, <see cref="Stage3EndingCutscene"/>이 그것을 받아 이어서 시작한다.
/// 엔딩이 이어받기로 했으면(<see cref="HoldBlackAtEnd"/>) 마지막 페이드 인을 생략하고 검은 화면으로 넘긴다.
/// </summary>
[AddComponentMenu("ReBloom/Stage3/Greenhouse Clear Cutscene")]
public class GreenhouseClearCutscene : MonoBehaviour
{
    [Header("트리거")]
    [Tooltip("전기 코어 미션 클리어 시 자동 재생. 끄면 ContextMenu로만 재생된다(엔딩도 기다리지 않는다).")]
    [SerializeField] private bool playOnElectricityClear = true;

    [Header("ElectricityShot — 전기 코어 정면")]
    [Tooltip("전기 코어 정면에서 바라보는 카메라 위치 (Head Position).")]
    [SerializeField] private Transform electricityShot;
    [Tooltip("ElectricityShot 도착 후 유지 시간(초).")]
    [SerializeField] private float electricityHoldDuration = 2f;

    [Header("WaterFlowerShot — 물 상승")]
    [Tooltip("물 코어와 물 상승이 보이는 카메라 위치 (Head Position).")]
    [SerializeField] private Transform waterFlowerShot;
    [Tooltip("v2: Fade 전환으로 대체됨 — 사용하지 않습니다. transitionFadeDuration을 조정하세요.")]
    [SerializeField] private float moveToWaterFlowerDuration = 3f;
    [Tooltip("물 상승 완료 후 추가 대기 시간(초). playAnimationsInPreview=false면 일반 Hold.")]
    [SerializeField] private float waterFlowerHoldDuration = 2f;

    [Header("FlowerShot — 꽃 개화")]
    [Tooltip("꽃 개화가 잘 보이는 카메라 위치 (Head Position). null이면 이 장면을 건너뜁니다.")]
    [SerializeField] private Transform flowerShot;
    [Tooltip("꽃 개화와 동시에 Shot 뒤쪽으로 후퇴하는 거리(미터). 0이면 정지.")]
    [SerializeField] private float flowerRetreatDistance = 0.5f;
    [Tooltip("꽃 개화 애니메이션 완료 후 감상 유지 시간(초).")]
    [SerializeField] private float flowerHoldDuration = 1.5f;

    [Header("TreeShot — 나무 성장")]
    [Tooltip("중앙 EndingCore 나무 성장이 보이는 카메라 위치 (Head Position).")]
    [SerializeField] private Transform treeShot;
    [Tooltip("v2: Fade 전환으로 대체됨 — 사용하지 않습니다. transitionFadeDuration을 조정하세요.")]
    [SerializeField] private float moveToTreeDuration = 3f;
    [Tooltip("TreeShot FadeIn 완료 후 풀백 시작 전 대기 시간(초).")]
    [SerializeField] private float treeHoldDuration = 2f;

    [Header("FinalShot — 온실 전체 풀백")]
    [Tooltip("나무를 중심으로 뒤로 물러나며 온실 전체가 보이는 카메라 위치 (Head Position).")]
    [SerializeField] private Transform finalShot;
    [Tooltip("TreeShot → FinalShot 이동 시간(초). 느린 풀백 연출.")]
    [SerializeField] private float moveToFinalDuration = 5f;
    [Tooltip("FinalShot 도착 후 유지 시간(초).")]
    [SerializeField] private float finalHoldDuration = 2f;

    [Header("페이드")]
    [Tooltip("시작/종료 페이드 시간(초).")]
    [SerializeField] private float fadeDuration = 0.5f;
    [Tooltip("ElectricityShot↔WaterFlowerShot↔TreeShot 장면 전환 페이드 시간(초). " +
             "fadeDuration과 별도로 짧게 설정하면 전환이 빠르게 느껴진다.")]
    [SerializeField] private float transitionFadeDuration = 0.4f;

    [Header("ElectricityShot 미세 흔들림")]
    [Tooltip("Hold 중 카메라 미세 흔들림 진폭(미터). 0이면 비활성화.")]
    [SerializeField] private float microSwayAmount = 0.012f;
    [Tooltip("미세 흔들림 주기 계수. 작을수록 느리게 흔들린다.")]
    [SerializeField] private float microSwaySpeed = 0.25f;

    [Header("카메라 모션")]
    [Tooltip("ElectricityShot: FadeIn 직후 Shot 뒤쪽으로 후퇴하는 거리(미터). 0이면 정지.")]
    [SerializeField] private float electricityRetreatDistance = 0.5f;
    [Tooltip("WaterFlowerShot: 물 상승과 동시에 Shot 로컬 X축으로 슬라이드하는 거리(미터). 음수면 반대 방향.")]
    [SerializeField] private float waterSlideDistance = 1f;

    [Header("복구 애니메이션")]
    [Tooltip("물 상승 컴포넌트. WaterFlowerShot FadeIn 완료 시 자동 재생.")]
    [SerializeField] private RisingWater risingWater;
    [Tooltip("꽃 개화 컴포넌트. FlowerShot FadeIn 완료 시 자동 재생.")]
    [SerializeField] private PlantCoreFlowerBloom flowerBloom;
    [Tooltip("나무 성장 컴포넌트. TreeShot FadeIn 완료 시 자동 재생. 미리보기는 Grown 이벤트 차단, 실제 플레이는 Grown 발생.")]
    [SerializeField] private PlantCoreTreeGrow treeGrow;
    [Tooltip("전기장치 활성화 연출. ElectricityShot FadeIn 완료 직후 순차 발광 애니메이션을 재생한다.")]
    [SerializeField] private ElectricityClearEffect electricityClearEffect;
    [Tooltip("미리보기에서도 복구 애니메이션을 재생한다. 끄면 카메라 이동만 확인할 수 있다.")]
    [SerializeField] private bool playAnimationsInPreview = true;

    [Header("복구 BGM")]
    [SerializeField] private Stage3RestoredBgm restoredBgm;

    [Header("연출 중 화면 정리")]
    [SerializeField] private bool disableResonance = true;
    [SerializeField] private bool disableBuiltinFog = true;
    [SerializeField] private bool hideRemoteAvatars = true;
    [SerializeField] private bool lockLocomotion = true;
    [SerializeField] private bool hideTutorialCanvas = true;

    [Header("Debug")]
    [SerializeField] private bool xrReady;
    [SerializeField] private bool isPlaying;

    public bool IsPlaying => isPlaying;

    /// <summary>미리보기 카메라 경로인가. 에디터의 실제 클리어 대체 경로도 포함한다.</summary>
    public bool IsPreviewPlayback => isPlaying && previewMode;

    // Editor fallback for a real clear also uses previewMode; only explicit previews bypass the snapshot gate.
    public bool IsManualPreviewPlayback => IsPreviewPlayback && !raiseFinished;

    /// <summary>미리보기에서 복구 애니메이션을 재생하는 설정인가. 읽기 전용.</summary>
    public bool PlayAnimationsInPreview => playAnimationsInPreview;

    /// <summary>클리어로 재생될 예정이거나 재생 중인가. 엔딩이 자기 시작을 미룰지 판단한다.</summary>
    public bool PlaysOnClear => playOnElectricityClear && isActiveAndEnabled;

    /// <summary>
    /// 클리어로 재생된 컷씬이 끝났다. 인자는 화면이 검게 덮인 채로 끝났는지
    /// (true면 받는 쪽이 페이드 아웃 없이 바로 시작해야 하고, 시작하지 못하면 직접 걷어야 한다).
    /// </summary>
    public event Action<bool> Finished;

    /// <summary>엔딩이 이어받는다 — 마지막 페이드 인을 생략하고 검은 화면으로 끝낸다(VR ScreenFade가 있을 때만).</summary>
    public bool HoldBlackAtEnd { get; set; }

    /// <summary>
    /// 컷씬이 물/꽃/나무 애니메이션 타이밍을 직접 제어 중이다.
    /// <see cref="ElectricityClearTrigger"/>, <see cref="PlantCoreFlowerBloom"/>, <see cref="PlantCoreTreeGrow"/>가
    /// 이 플래그를 확인해 <see cref="ElectricityCoreMission.Cleared"/> 시점의 자동 재생을 억제한다.
    /// </summary>
    public static bool ControlsAnimations { get; private set; }

    private bool clearPlayed;
    private bool pendingPlay;
    private bool raiseFinished;
    private bool animationsResetForPreview;

    private Camera runtimeCamera;
    private Transform xrHead;
    private Transform xrOrigin;
    private ScreenFade screenFade;
    private HardwareRig hardwareRig;

    private Vector3 originalXROriginPosition;
    private Quaternion originalXROriginRotation;
    private bool originalXRTransformSaved;

    private Vector3 currentShotPosition;
    private Quaternion currentShotRotation;
    private bool hasCurrentShot;

    private readonly ResonanceCutsceneOverride resonance = new ResonanceCutsceneOverride();

    // ── 미리보기 (XR 없는 에디터) ────────────────────────────
    private bool previewMode;
    private Camera previewCamera;
    private CanvasGroup previewFade;

    // ── 초기화 ───────────────────────────────────────────────

    private void Awake()
    {
        if (restoredBgm == null) restoredBgm = FindFirstObjectByType<Stage3RestoredBgm>();
        // playOnElectricityClear=true면 Cleared 이벤트 시 자동 재생 경로(ElectricityClearTrigger,
        // PlantCoreFlowerBloom, PlantCoreTreeGrow)를 억제하고 컷씬이 타이밍을 직접 제어한다.
        ControlsAnimations = playOnElectricityClear;
    }

    private IEnumerator Start()
    {
        while (runtimeCamera == null)
        {
            runtimeCamera = Camera.main;
            yield return null;
        }

        xrHead = runtimeCamera.transform;
        Transform current = xrHead;
        while (current != null)
        {
            if (current.name.Contains("XR Origin"))
            {
                xrOrigin = current;
                break;
            }
            current = current.parent;
        }

        if (xrOrigin == null)
        {
            Debug.LogError(
                "[GreenhouseClearCutscene] XR Origin을 찾지 못했습니다. " +
                "Camera.main의 부모 계층에 'XR Origin'이 없습니다.", this);
            yield break;
        }

        screenFade = runtimeCamera.GetComponentInChildren<ScreenFade>(true);
        hardwareRig = FindFirstObjectByType<HardwareRig>();
        xrReady = true;

        Debug.Log(
            $"[GreenhouseClearCutscene] XR 초기화 완료\n" +
            $"  xrHead: {xrHead.name}\n" +
            $"  xrOrigin: {xrOrigin.name}\n" +
            $"  screenFade: {(screenFade != null ? screenFade.name : "없음")}\n" +
            $"  electricityShot: {(electricityShot != null ? electricityShot.name : "null ← Inspector 미연결!")}\n" +
            $"  waterFlowerShot: {(waterFlowerShot != null ? waterFlowerShot.name : "null ← Inspector 미연결!")}\n" +
            $"  flowerShot: {(flowerShot != null ? flowerShot.name : "null (FlowerShot 장면 건너뜀)")}\n" +
            $"  treeShot: {(treeShot != null ? treeShot.name : "null ← Inspector 미연결!")}\n" +
            $"  finalShot: {(finalShot != null ? finalShot.name : "null ← Inspector 미연결!")}",
            this);

        if (pendingPlay)
        {
            pendingPlay = false;
            TryPlay(false);
        }
    }

    // ── 클리어 트리거 ────────────────────────────────────────

    private void OnEnable() => ElectricityCoreMission.Cleared += OnElectricityCleared;

    private void OnElectricityCleared()
    {
        if (!playOnElectricityClear || clearPlayed) return;
        clearPlayed = true;
        raiseFinished = true;

        // DebugSkipEndingPresentation(연출 없이 강제 클리어)이 켜져 있으면 카메라 이동 없이
        // 전기·물·꽃·나무 최종 상태만 바로 적용하고 Finished를 쏴 엔딩으로 넘긴다.
        if (TutorialMissionManager_3.Instance != null && TutorialMissionManager_3.Instance.DebugSkipEndingPresentation)
        {
            ApplyClearWithoutPresentation();
            return;
        }

        if (xrReady)
        {
            if (!TryPlay(previewMode)) AbortClearPlay();
            return;
        }

#if UNITY_EDITOR
        // 헤드셋 없이 Debug Clear Mission 3을 누른 경우 — XR Origin이 생기지 않으므로 Game 뷰로 보여 준다.
        SetupPreviewMode();
        if (!TryPlay(true)) AbortClearPlay();
#else
        // XR 카메라가 아직 없다(입장 직후 늦게 들어온 피어) — Start가 준비되면 재생한다.
        pendingPlay = true;
#endif
    }

    // 재생을 시작하지 못했다(미리보기가 이미 재생 중 등) — 엔딩이 영영 기다리지 않게 바로 넘긴다.
    private void AbortClearPlay()
    {
        Debug.LogWarning("[GreenhouseClearCutscene] 클리어 컷씬을 시작하지 못해 엔딩으로 바로 넘깁니다.", this);
        raiseFinished = false;
        if (!ReBloom.Cutscenes.CutscenePreviewContext.IsActive) Finished?.Invoke(false);
    }

    // 연출 생략: 카메라 이동 없이 전기 코어·물 상승·꽃 개화·나무 성장의 최종 효과만 바로 적용한다.
    private void ApplyClearWithoutPresentation()
    {
        if (electricityClearEffect != null) electricityClearEffect.PlayActual();
        if (risingWater != null) risingWater.Play();
        if (flowerBloom != null) flowerBloom.PlayActual();
        if (treeGrow != null) treeGrow.PlayActual();

        // 플래그는 여기서 끄지 않는다 — 뒤이어 Stage3EndingCutscene도 같은 플래그를 읽어
        // 자신의 타임라인 연출을 생략해야 하므로, 체인의 마지막 소비자인 그쪽에서 끈다.
        raiseFinished = false;
        if (!ReBloom.Cutscenes.CutscenePreviewContext.IsActive) Finished?.Invoke(false);
    }

    private void LateUpdate()
    {
        if (isPlaying && hasCurrentShot)
            ApplyShotTransform();
    }

    // ── 외부 호출 API ────────────────────────────────────────

    public bool TryPlay() => TryPlay(false);

    private bool TryPlay(bool preview)
    {
        if (isPlaying) return false;

        if (!xrReady && !preview)
            return false;

        previewMode = preview;
        StartCoroutine(PlayRoutine(preview));
        return true;
    }

    // ── 메인 연출 흐름 ───────────────────────────────────────

    private IEnumerator PlayRoutine(bool preview)
    {
        isPlaying = true;
        SaveOriginalXRTransform();

        if (lockLocomotion && hardwareRig != null)
            hardwareRig.SetLocomotionLocked(true);
        SetRemoteAvatarsVisible(false);
        SetTutorialCanvasVisible(false);

        // ═══ Phase 1: ElectricityShot ════════════════════════
        yield return FadeOutRoutine(fadeDuration);

        if (disableResonance || disableBuiltinFog)
            resonance.Disable(disableBuiltinFog);

        if (electricityShot != null)
        {
            SetCurrentShotTransform(electricityShot.position, FlattenYaw(electricityShot.rotation));
            AlignShotYaw(electricityShot.rotation);
        }
        else
            Debug.LogError(
                "[GreenhouseClearCutscene] electricityShot이 null — " +
                "ReBloom/Setup/Configure Greenhouse Clear Cutscene 메뉴를 실행하세요.", this);

        yield return FadeInRoutine(fadeDuration);

        if ((!preview || playAnimationsInPreview) && restoredBgm != null)
            restoredBgm.StartForGreenhouse(this, IsManualPreviewPlayback);

        // ElectricityShot FadeIn 완료 직후 활성화 연출 시작 (non-blocking — 카메라 후퇴와 동시 재생)
        if (electricityClearEffect != null)
        {
            if (preview && playAnimationsInPreview)
                electricityClearEffect.PlayPreview();
            else if (!preview)
                electricityClearEffect.PlayActual();
        }

        if (electricityHoldDuration > 0f)
        {
            if (electricityRetreatDistance != 0f)
            {
                // Shot 뒤쪽으로 천천히 후퇴 (SmoothStep)
                Vector3 retreatEnd = currentShotPosition - currentShotRotation * Vector3.forward * electricityRetreatDistance;
                yield return AnimateSmoothMove(currentShotPosition, retreatEnd, currentShotRotation, electricityHoldDuration);
            }
            else
                yield return HoldWithMicroSway(currentShotPosition, currentShotRotation, electricityHoldDuration);
        }

        // ═══ Phase 2: WaterFlowerShot — Fade 전환 ════════════
        yield return FadeOutRoutine(transitionFadeDuration);

        if (waterFlowerShot != null)
        {
            SetCurrentShotTransform(waterFlowerShot.position, FlattenYaw(waterFlowerShot.rotation));
            AlignShotYaw(waterFlowerShot.rotation);
        }

        yield return FadeInRoutine(transitionFadeDuration);

        // 물 상승 애니메이션 재생 후 완료 대기 (꽃 개화는 FlowerShot에서)
        // 미리보기: playAnimationsInPreview=true일 때만 재생. 실제 클리어 플레이: 항상 재생.
        bool shouldPlayAnimations = preview ? playAnimationsInPreview : true;
        if (shouldPlayAnimations)
        {
            if (preview) ResetAnimationsForPreview();
            PlayWaterAnimation();

            float waterWait = CalculateWaterAnimDuration();
            if (waterWait > 0f)
            {
                if (waterSlideDistance != 0f)
                {
                    // 물 상승과 동시에 로컬 X축 슬라이드 (SmoothStep)
                    Vector3 slideEnd = currentShotPosition + currentShotRotation * Vector3.right * waterSlideDistance;
                    yield return AnimateSmoothMove(currentShotPosition, slideEnd, currentShotRotation, waterWait);
                }
                else
                    yield return HoldWithMicroSway(currentShotPosition, currentShotRotation, waterWait);
            }
        }

        if (waterFlowerHoldDuration > 0f)
            yield return HoldWithMicroSway(currentShotPosition, currentShotRotation, waterFlowerHoldDuration);

        // ═══ Phase 2.5: FlowerShot — Fade 전환 + 꽃 개화 ══════
        if (flowerShot != null)
        {
            yield return FadeOutRoutine(transitionFadeDuration);

            SetCurrentShotTransform(flowerShot.position, FlattenYaw(flowerShot.rotation));
            AlignShotYaw(flowerShot.rotation);

            yield return FadeInRoutine(transitionFadeDuration);

            // 꽃 개화 시작 (non-blocking) + 동시에 뒤로 후퇴
            // 미리보기: PlayPreview (Grown 없음, 종료 후 복원). 실제: PlayActual (Grown 발생, 최종 상태 유지).
            if (shouldPlayAnimations && flowerBloom != null)
            {
                if (preview)
                    flowerBloom.PlayPreview();
                else
                    flowerBloom.PlayActual();

                float bloomDuration = flowerBloom.GrowDuration;
                if (bloomDuration > 0f)
                {
                    if (flowerRetreatDistance != 0f)
                    {
                        Vector3 retreatEnd = currentShotPosition - currentShotRotation * Vector3.forward * flowerRetreatDistance;
                        yield return AnimateSmoothMove(currentShotPosition, retreatEnd, currentShotRotation, bloomDuration);
                    }
                    else
                        yield return HoldWithMicroSway(currentShotPosition, currentShotRotation, bloomDuration);
                }
            }

            if (flowerHoldDuration > 0f)
                yield return HoldWithMicroSway(currentShotPosition, currentShotRotation, flowerHoldDuration);
        }

        // ═══ Phase 3: TreeShot — Fade 전환 + 나무 성장 + 풀백 ═══
        yield return FadeOutRoutine(transitionFadeDuration);

        if (treeShot != null)
        {
            SetCurrentShotTransform(treeShot.position, FlattenYaw(treeShot.rotation));
            AlignShotYaw(treeShot.rotation);
        }

        yield return FadeInRoutine(transitionFadeDuration);

        // FadeIn 직후 나무 성장과 풀백을 동시에 시작 (정적 hold 없음)
        // 미리보기: GrowPreview (Grown 없음). 실제: Grow (Grown 발생 → Stage3EndingCutscene이 감지).
        if (shouldPlayAnimations && treeGrow != null)
        {
            if (preview)
                treeGrow.PlayPreview();
            else
                treeGrow.PlayActual();
        }

        float pullbackDuration = treeHoldDuration + moveToFinalDuration;
        if (finalShot != null)
            yield return AnimateShotMove(finalShot, pullbackDuration);
        else if (pullbackDuration > 0f)
            yield return new WaitForSeconds(pullbackDuration);

        // ═══ Phase 4: FinalShot ════════════════════════════════
        if (finalHoldDuration > 0f)
            yield return HoldWithMicroSway(currentShotPosition, currentShotRotation, finalHoldDuration);

        // ═══ Exit ══════════════════════════════════════════════
        yield return FadeOutRoutine(fadeDuration);

        hasCurrentShot = false;
        RestoreAnimationsAfterPreview();
        RestoreOriginalXRTransform();
        resonance.Restore();
        SetRemoteAvatarsVisible(true);
        SetTutorialCanvasVisible(true);

        if (lockLocomotion && hardwareRig != null)
            hardwareRig.SetLocomotionLocked(false);

        yield return null;

        // 엔딩이 이어받으면 검은 화면 그대로 넘긴다.
        // 미리보기 덮개는 엔딩 화면까지 가리므로 미리보기에서는 항상 걷는다.
        bool endBlack = raiseFinished && HoldBlackAtEnd && screenFade != null;
        if (!endBlack)
            yield return FadeInRoutine(fadeDuration);

        isPlaying = false;
        if (restoredBgm != null) restoredBgm.CompleteGreenhouse(this);

        if (raiseFinished)
        {
            raiseFinished = false;
            if (!ReBloom.Cutscenes.CutscenePreviewContext.IsActive) Finished?.Invoke(endBlack);
        }
    }

    // ── 복구 애니메이션 (미리보기) ────────────────────────────

    private void ResetAnimationsForPreview()
    {
        animationsResetForPreview = true;
        if (risingWater != null) risingWater.ResetWater();
        if (flowerBloom != null) flowerBloom.ResetForPreview();
        if (treeGrow   != null) treeGrow.ResetForPreview();
    }

    private void PlayWaterAnimation()
    {
        if (risingWater != null) risingWater.Play();
        // 꽃 개화는 FlowerShot에서 별도로 시작한다
    }

    private float CalculateWaterAnimDuration()
    {
        return risingWater != null ? (risingWater.startDelay + risingWater.duration) : 0f;
    }

    private void RestoreAnimationsAfterPreview()
    {
        if (!animationsResetForPreview) return;
        animationsResetForPreview = false;
        if (risingWater != null) risingWater.ResetWater();
        if (flowerBloom != null) flowerBloom.ResetForPreview();
        if (treeGrow   != null) treeGrow.ResetForPreview();
        if (electricityClearEffect != null) electricityClearEffect.RestoreForPreview();
    }

    // ── 샷 간 직선 이동 (SmoothStep, Yaw-only 회전) ──────────

    private IEnumerator AnimateShotMove(Transform targetShot, float duration)
    {
        Vector3 startPos = currentShotPosition;
        Quaternion startRot = currentShotRotation;
        Vector3 endPos = targetShot.position;
        Quaternion endRot = FlattenYaw(targetShot.rotation);

        if (duration <= 0f)
        {
            SetCurrentShotTransform(endPos, endRot);
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
            SetCurrentShotTransform(
                Vector3.Lerp(startPos, endPos, t),
                Quaternion.Slerp(startRot, endRot, t));
            yield return null;
        }

        SetCurrentShotTransform(endPos, endRot);
    }

    // Hold 중 미세 흔들림으로 현실감 부여. microSwayAmount=0이면 고정 화면.
    private IEnumerator HoldWithMicroSway(Vector3 basePos, Quaternion baseRot, float duration)
    {
        if (duration <= 0f) yield break;

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;

            if (microSwayAmount > 0f)
            {
                float swayX = Mathf.Sin(elapsed * microSwaySpeed * 1.3f) * microSwayAmount;
                float swayY = Mathf.Sin(elapsed * microSwaySpeed * 0.7f) * microSwayAmount * 0.4f;
                Vector3 offset = baseRot * new Vector3(swayX, swayY, 0f);
                SetCurrentShotTransform(basePos + offset, baseRot);
            }

            yield return null;
        }

        SetCurrentShotTransform(basePos, baseRot);
    }

    // 시작 위치에서 끝 위치까지 SmoothStep으로 보간. 회전은 고정.
    private IEnumerator AnimateSmoothMove(Vector3 startPos, Vector3 endPos, Quaternion rotation, float duration)
    {
        if (duration <= 0f)
        {
            SetCurrentShotTransform(endPos, rotation);
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
            SetCurrentShotTransform(Vector3.Lerp(startPos, endPos, t), rotation);
            yield return null;
        }

        SetCurrentShotTransform(endPos, rotation);
    }

    // 회전에서 Pitch/Roll 제거, Yaw만 유지 (VR 멀미 방지)
    private static Quaternion FlattenYaw(Quaternion rot)
    {
        Vector3 forward = Vector3.ProjectOnPlane(rot * Vector3.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.001f)
            return Quaternion.identity;
        return Quaternion.LookRotation(forward.normalized, Vector3.up);
    }

    // ── XR Origin 조작 ───────────────────────────────────────

    private void ApplyShotTransform()
    {
        if (previewCamera != null)
        {
            if (!previewCamera.gameObject.activeSelf)
                previewCamera.gameObject.SetActive(true);
            previewCamera.transform.SetPositionAndRotation(
                currentShotPosition, currentShotRotation);
        }

        if (xrOrigin == null || xrHead == null)
            return;

        // XR: 위치 오프셋만 보정한다.
        // Yaw는 AlignShotYaw()에서 샷 진입 시 한 번만 맞추므로 여기서 덮어쓰지 않는다.
        xrOrigin.position += currentShotPosition - xrHead.position;
    }

    private void SetCurrentShotTransform(Vector3 position, Quaternion rotation)
    {
        currentShotPosition = position;
        currentShotRotation = rotation;
        hasCurrentShot = true;
        ApplyShotTransform();
    }

    // HMD 로컬 Yaw를 고려해 XR Origin의 Yaw를 보정한다.
    // 화면이 검은 상태에서 새 샷으로 진입할 때 한 번만 호출한다.
    // 결과: (xrOrigin.yaw + hmd.localYaw) == shotYaw → HMD가 샷 정면을 바라본다.
    private void AlignShotYaw(Quaternion shotRotation)
    {
        if (xrOrigin == null || xrHead == null) return;

        // 샷이 의도하는 월드 Yaw
        Vector3 shotForward = Vector3.ProjectOnPlane(shotRotation * Vector3.forward, Vector3.up);
        if (shotForward.sqrMagnitude < 0.001f) return;
        float shotYaw = Quaternion.LookRotation(shotForward.normalized, Vector3.up).eulerAngles.y;

        // HMD의 XR Origin 기준 로컬 Yaw
        Vector3 headLocalForward = Vector3.ProjectOnPlane(xrHead.localRotation * Vector3.forward, Vector3.up);
        float headLocalYaw = headLocalForward.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(headLocalForward.normalized, Vector3.up).eulerAngles.y
            : 0f;

        // XR Origin Yaw = shotYaw - headLocalYaw
        xrOrigin.rotation = Quaternion.Euler(0f, shotYaw - headLocalYaw, 0f);

        // 회전이 바뀌면 head 월드 위치도 바뀌므로 위치를 재보정한다
        xrOrigin.position += currentShotPosition - xrHead.position;
    }

    private void SaveOriginalXRTransform()
    {
        if (xrOrigin == null || originalXRTransformSaved) return;
        originalXROriginPosition = xrOrigin.position;
        originalXROriginRotation = xrOrigin.rotation;
        originalXRTransformSaved = true;
    }

    private void RestoreOriginalXRTransform()
    {
        if (previewCamera != null)
            previewCamera.gameObject.SetActive(false);

        if (xrOrigin == null || !originalXRTransformSaved) return;
        xrOrigin.position = originalXROriginPosition;
        xrOrigin.rotation = originalXROriginRotation;
        originalXRTransformSaved = false;
    }

    // ── 페이드 ───────────────────────────────────────────────

    private IEnumerator FadeOutRoutine(float duration)
    {
        if (screenFade != null)
            yield return StartCoroutine(screenFade.FadeOut(duration));
        else if (previewFade != null)
            yield return PreviewFadeRoutine(1f, duration);
    }

    private IEnumerator FadeInRoutine(float duration)
    {
        if (screenFade != null)
            yield return StartCoroutine(screenFade.FadeIn(duration));
        else if (previewFade != null)
            yield return PreviewFadeRoutine(0f, duration);
    }

    // ── 환경 제어 ────────────────────────────────────────────

    private void SetRemoteAvatarsVisible(bool visible)
    {
        if (!hideRemoteAvatars) return;
        foreach (NetworkPlayer player in NetworkPlayer.All)
            if (player != null && !player.IsLocalNetworkRig)
                player.SetAvatarVisible(visible);
    }

    private void SetTutorialCanvasVisible(bool visible)
    {
        if (hideTutorialCanvas && hardwareRig != null)
            hardwareRig.SetTutorialCanvasVisible(visible);
    }

    // ── 미리보기 카메라/페이드 ───────────────────────────────

    private void SetupPreviewMode()
    {
        if (previewCamera == null)
        {
            var go = new GameObject("GreenhouseCutscenePreviewCamera");
            previewCamera = go.AddComponent<Camera>();
            previewCamera.depth = 100f;
            if (FindFirstObjectByType<AudioListener>() == null)
                go.AddComponent<AudioListener>();
            go.SetActive(false);
        }

        if (previewFade == null)
        {
            var canvasGO = new GameObject(
                "GreenhouseCutscenePreviewFade",
                typeof(Canvas), typeof(CanvasGroup));
            canvasGO.transform.SetParent(transform, false);

            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;

            var black = new GameObject("Black", typeof(RectTransform), typeof(Image));
            black.transform.SetParent(canvasGO.transform, false);
            var rect = (RectTransform)black.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            var img = black.GetComponent<Image>();
            img.color = Color.black;
            img.raycastTarget = false;

            previewFade = canvasGO.GetComponent<CanvasGroup>();
            previewFade.alpha = 0f;
            previewFade.blocksRaycasts = false;
            previewFade.interactable = false;
        }

        previewMode = true;
        xrReady = true;
        Debug.LogWarning(
            "[GreenhouseClearCutscene] XR Origin 없음 — Game 뷰 미리보기로 재생합니다.", this);
    }

    private IEnumerator PreviewFadeRoutine(float targetAlpha, float duration)
    {
        if (previewFade == null) yield break;

        float startAlpha = previewFade.alpha;
        if (duration <= 0f)
        {
            previewFade.alpha = targetAlpha;
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            previewFade.alpha = Mathf.Lerp(startAlpha, targetAlpha, elapsed / duration);
            yield return null;
        }
        previewFade.alpha = targetAlpha;
    }

    // ── ContextMenu 미리보기 ─────────────────────────────────

    [ContextMenu("Play Greenhouse Clear Cutscene")]
    private void ContextPlay()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning(
                "[GreenhouseClearCutscene] Play 모드에서만 실행할 수 있습니다.", this);
            return;
        }

        if (isPlaying)
        {
            Debug.LogWarning(
                "[GreenhouseClearCutscene] 이미 재생 중입니다.", this);
            return;
        }

        if (!xrReady)
            SetupPreviewMode();

        TryPlay(true);
    }

    // ── 정리 ─────────────────────────────────────────────────

    private void OnDisable()
    {
        ElectricityCoreMission.Cleared -= OnElectricityCleared;
        StopAllCoroutines();
        if (restoredBgm != null) restoredBgm.CancelGreenhouse(this);

        if (!isPlaying) return;

        isPlaying = false;
        hasCurrentShot = false;
        RestoreAnimationsAfterPreview();
        RestoreOriginalXRTransform();
        resonance.Restore();
        SetRemoteAvatarsVisible(true);
        SetTutorialCanvasVisible(true);

        if (lockLocomotion && hardwareRig != null)
            hardwareRig.SetLocomotionLocked(false);

        // 중간에 끊겨도 엔딩이 기다리지 않게 알린다.
        if (raiseFinished)
        {
            raiseFinished = false;
            if (!ReBloom.Cutscenes.CutscenePreviewContext.IsActive) Finished?.Invoke(false);
        }
    }

    private void OnDestroy()
    {
        if (previewCamera != null)
            Destroy(previewCamera.gameObject);
        if (ControlsAnimations) ControlsAnimations = false;
    }

    // ── Gizmos ───────────────────────────────────────────────

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        DrawShotGizmo(electricityShot, Color.yellow, "E");
        DrawShotGizmo(waterFlowerShot, Color.cyan, "W");
        DrawShotGizmo(flowerShot, new Color(1f, 0.5f, 0f), "Fl");
        DrawShotGizmo(treeShot, Color.green, "T");
        DrawShotGizmo(finalShot, Color.red, "F");

        // 경로 선
        Transform[] shots = { electricityShot, waterFlowerShot, flowerShot, treeShot, finalShot };
        Gizmos.color = Color.white;
        for (int i = 0; i < shots.Length - 1; i++)
        {
            if (shots[i] != null && shots[i + 1] != null)
                Gizmos.DrawLine(shots[i].position, shots[i + 1].position);
        }
    }

    private static void DrawShotGizmo(Transform shot, Color color, string label)
    {
        if (shot == null) return;
        Gizmos.color = color;
        Gizmos.DrawWireSphere(shot.position, 0.2f);
        Gizmos.DrawRay(shot.position, shot.forward * 0.5f);
    }
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { ControlsAnimations = false; }
}
