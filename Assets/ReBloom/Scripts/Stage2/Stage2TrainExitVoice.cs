using System.Collections;
using TMPro;
using UnityEngine;
using Unity.XR.CoreUtils;

/// <summary>
/// Stage2 MISSION 1(Initial) 안내가 뜬 뒤, 로컬 플레이어가 기차에서 내려
/// 기차 영역 바깥으로 exitDistance(기본 2m) 이상 멀어지면 Rumen 음성을 1번만 재생한다.
/// 기차 영역은 같은 오브젝트의 Stage2TrainExitStepGuard 와 같은 박스(regionCenter/regionSize)를 쓴다.
/// Player_mental 의 머신에서만 재생하고, Player_ear 에서는 재생하지 않는다.
/// </summary>
public sealed class Stage2TrainExitVoice : MonoBehaviour
{
    [SerializeField] private AudioClip voiceClip;
    [SerializeField, Range(0f, 1f)] private float volume = 1f;
    [Tooltip("기차 영역 경계에서 이만큼(m) 멀어지면 재생한다.")]
    [SerializeField] private float exitDistance = 1f;

    [Header("자막")]
    [SerializeField] private TMP_FontAsset fontAsset;
    [SerializeField, TextArea(2, 4)] private string subtitleText =
        "이 물소리는 어디서 들리는거지..?\n에코랑 같이 소리가 들리는 곳으로 가봐야겠어.";
    [SerializeField] private float subtitleDistance = 1.5f;
    [Tooltip("자막 글자 크기. 값을 키우면 커진다.")]
    [SerializeField] private float subtitleFontSize = 4f;
    [Tooltip("mp3 끝에서 자막이 사라지는 데 걸리는 시간(초)")]
    [SerializeField] private float subtitleFadeSeconds = 1f;
    [SerializeField] private float minSubtitleSeconds = 5f;

    // 기차 영역 박스 (Stage2TrainExitStepGuard 기본값과 동일, 이 오브젝트 로컬 기준)
    [SerializeField] private Vector3 regionCenter = Vector3.zero;
    [SerializeField] private Vector3 regionSize = new Vector3(10f, 5f, 7.5f);

    private AudioSource source;
    private bool played;
    private Transform localPlayer;
    private float nextFind;

    private void Update()
    {
        if (played || voiceClip == null) return;
        // Player_mental 에게만 재생한다 (Player_ear 는 재생하지 않음)
        if (!RoleManager.LocalIsMental) return;

        var manager = TutorialMissionManager_2.Instance;
        if (manager == null || manager.Object == null || !manager.Object.IsValid) return;
        if (manager.CurrentTutorial != TutorialStep_2.Initial) return;

        if (localPlayer == null)
        {
            if (Time.unscaledTime < nextFind) return;
            nextFind = Time.unscaledTime + 0.5f;
            var rig = FindFirstObjectByType<HardwareRig>();
            if (rig != null) localPlayer = rig.transform;
            else
            {
                var origin = FindFirstObjectByType<XROrigin>();
                if (origin != null) localPlayer = origin.transform;
            }
            if (localPlayer == null) return;
        }

        Vector3 pos = localPlayer.position;
        Vector3 local = transform.InverseTransformPoint(pos);
        Vector3 closestWorld = transform.TransformPoint(
            new Bounds(regionCenter, regionSize).ClosestPoint(local));
        if (Vector3.Distance(pos, closestWorld) < exitDistance) return;

        played = true;
        if (source == null)
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;   // 2D: 음성은 위치와 무관하게 들린다
        }
        source.PlayOneShot(voiceClip, volume);
        StartCoroutine(ShowSubtitle());
    }

    // 머리(카메라) 정중앙 정면에 흰색 bold 자막을 띄운다. 머리를 따라다닌다.
    private IEnumerator ShowSubtitle()
    {
        Camera cam = Camera.main;
        if (cam == null && localPlayer != null) cam = localPlayer.GetComponentInChildren<Camera>();
        if (cam == null) yield break;

        var go = new GameObject("Stage2TrainExitSubtitle");
        go.transform.SetParent(cam.transform, false);
        go.transform.localPosition = new Vector3(0f, 0f, subtitleDistance);
        go.transform.localRotation = Quaternion.identity;

        var tmp = go.AddComponent<TextMeshPro>();
        if (fontAsset != null) tmp.font = fontAsset;
        tmp.text = subtitleText;
        tmp.fontSize = subtitleFontSize;
        tmp.fontStyle = FontStyles.Bold;
        tmp.color = Color.white;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableWordWrapping = false;
        tmp.overflowMode = TextOverflowModes.Overflow;
        tmp.rectTransform.sizeDelta = new Vector2(10f, 3f);

        // mp3가 끝나는 시점에 페이드아웃이 끝나도록 한다.
        float total = Mathf.Max(minSubtitleSeconds, voiceClip.length);
        float fade = Mathf.Min(subtitleFadeSeconds, total);
        yield return new WaitForSeconds(total - fade);

        for (float t = 0f; t < fade; t += Time.deltaTime)
        {
            if (tmp == null) yield break;
            tmp.alpha = 1f - t / fade;
            yield return null;
        }
        if (go != null) Destroy(go);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireCube(regionCenter, regionSize + Vector3.one * (2f * exitDistance / Mathf.Max(0.0001f, transform.lossyScale.x)));
    }
}
