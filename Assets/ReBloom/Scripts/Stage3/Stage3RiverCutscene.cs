using System.Collections;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>
/// Stage3 물길 미션 클리어 컷씬.
/// 카메라 한 대가 시작 지점(shotCamera)에서 다리 쪽(endPoint)으로 이동하면서
/// 물이 차오르는 강바닥을 훑는다.
///
/// Stage2 컷씬과 같은 방식: VR 이라 Cinemachine 이 화면을 직접 잡지 않고,
/// shotCamera(컴포넌트는 꺼 둔 위치 표시용)의 위치를 따라 XR Origin 을 옮긴다.
/// RiverbedFlowController 의 OnMissionComplete 에 Play() 를 연결한다.
/// 각 플레이어가 자기 화면에서 따로 재생한다(네트워크 전송 없음).
/// </summary>
public class Stage3RiverCutscene : MonoBehaviour
{
    [Header("카메라")]
    [Tooltip("컷의 시작 시점. 위치/방향만 쓰므로 CinemachineCamera 컴포넌트는 꺼 둔다")]
    [SerializeField] private CinemachineCamera shotCamera;
    [Tooltip("카메라가 도착할 지점 (다리 쪽)")]
    [SerializeField] private Transform endPoint;
    [Tooltip("시작 지점에서 도착 지점까지 이동하는 시간(초)")]
    [SerializeField] private float moveDuration = 10f;
    [Tooltip("도착한 뒤 그 자리에서 머무는 시간(초)")]
    [SerializeField] private float holdDuration = 1f;
    [SerializeField] private bool smoothCameraMovement = true;
    [SerializeField] private bool followYaw = true;
    [Tooltip("VR 멀미를 줄이려면 꺼 둔다. 끄면 위아래 시선은 플레이어가 직접 움직인다")]
    [SerializeField] private bool followPitch;

    [Tooltip(
        "카메라가 shotCamera → endPoint로 이동하는 방향(XZ 평면 투영)을 컷씬의 기본 정면(Yaw)으로 쓴다. " +
        "이동 방향이 유효하지 않으면(endPoint 없음 등) shotCamera 자신의 방향으로 대체한다. " +
        "Position/Pitch/Roll에는 영향을 주지 않으며, 고정 각도 오프셋은 쓰지 않는다.")]
    [SerializeField] private bool useMovementDirectionAsFrontYaw = true;

    [Header("페이드")]
    [SerializeField] private float fadeDuration = 0.6f;
    [SerializeField] private float blackHold = 0.2f;

    [Header("연출 중 화면 정리")]
    [SerializeField] private bool disableResonance = true;
    [SerializeField] private bool disableBuiltinFog = true;
    [SerializeField] private bool hideRemoteAvatars = true;
    [SerializeField] private bool lockLocomotion = true;
    [SerializeField] private bool hideTutorialCanvas = true;

    [Header("이벤트")]
    [Tooltip("컷씬 화면이 열리는 순간. 물이 차오르는 연출(RisingWater.Play)을 여기에 연결한다")]
    public UnityEvent onShotStarted;
    [Tooltip("컷씬이 끝나고 원래 자리로 돌아온 뒤")]
    public UnityEvent onCutsceneFinished;

    [Header("텔레포터 안내 컷씬")]
    [Tooltip("수변 복원 컷씬 종료 후 연속 재생할 텔레포터 안내 컷씬. 미리보기에서는 사용하지 않는다.")]
    [SerializeField] private WaterfrontTeleporterCutscene teleporterCutscene;

    [Header("Debug")]
    [SerializeField] private bool xrReady;
    [SerializeField] private bool isPlaying;

    private Camera runtimeCamera;
    private Transform xrHead;
    private Transform xrOrigin;
    // 컷씬 시작 시 실제 HMD 수평 방향을 한 번 캡처해 재생 내내 유지한다.
    private readonly ReBloom.Cutscenes.HmdYawAlignment hmdYawAlignment =
        new ReBloom.Cutscenes.HmdYawAlignment();
    private ScreenFade screenFade;
    private HardwareRig hardwareRig;
    private bool pendingPlay;
    private bool hasPlayed;
    private bool shotStartedFired;
    private bool isDebugPlay;

