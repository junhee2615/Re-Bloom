#if UNITY_EDITOR
using ReBloom.Electricity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// ElectricityClearEffect 컴포넌트 자동 설정 에디터 도구.
/// ReBloom > Setup > Setup Electricity Clear Effect 에서 실행.
///
/// Stage3 씬의 ElectricityCore 오브젝트에 컴포넌트를 추가하고
/// 렌더러 및 GreenhouseClearCutscene 참조를 자동으로 연결한다.
/// 이미 연결된 참조는 덮어쓰지 않는다.
/// </summary>
public static class SetupElectricityClearEffect
{
    private const string ScenePath = "Assets/ReBloom/Scenes/Stage3.unity";

    private const string Light1Name     = "ElecLight1_low";
    private const string Light2Name     = "ElecLight2_low";
    private const string Light3Name     = "ElecLight3_low";
    private const string EmiCoilName    = "ElectricityCoil_low";
    private const string LumenCoilName  = "ElectricityEmiCoil_low";

    [MenuItem("ReBloom/Setup/Setup Electricity Clear Effect")]
    public static void Setup()
    {
        Scene scene = EnsureScene();
        if (!scene.IsValid()) return;

        // ElectricityCoreMission이 붙어 있는 오브젝트 = ElectricityCore 루트
        ElectricityCoreMission missionComp =
            Object.FindFirstObjectByType<ElectricityCoreMission>(FindObjectsInactive.Include);

        if (missionComp == null)
        {
            Debug.LogError(
                "[SetupElectricityClearEffect] ElectricityCoreMission을 씬에서 찾지 못했습니다. " +
                "Stage3.unity를 열고 다시 실행하세요.");
            return;
        }

        GameObject root = missionComp.gameObject;

        // ── ElectricityClearEffect 컴포넌트 추가 ─────────────
        ElectricityClearEffect effect = root.GetComponent<ElectricityClearEffect>();
        if (effect == null)
        {
            effect = root.AddComponent<ElectricityClearEffect>();
            Undo.RegisterCreatedObjectUndo(root, "Add ElectricityClearEffect");
            Debug.Log($"[SetupElectricityClearEffect] ElectricityClearEffect 추가 → {root.name}", root);
        }
        else
        {
            Debug.Log($"[SetupElectricityClearEffect] 기존 ElectricityClearEffect 갱신 → {root.name}", root);
        }

        SerializedObject so = new SerializedObject(effect);

        // ── 렌더러 연결 ───────────────────────────────────────
        ConnectRenderer(so, "light1",    root.transform, Light1Name);
        ConnectRenderer(so, "light2",    root.transform, Light2Name);
        ConnectRenderer(so, "light3",    root.transform, Light3Name);
        ConnectRenderer(so, "echoCoil",  root.transform, EmiCoilName);
        ConnectRenderer(so, "lumenCoil", root.transform, LumenCoilName);

        // ── ElectricityLightCue 연결 ──────────────────────────
        SerializedProperty lightCueProp = so.FindProperty("lightCue");
        if (lightCueProp != null && lightCueProp.objectReferenceValue == null)
        {
            ElectricityLightCue lightCue = root.GetComponent<ElectricityLightCue>();
            if (lightCue != null)
            {
                lightCueProp.objectReferenceValue = lightCue;
                Debug.Log("[SetupElectricityClearEffect] lightCue 연결 완료");
            }
            else
                Debug.LogWarning("[SetupElectricityClearEffect] ElectricityLightCue를 찾지 못했습니다. Inspector에서 직접 연결하세요.");
        }

        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(effect);

        // ── GreenhouseClearCutscene 필드 연결 ─────────────────
        GreenhouseClearCutscene cutscene =
            Object.FindFirstObjectByType<GreenhouseClearCutscene>(FindObjectsInactive.Include);

        if (cutscene != null)
        {
            SerializedObject cso = new SerializedObject(cutscene);
            SerializedProperty effectProp = cso.FindProperty("electricityClearEffect");

            if (effectProp != null && effectProp.objectReferenceValue == null)
            {
                effectProp.objectReferenceValue = effect;
                cso.ApplyModifiedProperties();
                EditorUtility.SetDirty(cutscene);
                Debug.Log(
                    $"[SetupElectricityClearEffect] GreenhouseClearCutscene.electricityClearEffect 연결 완료 → {cutscene.name}",
                    cutscene);
            }
            else if (effectProp != null && effectProp.objectReferenceValue != null)
            {
                Debug.Log("[SetupElectricityClearEffect] GreenhouseClearCutscene.electricityClearEffect 이미 연결됨 — 유지");
            }
            else
            {
                Debug.LogWarning(
                    "[SetupElectricityClearEffect] GreenhouseClearCutscene에서 electricityClearEffect 필드를 찾지 못했습니다.");
            }
        }
        else
        {
            Debug.LogWarning(
                "[SetupElectricityClearEffect] GreenhouseClearCutscene을 씬에서 찾지 못했습니다. " +
                "Configure Greenhouse Clear Cutscene 메뉴를 먼저 실행한 뒤 다시 시도하세요.");
        }

        EditorSceneManager.MarkSceneDirty(scene);

        // ── 결과 출력 ─────────────────────────────────────────
        Debug.Log(
            "[SetupElectricityClearEffect] 설정 완료!\n" +
            "  ══════════ 연결 상태 ══════════\n" +
            $"  ElectricityCore: {root.name}\n" +
            $"  ElecLight1_low:         {CheckRenderer(so, "light1")}\n" +
            $"  ElecLight2_low:         {CheckRenderer(so, "light2")}\n" +
            $"  ElecLight3_low:         {CheckRenderer(so, "light3")}\n" +
            $"  ElectricityCoil_low:    {CheckRenderer(so, "echoCoil")}\n" +
            $"  ElectricityEmiCoil_low: {CheckRenderer(so, "lumenCoil")}\n" +
            "  ══════════ 다음 단계 ══════════\n" +
            "  1. Inspector에서 ElectricityClearEffect 컴포넌트 확인\n" +
            "  2. 발광 색상(HDR), 타이밍 값 조정 가능\n" +
            "  3. Play 모드 → DebugPlayPreview ContextMenu로 테스트\n" +
            "  4. Configure Greenhouse Clear Cutscene 메뉴로 컷씬 전체 재확인",
            root);
    }

