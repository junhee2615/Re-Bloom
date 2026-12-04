using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FlatKit;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 졸업전시 명함 렌티큘러 이미지 촬영 도구.
///
/// 씬에 BusinessCardCamera(실제 Camera 오브젝트)를 배치하고
/// Game 뷰로 구도를 확인한 뒤 4500×2500 PNG를 저장합니다.
///
/// Card 04 RESONANCE — Stage2 거대 나무, 안개 전/후
/// Card 05 CONNECTION — Stage3 엔딩 HandReach 측면 구도 (루멘+에코 / 루멘만 / 에코만)
/// </summary>
public class BusinessCardCapture : EditorWindow
{
    // ── 출력 ──────────────────────────────────────────────────────────────
    private const string OutputFolder = "Assets/ReBloom/KeyArt/BusinessCards";
    private const int    CaptureW     = 4500;
    private const int    CaptureH     = 2500;
    private const int    MsaaSamples  = 4;
    private const string CameraName   = "BusinessCardCamera";

    private const float Card05DefaultFov  = 40f;

    // ── 직렬화 상태 ───────────────────────────────────────────────────────
    [SerializeField] private Camera captureCamera;
    [SerializeField] private float  nearClip   = 0.3f;
    [SerializeField] private float  farClip    = 1000f;
    [SerializeField] private bool   hideGameUI = true;
    [SerializeField] private bool card04PrintCorrection = true;
    [SerializeField] private float card04ExposureEV = 0.5f;
    [SerializeField] private float card04Vignette = 0.65f;
    [SerializeField] private float card04FogMultiplier = 0.75f;
    [SerializeField] private float card05EmissionPercent = 15f;

    // ── 런타임 상태 ───────────────────────────────────────────────────────
    private GameObject previewLumenGo;
    private GameObject previewEchoGo;
    private Renderer[] card05LumenRenderers;
    private Renderer[] card05EchoRenderers;
    private bool[] card05LumenStates;
    private bool[] card05EchoStates;
    private Card05Appearance card05Appearance;
    private string      lastStatus     = string.Empty;
    private MessageType lastStatusType = MessageType.Info;
    private Vector2     scroll;
    private Card04Effects card04Preview;
    private bool? card04PreviewBefore;

    private void OnEnable()
    {
        UnityEditor.SceneManagement.EditorSceneManager.sceneClosing += OnCaptureSceneClosing;
        UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnCard05SceneSaving;
        EditorApplication.playModeStateChanged += OnCapturePlayModeChanged;
    }

    private void OnDisable()
    {
        CleanupPreviewCharacters();
        RestoreCard04Preview();
        DeleteCaptureCamera();
        UnityEditor.SceneManagement.EditorSceneManager.sceneClosing -= OnCaptureSceneClosing;
        UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= OnCard05SceneSaving;
        EditorApplication.playModeStateChanged -= OnCapturePlayModeChanged;
    }

    private void OnCaptureSceneClosing(UnityEngine.SceneManagement.Scene scene, bool removingScene)
    {
        CleanupPreviewCharacters();
        RestoreCard04Preview();
        DeleteCaptureCamera();
    }

    private void OnCard05SceneSaving(UnityEngine.SceneManagement.Scene scene, string path)
    {
        // 씬 저장 직전에 촬영 전용 카메라 및 임시 오브젝트를 제거해 직렬화 방지.
        DeleteCaptureCamera();
        if (previewLumenGo != null && previewLumenGo.scene == scene) CleanupPreviewCharacters();
    }

