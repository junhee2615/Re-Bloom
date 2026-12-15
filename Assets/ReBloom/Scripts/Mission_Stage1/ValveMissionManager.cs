using System;
using UnityEngine;
using Fusion;

public class ValveMissionManager : NetworkBehaviour
{
    public static event Action MissionCleared;

    public ValveRotate valve;

    [Range(0f, 1f)]
    public float stability;

    [Networked]
    public NetworkBool isMissionClear { get; set; }

    // public GameObject gameClearText;

    private bool clearEventRaised;

    [Header("Valve Clear Sound")]
    [SerializeField] private AudioSource valveCompleteAudioSource;
    [SerializeField] private AudioSource waterLoopAudioSource;

    [SerializeField] private AudioClip valveCompleteClip;
    [SerializeField] private AudioClip waterLoopClip;

    void Update()
    {
        if (Object == null || !Object.IsValid)
            return;

        float angle = valve.CurrentAngle;
       
        if (angle > 180)
            angle -= 360;

        float normalized = Mathf.Abs(angle) / 90f;
        stability = Mathf.Clamp01(normalized);

        //if (gameClearText != null)
        //    gameClearText.SetActive(isMissionClear);

        if (isMissionClear && !clearEventRaised)
        {
            clearEventRaised = true;

            PlayClearAudio();

            MissionCleared?.Invoke();
        }

        if (!HasStateAuthority)
            return;

        if (isMissionClear)
            return;

        if (stability >= 0.9f)
        {
            isMissionClear = true;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEvent()
    {
        MissionCleared = null;
    }

    // Shared local presentation; deliberately contains no clear flag, authority check, or event.
    private void PlayClearAudio()
    {
        if (valveCompleteAudioSource != null && valveCompleteClip != null)
            valveCompleteAudioSource.PlayOneShot(valveCompleteClip);
        if (waterLoopAudioSource != null && waterLoopClip != null)
        {
            waterLoopAudioSource.clip = waterLoopClip;
            waterLoopAudioSource.loop = true;
            waterLoopAudioSource.PlayDelayed(0.2f);
        }
    }
}
