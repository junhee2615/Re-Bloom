using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering;
using UnityEngine.XR;

/// <summary>실제 게임 출력 카메라를 전환한다. 물리 HMD/네트워크 아바타는 이동시키지 않는다.</summary>
public sealed class RootDiscoveryCutscene : MonoBehaviour
{
    [SerializeField] private Camera shotCamera;
    [SerializeField] private Transform shotEnd;
    [SerializeField] private GameObject missionCanvas;
    [Tooltip(
        "UI 패널과 함께 보여줄 기준점(예: 첫 번째 뿌리). 비워두면 패널만 바라본다. " +
        "패널 중심과 이 지점의 중점을 LookAt 대상으로 써서 둘 다 프레임 안에 들어오게 한다.")]
    [SerializeField] private Transform rootFocus;
    [Header("동적 이동 (시작 전 대기는 RootMissionManager의 Guidance Start Delay)")]
    [SerializeField, Min(0.1f)] private float preferredTravelDuration = 6.5f;
    [SerializeField, Min(0.01f)] private float maxMovementSpeed = 9f;
    [SerializeField, Min(0.01f)] private float maxRotationSpeed = 60f;
    [SerializeField, Min(0f)] private float finalHoldDuration = 2f;
    [SerializeField, Min(0f)] private float returnFadeDuration = 0.4f;
    [SerializeField, Min(0f)] private float cameraResolveTimeout = 5f;
    [Header("경량 장애물 검사")]
    [SerializeField] private LayerMask obstacleLayers = ~0;
    [SerializeField, Min(0.01f)] private float collisionRadius = 0.12f;
    [SerializeField, Min(0f)] private float collisionSkin = 0.03f;
    [SerializeField, Min(0f)] private float fadeDuration = 0.25f;
    [SerializeField] private ScreenFade fadePrefab;
    [SerializeField] private RootDiscoveryPath pathPlanner;
    public event Action TravelFinished;
    public bool IsPlaying { get; private set; }
    public bool IsTravelling { get; private set; }
    public Camera ResolvedLocalCamera { get; private set; }
    public Vector3 CapturedStartPosition { get; private set; }
    public Quaternion CapturedStartRotation { get; private set; }
    public Quaternion CutsceneStartRotation { get; private set; }
    public float ComputedTravelDuration { get; private set; }
    public string LastFallbackReason { get; private set; }
    public bool StereoCalibrated { get; private set; }
    public int StereoEyeCount { get; private set; }
    public float StereoPositionError { get; private set; }
    public float StereoRotationError { get; private set; }
    private readonly Collider[] overlaps = new Collider[24];
    private readonly RaycastHit[] hits = new RaycastHit[24];
    private Terrain[] terrains = Array.Empty<Terrain>();
    private HardwareRig rig;
    private bool wasLocked, canvasWasActive;
    private ScreenFade fade;
    private bool ownsFade, outputActive, headWasEnabled, tutorialWasHidden;
    private string headTag, shotTag;
    private Canvas fadeCanvas;
    private Transform fadeParent;
    private Vector3 fadePosition, fadeScale;
    private Quaternion fadeRotation;
    private Camera fadeWorldCamera;
    private Vector3 shotPosition;
    private Quaternion shotRotation;
    private float originalFov, originalNear, originalFar, originalDepth;
    private int originalDisplay;
    private Rect originalRect;
    private UniversalAdditionalCameraData shotData;
    private bool originalXRRendering;
    private Renderer[] localRenderers;
    private bool[] rendererStates;
    private readonly ResonanceCutsceneOverride visualOverride = new ResonanceCutsceneOverride();
    private readonly List<Camera> suspendedObservers = new List<Camera>();
    private Vector3 cameraPosition;
    private Quaternion cameraRotation;
    private bool cameraWasEnabled;
    private RenderTexture originalTarget;
    private int originalCullingMask;
    private CanvasGroup missionGroup;
    private bool originalInteractable, originalBlocks;
    private bool captured, cancelled;
    private readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();
    private XRDisplaySubsystem xrDisplay;
    private bool pathPrepared;

