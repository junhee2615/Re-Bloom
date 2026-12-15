using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace ReBloom.Cutscenes
{
    /// <summary>Editor presentation scope. Always false in a player; never a replacement for Fusion authority.</summary>
    public static class CutscenePreviewContext
    {
#if UNITY_EDITOR
        public static bool IsActive { get; private set; }
        public static Camera ViewerCamera { get; set; }
        static readonly HashSet<int> repairedViews = new HashSet<int>();
        public static void Begin() { IsActive = true; repairedViews.Clear(); }
        public static void End() { repairedViews.Clear(); ViewerCamera = null; IsActive = false; }
        public static void ShowRepaired(Component view) { if (view != null) repairedViews.Add(view.GetInstanceID()); }
        public static bool ShowsRepaired(Component view) => IsActive && view != null && repairedViews.Contains(view.GetInstanceID());
#else
        public static bool IsActive => false;
        public static bool ShowsRepaired(Component view) => false;
#endif
        // River's authored visual callbacks are RisingWater.Play and AudioSource.Play.
        // In Preview, never dispatch arbitrary listeners which may be mission/RPC callbacks.
        public static void InvokeRiverVisuals(UnityEvent callbacks)
        {
            if (!IsActive) { callbacks?.Invoke(); return; }
            if (callbacks == null) return;
            for (int i = 0; i < callbacks.GetPersistentEventCount(); i++)
            {
                if (callbacks.GetPersistentListenerState(i) == UnityEventCallState.Off) continue;
                if (callbacks.GetPersistentMethodName(i) != "Play") continue;
                var target = callbacks.GetPersistentTarget(i);
                if (target is ReBloom.Water.RisingWater water) water.Play();
                else if (target is AudioSource audio) audio.Play();
            }
        }
    }
}
