using System;
using System.Linq;
using ReBloom.Cutscenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ReBloom.EditorTools.Cutscenes
{
    [CustomEditor(typeof(CutsceneManager))]
    public sealed class CutsceneManagerEditor : Editor
    {
        bool editReferences;
        void OnEnable() { CutscenePreviewRunner.Changed += Repaint; }
        void OnDisable() { CutscenePreviewRunner.Changed -= Repaint; }
        public override bool RequiresConstantRepaint() => EditorApplication.isPlaying;
        public override void OnInspectorGUI()
        {
            var manager = (CutsceneManager)target;
            EditorGUILayout.LabelField(manager.stage + " · Cutscene Manager", EditorStyles.boldLabel);
            CutsceneManagerUI.DrawManager(manager);
            editReferences = EditorGUILayout.Foldout(editReferences, "등록 정보 편집", true);
            if (editReferences)
            {
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || CutscenePreviewRunner.IsRunning))
                { serializedObject.Update(); EditorGUILayout.PropertyField(serializedObject.FindProperty("entries"), true); serializedObject.ApplyModifiedProperties(); }
            }
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("현재 씬의 미등록 항목 추가 / 목록 캐시 갱신"))
                { CutsceneRegistry.RegisterLoadedStage(manager.gameObject.scene); CutsceneRegistry.UpdateInventory(manager); }
            }
        }
    }

    public static class CutsceneManagerUI
    {
        static bool previewFoldout;

        public static void DrawManager(CutsceneManager manager)
        {
            MissionDebugControl.Draw(manager);
            StageTransitionControl.Draw(manager);

            EditorGUILayout.Space(8);
            previewFoldout = EditorGUILayout.Foldout(previewFoldout, "독립 컷씬 Preview (개발용)", true, EditorStyles.foldoutHeader);
            if (!previewFoldout) return;

            EditorGUILayout.HelpBox("Audited local presentations only. Play All runs sequentially and restores each preview. Progress triggers are excluded. Requires standalone Play Mode without NetworkRunner / HardwareRig.", MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || CutscenePreviewRunner.IsRunning))
                    if (GUILayout.Button("Play All (지원 항목)")) CutscenePreviewRunner.PlayAll(manager);
                using (new EditorGUI.DisabledScope(!CutscenePreviewRunner.IsRunning))
                {
                    if (GUILayout.Button("Stop")) CutscenePreviewRunner.Stop();
                    if (GUILayout.Button("Reset Preview")) CutscenePreviewRunner.ResetPreview();
                }
            }
            EditorGUILayout.LabelField("테스트 상태", CutscenePreviewRunner.Status);
            foreach (var issue in CutsceneRegistry.Validate(manager)) EditorGUILayout.HelpBox(issue, MessageType.Warning);
            foreach (var entry in manager.entries) DrawEntry(entry);
        }
        static void Select(UnityEngine.Object target)
        { Selection.activeObject = target; EditorGUIUtility.PingObject(target); }
        static void DrawRelatedSelectors(CutsceneEntry e)
        {
            if (e.controller == null) return;
            var references = e.related.Where(o => o != null).ToList();
            var property = new SerializedObject(e.controller).GetIterator();
            while (property.NextVisible(true)) if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue != null) references.Add(property.objectReferenceValue);
            using (new EditorGUILayout.HorizontalScope())
            {
                foreach (var category in new[] { "Cameras / shots", "Timelines" })
                    if (GUILayout.Button(category))
                    {
                        var menu = new GenericMenu(); int count = 0;
                        foreach (var o in references.Distinct())
                        {
                            bool match = category == "Timelines" ? o is UnityEngine.Playables.PlayableDirector || o is UnityEngine.Timeline.TimelineAsset :
                                o is Camera || o.GetType().Name.Contains("Cinemachine") || o is Transform t && (t.name.IndexOf("shot", StringComparison.OrdinalIgnoreCase) >= 0 || t.name.IndexOf("camera", StringComparison.OrdinalIgnoreCase) >= 0);
                            if (!match) continue; var captured = o; count++;
                            menu.AddItem(new GUIContent(o.name + " [" + o.GetType().Name + "] (id " + o.GetInstanceID() + ")"), false, () => Select(captured));
                        }
                        if (count == 0) menu.AddDisabledItem(new GUIContent("No authored reference")); menu.ShowAsContext();
                    }
            }
        }
        static void DrawEntry(CutsceneEntry e)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(e.mission + " · " + e.title, EditorStyles.wordWrappedLabel);
                EditorGUILayout.ObjectField("Controller", e.controller, typeof(Component), true);
                DrawRelatedSelectors(e);
                string state = CutscenePreviewRunner.CurrentId == e.id ? "Preview 재생 중" : e.controller == null ? "Missing" :
                    e.controller.GetType().GetProperty("IsPlaying") == null ? "상태 API 없음 (원본 Inspector 확인)" :
                    CutsceneRegistry.IsPlaying(e.controller) ? "재생 중" : "대기";
                EditorGUILayout.LabelField("상태", state);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(e.controller == null))
                    {
                        if (GUILayout.Button("선택 / Inspector")) Select(e.controller);
                        if (GUILayout.Button("관련 오브젝트"))
                        {
                            var menu = new GenericMenu();
                            foreach (var obj in e.related.Where(x => x != null).Distinct())
                            { var captured = obj; menu.AddItem(new GUIContent(obj.name + " [" + obj.GetType().Name + "] (id " + obj.GetInstanceID() + ")"), false, () => Select(captured)); }
                            if (e.related.Count == 0) menu.AddDisabledItem(new GUIContent("연결된 오브젝트 없음"));
                            menu.ShowAsContext();
                        }
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    string reason = CutscenePreviewRunner.BlockReason(e);
                    using (new EditorGUI.DisabledScope(reason.Length != 0 || CutscenePreviewRunner.IsRunning))
                        if (GUILayout.Button(new GUIContent("Play Preview", reason))) CutscenePreviewRunner.Play(e);
                    using (new EditorGUI.DisabledScope(CutscenePreviewRunner.CurrentId != e.id))
                        { if (GUILayout.Button("Stop")) CutscenePreviewRunner.Stop(); if (GUILayout.Button("Reset")) CutscenePreviewRunner.ResetPreview(); }
                }
                EditorGUILayout.HelpBox(CutscenePreviewRunner.Capability(e.controller), CutscenePreviewRunner.Supports(e.controller) ? MessageType.Info : MessageType.Warning);
            }
        }
    }

    public sealed class CutsceneManagerWindow : EditorWindow
    {
        int tab;
        Vector2 scroll;
        static readonly string[] Stages = { "Stage1", "Stage2", "Stage3" };
        [MenuItem("ReBloom/Cutscene Manager")]
        public static void Open()
        {
            var window = GetWindow<CutsceneManagerWindow>("Cutscene Manager");
            window.minSize = new Vector2(640, 440); window.Show();
        }
        void OnEnable() { CutscenePreviewRunner.Changed += Repaint; EditorApplication.hierarchyChanged += Repaint; }
        void OnDisable() { CutscenePreviewRunner.Changed -= Repaint; EditorApplication.hierarchyChanged -= Repaint; if (CutscenePreviewRunner.IsRunning) CutscenePreviewRunner.Stop(); }
        void OnInspectorUpdate() { Repaint(); }
        public void ShowStage(int index) { tab = Mathf.Clamp(index, 0, 2); Repaint(); }
        public static bool OpenStage(string stage)
        {
            if (!Stages.Contains(stage) || EditorApplication.isPlayingOrWillChangePlaymode || CutscenePreviewRunner.IsRunning) return false;
            // Only this explicit user action opens a scene; tab switching never loads anything.
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            EditorSceneManager.OpenScene(CutsceneRegistry.SceneFolder + stage + ".unity", OpenSceneMode.Single); return true;
        }
        void OnGUI()
        {
            tab = GUILayout.Toolbar(tab, new[] { "Stage 1", "Stage 2", "Stage 3" });
            var stage = Stages[tab]; var scene = SceneManager.GetSceneByPath(CutsceneRegistry.SceneFolder + stage + ".unity");
            var manager = CutsceneRegistry.Find(scene);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || CutscenePreviewRunner.IsRunning))
                    if (GUILayout.Button("씬 열기: " + stage)) OpenStage(stage);
                using (new EditorGUI.DisabledScope(manager == null))
                    if (GUILayout.Button("CutsceneManager 선택")) { Selection.activeObject = manager; EditorGUIUtility.PingObject(manager); }
            }
            // Stop remains reachable even while viewing an unloaded stage tab.
            if (CutscenePreviewRunner.IsRunning)
            {
                EditorGUILayout.LabelField("전체 테스트 상태", CutscenePreviewRunner.Status);
                if (GUILayout.Button("현재 테스트 중단 / 복원")) CutscenePreviewRunner.Stop();
            }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (manager != null) CutsceneManagerUI.DrawManager(manager);
            else
            {
                EditorGUILayout.HelpBox(scene.IsValid() && scene.isLoaded ? "CutsceneManager가 없습니다. 현재 Stage 씬에서 등록하세요." : "미로드 씬: 마지막 등록된 실제 목록입니다. 탭 변경만으로 씬은 열리지 않습니다.", MessageType.Info);
                var record = CutsceneRegistry.ReadInventory().stages.FirstOrDefault(x => x.stage == stage);
                if (record == null) EditorGUILayout.HelpBox("등록 목록 캐시 없음", MessageType.Warning);
                else foreach (var e in record.entries)
                {
                    EditorGUILayout.LabelField(e.mission + " · " + e.title, EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(e.controllerType + " · " + e.path, EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.HelpBox(e.limitation, MessageType.None);
                }
                if (scene.IsValid() && scene.isLoaded && !EditorApplication.isPlayingOrWillChangePlaymode)
                    if (GUILayout.Button("현재 씬 등록")) CutsceneRegistry.RegisterLoadedStage(scene);
            }
            EditorGUILayout.EndScrollView();
        }
    }
}
