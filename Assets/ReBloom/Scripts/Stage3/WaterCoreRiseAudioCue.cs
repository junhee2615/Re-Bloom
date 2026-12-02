using System.Collections;
using ReBloom.Electricity;
using ReBloom.Water;
using UnityEngine;

/// <summary>
/// Mission 3 물 코어 수면 상승 효과음.
/// <see cref="RisingWater.onRiseStarted"/> 이후 효과음 전용 지연에 맞춰 페이드 인,
/// <see cref="RisingWater.onRiseCompleted"/> 에서 페이드 아웃 후 정지한다.
///
/// 소리는 움직이지 않는 전용 AudioSource(WaterCoreRiseAudio 자식)에서 재생한다.
/// RisingWater / 미션 / 네트워크 코드는 수정하지 않고 이벤트 구독과 읽기 전용 상태만 사용한다.
///
/// Late Join(이미 클리어된 스냅샷으로 입장)에서는 소리를 내지 않는다. 판정은 미션이 처음 유효해진
/// 시점의 <see cref="ElectricityCoreMission.IsClear"/> 를 한 번 래치해서 한다
/// (ElectricityCoreMission.Update 보다 먼저 실행되도록 실행 순서를 앞당겼다).
/// 수동 미리보기(<see cref="GreenhouseClearCutscene.IsManualPreviewPlayback"/>)는 래치와 무관하게 재생한다.
/// </summary>
[DefaultExecutionOrder(-1000)]
[AddComponentMenu("ReBloom/Stage3/Water Core Rise Audio Cue")]
public class WaterCoreRiseAudioCue : MonoBehaviour
{
    private enum SnapshotLatch { Unknown, Armed, LateJoinComplete }

    [Header("참조")]
    [SerializeField] private RisingWater risingWater;
    [SerializeField] private GreenhouseClearCutscene greenhouse;
    [SerializeField] private ElectricityCoreMission mission;
    [Tooltip("고정 위치의 전용 AudioSource (움직이는 WaterCore_Water에 붙이지 않는다).")]
    [SerializeField] private AudioSource audioSource;

    [Header("사운드")]
    [SerializeField] private AudioClip clip;
    [Tooltip("수위 상승 시작 이벤트부터 효과음 재생까지의 지연(초). 수위 애니메이션에는 영향을 주지 않는다.")]
    [Min(0f)] [SerializeField] private float audioStartDelay = 1.9f;
    [Range(0f, 1f)] [SerializeField] private float targetVolume = 0.7f;
    [Tooltip("클립 재생 시작 위치(초).")]
    [Min(0f)] [SerializeField] private float clipStartOffset = 0f;
    [Min(0f)] [SerializeField] private float fadeInDuration = 0.2f;
    [Min(0f)] [SerializeField] private float fadeOutDuration = 0.8f;

    private SnapshotLatch latch = SnapshotLatch.Unknown;
    private Coroutine routine;
    private bool riseCompleted;
    private bool subscribed;

    public bool IsAudioActive => routine != null;

    private void OnEnable()
    {
        Subscribe();
    }

    private void OnDisable()
    {
        Unsubscribe();
        CancelAudio();
    }