    private Vector3 originalXROriginPosition;
    private Quaternion originalXROriginRotation;
    private bool originalXRTransformSaved;

    private Vector3 currentShotPosition;
    private Quaternion currentShotRotation;
    private bool hasCurrentShot;

    private readonly ResonanceCutsceneOverride resonance = new ResonanceCutsceneOverride();

    // 에디터 테스트용: XR 없이 Game 뷰에서 미리보기로 재생할 때 쓴다
    private bool previewMode;
    private Camera previewCamera;
    private CanvasGroup previewFade;


    public bool IsPlaying => isPlaying;

    /// <summary>
    /// 이미 완료된 상태가 확인됐을 때(Late Join 스냅샷 / 엔딩 직전 복구) 쓰는 조용한 정리.
    /// 아직 시작하지 않은 재생 요청(XR 대기 포함)을 소모해 이후 Play() 가 실행되지 않게 한다.
    /// onShotStarted / onCutsceneFinished / 페이드 / 소리를 일절 발생시키지 않는다.
    /// 실제로 재생 중이면 중단하지 않고 false 를 돌려준다.
    /// </summary>
    public bool ConsumeForCompletedState()
    {
        if (isPlaying)
            return false;

        pendingPlay = false;
        hasPlayed = true;
        return true;
    }

private IEnumerator Start()
    {
        // XR 카메라는 방 입장 후 생성되므로 기다린다
        while (runtimeCamera == null)
        {
            if (previewMode)
                yield break;   // 에디터 미리보기로 이미 재생 중
            runtimeCamera = Camera.main;
            yield return null;
        }

        if (previewMode)
            yield break;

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
            Debug.LogError("[Stage3RiverCutscene] XR Origin을 찾지 못했습니다.", this);
            yield break;
        }

        screenFade = runtimeCamera.GetComponentInChildren<ScreenFade>(true);
        hardwareRig = FindFirstObjectByType<HardwareRig>();
        xrReady = true;

