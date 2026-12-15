using System;
using System.Collections.Generic;
using System.Linq;
using ReBloom.Cutscenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ReBloom.EditorTools.Cutscenes
{
    [InitializeOnLoad]
    public static class CutscenePreviewRunner
    {
        static readonly Queue<CutsceneEntry> queue = new Queue<CutsceneEntry>();
        static CutsceneEntry current;
        static CutscenePreviewSession session;
        static double started;
        public static string Status { get; private set; } = "Ready";
        public static string CurrentId => current != null ? current.id : "";
        public static bool IsRunning => session != null || queue.Count > 0;
        public static int CompletedCount { get; private set; }
        public static int LastRestoredTransforms { get; private set; }
        public static int LastTransformDifferences { get; private set; }
        public static int LastEnvironmentDifferences { get; private set; }
        public static string[] LastRestoreErrors { get; private set; } = Array.Empty<string>();
        public static event Action Changed;
        static CutscenePreviewRunner()
        {
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.ExitingPlayMode) Stop(); };
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorSceneManager.sceneClosing += (s, removing) => Stop();
        }
        public static bool Supports(Component c) => CutscenePreviewSession.Supports(c);
        public static string Capability(Component c) => CutscenePreviewSession.Capability(c);
        public static string BlockReason(CutsceneEntry e)
        {
            if (e == null || e.controller == null) return "Controller missing.";
            if (!Supports(e.controller)) return Capability(e.controller);
            var missing = CutscenePreviewSession.RequiredReferenceReason(e.controller); if (missing.Length != 0) return missing;
            if (!EditorApplication.isPlaying) return "Open this stage in standalone Play Mode to preview.";
            if (EditorApplication.isPaused) return "Resume Play Mode first.";
            if (Object.FindObjectsByType<Fusion.NetworkRunner>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length != 0)
                return "NetworkRunner exists. Preview is disabled in real network sessions.";
            if (Object.FindObjectsByType<HardwareRig>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length != 0)
                return "HardwareRig exists. Preview requires a standalone scene without XR players.";
            if (!(e.controller is MonoBehaviour b) || !b.isActiveAndEnabled || !b.gameObject.scene.isLoaded) return "Controller must be active in the loaded stage.";
            foreach (var manager in Object.FindObjectsByType<CutsceneManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                foreach (var entry in manager.entries)
                    if (CutsceneRegistry.IsPlaying(entry.controller)) return "Another presentation is playing.";
            return "";
        }
        public static bool Play(CutsceneEntry e)
        {
            if (IsRunning) return false;
            var reason = BlockReason(e); if (reason.Length != 0) { Status = reason; Changed?.Invoke(); return false; }
            CompletedCount = 0; queue.Enqueue(e); return StartNext();
        }
        public static bool PlayAll(CutsceneManager manager)
        {
            if (IsRunning || manager == null) return false;
            var items = manager.entries.Where(e => Supports(e.controller)).ToArray();
            if (items.Length == 0) { Status = "No supported presentations."; Changed?.Invoke(); return false; }
            foreach (var e in items) { var why = BlockReason(e); if (why.Length != 0) { Status = why; Changed?.Invoke(); return false; } }
            CompletedCount = 0; foreach (var e in items) queue.Enqueue(e); return StartNext();
        }
        static bool StartNext()
        {
            if (queue.Count == 0) { Status = "Completed / restored"; Changed?.Invoke(); return true; }
            current = queue.Dequeue(); var reason = BlockReason(current);
            if (reason.Length != 0) { Stop(); Status = reason; return false; }
            try
            {
                session = new CutscenePreviewSession(current); session.Start();
                started = EditorApplication.timeSinceStartup; Status = "Preview: " + current.title; Changed?.Invoke(); return true;
            }
            catch (Exception ex) { Stop(); Status = "Preview failed: " + ex.GetBaseException().Message; Debug.LogException(ex); return false; }
        }
        static void Tick()
        {
            if (session == null) return;
            if (!EditorApplication.isPlaying || current?.controller == null) { Stop(); return; }
            if (Object.FindObjectsByType<Fusion.NetworkRunner>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length != 0 ||
                Object.FindObjectsByType<HardwareRig>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length != 0)
            { Stop(); Status = "Stopped: network/XR entered scene."; return; }
            if (EditorApplication.timeSinceStartup - started > 600) { Stop(); Status = "Stopped: preview exceeded 600 seconds."; return; }
            if (EditorApplication.isPaused || session.Busy) return;
            string failure = session.Failure;
            FinishCurrent();
            if (!string.IsNullOrEmpty(failure) || LastRestoreErrors.Length > 0 || LastTransformDifferences != 0 || LastEnvironmentDifferences != 0)
            {
                queue.Clear(); Status = "Preview/restore failed: " + failure + "; transform differences=" + LastTransformDifferences + "; environment differences=" + LastEnvironmentDifferences + "; " + string.Join("; ", LastRestoreErrors);
                Debug.LogError(Status); Changed?.Invoke(); return;
            }
            CompletedCount++; StartNext();
        }
        static void FinishCurrent()
        {
            var state = session; var entry = current; session = null; current = null;
            if (state == null) return;
            try { state.Restore(); }
            catch (Exception ex) { LastRestoreErrors = new[] { ex.ToString() }; Debug.LogException(ex); return; }
            LastRestoredTransforms = state.RestoredTransforms;
            LastTransformDifferences = state.TransformDifferences; LastEnvironmentDifferences = state.EnvironmentDifferences; LastRestoreErrors = state.RestoreErrors;
            Debug.Log("[CutscenePreview] Restored " + entry?.controller?.GetType().Name + ": transforms=" + LastRestoredTransforms + ", differences=" + LastTransformDifferences + ", environmentDifferences=" + LastEnvironmentDifferences + ", errors=" + string.Join("; ", LastRestoreErrors));
        }
        public static void Stop()
        {
            queue.Clear();
            try { FinishCurrent(); Status = LastRestoreErrors.Length == 0 && LastTransformDifferences == 0 && LastEnvironmentDifferences == 0 ? "Stopped / captured preview state restored" : "Stopped / restore needs attention: " + string.Join("; ", LastRestoreErrors); }
            catch (Exception ex) { Status = "Restore failed: " + ex.GetBaseException().Message; Debug.LogException(ex); }
            Changed?.Invoke();
        }
        public static void ResetPreview() => Stop();
    }
}
