using System;
using System.Collections;
using ReBloom.Electricity;
using UnityEngine;
using UnityEngine.SceneManagement;

[DisallowMultipleComponent]
[RequireComponent(typeof(AudioSource))]
public class Stage3RestoredBgm : MonoBehaviour
{
    [Header("Clips")]
    [SerializeField] private AudioClip originalClip;
    [SerializeField] private AudioClip extendedClip;
    [Header("Fade")]
    [SerializeField, Range(0f, 1f)] private float targetVolume = 0.7f;
    [SerializeField, Min(0f)] private float fadeInSeconds = 3f;
    [SerializeField, Min(0f)] private float fadeOutSeconds = 2f;

    private AudioSource source;
    private Scene stageScene;
    private Coroutine fadeRoutine;
    private ElectricityCoreMission restorationMission;
    private bool started;
    private bool leavingStage;
    private bool endingFadeOutStarted;
    private GreenhouseClearCutscene greenhouse;
    private Stage3EndingCutscene ending;
    private GreenhouseClearCutscene greenhouseOwner;
    private bool previewPlayback;
    private bool waitingForEnding;

    private void Awake()
    {
        stageScene = gameObject.scene;
        source = GetComponent<AudioSource>();
        source.loop = false;
        source.pitch = 1f;
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.volume = 0f;
        if (originalClip == null) originalClip = source.clip;
        greenhouse = FindFirstObjectByType<GreenhouseClearCutscene>();
        ending = FindFirstObjectByType<Stage3EndingCutscene>();

        if (source.clip == null)
            Debug.LogError("[Stage3 Restored BGM] AudioSource에 복원 BGM AudioClip이 없습니다.", this);
    }

    private void OnEnable()
    {
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
    }

    private void OnDisable()
    {
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        StopAllCoroutines();
        if (source != null)
        {
            source.Stop();
            source.volume = 0f;
            source.clip = originalClip;
        }
        fadeRoutine = null;
        started = false;
        previewPlayback = waitingForEnding = false;
        greenhouseOwner = null;
        endingFadeOutStarted = false;
    }

    public void StartForGreenhouse(GreenhouseClearCutscene owner, bool manualPreview)
    {
        if (!CanStart() || extendedClip == null) return;
        greenhouseOwner = owner;
        previewPlayback = manualPreview;
        source.clip = extendedClip;
        StartRestoredBgm();
    }

    public void CompleteGreenhouse(GreenhouseClearCutscene owner)
    {
        if (!started || greenhouseOwner != owner) return;
        if (previewPlayback) { CancelGreenhouse(owner); return; }
        // XR preparation may delay the handoff; do not consume the track during that wait.
        waitingForEnding = true;
        source.Pause();
    }

    public void CancelGreenhouse(GreenhouseClearCutscene owner)
    {
        if (greenhouseOwner != owner || leavingStage) return;
        StopAllCoroutines();
        fadeRoutine = null;
        source.Stop();
        source.volume = 0f;
        source.clip = originalClip;
        greenhouseOwner = null;
        started = previewPlayback = waitingForEnding = endingFadeOutStarted = false;
    }

    private bool ResumeForEnding()
    {
        if (!started) return false;
        if (waitingForEnding && ending != null && ending.IsPlaying)
        {
            waitingForEnding = false;
            source.UnPause();
        }
        return true;
    }

    private bool DeferToGreenhouse()
    {
        // Debug Clear calls the legacy entry point before the electricity shot.
        return greenhouse != null && greenhouse.PlaysOnClear && (ending == null || !ending.IsPlaying);
    }

    public void TryStartRestoredBgm()
    {
        if (ResumeForEnding() || DeferToGreenhouse()) return;
        if (!CanStart())
            return;

        // 시연 모드는 전기 미션을 건너뛰고 엔딩으로 가므로, 미션 클리어 조건 없이 재생한다.
        if (!TutorialMissionManager_3.DemoActive && !IsActiveNetworkedStage())
            return;

        source.clip = originalClip;
        StartRestoredBgm();
    }

#if UNITY_EDITOR
    public bool TryStartRestoredBgmForEditorTest()
    {
        if (ResumeForEnding()) return true;
        if (DeferToGreenhouse()) return false;
        if (started)
            return true;

        if (!CanStart() || !HasRestorationMission())
            return false;

        source.clip = originalClip;
        StartRestoredBgm();
        return true;
    }
#endif

    public void BeginFadeOutBeforeCredits()
    {
        if (!started || leavingStage || endingFadeOutStarted)
            return;

        endingFadeOutStarted = true;
        StartFade(0f, fadeOutSeconds, StopAndDestroy);
    }

    private bool CanStart()
    {
        return isActiveAndEnabled && !started && !leavingStage && source.clip != null && IsStageActive();
    }

    private bool IsStageActive()
    {
        return SceneManager.GetActiveScene().handle == stageScene.handle;
    }

    private void StartRestoredBgm()
    {
        started = true;
        source.Play();
        StartFade(targetVolume, fadeInSeconds, null);
    }

    private bool IsActiveNetworkedStage()
    {
        return HasRestorationMission() &&
               restorationMission.IsSpawned &&
               restorationMission.Object != null &&
               restorationMission.Object.IsValid &&
               restorationMission.IsClear;
    }

    private bool HasRestorationMission()
    {
        if (restorationMission == null ||
            restorationMission.gameObject.scene.handle != stageScene.handle)
        {
            restorationMission = null;
            ElectricityCoreMission[] missions =
                FindObjectsByType<ElectricityCoreMission>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None);

            foreach (ElectricityCoreMission mission in missions)
            {
                if (mission.gameObject.scene.handle != stageScene.handle)
                    continue;

                restorationMission = mission;
                break;
            }
        }

        return restorationMission != null &&
               restorationMission.gameObject.scene.handle == stageScene.handle;
    }

    private void OnActiveSceneChanged(Scene previous, Scene next)
    {
        if (previous.handle == stageScene.handle && next.handle != stageScene.handle)
            BeginFadeOutForSceneTransition();
    }

    private void BeginFadeOutForSceneTransition()
    {
        if (!started || leavingStage)
            return;

        leavingStage = true;
        DontDestroyOnLoad(gameObject);
        StartFade(0f, fadeOutSeconds, StopAndDestroy);
    }

    private void StartFade(float volume, float duration, Action onComplete)
    {
        if (fadeRoutine != null)
            StopCoroutine(fadeRoutine);

        fadeRoutine = StartCoroutine(FadeTo(volume, duration, onComplete));
    }

    private IEnumerator FadeTo(float volume, float duration, Action onComplete)
    {
        float startVolume = source.volume;

        if (duration <= 0f)
        {
            source.volume = volume;
        }
        else
        {
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
            {
                source.volume = Mathf.Lerp(startVolume, volume, elapsed / duration);
                yield return null;
            }

            source.volume = volume;
        }

        fadeRoutine = null;
        onComplete?.Invoke();
    }

    private void StopAndDestroy()
    {
        source.Stop();
        Destroy(gameObject);
    }
}
