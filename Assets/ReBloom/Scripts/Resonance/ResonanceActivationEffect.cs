using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 공명 발동(협동 활성화 성공) 순간, 두 플레이어의 손이 맞닿은 지점에 띄우는 빛 연출.
///
/// 구성: 중심 섬광 + 십자 글린트 + 은은한 후광 + 바깥으로 뻗는 광선 + 기울어진 빛의 링 2개 + 반짝이.
/// 터진 뒤 링이 천천히 넓어지며 떠오르고, 전부 서서히 사라진 다음 스스로 파괴된다.
///
/// 네트워크 동기화는 하지 않는다. 성공 상태(<see cref="NetworkPlayer.HasCooperativeActivationSucceeded"/>)가
/// 각 기기에 복제되고 <see cref="CooperativeActivationController.ActivationSucceeded"/> 가 기기마다
/// 로컬로 한 번씩 발생하므로, 각자 자기 화면에서 같은 위치(두 손의 중간)에 재생하면 된다.
///
/// 플레이어 프리팹(Player_mental / Player_ear)에 붙이고 <see cref="glowMaterial"/> 에
/// 가산(Additive) 파티클 머티리얼을 연결한다. 로컬 플레이어 인스턴스만 반응한다.
/// </summary>
[RequireComponent(typeof(NetworkPlayer))]
public sealed class ResonanceActivationEffect : MonoBehaviour
{
    [Header("Material")]
    [Tooltip("URP Particles/Unlit, Additive, 부드러운 원형 텍스처(Default-Particle). 정점 색을 곱하는 머티리얼.")]
    [SerializeField] private Material glowMaterial;

    [Header("Placement")]
    [Tooltip("두 손 중간점에서 위로 띄우는 거리(m). 컨트롤러 기준점보다 손바닥 쪽에 오도록.")]
    [SerializeField] private float upOffset = 0.06f;

    [Header("Look")]
    [SerializeField] private Color coreColor = new Color(1f, 0.98f, 0.92f, 1f);
    [SerializeField] private Color ringColor = new Color(0.92f, 0.96f, 1f, 1f);
    [Tooltip("전체 크기 배율. 1이면 링 지름 약 40cm.")]
    [SerializeField, Min(0.1f)] private float scale = 1f;

    [Header("Timing")]
    [Tooltip("연출 전체 길이(초). 끝나면 오브젝트가 파괴된다.")]
    [SerializeField, Min(0.5f)] private float duration = 2.6f;

    [Header("Debug")]
    [Tooltip("재생할 때마다 위치를 로그로 남긴다. (테스트는 컴포넌트 컨텍스트 메뉴 'Play Test'로 가능)")]
    [SerializeField] private bool logPlay = true;

    private NetworkPlayer owner;

    private void Awake()
    {
        owner = GetComponent<NetworkPlayer>();
    }

    private void OnEnable()
    {
        CooperativeActivationController.ActivationSucceeded += HandleActivationSucceeded;
    }

    private void OnDisable()
    {
        CooperativeActivationController.ActivationSucceeded -= HandleActivationSucceeded;
    }

    private void HandleActivationSucceeded()
    {
        // 정적 이벤트라 원격 플레이어 인스턴스에도 들어온다. 로컬 인스턴스 하나만 재생한다.
        if (owner == null || !owner.IsLocalNetworkRig)
            return;

        // 손을 맞대서 성공한 경우에만 재생한다.
        // 스테이지가 "해제 상태로 시작"(StartReleased)해서 성공 플래그만 시드된 경우는 접촉 손이 없다.
        Hand localHand = owner.CooperativeContactHand;
        if (localHand == Hand.None)
            return;

        if (!TryGetContactPoint(localHand, out Vector3 point))
            return;

        Play(point);
    }

    [ContextMenu("Play Test (In Front Of Camera)")]
    public void PlayTest()
    {
        Debug.Log("[ResonanceActivationEffect] Play Test 요청", this);

        if (!Application.isPlaying)
        {
            Debug.LogWarning("[ResonanceActivationEffect] Play Mode에서만 테스트할 수 있습니다.", this);
            return;
        }

        // 스테이지 씬을 단독 Play하면 XR 리그(StartScene의 VRSystem)가 없어 Main Camera도 없다.
        // 그때는 Scene 뷰 카메라 앞에 띄운다 — Scene 뷰에서 보면 된다.
        Transform view = ResonanceActivationBurst.ResolveViewCamera();
        if (view == null)
        {
            Debug.LogWarning("[ResonanceActivationEffect] 카메라를 찾지 못해 이 오브젝트 위치에서 재생합니다.", this);
            Play(transform.position + Vector3.up * 1.2f);
            return;
        }

        Play(view.position + view.forward * 0.6f - Vector3.up * 0.1f);
    }

