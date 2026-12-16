using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(AudioSource))]
public class ThunderManager : MonoBehaviour
{
    [Header("Thunder Sounds")]
    public AudioClip[] thunderClips;

    [Header("천둥이 치는 시간 간격 설정 (초 단위)")]
    public float minDelay = 3f;
    public float maxDelay = 7f;

    [Header("Fade")]
    [Tooltip("씬 로딩 후 볼륨 0 → 목표 볼륨까지 올리는 시간(초). 0 이면 즉시 시작.")]
    [SerializeField, Min(0f)] float fadeInSeconds = 2f;

    [Tooltip("씬 전환 감지 후 볼륨을 0까지 내리는 시간(초).")]
    [SerializeField, Min(0f)] float fadeOutSeconds = 1.5f;

    [Tooltip("어떤 씬을 떠날 때 Fade Out 할지 — 비워두면 Awake 시 Active Scene 이름을 자동으로 기억한다.")]
    [SerializeField] string homeSceneName = "";

    private AudioSource audioSource;
    private float targetVolume;
    private bool fadingOut;
    private Coroutine thunderRoutine;

    private void Awake()
    {
        audioSource = GetComponent<AudioSource>();
        targetVolume = audioSource.volume;
        if (string.IsNullOrEmpty(homeSceneName))
            homeSceneName = SceneManager.GetActiveScene().name;

        // Additive 배경으로 로드된 경우 볼륨 억제는 OpeningEnvironmentController.SuppressStageAudio가 담당한다.
        // 여기서 미리 0으로 내리면 SuppressStageAudio가 0을 originalVolume으로 저장하여 FadeIn이 무효가 된다.
        bool isAdditiveBg = homeSceneName != gameObject.scene.name;
        if (fadeInSeconds > 0f && !isAdditiveBg)
            audioSource.volume = 0f;
    }

    private void OnEnable()
    {
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
    }

    private void OnDisable()
    {
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
    }

    private void Start()
    {
        // Opening 등의 Additive 배경으로 로드된 경우(homeSceneName ≠ 소속 씬):
        // 자체 Fade In을 하지 않는다. 볼륨은 OpeningEnvironmentController가 관리한다.
        bool isAdditiveBackground = !string.IsNullOrEmpty(homeSceneName) &&
                                     homeSceneName != gameObject.scene.name;

        thunderRoutine = StartCoroutine(isAdditiveBackground
            ? AutoThunderRoutine()
            : StartRoutine());
    }

    private void OnActiveSceneChanged(Scene prev, Scene next)
    {
        if (fadingOut || next.name == homeSceneName) return;

        // Additive 배경으로 로드된 경우 자체 Fade Out을 하지 않는다.
        // Opening이 직접 오디오를 관리하므로 DontDestroyOnLoad 오브젝트를 만들지 않는다.
        if (gameObject.scene.name != homeSceneName) return;

        fadingOut = true;
        DontDestroyOnLoad(gameObject);
        StartCoroutine(FadeAndDestroy(fadeOutSeconds));
    }

    private IEnumerator StartRoutine()
    {
        if (fadeInSeconds > 0f)
            yield return FadeVolume(0f, targetVolume, fadeInSeconds);

        thunderRoutine = StartCoroutine(AutoThunderRoutine());
    }

    private IEnumerator AutoThunderRoutine()
    {
        if (thunderClips.Length == 0) yield break;

        while (true)
        {
            yield return new WaitForSeconds(Random.Range(minDelay, maxDelay));

            if (!fadingOut)
                audioSource.PlayOneShot(thunderClips[Random.Range(0, thunderClips.Length)]);
        }
    }

    private IEnumerator FadeAndDestroy(float duration)
    {
        if (thunderRoutine != null)
        {
            StopCoroutine(thunderRoutine);
            thunderRoutine = null;
        }

        yield return FadeVolume(audioSource.volume, 0f, duration);
        audioSource.Stop();
        Destroy(gameObject);
    }

    private IEnumerator FadeVolume(float from, float to, float duration)
    {
        if (duration <= 0f)
        {
            audioSource.volume = to;
            yield break;
        }

        for (float elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
        {
            audioSource.volume = Mathf.Lerp(from, to, elapsed / duration);
            yield return null;
        }
        audioSource.volume = to;
    }
}
