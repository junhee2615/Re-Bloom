using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

public class FootstepSound : MonoBehaviour
{
    [Header("Move Input")]
    [SerializeField] private InputActionReference moveInput;

    [Header("Footstep Sound")]
    [SerializeField] private AudioSource audioSource;
    [Tooltip("기존 Dirt 발소리. Hard 또는 Water 음원이 없을 때도 사용한다.")]
    [SerializeField] private AudioClip[] footstepClips;

    [Tooltip("Hard 재질 발소리. 비어 있으면 footstepClips(Dirt) 사용")]
    [SerializeField] private AudioClip[] hardClips;

    [Header("Volume (original AudioSource volume is preserved)")]
    [SerializeField, Range(0f, 1f)] private float dirtVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float hardVolume = 0.25f;

    [Header("Water Loop")]
    [SerializeField] private AudioClip waterLoopClip;
    [SerializeField] private AudioSource waterLoopSource;
    [SerializeField, Range(0f, 1f)] private float waterVolume = 1f;
    [SerializeField, Min(0.01f)] private float waterFadeIn = 0.15f;
    [SerializeField, Min(0.01f)] private float waterFadeOut = 0.25f;
    [Tooltip("이동 중 수면 판정 간격. 매 프레임 Raycast하지 않는다.")]
    [SerializeField, Min(0.05f)] private float waterCheckInterval = 0.1f;
    [Tooltip("이동 입력만 있고 벽에 막힌 상태를 제외할 실제 수평 이동 속도(m/s).")]
    [SerializeField, Min(0f)] private float minimumWaterSpeed = 0.08f;

    [Tooltip("발밑 재질 조회 레이 길이 (발 높이 + 0.1m 위에서 아래로)")]
    [SerializeField] private float groundRayDistance = 0.6f;

    private readonly RaycastHit[] rayHits = new RaycastHit[32];

    [Tooltip("발소리 사이의 간격")]
    [SerializeField] private float stepInterval = 0.5f;

    [Tooltip("이 값보다 조이스틱 입력이 클 때 걷는 것으로 판단")]
    [SerializeField] private float moveThreshold = 0.2f;

    // 걷기/착지/재입력이 모두 같은 재생 마감 시각을 사용한다. 요청을 예약하지 않는다.
    private double nextFootstepTime;

    [Header("Landing")]
    [SerializeField] private GravityProvider gravityProvider;

    [Tooltip("경사면/계단의 짧은 접지 이탈을 착지 소리로 처리하지 않을 최소 공중 시간(초).")]
    [SerializeField, Min(0.01f)] private float minimumLandingAirTime = 0.18f;

    private bool wasGrounded = true;
    private double airborneSince = -1d;

    private CharacterController characterController;
    private TeleportationProvider teleportationProvider;
    private Vector3 lastFrameFeet;
    private Vector3 movementSampleFeet;
    private float movementSampleTime;
    private float nextWaterCheck;
    private float waterEnvelope;
    private bool waterWanted;
    private bool teleporting;

    private bool HasWaterLoop => waterLoopClip != null && waterLoopSource != null;

    private void Awake()
    {
        characterController = GetComponentInParent<CharacterController>();
        teleportationProvider = GetComponentInChildren<TeleportationProvider>(true);
        if (waterLoopSource == null && waterLoopClip != null)
            waterLoopSource = gameObject.AddComponent<AudioSource>();
        if (waterLoopSource != null)
        {
            waterLoopSource.playOnAwake = false;
            waterLoopSource.loop = true;
            waterLoopSource.spatialBlend = 0f;
            waterLoopSource.volume = 0f;
        }
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
        if (teleportationProvider != null)
        {
            teleportationProvider.locomotionStarted += OnTeleportStarted;
            teleportationProvider.locomotionEnded += OnTeleportEnded;
        }
        ResetWaterPlayback();
        ResetLandingState();
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        if (teleportationProvider != null)
        {
            teleportationProvider.locomotionStarted -= OnTeleportStarted;
            teleportationProvider.locomotionEnded -= OnTeleportEnded;
        }
        teleporting = false;
        ResetWaterPlayback();
        ResetLandingState();
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) { ResetWaterPlayback(); ResetLandingState(); }
    private void OnSceneUnloaded(Scene scene) { ResetWaterPlayback(); ResetLandingState(); }
    private void OnActiveSceneChanged(Scene before, Scene after) { ResetWaterPlayback(); ResetLandingState(); }
    private void OnApplicationPause(bool paused) { if (paused) ResetWaterPlayback(); }

