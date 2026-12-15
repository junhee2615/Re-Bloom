using Fusion;
using System;
using UnityEngine;

public class GeneratorMissionManager : NetworkBehaviour
{
    public static event Action AllGeneratorsRepaired;

    [Networked]
    public NetworkBool IsGeneratorClear { get; set; }

    private bool clearEventRaised;

    private void Update()
    {
        if (Object == null || !Object.IsValid)
            return;

        if (IsGeneratorClear && !clearEventRaised)
        {
            clearEventRaised = true;
            AllGeneratorsRepaired?.Invoke();
        }
    }

    public void SetGeneratorClear()
    {
        if (!HasStateAuthority) return;

        IsGeneratorClear = true;
    }

    public override void Spawned()
    {
        Debug.Log($"{name} Spawned!");
    }

    // Presentation receiver is available to packaged clients; there is no player debug UI.
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_PlayDebugRepairAudio()
    {
        foreach (var socket in FindObjectsByType<SocketTrigger>(FindObjectsSortMode.None))
            if (socket.MissionManager == this) socket.PlayCompletionAudio();
    }

#if UNITY_EDITOR
    public void EditorCompleteWithPresentation()
    {
        if (!Application.isPlaying || Object == null || !Object.IsValid || !HasStateAuthority || IsGeneratorClear) return;
        RPC_PlayDebugRepairAudio();
        SetGeneratorClear(); // Update raises the original completion event on every peer.
    }
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEvent()
    {
        AllGeneratorsRepaired = null;
    }
}