    private bool TryEyes(Camera camera, out Matrix4x4 left, out Matrix4x4 right, out int count)
    {
        left = right = Matrix4x4.identity; count = 0;
        if (xrDisplay == null || !xrDisplay.running) return false;
        try
        {
            for (int p = 0; p < xrDisplay.GetRenderPassCount() && count < 2; p++)
            {
                xrDisplay.GetRenderPass(p, out var pass);
                for (int eye = 0; eye < pass.GetRenderParameterCount() && count < 2; eye++)
                {
                    pass.GetRenderParameter(camera, eye, out var parameter);
                    if (count++ == 0) left = parameter.view.inverse; else right = parameter.view.inverse;
                }
            }
        }
        catch (InvalidOperationException) { return false; }
        catch (ArgumentException) { return false; }
        if (count == 1) right = left;
        return count > 0;
    }

    private static Pose EyePose(Matrix4x4 eyeWorld)
    {
        // XR view inverse의 -Z 전방을 Unity Pose의 +Z 전방으로 변환한다.
        return new Pose(eyeWorld.GetColumn(3), Quaternion.LookRotation(-eyeWorld.GetColumn(2), eyeWorld.GetColumn(1)));
    }

    private static Pose EyeCenter(Matrix4x4 left, Matrix4x4 right)
    {
        Pose a = EyePose(left), b = EyePose(right);
        return new Pose((a.position + b.position) * .5f, Quaternion.Slerp(a.rotation, b.rotation, .5f));
    }

    private static Matrix4x4 CorrectStereoCamera(Matrix4x4 cameraWorld, Matrix4x4 actualEyeWorld, Matrix4x4 desiredEyeWorld)
    {
        return desiredEyeWorld * actualEyeWorld.inverse * cameraWorld;
    }

    private bool IsPlayerCamera(Camera camera)
    {
        if (camera == null || camera == shotCamera || !camera.isActiveAndEnabled || camera.targetTexture != null)
            return false;
        if (camera.name.IndexOf("Observer", StringComparison.OrdinalIgnoreCase) >= 0 ||
            camera.name.IndexOf("Spectator", StringComparison.OrdinalIgnoreCase) >= 0) return false;
        NetworkPlayer owner = camera.GetComponentInParent<NetworkPlayer>();
        return owner == null || owner.IsLocalNetworkRig;
    }

    private Camera CameraFromRig(HardwareRig candidate)
    {
        if (candidate == null || !candidate.isActiveAndEnabled || candidate.headTransform == null) return null;
        NetworkPlayer owner = candidate.GetComponentInParent<NetworkPlayer>();
        if (owner != null && !owner.IsLocalNetworkRig) return null;
        foreach (Camera camera in candidate.headTransform.GetComponentsInChildren<Camera>())
            if (IsPlayerCamera(camera)) { rig = candidate; return camera; }
        return null;
    }

    private Camera ResolveLocalCamera()
    {
#if UNITY_EDITOR
        if (ReBloom.Cutscenes.CutscenePreviewContext.IsActive)
            return ReBloom.Cutscenes.CutscenePreviewContext.ViewerCamera;
#endif
        NetworkPlayer local = NetworkPlayer.LocalInstance;
        if (local != null) return CameraFromRig(local.HardwareRig);
        HardwareRig[] rigs = FindObjectsByType<HardwareRig>(FindObjectsSortMode.None);
        if (rigs.Length == 1) return CameraFromRig(rigs[0]);
        if (rigs.Length > 1) return null;
        if (NetworkManager.Instance != null && NetworkManager.Instance.Runner != null &&
            NetworkManager.Instance.Runner.IsRunning) return null;
        // 물리 리그가 없는 단독 에디터/데스크톱에서만 MainCamera로 대체한다.
        Camera main = Camera.main;
        return IsPlayerCamera(main) ? main : null;
    }