    private void OnCapturePlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.ExitingPlayMode)
        {
            CleanupPreviewCharacters();
            RestoreCard04Preview();
            DeleteCaptureCamera();
        }
    }

    private void DeleteCaptureCamera()
    {
        if (captureCamera != null)
        {
            DestroyImmediate(captureCamera.gameObject);
            captureCamera = null;
        }
        // 도구가 비활성화된 상태에서 씬에 남아있을 수 있는 카메라도 제거
        var orphan = GameObject.Find(CameraName);
        if (orphan != null) DestroyImmediate(orphan);
    }

    // ── 메뉴 ─────────────────────────────────────────────────────────────
    [MenuItem("Re_Bloom/KeyArt/Business Card Capture", priority = 530)]
    private static void Open()
    {
        var w = GetWindow<BusinessCardCapture>("명함 촬영");
        w.minSize = new Vector2(480f, 600f);
        w.Show();
    }

    private void OnDestroy()
    {
        CleanupPreviewCharacters();
        DeleteCaptureCamera();
    }

    // ── GUI ───────────────────────────────────────────────────────────────
    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);

        DrawHeader();
        EditorGUILayout.Space(6f);
        DrawCameraSection();
        EditorGUILayout.Space(10f);
        DrawCard04Section();
        EditorGUILayout.Space(10f);
        DrawCard05Section();
        EditorGUILayout.Space(6f);
        DrawSharedSection();

        if (!string.IsNullOrEmpty(lastStatus))
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.HelpBox(lastStatus, lastStatusType);
        }

        EditorGUILayout.EndScrollView();
    }

    private void DrawHeader()
    {
        EditorGUILayout.LabelField("졸업전시 명함 렌티큘러 촬영", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            $"출력: {CaptureW}×{CaptureH} (9:5) PNG → {OutputFolder}/\n" +
            "씬에 BusinessCardCamera를 배치하고 Game 뷰로 구도를 확인한 뒤 저장하세요.\n" +
            "Game 뷰 해상도를 Custom 4500×2500 (또는 9:5 비율)으로 설정하면 정확히 일치합니다.",
            MessageType.Info);
    }

    // ── 카메라 관리 ───────────────────────────────────────────────────────
    private void DrawCameraSection()
    {
        EditorGUILayout.LabelField("촬영 카메라", EditorStyles.boldLabel);

        var selectedCamera = (Camera)EditorGUILayout.ObjectField(
            "카메라", captureCamera, typeof(Camera), true);
        if (selectedCamera != captureCamera) RestoreCard04Preview();
        captureCamera = selectedCamera;

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("씬에 카메라 생성"))
                captureCamera = CreateCaptureCamera();

            if (GUILayout.Button("Scene 뷰 구도 가져오기", EditorStyles.miniButton))
            {
                if (captureCamera != null) PullFromSceneView(captureCamera);
                else SetStatus("카메라를 먼저 생성하세요.", MessageType.Warning);
            }
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Scene 뷰로 보내기", EditorStyles.miniButton))
            {
                if (captureCamera != null) PushToSceneView(captureCamera);
            }
            if (GUILayout.Button("Hierarchy에서 선택", EditorStyles.miniButton))
            {
                if (captureCamera != null) Selection.activeGameObject = captureCamera.gameObject;
            }
        }

        if (captureCamera != null)
        {
            var t    = captureCamera.transform;
            float fov = captureCamera.fieldOfView;
            float hFov = 2f * Mathf.Atan(
                Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * CaptureW / CaptureH) * Mathf.Rad2Deg;
            EditorGUILayout.LabelField(
                $"위치: {t.position:F2}  회전: {t.eulerAngles:F1}  FOV: {fov:F1}° (가로 {hFov:F1}°)",
                EditorStyles.miniLabel);
        }
        else
        {
            EditorGUILayout.HelpBox("카메라가 없습니다. '씬에 카메라 생성'을 눌러주세요.", MessageType.Warning);
        }

        EditorGUILayout.Space(2f);
        using (new EditorGUILayout.HorizontalScope())
        {
            nearClip = EditorGUILayout.FloatField("Near", nearClip, GUILayout.Width(140f));
            farClip  = EditorGUILayout.FloatField("Far",  farClip,  GUILayout.Width(140f));
        }
        hideGameUI = EditorGUILayout.Toggle("게임 UI 숨기기 (Canvas)", hideGameUI);

        EditorGUILayout.LabelField(
            "⚠ 촬영 완료 후 BusinessCardCamera를 씬에서 직접 삭제하세요 (플레이 모드 전).",
            new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = new Color(0.9f, 0.5f, 0f) } });
    }

    private Camera CreateCaptureCamera()
    {
        var existing = GameObject.Find(CameraName);
        if (existing != null)
        {
            var c = existing.GetComponent<Camera>();
            if (c != null) { SetStatus("기존 BusinessCardCamera를 사용합니다.", MessageType.Info); return c; }
        }

        var go = new GameObject(CameraName);

        // Scene 뷰 카메라 위치를 초기값으로 사용
        var sv = SceneView.lastActiveSceneView;
        if (sv != null)
            go.transform.SetPositionAndRotation(
                sv.camera.transform.position, sv.camera.transform.rotation);

        var cam = go.AddComponent<Camera>();
        cam.nearClipPlane = nearClip;
        cam.farClipPlane  = farClip;
        cam.cullingMask   = ~0;
        cam.aspect        = (float)CaptureW / CaptureH; // 9:5 고정

        var cd = go.AddComponent<UniversalAdditionalCameraData>();
        cd.renderPostProcessing = true;
        cd.antialiasing         = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        cd.antialiasingQuality  = AntialiasingQuality.High;

        Undo.RegisterCreatedObjectUndo(go, "Create BusinessCardCamera");
        Selection.activeGameObject = go;
        SetStatus($"'{CameraName}' 생성 완료. Hierarchy에서 선택해 Transform을 조정하세요.", MessageType.Info);
        return cam;
    }

    private static void PullFromSceneView(Camera cam)
    {
        var sv = SceneView.lastActiveSceneView;
        if (sv == null) return;
        Undo.RecordObject(cam.transform, "BCC Pull From SceneView");
        cam.transform.SetPositionAndRotation(
            sv.camera.transform.position, sv.camera.transform.rotation);
        cam.fieldOfView = sv.camera.fieldOfView;
    }

    private static void PushToSceneView(Camera cam)
    {
        var sv = SceneView.lastActiveSceneView;
        if (sv == null) return;
        sv.pivot    = cam.transform.position + cam.transform.forward * sv.cameraDistance;
        sv.rotation = cam.transform.rotation;
        sv.Repaint();
    }

    // ── CARD 04 ───────────────────────────────────────────────────────────
    private void DrawCard04Section()
    {
        EditorGUILayout.LabelField("Card 04 — RESONANCE (Stage2 거대 나무)", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Stage2 씬을 열고 거대 나무(PlantCore) 영역으로 카메라를 이동하세요.\n" +
            "게임 설정을 복제한 뒤 명함 촬영 전용 보정을 적용합니다. 원본 에셋은 변경하지 않습니다.",
            MessageType.None);

        EditorGUI.BeginChangeCheck();
        card04PrintCorrection = EditorGUILayout.Toggle("명함 인쇄용 보정", card04PrintCorrection);
        using (new EditorGUI.DisabledScope(!card04PrintCorrection))
        {
            card04ExposureEV = EditorGUILayout.FloatField("공통 추가 노출 (EV)", card04ExposureEV);
            card04Vignette = EditorGUILayout.Slider("Before 비네팅 강도", card04Vignette, 0f, 1f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("비네팅 0.65")) { card04Vignette = 0.65f; GUI.changed = true; }
                if (GUILayout.Button("비네팅 0.70")) { card04Vignette = 0.70f; GUI.changed = true; }
            }
            card04FogMultiplier = EditorGUILayout.Slider("Before 안개 배율", card04FogMultiplier, 0f, 1f);
            EditorGUILayout.LabelField("비네팅 부드러움 0.4 · Bloom/기존 색 보정 유지", EditorStyles.miniLabel);
        }
        if (EditorGUI.EndChangeCheck() && card04PreviewBefore.HasValue)
            SetCard04Preview(card04PreviewBefore.Value);

        // 안개 실시간 토글 (Game 뷰 미리보기용)
        var fog = FindFog();
        if (fog != null)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("안개 활성 (Before 미리보기)", EditorStyles.miniButton))
                    SetCard04Preview(before: true);
                if (GUILayout.Button("안개 제거 (After 미리보기)", EditorStyles.miniButton))
                    SetCard04Preview(before: false);
            }
            EditorGUILayout.LabelField(
                $"현재 안개: {(fog.isActive ? "활성" : "비활성")}",
                EditorStyles.miniLabel);
        }
        else
        {
            EditorGUILayout.LabelField("FlatKitFog를 찾지 못했습니다.", EditorStyles.miniLabel);
        }

        EditorGUILayout.Space(2f);

        if (card04Preview != null && GUILayout.Button("Card04 미리보기 종료 / 원래 설정 복원", EditorStyles.miniButton))
            RestoreCard04Preview();

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Before Print 저장\n(현재 보정값)", GUILayout.Height(44f)))
                CaptureCard04(fogOff: false);
            if (GUILayout.Button("After Print 저장\n(공통 노출 보정)", GUILayout.Height(44f)))
                CaptureCard04(fogOff: true);
        }
        if (GUILayout.Button("비교 3장 저장: Before 0.65 / Before 0.70 / After", GUILayout.Height(28f)))
        {
            if (!card04PrintCorrection)
                SetStatus("비교 촬영은 '명함 인쇄용 보정'을 켜고 실행하세요.", MessageType.Warning);
            else
            {
                CaptureCard04(false, "Resonance_Before_V065.png", 0.65f);
                CaptureCard04(false, "Resonance_Before_V070.png", 0.70f);
                CaptureCard04(true, "Resonance_After_Print.png");
            }
        }
        EditorGUILayout.LabelField("기존 파일이 있으면 _001 등 번호를 붙여 새로 저장합니다.", EditorStyles.miniLabel);
    }

    private void CaptureCard04(bool fogOff, string filename = null, float? captureVignette = null)
    {
        if (!CheckCamera()) return;
        float vignette = captureVignette ?? card04Vignette;
        filename = filename ?? (fogOff ? "Resonance_After_Print.png" :
            card04PrintCorrection && Mathf.Approximately(vignette, 0.65f) ? "Resonance_Before_V065.png" :
            card04PrintCorrection && Mathf.Approximately(vignette, 0.70f) ? "Resonance_Before_V070.png" : "Resonance_Before_Print.png");
        filename = UnusedCard04Filename(filename);

        bool? previousPreview = card04PreviewBefore;
        RestoreCard04Preview();
        var  saved        = hideGameUI ? HideAllCanvases() : null;
        var outlines = FindObjectsByType<Outline>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var outlineStates = Array.ConvertAll(outlines, o => o.enabled);

        try
        {
            using (var effects = new Card04Effects(captureCamera, !fogOff, card04PrintCorrection,
                       card04ExposureEV, vignette, card04FogMultiplier))
            {
                DisableOutlines();
                CaptureFromCamera(filename);
            }
        }
        catch (Exception e)
        {
            SetStatus($"Card04 시야 제약 설정 오류: {e.Message}", MessageType.Error);
            Debug.LogException(e);
        }
        finally
        {
            for (int i = 0; i < outlines.Length; ++i)
                if (outlines[i] != null) outlines[i].enabled = outlineStates[i];
            if (saved != null) RestoreCanvases(saved);
            if (previousPreview.HasValue) SetCard04Preview(previousPreview.Value);
        }
    }

    private static string UnusedCard04Filename(string filename)
    {
        string stem = Path.GetFileNameWithoutExtension(filename);
        string extension = Path.GetExtension(filename);
        string candidate = filename;
        int index = 1;
        while (File.Exists(Path.Combine(OutputFolder, candidate)) || File.Exists(Path.Combine(OutputFolder, candidate) + ".meta"))
            candidate = $"{stem}_{index++:D3}{extension}";
        return candidate;
    }

    private void SetCard04Preview(bool before)
    {
        if (!CheckCamera()) return;
        RestoreCard04Preview();
        try
        {
            card04Preview = new Card04Effects(captureCamera, before, card04PrintCorrection,
                card04ExposureEV, card04Vignette, card04FogMultiplier);
            card04PreviewBefore = before;
            EditorApplication.QueuePlayerLoopUpdate();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
        catch (Exception e)
        {
            SetStatus($"Card04 시야 제약 설정 오류: {e.Message}", MessageType.Error);
            Debug.LogException(e);
        }
    }

    private void RestoreCard04Preview()
    {
        card04Preview?.Dispose();
        card04Preview = null;
        card04PreviewBefore = null;
        EditorApplication.QueuePlayerLoopUpdate();
    }

    // Copy the game's complete profile, then drive it with the game's own VolumeConstraint.
    // Optional print adjustments affect these temporary copies only, never game assets.
    private sealed class Card04Effects : IDisposable
    {
        private UniversalAdditionalCameraData cameraData;
        private bool addedCameraData;
        private bool originalPostProcessing;
        private LayerMask originalMask;
        private GameObject volumeObject;
        private VolumeProfile profile;
        private VolumeProfile runtimeProfile;
        private FlatKitFog fog;
        private bool originalFogActive;
        private FieldInfo fogMaterialField;
        private Material originalFogMaterial;
        private Material printFogMaterial;
        private GameObject exposureObject;
        private VolumeProfile exposureProfile;
        private bool disposed;

        public Card04Effects(Camera camera, bool before, bool printCorrection,
            float exposureEV, float vignetteIntensity, float fogMultiplier)
        {
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ReBloom/Prefabs/ResonanceSystem.prefab");
                var controller = prefab != null ? prefab.GetComponentInChildren<ResonanceController>(true) : null;
                if (controller == null) throw new InvalidOperationException("게임의 ResonanceSystem 프리팹을 찾지 못했습니다.");
                var configField = typeof(ResonanceController).GetField("volume", BindingFlags.Instance | BindingFlags.NonPublic);
                var volumeField = typeof(VolumeConstraint).GetField("resonanceVolume", BindingFlags.Instance | BindingFlags.NonPublic);
                var config = configField?.GetValue(controller) as VolumeConstraint;
                var sourceVolume = config != null ? volumeField?.GetValue(config) as Volume : null;
                if (sourceVolume == null || sourceVolume.sharedProfile == null)
                    throw new InvalidOperationException("게임의 공명 Volume/Profile 참조를 확인하세요.");

                // Use a volume-only layer unused by existing volumes, isolated to this camera.
                int layer = 31;
                var volumes = FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                while (layer >= 0 && Array.Exists(volumes, v => v.gameObject.layer == layer)) --layer;
                if (layer < 0) throw new InvalidOperationException("촬영 Volume 전용 레이어를 확보하지 못했습니다.");
                cameraData = camera.GetComponent<UniversalAdditionalCameraData>();
                if (cameraData == null) { cameraData = camera.gameObject.AddComponent<UniversalAdditionalCameraData>(); addedCameraData = true; }
                originalMask = cameraData.volumeLayerMask;
                originalPostProcessing = cameraData.renderPostProcessing;

                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.name = "Card04 Lumen Profile (Temporary)";
                profile.hideFlags = HideFlags.HideAndDontSave;
                foreach (var component in sourceVolume.sharedProfile.components)
                {
                    var clone = Instantiate(component);
                    clone.hideFlags = HideFlags.HideAndDontSave;
                    profile.components.Add(clone);
                }
                volumeObject = new GameObject("Card04 Lumen Volume (Temporary)") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
                var volume = volumeObject.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = sourceVolume.priority;
                volume.sharedProfile = profile;

                var constraint = JsonUtility.FromJson<VolumeConstraint>(JsonUtility.ToJson(config));
                volumeField.SetValue(constraint, volume);
                constraint.Initialize(before, camera);
                runtimeProfile = volume.profile;
                constraint.ApplyPostFx(inactive: !before);
                constraint.Snap(inactive: !before);
                if (printCorrection)
                {
                    if (before && runtimeProfile.TryGet<Vignette>(out var vignette))
                        vignette.intensity.Override(Mathf.Clamp01(vignetteIntensity));

                    // Keep the game's color/Bloom blend intact. A full-weight exposure-only
                    // override adds the SAME EV after either game weight (Before=1, After=.6).
                    float baseExposure = 0f;
                    if (runtimeProfile.TryGet<ColorAdjustments>(out var colors) && colors.active && colors.postExposure.overrideState)
                        baseExposure = colors.postExposure.value * volume.weight;
                    exposureProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                    exposureProfile.name = "Card04 Print Exposure (Temporary)";
                    exposureProfile.hideFlags = HideFlags.HideAndDontSave;
                    var exposure = exposureProfile.Add<ColorAdjustments>(false);
                    exposure.hideFlags = HideFlags.HideAndDontSave;
                    exposure.postExposure.Override(baseExposure + exposureEV);
                    exposureObject = new GameObject("Card04 Print Exposure (Temporary)") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
                    var exposureVolume = exposureObject.AddComponent<Volume>();
                    exposureVolume.isGlobal = true;
                    exposureVolume.priority = volume.priority + 1f;
                    exposureVolume.weight = 1f;
                    exposureVolume.sharedProfile = exposureProfile;
                }
                cameraData.volumeLayerMask = 1 << layer;
                cameraData.renderPostProcessing = true;
                fog = FindFog();
                originalFogActive = fog != null && fog.isActive;
                if (before && printCorrection && fog != null)
                {
                    // FlatKit's pass reads _effectMaterial directly. Do not edit its
                    // FogSettings asset or material subasset, and do not recreate the renderer.
                    fogMaterialField = typeof(FlatKitFog).GetField("_effectMaterial", BindingFlags.Instance | BindingFlags.NonPublic);
                    originalFogMaterial = fogMaterialField?.GetValue(fog) as Material;
                    if (originalFogMaterial == null) throw new InvalidOperationException("FlatKit 안개 렌더 머티리얼을 찾지 못했습니다.");
                    printFogMaterial = new Material(originalFogMaterial) { name = "Card04 Print Fog (Temporary)", hideFlags = HideFlags.HideAndDontSave };
                    foreach (string property in new[] { "_DistanceFogIntensity", "_HeightFogIntensity" })
                        if (printFogMaterial.HasProperty(property))
                            printFogMaterial.SetFloat(property, originalFogMaterial.GetFloat(property) * Mathf.Clamp01(fogMultiplier));
                    fogMaterialField.SetValue(fog, printFogMaterial);
                }
                fog?.SetActive(before);
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (fog != null && originalFogMaterial != null)
                fogMaterialField?.SetValue(fog, originalFogMaterial);
            fog?.SetActive(originalFogActive);
            if (printFogMaterial != null) DestroyImmediate(printFogMaterial);
            if (cameraData != null)
            {
                cameraData.volumeLayerMask = originalMask;
                cameraData.renderPostProcessing = originalPostProcessing;
                if (addedCameraData) DestroyImmediate(cameraData);
            }
            if (volumeObject != null) DestroyImmediate(volumeObject);
            if (exposureObject != null) DestroyImmediate(exposureObject);
            DestroyProfile(exposureProfile);
            DestroyProfile(runtimeProfile);
            DestroyProfile(profile);
        }

        private static void DestroyProfile(VolumeProfile value)
        {
            if (value == null) return;
            foreach (var component in value.components) if (component != null) DestroyImmediate(component);
            DestroyImmediate(value);
        }
    }

    // ── CARD 05 ───────────────────────────────────────────────────────────
    private void DrawCard05Section()
    {
        EditorGUILayout.LabelField("Card 05 — CONNECTION (Stage3 엔딩 HandReach)", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Stage3Ending에 연결된 기존 루멘·에코를 사용합니다. 추가 소환이나 포즈 변경은 하지 않습니다.\n" +
            "중앙 공명 효과는 유지하고 캐릭터의 몸체 Renderer만 전환합니다.",
            MessageType.None);

        EditorGUI.BeginChangeCheck();
        card05EmissionPercent = EditorGUILayout.Slider("캐릭터 Emission (%)", card05EmissionPercent, 0f, 100f);
        if (EditorGUI.EndChangeCheck()) card05Appearance?.SetEmission(card05EmissionPercent * 0.01f);
        EditorGUILayout.LabelField("발광 색·텍스처와 Bloom 유지 · 중앙 공명 효과는 같은 상태로 고정", EditorStyles.miniLabel);

        // Card05 카메라 위치 초기화
        if (GUILayout.Button("Card05 기존 캐릭터 기준 전신 구도 적용", EditorStyles.miniButton))
            FrameCard05Camera();

        EditorGUILayout.Space(4f);

        // 씬 캐릭터를 빌려 쓰고, 종료 시 Renderer 가시성만 복원한다.
        bool lumenAlive = previewLumenGo != null;
        bool echoAlive  = previewEchoGo  != null;

        using (new EditorGUILayout.HorizontalScope())
        {
            if (!(lumenAlive || echoAlive))
            {
                if (GUILayout.Button("기존 엔딩 캐릭터 연결 (추가 소환 없음)", GUILayout.Height(26f)))
                    SpawnPreviewCharacters();
            }
            else
            {
                if (GUILayout.Button("Card05 미리보기 종료 / 원래 가시성 복원", GUILayout.Height(26f)))
                    CleanupPreviewCharacters();
            }
        }

        if (lumenAlive || echoAlive)
        {
            EditorGUILayout.LabelField("표시 상태 전환:", EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("루멘+에코", EditorStyles.miniButton))
                {
                    SetCard05Visibility(true, true);
                }
                if (GUILayout.Button("루멘만", EditorStyles.miniButton))
                {
                    SetCard05Visibility(true, false);
                }
                if (GUILayout.Button("에코만", EditorStyles.miniButton))
                {
                    SetCard05Visibility(false, true);
                }
            }
            EditorGUILayout.LabelField("기존 포즈·손 접촉점·중앙 파티클의 현재 상태를 그대로 유지합니다.", EditorStyles.miniLabel);
        }

        EditorGUILayout.Space(2f);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Connection_Both 저장\n(루멘+에코)", GUILayout.Height(44f)))
                CaptureCard05("Connection_Both.png", hideLumen: false, hideEcho: false);
            if (GUILayout.Button("Connection_Lumen 저장\n(에코 OFF)", GUILayout.Height(44f)))
                CaptureCard05("Connection_Lumen.png", hideLumen: false, hideEcho: true);
            if (GUILayout.Button("Connection_Echo 저장\n(루멘 OFF)", GUILayout.Height(44f)))
                CaptureCard05("Connection_Echo.png", hideLumen: true, hideEcho: false);
        }

        if (GUILayout.Button("세 샷 연속 저장", GUILayout.Height(28f)))
        {
            CaptureCard05("Connection_Both.png",  hideLumen: false, hideEcho: false);
            CaptureCard05("Connection_Lumen.png", hideLumen: false, hideEcho: true);
            CaptureCard05("Connection_Echo.png",  hideLumen: true,  hideEcho: false);
        }
    }

    private void SpawnPreviewCharacters()
    {
        CleanupPreviewCharacters();
        if (!TryGetCard05Actors(out var cutscene, out var lumen, out var echo)) return;
        previewLumenGo = lumen.root;
        previewEchoGo = echo.root;
        card05LumenRenderers = GetCard05BodyRenderers(previewLumenGo, cutscene);
        card05EchoRenderers = GetCard05BodyRenderers(previewEchoGo, cutscene);
        card05LumenStates = SaveRendererStates(card05LumenRenderers);
        card05EchoStates = SaveRendererStates(card05EchoRenderers);
        try
        {
            card05Appearance = new Card05Appearance(captureCamera, cutscene, lumen, echo);
            card05Appearance.SetEmission(card05EmissionPercent * 0.01f);
        }
        catch (Exception e)
        {
            CleanupPreviewCharacters();
            SetStatus($"Card05 촬영 전용 효과 오류: {e.Message}", MessageType.Error);
            Debug.LogException(e);
            return;
        }
        SetStatus("기존 엔딩 캐릭터 연결 완료. 위치·회전·포즈를 유지합니다.", MessageType.Info);
    }

    private void CleanupPreviewCharacters()
    {
        card05Appearance?.Dispose();
        card05Appearance = null;
        RestoreRendererStates(card05LumenRenderers, card05LumenStates);
        RestoreRendererStates(card05EchoRenderers, card05EchoStates);
        // Borrowed scene actors are NEVER destroyed or deactivated.
        previewLumenGo = null;
        previewEchoGo = null;
        card05LumenRenderers = card05EchoRenderers = null;
        card05LumenStates = card05EchoStates = null;
    }

    private void CaptureCard05(string filename, bool hideLumen, bool hideEcho)
    {
        if (!CheckCamera()) return;

        bool usePreview = previewLumenGo != null && previewEchoGo != null;
        if (!usePreview) SpawnPreviewCharacters();
        if (previewLumenGo == null || previewEchoGo == null) return;
        var saved          = hideGameUI ? HideAllCanvases() : null;
        var lumenStates = SaveRendererStates(card05LumenRenderers);
        var echoStates = SaveRendererStates(card05EchoRenderers);

        try
        {
            SetCard05Visibility(!hideLumen, !hideEcho);
            // Freeze the same existing pose/background/effects for all three variants.
            // The shared filename helper also protects existing Connection images.
            CaptureFromCamera(UnusedCard04Filename(filename));
        }
        finally
        {
            RestoreRendererStates(card05LumenRenderers, lumenStates);
            RestoreRendererStates(card05EchoRenderers, echoStates);
            if (!usePreview) CleanupPreviewCharacters();
            if (saved != null) RestoreCanvases(saved);
        }
    }

    // Editor-only ownership boundary: restore borrowed renderers; destroy only our copies.
    private sealed class Card05Appearance : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const float FrozenTime = 0.25f;
        private readonly List<(Renderer renderer, Material[] originals)> bindings = new List<(Renderer, Material[])>();
        private readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        private readonly List<(Material material, Color emission)> emissions = new List<(Material, Color)>();
        private GameObject particleObject;
        private Material particleMaterial;
        private Renderer originalParticleRenderer;
        private bool originalParticleEnabled;
        private EndingTeamResonanceBurst burst;
        private Mesh createdBurstMesh;
        private bool disposed;

        public Card05Appearance(Camera camera, Stage3EndingCutscene cutscene,
            Stage3EndingCutscene.EndingActor lumen, Stage3EndingCutscene.EndingActor echo)
        {
            try
            {
                foreach (var actor in new[] { lumen, echo })
                    foreach (var renderer in GetCard05BodyRenderers(actor.root, cutscene))
                    {
                        var original = renderer.sharedMaterials;
                        var replaced = (Material[])original.Clone();
                        bool changed = false;
                        for (int i = 0; i < original.Length; ++i)
                        {
                            var material = original[i];
                            if (material == null || !material.HasProperty("_EmissionColor") ||
                                !material.IsKeywordEnabled("_EMISSION")) continue;
                            Color color = material.GetColor("_EmissionColor");
                            if (Mathf.Max(color.r, Mathf.Max(color.g, color.b)) <= 0f) continue;
                            if (!copies.TryGetValue(material, out var copy))
                            {
                                copy = new Material(material) { name = material.name + " (Card05 Temporary)", hideFlags = HideFlags.HideAndDontSave };
                                copies.Add(material, copy);
                                emissions.Add((copy, color));
                            }
                            replaced[i] = copy;
                            changed = true;
                        }
                        if (changed)
                        {
                            bindings.Add((renderer, original));
                            renderer.sharedMaterials = replaced;
                        }
                    }

                PrepareFrozenContact(camera, cutscene, lumen, echo);
            }
            catch { Dispose(); throw; }
        }

        public void SetEmission(float multiplier)
        {
            multiplier = Mathf.Clamp01(multiplier);
            foreach (var entry in emissions)
            {
                Color c = entry.emission;
                entry.material.SetColor("_EmissionColor", new Color(c.r * multiplier, c.g * multiplier, c.b * multiplier, c.a));
            }
            EditorApplication.QueuePlayerLoopUpdate();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        private static T Read<T>(Component source, string field)
        {
            var info = source.GetType().GetField(field, PrivateInstance);
            if (info == null) throw new InvalidOperationException($"엔딩 효과 설정을 찾지 못했습니다: {field}");
            return (T)info.GetValue(source);
        }

        private void PrepareFrozenContact(Camera camera, Stage3EndingCutscene cutscene,
            Stage3EndingCutscene.EndingActor lumen, Stage3EndingCutscene.EndingActor echo)
        {
            var source = Read<ParticleSystem>(cutscene, "glowParticles");
            var visual = Read<EndingResonanceVisual>(cutscene, "resonanceVisual");
            if (source == null || visual == null || lumen.meetPose == null || echo.meetPose == null)
                throw new InvalidOperationException("기존 HandGlow / EndingResonanceVisual / MeetPose 연결을 확인하세요.");
            Vector3 midpoint = (lumen.meetPose.position + echo.meetPose.position) * 0.5f;
            Color gold = Read<Color>(visual, "purple");
            Color warm = Read<Color>(visual, "cyan");

            // Clone only the particle components: no copied Light or scene/game behaviours.
            particleObject = new GameObject("Card05 HandGlow (Temporary)") { hideFlags = HideFlags.HideAndDontSave };
            particleObject.layer = source.gameObject.layer;
            particleObject.transform.SetPositionAndRotation(midpoint, source.transform.rotation);
            particleObject.transform.localScale = source.transform.lossyScale;
            var particles = particleObject.AddComponent<ParticleSystem>();
            EditorUtility.CopySerialized(source, particles);
            var renderer = particles.GetComponent<ParticleSystemRenderer>();
            var sourceRenderer = source.GetComponent<ParticleSystemRenderer>();
            EditorUtility.CopySerialized(sourceRenderer, renderer);
            particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = particles.main;
            main.playOnAwake = false;
            // Use the actual ending's warm color pair; preserve the existing particle shape.
            main.startColor = new ParticleSystem.MinMaxGradient(gold, warm);
            particles.useAutoRandomSeed = false;
            particles.randomSeed = source.randomSeed;
            if (sourceRenderer.sharedMaterial != null)
            {
                particleMaterial = new Material(sourceRenderer.sharedMaterial) { name = "Card05 Contact Particle (Temporary)", hideFlags = HideFlags.HideAndDontSave };
                renderer.sharedMaterial = particleMaterial;
            }
            renderer.enabled = true;
            particles.Simulate(FrozenTime, false, true, true);
            particles.Pause(false);
            originalParticleRenderer = sourceRenderer;
            originalParticleEnabled = sourceRenderer.enabled;
            sourceRenderer.enabled = false;

            // Reuse the game's gold core/halo/rings rather than authoring a new effect.
            // The single frozen instance is independent of both character renderer sets.
            Material burstMaterial = Read<Material>(visual, "burstMaterial");
            if (Read<bool>(visual, "playTeamBurst") && burstMaterial != null)
            {
                var meshField = typeof(EndingTeamResonanceBurst).GetField("quadMesh", BindingFlags.Static | BindingFlags.NonPublic);
                var previousMesh = meshField?.GetValue(null) as Mesh;
                var randomState = UnityEngine.Random.state;
                try
                {
                    UnityEngine.Random.InitState(unchecked((int)source.randomSeed));
                    burst = EndingTeamResonanceBurst.Spawn(midpoint, burstMaterial, gold, warm,
                        Read<float>(visual, "burstScale"), Read<float>(visual, "burstDuration"), Read<float>(visual, "burstIntensity"));
                }
                finally { UnityEngine.Random.state = randomState; }
                if (burst != null)
                {
                    burst.gameObject.name = "Card05 Ending Resonance (Temporary)";
                    burst.gameObject.hideFlags = HideFlags.HideAndDontSave;
                    burst.enabled = false;
                    typeof(EndingTeamResonanceBurst).GetField("cameraTransform", PrivateInstance)?.SetValue(burst, camera.transform);
                    typeof(EndingTeamResonanceBurst).GetMethod("Tick", PrivateInstance)?.Invoke(burst, new object[] { FrozenTime });
                    if (previousMesh == null) createdBurstMesh = meshField?.GetValue(null) as Mesh;
                }
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var binding in bindings)
                if (binding.renderer != null) binding.renderer.sharedMaterials = binding.originals;
            foreach (var entry in copies) if (entry.Value != null) DestroyImmediate(entry.Value);
            if (originalParticleRenderer != null) originalParticleRenderer.enabled = originalParticleEnabled;
            if (particleObject != null) DestroyImmediate(particleObject);
            if (particleMaterial != null) DestroyImmediate(particleMaterial);
            if (burst != null)
            {
                // The runtime class uses delayed Destroy; explicitly release its private
                // material here so its OnDestroy is also safe when used in Edit mode.
                var field = typeof(EndingTeamResonanceBurst).GetField("lineMaterial", PrivateInstance);
                var material = field?.GetValue(burst) as Material;
                field?.SetValue(burst, null);
                if (material != null) DestroyImmediate(material);
                DestroyImmediate(burst.gameObject);
            }
            if (createdBurstMesh != null && Resources.FindObjectsOfTypeAll<EndingTeamResonanceBurst>().Length == 0)
            {
                var field = typeof(EndingTeamResonanceBurst).GetField("quadMesh", BindingFlags.Static | BindingFlags.NonPublic);
                if (field?.GetValue(null) as Mesh == createdBurstMesh)
                {
                    field.SetValue(null, null);
                    DestroyImmediate(createdBurstMesh);
                }
            }
        }
    }

    // ── 핵심 렌더 → PNG ───────────────────────────────────────────────────

    /// <summary>
    /// 씬에 배치된 captureCamera로 한 프레임 렌더해 PNG로 저장.
    /// MSAA RT로 렌더 후 Graphics.Blit으로 non-MSAA RT에 resolve → ReadPixels.
    /// </summary>
    private void CaptureFromCamera(string filename)
    {
        Directory.CreateDirectory(OutputFolder);
        string path = $"{OutputFolder}/{filename}";

        var msaaRT    = new RenderTexture(CaptureW, CaptureH, 24, RenderTextureFormat.ARGB32) { antiAliasing = MsaaSamples };
        var resolveRT = new RenderTexture(CaptureW, CaptureH, 0,  RenderTextureFormat.ARGB32) { antiAliasing = 1 };
        msaaRT.Create();
        resolveRT.Create();

        var prevTarget = captureCamera.targetTexture;
        RenderTexture prevActive = RenderTexture.active;

        try
        {
            // near/far를 현재 UI 값으로 임시 적용
            float prevNear = captureCamera.nearClipPlane;
            float prevFar  = captureCamera.farClipPlane;
            captureCamera.nearClipPlane = nearClip;
            captureCamera.farClipPlane  = farClip;
            captureCamera.aspect        = (float)CaptureW / CaptureH;

            // 씬에 등록된 실제 카메라 → targetTexture 설정 후 단발 렌더
            captureCamera.targetTexture = msaaRT;
            captureCamera.Render();
            GL.Flush();

            captureCamera.targetTexture = prevTarget;
            captureCamera.nearClipPlane = prevNear;
            captureCamera.farClipPlane  = prevFar;

            // MSAA resolve → ReadPixels
            Graphics.Blit(msaaRT, resolveRT);

            RenderTexture.active = resolveRT;
            var img = new Texture2D(CaptureW, CaptureH, TextureFormat.RGB24, false);
            img.ReadPixels(new Rect(0, 0, CaptureW, CaptureH), 0, 0);
            img.Apply();

            // 중앙 픽셀이 검정이면 경고 (렌더 실패 감지)
            Color center = img.GetPixel(CaptureW / 2, CaptureH / 2);
            bool  isBlack = center.r < 0.01f && center.g < 0.01f && center.b < 0.01f;
            if (isBlack)
                Debug.LogWarning(
                    $"[BusinessCardCapture] 중앙 픽셀 검정 감지.\n" +
                    $"카메라 위치: {captureCamera.transform.position:F2}, " +
                    $"씬이 열려 있는지, 오브젝트가 카메라 범위 안에 있는지 확인하세요.");

            File.WriteAllBytes(path, img.EncodeToPNG());
            DestroyImmediate(img);

            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter ti)
            {
                ti.textureType    = TextureImporterType.Default;
                ti.mipmapEnabled  = false;
                ti.maxTextureSize = 4096;
                ti.SaveAndReimport();
            }

            SetStatus(
                isBlack ? $"저장됨 (검정 경고 — Console 확인): {path}"
                        : $"저장 완료: {path}",
                isBlack ? MessageType.Warning : MessageType.Info);
            Debug.Log($"[BusinessCardCapture] → {path}");
        }
        catch (Exception e)
        {
            SetStatus($"촬영 오류: {e.Message}", MessageType.Error);
            Debug.LogException(e);
            captureCamera.targetTexture = prevTarget; // 예외 시 반드시 복원
        }
        finally
        {
            RenderTexture.active = prevActive;
            msaaRT.Release();    DestroyImmediate(msaaRT);
            resolveRT.Release(); DestroyImmediate(resolveRT);
        }
    }

    // ── 카메라 유효성 ─────────────────────────────────────────────────────
    private bool CheckCamera()
    {
        if (captureCamera != null) return true;
        SetStatus("카메라가 없습니다. '씬에 카메라 생성'을 눌러주세요.", MessageType.Error);
        return false;
    }

    // ── 공통 유틸 ─────────────────────────────────────────────────────────
    private void DrawSharedSection()
    {
        EditorGUILayout.LabelField("공통", EditorStyles.boldLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("출력 폴더 열기"))
            {
                Directory.CreateDirectory(OutputFolder);
                EditorUtility.RevealInFinder(OutputFolder);
            }
            if (GUILayout.Button("Outline 모두 끄기"))
                DisableOutlines();
        }
        EditorGUILayout.LabelField(
            "Card04: Stage2 씬을 열고 거대 나무 영역으로 카메라를 이동하세요.\n" +
            "Card05: Stage3의 기존 엔딩 캐릭터를 연결하고 카메라 구도만 조정하세요.",
            EditorStyles.wordWrappedMiniLabel);
    }

    // ── UI 숨기기 ─────────────────────────────────────────────────────────
    private static List<(Canvas canvas, bool wasEnabled)> HideAllCanvases()
    {
        var list = new List<(Canvas, bool)>();
        foreach (Canvas c in FindObjectsByType<Canvas>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            list.Add((c, c.enabled));
            c.enabled = false;
        }
        return list;
    }

    private static void RestoreCanvases(List<(Canvas canvas, bool wasEnabled)> saved)
    {
        foreach (var (c, was) in saved)
            if (c != null) c.enabled = was;
    }

    // ── 렌더러 상태 저장/복원 ────────────────────────────────────────────
    private static bool[] SaveRendererStates(Renderer[] renderers)
    {
        if (renderers == null) return null;
        var s = new bool[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
            s[i] = renderers[i] != null && renderers[i].enabled;
        return s;
    }

    private static void RestoreRendererStates(Renderer[] renderers, bool[] states)
    {
        if (renderers == null || states == null) return;
        for (int i = 0; i < renderers.Length && i < states.Length; i++)
            if (renderers[i] != null) renderers[i].enabled = states[i];
    }

    // ── 기존 엔딩 캐릭터: 읽기 전용 포즈, 임시 가시성만 변경 ─────────────
    private bool TryGetCard05Actors(out Stage3EndingCutscene cutscene,
        out Stage3EndingCutscene.EndingActor lumen, out Stage3EndingCutscene.EndingActor echo)
    {
        cutscene = null;
        lumen = echo = null;
        if (!CheckCamera()) return false;
        foreach (var candidate in FindObjectsByType<Stage3EndingCutscene>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (candidate.gameObject.scene == captureCamera.gameObject.scene) { cutscene = candidate; break; }
        var actors = cutscene == null ? null : typeof(Stage3EndingCutscene)
            .GetField("actors", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(cutscene)
            as Stage3EndingCutscene.EndingActor[];
        if (actors != null)
            foreach (var actor in actors)
            {
                if (actor?.root == null) continue;
                if (actor.root.name.IndexOf("mental", StringComparison.OrdinalIgnoreCase) >= 0) lumen = actor;
                if (actor.root.name.IndexOf("ear", StringComparison.OrdinalIgnoreCase) >= 0) echo = actor;
            }
        if (lumen != null && echo != null && lumen.root != echo.root) return true;
        SetStatus("카메라와 같은 씬의 Stage3Ending에 연결된 Ending_mental/Ending_ear를 확인하세요. 새 캐릭터는 생성하지 않습니다.", MessageType.Warning);
        return false;
    }

    private static Renderer[] GetCard05BodyRenderers(GameObject actor, Stage3EndingCutscene cutscene)
    {
        var protectedRoots = new List<Transform>();
        foreach (string field in new[] { "glowParticles", "resonanceVisual" })
            if (typeof(Stage3EndingCutscene).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(cutscene) is Component fx)
                protectedRoots.Add(fx.transform);
        var result = new List<Renderer>();
        foreach (var renderer in actor.GetComponentsInChildren<Renderer>(true))
        {
            if (!(renderer is SkinnedMeshRenderer) && !(renderer is MeshRenderer)) continue;
            if (renderer.GetComponentInParent<ParticleSystem>() != null) continue;
            bool effect = protectedRoots.Exists(root => renderer.transform.IsChildOf(root));
            if (!effect) result.Add(renderer);
        }
        return result.ToArray();
    }

    private void SetCard05Visibility(bool lumen, bool echo)
    {
        void Apply(Renderer[] renderers, bool[] original, bool visible)
        {
            if (renderers == null || original == null) return;
            for (int i = 0; i < renderers.Length; ++i)
                if (renderers[i] != null) renderers[i].enabled = visible && original[i];
        }
        Apply(card05LumenRenderers, card05LumenStates, lumen);
        Apply(card05EchoRenderers, card05EchoStates, echo);
        EditorApplication.QueuePlayerLoopUpdate();
        UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
    }

    private void FrameCard05Camera()
    {
        if (!TryGetCard05Actors(out var cutscene, out var lumen, out var echo)) return;
        var bodyRenderers = new List<Renderer>(GetCard05BodyRenderers(lumen.root, cutscene));
        bodyRenderers.AddRange(GetCard05BodyRenderers(echo.root, cutscene));
        if (bodyRenderers.Count == 0) return;
        Bounds bounds = bodyRenderers[0].bounds;
        foreach (var renderer in bodyRenderers) bounds.Encapsulate(renderer.bounds);
        Vector3 center = lumen.meetPose != null && echo.meetPose != null
            ? (lumen.meetPose.position + echo.meetPose.position) * 0.5f : bounds.center;
        Vector3 forward = Vector3.Cross(lumen.root.transform.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.5f) forward = Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        if (Vector3.Dot(echo.root.transform.position - lumen.root.transform.position, right) < 0f)
        {
            forward = -forward;
            right = -right;
        }
        float tanV = Mathf.Tan(Card05DefaultFov * 0.5f * Mathf.Deg2Rad);
        float tanH = tanV * CaptureW / CaptureH;
        float distance = 0.5f;
        for (int i = 0; i < 8; ++i)
        {
            Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
            Vector3 delta = corner - center;
            float fit = Mathf.Max(Mathf.Abs(delta.y) / (tanV * 0.88f),
                Mathf.Abs(Vector3.Dot(delta, right)) / (tanH * 0.88f));
            distance = Mathf.Max(distance, fit - Vector3.Dot(delta, forward));
        }
        Undo.RecordObjects(new UnityEngine.Object[] { captureCamera, captureCamera.transform }, "BCC Card05 Frame Existing Actors");
        captureCamera.transform.SetPositionAndRotation(center - forward * distance, Quaternion.LookRotation(forward, Vector3.up));
        captureCamera.fieldOfView = Card05DefaultFov;
        EditorApplication.QueuePlayerLoopUpdate();
        UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        SetStatus("기존 포즈 유지: 루멘 왼쪽 / 에코 오른쪽, 손 중앙, 전신 구도 적용.", MessageType.Info);
    }

    // ── FlatKit 헬퍼 ─────────────────────────────────────────────────────
    private static FlatKitFog FindFog()
    {
        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (pipeline == null) return null;
        foreach (var rd in pipeline.rendererDataList)
        {
            if (rd == null) continue;
            foreach (var feature in rd.rendererFeatures)
                if (feature is FlatKitFog fog) return fog;
        }
        return null;
    }

    // ── 유틸 ─────────────────────────────────────────────────────────────
    private static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform child in root)
        {
            var found = FindDeep(child, name);
            if (found != null) return found;
        }
        return null;
    }

    private static void SetRenderersEnabled(GameObject go, bool enabled)
    {
        if (go == null) return;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            r.enabled = enabled;
    }

    private static void DisableOutlines()
    {
        foreach (var o in FindObjectsByType<Outline>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
            o.enabled = false;
    }

    private void SetStatus(string msg, MessageType type)
    {
        lastStatus     = msg;
        lastStatusType = type;
        Repaint();
    }
}
