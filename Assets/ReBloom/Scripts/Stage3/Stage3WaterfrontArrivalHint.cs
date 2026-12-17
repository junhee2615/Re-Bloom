using System.Collections;
using TMPro;
using UnityEngine;

/// <summary>
/// Stage3: WaterfrontToBuildingTeleporter 앞(WaterfrontSpawnPoint)에 도착한 뒤,
/// 도착한 자리에서 exitDistance(기본 1.5m) 이상 걸어 나오면 머리 정중앙에 힌트 자막을 1번 띄운다.
/// Player_mental / Player_ear 모두에게 보이며, 각자 자기가 걸어 나온 시점에 뜬다.
/// </summary>
public sealed class Stage3WaterfrontArrivalHint : MonoBehaviour
{
    [Tooltip("텔레포터로 수변에 도착하는 지점 (WaterfrontSpawnPoint)")]
    [SerializeField] private Transform arrivalPoint;
    [Tooltip("도착한 자리에서 이만큼(m, 수평) 멀어지면 자막을 띄운다.")]
    [SerializeField] private float exitDistance = 1.5f;

    [Header("자막")]
    [SerializeField] private TMP_FontAsset fontAsset;
    [SerializeField, TextArea(2, 4)] private string subtitleText =
        "개천 쪽에 발판이 있는 것 같은데..?\n계단을 이용해서 밑으로 내려가보자!";
    [SerializeField] private float subtitleDistance = 1.5f;
    [Tooltip("자막 글자 크기. 값을 키우면 커진다.")]
    [SerializeField] private float subtitleFontSize = 4f;
    [Tooltip("자막이 떠 있는 전체 시간(초). 마지막 subtitleFadeSeconds 동안 페이드아웃한다.")]
    [SerializeField] private float subtitleSeconds = 5f;
    [SerializeField] private float subtitleFadeSeconds = 1f;

    // 텔레포트로 도착했는지는 "머리 위치가 한 프레임에 크게 점프해 도착 지점 근처에 떨어졌는가"로 본다.
    // 리그 루트 위치나 도착 지점과의 정확한 일치에 기대지 않아, 머리 오프셋·이동 방식에 영향받지 않는다.
    private const float TeleportJumpDistance = 3f;
    private const float ArrivalRadius = 4f;

    [SerializeField] private bool debugLog;

    private Stage3RiverCutscene riverCutscene;
    private WaterfrontTeleporterCutscene waterfrontCutscene;
    private bool arrived;
    private bool shown;
    private Vector3 arrivalHeadPosition;
    private Vector3 lastHeadPosition;
    private bool hasLastHead;

    // 텔레포트(RPC)와 XR 이동이 모두 반영된 뒤 위치를 본다.
    private void LateUpdate()
    {
        if (shown || arrivalPoint == null) return;

        // 컷씬은 XR Origin 을 멀리 옮기므로 그동안은 판정하지 않는다.
        if (riverCutscene == null) riverCutscene = FindFirstObjectByType<Stage3RiverCutscene>();
        if (waterfrontCutscene == null) waterfrontCutscene = FindFirstObjectByType<WaterfrontTeleporterCutscene>();

        Camera cam = Camera.main;
        if (cam == null) { hasLastHead = false; return; }

        Vector3 head = cam.transform.position;

        if ((riverCutscene != null && riverCutscene.IsPlaying) ||
            (waterfrontCutscene != null && waterfrontCutscene.IsPlaying))
        {
            hasLastHead = false;   // 컷씬이 끝나 XR 이 복원될 때의 점프를 텔레포트로 오인하지 않는다.
            return;
        }

        if (!arrived)
        {
            bool jumped = hasLastHead && Vector3.Distance(head, lastHeadPosition) > TeleportJumpDistance;
            lastHeadPosition = head;
            hasLastHead = true;

            if (!jumped) return;
            if (HorizontalDistance(head, arrivalPoint.position) > ArrivalRadius ||
                Mathf.Abs(head.y - arrivalPoint.position.y) > 3f)
                return;

            arrived = true;
            arrivalHeadPosition = head;
            if (debugLog) Debug.Log($"[WaterfrontHint] 도착 감지: head={head}", this);
            return;
        }

        if (HorizontalDistance(head, arrivalHeadPosition) < exitDistance) return;

        shown = true;
        if (debugLog) Debug.Log("[WaterfrontHint] 자막 표시", this);
        StartCoroutine(ShowSubtitle(cam));
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    // 머리(카메라) 정중앙 정면에 흰색 bold 자막을 띄운다. 머리를 따라다닌다.
    private IEnumerator ShowSubtitle(Camera cam)
    {
        var go = new GameObject("Stage3WaterfrontHintSubtitle");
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

        float fade = Mathf.Min(subtitleFadeSeconds, subtitleSeconds);
        yield return new WaitForSeconds(subtitleSeconds - fade);

        for (float t = 0f; t < fade; t += Time.deltaTime)
        {
            if (tmp == null) yield break;
            tmp.alpha = 1f - t / fade;
            yield return null;
        }
        if (go != null) Destroy(go);
    }
}
