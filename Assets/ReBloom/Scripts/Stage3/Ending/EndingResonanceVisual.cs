using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Stage3 엔딩 전용 공명 비주얼. 손바닥이 닿는 순간부터 부드러운 빛·파티클·옷 발광을 보여 주고
/// 손을 내릴 때 서서히 꺼진다. 순수 시각 효과이며 네트워크·입력·성공 이벤트와 무관하다.
///
/// 기존 HandGlow의 ParticleSystem / Point Light를 직렬화 참조로 쓴다.
/// 옷은 이름에 "M_Cloth_Glow"가 들어간 머티리얼만 런타임 인스턴스로 바꾸고 끝나면 원본 sharedMaterials로 되돌린다.
/// </summary>
public class EndingResonanceVisual : MonoBehaviour
{
    private const string GlowClothName = "M_Cloth_Glow";
    private const float RampPeakAt = 0.25f;   // HandGlow 진행도에서 효과가 다 올라오는 지점

    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    private static readonly int[] ParticleColorIds =
    {
        Shader.PropertyToID("_BaseColor"),
        Shader.PropertyToID("_Color"),
        Shader.PropertyToID("_TintColor"),
    };

    [Header("기존 HandGlow")]
    [SerializeField] private ParticleSystem glowParticles;
    [SerializeField] private Light glowLight;

    [Header("색 (기존 따뜻한 계열)")]
    [Tooltip("손 접촉 빛·파티클 색. 기본값은 기존 따뜻한 흰색.")]
    [SerializeField] private Color purple = new Color(1f, 0.95f, 0.85f);
    [Tooltip("두 번째 캐릭터용. 기본값은 같은 따뜻한 흰색.")]
    [SerializeField] private Color cyan = new Color(1f, 0.90f, 0.75f);

    [Header("빛")]
    [SerializeField, Min(0f)] private float lightPeak = 3f;
    [SerializeField, Min(0f)] private float lightRemain = 0.6f;
    [SerializeField, Min(0f)] private float lightRange = 6f;

    [Header("끝낼 때")]
    [Tooltip("HandRelease가 시작되면 빛·파티클이 사라지는 시간(초).")]
    [SerializeField, Min(0.01f)] private float releaseFade = 0.5f;

    [Header("옷")]
    [Tooltip("M_Cloth_Glow 머티리얼의 Emission을 역할 색으로 물들이는 세기.")]
    [SerializeField, Min(0f)] private float clothEmission = 0.35f;

    [Header("팀 공명 버스트 (8bda15ea 재사용)")]
    [Tooltip("켜면 Begin 시 손이 맞닿은 지점에 EndingTeamResonanceBurst를 한 번 재생한다.")]
    [SerializeField] private bool playTeamBurst = true;
    [Tooltip("Additive 파티클 머티리얼(_BaseColor). 비우면 glowParticles의 원래 머티리얼을 쓴다.")]
    [SerializeField] private Material burstMaterial;
    [SerializeField, Min(0.1f)] private float burstScale = 0.45f;
    [SerializeField, Min(0.5f)] private float burstDuration = 2.6f;
    [SerializeField, Range(0f, 1f)] private float burstIntensity = 0.3f;

    [Header("손 접촉 입자 (기존 원본 설정)")]
    [SerializeField, Min(0)] private int contactBurst = 80;
    [SerializeField, Min(0f)] private float contactRate = 25f;
    [SerializeField, Min(0f)] private float contactSize = 0.09f;
    [SerializeField, Min(0.01f)] private float contactLifetime = 2f;
    [SerializeField, Min(0f)] private float contactSpeed = 0.8f;
    [SerializeField, Min(0f)] private float contactRadius = 0.08f;
    [SerializeField] private float upwardDrift = 0.05f;
    [SerializeField, Min(10)] private int maxParticles = 300;

    [Header("교체용(선택)")]
    [Tooltip("나중에 바꿔 끼울 순수 비주얼 프리팹. Fusion/Network 컴포넌트가 있으면 만들지 않는다.")]
    [SerializeField] private GameObject optionalPrefab;

    private sealed class ClothRenderer
    {
        public Renderer renderer;
        public Material[] originals;
        public Material[] runtime;      // 인스턴스 칸만 채워진다
        public int[] glowSlots;
        public Color color;
    }