    private void OnTeleportStarted(LocomotionProvider provider)
    {
        teleporting = true;
        ResetWaterPlayback();
        ResetLandingState();
    }

    private void OnTeleportEnded(LocomotionProvider provider)
    {
        teleporting = false;
        ResetWaterPlayback();
        ResetLandingState();
    }

    private void ResetLandingState()
    {
        wasGrounded = true;
        airborneSince = -1d;
    }

    private void ResetWaterPlayback()
    {
        waterWanted = false;
        waterEnvelope = 0f;
        if (waterLoopSource != null)
        {
            waterLoopSource.Stop();
            waterLoopSource.volume = 0f;
        }
        lastFrameFeet = movementSampleFeet = GetFeetPosition();
        movementSampleTime = Time.unscaledTime;
        nextWaterCheck = Time.unscaledTime + waterCheckInterval;
    }

    private void Update()
    {
        Vector3 feet = GetFeetPosition();
        Vector3 frameMovement = feet - lastFrameFeet;
        frameMovement.y = 0f;
        // ZoneTeleporter 등 Transform을 직접 옮기는 순간이동도 이전 루프를 정리한다.
        if (frameMovement.magnitude > Mathf.Max(0.5f, 12f * Time.unscaledDeltaTime))
        {
            ResetWaterPlayback();
            ResetLandingState();
        }
        lastFrameFeet = feet;

        if (gravityProvider != null)
        {
            bool isGrounded = gravityProvider.isGrounded;

            if (!isGrounded)
            {
                if (wasGrounded || airborneSince < 0d)
                    airborneSince = Time.timeAsDouble;
            }
            else
            {
                if (!wasGrounded && airborneSince >= 0d &&
                    Time.timeAsDouble - airborneSince >= minimumLandingAirTime)
                    PlayFootstep();
                // 재생 제한에 걸린 착지 요청도 여기서 버린다. 나중에 몰아서 재생하지 않는다.
                airborneSince = -1d;
            }

            wasGrounded = isGrounded;
        }

        if (moveInput == null ||
            audioSource == null ||
            footstepClips == null ||
            footstepClips.Length == 0)
        {
            waterWanted = false;
            UpdateWaterFade();
            return;
        }

        Vector2 input = moveInput.action.ReadValue<Vector2>();

        bool isWalking = input.magnitude > moveThreshold;

        UpdateWaterMovement(isWalking, feet);
        UpdateWaterFade();

        if (!isWalking)
            return;

        // 공중 걷기 소리가 착지 직전 박자를 소비하지 않도록 한다.
        if ((gravityProvider == null || gravityProvider.isGrounded) && Time.timeAsDouble >= nextFootstepTime)
            PlayFootstep();
    }

    private void PlayFootstep()
    {
        double now = Time.timeAsDouble;
        if (now < nextFootstepTime || audioSource == null) return;

        FootstepSurfaceType surface = ResolveSurface();
        // 물에서는 루프만 사용한다. 정지 중이나 착지 시에도 OneShot을 겹치지 않는다.
        if (surface == FootstepSurfaceType.Water && HasWaterLoop)
        {
            // 루프 구역에서도 기존 걸음 조회 주기를 유지한다(매 프레임 Raycast 방지).
            nextFootstepTime = now + stepInterval;
            return;
        }

        waterWanted = false;
        AudioClip[] clips = SelectClips(surface);
        if (clips == null || clips.Length == 0) return;

        int index = Random.Range(0, clips.Length);

        float volume = surface == FootstepSurfaceType.Hard && clips == hardClips
            ? hardVolume : dirtVolume;
        audioSource.PlayOneShot(clips[index], volume);
        nextFootstepTime = now + stepInterval;
    }