        if (pendingPlay)
        {
            pendingPlay = false;
            Play();
        }
    }

    private void LateUpdate()
    {
        if (isPlaying && hasCurrentShot)
            ApplyShotTransform();
    }

    /// <summary>미션 클리어에서 호출. OnMissionComplete 에 연결한다.</summary>
    public void Play()
    {
        if (hasPlayed || isPlaying)
            return;

        // DebugSkipRiverPresentation(연출 없이 강제 클리어)이 켜져 있으면 카메라 이동 없이
        // 물 차오르기(onShotStarted)만 실행하고, 텔레포터 안내 컷씬도 연출 없이 바로 해제한다.
        if (TutorialMissionManager_3.Instance != null && TutorialMissionManager_3.Instance.DebugSkipRiverPresentation)
        {
            hasPlayed = true;
            if (TutorialMissionManager_3.Instance.HasStateAuthority)
                TutorialMissionManager_3.Instance.DebugSkipRiverPresentation = false;
            FireShotStarted();
            if (!ReBloom.Cutscenes.CutscenePreviewContext.IsActive) onCutsceneFinished?.Invoke();
            if (teleporterCutscene != null)
                teleporterCutscene.DebugForceActivate();
            return;
        }

        if (!xrReady)
        {
            pendingPlay = true;
            return;
        }

        if (shotCamera == null)
        {
            // 카메라가 없으면 컷씬 없이 물만 차오르게 한다
            Debug.LogWarning("[Stage3RiverCutscene] Shot Camera가 비어 있어 컷씬을 건너뜁니다.", this);
            hasPlayed = true;
            FireShotStarted();
            if (!ReBloom.Cutscenes.CutscenePreviewContext.IsActive) onCutsceneFinished?.Invoke();
            return;
        }

        hasPlayed = true;
        StartCoroutine(PlayRoutine());
    }

    private IEnumerator PlayRoutine()
    {
        isPlaying = true;
        SaveOriginalXRTransform();
        hmdYawAlignment.Capture(xrHead);

        if (lockLocomotion && hardwareRig != null)
            hardwareRig.SetLocomotionLocked(true);
        SetRemoteAvatarsVisible(false);
        SetTutorialCanvasVisible(false);

        // 1. 게임 화면 -> 검정
        yield return FadeOutRoutine();
        if (disableResonance || disableBuiltinFog)
            resonance.Disable(disableBuiltinFog);

        // 2. 검은 화면에서 시작 지점으로 이동
        // Position/Pitch/Roll은 shotCamera/endPoint 원본 그대로 쓰고,
        // Yaw만 "카메라가 실제로 이동하는 방향"(shotCamera → endPoint)으로 덮어써서
        // 이동 방향 자체가 컷씬의 정면이 되도록 한다. 시작/도착 모두 같은 Yaw를 써서
        // 이동 중 정면이 돌아가지 않는다.
        Vector3 startPosition = shotCamera.transform.position;
        float frontYaw = ComputeFrontYaw(startPosition);
        Quaternion startRotation =
            ApplyYaw(shotCamera.transform.rotation, frontYaw);
        SetCurrentShotTransform(startPosition, startRotation);

        if (blackHold > 0f)
            yield return new WaitForSeconds(blackHold);

        // 3. 화면이 열리면서 물이 차오르기 시작
        FireShotStarted();
        yield return FadeInRoutine();

        // 4. 다리 쪽으로 이동하며 강바닥을 훑는다
        if (endPoint != null && moveDuration > 0f)
        {
            Vector3 endPosition = endPoint.position;
            Quaternion endRotation = ApplyYaw(endPoint.rotation, frontYaw);
            float elapsed = 0f;
            while (elapsed < moveDuration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / moveDuration);
                if (smoothCameraMovement)
                    t = Mathf.SmoothStep(0f, 1f, t);
                SetCurrentShotTransform(
                    Vector3.Lerp(startPosition, endPosition, t),
                    Quaternion.Slerp(startRotation, endRotation, t));
                yield return null;
            }
            SetCurrentShotTransform(endPosition, endRotation);
        }

        if (holdDuration > 0f)
            yield return new WaitForSeconds(holdDuration);

        // 5. 검정 -> 원래 자리로 복귀
        yield return FadeOutRoutine();

        hasCurrentShot = false;
        RestoreOriginalXRTransform();

        if (!isDebugPlay && teleporterCutscene != null)
        {
            yield return StartCoroutine(
                teleporterCutscene.PlayInSequenceRoutine());
        }

        resonance.Restore();
        SetRemoteAvatarsVisible(true);
        SetTutorialCanvasVisible(true);

        if (lockLocomotion && hardwareRig != null)
            hardwareRig.SetLocomotionLocked(false);

        if (isDebugPlay || teleporterCutscene == null)
        {
            yield return null;
            yield return FadeInRoutine();
        }

        isPlaying = false;
        isDebugPlay = false;

        if (!ReBloom.Cutscenes.CutscenePreviewContext.IsActive) onCutsceneFinished?.Invoke();
    }

    /// <summary>
    /// shotCamera → endPoint 이동 방향(XZ 평면 투영)을 컷씬의 기본 정면 Yaw(도)로 계산한다.
    /// 이동 방향이 유효하지 않으면(endPoint 없음, 이동 거리가 거의 0 등) shotCamera 자신의
    /// 방향을 그대로 쓴다. HMD 보정은 이 값 위에 ApplyShotTransform()에서 적용된다.
    /// </summary>
    private float ComputeFrontYaw(Vector3 startPosition)
    {
        Quaternion fallbackRotation = shotCamera.transform.rotation;

        if (!useMovementDirectionAsFrontYaw || endPoint == null)
            return FallbackYaw(fallbackRotation);

        Vector3 movement = Vector3.ProjectOnPlane(
            endPoint.position - startPosition, Vector3.up);

        if (movement.sqrMagnitude < 0.0001f)
            return FallbackYaw(fallbackRotation);

        return Quaternion.LookRotation(movement.normalized, Vector3.up).eulerAngles.y;
    }

    private static float FallbackYaw(Quaternion shotRotation)
    {
        Vector3 forward = Vector3.ProjectOnPlane(shotRotation * Vector3.forward, Vector3.up);
        return forward.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(forward.normalized, Vector3.up).eulerAngles.y
            : shotRotation.eulerAngles.y;
    }

    /// <summary>원본 회전의 Pitch/Roll은 유지하고 Yaw만 지정한 값으로 바꾼다.</summary>
    private static Quaternion ApplyYaw(Quaternion original, float yawDegrees)
    {
        Vector3 euler = original.eulerAngles;
        return Quaternion.Euler(euler.x, yawDegrees, euler.z);
    }

    private void FireShotStarted()
    {
        if (shotStartedFired)
            return;
        shotStartedFired = true;
        ReBloom.Cutscenes.CutscenePreviewContext.InvokeRiverVisuals(onShotStarted);
    }