    private bool IsObstacle(Collider collider)
    {
        if (collider == null) return false;
        if (rig != null && collider.transform.IsChildOf(rig.transform)) return false;
        NetworkPlayer owner = collider.GetComponentInParent<NetworkPlayer>();
        return owner == null || !owner.IsLocalNetworkRig;
    }

    private bool PositionBlocked(Vector3 position)
    {
        if (pathPrepared && pathPlanner != null) return pathPlanner.PositionBlocked(position);
        foreach (Terrain terrain in terrains)
        {
            if (terrain == null || !terrain.isActiveAndEnabled || terrain.terrainData == null) continue;
            Vector3 local = position - terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            if (local.x >= 0f && local.x <= size.x && local.z >= 0f && local.z <= size.z &&
                position.y < terrain.SampleHeight(position) + terrain.transform.position.y + collisionRadius)
                return true;
        }
        int count = Physics.OverlapSphereNonAlloc(position, collisionRadius, overlaps,
            obstacleLayers, QueryTriggerInteraction.Ignore);
        if (count == overlaps.Length) return true;
        for (int i = 0; i < count; i++) if (IsObstacle(overlaps[i])) return true;
        return false;
    }

    private bool SegmentBlocked(Vector3 from, Vector3 to)
    {
        if (pathPrepared && pathPlanner != null) return pathPlanner.SegmentBlocked(from, to);
        Vector3 delta = to - from;
        if (PositionBlocked(from) || PositionBlocked(to)) return true;
        if (delta.sqrMagnitude < 0.00000001f) return false;
        int count = Physics.SphereCastNonAlloc(from, collisionRadius, delta.normalized, hits,
            delta.magnitude + collisionSkin, obstacleLayers, QueryTriggerInteraction.Ignore);
        if (count == hits.Length) return true;
        for (int i = 0; i < count; i++) if (IsObstacle(hits[i].collider)) return true;
        return false;
    }

    private IEnumerator Fade(bool toBlack, float seconds)
    {
        if (fade != null)
        {
            IEnumerator routine = toBlack ? fade.FadeOut(seconds) : fade.FadeIn(seconds);
            // 이 iterator는 외부 매니저가 실행하므로 Fade 내부에서도 취소를 확인한다.
            while (!cancelled && routine.MoveNext()) yield return routine.Current;
        }
    }

    private void LateUpdate() => ApplyOutputPose();

