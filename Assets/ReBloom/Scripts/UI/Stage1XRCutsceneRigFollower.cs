using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Playables;

public class Stage1XRCutsceneRigFollower : MonoBehaviour
{
    [Header("Cutscene")]
    [SerializeField]
    private PlayableDirector playableDirector;

    [Tooltip("Cinemachine Brain이 움직이는 Stage1CutsceneCamera")]
    [SerializeField]
    private Transform cutsceneCamera;

    [Tooltip("컷씬 전용 Cinemachine 가상 카메라(CM_Stage1_Breaker/Train/City). " +
        "평상시 비활성화해 두고 컷씬 재생 중에만 켜서, Main Camera(AudioListener 포함)가 " +
        "컷씬이 끝난 뒤에도 이 가상 카메라 위치에 고정되는 문제를 막는다.")]
    [SerializeField]
    private Behaviour[] cutsceneOnlyVirtualCameras;

    [Header("Runtime XR - 자동 연결")]
    [SerializeField]
    private Transform xrOrigin;

    [SerializeField]
    private Transform xrHead;

    // 컷씬 시작 시 실제 HMD 수평 방향을 한 번 캡처해 재생 내내 유지한다.
    private readonly ReBloom.Cutscenes.HmdYawAlignment hmdYawAlignment =
        new ReBloom.Cutscenes.HmdYawAlignment();

    [Header("Follow Settings")]
    [SerializeField]
    private bool followPosition = true;

    [SerializeField]
    private bool followYaw = true;

    [Header("Cutscene Black Fade - 60fps 기준")]
    [Tooltip("컷씬 시작/종료 시 검정 Fade에 사용할 프레임 수")]
    [SerializeField]
    private int cutsceneFadeFrames = 60;

    [Header("Restore Flash - 60fps 기준")]
    [Tooltip("흰색 플래시가 가장 밝아지는 프레임")]
    [SerializeField]
    private int flashPeakFrame = 230;

    [Tooltip("플래시가 밝아지는 데 걸리는 프레임")]
    [SerializeField]
    private int flashFadeInFrames = 40;

    [Tooltip("플래시가 사라지는 데 걸리는 프레임")]
    [SerializeField]
    private int flashFadeOutFrames = 50;

    [SerializeField]
    private float timelineFrameRate = 60f;

    [Header("Debug")]
    [SerializeField]
    private bool xrReady;

    [SerializeField]
    private bool cutsceneActive;

    [SerializeField]
    private bool flashPlayed;

    [SerializeField]
    private bool waitingForCutsceneStart;

    [SerializeField]
    private bool finishingCutscene;

    [SerializeField]
    private bool endFadeStarted;

    [SerializeField]
    private bool endFadeCompleted;

    private Camera runtimeCamera;

    // =================================================
    // Screen Fade
    // =================================================

    private ScreenFade screenFade;

    private Coroutine endFadeCoroutine;

    // =================================================
    // Player Position Restore
    // =================================================

    private Vector3 originalXROriginPosition;
    private Quaternion originalXROriginRotation;

    private bool originalXRTransformSaved;

    // =================================================
    // Restore Flash
    // =================================================

    private CanvasGroup restoreFlashCanvasGroup;
    private Coroutine flashCoroutine;

    // =================================================
    // Resonance
    // =================================================

    private ResonanceController resonanceController;

    private FieldInfo constraintEnabledField;
    private FieldInfo fogField;
    private FieldInfo volumeField;

    private bool originalConstraintEnabled;
    private bool resonanceStateSaved;

    // =================================================
    // Event
    // =================================================

    public event Action CutsceneFinished;

    // =================================================
    // Start
    // =================================================

    private IEnumerator Start()
    {
        if (playableDirector != null)
        {
            playableDirector.played +=
                OnDirectorPlayed;

            playableDirector.stopped +=
                OnDirectorStopped;
        }
        else
        {
            Debug.LogError(
                "[Stage1XRCutsceneRigFollower] " +
                "PlayableDirector가 연결되지 않았습니다.",
                this);
        }

        if (cutsceneCamera == null)
        {
            Debug.LogError(
                "[Stage1XRCutsceneRigFollower] " +
                "Stage1CutsceneCamera가 연결되지 않았습니다.",
                this);
        }

        ResolveResonanceController();

        // XR Main Camera가 생성될 때까지 대기
        while (runtimeCamera == null)
        {
            runtimeCamera = Camera.main;
            yield return null;
        }

        xrHead = runtimeCamera.transform;

        // =================================================
        // XR Origin 찾기
        // =================================================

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
                "[Stage1XRCutsceneRigFollower] " +
                "XR Origin을 찾지 못했습니다.",
                this);