    /// <summary>지정 위치에 연출을 한 번 재생한다.</summary>
    public void Play(Vector3 worldPosition)
    {
        if (glowMaterial == null)
        {
            Debug.LogWarning("[ResonanceActivationEffect] glowMaterial이 비어 있어 연출을 건너뜁니다.", this);
            return;
        }

        var go = new GameObject("ResonanceActivationEffect");
        go.transform.position = worldPosition;
        go.AddComponent<ResonanceActivationBurst>().Init(glowMaterial, coreColor, ringColor, scale, duration);

        if (logPlay)
            Debug.Log($"[ResonanceActivationEffect] 공명 발동 연출 재생 at {worldPosition}", this);
    }

    /// <summary>
    /// 로컬 접촉 손과 원격 플레이어의 접촉 손 사이 중간점.
    /// 로컬 손은 네트워크 보간 지연이 없는 하드웨어 리그 값을 우선 쓴다.
    /// </summary>
    private bool TryGetContactPoint(Hand localHand, out Vector3 point)
    {
        point = Vector3.zero;

        Transform local = GetLocalHand(localHand);
        if (local == null)
            return false;

        Transform remote = null;
        foreach (NetworkPlayer player in NetworkPlayer.All)
        {
            if (player == null || player == owner || player.Object == null || !player.Object.IsValid)
                continue;

            remote = player.GetHand(player.CooperativeContactHand);

            // 접촉 손 정보가 아직 안 왔으면 로컬 손에 가장 가까운 손으로 대신한다.
            if (remote == null)
                remote = ClosestHand(player, local.position);

            break;
        }

        Vector3 mid = remote != null ? (local.position + remote.position) * 0.5f : local.position;
        point = mid + Vector3.up * upOffset;
        return true;
    }

    private Transform GetLocalHand(Hand hand)
    {
        HardwareRig rig = owner.HardwareRig;
        if (rig != null)
        {
            Transform t = hand == Hand.Left ? rig.leftHandTransform : rig.rightHandTransform;
            if (t != null) return t;
        }
        return owner.GetHand(hand);
    }

    private static Transform ClosestHand(NetworkPlayer player, Vector3 to)
    {
        Transform l = player.LeftHand;
        Transform r = player.RightHand;
        if (l == null) return r;
        if (r == null) return l;
        return (l.position - to).sqrMagnitude <= (r.position - to).sqrMagnitude ? l : r;
    }
}

