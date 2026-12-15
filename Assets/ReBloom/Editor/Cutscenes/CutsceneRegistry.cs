using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ReBloom.Cutscenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

namespace ReBloom.EditorTools.Cutscenes
{
    public static class CutsceneRegistry
    {
        public const string InventoryPath = "Assets/ReBloom/Editor/Cutscenes/CutsceneInventory.json";
        public const string SceneFolder = "Assets/ReBloom/Scenes/";
        public sealed class Definition
        {
            public string type, mission, title, reason;
            public CutscenePreviewKind preview;
            public Definition(string t, string m, string name, string restriction,
                CutscenePreviewKind kind = CutscenePreviewKind.Restricted)
            { type = t; mission = m; title = name; reason = restriction; preview = kind; }
        }
        public static readonly Dictionary<string, Definition[]> Definitions = new Dictionary<string, Definition[]>
        {
            { "Stage1", new[] {
                new Definition("GeneratorMissionManager", "01 발전기", "발전기 클리어 효과", "NetworkBehaviour의 미션 클리어 처리와 결합. 독립 재생 불가."),
                new Definition("ValveMissionManager", "02 밸브", "밸브 완료 / 물 소리", "미션 상태와 RPC 경로를 직접 호출하지 않습니다."),
                new Definition("LeverMissionManager", "03 배전반", "복원 / 기차 문 개방", "Host 권한, 완료 보고 RPC, 복원 상태를 함께 변경하므로 제한."),
                new Definition("Stage1XRCutsceneRigFollower", "03 배전반", "Stage 1 복원 Timeline", "CutsceneFinished가 LeverMissionManager의 완료 RPC로 연결됨. Timeline 신호/복원 상태 분리 필요."),
                new Definition("TrainDepartureManager", "전환", "기차 출발 → Stage 2", "TrainFloor / NetworkObject / 탑승 동기화 및 실제 Stage2 로드를 포함하므로 제한.") } },
            { "Stage2", new[] {
                new Definition("Mission1ClearCutscene", "01 수로", "수로 정화 / 수위 상승", "물 복원 상태와 완료 콜백의 스냅샷이 없어 독립 Reset을 보장할 수 없음."),
                new Definition("PlantClearSequence", "02 수생식물", "식물 미션 클리어 트리거", "MissionCleared와 played 플래그를 변경하므로 테스트 실행 금지."),
                new Definition("Stage2SkyCutscene", "02 수생식물", "하늘 / 식생 / 물고기 복원", "PlantClearSequence와 환경의 영구 복원에 결합. 원상 복구 계약이 없어 제한."),
                new Definition("RootDiscoveryCutscene", "03 뿌리 찾기", "뿌리 발견 안내 이동", "TravelFinished가 RootMissionManager 진행과 연결되므로 제한."),
                new Definition("RootMissionManager", "04 뿌리 활성화", "뿌리 활성화 완료", "RootMissionNet의 Networked 상태 및 RPC에 결합된 게임플레이 효과."),
                new Definition("Stage2TeleporterCutscene", "전환", "Stage 3 텔레포터 안내", "CutsceneFinished가 다음 진행과 연결되고 VFX의 독립 복원 경로가 없어 제한.") } },
            { "Stage3", new[] {
                new Definition("SolarPanelRepairCutscene", "01 태양광", "패널별 복구 (4개 촬영점)", "패널 Repaired 이벤트 / 복구 외형 / 큐와 결합. 상태 되돌리기 없는 직접 실행은 제한."),
                new Definition("SolarFacilityClearCutscene", "01 태양광", "전체 시설 복원", "기존 EditorTestPlay도 hasPlayed와 영구 발광/파티클 상태를 변경하므로 제한."),
                new Definition("Stage3TeleporterCutscene", "01 태양광", "시설 텔레포터 안내", "Preview 종료에도 CutsceneFinished가 발생하므로 제한."),
                new Definition("Stage3RiverCutscene", "02 수변", "강 복원", "onShotStarted UnityEvent가 실제 강 복원과 사운드를 실행하므로 제한."),
                new Definition("WaterfrontTeleporterCutscene", "02 수변", "수변 텔레포터 안내", "Preview 종료에도 CutsceneFinished가 발생하므로 제한."),
                new Definition("WaterCoreClearCutscene", "03-1 물 코어", "물줄기 복원 관찰", "기존 TryPlay(true)와 물 상태 복원을 재사용. NetworkRunner/HardwareRig 없는 단독 Stage3 Play에서만 허용.", CutscenePreviewKind.WaterCore),
                new Definition("PlantCoreClearCutscene", "03-2 식물 코어", "씨앗 흡수 / 새싹 성장", "기존 ContextPlay의 명시적 preview=true 및 식물 스냅샷 복원을 재사용. 단독 오프라인 Play 전용.", CutscenePreviewKind.PlantCore),
                new Definition("ElectricityClearEffect", "03-3 전기 코어", "전기 코어 활성화", "NetworkObject 아래의 미션 효과. 실제 권한/진행 상태 보존을 위해 제한."),
                new Definition("GreenhouseClearCutscene", "03-3 온실", "물 / 꽃 / 나무 복원", "기존 Preview가 복구 애니메이션/BGM 상태를 초기화함. 중단 시 원상태 보장 전까지 제한."),
                new Definition("Stage3EndingCutscene", "엔딩", "배우 / 공명 / 최종 복원 Timeline", "EndingActionTrack, 성장 완료, 크레딧과 결합. 독립 롤백 경로가 없어 제한."),
                new Definition("EndingCredits", "엔딩", "크레딧 / 손 흔들기", "Stage3EndingCutscene의 배우 및 라이브 샷 상태에 의존하므로 제한.") } }
        };