    private readonly List<ClothRenderer> cloths = new List<ClothRenderer>();

    private GameObject[] actorRoots = new GameObject[2];
    private Transform[] meetPoses = new Transform[2];
    private bool initialized;

    private bool active;
    private bool releasing;
    private bool emitStopped;
    private float rampProgress;
    private float releaseFactor = 1f;
    private Coroutine releaseRoutine;

    // 원래 상태 (복원용)
    private bool lightCaptured;
    private bool particleMoved;
    private float lightRangeOriginal;
    private Color lightColor;
    private Vector3 lightPosition;
    private Vector3 particlePosition;

    private ParticleSystemRenderer particleRenderer;
    private Material particleOriginal;
    private Material particleRuntime;
    private int particleColorId = -1;
    private Color particleBaseColor;

    private GameObject prefabInstance;
    private EndingTeamResonanceBurst burstInstance;

    /// <summary>엔딩 시작 때 한 번 부른다. 다시 불러도 이전 상태를 정리하고 새로 잡는다.</summary>
    public void Initialize(GameObject root0, GameObject root1, Transform meetPose0, Transform meetPose1)
    {
        StopAndReset();

        actorRoots[0] = root0;
        actorRoots[1] = root1;
        meetPoses[0] = meetPose0;
        meetPoses[1] = meetPose1;
        initialized = true;
    }

    /// <summary>첫 HandGlow에서 시작한다.</summary>
    public void Begin()
    {
        if (!initialized || active || releasing) return;
        active = true;
        emitStopped = false;
        rampProgress = 0f;
        releaseFactor = 1f;

        Vector3? midpoint = Midpoint();

        if (glowLight != null)
        {
            CaptureLight();
            if (midpoint.HasValue) glowLight.transform.position = midpoint.Value;
            glowLight.range = lightRange;
            glowLight.color = Color.Lerp(purple, cyan, 0.5f);
            glowLight.intensity = 0f;
            glowLight.enabled = true;
        }

        if (glowParticles != null)
        {
            particlePosition = glowParticles.transform.position;
            particleMoved = true;
            if (midpoint.HasValue) glowParticles.transform.position = midpoint.Value;
            ConfigureContactParticles();
            PrepareParticleMaterial();
            SetParticleAlpha(0f);
            glowParticles.Play(true);
        }

        if (optionalPrefab != null && prefabInstance == null)
            SpawnPrefab(midpoint);

        SpawnTeamBurst(midpoint);

        BuildCloths();
        Apply();
    }

    /// <summary>HandGlow 진행도(0~1). 손을 내리기 시작한 뒤에는 무시한다.</summary>
    public void SetProgress(float progress)
    {
        if (!active || releasing) return;
        rampProgress = Mathf.Clamp01(progress);

        if (rampProgress >= 1f && !emitStopped && glowParticles != null)
        {
            emitStopped = true;
            glowParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        Apply();
    }

    /// <summary>첫 HandRelease에서 부른다. 이미 시작했으면 아무 일도 하지 않는다.</summary>
    public void BeginRelease()
    {
        if (!active || releasing) return;
        releasing = true;

        if (glowParticles != null)
            glowParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);

        if (isActiveAndEnabled)
            releaseRoutine = StartCoroutine(ReleaseRoutine());
        else
            StopAndReset();
    }

    /// <summary>모든 효과·인스턴스·코루틴을 정리하고 원래 상태로 되돌린다.</summary>
    public void StopAndReset()
    {
        if (releaseRoutine != null)
        {
            StopCoroutine(releaseRoutine);
            releaseRoutine = null;
        }

        active = false;
        releasing = false;
        emitStopped = false;
        rampProgress = 0f;
        releaseFactor = 1f;

        RestoreCloths();

        if (glowParticles != null)
        {
            glowParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (particleRenderer != null)
                particleRenderer.sharedMaterial = particleOriginal;
            if (particleMoved)
                glowParticles.transform.position = particlePosition;
        }
        particleMoved = false;
        DestroyObject(particleRuntime);
        particleRuntime = null;
        particleRenderer = null;
        particleOriginal = null;
        particleColorId = -1;

        if (glowLight != null && lightCaptured)
        {
            glowLight.intensity = 0f;
            glowLight.enabled = false;
            glowLight.range = lightRangeOriginal;
            glowLight.color = lightColor;
            glowLight.transform.position = lightPosition;
        }
        lightCaptured = false;

        if (prefabInstance != null)
        {
            DestroyObject(prefabInstance);
            prefabInstance = null;
        }

        if (burstInstance != null)
            DestroyObject(burstInstance.gameObject);
        burstInstance = null;

        initialized = false;
    }