    private void Subscribe()
    {
        if (subscribed || risingWater == null) return;
        if (risingWater.onRiseStarted == null) risingWater.onRiseStarted = new UnityEngine.Events.UnityEvent();
        if (risingWater.onRiseCompleted == null) risingWater.onRiseCompleted = new UnityEngine.Events.UnityEvent();
        risingWater.onRiseStarted.AddListener(OnRiseStarted);
        risingWater.onRiseCompleted.AddListener(OnRiseCompleted);
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed) return;
        subscribed = false;
        if (risingWater == null) return;
        if (risingWater.onRiseStarted != null) risingWater.onRiseStarted.RemoveListener(OnRiseStarted);
        if (risingWater.onRiseCompleted != null) risingWater.onRiseCompleted.RemoveListener(OnRiseCompleted);
    }

    // 미션 Update보다 먼저 돌아 첫 유효 스냅샷을 놓치지 않는다.
    private void Update()
    {
        PollMissionSnapshot();

        // ResetWater 등으로 상승이 완료 이벤트 없이 끊겼다 — 소리도 즉시 끊는다.
        if (routine != null && (risingWater == null || !risingWater.HasPlayed ||
            greenhouse == null || !greenhouse.isActiveAndEnabled || !greenhouse.IsPlaying ||
            audioSource == null || !audioSource.isActiveAndEnabled ||
            (!riseCompleted && !risingWater.IsPlaying)))
            CancelAudio();
    }

    // 첫 유효 관측값만 래치한다. Networked 프로퍼티는 스폰 전에 읽으면 예외가 나므로 반드시 가드한다.
    private void PollMissionSnapshot()
    {
        if (mission == null)
        {
            latch = SnapshotLatch.Unknown;
            return;
        }

        bool valid = mission.IsSpawned && mission.Object != null && mission.Object.IsValid;
        if (!valid)
        {
            // 실제 디스폰 — 다음 스폰에서 새로 판정한다.
            latch = SnapshotLatch.Unknown;
            return;
        }

        if (latch == SnapshotLatch.Unknown)
            latch = mission.IsClear ? SnapshotLatch.LateJoinComplete : SnapshotLatch.Armed;
    }

    private void OnRiseStarted()
    {
        // 재시작: 이전 소리를 정리하고 새로 판단한다.
        CancelAudio();
        PollMissionSnapshot();

        if (!ShouldPlay()) return;
        if (clip == null || audioSource == null)
        {
            Debug.LogWarning("[WaterCoreRiseAudioCue] clip 또는 audioSource가 연결되지 않았습니다.", this);
            return;
        }

        riseCompleted = false;
        routine = StartCoroutine(AudioRoutine(audioStartDelay));
    }

    private void OnRiseCompleted()
    {
        if (routine != null) riseCompleted = true;
    }

    private bool ShouldPlay()
    {
        if (greenhouse == null || !greenhouse.isActiveAndEnabled || !greenhouse.IsPlaying)
            return false;
        if (greenhouse.IsPreviewPlayback && !greenhouse.PlayAnimationsInPreview)
            return false;
        if (greenhouse.IsManualPreviewPlayback)
            return greenhouse.PlayAnimationsInPreview;

        // 실제 플레이: 이미 클리어된 스냅샷으로 입장한 경우에는 내지 않는다.
        return latch != SnapshotLatch.LateJoinComplete;
    }

    private IEnumerator AudioRoutine(float startDelay)
    {
        // RisingWater와 같은 스케일 시간.
        if (startDelay > 0f) yield return new WaitForSeconds(startDelay);

        if (riseCompleted)
        {
            ResetState();
            yield break;
        }

        audioSource.Stop();
        audioSource.clip = clip;
        audioSource.loop = false;
        audioSource.volume = 0f;
        audioSource.time = Mathf.Clamp(clipStartOffset, 0f, Mathf.Max(0f, clip.length - 0.05f));
        audioSource.Play();

        float startedAt = Time.time;
        float elapsed = 0f;
        while (!riseCompleted)
        {
            elapsed = Time.time - startedAt;
            audioSource.volume = fadeInDuration > 0f
                ? targetVolume * Mathf.Clamp01(elapsed / fadeInDuration)
                : targetVolume;
            yield return null;
        }

        float from = audioSource.volume;
        startedAt = Time.time;
        elapsed = 0f;
        while (fadeOutDuration > 0f && elapsed < fadeOutDuration)
        {
            elapsed = Time.time - startedAt;
            audioSource.volume = Mathf.Lerp(from, 0f, Mathf.Clamp01(elapsed / fadeOutDuration));
            yield return null;
        }

        ResetState();
    }

    /// <summary>진행 중인 효과음을 즉시 끊고 볼륨을 설정값으로 되돌린다.</summary>
    public void CancelAudio()
    {
        if (routine != null)
        {
            StopCoroutine(routine);
            routine = null;
        }
        ResetState();
    }

    private void ResetState()
    {
        routine = null;
        riseCompleted = false;
        if (audioSource != null)
        {
            audioSource.Stop();
            audioSource.volume = targetVolume;
        }
    }
}