    // ── 렌더러 연결 헬퍼 ────────────────────────────────────

    private static void ConnectRenderer(
        SerializedObject so, string propName,
        Transform root, string meshName)
    {
        SerializedProperty prop = so.FindProperty(propName);
        if (prop == null) return;
        if (prop.objectReferenceValue != null) return;  // 이미 연결됨 — 유지

        Renderer r = FindRendererByName(root, meshName);
        if (r != null)
        {
            prop.objectReferenceValue = r;
            Debug.Log($"[SetupElectricityClearEffect] {propName} → {r.name} 연결 완료");
        }
        else
        {
            Debug.LogWarning(
                $"[SetupElectricityClearEffect] {meshName} 렌더러를 찾지 못했습니다. " +
                "Inspector에서 직접 연결하세요.");
        }
    }

    // 꺼진 자식까지 포함해 이름으로 렌더러를 찾는다.
    private static Renderer FindRendererByName(Transform root, string name)
    {
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r.name == name) return r;
        return null;
    }

    private static string CheckRenderer(SerializedObject so, string propName)
    {
        SerializedProperty prop = so.FindProperty(propName);
        return prop?.objectReferenceValue != null
            ? $"✅ {prop.objectReferenceValue.name}"
            : "❌ 미연결 (Inspector에서 직접 연결)";
    }

    // ── 씬 관리 ─────────────────────────────────────────────

    private static Scene EnsureScene()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        if (scene.IsValid() && scene.path == ScenePath)
            return scene;

        if (EditorSceneManager.GetActiveScene().isDirty)
        {
            bool save = EditorUtility.DisplayDialog(
                "씬 저장",
                "현재 씬에 저장되지 않은 변경이 있습니다. 저장 후 Stage3.unity를 열겠습니까?",
                "저장 후 열기", "취소");
            if (!save) return default;
            EditorSceneManager.SaveOpenScenes();
        }

        return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
    }
}
#endif