            yield break;
        }

        // =================================================
        // Restore Flash 찾기
        // =================================================

        ResolveFlash();

        // =================================================
        // 기존 ScreenFade 찾기
        // =================================================

        screenFade =
            runtimeCamera.GetComponentInChildren
                <ScreenFade>(true);

        if (screenFade == null)
        {
            Debug.LogWarning(
                "[Stage1XRCutsceneRigFollower] " +
                "ScreenFade를 찾지 못했습니다.",
                this);
        }

        xrReady = true;

        Debug.Log(
            $"[Stage1XRCutsceneRigFollower] XR 연결 완료 - " +
            $"Origin: {xrOrigin.name}, " +
            $"Head: {xrHead.name}",
            this);
    }

    // =================================================
    // Update
    // =================================================

    private void LateUpdate()
    {
        if (!cutsceneActive ||
            !xrReady)
        {
            return;
        }

        FollowCutsceneCamera();

        CheckRestoreFlash();

        // Timeline 마지막 부분에서
        // 미리 검정 Fade 시작
        CheckEndFade();
    }

    // =================================================
    // XR Position Save / Restore
    // =================================================

    private void SaveOriginalXRTransform()
    {
        if (xrOrigin == null ||
            originalXRTransformSaved)
        {
            return;
        }

        originalXROriginPosition =
            xrOrigin.position;

        originalXROriginRotation =
            xrOrigin.rotation;

        originalXRTransformSaved = true;

        Debug.Log(
            "[Stage1XRCutsceneRigFollower] " +
            "컷씬 시작 위치 저장",
            this);
    }

    private void RestoreOriginalXRTransform()
    {
        if (xrOrigin == null ||
            !originalXRTransformSaved)
        {
            return;
        }

        xrOrigin.position =
            originalXROriginPosition;

        xrOrigin.rotation =
            originalXROriginRotation;

        originalXRTransformSaved = false;

        Debug.Log(
            "[Stage1XRCutsceneRigFollower] " +
            "컷씬 시작 위치로 복귀",
            this);
    }


    // =================================================
    // Cutscene UI / Avatar
    //
    // 컷씬 동안 XR Origin을 컷씬 카메라로 순간이동시키므로
    // 두 플레이어가 같은 지점에 겹친다. 상대 아바타를 숨긴다.
    // 손에 붙은 튜토리얼 패널도 시야에서 치운다.
    // =================================================

    [Header("Cutscene UI / Avatar")]
    [Tooltip("컷씬 동안 왼손 컨트롤러의 TutorialCanvas를 숨긴다.")]
    [SerializeField]
    private bool hideTutorialCanvas = true;

    [Tooltip("컷씬 동안 상대 플레이어의 아바타를 숨긴다.")]
    [SerializeField]
    private bool hideRemoteAvatars = true;

    private HardwareRig hardwareRig;

    private bool cutsceneUIHidden;

    private void SetCutsceneUIHidden(bool hidden)
    {
        if (cutsceneUIHidden == hidden)
            return;

        cutsceneUIHidden = hidden;

        if (hideTutorialCanvas)
        {
            if (hardwareRig == null)
                hardwareRig = FindFirstObjectByType<HardwareRig>();

            if (hardwareRig != null)
                hardwareRig.SetTutorialCanvasVisible(!hidden);
        }

        if (!hideRemoteAvatars)
            return;

        foreach (NetworkPlayer player in NetworkPlayer.All)
        {
            if (player == null || player.IsLocalNetworkRig)
                continue;

            player.SetAvatarVisible(!hidden);
        }
    }


    // =================================================
    // Cutscene-only Virtual Cameras
    //
    // CM_Stage1_Breaker/Train/City는 Stage1 엔딩 컷씬 전용
    // Cinemachine 가상 카메라다. 평소에 켜져 있으면 Main Camera의
    // CinemachineBrain이 컷씬이 재생되지도 않았는데 이 가상 카메라
    // 위치로 Live 전환해 버려서, 실제 플레이어가 어디로 이동하든
    // 카메라(및 AudioListener)가 그 자리에 고정되는 문제가 생긴다.
    // 컷씬 재생 구간에서만 켜고 끝나면 즉시 끈다.
    // =================================================

    private void SetCutsceneOnlyVirtualCamerasEnabled(bool enabled)
    {
        if (cutsceneOnlyVirtualCameras == null)
            return;

        foreach (Behaviour vcam in cutsceneOnlyVirtualCameras)
        {
            if (vcam != null)
                vcam.enabled = enabled;
        }
    }

    // =================================================
    // Cinemachine -> XR Rig
    // =================================================

    private void FollowCutsceneCamera()
    {
        if (cutsceneCamera == null ||
            xrOrigin == null ||
            xrHead == null)
        {
            return;
        }

        // Cinemachine Camera의 Yaw 적용 - 실제 HMD 수평 방향 기준으로 보정한다.
        if (followYaw)
        {
            xrOrigin.rotation =
                hmdYawAlignment.AlignOriginYaw(
                    cutsceneCamera.rotation);
        }

        // 실제 HMD 위치를
        // Cinemachine Camera 위치에 맞춤
        if (followPosition)
        {
            Vector3 positionOffset =
                cutsceneCamera.position -
                xrHead.position;

            xrOrigin.position +=
                positionOffset;
        }
    }

    // =================================================
    // Restore Flash
    // =================================================

    private void ResolveFlash()
    {
        if (runtimeCamera == null)
            return;

        CanvasGroup[] canvasGroups =
            runtimeCamera.GetComponentsInChildren
                <CanvasGroup>(true);

        foreach (CanvasGroup group in canvasGroups)
        {
            if (group.gameObject.name ==
                "Stage1RestoreFlash")
            {
                restoreFlashCanvasGroup =
                    group;

                break;
            }
        }

        if (restoreFlashCanvasGroup == null)
        {
            Debug.LogWarning(
                "[Stage1XRCutsceneRigFollower] " +
                "Stage1RestoreFlash CanvasGroup을 " +
                "찾지 못했습니다.",
                this);

            return;
        }

        restoreFlashCanvasGroup.alpha = 0f;

        Debug.Log(
            "[Stage1XRCutsceneRigFollower] " +
            "Stage1 Restore Flash 연결 완료",
            this);
    }

    private void CheckRestoreFlash()
    {
        if (flashPlayed ||
            restoreFlashCanvasGroup == null ||
            playableDirector == null)
        {
            return;
        }

        double currentFrame =
            playableDirector.time *
            timelineFrameRate;

        int flashStartFrame =
            flashPeakFrame -
            flashFadeInFrames;

        if (currentFrame >=
            flashStartFrame)
        {
            flashPlayed = true;

            if (flashCoroutine != null)
            {
                StopCoroutine(
                    flashCoroutine);
            }

            flashCoroutine =
                StartCoroutine(
                    PlayRestoreFlash());
        }
    }

    private IEnumerator PlayRestoreFlash()
    {
        float fadeInDuration =
            flashFadeInFrames /
            timelineFrameRate;

        float fadeOutDuration =
            flashFadeOutFrames /
            timelineFrameRate;

        // =================================================
        // 투명 -> 흰색
        // =================================================

        float elapsed = 0f;

        while (elapsed <
               fadeInDuration)
        {
            elapsed +=
                Time.deltaTime;

            float t =
                Mathf.Clamp01(
                    elapsed /
                    fadeInDuration);

            restoreFlashCanvasGroup.alpha =
                Mathf.Lerp(
                    0f,
                    1f,
                    t);

            yield return null;
        }

        restoreFlashCanvasGroup.alpha = 1f;

        // =================================================
        // 흰색 -> 투명
        // =================================================

        elapsed = 0f;

        while (elapsed <
               fadeOutDuration)
        {
            elapsed +=
                Time.deltaTime;

            float t =
                Mathf.Clamp01(
                    elapsed /
                    fadeOutDuration);

            restoreFlashCanvasGroup.alpha =
                Mathf.Lerp(
                    1f,
                    0f,
                    t);

            yield return null;
        }

        restoreFlashCanvasGroup.alpha = 0f;

        flashCoroutine = null;
    }

    private void StopFlash()
    {
        if (flashCoroutine != null)
        {
            StopCoroutine(
                flashCoroutine);

            flashCoroutine = null;
        }

        if (restoreFlashCanvasGroup != null)
        {
            restoreFlashCanvasGroup.alpha = 0f;
        }
    }

    // =================================================
    // End Fade Detection
    // =================================================

    private void CheckEndFade()
    {
        if (endFadeStarted ||
            playableDirector == null ||
            screenFade == null)
        {
            return;
        }

        double currentFrame =
            playableDirector.time *
            timelineFrameRate;

        double totalFrames =
            playableDirector.duration *
            timelineFrameRate;

        double fadeStartFrame =
            totalFrames -
            cutsceneFadeFrames;

        // Timeline 종료 N프레임 전부터
        // 검정 Fade 시작
        if (currentFrame >=
            fadeStartFrame)
        {
            endFadeStarted = true;
            endFadeCompleted = false;

            endFadeCoroutine =
                StartCoroutine(
                    EndFadeBeforeTimelineFinish());
        }
    }

    private IEnumerator EndFadeBeforeTimelineFinish()
    {
        float fadeDuration =
            cutsceneFadeFrames /
            timelineFrameRate;

        // Timeline이 계속 재생되는 동안
        // 화면만 점점 검게 만든다.
        yield return StartCoroutine(
            screenFade.FadeOut(
                fadeDuration));

        // 정상적인 경우 여기서
        // Timeline도 거의 마지막 프레임에 도달
        endFadeCompleted = true;

        endFadeCoroutine = null;
    }

    // =================================================
    // Cutscene Start
    // =================================================

    public void PlayCutscene()
    {
        if (playableDirector == null ||
            !xrReady ||
            cutsceneActive ||
            waitingForCutsceneStart ||
            finishingCutscene)
        {
            return;
        }

        StartCoroutine(
            StartCutsceneWithFade());
    }

    private IEnumerator StartCutsceneWithFade()
    {
        SetCutsceneUIHidden(true);
        waitingForCutsceneStart = true;

        // =================================================
        // 1. 현재 플레이어 위치 저장
        // =================================================

        SaveOriginalXRTransform();
        hmdYawAlignment.Capture(xrHead);

        float fadeDuration =
            cutsceneFadeFrames /
            timelineFrameRate;

        // =================================================
        // 2. 게임 화면 -> 검정
        // =================================================

        if (screenFade != null)
        {
            yield return StartCoroutine(
                screenFade.FadeOut(
                    fadeDuration));
        }

        // =================================================
        // 3. 검은 상태에서 Resonance 제거
        // =================================================

        DisableResonanceConstraint();

        // Flash 초기화
        if (restoreFlashCanvasGroup == null)
        {
            ResolveFlash();
        }

        StopFlash();

        flashPlayed = false;

        // 종료 Fade 상태 초기화
        ResetEndFadeState();

        // =================================================
        // 4. Timeline 시작
        // =================================================

        playableDirector.time = 0;
        playableDirector.Play();

        // OnDirectorPlayed 실행 대기
        yield return null;

        // XR Rig가 첫 Cinemachine 위치로 이동할 시간 확보
        yield return new WaitForEndOfFrame();

        // =================================================
        // 5. 검정 -> 컷씬 화면
        // =================================================

        if (screenFade != null)
        {
            yield return StartCoroutine(
                screenFade.FadeIn(
                    fadeDuration));
        }

        waitingForCutsceneStart = false;

        Debug.Log(
            "[Stage1XRCutsceneRigFollower] " +
            "컷씬 시작 Fade 완료",
            this);
    }

    // =================================================
    // Timeline Played
    // =================================================

    private void OnDirectorPlayed(
        PlayableDirector director)
    {
        if (!xrReady)
        {
            Debug.LogWarning(
                "[Stage1XRCutsceneRigFollower] " +
                "XR Rig가 아직 준비되지 않았습니다.",
                this);

            return;
        }

        // 수동 Timeline Play에도 대응
        if (!originalXRTransformSaved)
        {
            SaveOriginalXRTransform();
            hmdYawAlignment.Capture(xrHead);
        }

        DisableResonanceConstraint();

        if (restoreFlashCanvasGroup == null)
        {
            ResolveFlash();
        }

        StopFlash();

        flashPlayed = false;

        ResetEndFadeState();

        SetCutsceneUIHidden(true);
        SetCutsceneOnlyVirtualCamerasEnabled(true);
        cutsceneActive = true;

        Debug.Log(
            "[Stage1XRCutsceneRigFollower] " +
            "실시간 VR 컷씬 시작",
            this);
    }

    // =================================================
    // Timeline Stop
    // =================================================

    private void OnDirectorStopped(
        PlayableDirector director)
    {
        if (finishingCutscene)
            return;

        cutsceneActive = false;

        StartCoroutine(
            FinishCutsceneWithFade());
    }

    // =================================================
    // Cutscene End
    // =================================================

    private IEnumerator FinishCutsceneWithFade()
    {
        finishingCutscene = true;

        float fadeDuration =
            cutsceneFadeFrames /
            timelineFrameRate;

        // =================================================
        // 1. 정상 종료
        //
        // Timeline 마지막 N프레임 동안
        // 이미 FadeOut이 진행되고 있음.
        // =================================================

        if (endFadeStarted)
        {
            // Timeline이 아주 조금 먼저 끝난 경우
            // Fade가 완전히 검정이 될 때까지 기다림
            while (!endFadeCompleted)
            {
                yield return null;
            }
        }
        else
        {
            // =================================================
            // Timeline을 중간에 Stop한 경우 등의 안전장치
            // =================================================

            if (screenFade != null)
            {
                yield return StartCoroutine(
                    screenFade.FadeOut(
                        fadeDuration));
            }
        }

        // =================================================
        // 2. 이제 화면은 완전 검정
        // =================================================

        StopFlash();

        // =================================================
        // 2-1. 컷씬 전용 가상 카메라 끄기
        //
        // Main Camera(AudioListener)가 다시 실제 XR 헤드
        // 트래킹으로 돌아오도록, Cinemachine이 이 카메라들을
        // Live로 잡지 못하게 즉시 비활성화한다.
        // =================================================

        SetCutsceneOnlyVirtualCamerasEnabled(false);

        // =================================================
        // 3. 원래 플레이어 위치 복귀
        // =================================================

        RestoreOriginalXRTransform();

        // =================================================
        // 4. Resonance 원래 상태 복구
        // =================================================

        RestoreResonanceConstraint();

        // 위치/효과 적용 시간 확보
        yield return null;

        // =================================================
        // 컷씬용 UI/아바타 숨김 해제
        // =================================================

        SetCutsceneUIHidden(false);

        // =================================================
        // 5. 검정 -> 원래 게임 화면
        // =================================================

        if (screenFade != null)
        {
            yield return StartCoroutine(
                screenFade.FadeIn(
                    fadeDuration));
        }

        // =================================================
        // 6. 종료 상태 정리
        // =================================================

        ResetEndFadeState();

        finishingCutscene = false;
        waitingForCutsceneStart = false;

        Debug.Log(
            "[Stage1XRCutsceneRigFollower] " +
            "컷씬 종료 Fade 및 위치 복귀 완료",
            this);

        // 로컬 컷씬 처리가 완전히 끝난 뒤
        // LeverMissionManager에게 완료 보고
        if (!ReBloom.Cutscenes.CutscenePreviewContext.IsActive) CutsceneFinished?.Invoke();
    }

    // =================================================
    // End Fade Reset
    // =================================================

    private void ResetEndFadeState()
    {
        if (endFadeCoroutine != null)
        {
            StopCoroutine(
                endFadeCoroutine);

            endFadeCoroutine = null;
        }

        endFadeStarted = false;
        endFadeCompleted = false;
    }

    // =================================================
    // Resonance
    // =================================================

    private void ResolveResonanceController()
    {
        if (resonanceController != null)
            return;

        resonanceController =
            FindFirstObjectByType
                <ResonanceController>();

        if (resonanceController == null)
        {
            Debug.LogWarning(
                "[Stage1XRCutsceneRigFollower] " +
                "ResonanceController를 찾지 못했습니다.",
                this);

            return;
        }

        BindingFlags flags =
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic;

        constraintEnabledField =
            typeof(ResonanceController)
                .GetField(
                    "constraintEnabled",
                    flags);

        fogField =
            typeof(ResonanceController)
                .GetField(
                    "fog",
                    flags);

        volumeField =
            typeof(ResonanceController)
                .GetField(
                    "volume",
                    flags);
    }

    private void DisableResonanceConstraint()
    {
        ResolveResonanceController();

        if (resonanceController == null ||
            constraintEnabledField == null)
        {
            return;
        }

        if (!resonanceStateSaved)
        {
            originalConstraintEnabled =
                (bool)
                constraintEnabledField
                    .GetValue(
                        resonanceController);

            resonanceStateSaved = true;
        }

        // Constraint OFF
        constraintEnabledField.SetValue(
            resonanceController,
            false);

        BindingFlags flags =
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic;

        // =================================================
        // Fog 제거
        // =================================================

        object fog =
            fogField?.GetValue(
                resonanceController);

        if (fog != null)
        {
            MethodInfo applyMethod =
                fog.GetType()
                    .GetMethod(
                        "Apply",
                        flags);

            applyMethod?.Invoke(
                fog,
                new object[] { 0f });
        }

        // =================================================
        // Post Processing 완화
        // =================================================

        object volume =
            volumeField?.GetValue(
                resonanceController);

        if (volume != null)
        {
            MethodInfo snapMethod =
                volume.GetType()
                    .GetMethod(
                        "Snap",
                        flags);

            snapMethod?.Invoke(
                volume,
                new object[] { true });

            MethodInfo postFxMethod =
                volume.GetType()
                    .GetMethod(
                        "ApplyPostFx",
                        flags);

            postFxMethod?.Invoke(
                volume,
                new object[] { true });
        }
    }

    private void RestoreResonanceConstraint()
    {
        if (resonanceController == null ||
            constraintEnabledField == null ||
            !resonanceStateSaved)
        {
            return;
        }

        BindingFlags flags =
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic;

        constraintEnabledField.SetValue(
            resonanceController,
            originalConstraintEnabled);

        MethodInfo applyEffectsMethod =
            typeof(ResonanceController)
                .GetMethod(
                    "ApplyConstraintEffects",
                    flags);

        applyEffectsMethod?.Invoke(
            resonanceController,
            null);

        resonanceStateSaved = false;
    }

    // =================================================
    // Manual Stop
    // =================================================

    public void StopCutscene()
    {
        if (playableDirector == null)
            return;

        playableDirector.Stop();
    }

    // =================================================
    // State
    // =================================================

    public bool IsReady =>
        xrReady;

    public bool IsPlaying =>
        cutsceneActive ||
        waitingForCutsceneStart ||
        finishingCutscene;

    // =================================================
    // Safety
    // =================================================

    private void OnDisable()
    {
        cutsceneActive = false;
        waitingForCutsceneStart = false;
        finishingCutscene = false;

        StopAllCoroutines();

        flashCoroutine = null;
        endFadeCoroutine = null;

        if (restoreFlashCanvasGroup != null)
        {
            restoreFlashCanvasGroup.alpha = 0f;
        }

        endFadeStarted = false;
        endFadeCompleted = false;

        SetCutsceneOnlyVirtualCamerasEnabled(false);
        RestoreOriginalXRTransform();
        RestoreResonanceConstraint();
        SetCutsceneUIHidden(false);
    }

    private void OnDestroy()
    {
        if (playableDirector != null)
        {
            playableDirector.played -=
                OnDirectorPlayed;

            playableDirector.stopped -=
                OnDirectorStopped;
        }

        StopFlash();
        ResetEndFadeState();

        SetCutsceneOnlyVirtualCamerasEnabled(false);
        RestoreOriginalXRTransform();
        RestoreResonanceConstraint();
        SetCutsceneUIHidden(false);
    }
}
