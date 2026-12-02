using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Stage3 엔딩 전용 순수 시각 버스트.
/// 팀원이 작성한 ResonanceActivationBurst(git 커밋 8bda15ea, ResonanceActivationEffect.cs)의 연출 구성을 재사용·축약했다.
/// 원본과 타입 이름이 겹치지 않도록 별도 클래스로 두며, 네트워크/Fusion/NetworkPlayer/입력/성공 이벤트에 의존하지 않는다.
///
/// 구성: 중심 섬광 + 십자 글린트 + 후광 + 광선 + 기울어진 빛의 링 2개 + 작은 접촉 파티클.
/// 한 번 재생되고 스스로 파괴되며, 외부에서 Destroy해도 안전하다.
/// 원본 대비 변경: 로그/에디터 SceneView 카메라/플레이 테스트 제거, 작은 별 제거, 접촉 파티클 축소.
/// </summary>
public sealed class EndingTeamResonanceBurst : MonoBehaviour
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static Mesh quadMesh;

    private const int RingSegments = 72;
    private const int RayCount = 8;

    private sealed class Billboard
    {
        public Transform transform;
        public MeshRenderer renderer;
        public Vector3 baseScale;
    }

    private struct Ring
    {
        public LineRenderer line;
        public Transform pivot;
        public float spin;
        public float radiusScale;
    }

    private Color coreColor;
    private Color ringColor;
    private float s;
    private float duration;
    private float elapsed;
    private float opacity = 1f;

    private Transform cameraTransform;
    private MaterialPropertyBlock block;
    private Material lineMaterial;

    private Billboard core;
    private Billboard halo;
    private Billboard glintH;
    private Billboard glintV;
    private readonly List<Ring> rings = new List<Ring>();
    private readonly List<LineRenderer> rays = new List<LineRenderer>();
    private readonly List<Vector3> rayDirections = new List<Vector3>();

    private readonly Gradient lineGradient = new Gradient();
    private readonly GradientColorKey[] lineColorKeys = new GradientColorKey[2];
    private readonly GradientAlphaKey[] lineAlphaKeys = new GradientAlphaKey[5];

    /// <summary>
    /// 지정 위치에 버스트를 만든다. material이 null이면 만들지 않고 null을 돌려준다.
    /// material은 Additive 계열 파티클 머티리얼(_BaseColor 사용)을 기대한다.
    /// </summary>
    public static EndingTeamResonanceBurst Spawn(Vector3 position, Material material, Color core, Color ring, float scale, float duration, float intensity = 0.3f)
    {
        if (material == null) return null;

        var go = new GameObject("EndingTeamResonanceBurst");
        go.transform.position = position;
        var burst = go.AddComponent<EndingTeamResonanceBurst>();
        burst.opacity = Mathf.Clamp01(intensity);
        burst.Init(material, core, ring, Mathf.Max(0.1f, scale), Mathf.Max(0.5f, duration));
        return burst;
    }

    private void Init(Material material, Color core, Color ring, float scale, float totalDuration)
    {
        coreColor = core;
        ringColor = ring;
        s = scale;
        duration = totalDuration;
        block = new MaterialPropertyBlock();

        lineMaterial = new Material(material) { name = material.name + " (EndingLine)" };
        if (lineMaterial.HasProperty("_BaseMap"))
        {
            // 원형 텍스처의 가로 중앙만 읽어 선 폭 방향으로만 부드럽게 퍼지게 한다.
            lineMaterial.SetTextureScale("_BaseMap", new Vector2(0f, 1f));
            lineMaterial.SetTextureOffset("_BaseMap", new Vector2(0.5f, 0f));
        }
        if (lineMaterial.HasProperty("_Cull"))
            lineMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);

        Camera main = ViewCamera();
        cameraTransform = main != null ? main.transform : null;

        BuildBillboards(material);
        AddRing(10f, 20f, 70f, 1f, -0.02f);
        AddRing(-7f, -35f, -95f, 0.68f, 0.07f);
        BuildRays();
        // Contact particles are supplied by EndingResonanceVisual; avoid a second burst.

        Tick(0f);
    }

    private void OnDestroy()
    {
        if (lineMaterial != null)
            Destroy(lineMaterial);
    }

    private static Camera ViewCamera()
    {
        Camera best = null;
        foreach (Camera camera in Camera.allCameras)
            if (best == null || camera.depth > best.depth) best = camera;
        return best != null ? best : Camera.main;
    }

    private void LateUpdate()
    {
        elapsed += Time.deltaTime;
        Tick(elapsed);

        if (elapsed >= duration)
            Destroy(gameObject);
    }

    // ── 구성 ────────────────────────────────────────────────────

    private void BuildBillboards(Material material)
    {
        halo = CreateBillboard("Halo", material, Vector3.one * 0.55f * s);
        core = CreateBillboard("Core", material, Vector3.one * 0.12f * s);
        glintH = CreateBillboard("GlintH", material, new Vector3(0.42f, 0.022f, 1f) * s);
        glintV = CreateBillboard("GlintV", material, new Vector3(0.022f, 0.26f, 1f) * s);
    }

    private Billboard CreateBillboard(string name, Material material, Vector3 scale)
    {
        if (quadMesh == null)
            quadMesh = BuildQuadMesh();

        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = quadMesh;

        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

        return new Billboard { transform = go.transform, renderer = mr, baseScale = scale };
    }

    private static Mesh BuildQuadMesh()
    {
        var mesh = new Mesh { name = "EndingResonanceQuad" };
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
            new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f),
        };
        mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
        mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
        mesh.RecalculateBounds();
        return mesh;
    }

    private void AddRing(float tilt, float yaw, float spin, float radiusScale, float height)
    {
        var pivot = new GameObject("RingPivot").transform;
        pivot.SetParent(transform, false);
        pivot.localPosition = Vector3.up * (height * s);
        pivot.localRotation = Quaternion.Euler(tilt, yaw, 0f);

        var go = new GameObject("Ring");
        go.transform.SetParent(pivot, false);

        var lr = go.AddComponent<LineRenderer>();
        ConfigureLine(lr, RingSegments, true);

        rings.Add(new Ring { line = lr, pivot = go.transform, spin = spin, radiusScale = radiusScale });
    }

    private void BuildRays()
    {
        for (int i = 0; i < RayCount; i++)
        {
            var go = new GameObject("Ray");
            go.transform.SetParent(transform, false);

            var lr = go.AddComponent<LineRenderer>();
            ConfigureLine(lr, 2, false);
            rays.Add(lr);

            float angle = Mathf.Lerp(-80f, 80f, i / (float)(RayCount - 1)) + Random.Range(-6f, 6f);
            Vector3 dir = Quaternion.AngleAxis(angle, Vector3.forward) * Vector3.up;
            dir = Quaternion.AngleAxis(Random.Range(0f, 360f), Vector3.up) * dir;
            rayDirections.Add(dir.normalized * Random.Range(0.8f, 1.15f));
        }
    }

    private void ConfigureLine(LineRenderer lr, int count, bool loop)
    {
        lr.sharedMaterial = lineMaterial;
        lr.useWorldSpace = false;
        lr.loop = loop;
        lr.positionCount = count;
        lr.alignment = LineAlignment.View;
        lr.textureMode = LineTextureMode.Stretch;
        lr.numCapVertices = 0;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
    }

    // 손이 맞닿은 지점 주변에 짧게 흩날리는 작은 접촉 파티클.
    private void BuildContactParticles(Material material)
    {
        var go = new GameObject("ContactParticles");
        go.transform.SetParent(transform, false);
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 1f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f * s, 0.07f * s);
        main.startSize = new ParticleSystem.MinMaxCurve(0.006f * s, 0.016f * s);
        main.startColor = new ParticleSystem.MinMaxGradient(coreColor, ringColor);
        main.gravityModifier = -0.015f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 32;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[]
        {
            new ParticleSystem.Burst(0f, 14),
            new ParticleSystem.Burst(0.25f, 6),
        });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.1f * s;
        shape.radiusThickness = 0.35f;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(0.15f, 1f), new Keyframe(0.5f, 0.6f), new Keyframe(1f, 0f)));

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1f), new GradientAlphaKey(0.7f, 0.6f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = g;

        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.sharedMaterial = material;
        psr.renderMode = ParticleSystemRenderMode.Billboard;
        psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psr.receiveShadows = false;

        ps.Play();
    }

    // ── 재생 ────────────────────────────────────────────────────

    private void Tick(float t)
    {
        if (cameraTransform == null)
        {
            Camera main = ViewCamera();
            if (main != null) cameraTransform = main.transform;
        }

        float n = duration > 0f ? Mathf.Clamp01(t / duration) : 1f;
        float exit = 1f - Smooth(Mathf.InverseLerp(0.55f, 1f, n));

        float pop = Smooth(Mathf.InverseLerp(0f, 0.08f, t));
        float flashDecay = Mathf.Lerp(1f, 0.35f, Smooth(Mathf.InverseLerp(0.08f, 0.6f, t)));
        float coreAlpha = pop * flashDecay * exit;
        float coreScale = Mathf.Lerp(0.3f, 1f, pop) * (1f + 0.25f * Mathf.InverseLerp(0.08f, 0.5f, t)) * (0.85f + 0.15f * exit);
        SetBillboard(core, core.baseScale * coreScale, coreColor, coreAlpha);

        float haloIn = Smooth(Mathf.InverseLerp(0f, 0.25f, t));
        SetBillboard(halo, halo.baseScale * Mathf.Lerp(0.6f, 1.1f, haloIn), coreColor, 0.32f * haloIn * exit);

        float glintStretch = Smooth(Mathf.InverseLerp(0f, 0.12f, t)) * Mathf.Lerp(1f, 0.45f, Smooth(Mathf.InverseLerp(0.12f, 0.9f, t)));
        float glintAlpha = glintStretch * exit;
        SetBillboard(glintH, Vector3.Scale(glintH.baseScale, new Vector3(glintStretch, 1f, 1f)), coreColor, glintAlpha);
        SetBillboard(glintV, Vector3.Scale(glintV.baseScale, new Vector3(1f, glintStretch, 1f)), coreColor, glintAlpha);

        float ringIn = Smooth(Mathf.InverseLerp(0.02f, 0.35f, t));
        float radius = Mathf.Lerp(0.09f, 0.19f, ringIn) + 0.06f * n;
        float rise = 0.07f * Smooth(n);
        for (int i = 0; i < rings.Count; i++)
        {
            Ring r = rings[i];
            r.pivot.localPosition = Vector3.up * (rise * s);
            r.pivot.localRotation = Quaternion.Euler(0f, r.spin * t, 0f);
            UpdateRing(r.line, radius * r.radiusScale * s, ringIn * exit, i);
        }

        float rayGrow = Smooth(Mathf.InverseLerp(0f, 0.35f, t));
        float rayAlpha = Smooth(Mathf.InverseLerp(0f, 0.06f, t)) * (1f - Smooth(Mathf.InverseLerp(0.25f, 1.1f, t)));
        for (int i = 0; i < rays.Count; i++)
        {
            Vector3 dir = rayDirections[i];
            float len = Mathf.Lerp(0.06f, 0.32f, rayGrow) * s;
            LineRenderer lr = rays[i];
            lr.SetPosition(0, dir.normalized * (0.025f * s));
            lr.SetPosition(1, dir * len);
            lr.widthMultiplier = 0.004f * s;
            lr.colorGradient = LineGradient(coreColor, rayAlpha * 0.45f, 0f, 1f, 0.6f, 0.25f, 0f);
        }
    }

    private void UpdateRing(LineRenderer lr, float radius, float alpha, int index)
    {
        for (int k = 0; k < RingSegments; k++)
        {
            float a = k / (float)RingSegments * Mathf.PI * 2f;
            lr.SetPosition(k, new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
        }

        lr.widthMultiplier = (index == 0 ? 0.010f : 0.008f) * s;
        lr.colorGradient = index == 0
            ? LineGradient(ringColor, alpha, 0.45f, 1f, 0.4f, 0.85f, 0.45f)
            : LineGradient(ringColor, alpha, 0.5f, 0.6f, 1f, 0.4f, 0.5f);
    }

    private Gradient LineGradient(Color color, float alpha, float a0, float a1, float a2, float a3, float a4)
    {
        color.a = 1f;
        lineColorKeys[0] = new GradientColorKey(color, 0f);
        lineColorKeys[1] = new GradientColorKey(color, 1f);

        alpha = Mathf.Clamp01(alpha) * opacity;
        lineAlphaKeys[0] = new GradientAlphaKey(a0 * alpha, 0f);
        lineAlphaKeys[1] = new GradientAlphaKey(a1 * alpha, 0.25f);
        lineAlphaKeys[2] = new GradientAlphaKey(a2 * alpha, 0.5f);
        lineAlphaKeys[3] = new GradientAlphaKey(a3 * alpha, 0.75f);
        lineAlphaKeys[4] = new GradientAlphaKey(a4 * alpha, 1f);

        lineGradient.SetKeys(lineColorKeys, lineAlphaKeys);
        return lineGradient;
    }

    private void SetBillboard(Billboard b, Vector3 scale, Color color, float alpha)
    {
        b.transform.localPosition = Vector3.zero;
        b.transform.localScale = scale;

        if (cameraTransform != null)
        {
            Vector3 toCam = b.transform.position - cameraTransform.position;
            if (toCam.sqrMagnitude > 1e-6f)
                b.transform.rotation = Quaternion.LookRotation(toCam, cameraTransform.up);
        }

        color.a = Mathf.Clamp01(alpha) * opacity;
        block.SetColor(BaseColorId, color);
        b.renderer.SetPropertyBlock(block);
        b.renderer.enabled = color.a > 0.001f;
    }

    private static float Smooth(float x) => x * x * (3f - 2f * x);
}