    private void OnDisable() => StopAndReset();

    private void OnDestroy() => StopAndReset();

    // ── 내부 ────────────────────────────────────────────────────────────

    private IEnumerator ReleaseRoutine()
    {
        float t = 0f;
        while (t < releaseFade)
        {
            t += Time.deltaTime;
            releaseFactor = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / releaseFade));
            Apply();
            yield return null;
        }

        releaseRoutine = null;
        // Keep the dim ending-only cloth instances until the ending resets.
        // Restoring the shared HDR material here would flash back to the original bright emission.
        active = false;
        releasing = false;
        if (glowParticles != null)
            glowParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (glowLight != null)
        {
            glowLight.intensity = 0f;
            glowLight.enabled = false;
        }
        if (prefabInstance != null)
        {
            DestroyObject(prefabInstance);
            prefabInstance = null;
        }
    }

    private void Apply()
    {
        float amount = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(rampProgress / RampPeakAt)) * releaseFactor;

        if (glowLight != null && lightCaptured)
        {
            float intensity = rampProgress < RampPeakAt
                ? Mathf.Lerp(0f, lightPeak, Mathf.SmoothStep(0f, 1f, rampProgress / RampPeakAt))
                : Mathf.Lerp(lightPeak, lightRemain, Mathf.SmoothStep(0f, 1f, (rampProgress - RampPeakAt) / (1f - RampPeakAt)));
            glowLight.intensity = intensity * releaseFactor;
            glowLight.color = purple;
        }

        SetParticleAlpha(releaseFactor);

        foreach (ClothRenderer cloth in cloths)
        {
            if (cloth.renderer == null) continue;
            Color emission = cloth.color * (clothEmission * amount);
            foreach (int slot in cloth.glowSlots)
                if (cloth.runtime[slot] != null)
                    cloth.runtime[slot].SetColor(EmissionColorId, emission);
        }
    }

    private Vector3? Midpoint()
    {
        if (meetPoses[0] != null && meetPoses[1] != null)
            return (meetPoses[0].position + meetPoses[1].position) * 0.5f;
        if (meetPoses[0] != null) return meetPoses[0].position;
        if (meetPoses[1] != null) return meetPoses[1].position;
        return null;
    }

    private void CaptureLight()
    {
        if (lightCaptured) return;
        lightCaptured = true;
        lightRangeOriginal = glowLight.range;
        lightColor = glowLight.color;
        lightPosition = glowLight.transform.position;
    }

    private void ConfigureContactParticles()
    {
        var main = glowParticles.main;
        main.startSize = contactSize;
        main.startLifetime = contactLifetime;
        main.startSpeed = contactSpeed;
        main.startColor = new ParticleSystem.MinMaxGradient(purple, cyan);
        main.maxParticles = maxParticles;
        main.playOnAwake = false;
        var emission = glowParticles.emission;
        emission.rateOverTime = contactRate;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Clamp(contactBurst, 0, 100)) });
        var shape = glowParticles.shape;
        shape.radius = contactRadius;
        var velocity = glowParticles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.y = upwardDrift;
    }

    private void PrepareParticleMaterial()
    {
        particleRenderer = glowParticles.GetComponent<ParticleSystemRenderer>();
        if (particleRenderer == null || particleRenderer.sharedMaterial == null)
        {
            particleRenderer = null;
            return;
        }

        particleOriginal = particleRenderer.sharedMaterial;
        particleRuntime = new Material(particleOriginal) { name = particleOriginal.name + " (EndingResonance)" };
        particleRenderer.sharedMaterial = particleRuntime;

        particleColorId = -1;
        foreach (int id in ParticleColorIds)
        {
            if (particleRuntime.HasProperty(id))
            {
                particleColorId = id;
                particleBaseColor = particleRuntime.GetColor(id);
                break;
            }
        }
    }

    private void SetParticleAlpha(float factor)
    {
        if (particleRuntime == null || particleColorId < 0) return;

        Color color = particleBaseColor;
        color.a *= Mathf.Clamp01(factor);
        particleRuntime.SetColor(particleColorId, color);
    }

    private void BuildCloths()
    {
        cloths.Clear();

        for (int i = 0; i < actorRoots.Length; i++)
        {
            if (actorRoots[i] == null) continue;

            Color role = i == 0 ? purple : cyan;
            foreach (Renderer renderer in actorRoots[i].GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is ParticleSystemRenderer) continue;

                Material[] shared = renderer.sharedMaterials;
                List<int> slots = null;
                for (int s = 0; s < shared.Length; s++)
                {
                    Material m = shared[s];
                    if (m == null || !m.name.Contains(GlowClothName) || !m.HasProperty(EmissionColorId)) continue;
                    (slots ??= new List<int>()).Add(s);
                }
                if (slots == null) continue;

                var runtime = new Material[shared.Length];
                var replaced = (Material[])shared.Clone();
                foreach (int slot in slots)
                {
                    runtime[slot] = new Material(shared[slot]) { name = shared[slot].name + " (EndingResonance)" };
                    runtime[slot].EnableKeyword("_EMISSION");
                    runtime[slot].SetColor(EmissionColorId, Color.black);
                    replaced[slot] = runtime[slot];
                }

                renderer.sharedMaterials = replaced;
                cloths.Add(new ClothRenderer
                {
                    renderer = renderer,
                    originals = shared,
                    runtime = runtime,
                    glowSlots = slots.ToArray(),
                    color = role,
                });
            }
        }
    }

    private void RestoreCloths()
    {
        foreach (ClothRenderer cloth in cloths)
        {
            if (cloth.renderer != null)
                cloth.renderer.sharedMaterials = cloth.originals;

            foreach (Material m in cloth.runtime)
                DestroyObject(m);
        }
        cloths.Clear();
    }

    private void SpawnTeamBurst(Vector3? midpoint)
    {
        if (!playTeamBurst || burstInstance != null) return;

        // glowParticles 머티리얼은 위에서 런타임 복제본으로 바뀌었을 수 있어 원본을 우선한다.
        Material material = burstMaterial != null ? burstMaterial : particleOriginal;
        if (material == null && glowParticles != null)
        {
            ParticleSystemRenderer psr = glowParticles.GetComponent<ParticleSystemRenderer>();
            if (psr != null) material = psr.sharedMaterial;
        }
        if (material == null) return;

        if (optionalPrefab != null) return;
        burstInstance = EndingTeamResonanceBurst.Spawn(midpoint ?? transform.position, material, purple, cyan, burstScale, burstDuration, burstIntensity);
        if (burstInstance != null) burstInstance.transform.SetParent(transform, true);
    }

    private void SpawnPrefab(Vector3? midpoint)
    {
        if (HasNetworkComponent(optionalPrefab))
        {
            Debug.LogWarning("[EndingResonanceVisual] Optional Prefab에 Network 컴포넌트가 있어 만들지 않습니다.", this);
            return;
        }

        prefabInstance = Instantiate(optionalPrefab, midpoint ?? transform.position, Quaternion.identity);
        prefabInstance.name = optionalPrefab.name + " (EndingResonance)";
    }

    // Fusion 어셈블리에 직접 의존하지 않고 이름으로 거른다.
    private static bool HasNetworkComponent(GameObject prefab)
    {
        foreach (MonoBehaviour behaviour in prefab.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (behaviour == null) return true;   // 깨진 스크립트도 만들지 않는다

            for (System.Type type = behaviour.GetType(); type != null; type = type.BaseType)
            {
                string name = type.Name;
                if (name == "NetworkBehaviour" || name == "SimulationBehaviour" || name == "NetworkObject")
                    return true;
            }
        }

        foreach (Component component in prefab.GetComponentsInChildren<Component>(true))
            if (component != null && component.GetType().Name == "NetworkObject")
                return true;

        return false;
    }

    private static void DestroyObject(Object target)
    {
        if (target == null) return;

        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }
}
