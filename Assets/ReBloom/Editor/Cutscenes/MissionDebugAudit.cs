using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ReBloom.Cutscenes;

namespace ReBloom.EditorTools.Cutscenes
{
    public static class MissionDebugAudit
    {
        public static string OfflineStatus = "not started";
        public static async void StartOffline()
        {
            try
            {
                if (!EditorApplication.isPlaying) throw new Exception("PlayMode only");
                var manager = NetworkManager.Instance;
                if (manager == null || manager.Runner != null) throw new Exception("Expected fresh StartScene without Runner");
                manager.CreateRunner();
                var result = await manager.Runner.StartGame(new Fusion.StartGameArgs {
                    GameMode = Fusion.GameMode.Single,
                    SceneManager = manager.GetComponent<Fusion.NetworkSceneManagerDefault>(),
                    Scene = manager.GetSceneRef("Stage1")
                });
                OfflineStatus = result.Ok ? "offline single-peer ready" : result.ToString();
            }
            catch (Exception ex) { OfflineStatus = ex.ToString(); }
        }
        public static string PlayStep(bool execute)
        {
            var scene = SceneManager.GetActiveScene();
            var missions = MissionDebugControl.Collect(scene);
            var report = new List<string> { OfflineStatus, scene.name, "busy=" + MissionDebugControl.Busy(scene) };
            foreach (var m in missions)
            {
                string reason = MissionDebugControl.BlockReason(m, scene);
                report.Add(m.title + " done=" + m.complete() + " current=" + m.current() + " block=" + reason);
                if (execute && reason.Length == 0)
                {
                    report.Add("execute=" + MissionDebugControl.Execute(m, scene));
                    report.Add("duplicateBlocked=" + !MissionDebugControl.Execute(m, scene));
                    execute = false;
                }
            }
            string text = string.Join("\n", report);
            File.AppendAllText("Library/MissionDebug-offline-audit.txt", text + "\n---\n");
            return text;
        }
        public static void LoadStage(string name)
        {
            var manager = NetworkManager.Instance;
            manager.Runner.LoadScene(manager.GetSceneRef(name));
        }
        [Serializable] public class Report { public List<string> passed = new List<string>(); public List<string> failed = new List<string>(); }
        public static string Run()
        {
            if (EditorApplication.isPlaying) throw new Exception("EditMode only");
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) throw new Exception("Unsaved scene; audit aborted");
            var report = new Report();
            Action<bool, string> check = (ok, name) => { (ok ? report.passed : report.failed).Add(name); };
            var counts = new[] { 3, 6, 5 };
            var entries = new[] { 5, 6, 12 };
            var previews = new[] { 4, 4, 11 };
            for (int stage = 1; stage <= 3; stage++)
            {
                var scene = EditorSceneManager.OpenScene(CutsceneRegistry.SceneFolder + "Stage" + stage + ".unity", OpenSceneMode.Additive);
                try
                {
                    var manager = CutsceneRegistry.Find(scene);
                    var missions = MissionDebugControl.Collect(scene);
                    check(missions.Count == counts[stage - 1], scene.name + " mission count " + missions.Count);
                    check(manager != null && manager.entries.Count == entries[stage - 1], scene.name + " registry preserved");
                    check(manager.entries.Count(e => CutscenePreviewRunner.Supports(e.controller)) == previews[stage - 1], scene.name + " preview capabilities preserved");
                    foreach (var mission in missions)
                    {
                        check(mission.manager != null && mission.tutorial != null, scene.name + " references: " + mission.title);
                        var before = mission.complete();
                        check(!mission.current(), scene.name + " no unspawned progression: " + mission.title);
                        check(MissionDebugControl.BlockReason(mission, scene).Length > 0, scene.name + " EditMode blocked: " + mission.title);
                        check(!MissionDebugControl.Execute(mission, scene) && mission.complete() == before, scene.name + " blocked command unchanged: " + mission.title);
                    }
                    var roots = scene.GetRootGameObjects();
                    check(roots.SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)).All(c => c == null || !(c is Fusion.NetworkBehaviour n) || n.Object == null || !n.Object.IsValid), scene.name + " unspawned objects safe");
                }
                catch (Exception ex) { report.failed.Add("Stage" + stage + ": " + ex); }
                finally { EditorSceneManager.CloseScene(scene, true); }
            }
            string json = JsonUtility.ToJson(report, true);
            File.WriteAllText("Library/MissionDebug-edit-audit.json", json);
            return json;
        }
    }
}
