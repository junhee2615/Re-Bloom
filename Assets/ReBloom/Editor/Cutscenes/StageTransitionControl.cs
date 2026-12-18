using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Fusion;
using ReBloom.Cutscenes;
using ReBloom.Solar;
using ReBloom.Water;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ReBloom.EditorTools.Cutscenes
{
    internal static class StageTransitionControl
    {
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        static double nextCommand;
        static string status = "준비";

        // Stage3 pending teleporter refs (set when cutscene starts, cleared after event fires)
        static ZoneTeleporter pendingSolarTeleporter;
        static ZoneTeleporter pendingWaterfrontTeleporter;

        // ── helpers ──────────────────────────────────────────────────────────

        static T FindFirst<T>(Scene s) where T : Component =>
            s.GetRootGameObjects()
             .SelectMany(r => r.GetComponentsInChildren<T>(true))
             .FirstOrDefault();

        static IEnumerable<T> FindAll<T>(Scene s) where T : Component =>
            s.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true));

        static T Read<T>(object o, string name)
        {
            if (o == null) return default;
            var f = o.GetType().GetField(name, Members);
            if (f != null) return (T)f.GetValue(o);
            var p = o.GetType().GetProperty(name, Members);
            if (p != null) return (T)p.GetValue(o);
            return default;
        }

        // Returns the ZoneTeleporter that guards solar→waterfront (has requiredMission set)
        static ZoneTeleporter FindSolarZoneTeleporter(Scene s) =>
            FindAll<ZoneTeleporter>(s).FirstOrDefault(t =>
                t.GetType().GetField("requiredMission", Members)?.GetValue(t) is SolarMissionManager);

        // Returns the ZoneTeleporter that guards waterfront→greenhouse (has requiredWaterfrontCutscene set)
        static ZoneTeleporter FindWaterfrontZoneTeleporter(Scene s) =>
            FindAll<ZoneTeleporter>(s).FirstOrDefault(t =>
                t.GetType().GetField("requiredWaterfrontCutscene", Members)?.GetValue(t) is WaterfrontTeleporterCutscene);

        static bool TeleporterActivated(ZoneTeleporter t)
        {
            if (t == null) return false;
            var prop = typeof(ZoneTeleporter).GetProperty("IsActivated", Members);
            if (prop == null) return false;
            var val = prop.GetValue(t);
            return val is NetworkBool nb ? (bool)nb : false;
        }

        // ── Stage1 → Stage2 ──────────────────────────────────────────────────

        static string Stage1BlockReason(Scene s)
        {
            if (!EditorApplication.isPlaying) return "실제 멀티플레이 Play Mode에서 사용";
            if (EditorApplication.isPaused)   return "일시정지를 해제하세요";
            var train = FindFirst<TrainDepartureManager>(s);
            if (train == null || !train.gameObject.activeInHierarchy) return "TrainDepartureManager 없음";
            if (!MissionDebugControl.Ready(train)) return "NetworkRunner 대기";
            if (!train.HasStateAuthority) return "State Authority 없음 (Host에서 실행)";
            var g = FindFirst<GeneratorMissionManager>(s);
            var v = FindFirst<ValveMissionManager>(s);
            var l = FindFirst<LeverMissionManager>(s);
            if (g == null || v == null || l == null) return "미션 매니저 참조 없음";
            if (!MissionDebugControl.Ready(g) || !(bool)g.IsGeneratorClear) return "발전기 미완료";
            if (!MissionDebugControl.Ready(v) || !(bool)v.isMissionClear) return "밸브 미완료";
            if (!MissionDebugControl.Ready(l) || !(bool)l.IsMissionClear) return "배전반 미완료";
            if (Read<bool>(train, "departureStarted")) return "이미 출발 중";
            if (MissionDebugControl.Busy(s)) return "연출 재생 중";
            if (EditorApplication.timeSinceStartup < nextCommand) return "이전 명령 반영 대기";
            return "";
        }

        static void ExecuteStage1(Scene s, bool skipPresentation = false)
        {
            var reason = Stage1BlockReason(s);
            if (reason.Length != 0) { status = reason; return; }
            var train = FindFirst<TrainDepartureManager>(s);
            nextCommand = EditorApplication.timeSinceStartup + 2.0;
            try
            {
                train.BeginDeparture(skipPresentation);
                status = (skipPresentation ? "기차 출발(연출 생략) 요청 — 즉시 Stage2 전환" : "기차 출발 요청 — 연출 완료 후 Stage2 전환");
                Debug.Log("[StageTransition] Stage1→Stage2: 기차 출발 시작" + (skipPresentation ? " (연출 생략)" : ""), train);
            }
            catch (Exception ex)
            {
                status = "기차 출발 실패: " + ex.GetBaseException().Message;
                Debug.LogException(ex, train);
            }
        }

        // ── Stage2 → Stage3 ──────────────────────────────────────────────────

        static string Stage2BlockReason(Scene s)
        {
            if (!EditorApplication.isPlaying) return "실제 멀티플레이 Play Mode에서 사용";
            if (EditorApplication.isPaused)   return "일시정지를 해제하세요";
            var tel = FindFirst<Stage2ToStage3T>(s);
            if (tel == null || !tel.gameObject.activeInHierarchy) return "Stage2ToStage3T 없음";
            if (!MissionDebugControl.Ready(tel)) return "NetworkRunner 대기";
            if (!tel.HasStateAuthority) return "State Authority 없음 (Host에서 실행)";
            if (Read<bool>(tel, "loadTriggered")) return "이미 씬 전환 중";
            if (MissionDebugControl.Busy(s)) return "연출 재생 중";
            if (EditorApplication.timeSinceStartup < nextCommand) return "이전 명령 반영 대기";
            return "";
        }

        static void ExecuteStage2(Scene s, bool skipPresentation = false)
        {
            var reason = Stage2BlockReason(s);
            if (reason.Length != 0) { status = reason; return; }
            var tel = FindFirst<Stage2ToStage3T>(s);
            nextCommand = EditorApplication.timeSinceStartup + 2.0;
            try
            {
                tel.EditorForceTransition(skipPresentation);
                status = skipPresentation ? "Stage3 전환(연출 생략) 요청 — 즉시 씬 전환" : "Stage3 전환 요청 — 연출 완료 후 씬 전환";
                Debug.Log("[StageTransition] Stage2→Stage3: 강제 전환 시작" + (skipPresentation ? " (연출 생략)" : ""), tel);
            }
            catch (Exception ex)
            {
                status = "Stage3 전환 실패: " + ex.GetBaseException().Message;
                Debug.LogException(ex, tel);
            }
        }

        // ── Stage3: 태양광 → 수변 ────────────────────────────────────────────

        static string Stage3SolarBlockReason(Scene s)
        {
            if (!EditorApplication.isPlaying) return "실제 멀티플레이 Play Mode에서 사용";
            if (EditorApplication.isPaused)   return "일시정지를 해제하세요";
            var cutscene = FindFirst<Stage3TeleporterCutscene>(s);
            if (cutscene == null || !cutscene.gameObject.activeInHierarchy) return "Stage3TeleporterCutscene 없음";
            if (cutscene.IsPlaying) return "텔레포터 컷씬 재생 중 — 종료 후 이동 예약됨";
            var solar = FindFirst<SolarMissionManager>(s);
            if (solar == null || !MissionDebugControl.Ready(solar)) return "SolarMissionManager 대기";
            if (!solar.IsClear) return "태양광 미션 미완료";
            var tel = FindSolarZoneTeleporter(s);
            if (tel == null || !tel.gameObject.activeInHierarchy) return "ZoneTeleporter(태양광→수변) 없음";
            if (!MissionDebugControl.Ready(tel)) return "NetworkRunner 대기";
            if (!tel.HasStateAuthority) return "State Authority 없음 (Host에서 실행)";
            if (TeleporterActivated(tel)) return "이미 텔레포터 이동 중";
            if (pendingSolarTeleporter != null) return "컷씬 완료 후 이동 예약 중";
            if (MissionDebugControl.Busy(s)) return "연출 재생 중";
            if (EditorApplication.timeSinceStartup < nextCommand) return "이전 명령 반영 대기";
            return "";
        }

        static void ExecuteStage3Solar(Scene s, bool skipPresentation = false)
        {
            var reason = Stage3SolarBlockReason(s);
            if (reason.Length != 0) { status = reason; return; }
            var cutscene = FindFirst<Stage3TeleporterCutscene>(s);
            var tel = FindSolarZoneTeleporter(s);
            nextCommand = EditorApplication.timeSinceStartup + 2.0;

            if (skipPresentation)
            {
                try
                {
                    tel.EditorForceTeleport();
                    status = "수변 이동(연출 생략) 요청 완료";
                    Debug.Log("[StageTransition] Stage3 Solar→Waterfront: 즉시 이동 (연출 생략)", tel);
                }
                catch (Exception ex)
                {
                    status = "수변 이동 실패: " + ex.GetBaseException().Message;
                    Debug.LogException(ex, tel);
                }
                return;
            }

            pendingSolarTeleporter = tel;
            Stage3TeleporterCutscene.CutsceneFinished -= OnStage3SolarCutsceneFinished;
            Stage3TeleporterCutscene.CutsceneFinished += OnStage3SolarCutsceneFinished;
            try
            {
                cutscene.TryPlay();
                status = "태양광 텔레포터 컷씬 재생 중 — 종료 후 수변 이동";
                Debug.Log("[StageTransition] Stage3 Solar→Waterfront: 컷씬 재생 시작", cutscene);
            }
            catch (Exception ex)
            {
                Stage3TeleporterCutscene.CutsceneFinished -= OnStage3SolarCutsceneFinished;
                pendingSolarTeleporter = null;
                status = "컷씬 재생 실패: " + ex.GetBaseException().Message;
                Debug.LogException(ex, cutscene);
            }
        }

        static void OnStage3SolarCutsceneFinished()
        {
            Stage3TeleporterCutscene.CutsceneFinished -= OnStage3SolarCutsceneFinished;
            var t = pendingSolarTeleporter;
            pendingSolarTeleporter = null;
            if (t && Application.isPlaying)
            {
                t.EditorForceTeleport();
                status = "수변 이동 요청 완료";
                Debug.Log("[StageTransition] Stage3 Solar→Waterfront: 텔레포터 강제 이동", t);
            }
        }

        // ── Stage3: 수변 → 온실 ──────────────────────────────────────────────

        static string Stage3WaterfrontBlockReason(Scene s)
        {
            if (!EditorApplication.isPlaying) return "실제 멀티플레이 Play Mode에서 사용";
            if (EditorApplication.isPaused)   return "일시정지를 해제하세요";
            var cutscene = FindFirst<WaterfrontTeleporterCutscene>(s);
            if (cutscene == null || !cutscene.gameObject.activeInHierarchy) return "WaterfrontTeleporterCutscene 없음";
            if (cutscene.IsPlaying) return "수변 텔레포터 컷씬 재생 중 — 종료 후 이동 예약됨";
            var river = FindFirst<RiverbedMissionNet>(s);
            if (river == null || !river.gameObject.activeInHierarchy) return "RiverbedMissionNet 없음";
            if (!Read<bool>(river, "missionComplete")) return "수변 미션 미완료";
            var tel = FindWaterfrontZoneTeleporter(s);
            if (tel == null || !tel.gameObject.activeInHierarchy) return "ZoneTeleporter(수변→온실) 없음";
            if (!MissionDebugControl.Ready(tel)) return "NetworkRunner 대기";
            if (!tel.HasStateAuthority) return "State Authority 없음 (Host에서 실행)";
            if (TeleporterActivated(tel)) return "이미 텔레포터 이동 중";
            if (pendingWaterfrontTeleporter != null) return "컷씬 완료 후 이동 예약 중";
            if (MissionDebugControl.Busy(s)) return "연출 재생 중";
            if (EditorApplication.timeSinceStartup < nextCommand) return "이전 명령 반영 대기";
            return "";
        }

        static void ExecuteStage3Waterfront(Scene s, bool skipPresentation = false)
        {
            var reason = Stage3WaterfrontBlockReason(s);
            if (reason.Length != 0) { status = reason; return; }
            var cutscene = FindFirst<WaterfrontTeleporterCutscene>(s);
            var tel = FindWaterfrontZoneTeleporter(s);
            nextCommand = EditorApplication.timeSinceStartup + 2.0;

            if (skipPresentation)
            {
                try
                {
                    // requiredWaterfrontCutscene 조건은 EditorForceTeleport 내부에서 직접 충족시킨다.
                    tel.EditorForceTeleport();
                    status = "온실 이동(연출 생략) 요청 완료";
                    Debug.Log("[StageTransition] Stage3 Waterfront→Greenhouse: 즉시 이동 (연출 생략)", tel);
                }
                catch (Exception ex)
                {
                    status = "온실 이동 실패: " + ex.GetBaseException().Message;
                    Debug.LogException(ex, tel);
                }
                return;
            }

            pendingWaterfrontTeleporter = tel;
            WaterfrontTeleporterCutscene.CutsceneFinished -= OnStage3WaterfrontCutsceneFinished;
            WaterfrontTeleporterCutscene.CutsceneFinished += OnStage3WaterfrontCutsceneFinished;
            try
            {
                cutscene.TryPlay();
                status = "수변 텔레포터 컷씬 재생 중 — 종료 후 온실 이동";
                Debug.Log("[StageTransition] Stage3 Waterfront→Greenhouse: 컷씬 재생 시작", cutscene);
            }
            catch (Exception ex)
            {
                WaterfrontTeleporterCutscene.CutsceneFinished -= OnStage3WaterfrontCutsceneFinished;
                pendingWaterfrontTeleporter = null;
                status = "컷씬 재생 실패: " + ex.GetBaseException().Message;
                Debug.LogException(ex, cutscene);
            }
        }

        static void OnStage3WaterfrontCutsceneFinished()
        {
            WaterfrontTeleporterCutscene.CutsceneFinished -= OnStage3WaterfrontCutsceneFinished;
            var t = pendingWaterfrontTeleporter;
            pendingWaterfrontTeleporter = null;
            if (t && Application.isPlaying)
            {
                t.EditorForceTeleport();
                status = "온실 이동 요청 완료";
                Debug.Log("[StageTransition] Stage3 Waterfront→Greenhouse: 텔레포터 강제 이동", t);
            }
        }

        // ── Stage3 inline teleporter cards (called from MissionDebugControl.postCard) ──

        internal static void DrawStage3SolarTeleporterCard(Scene scene)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string reason = Stage3SolarBlockReason(scene);
                bool pending = pendingSolarTeleporter != null;
                string state = pending ? "컷씬 완료 후 이동 예약 중" : reason.Length == 0 ? "이동 가능" : "대기";
                EditorGUILayout.LabelField("태양광 → 수변 이동 · " + state, EditorStyles.boldLabel);
                var cutscene = FindFirst<Stage3TeleporterCutscene>(scene);
                var tel = FindSolarZoneTeleporter(scene);
                EditorGUILayout.ObjectField("Stage3TeleporterCutscene", cutscene, typeof(Stage3TeleporterCutscene), true);
                EditorGUILayout.ObjectField("ZoneTeleporter (태양광→수변)", tel, typeof(ZoneTeleporter), true);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(reason.Length != 0 || pending))
                        if (GUILayout.Button("텔레포터 연출 재생 + 수변 이동")) ExecuteStage3Solar(scene, skipPresentation: false);
                    using (new EditorGUI.DisabledScope(reason.Length != 0 || pending))
                        if (GUILayout.Button("연출 없이 즉시 수변 이동")) ExecuteStage3Solar(scene, skipPresentation: true);
                    if (cutscene != null && GUILayout.Button("컷씬 선택", GUILayout.Width(70)))
                        Selection.activeObject = cutscene;
                    if (tel != null && GUILayout.Button("텔레포터 선택", GUILayout.Width(80)))
                        Selection.activeObject = tel;
                }
                if (reason.Length != 0)
                    EditorGUILayout.HelpBox(reason, MessageType.None);
            }
        }

        internal static void DrawStage3WaterfrontTeleporterCard(Scene scene)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string reason = Stage3WaterfrontBlockReason(scene);
                bool pending = pendingWaterfrontTeleporter != null;
                string state = pending ? "컷씬 완료 후 이동 예약 중" : reason.Length == 0 ? "이동 가능" : "대기";
                EditorGUILayout.LabelField("수변 → 온실 이동 · " + state, EditorStyles.boldLabel);
                var cutscene = FindFirst<WaterfrontTeleporterCutscene>(scene);
                var tel = FindWaterfrontZoneTeleporter(scene);
                EditorGUILayout.ObjectField("WaterfrontTeleporterCutscene", cutscene, typeof(WaterfrontTeleporterCutscene), true);
                EditorGUILayout.ObjectField("ZoneTeleporter (수변→온실)", tel, typeof(ZoneTeleporter), true);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(reason.Length != 0 || pending))
                        if (GUILayout.Button("텔레포터 연출 재생 + 온실 이동")) ExecuteStage3Waterfront(scene, skipPresentation: false);
                    using (new EditorGUI.DisabledScope(reason.Length != 0 || pending))
                        if (GUILayout.Button("연출 없이 즉시 온실 이동")) ExecuteStage3Waterfront(scene, skipPresentation: true);
                    if (cutscene != null && GUILayout.Button("컷씬 선택", GUILayout.Width(70)))
                        Selection.activeObject = cutscene;
                    if (tel != null && GUILayout.Button("텔레포터 선택", GUILayout.Width(80)))
                        Selection.activeObject = tel;
                }
                if (reason.Length != 0)
                    EditorGUILayout.HelpBox(reason, MessageType.None);
            }
        }

        // ── Draw ─────────────────────────────────────────────────────────────

        internal static void Draw(CutsceneManager manager)
        {
            var scene = manager.gameObject.scene;
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("스테이지 전환 관리", EditorStyles.boldLabel);

            if (scene.name.StartsWith("Stage1"))
                DrawStage1(scene);
            else if (scene.name.StartsWith("Stage2"))
                DrawStage2(scene);
            else if (scene.name.StartsWith("Stage3"))
                EditorGUILayout.LabelField("Stage3 구역 이동 버튼은 위 미션 관리 영역에 순서대로 표시됩니다.", EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.LabelField("실행 결과", status, EditorStyles.wordWrappedLabel);
        }

        static void DrawStage1(Scene scene)
        {
            var train = FindFirst<TrainDepartureManager>(scene);
            EditorGUILayout.ObjectField("TrainDepartureManager", train, typeof(TrainDepartureManager), true);
            string reason = Stage1BlockReason(scene);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(reason.Length != 0))
                    if (GUILayout.Button("기차 이동 컷씬 재생 + Stage2 이동")) ExecuteStage1(scene, skipPresentation: false);
                using (new EditorGUI.DisabledScope(reason.Length != 0))
                    if (GUILayout.Button("연출 없이 즉시 Stage2 이동")) ExecuteStage1(scene, skipPresentation: true);
                if (train != null && GUILayout.Button("매니저 선택", GUILayout.Width(80)))
                    Selection.activeObject = train;
            }
            if (reason.Length != 0)
                EditorGUILayout.HelpBox(reason, MessageType.None);
        }

        static void DrawStage2(Scene scene)
        {
            var tel = FindFirst<Stage2ToStage3T>(scene);
            EditorGUILayout.ObjectField("Stage2ToStage3T", tel, typeof(Stage2ToStage3T), true);
            string reason = Stage2BlockReason(scene);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(reason.Length != 0))
                    if (GUILayout.Button("전환 연출 재생 + Stage3 이동")) ExecuteStage2(scene, skipPresentation: false);
                using (new EditorGUI.DisabledScope(reason.Length != 0))
                    if (GUILayout.Button("연출 없이 즉시 Stage3 이동")) ExecuteStage2(scene, skipPresentation: true);
                if (tel != null && GUILayout.Button("매니저 선택", GUILayout.Width(80)))
                    Selection.activeObject = tel;
            }
            if (reason.Length != 0)
                EditorGUILayout.HelpBox(reason, MessageType.None);
        }
    }
}