    private void BeforeCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        // URP는 이 콜백 이후 XRLayout.ReconfigurePass로 SDK의 양안 뷰/컬링을 다시 가져온다.
        if (camera == shotCamera) ApplyOutputPose();
    }

    private void ApplyOutputPose()
    {
        if (!outputActive || shotCamera == null || ResolvedLocalCamera == null) return;
        if (xrDisplay != null && xrDisplay.running) StereoCalibrated = false;
        // TrackedPoseDriver는 원래 HMD에서 계속 실행된다. 렌더링 시점만 추적 델타를 합성한다.
        // offset은 반드시 Yaw만 담아야 한다. shotRotation/CapturedStartRotation의 Pitch/Roll까지
        // 포함해 역변환하면(이전 버그), 캡처 시점에 플레이어가 아래를 보고 있었거나 Shot 자체에
        // Pitch가 있을 때 그 Pitch/Roll이 플레이어의 실시간 헤드 트래킹에 섞여 들어가
        // "앞을 보는데 바닥이 보이는" 증상과 위치 보정(아래 delta)의 높이 왜곡을 동시에 일으킨다.
        Quaternion offset = YawOnlyDelta(shotRotation, CapturedStartRotation);
        shotCamera.transform.SetPositionAndRotation(
            shotPosition + offset * (ResolvedLocalCamera.transform.position - CapturedStartPosition),
            offset * ResolvedLocalCamera.transform.rotation);
        Pose renderedPose = new Pose(shotCamera.transform.position, shotCamera.transform.rotation);
        if (TryEyes(ResolvedLocalCamera, out Matrix4x4 sourceLeft, out Matrix4x4 sourceRight, out int sourceCount))
        {
            // 실제 Quest에서는 이 스테레오 보정 경로가 최종 렌더링을 결정한다. 위와 동일한
            // Yaw-only offset으로 구성해야 하며, 여기서 다시 shotRotation/CapturedStartRotation의
            // 전체 회전을 쓰면 위의 수정이 무의미해진다(데스크톱 Preview는 TryEyes가 false라
            // 이 경로를 타지 않으므로 이 버그는 데스크톱에서 재현되지 않았다).
            Matrix4x4 delta = Matrix4x4.Translate(shotPosition) * Matrix4x4.Rotate(offset) *
                Matrix4x4.Translate(-CapturedStartPosition);
            Matrix4x4 desiredLeft = delta * sourceLeft, desiredRight = delta * sourceRight;
            renderedPose = EyeCenter(desiredLeft, desiredRight);
            for (int i = 0; i < 2; i++)
            {
                if (!TryEyes(shotCamera, out Matrix4x4 actualLeft, out _, out _)) break;
                Matrix4x4 corrected = CorrectStereoCamera(shotCamera.transform.localToWorldMatrix, actualLeft, desiredLeft);
                shotCamera.transform.SetPositionAndRotation(corrected.GetColumn(3), corrected.rotation);
            }
            if (TryEyes(shotCamera, out Matrix4x4 finalLeft, out Matrix4x4 finalRight, out int count))
            {
                StereoEyeCount = Mathf.Min(count, sourceCount);
                StereoPositionError = Mathf.Max(Vector3.Distance(EyePose(finalLeft).position, EyePose(desiredLeft).position),
                    Vector3.Distance(EyePose(finalRight).position, EyePose(desiredRight).position));
                StereoRotationError = Mathf.Max(StableAngle(EyePose(finalLeft).rotation, EyePose(desiredLeft).rotation),
                    StableAngle(EyePose(finalRight).rotation, EyePose(desiredRight).rotation));
                StereoCalibrated = StereoPositionError < .005f && StereoRotationError < .5f && StereoEyeCount == 2;
            }
        }
        if (fadeCanvas != null)
            fadeCanvas.transform.SetPositionAndRotation(renderedPose.position + renderedPose.rotation * fadePosition,
                renderedPose.rotation * fadeRotation);
    }

    /// <summary>
    /// shot과 capturedHead 각각의 수평(Yaw)만 비교해 "Yaw만" 담은 오프셋을 만든다.
    /// Pitch/Roll은 완전히 버린다 — 그래야 플레이어의 실시간 헤드 트래킹(Pitch/Roll)이
    /// 그대로 통과하고, 캡처 당시 플레이어가 우연히 아래/위를 보고 있었거나 Shot 자체의
    /// Pitch가 섞여 최종 시점이나 높이를 왜곡하지 않는다.
    /// </summary>
    private static Quaternion YawOnlyDelta(Quaternion shot, Quaternion capturedHead)
    {
        Vector3 shotForward = Vector3.ProjectOnPlane(shot * Vector3.forward, Vector3.up);
        float shotYaw = shotForward.sqrMagnitude > .000001f
            ? Quaternion.LookRotation(shotForward.normalized, Vector3.up).eulerAngles.y
            : shot.eulerAngles.y;
        Vector3 headForward = Vector3.ProjectOnPlane(capturedHead * Vector3.forward, Vector3.up);
        float headYaw = headForward.sqrMagnitude > .000001f
            ? Quaternion.LookRotation(headForward.normalized, Vector3.up).eulerAngles.y
            : capturedHead.eulerAngles.y;
        return Quaternion.Euler(0f, shotYaw - headYaw, 0f);
    }

    private void SetShotPose(Vector3 position, Quaternion rotation)
    {
        shotPosition = position;
        shotRotation = rotation;
        ApplyOutputPose();
    }

    private void SwitchOutput(Camera head)
    {
        headWasEnabled = head.enabled;
        headTag = head.tag;
        shotTag = shotCamera.tag;
        originalFov = shotCamera.fieldOfView;
        originalNear = shotCamera.nearClipPlane;
        originalFar = shotCamera.farClipPlane;
        originalDepth = shotCamera.depth;
        originalDisplay = shotCamera.targetDisplay;
        originalRect = shotCamera.rect;
        shotData = shotCamera.GetComponent<UniversalAdditionalCameraData>();
        if (shotData != null) { originalXRRendering = shotData.allowXRRendering; shotData.allowXRRendering = true; }
        // 동일한 렌즈로 시작하며 재생 중 FOV를 애니메이션하지 않는다.
        shotCamera.fieldOfView = head.fieldOfView;
        shotCamera.nearClipPlane = head.nearClipPlane;
        shotCamera.farClipPlane = head.farClipPlane;
        shotCamera.cullingMask = head.cullingMask;
        shotCamera.targetDisplay = head.targetDisplay;
        shotCamera.rect = head.rect;
        shotCamera.depth = head.depth + 1f;
        shotCamera.targetTexture = null;
        suspendedObservers.Clear();
        foreach (Camera other in Camera.allCameras)
        {
            if (other == head || other == shotCamera || other.targetTexture != null || other.targetDisplay != head.targetDisplay) continue;
            if (other.name.IndexOf("Observer", StringComparison.OrdinalIgnoreCase) < 0 &&
                other.name.IndexOf("Spectator", StringComparison.OrdinalIgnoreCase) < 0) continue;
            suspendedObservers.Add(other);
            other.enabled = false;
        }
        fadeCanvas = fade != null ? fade.GetComponentInParent<Canvas>() : null;
        if (fadeCanvas != null)
        {
            Transform t = fadeCanvas.transform;
            fadeParent = t.parent; fadePosition = t.localPosition; fadeRotation = t.localRotation; fadeScale = t.localScale;
            fadeWorldCamera = fadeCanvas.worldCamera;
            t.SetParent(shotCamera.transform, false);
            fadeCanvas.worldCamera = shotCamera;
        }
        head.tag = "Untagged";
        head.enabled = false; // GameObject/TrackedPoseDriver/AudioListener는 유지.
        // The desktop Preview has an explicit viewer; do not wake unrelated XR initialization loops.
        shotCamera.tag = ReBloom.Cutscenes.CutscenePreviewContext.IsActive ? "Untagged" : "MainCamera";
        outputActive = true;
        shotPosition = CapturedStartPosition;
        shotRotation = CutsceneStartRotation;
        ApplyOutputPose();
        shotCamera.enabled = true;
        Application.onBeforeRender += ApplyOutputPose;
        RenderPipelineManager.beginCameraRendering += BeforeCameraRendering;
    }

    private IEnumerator Hold(float seconds)
    {
        float elapsed = 0f;
        while (!cancelled && elapsed < seconds)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private static float StableAngle(Quaternion from, Quaternion to)
    {
        Quaternion delta = Quaternion.Inverse(from) * to;
        double length = Math.Sqrt((double)delta.x * delta.x + (double)delta.y * delta.y + (double)delta.z * delta.z);
        return (float)(2.0 * Math.Atan2(length, Math.Abs(delta.w)) * (180.0 / Math.PI));
    }

    private Quaternion PanelFacingStartRotation(Vector3 position)
    {
        Vector3 focus = shotEnd.position + shotEnd.forward;
        if (missionCanvas != null)
        {
            RectTransform panel = missionCanvas.GetComponent<RectTransform>();
            focus = panel != null ? panel.TransformPoint(panel.rect.center) : missionCanvas.transform.position;
        }
        if (rootFocus != null)
            // 패널 중심과 뿌리 위치의 중점을 바라봐 패널만 보고 뿌리가 프레임 밖으로
            // 잘리는 것을 막는다.
            focus = Vector3.Lerp(focus, rootFocus.position, 0.5f);
        if (pathPlanner != null) focus = pathPlanner.GetFocusPosition(focus);
        Vector3 direction = focus - position;
        // Ignore the captured head pitch/roll. Only target elevation determines pitch.
        // A coincident/vertical target has no defined yaw: use the authored shot heading.
        Vector3 horizontal = Vector3.ProjectOnPlane(direction, Vector3.up);
        if (horizontal.sqrMagnitude < .000001f)
        {
            horizontal = Vector3.ProjectOnPlane(shotEnd.forward, Vector3.up);
            if (horizontal.sqrMagnitude < .000001f) horizontal = Vector3.forward;
            direction = direction.sqrMagnitude < .000001f ? horizontal : direction + horizontal.normalized * .001f;
        }
        return Quaternion.LookRotation(direction, Vector3.up);
    }

    public IEnumerator Play()
    {
        if (IsPlaying || shotCamera == null || shotEnd == null) yield break;
        IsPlaying = true;
        cancelled = false;
        LastFallbackReason = string.Empty;
        rig = null;
        ResolvedLocalCamera = null;
        pathPrepared = false;
        StereoCalibrated = false;
        StereoEyeCount = 0;
        SubsystemManager.GetSubsystems(displays);
        xrDisplay = displays.Find(d => d.running);
        float resolveElapsed = 0f;
        do
        {
            ResolvedLocalCamera = ResolveLocalCamera();
            if (ResolvedLocalCamera != null || cancelled) break;
            resolveElapsed += Time.unscaledDeltaTime;
            yield return null;
        } while (resolveElapsed < cameraResolveTimeout);
        if (cancelled) yield break;
        if (ResolvedLocalCamera == null)
        {
            Debug.LogWarning("[RootDiscoveryCutscene] 로컬 눈 카메라가 없어 안내 영상을 건너뜁니다.", this);
            IsPlaying = false;
            yield break;
        }
        Camera head = ResolvedLocalCamera;
        terrains = Terrain.activeTerrains;
        // 매니저의 0.8초 대기 뒤 첫 Fade 전에 정확히 한 번 캡처한다.
        CapturedStartPosition = head.transform.position;
        CapturedStartRotation = head.transform.rotation;
        if (TryEyes(head, out Matrix4x4 left, out Matrix4x4 right, out _))
        {
            Pose center = EyeCenter(left, right);
            CapturedStartPosition = center.position;
            CapturedStartRotation = center.rotation;
        }
        Vector3 destination = shotEnd.position;
        Quaternion destinationRotation = shotEnd.rotation;
        captured = true;
        wasLocked = rig != null && rig.IsLocomotionLocked;
        if (rig != null) rig.SetLocomotionLocked(true);
        fade = head.GetComponentInChildren<ScreenFade>(true);
        if (fade == null && rig != null) fade = rig.GetComponentInChildren<ScreenFade>(true);
        if (fade == null && fadePrefab != null)
        {
            fade = Instantiate(fadePrefab, head.transform, false);
            fade.SetAlpha(0f);
            ownsFade = true;
        }
        if (rig != null)
        {
            tutorialWasHidden = rig.IsTutorialCanvasHidden;
            rig.SetTutorialCanvasVisible(false);
            localRenderers = rig.GetComponentsInChildren<Renderer>(true);
            rendererStates = new bool[localRenderers.Length];
            for (int i = 0; i < localRenderers.Length; i++)
            { rendererStates[i] = localRenderers[i].enabled; localRenderers[i].enabled = false; }
        }
        cameraPosition = shotCamera.transform.position;
        cameraRotation = shotCamera.transform.rotation;
        cameraWasEnabled = shotCamera.enabled;
        originalTarget = shotCamera.targetTexture;
        originalCullingMask = shotCamera.cullingMask;
        if (missionCanvas != null)
        {
            canvasWasActive = missionCanvas.activeSelf;
            missionGroup = missionCanvas.GetComponent<CanvasGroup>();
            if (missionGroup == null) missionGroup = missionCanvas.AddComponent<CanvasGroup>();
            originalInteractable = missionGroup.interactable;
            originalBlocks = missionGroup.blocksRaycasts;
            missionGroup.interactable = missionGroup.blocksRaycasts = false;
            missionCanvas.SetActive(true);
        }
        yield return Fade(true, fadeDuration);
        if (cancelled) yield break;
        // Reorient only the rendered shot while black; the original HMD pose remains
        // the reference for relative tracking and stereo-eye delta reconstruction.
        // 컷씬이 시작되는 순간 카메라의 실제 위치(CapturedStartPosition)를 기준으로 계산한다.
        // 이동 중에는 이 값을 고정하지 않고 매 프레임 현재 카메라 위치 기준으로 다시 계산한다
        // (아래 travel 루프 참조) — 그래야 시작부터 뿌리/패널 방향이 정면에 보이고, 이동 중에도
        // 계속 그 방향을 향한다. 도착 지점은 결국 같은 focus를 향하므로 최종 구도는 유지된다.
        CutsceneStartRotation = PanelFacingStartRotation(CapturedStartPosition);
        visualOverride.Disable(true);
        RootDiscoveryPath.Route route = pathPlanner != null
            ? pathPlanner.Plan(CapturedStartPosition, CutsceneStartRotation, destination, destinationRotation,
                rig != null ? rig.transform : null, obstacleLayers, collisionRadius + collisionSkin, preferredTravelDuration, maxMovementSpeed, maxRotationSpeed,
                head.fieldOfView, head.aspect) : null;
        pathPrepared = pathPlanner != null;
        SwitchOutput(head);
        yield return null; // XR SRP의 실제 양안 재구성이 검정 Fade 뒤에서 완료되도록 한다.
        if (cancelled) yield break;
        if (xrDisplay != null && xrDisplay.running && !StereoCalibrated)
        {
            LastFallbackReason = "StereoAlignmentUnavailable";
            Debug.LogWarning("[RootDiscoveryCutscene] 양안 뷰 정렬을 확인하지 못해 플레이어 시점으로 복귀합니다.", this);
            Cleanup();
            yield return Fade(false, returnFadeDuration);
            ReleaseOwnedFade(); IsPlaying = false; yield break;
        }
        yield return Fade(false, fadeDuration);
        if (cancelled) yield break;
        float speed = Mathf.Max(.01f, maxMovementSpeed);
        ComputedTravelDuration = Mathf.Max(.1f, preferredTravelDuration);
        float fraction = route != null ? route.travelFraction : 0f;
        if (route == null) LastFallbackReason = pathPlanner != null && !pathPlanner.FinalVisible ? "PanelOccluded" : "NoSafePath";
        float elapsed = 0f;
        IsTravelling = route != null;
        while (route != null && elapsed < ComputedTravelDuration && !cancelled)
        {
            float dt = Time.unscaledDeltaTime;
            elapsed = Mathf.Min(ComputedTravelDuration, elapsed + dt);
            float q = fraction * Mathf.SmoothStep(0f, 1f, elapsed / ComputedTravelDuration);
            Vector3 desiredPosition = route.Position(q);
            Vector3 next = Vector3.MoveTowards(shotPosition, desiredPosition, speed * dt * .999f);
            if (SegmentBlocked(shotPosition, next)) { LastFallbackReason = "Obstacle"; break; }
            // 이동하는 동안 현재 카메라 위치 기준으로 focus(뿌리+패널)를 다시 바라보도록 매 프레임
            // 갱신한다. 플레이어의 실시간 헤드 트래킹(ApplyOutputPose의 YawOnlyDelta)과는 분리된
            // "기본 시선 방향"만 갱신하는 것이며, head의 실제 위치/회전은 여기 쓰지 않는다
            // (헤드 트래킹 쪽으로 피드백 루프가 생기지 않는다).
            SetShotPose(next, PanelFacingStartRotation(next));
            yield return null;
        }
        IsTravelling = false;
        if (cancelled) yield break;
        // Keep the reachable pose; never snap or fade to the destination.
        if (!ReBloom.Cutscenes.CutscenePreviewContext.IsActive) TravelFinished?.Invoke();
        yield return Hold(finalHoldDuration);
        if (cancelled) yield break;
        yield return Fade(true, returnFadeDuration);
        if (cancelled) yield break;
        Cleanup();
        yield return Fade(false, returnFadeDuration);
        ReleaseOwnedFade();
        IsPlaying = false;
    }

    private void Cleanup()
    {
        if (!captured) return;
        captured = false;
        IsTravelling = false;
        Application.onBeforeRender -= ApplyOutputPose;
        RenderPipelineManager.beginCameraRendering -= BeforeCameraRendering;
        if (outputActive)
        {
            outputActive = false;
            if (fadeCanvas != null)
            {
                Transform t = fadeCanvas.transform;
                t.SetParent(fadeParent, false);
                t.localPosition = fadePosition; t.localRotation = fadeRotation; t.localScale = fadeScale;
                fadeCanvas.worldCamera = fadeWorldCamera;
            }
            if (ResolvedLocalCamera != null)
            { ResolvedLocalCamera.tag = headTag; ResolvedLocalCamera.enabled = headWasEnabled; }
            if (shotCamera != null)
            {
                shotCamera.tag = shotTag;
                shotCamera.fieldOfView = originalFov;
                shotCamera.nearClipPlane = originalNear;
                shotCamera.farClipPlane = originalFar;
                shotCamera.depth = originalDepth;
                shotCamera.targetDisplay = originalDisplay;
                shotCamera.rect = originalRect;
            }
            if (shotData != null) shotData.allowXRRendering = originalXRRendering;
            foreach (Camera other in suspendedObservers) if (other != null) other.enabled = true;
            suspendedObservers.Clear();
        }
        if (shotCamera != null)
        {
            shotCamera.enabled = cameraWasEnabled;
            shotCamera.targetTexture = originalTarget;
            shotCamera.cullingMask = originalCullingMask;
            shotCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
        }
        visualOverride.Restore();
        if (missionCanvas != null) missionCanvas.SetActive(canvasWasActive);
        if (missionGroup != null)
        {
            missionGroup.interactable = originalInteractable;
            missionGroup.blocksRaycasts = originalBlocks;
        }
        if (localRenderers != null)
            for (int i = 0; i < localRenderers.Length; i++)
                if (localRenderers[i] != null) localRenderers[i].enabled = rendererStates[i];
        if (rig != null)
        {
            if (!tutorialWasHidden) rig.SetTutorialCanvasVisible(true);
            rig.SetLocomotionLocked(wasLocked);
        }
    }

    private void ReleaseOwnedFade()
    {
        if (!ownsFade || fade == null) return;
        fade.gameObject.SetActive(false);
        Destroy(fade.gameObject);
        fade = null;
        ownsFade = false;
    }

    public void Cancel()
    {
        StopAllCoroutines();
        bool interrupted = IsPlaying;
        cancelled = true;
        Cleanup();
        IsTravelling = false;
        IsPlaying = false;
        if (interrupted && fade != null) fade.SetAlpha(0f);
        ReleaseOwnedFade();
    }

    private void OnDisable() => Cancel();
}