/// <summary>
/// 한 번 재생되고 스스로 사라지는 실제 연출 오브젝트. <see cref="ResonanceActivationEffect"/> 가 만든다.
/// 메시·라인·파티클을 모두 코드로 구성하므로 별도 프리팹이 필요 없다.
/// </summary>
public sealed class ResonanceActivationBurst : MonoBehaviour
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static Mesh quadMesh;

    private const int RingSegments = 72;
    private const int RayCount = 8;

    private Color coreColor;
    private Color ringColor;
    private float s;          // 크기 배율
    private float duration;
    private float elapsed;

    private Transform cameraTransform;
    private MaterialPropertyBlock block;

    // 화면을 향하는 판(섬광·후광·글린트)
    private sealed class Billboard
    {
        public Transform transform;
        public MeshRenderer renderer;
        public Vector3 baseScale;
        public Vector3 offset;
        public float phase;
    }

    private Billboard core;
    private Billboard halo;
    private Billboard glintH;
    private Billboard glintV;
    private readonly List<Billboard[]> sparkleStars = new List<Billboard[]>();

    private struct Ring
    {
        public LineRenderer line;
        public Transform pivot;
        public float tilt;
        public float spin;
        public float radiusScale;
    }

    private readonly List<Ring> rings = new List<Ring>();
    private readonly List<LineRenderer> rays = new List<LineRenderer>();
    private readonly List<Vector3> rayDirections = new List<Vector3>();

    private ParticleSystem sparkles;

    // 라인(링·광선) 전용 머티리얼 복제본.
    // 원형 텍스처의 가로 중앙(u=0.5)만 읽게 해서, 선 길이 방향으로는 밝기가 일정하고
    // 폭 방향으로만 부드럽게 퍼지게 한다. 길이 방향 밝기는 colorGradient 로 직접 준다.
    private Material lineMaterial;
    private readonly Gradient lineGradient = new Gradient();
    private readonly GradientColorKey[] lineColorKeys = new GradientColorKey[2];
    private readonly GradientAlphaKey[] lineAlphaKeys = new GradientAlphaKey[5];

    public void Init(Material material, Color core, Color ring, float scale, float totalDuration)
    {
        coreColor = core;
        ringColor = ring;
        s = scale;
        duration = totalDuration;
        block = new MaterialPropertyBlock();

        lineMaterial = new Material(material) { name = material.name + " (Line)" };
        lineMaterial.SetTextureScale("_BaseMap", new Vector2(0f, 1f));
        lineMaterial.SetTextureOffset("_BaseMap", new Vector2(0.5f, 0f));
        // 수평 링은 카메라 반대편 절반의 삼각형 감김이 뒤집혀 Back culling 에 잘린다. 양면으로 그린다.
        lineMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);

        cameraTransform = ResolveViewCamera();

        BuildBillboards(material);
        BuildRings(lineMaterial);
        BuildRays(lineMaterial);
        BuildSparkles(material);

        Tick(0f);
    }

    private void OnDestroy()
    {
        if (lineMaterial != null)
            Destroy(lineMaterial);
    }

    /// <summary>
    /// 판(섬광·글린트)을 향하게 할 카메라. 게임 카메라(Main Camera)가 우선이고,
    /// 에디터에서 그게 없으면(스테이지 씬 단독 Play) Scene 뷰 카메라를 쓴다.
    /// </summary>
    public static Transform ResolveViewCamera()
    {
        Camera main = Camera.main;
        if (main != null)
            return main.transform;

#if UNITY_EDITOR
        UnityEditor.SceneView sceneView = UnityEditor.SceneView.lastActiveSceneView;
        if (sceneView != null && sceneView.camera != null)
            return sceneView.camera.transform;
#endif
        return null;
    }

    // ── 구성 ────────────────────────────────────────────────────

    private void BuildBillboards(Material material)
    {
        halo = CreateBillboard("Halo", material, Vector3.one * 0.55f * s);
        core = CreateBillboard("Core", material, Vector3.one * 0.12f * s);
        glintH = CreateBillboard("GlintH", material, new Vector3(0.42f, 0.022f, 1f) * s);
        glintV = CreateBillboard("GlintV", material, new Vector3(0.022f, 0.26f, 1f) * s);

        // 링 주변에 떠 있는 작은 4각 별 몇 개 (이미지의 ✦)
        Vector3[] starOffsets =
        {
            new Vector3(0.21f, 0.02f, 0.03f),
            new Vector3(-0.19f, -0.06f, -0.02f),
            new Vector3(-0.07f, 0.16f, 0.05f),
            new Vector3(0.12f, -0.12f, -0.06f),
        };

        for (int i = 0; i < starOffsets.Length; i++)
        {
            float size = (i % 2 == 0 ? 0.075f : 0.055f) * s;
            Billboard h = CreateBillboard("StarH", material, new Vector3(size, size * 0.12f, 1f));
            Billboard v = CreateBillboard("StarV", material, new Vector3(size * 0.12f, size, 1f));
            h.offset = v.offset = starOffsets[i] * s;
            h.phase = v.phase = 0.12f + i * 0.09f;   // 순서대로 하나씩 반짝 나타난다
            sparkleStars.Add(new[] { h, v });
        }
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
        var mesh = new Mesh { name = "ResonanceQuad" };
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

    private void BuildRings(Material material)
    {
        // 이미지처럼 큰 링(아래)과 작은 링(위)이 살짝 다른 각도로 기울어져 서로 반대로 돈다.
        AddRing(material, tilt: 10f, yaw: 20f, spin: 70f, radiusScale: 1f, height: -0.02f);
        AddRing(material, tilt: -7f, yaw: -35f, spin: -95f, radiusScale: 0.68f, height: 0.07f);
    }

    private void AddRing(Material material, float tilt, float yaw, float spin, float radiusScale, float height)
    {
        var pivot = new GameObject("RingPivot").transform;
        pivot.SetParent(transform, false);
        pivot.localPosition = Vector3.up * (height * s);
        pivot.localRotation = Quaternion.Euler(tilt, yaw, 0f);

        var go = new GameObject("Ring");
        go.transform.SetParent(pivot, false);

        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = material;
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.positionCount = RingSegments;
        lr.alignment = LineAlignment.View;
        lr.textureMode = LineTextureMode.Stretch;
        lr.numCapVertices = 0;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;

        rings.Add(new Ring { line = lr, pivot = go.transform, tilt = tilt, spin = spin, radiusScale = radiusScale });
    }

    private void BuildRays(Material material)
    {
        for (int i = 0; i < RayCount; i++)
        {
            var go = new GameObject("Ray");
            go.transform.SetParent(transform, false);

            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = material;
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.alignment = LineAlignment.View;
            lr.textureMode = LineTextureMode.Stretch;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            rays.Add(lr);

            // 위쪽 반구로 부채꼴처럼 퍼지게 (손 아래쪽은 팔이라 가린다)
            float angle = Mathf.Lerp(-80f, 80f, RayCount == 1 ? 0.5f : i / (float)(RayCount - 1));
            angle += Random.Range(-6f, 6f);
            Vector3 dir = Quaternion.AngleAxis(angle, Vector3.forward) * Vector3.up;
            dir = Quaternion.AngleAxis(Random.Range(0f, 360f), Vector3.up) * dir;
            rayDirections.Add(dir.normalized * Random.Range(0.8f, 1.15f));
        }
    }

    private void BuildSparkles(Material material)
    {
        var go = new GameObject("Sparkles");
        go.transform.SetParent(transform, false);
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);   // Circle 모양을 수평으로

        sparkles = go.AddComponent<ParticleSystem>();
        sparkles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = sparkles.main;
        main.duration = 1f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.8f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f * s, 0.08f * s);
        main.startSize = new ParticleSystem.MinMaxCurve(0.008f * s, 0.022f * s);
        main.startColor = new ParticleSystem.MinMaxGradient(coreColor, ringColor);
        main.gravityModifier = -0.015f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 64;

        var emission = sparkles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[]
        {
            new ParticleSystem.Burst(0f, 22),
            new ParticleSystem.Burst(0.25f, 10),
        });

        var shape = sparkles.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.17f * s;
        shape.radiusThickness = 0.35f;

        var sizeOverLifetime = sparkles.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(0.15f, 1f), new Keyframe(0.5f, 0.6f), new Keyframe(1f, 0f)));

        var colorOverLifetime = sparkles.colorOverLifetime;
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

        sparkles.Play();
    }

    // ── 재생 ────────────────────────────────────────────────────

    private void LateUpdate()
    {
        elapsed += Time.deltaTime;
        Tick(elapsed);

        if (elapsed >= duration)
            Destroy(gameObject);
    }

    private void Tick(float t)
    {
        if (cameraTransform == null)
            cameraTransform = ResolveViewCamera();

        float n = duration > 0f ? Mathf.Clamp01(t / duration) : 1f;

        // 전체 퇴장: 후반부에 모두 함께 스르르 사라진다.
        float exit = 1f - Smooth(Mathf.InverseLerp(0.55f, 1f, n));

        // 중심 섬광: 순간적으로 터졌다가 빠르게 잦아들고, 은은한 빛만 조금 남는다.
        float pop = Smooth(Mathf.InverseLerp(0f, 0.08f, t));
        float flashDecay = Mathf.Lerp(1f, 0.35f, Smooth(Mathf.InverseLerp(0.08f, 0.6f, t)));
        float coreAlpha = pop * flashDecay * exit;
        float coreScale = Mathf.Lerp(0.3f, 1f, pop) * (1f + 0.25f * Mathf.InverseLerp(0.08f, 0.5f, t)) * (0.85f + 0.15f * exit);
        SetBillboard(core, Vector3.zero, core.baseScale * coreScale, coreColor, coreAlpha);

        // 후광: 섬광보다 조금 늦게 퍼졌다가 오래 남는다.
        float haloIn = Smooth(Mathf.InverseLerp(0f, 0.25f, t));
        SetBillboard(halo, Vector3.zero, halo.baseScale * Mathf.Lerp(0.6f, 1.1f, haloIn), coreColor, 0.32f * haloIn * exit);

        // 십자 글린트: 가로로 길게 쭉 뻗었다가 짧아진다.
        float glintStretch = Smooth(Mathf.InverseLerp(0f, 0.12f, t)) * Mathf.Lerp(1f, 0.45f, Smooth(Mathf.InverseLerp(0.12f, 0.9f, t)));
        float glintAlpha = glintStretch * exit;
        SetBillboard(glintH, Vector3.zero, Vector3.Scale(glintH.baseScale, new Vector3(glintStretch, 1f, 1f)), coreColor, glintAlpha);
        SetBillboard(glintV, Vector3.zero, Vector3.Scale(glintV.baseScale, new Vector3(1f, glintStretch, 1f)), coreColor, glintAlpha);

        // 작은 별: 하나씩 반짝 켜졌다가(twinkle) 퇴장과 함께 사라진다.
        for (int i = 0; i < sparkleStars.Count; i++)
        {
            Billboard[] star = sparkleStars[i];
            float local = t - star[0].phase;
            float appear = Smooth(Mathf.InverseLerp(0f, 0.15f, local));
            float twinkle = 0.75f + 0.25f * Mathf.Sin((t + i * 0.7f) * 9f);
            float a = appear * twinkle * exit;
            float sc = appear * (0.8f + 0.2f * twinkle);
            Vector3 drift = Vector3.up * (0.04f * s * n);
            SetBillboard(star[0], star[0].offset + drift, star[0].baseScale * sc, Color.white, a);
            SetBillboard(star[1], star[1].offset + drift, star[1].baseScale * sc, Color.white, a);
        }

        // 링: 안쪽에서 펼쳐지며 나타나고, 돌면서 천천히 넓어지고 떠오른다.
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

        // 광선: 빠르게 뻗어 나갔다가 일찍 사라진다.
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
            // 중심 쪽에서 밝고 끝으로 갈수록 가늘게 사라진다.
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
        // 둘레 전체가 보이되 밝은 구간이 두 군데 있다. 링이 돌면 밝은 부분이 원을 따라 흐른다.
        // (loop 이므로 처음과 끝 값을 같게 둔다)
        lr.colorGradient = index == 0
            ? LineGradient(ringColor, alpha, 0.45f, 1f, 0.4f, 0.85f, 0.45f)
            : LineGradient(ringColor, alpha, 0.5f, 0.6f, 1f, 0.4f, 0.5f);
    }

    /// <summary>선 길이 방향 밝기 분포(5개 지점, 0/0.25/0.5/0.75/1)에 전체 alpha를 곱한 그라디언트.</summary>
    private Gradient LineGradient(Color color, float alpha, float a0, float a1, float a2, float a3, float a4)
    {
        color.a = 1f;
        lineColorKeys[0] = new GradientColorKey(color, 0f);
        lineColorKeys[1] = new GradientColorKey(color, 1f);

        alpha = Mathf.Clamp01(alpha);
        lineAlphaKeys[0] = new GradientAlphaKey(a0 * alpha, 0f);
        lineAlphaKeys[1] = new GradientAlphaKey(a1 * alpha, 0.25f);
        lineAlphaKeys[2] = new GradientAlphaKey(a2 * alpha, 0.5f);
        lineAlphaKeys[3] = new GradientAlphaKey(a3 * alpha, 0.75f);
        lineAlphaKeys[4] = new GradientAlphaKey(a4 * alpha, 1f);

        lineGradient.SetKeys(lineColorKeys, lineAlphaKeys);
        return lineGradient;
    }

    private void SetBillboard(Billboard b, Vector3 localOffset, Vector3 scale, Color color, float alpha)
    {
        b.transform.localPosition = localOffset;
        b.transform.localScale = scale;

        if (cameraTransform != null)
        {
            Vector3 toCam = b.transform.position - cameraTransform.position;
            if (toCam.sqrMagnitude > 1e-6f)
                b.transform.rotation = Quaternion.LookRotation(toCam, cameraTransform.up);
        }

        color.a = Mathf.Clamp01(alpha);
        block.SetColor(BaseColorId, color);
        b.renderer.SetPropertyBlock(block);
        b.renderer.enabled = color.a > 0.001f;
    }

    private static float Smooth(float x) => x * x * (3f - 2f * x);
}