    private void UpdateWaterMovement(bool isWalking, Vector3 feet)
    {
        float now = Time.unscaledTime;
        if (!HasWaterLoop || !isWalking || teleporting)
        {
            waterWanted = false;
            movementSampleFeet = feet;
            movementSampleTime = now;
            return;
        }
        if (now < nextWaterCheck) return;

        Vector3 displacement = feet - movementSampleFeet;
        displacement.y = 0f;
        float elapsed = now - movementSampleTime;
        bool moving = elapsed > 0.001f && displacement.magnitude / elapsed >= minimumWaterSpeed;
        movementSampleFeet = feet;
        movementSampleTime = now;
        nextWaterCheck = now + waterCheckInterval;
        bool grounded = gravityProvider == null || gravityProvider.isGrounded;
        bool wanted = moving && grounded && ResolveSurface() == FootstepSurfaceType.Water;
        if (wanted && !waterWanted && audioSource != null)
            audioSource.Stop(); // 진입 전 Dirt/Hard의 잔향을 물 루프에 겹치지 않는다.
        waterWanted = wanted;
    }

    private void UpdateWaterFade()
    {
        if (waterLoopSource == null) return;
        if (!HasWaterLoop) { ResetWaterPlayback(); return; }

        // 기존 Source의 현재 출력 라우팅을 그대로 따른다.
        waterLoopSource.outputAudioMixerGroup = audioSource != null ? audioSource.outputAudioMixerGroup : null;
        waterLoopSource.mute = audioSource != null && audioSource.mute;
        if (waterWanted && !waterLoopSource.isPlaying)
        {
            waterLoopSource.clip = waterLoopClip;
            waterLoopSource.Play();
        }
        waterEnvelope = Mathf.MoveTowards(waterEnvelope, waterWanted ? 1f : 0f,
            Time.unscaledDeltaTime / Mathf.Max(0.01f, waterWanted ? waterFadeIn : waterFadeOut));
        waterLoopSource.volume = waterEnvelope * waterVolume * (audioSource != null ? audioSource.volume : 1f);
        if (!waterWanted && waterEnvelope <= 0f && waterLoopSource.isPlaying)
            waterLoopSource.Stop();
    }

    // 발소리 재생 시점에만 발밑 재질을 조회한다. 상태를 캐시하지 않는다.
    private AudioClip[] SelectClips(FootstepSurfaceType surface)
    {
        AudioClip[] selected = surface == FootstepSurfaceType.Hard ? hardClips : footstepClips;

        // 비어 있으면 기존 Dirt 클립으로 대체
        return selected != null && selected.Length > 0 ? selected : footstepClips;
    }

    // 클립 유무와 무관하게 발밑 재질을 분류한다(테스트 가능하도록 public).
    public FootstepSurfaceType ResolveSurface()
    {
        CharacterController controller = GetComponentInParent<CharacterController>();
        Transform self = controller != null ? controller.transform : transform;

        Vector3 origin;
        if (controller != null)
        {
            Vector3 center = self.TransformPoint(controller.center);
            float feetY = center.y - controller.height * 0.5f * self.lossyScale.y;
            origin = new Vector3(center.x, feetY + 0.1f, center.z);
        }
        else
        {
            origin = transform.position + Vector3.up * 0.1f;
        }

        // 고체 바닥만 조회(트리거는 무시). 자기 리그 콜라이더는 제외.
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, rayHits, groundRayDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        float nearest = float.MaxValue;
        int best = -1;

        for (int i = 0; i < count; i++)
        {
            if (rayHits[i].collider.transform.IsChildOf(self)) continue;
            // 벽의 옆면이나 다른 플레이어의 몸을 바닥으로 분류하지 않는다.
            if (rayHits[i].normal.y < 0.5f) continue;
            if (rayHits[i].collider.gameObject.layer == LayerMask.NameToLayer("Player")) continue;
            if (rayHits[i].distance < nearest)
            {
                nearest = rayHits[i].distance;
                best = i;
            }
        }

        if (best < 0) return FootstepSurfaceType.Dirt;

        RaycastHit ground = rayHits[best];

        if (FootstepWaterZone.AnyWet(ground.point, ground.point.y))
            return FootstepSurfaceType.Water;

        FootstepSurface surface = ground.collider.GetComponentInParent<FootstepSurface>();
        return surface != null ? surface.SurfaceType : FootstepSurfaceType.Dirt;
    }

    private Vector3 GetFeetPosition()
    {
        if (characterController == null)
            characterController = GetComponentInParent<CharacterController>();
        if (characterController == null) return transform.position;
        Vector3 center = characterController.transform.TransformPoint(characterController.center);
        center.y -= characterController.height * 0.5f * characterController.transform.lossyScale.y;
        return center;
    }
}