private void ApplyShotTransform()
    {
        if (previewMode)
        {
            // 미리보기: 카메라를 컷 위치에 그대로 둔다
            if (previewCamera != null)
            {
                if (!previewCamera.gameObject.activeSelf)
                    previewCamera.gameObject.SetActive(true);
                previewCamera.transform.SetPositionAndRotation(currentShotPosition, currentShotRotation);
            }
            return;
        }

        if (xrOrigin == null || xrHead == null)
            return;

        if (followPitch)
            xrOrigin.rotation = currentShotRotation;
        else if (followYaw)
            xrOrigin.rotation = hmdYawAlignment.AlignOriginYaw(currentShotRotation);

        // 실제 HMD 위치를 컷씬 카메라 위치에 맞춘다
        xrOrigin.position += currentShotPosition - xrHead.position;
    }

    private void SetCurrentShotTransform(Vector3 position, Quaternion rotation)
    {
        currentShotPosition = position;
        currentShotRotation = rotation;
        hasCurrentShot = true;
        ApplyShotTransform();
    }

    private void SaveOriginalXRTransform()
    {
        if (xrOrigin == null || originalXRTransformSaved)
            return;
        originalXROriginPosition = xrOrigin.position;
        originalXROriginRotation = xrOrigin.rotation;
        originalXRTransformSaved = true;
    }

private void RestoreOriginalXRTransform()
    {
        // 미리보기 카메라는 컷씬이 끝나면 끈다 (원래 Game 뷰로 복귀)
        if (previewCamera != null)
            previewCamera.gameObject.SetActive(false);

        if (xrOrigin == null || !originalXRTransformSaved)
            return;
        xrOrigin.position = originalXROriginPosition;
        xrOrigin.rotation = originalXROriginRotation;
        originalXRTransformSaved = false;
    }

private IEnumerator FadeOutRoutine()
    {
        if (screenFade != null)
            yield return StartCoroutine(screenFade.FadeOut(fadeDuration));
        else if (previewFade != null)
            yield return PreviewFadeRoutine(1f);
    }

