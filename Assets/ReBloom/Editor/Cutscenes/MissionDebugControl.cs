using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Fusion;
using ReBloom.Cutscenes;
using ReBloom.Solar;
using ReBloom.Electricity;
using ReBloom.Water;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ReBloom.EditorTools.Cutscenes
{
    /// <summary>Editor-only, audited mission inputs. Never creates a preview snapshot or resets gameplay.</summary>
    internal static class MissionDebugControl
    {
        internal sealed class Mission
        {
            public string title;
            public Component manager;
            public NetworkBehaviour authority, tutorial;
            public Func<bool> complete, current;
            public Func<string> validate;
            public Action execute;
            // 연출(카메라 컷씬) 없이 즉시 완료하는 경로. null이면 noCameraCutscene일 때만 execute와 동일하게 실행.
            public Action executeSkip;
            public bool noCameraCutscene;
            internal Action postCard;
        }

        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static double nextCommand;
        static string status = "실제 진행 변경은 되돌리지 않습니다.";
        internal static bool Ready(NetworkBehaviour n) => n != null && n.Object != null && n.Object.IsValid && n.Runner != null && n.Runner.IsRunning;
        // Explicit, audited field/method names only; never discovers arbitrary clear methods.
        static T Read<T>(object o, string name)
        {
            if (o == null) return default;
            var field = o.GetType().GetField(name, Members);
            if (field != null) return (T)field.GetValue(o);
            var property = o.GetType().GetProperty(name, Members);
            if (property != null) return (T)property.GetValue(o);
            throw new MissingMemberException(o.GetType().Name, name);
        }
        static void Call(object o, string name, params object[] args)
        {
            var method = o.GetType().GetMethod(name, Members);
            if (method == null) throw new MissingMethodException(o.GetType().Name, name);
            method.Invoke(o, args);
        }
        static T Find<T>(Scene s) where T : Component => s.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).SingleOrDefault();
        static string AuthorityReason(NetworkBehaviour n) => !Ready(n) ? "NetworkObject / Runner 스폰 대기" :
            !n.HasStateAuthority ? "Client: 해당 미션의 State Authority에서만 실행 가능" : "";
        static string Require(params NetworkBehaviour[] objects)
        {
            foreach (var n in objects) { var reason = AuthorityReason(n); if (reason.Length != 0) return reason; }
            return "";
        }

        internal static List<Mission> Collect(Scene s)
        {
            var list = new List<Mission>();
            if (!s.IsValid() || !s.isLoaded) return list;
            if (s.name == "Stage1")
            {
                var t = Find<TutorialMissionManager>(s);
                var g = Find<GeneratorMissionManager>(s);
                var v = Find<ValveMissionManager>(s);
                var l = Find<LeverMissionManager>(s);
                if (g != null) list.Add(new Mission { title = "발전기 수리", manager = g, authority = g, tutorial = t,
                    complete = () => Ready(g) && g.IsGeneratorClear,
                    current = () => Ready(t) && t.CurrentTutorial == TutorialStep.Initial,
                    execute = g.EditorCompleteWithPresentation, noCameraCutscene = true });
                if (v != null) list.Add(new Mission { title = "정수 밸브", manager = v, authority = v, tutorial = t,
                    complete = () => Ready(v) && v.isMissionClear,
                    current = () => Ready(t) && t.CurrentTutorial == TutorialStep.GeneratorComplete,
                    validate = () => Require(v.valve),
                    // Normal Update computes stability, clear audio and MissionCleared on both peers.
                    execute = () => v.valve.CurrentAngle = 90f, noCameraCutscene = true });
                if (l != null) list.Add(new Mission { title = "배전반 동시 조작", manager = l, authority = l, tutorial = t,
                    complete = () => Ready(l) && l.IsMissionClear,
                    current = () => Ready(t) && t.CurrentTutorial == TutorialStep.ValveComplete,
                    validate = () => Require(l.leverA, l.leverB),
                    // Preserve the original cutscene report barrier, restore flag and door delay.
                    execute = () => { l.leverA.CurrentAngle = -170f; l.leverB.CurrentAngle = -170f; },
                    // DebugSkipCutscene bypasses the VR camera cutscene only; restore flag, door delay and sounds still run via FinishStage1Cutscene.
                    executeSkip = () => { l.DebugSkipCutscene = true; l.leverA.CurrentAngle = -170f; l.leverB.CurrentAngle = -170f; } });
            }
            if (s.name == "Stage2")
            {
                var t = Find<TutorialMissionManager_2>(s);
                var player = NetworkPlayer.LocalInstance;
                var w = Find<WaterMissionManager>(s);
                var p = Find<PlantClearSequence>(s);
                var r = Find<RootMissionManager>(s);
                var net = Find<RootMissionNet>(s);
                if (w != null) list.Add(new Mission { title = "수로 개방 · 연못 정화", manager = w, authority = t, tutorial = t,
                    complete = () => Read<bool>(w, "completed"),
                    current = () => Ready(t) && t.CurrentTutorial == TutorialStep_2.Initial,
                    validate = () => WaterReason(w), execute = () => CompleteWater(w),
                    // DebugSkipWaterPresentation makes WaterMissionManager.Update() apply ApplyClearedStateInstant() instead of playing Mission1ClearCutscene.
                    executeSkip = () => { t.DebugSkipWaterPresentation = true; CompleteWater(w); } });
                if (p != null) list.Add(new Mission { title = "수생식물 복원", manager = p, authority = player, tutorial = t,
                    complete = () => Read<bool>(p, "played"),
                    current = () => Ready(t) && t.CurrentTutorial == TutorialStep_2.WaterComplete,
                    validate = () => Plants(p) == null || Plants(p).Count == 0 || Plants(p).Any(x => x == null) ? "필수 식물 참조 누락" : "",
                    execute = () => { foreach (var plant in Plants(p)) Call(plant, "ClearMission"); },
                    // DebugSkipPlantPresentation makes PlantClearSequence.PlaySequence() use the existing no-cutscene branch.
                    executeSkip = () => { t.DebugSkipPlantPresentation = true; foreach (var plant in Plants(p)) Call(plant, "ClearMission"); } });
                if (r != null && net != null)
                {
                    list.Add(new Mission { title = "나무 뿌리 찾기", manager = r, authority = net, tutorial = t,
                        complete = () => Ready(net) && (net.FoundMask & 7) == 7,
                        current = () => Ready(t) && t.CurrentTutorial == TutorialStep_2.PlantComplete,
                        validate = () => Enumerable.Range(0, 3).Any(i => r.GetActivationRoot(i) == null || r.GetActivationRoot(i).GetComponent<LivingRoot>() == null) ? "필수 뿌리 참조 누락" : "",
                        execute = r.DemoSkipFind,
                        // DebugSkipRootDiscoveryPresentation makes RootMissionManager skip RootDiscoveryCutscene.Play().
                        executeSkip = () => { t.DebugSkipRootDiscoveryPresentation = true; r.DemoSkipFind(); } });
                    for (int i = 0; i < 3; i++)
                    {
                        int index = i;
                        bool last = index == 2;
                        list.Add(new Mission { title = "뿌리 활성화 " + (i + 1), manager = r.GetActivationRoot(i), authority = net, tutorial = t,
                            complete = () => Ready(net) && net.ActiveIndex > index,
                            current = () => Ready(t) && t.CurrentTutorial == TutorialStep_2.StumpComplete && Ready(net) && net.ActiveIndex == index && r.CanStartRootMission,
                            // Exactly one index per command; Render applies NetComplete on both peers.
                            execute = () => net.ReportCleared(index),
                            // Activation itself has no camera cutscene; only the 3rd triggers Stage2TeleporterCutscene afterward.
                            noCameraCutscene = !last,
                            // DebugSkipRootActivationPresentation makes the induced Stage2TeleporterCutscene finish instantly.
                            executeSkip = last ? () => { t.DebugSkipRootActivationPresentation = true; net.ReportCleared(index); } : null });
                    }
                }
            }
            if (s.name == "Stage3")
            {
                var t = Find<TutorialMissionManager_3>(s);
                var solar = Find<SolarMissionManager>(s);
                var river = Find<RiverbedMissionNet>(s);
                var water = Find<WaterValveRotate>(s);
                var seed = Find<PlantCoreSeedButton>(s);
                var electric = Find<ElectricityCoreMission>(s);
                if (solar != null) list.Add(new Mission { title = "태양광 패널 정상화 (전체)", manager = solar, authority = solar, tutorial = t,
                    complete = () => Ready(solar) && solar.IsClear,
                    current = () => Ready(t) && t.CurrentTutorial == TutorialStep_3.Initial,
                    validate = () => solar.requiredPanels == null || solar.requiredPanels.Length == 0 || solar.requiredPanels.Any(x => x == null) ? "필수 패널 참조 누락" : "",
                    execute = solar.EditorCompleteWithPresentation,
                    executeSkip = solar.EditorCompleteWithoutPresentation,
                    postCard = () => StageTransitionControl.DrawStage3SolarTeleporterCard(s) });
                if (river != null) list.Add(new Mission { title = "수변 복원", manager = river, authority = NetworkPlayer.LocalInstance, tutorial = t,
                    complete = () => Read<bool>(river, "missionComplete") || (Ready(t) && t.RiverbedDone),
                    current = () => Ready(t) && t.CurrentTutorial == TutorialStep_3.PanelComplete,
                    validate = () => river.controller == null || river.risingWater == null ? "수변 컨트롤러 / 수면 참조 누락" : "",
                    // Uses the existing broadcast; deliberately avoids DebugClearAndActivateTeleporter.
                    execute = () => Call(river, "DebugClearMission"),
                    // DebugSkipRiverPresentation makes Stage3RiverCutscene.Play() skip the camera path and
                    // call WaterfrontTeleporterCutscene.DebugForceActivate() instead of PlayInSequenceRoutine().
                    executeSkip = () => { t.DebugSkipRiverPresentation = true; Call(river, "DebugClearMission"); },
                    postCard = () => StageTransitionControl.DrawStage3WaterfrontTeleporterCard(s) });
                if (water != null) list.Add(new Mission { title = "최종 장치 · 물 코어", manager = water, authority = water, tutorial = t,
                    complete = () => Ready(water) && water.IsCleared,
                    current = () => Ready(t) && t.CurrentTutorial == TutorialStep_3.RiverbedComplete,
                    execute = () => Call(water, "ApplyAngle", Read<float>(water, "clearAngle") * (water.rotateDirection < 0 ? -1 : 1) + Read<float>(water, "StartAngle") - water.CurrentAngle),
                    // DebugSkipWaterCorePresentation makes WaterCoreClearCutscene.OnMissionCleared() call ActivateWaterFlow() directly.
                    executeSkip = () => { t.DebugSkipWaterCorePresentation = true; Call(water, "ApplyAngle", Read<float>(water, "clearAngle") * (water.rotateDirection < 0 ? -1 : 1) + Read<float>(water, "StartAngle") - water.CurrentAngle); } });
                if (seed != null) list.Add(new Mission { title = "최종 장치 · 식물 코어", manager = seed, authority = seed, tutorial = t,
                    complete = () => Ready(seed) && seed.IsPressed,
                    current = () => Ready(t) && t.CurrentTutorial == TutorialStep_3.RiverbedComplete && Ready(water) && water.IsCleared,
                    execute = () => Call(seed, "Press"),
                    // DebugSkipPlantCorePresentation makes PlantCoreClearCutscene.OnMissionCleared() trigger the seed sequence directly (no camera).
                    executeSkip = () => { t.DebugSkipPlantCorePresentation = true; Call(seed, "Press"); } });
                if (electric != null) list.Add(new Mission { title = "최종 장치 · 전기 코어 → 온실 · 엔딩", manager = electric, authority = electric, tutorial = t,
                    complete = () => Ready(electric) && electric.IsClear,
                    current = () => Ready(t) && t.CurrentTutorial == TutorialStep_3.PlantMachineComplete && Ready(water) && water.IsCleared && Ready(seed) && seed.IsPressed,
                    // Existing Update emits Succeeded/Cleared, driving water, blooms, tree and ending.
                    execute = () => { electric.SuccessCount = electric.requiredSuccesses; electric.IsRunning = false; electric.IsClear = true; },
                    // DebugSkipEndingPresentation makes GreenhouseClearCutscene apply final effects instantly
                    // and Stage3EndingCutscene jump its timeline straight to the end (required state kept, camera/Timeline playback skipped).
                    executeSkip = () => { t.DebugSkipEndingPresentation = true; electric.SuccessCount = electric.requiredSuccesses; electric.IsRunning = false; electric.IsClear = true; } });
            }
            return list;
        }

        static List<PetalRhythmMission> Plants(PlantClearSequence p) => Read<List<PetalRhythmMission>>(p, "plants");
        static string WaterReason(WaterMissionManager w)
        {
            var obstacles = Read<List<WaterMissionObstacle>>(w, "obstacles");
            var soil = Read<List<SoilLump>>(w, "soilLumps");
            if (obstacles.Count == 0 && soil.Count == 0) return "수로 장애물 참조 없음";
            return Require(obstacles.Where(x => x != null).Cast<NetworkBehaviour>().Concat(soil.Where(x => x != null)).ToArray());
        }
        static void CompleteWater(WaterMissionManager w)
        {
            foreach (var o in Read<List<WaterMissionObstacle>>(w, "obstacles").ToArray())
                if (o != null)
                {
                    o.HostMarkCleared();
                    // Remove the obstruction on every peer, rather than leaving a cleared
                    // flag on a collider that still blocks the waterway.
                    o.Runner.Despawn(o.Object);
                }
            foreach (var soil in Read<List<SoilLump>>(w, "soilLumps").ToArray()) if (soil != null) soil.Runner.Despawn(soil.Object);
            // AllCleared -> PlaySequence -> original completion callback on every peer.
        }

        static bool Flag(Component c, string name)
        {
            var property = c.GetType().GetProperty(name, Members);
            if (property != null && property.PropertyType == typeof(bool)) return (bool)property.GetValue(c);
            var field = c.GetType().GetField(name, Members);
            return field != null && field.FieldType == typeof(bool) && (bool)field.GetValue(c);
        }
        internal static bool Busy(Scene scene)
        {
            if (CutscenePreviewRunner.IsRunning) return true;
            foreach (var c in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)))
            {
                if (c == null) continue;
                if (c is LeverMissionManager lever && Ready(lever) && lever.IsCutscenePlaying) return true;
                if (c is RiverbedMissionPanel panel && Flag(panel, "cleared") && panel.cutscene != null && !Flag(panel.cutscene, "hasPlayed")) return true;
                if (!c.GetType().Name.Contains("Cutscene") && !c.GetType().Name.Contains("CutScene") && c.GetType().Name != "EndingCredits") continue;
                if (PresentationBusy(c)) return true;
            }
            return false;
        }
        static bool PresentationBusy(Component c) => new[] { "IsPlaying", "IsBusy", "pendingPlay", "missionClearPending" }.Any(n => Flag(c, n));
        static string[] PresentationTypes(Mission m)
        {
            if (m.manager is LeverMissionManager) return new[] { "Stage1XRCutsceneRigFollower" };
            if (m.manager is WaterMissionManager) return new[] { "Mission1ClearCutscene" };
            if (m.manager is PlantClearSequence) return new[] { "Stage2SkyCutscene" };
            if (m.manager is RootMissionManager) return new[] { "RootDiscoveryCutscene" };
            if (m.manager is RootActivation r && r.MissionIndex == 2) return new[] { "Stage2TeleporterCutscene" };
            if (m.manager is SolarMissionManager) return new[] { "SolarPanelRepairCutscene", "SolarFacilityClearCutscene", "Stage3TeleporterCutscene" };
            if (m.manager is RiverbedMissionNet) return new[] { "Stage3RiverCutscene", "WaterfrontTeleporterCutscene" };
            if (m.manager is WaterValveRotate) return new[] { "WaterCoreClearCutscene" };
            if (m.manager is PlantCoreSeedButton) return new[] { "PlantCoreClearCutscene" };
            if (m.manager is ElectricityCoreMission) return new[] { "GreenhouseClearCutscene", "Stage3EndingCutscene", "EndingCredits" };
            return Array.Empty<string>();
        }
        static Component[] Presentations(Mission m, Scene scene)
        {
            var names = PresentationTypes(m);
            return scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true))
                .Where(c => c != null && names.Contains(c.GetType().Name)).Cast<Component>().ToArray();
        }
        internal static string BlockReason(Mission m, Scene scene)
        {
            if (!EditorApplication.isPlaying) return "실제 멀티플레이 Play Mode에서 사용";
            if (EditorApplication.isPaused) return "일시정지를 해제하세요";
            if (m.manager == null || !m.manager.gameObject.activeInHierarchy) return "미션 오브젝트 비활성 / 참조 누락";
            var reason = Require(m.authority, m.tutorial);
            if (reason.Length != 0) return reason;
            if (m.authority.Runner != m.tutorial.Runner) return "미션과 튜토리얼의 NetworkRunner가 다릅니다";
            if (Busy(scene)) return "연출 재생 / 예약 중: 완료 동기화를 기다리세요";
            if (m.complete()) return "이미 클리어됨";
            if (!m.current()) return "선행 미션 / 튜토리얼 / 안내 완료 대기";
            if (EditorApplication.timeSinceStartup < nextCommand) return "이전 명령 반영 대기";
            return m.validate?.Invoke() ?? "";
        }
        internal static bool CanSkip(Mission m) => m.noCameraCutscene || m.executeSkip != null;
        internal static bool Execute(Mission m, Scene scene, bool skip = false)
        {
            var reason = BlockReason(m, scene);
            if (reason.Length != 0) { status = reason; return false; }
            nextCommand = EditorApplication.timeSinceStartup + 2;
            try
            {
                (skip && m.executeSkip != null ? m.executeSkip : m.execute)();
                status = m.title + (skip ? ": 연출 생략 완료 요청. " : ": 완료 요청. ") + "기존 이벤트 / 네트워크 완료 처리를 기다리는 중";
                Debug.Log("[MissionDebug] " + status, m.manager);
                return true;
            }
            catch (Exception ex)
            {
                status = m.title + ": 실패 — " + ex.GetBaseException().Message;
                Debug.LogException(ex, m.manager);
                return false;
            }
        }

        internal static void Draw(CutsceneManager manager)
        {
            var scene = manager.gameObject.scene;
            EditorGUILayout.LabelField("실제 멀티플레이 미션 관리", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("강제 클리어는 실제 진행과 환경을 유지합니다. 다음 미션·컷씬 완료 동기화는 기존 게임 흐름을 따릅니다.", MessageType.Warning);
            var runners = UnityEngine.Object.FindObjectsByType<NetworkRunner>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            EditorGUILayout.LabelField("네트워크", runners.Length == 0 ? "NetworkRunner 없음" : string.Join(" / ", runners.Select(r => r.name + (r.IsRunning ? (r.IsServer ? " · Host/Server" : " · Client") + " · 플레이어 " + r.ActivePlayers.Count() : " · 연결 안 됨"))), EditorStyles.wordWrappedLabel);
            List<Mission> missions;
            try { missions = Collect(scene); }
            catch (Exception ex) { EditorGUILayout.HelpBox("미션 구성 중복 / 오류: " + ex.Message, MessageType.Error); return; }
            var current = missions.Where(m => m.current() && !m.complete()).ToArray();
            bool currentBlocked = current.Length != 1 || BlockReason(current[0], scene).Length != 0;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(currentBlocked))
                    if (GUILayout.Button("현재 진행 미션 자동 식별 · 강제 클리어 + 연출 재생")) Execute(current[0], scene, skip: false);
                using (new EditorGUI.DisabledScope(currentBlocked || !CanSkip(current[0])))
                    if (GUILayout.Button("현재 진행 미션 자동 식별 · 강제 클리어 + 연출 생략")) Execute(current[0], scene, skip: true);
            }
            EditorGUILayout.LabelField("현재 미션", current.Length == 1 ? current[0].title : current.Length == 0 ? "안내 / 연출 / 스폰 대기 또는 전체 완료" : "복수 후보: 개별 미션 확인 필요");
            EditorGUILayout.LabelField("실행 결과", status, EditorStyles.wordWrappedLabel);
            foreach (var m in missions)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    bool done = m.complete();
                    var presentations = Presentations(m, scene);
                    bool playing = EditorApplication.isPlaying && presentations.Any(PresentationBusy);
                    if (m.manager is LeverMissionManager lm && Ready(lm)) playing |= lm.IsCutscenePlaying;
                    EditorGUILayout.LabelField(m.title + " · " + (playing ? "연출 재생 중" : done ? "클리어" : m.current() ? "진행 중" : "대기"), EditorStyles.boldLabel);
                    EditorGUILayout.ObjectField("Mission Manager", m.manager, typeof(Component), true);
                    EditorGUILayout.ObjectField("Tutorial Controller", m.tutorial, typeof(Component), true);
                    EditorGUILayout.ObjectField("State Authority 소유 객체", m.authority, typeof(NetworkBehaviour), true);
                    EditorGUILayout.LabelField("권한", Ready(m.authority) ? m.authority.HasStateAuthority ? "State Authority 있음" : "State Authority 없음 · 실행 불가" : "스폰 / 연결 대기");
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("미션 매니저 선택")) Selection.activeObject = m.manager;
                        if (GUILayout.Button("튜토리얼 선택")) Selection.activeObject = m.tutorial;
                        if (GUILayout.Button("컷씬 매니저 선택")) Selection.activeObject = manager;
                        if (GUILayout.Button("연결된 연출 선택"))
                        {
                            var menu = new GenericMenu();
                            foreach (var presentation in presentations)
                            {
                                var captured = presentation;
                                menu.AddItem(new GUIContent(captured.GetType().Name + " / " + captured.name), false, () => Selection.activeObject = captured);
                            }
                            if (presentations.Length == 0) menu.AddDisabledItem(new GUIContent("별도 컷씬 없음"));
                            menu.ShowAsContext();
                        }
                    }
                    string reason = BlockReason(m, scene);
                    bool canSkip = CanSkip(m);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(reason.Length != 0))
                            if (GUILayout.Button("강제 클리어 + 연출 재생")) Execute(m, scene, skip: false);
                        using (new EditorGUI.DisabledScope(reason.Length != 0 || !canSkip))
                            if (GUILayout.Button("강제 클리어 + 연출 생략")) Execute(m, scene, skip: true);
                    }
                    if (reason.Length != 0) EditorGUILayout.HelpBox(reason, MessageType.None);
                    EditorGUILayout.LabelField(m.noCameraCutscene ? "별도 카메라 컷씬 없음: 두 버튼 모두 기존 완료 이벤트·효과음을 실행합니다." : canSkip ? "연출 생략: 카메라 컷씬 없이 즉시 완료, 최종 상태·네트워크 동기화는 기존 완료 경로와 동일합니다." : "연출 생략 미지원: 양 피어의 최종 환경·후속 진행을 보장하는 기존 생략 경로 없음.", EditorStyles.wordWrappedMiniLabel);
                }
                m.postCard?.Invoke();
            }
            EditorGUILayout.Space(12);
            EditorGUILayout.LabelField("독립 Preview · 종료 시 상태 복구", EditorStyles.boldLabel);
        }
    }
}
