using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ReBloom.Cutscenes;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ReBloom.EditorTools.Cutscenes
{
    // Deliberately audited contracts. Never invoke a mission's completion/repair entry point.
    internal sealed class CutscenePreviewSession
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly HashSet<string> supported = new HashSet<string> {
            "ValveMissionManager", "LeverMissionManager", "Stage1XRCutsceneRigFollower", "TrainDepartureManager",
            "Mission1ClearCutscene", "Stage2SkyCutscene", "RootDiscoveryCutscene", "Stage2TeleporterCutscene",
            "SolarPanelRepairCutscene", "SolarFacilityClearCutscene", "Stage3TeleporterCutscene", "Stage3RiverCutscene",
            "WaterfrontTeleporterCutscene", "WaterCoreClearCutscene", "PlantCoreClearCutscene", "ElectricityClearEffect",
            "GreenhouseClearCutscene", "Stage3EndingCutscene", "EndingCredits" };
        readonly MonoBehaviour target;
        readonly string kind;
        readonly CutscenePreviewSnapshot snapshot;
        readonly bool restartStart;
        CutscenePreviewHost host;
        Camera viewer;
        public bool Busy => host != null && host.Busy;
        public string Failure => host != null ? host.Failure : null;
        public int RestoredTransforms => snapshot.TransformCount;
        public int TransformDifferences => snapshot.LastTransformDifferences;
        public int EnvironmentDifferences => snapshot.LastEnvironmentDifferences;
        public string[] RestoreErrors => snapshot.Errors.ToArray();
        public static bool Supports(Component c) => c != null && supported.Contains(c.GetType().Name);
        public static string RequiredReferenceReason(Component c)
        {
            string[] required = Array.Empty<string>();
            switch (c.GetType().Name)
            {
                case "Stage1XRCutsceneRigFollower": required = new[] { "playableDirector", "cutsceneCamera" }; break;
                case "Mission1ClearCutscene": required = new[] { "shot1Start", "shot1End", "shot2Start", "shot2End" }; break;
                case "Stage2SkyCutscene": required = new[] { "skyShot.shotCamera", "treeShot.shotCamera", "fishShot.shotCamera" }; break;
                case "RootDiscoveryCutscene": required = new[] { "shotCamera", "shotEnd" }; break;
                case "Stage2TeleporterCutscene": required = new[] { "teleporterShot.shotCamera" }; break;
                case "SolarFacilityClearCutscene": required = new[] { "shotPoint" }; break;
                case "Stage3TeleporterCutscene": required = new[] { "teleporterCutsceneShot" }; break;
                case "Stage3RiverCutscene": required = new[] { "shotCamera" }; break;
                case "WaterfrontTeleporterCutscene": case "WaterCoreClearCutscene": required = new[] { "startShot", "endShot" }; break;
                case "PlantCoreClearCutscene": required = new[] { "startShot", "endShot", "seedButton" }; break;
                case "GreenhouseClearCutscene": required = new[] { "electricityShot", "waterFlowerShot", "treeShot", "finalShot" }; break;
                case "Stage3EndingCutscene": required = new[] { "director", "cutsceneBrain" }; break;
                case "SolarPanelRepairCutscene":
                    var panels = Get(c, "panels") as IEnumerable;
                    if (panels == null || !panels.Cast<object>().Any()) return "No panel presentations registered.";
                    foreach (var panel in panels) foreach (var field in new[] { "reflector", "shotPoint", "cleanView" })
                        if (!(Get(panel, field) is Object reference) || reference == null) return "Panel required reference missing: " + field;
                    break;
            }
            foreach (var path in required)
            {
                object value = c; foreach (var part in path.Split('.')) value = Get(value, part);
                if (value == null || value is Object obj && obj == null) return "Required reference missing: " + path;
            }
            return "";
        }
        public static string Capability(Component c)
        {
            if (c == null) return "Controller missing";
            switch (c.GetType().Name)
            {
                case "GeneratorMissionManager": return "Progress trigger only: generators set networked completion; no standalone presentation.";
                case "PlantClearSequence": return "Progress trigger only: preview Stage2SkyCutscene for its presentation.";
                case "RootMissionManager": return "Progress orchestrator only: preview RootDiscoveryCutscene / Stage2TeleporterCutscene.";
                case "PlayableDirector": return "Legacy Timeline has unbound animation tracks. No binding is guessed.";
                default: return Supports(c) ? "Local presentation preview; progress callbacks suppressed; captured state restored." : "No audited independent playback contract.";
            }
        }
        internal static object Get(object o, string name) => o?.GetType().GetField(name, Flags)?.GetValue(o);
        internal static void Set(object o, string name, object value) { var f = o?.GetType().GetField(name, Flags); if (f != null) f.SetValue(o, value); }
        internal static object Call(object o, string name, params object[] args)
        {
            var methods = o.GetType().GetMethods(Flags).Where(m => m.Name == name && m.GetParameters().Length == args.Length).ToArray();
            var method = methods.FirstOrDefault(m => m.GetParameters().Select((p, i) => args[i] == null || p.ParameterType.IsInstanceOfType(args[i])).All(x => x));
            if (method == null) throw new MissingMethodException(o.GetType().Name, name);
            return method.Invoke(o, args);
        }
        void Optional(object o, string name, params object[] args)
        { if (o != null && o.GetType().GetMethods(Flags).Any(m => m.Name == name && m.GetParameters().Length == args.Length)) Call(o, name, args); }
        public CutscenePreviewSession(CutsceneEntry entry)
        {
            target = (MonoBehaviour)entry.controller; kind = target.GetType().Name;
            // Only helpers owned by the selected presentation may lose their newly-started coroutines.
            var helpers = new HashSet<string>();
            switch (kind)
            {
                case "TrainDepartureManager": helpers.UnionWith(new[] { "Stage1RestoredBgm" }); break;
                case "Mission1ClearCutscene": helpers.Add("WaterPurify"); break;
                case "Stage2SkyCutscene": helpers.UnionWith(new[] { "PlantClearSequence", "PlantRevive" }); break;
                case "Stage3RiverCutscene": helpers.Add("RisingWater"); break;
                case "WaterCoreClearCutscene": helpers.Add("WaterFlowAnimator"); break;
                case "PlantCoreClearCutscene": helpers.UnionWith(new[] { "PlantCoreSeedButton", "PlantCoreParticle" }); break;
                case "GreenhouseClearCutscene": helpers.UnionWith(new[] { "RisingWater", "PlantCoreFlowerBloom", "PlantCoreTreeGrow", "ElectricityClearEffect", "Stage3RestoredBgm" }); break;
                case "Stage3EndingCutscene": helpers.UnionWith(new[] { "VegetationGrowth", "Stage3RestoredBgm", "EndingResonanceVisual" }); break;
                case "EndingCredits": helpers.Add("Stage3EndingCutscene"); break;
            }
            var touched = CutscenePreviewSnapshot.Components(target.gameObject.scene).OfType<MonoBehaviour>()
                .Where(b => b == target || helpers.Contains(b.GetType().Name)).ToArray();
            snapshot = new CutscenePreviewSnapshot(target.gameObject.scene, touched);
            restartStart = Get(target, "runtimeCamera") == null && Get(target, "xrReady") is bool ready && !ready;
        }
        public void Start()
        {
            CutscenePreviewContext.Begin();
            // Root's authored UI is shown, but has no XR poke target in an offline desktop preview.
            foreach (var poke in CutscenePreviewSnapshot.Components(target.gameObject.scene).OfType<Behaviour>().Where(b => b.GetType().Name == "XRPokeFollowAffordance")) poke.enabled = false;
            var root = new GameObject("XR Origin (Editor Preview)");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, target.gameObject.scene);
            host = root.AddComponent<CutscenePreviewHost>();
            var cameraGO = new GameObject("Preview Viewer", typeof(Camera), typeof(AudioListener)); cameraGO.transform.SetParent(root.transform, false);
            viewer = cameraGO.GetComponent<Camera>(); viewer.depth = 90; viewer.nearClipPlane = .05f;
            var pose = FindPose(target);
            if (pose != null) viewer.transform.SetPositionAndRotation(pose.position, pose.rotation);
            else
            {
                var spawn = CutscenePreviewSnapshot.Components(target.gameObject.scene).OfType<Transform>().FirstOrDefault(t => t.name == "HostSpawnPoint") ??
                    CutscenePreviewSnapshot.Components(target.gameObject.scene).OfType<Transform>().FirstOrDefault(t => t.name == "SpawnPoint");
                if (spawn != null) viewer.transform.SetPositionAndRotation(spawn.position + Vector3.up * 1.6f, spawn.rotation);
            }
            if (kind == "TrainDepartureManager" && Get(target, "boardingZone") is Collider boarding)
                viewer.transform.position = boarding.bounds.center + Vector3.up;
            CutscenePreviewContext.ViewerCamera = viewer;
            var fade = MakeFade(viewer.transform);
            fade.SetAlpha(0);
            // Native fallback implementations remain the preferred path.
            bool native = new[] { "WaterCoreClearCutscene", "PlantCoreClearCutscene", "GreenhouseClearCutscene", "Stage3RiverCutscene", "Stage3EndingCutscene" }.Contains(kind);
            if (native) viewer.enabled = false;
            else if (Get(target, "xrReady") is bool)
            {
                Set(target, "runtimeCamera", viewer); Set(target, "xrHead", viewer.transform); Set(target, "xrOrigin", root.transform);
                Set(target, "screenFade", fade); Set(target, "xrReady", true);
                Optional(target, "EnsureWaterAudioSources");
                Optional(target, "ResolveFlash");
            }
            host.Run(Play());
        }
        static ScreenFade MakeFade(Transform parent)
        {
            // Reuse the authored XR fade and restore-flash visuals, without instantiating its XR/network rig.
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ReBloom/Prefabs/Characters/XR Origin (XR Rig).prefab");
            var authored = prefab != null ? prefab.GetComponentInChildren<ScreenFade>(true) : null;
            ScreenFade fade;
            if (authored != null) { fade = Object.Instantiate(authored.gameObject, parent).GetComponent<ScreenFade>(); fade.gameObject.SetActive(true); }
            else
            {
                var go = new GameObject("Preview Fade", typeof(Canvas), typeof(CanvasGroup), typeof(ScreenFade)); go.transform.SetParent(parent, false);
                var canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 32000;
                var image = new GameObject("Black", typeof(RectTransform), typeof(Image)); image.transform.SetParent(go.transform, false);
                var rect = (RectTransform)image.transform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
                image.GetComponent<Image>().color = Color.black; image.GetComponent<Image>().raycastTarget = false;
                var group = go.GetComponent<CanvasGroup>(); group.alpha = 0; group.blocksRaycasts = false;
                fade = go.GetComponent<ScreenFade>(); Set(fade, "canvasGroup", group);
            }
            if (prefab != null)
            {
                var flash = prefab.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Stage1RestoreFlash");
                if (flash != null) Object.Instantiate(flash.gameObject, parent).SetActive(true);
            }
            return fade;
        }
        static Transform FindPose(object owner)
        {
            foreach (var name in new[] { "shot1Start", "startShot", "shotPoint", "cutsceneCamera", "electricityShot", "teleporterShot", "teleporterCutsceneShot", "skyShot", "panels" })
            {
                var value = Get(owner, name); if (value is Transform t) return t; if (value is Component c) return c.transform;
                if (value is Array a && a.Length > 0) value = a.GetValue(0);
                var nested = Get(value, "shotCamera") as Component ?? Get(value, "shotPoint") as Component;
                if (nested != null) return nested.transform;
            }
            var b = Get(owner, "boardingZone") as Collider;
            return b != null ? b.transform : null;
        }
        IEnumerator WaitForPresentation()
        {
            yield return null;
            while (CutsceneRegistry.IsPlaying(target)) yield return null;
        }
        IEnumerator Play()
        {
            switch (kind)
            {
                case "ValveMissionManager": Call(target, "PlayClearAudio"); yield return new WaitForSeconds(3); break;
                case "LeverMissionManager": yield return (IEnumerator)Call(target, "PreviewRestorationVisuals"); break;
                case "Stage1XRCutsceneRigFollower": Call(target, "PlayCutscene"); yield return WaitForPresentation(); break;
                case "TrainDepartureManager": yield return (IEnumerator)Call(target, "DepartureRoutine"); break;
                case "Mission1ClearCutscene": RequireStarted(Call(target, "TryPlay", new object[] { null })); yield return WaitForPresentation(); break;
                case "Stage2SkyCutscene":
                    var sequence = CutscenePreviewSnapshot.Components(target.gameObject.scene).First(c => c.GetType().Name == "PlantClearSequence");
                    RequireStarted(Call(target, "TryPlay", sequence)); yield return WaitForPresentation(); break;
                case "RootDiscoveryCutscene": yield return (IEnumerator)Call(target, "Play"); break;
                case "Stage2TeleporterCutscene": RequireStarted(Call(target, "TryPlay")); yield return WaitForPresentation(); break;
                case "SolarPanelRepairCutscene":
                    foreach (var entry in (IEnumerable)Get(target, "panels"))
                    {
                        if (entry == null || Get(entry, "reflector") == null || Get(entry, "shotPoint") == null) continue;
                        CutscenePreviewContext.ShowRepaired(Get(entry, "cleanView") as Component);
                        Call(target, "StartCutscene", entry); yield return WaitForPresentation();
                    }
                    break;
                case "SolarFacilityClearCutscene":
                    foreach (var c in CutscenePreviewSnapshot.Components(target.gameObject.scene).Where(c => c.GetType().Name == "SolarPanelCleanView")) CutscenePreviewContext.ShowRepaired(c);
                    Call(target, "EditorTestPlay"); yield return WaitForPresentation(); break;
                case "Stage3TeleporterCutscene": case "WaterfrontTeleporterCutscene":
                    RequireStarted(Call(target, "TryPlay", true)); yield return WaitForPresentation(); break;
                case "Stage3RiverCutscene": case "Stage3EndingCutscene": Call(target, "DebugPlay"); yield return WaitForPresentation(); break;
                case "WaterCoreClearCutscene": case "PlantCoreClearCutscene": case "GreenhouseClearCutscene":
                    Call(target, "SetupPreviewMode"); RequireStarted(Call(target, "TryPlay", true)); yield return WaitForPresentation(); break;
                case "ElectricityClearEffect":
                    var greenhouse = CutscenePreviewSnapshot.Components(target.gameObject.scene).FirstOrDefault(c => c.GetType().Name == "GreenhouseClearCutscene");
                    var electricityPose = Get(greenhouse, "electricityShot") as Transform;
                    if (electricityPose != null) viewer.transform.SetPositionAndRotation(electricityPose.position, electricityPose.rotation);
                    Call(target, "PlayPreview"); yield return new WaitForSeconds(3); break;
                case "EndingCredits":
                    var source = Get(target, "liveShotSource");
                    if (source != null) foreach (var actor in (IEnumerable)Get(source, "actors"))
                    {
                        var actorRoot = Get(actor, "root") as GameObject; if (actorRoot == null) continue;
                        Set(actor, "homePosition", actorRoot.transform.position); Set(actor, "homeRotation", actorRoot.transform.rotation);
                        Call(source, "PrepareActor", actor); Call(source, "PrepareFootsteps", actor);
                    }
                    Call(target, "Play", viewer); yield return WaitForPresentation(); break;
                default: throw new InvalidOperationException("Unsupported preview contract.");
            }
        }
        static void RequireStarted(object result) { if (result is bool accepted && !accepted) throw new InvalidOperationException("Native presentation rejected playback. Check required shot references."); }
        public void Restore()
        {
            try
            {
                if (host != null) host.StopAllCoroutines();
                if (kind == "RootDiscoveryCutscene") Optional(target, "Cancel");
                if (kind == "EndingCredits") { Optional(target, "StopVideos"); Optional(Get(target, "liveShotSource"), "EndWaveShot"); }
                Optional(target, "ForceCleanup"); Optional(target, "CleanupPersistentGlows");
            }
            finally
            {
                try { snapshot.Restore(); }
                finally { CutscenePreviewContext.End(); }
                // The native initialization coroutine had been waiting for XR; retain that behavior after rollback.
                if (restartStart && target != null && target.isActiveAndEnabled)
                {
                    if (kind == "Stage1XRCutsceneRigFollower" && Get(target, "playableDirector") is PlayableDirector director)
                    {
                        // Start subscribes before waiting for XR. Replace, never duplicate, those subscriptions.
                        director.played -= (Action<PlayableDirector>)Delegate.CreateDelegate(typeof(Action<PlayableDirector>), target, target.GetType().GetMethod("OnDirectorPlayed", Flags));
                        director.stopped -= (Action<PlayableDirector>)Delegate.CreateDelegate(typeof(Action<PlayableDirector>), target, target.GetType().GetMethod("OnDirectorStopped", Flags));
                    }
                    var start = target.GetType().GetMethod("Start", Flags);
                    if (start != null && typeof(IEnumerator).IsAssignableFrom(start.ReturnType)) target.StartCoroutine((IEnumerator)start.Invoke(target, null));
                }
            }
        }
    }
}