private IEnumerator FadeInRoutine()
    {
        if (screenFade != null)
            yield return StartCoroutine(screenFade.FadeIn(fadeDuration));
        else if (previewFade != null)
            yield return PreviewFadeRoutine(0f);
    }

    private void SetRemoteAvatarsVisible(bool visible)
    {
        if (!hideRemoteAvatars)
            return;
        foreach (NetworkPlayer player in NetworkPlayer.All)
        {
            if (player != null && !player.IsLocalNetworkRig)
                player.SetAvatarVisible(visible);
        }
    }

    private void SetTutorialCanvasVisible(bool visible)
    {
        if (hideTutorialCanvas && hardwareRig != null)
            hardwareRig.SetTutorialCanvasVisible(visible);
    }

    private void OnDisable()
    {
        StopAllCoroutines();

        if (!isPlaying)
            return;

        // 컷씬 도중 꺼지면 원래 상태로 되돌리고, 물은 반드시 차오르게 한다
        isPlaying = false;
        hasCurrentShot = false;
        RestoreOriginalXRTransform();
        resonance.Restore();
        SetRemoteAvatarsVisible(true);
        SetTutorialCanvasVisible(true);
        if (lockLocomotion && hardwareRig != null)
            hardwareRig.SetLocomotionLocked(false);
        FireShotStarted();
        if (previewFade != null)
            previewFade.alpha = 0f;

    }


// ── 테스트용 ────────────────────────────────────────────────────────

    [ContextMenu("물길 컷씬 재생")]
    private void DebugPlay()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("[Stage3RiverCutscene] 컷씬은 Play 모드에서만 재생됩니다.", this);
            return;
        }

        if (isPlaying)
            return;

        if (!xrReady)
            StartPreviewWithoutXR();

        // 여러 번 확인할 수 있게 재생 기록을 지운다
        isDebugPlay = true;
        hasPlayed = false;
        shotStartedFired = false;
        Play();
    }

    private void StartPreviewWithoutXR()
    {
        if (previewCamera == null)
        {
            var cameraObject = new GameObject("RiverCutscenePreviewCamera");
            previewCamera = cameraObject.AddComponent<Camera>();
            previewCamera.depth = 100f;   // 씬에 다른 카메라가 있어도 위에 그린다
            if (shotCamera != null)
                previewCamera.fieldOfView = shotCamera.Lens.FieldOfView;

            // AudioListener는 보통 XR 카메라에 붙어 있다. 없으면 미리보기 카메라에 단다.
            if (FindFirstObjectByType<AudioListener>() == null)
                cameraObject.AddComponent<AudioListener>();

            cameraObject.SetActive(false);   // 컷 위치로 옮긴 뒤 켠다
        }

        CreatePreviewFade();

        previewMode = true;
        xrReady = true;
        pendingPlay = false;

        Debug.LogWarning("[Stage3RiverCutscene] XR Origin이 없어 Game 뷰 미리보기로 재생합니다. " +
                         "헤드셋 위치 이동은 빠지고, 페이드는 화면 덮개로 대신합니다.", this);
    }

    // 미리보기용 검은 화면 덮개. VR의 ScreenFade 대신 쓴다.
    private void CreatePreviewFade()
    {
        if (previewFade != null)
            return;

        var canvasObject = new GameObject("RiverCutscenePreviewFade", typeof(Canvas), typeof(CanvasGroup));
        canvasObject.transform.SetParent(transform, false);

        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue;

        var black = new GameObject("Black", typeof(RectTransform), typeof(Image));
        black.transform.SetParent(canvasObject.transform, false);
        var rect = (RectTransform)black.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        Image image = black.GetComponent<Image>();
        image.color = Color.black;
        image.raycastTarget = false;

        previewFade = canvasObject.GetComponent<CanvasGroup>();
        previewFade.alpha = 0f;
        previewFade.blocksRaycasts = false;
        previewFade.interactable = false;
    }

    private IEnumerator PreviewFadeRoutine(float targetAlpha)
    {
        float startAlpha = previewFade.alpha;
        if (fadeDuration <= 0f)
        {
            previewFade.alpha = targetAlpha;
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.deltaTime;
            previewFade.alpha = Mathf.Lerp(startAlpha, targetAlpha, elapsed / fadeDuration);
            yield return null;
        }
        previewFade.alpha = targetAlpha;
    }

    private void OnDestroy()
    {
        if (previewCamera != null)
            Destroy(previewCamera.gameObject);
    }
}