        [Serializable] public sealed class Inventory { public List<StageRecord> stages = new List<StageRecord>(); }
        [Serializable] public sealed class StageRecord { public string stage; public List<ItemRecord> entries = new List<ItemRecord>(); }
        [Serializable] public sealed class ItemRecord
        { public string id, mission, title, controllerType, path, globalId, limitation; public CutscenePreviewKind preview; }

        public static IEnumerable<Component> Discover(Scene scene)
        {
            var names = new HashSet<string>(Definitions.Values.SelectMany(x => x).Select(x => x.type));
            return scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MonoBehaviour>(true))
                .Where(x => x != null && (names.Contains(x.GetType().Name) ||
                    x.GetType().Name.EndsWith("Cutscene", StringComparison.Ordinal) ||
                    x.GetType().Name.EndsWith("ClearSequence", StringComparison.Ordinal))).Cast<Component>();
        }
        public static CutsceneManager Find(Scene s) => s.IsValid() && s.isLoaded
            ? s.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<CutsceneManager>(true)).FirstOrDefault() : null;
        public static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;
        public static bool IsPlaying(Component c)
        {
            if (c == null) return false;
            var prop = c.GetType().GetProperty("IsPlaying");
            return prop != null && prop.PropertyType == typeof(bool) && (bool)prop.GetValue(c);
        }
        public static List<string> Validate(CutsceneManager manager)
        {
            var issues = new List<string>();
            if (manager == null) { issues.Add("CutsceneManager 미등록"); return issues; }
            var seen = new HashSet<Component>();
            var ids = new HashSet<string>();
            foreach (var e in manager.entries)
            {
                if (string.IsNullOrEmpty(e.id) || !ids.Add(e.id)) issues.Add(e.title + ": 비어 있거나 중복된 항목 ID");
                if (e.controller == null) { issues.Add(e.title + ": 컨트롤러 누락"); continue; }
                if (!seen.Add(e.controller)) issues.Add(e.title + ": 컨트롤러 중복 등록");
                if (e.controller.gameObject.scene != manager.gameObject.scene) issues.Add(e.title + ": 다른 씬 참조");
                foreach (var o in e.related) if (o == null) issues.Add(e.title + ": 관련 오브젝트 누락");
                var it = new SerializedObject(e.controller).GetIterator();
                while (it.NextVisible(true))
                    if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue == null && it.objectReferenceInstanceIDValue != 0)
                        issues.Add(e.title + ": Missing Reference " + it.propertyPath);
                if (e.controller is PlayableDirector director && director.playableAsset != null)
                    foreach (var binding in director.playableAsset.outputs)
                        if (binding.outputTargetType != null && director.GetGenericBinding(binding.sourceObject) == null)
                            issues.Add(e.title + ": 기존 Timeline Binding 비어 있음 — " + binding.streamName);
            }
            foreach (var c in Discover(manager.gameObject.scene)) if (!seen.Contains(c)) issues.Add("미등록: " + c.GetType().Name + " / " + PathOf(c.transform));
            foreach (var d in manager.gameObject.scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<PlayableDirector>(true)))
                if (!manager.entries.Any(e => e.controller == d || e.related.Contains(d))) issues.Add("미등록 Timeline: " + PathOf(d.transform));
            return issues;
        }
        public static Inventory ReadInventory() => File.Exists(InventoryPath)
            ? JsonUtility.FromJson<Inventory>(File.ReadAllText(InventoryPath)) : new Inventory();

        // Called explicitly by the setup command or a developer. Never opens or saves another scene.
        public static CutsceneManager RegisterLoadedStage() => RegisterLoadedStage(SceneManager.GetActiveScene());
        public static CutsceneManager RegisterLoadedStage(Scene scene)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Edit Mode에서만 등록할 수 있습니다.");
            if (!scene.IsValid() || !scene.isLoaded) throw new InvalidOperationException("먼저 해당 Stage 씬을 여세요.");
            if (!Definitions.ContainsKey(scene.name)) throw new InvalidOperationException("Stage1~3 씬만 지원합니다.");
            var manager = Find(scene);
            if (manager == null)
            {
                var go = new GameObject("CutsceneManager"); SceneManager.MoveGameObjectToScene(go, scene);
                Undo.RegisterCreatedObjectUndo(go, "Create cutscene reference index"); manager = Undo.AddComponent<CutsceneManager>(go);
            }
            Undo.RecordObject(manager, "Register cutscenes"); manager.stage = scene.name;
            var components = Discover(scene).ToList();
            // Preserve manually assigned entries and references on refresh.
            foreach (var def in Definitions[scene.name])
            foreach (var c in components.Where(x => x.GetType().Name == def.type))
            {
                var entry = manager.entries.FirstOrDefault(x => x.controller == c);
                if (entry == null)
                {
                    entry = new CutsceneEntry { id = Guid.NewGuid().ToString("N"), controller = c, mission = def.mission,
                        title = def.title, preview = def.preview, limitation = def.reason };
                    manager.entries.Add(entry);
                }
                if (string.IsNullOrEmpty(entry.id)) entry.id = Guid.NewGuid().ToString("N");
                if (!entry.related.Contains(c.gameObject)) entry.related.Add(c.gameObject);
                var it = new SerializedObject(c).GetIterator();
                while (it.NextVisible(true))
                    if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue != null &&
                        !EditorUtility.IsPersistent(it.objectReferenceValue) && !entry.related.Contains(it.objectReferenceValue))
                        entry.related.Add(it.objectReferenceValue);
            }
            // Keep legacy/unowned directors visible, without inventing a controller or rebinding them.
            foreach (var director in scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<PlayableDirector>(true)))
            {
                if (manager.entries.Any(e => e.controller == director || e.related.Contains(director))) continue;
                var entry = new CutsceneEntry { id = Guid.NewGuid().ToString("N"), mission = "기존 별도 Timeline",
                    title = director.playableAsset != null ? director.playableAsset.name : director.name,
                    controller = director, limitation = "기존 독립 Director. Binding과 완료 동작 검토 전 테스트 재생 제한." };
                if (director.playableAsset != null) entry.related.Add(director.playableAsset);
                manager.entries.Add(entry);
            }
            // Include incoming mission/event owners as navigation links, without rewiring them.
            var byController = manager.entries.Where(e => e.controller != null)
                .GroupBy(e => e.controller).ToDictionary(g => g.Key, g => g.First());
            foreach (var owner in scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<MonoBehaviour>(true)))
            {
                if (owner == null || owner == manager) continue;
                var it = new SerializedObject(owner).GetIterator();
                while (it.NextVisible(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var referenced = it.objectReferenceValue as Component;
                    if (referenced != null && byController.TryGetValue(referenced, out var entry) &&
                        owner != referenced && !entry.related.Contains(owner)) entry.related.Add(owner);
                }
            }
            foreach (var audited in manager.entries)
            {
                bool supported = CutscenePreviewRunner.Supports(audited.controller);
                if (supported && audited.preview == CutscenePreviewKind.Restricted) audited.preview = CutscenePreviewKind.LocalPresentation;
                audited.limitation = CutscenePreviewRunner.Capability(audited.controller);
            }
            EditorUtility.SetDirty(manager); EditorSceneManager.MarkSceneDirty(scene);
            return manager;
        }

        // Reparent only reviewed, standalone, non-prefab cinematic roots. Mission/network objects stay put.
        public static void GroupReviewedRoots(CutsceneManager manager)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Edit Mode 전용");
            foreach (var e in manager.entries)
            {
                if (e.controller == null) continue;
                var t = e.controller.transform;
                if (t.parent != null || PrefabUtility.IsPartOfAnyPrefab(t.gameObject) ||
                    t.GetComponentInChildren<Fusion.NetworkObject>(true) != null ||
                    !(e.controller.GetType().Name.Contains("Cutscene")) ||
                    !Definitions.Values.SelectMany(x => x).Any(d => d.type == e.controller.GetType().Name)) continue;
                var group = manager.transform.Find(e.mission);
                if (group == null)
                {
                    var go = new GameObject(e.mission); Undo.RegisterCreatedObjectUndo(go, "Group cinematic roots");
                    go.transform.SetParent(manager.transform, false); group = go.transform;
                }
                Undo.SetTransformParent(t, group, "Group cinematic root (world pose preserved)");
            }
            EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        }
        public static void UpdateInventory(CutsceneManager manager)
        {
            var data = ReadInventory(); var record = data.stages.FirstOrDefault(s => s.stage == manager.stage);
            if (record != null) data.stages.Remove(record);
            record = new StageRecord { stage = manager.stage };
            foreach (var e in manager.entries)
                record.entries.Add(new ItemRecord { id = e.id, mission = e.mission, title = e.title,
                    controllerType = e.controller != null ? e.controller.GetType().Name : "Missing",
                    path = e.controller != null ? PathOf(e.controller.transform) : "Missing",
                    globalId = e.controller != null ? GlobalObjectId.GetGlobalObjectIdSlow(e.controller).ToString() : "",
                    limitation = e.limitation, preview = e.preview });
            data.stages.Add(record);
            File.WriteAllText(InventoryPath, JsonUtility.ToJson(data, true)); AssetDatabase.ImportAsset(InventoryPath);
        }
    }
}
