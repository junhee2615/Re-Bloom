using System.Collections;
using ReBloom.Electricity;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 전기 코어 미션 클리어 후 표시등(ElecLight1~3_low)과 두 발광 코일
/// (ElectricityCoil_low = 에코 하늘색, ElectricityEmiCoil_low = 루멘 보라색)을
/// 순차적으로 활성화하는 연출.
///
/// <see cref="GreenhouseClearCutscene"/>의 ElectricityShot FadeIn 완료 직후
/// <see cref="PlayActual"/> 또는 <see cref="PlayPreview"/>가 호출된다.
///
/// PropertyBlock 방식은 Emission Map 채널 제한(빨강 전용 베이크) 및 _EMISSION 키워드 부재로
/// 실제 발광이 표시되지 않는 문제가 확인되었다.
/// 대신 런타임 머티리얼 인스턴스를 생성하고 _EMISSION 키워드를 직접 활성화하는 방식을 사용한다.
/// 공유 머티리얼 파일은 수정하지 않는다.
/// </summary>
[AddComponentMenu("ReBloom/Electricity Clear Effect")]
public class ElectricityClearEffect : MonoBehaviour
{
    [Header("연결")]
    [Tooltip("클리어 상태를 확인할 미션. 비우면 씬에서 찾는다.")]
    [SerializeField] private ElectricityCoreMission mission;
    [Tooltip("발광 제어권 충돌 방지를 위해 참조한다. 비우면 같은 오브젝트에서 찾는다.")]
    [SerializeField] private ElectricityLightCue lightCue;

    [Header("대상 렌더러")]
    [Tooltip("표시등 1 (ElecLight1_low).")]
    [SerializeField] private Renderer light1;
    [Tooltip("표시등 2 (ElecLight2_low).")]
    [SerializeField] private Renderer light2;
    [Tooltip("표시등 3 (ElecLight3_low).")]
    [SerializeField] private Renderer light3;
    [Tooltip("에코 발광 코일 (ElectricityCoil_low). M_ElectricityCore(Emi1), _EMISSION 활성.")]
    [FormerlySerializedAs("emiCoil")]
    [SerializeField] private Renderer echoCoil;
    [Tooltip("루멘 발광 코일 (ElectricityEmiCoil_low). M_ElectricityCore, 런타임에서 _EMISSION 활성화.")]
    [SerializeField] private Renderer lumenCoil;

    [Header("발광 색상 (HDR)")]
    [ColorUsage(true, true)]
    [Tooltip("표시등 활성화 색상(HDR). 초록 계열 권장.")]
    [SerializeField] private Color indicatorOnColor = new Color(0f, 3f, 0f);
    [ColorUsage(true, true)]
    [Tooltip("에코 코일 활성화 색상(HDR). 에코 상징색 하늘색.")]
    [FormerlySerializedAs("coilOnColor")]
    [SerializeField] private Color echoCoilOnColor = new Color(0.49f, 0.86f, 1.96f);
    [ColorUsage(true, true)]
    [Tooltip("루멘 코일 활성화 색상(HDR). 루멘 상징색 보라색.")]
    [SerializeField] private Color lumenCoilOnColor = new Color(0.5f, 0f, 1.2f);

    [Header("타이밍")]
    [Tooltip("표시등 1 활성화 시작 기준 각 표시등 간격(초).")]
    [SerializeField, Min(0.01f)] private float indicatorInterval = 0.4f;
    [Tooltip("표시등 하나가 발광하는 데 걸리는 시간(초). SmoothStep 보간.")]
    [SerializeField, Min(0.01f)] private float indicatorFadeDuration = 0.3f;
    [Tooltip("표시등 1 시작 기준 두 코일 동시 활성화 시작까지의 시간(초). 기본 1.2s.")]
    [SerializeField, Min(0f)] private float coilDelay = 1.2f;
    [Tooltip("코일이 밝아지는 데 걸리는 시간(초). SmoothStep 보간.")]
    [SerializeField, Min(0.01f)] private float coilFadeDuration = 0.5f;

    [Header("효과음")]
    [Tooltip("표시등 점등 Beep 재생용 AudioSource. SetupElectricityClearAudio 메뉴로 자동 생성.")]
    [SerializeField] private AudioSource beepAudioSource;
    [Tooltip("코일 작동 Hum 재생용 AudioSource (루프). SetupElectricityClearAudio 메뉴로 자동 생성.")]
    [SerializeField] private AudioSource humAudioSource;
    [Tooltip("표시등 점등 효과음 클립 (Stage3_Electricity_IndicatorBeep).")]
    [SerializeField] private AudioClip indicatorBeepClip;
    [Tooltip("코일 작동음 클립 (Stage3_Clear_EnergyHum, 루프).")]
    [SerializeField] private AudioClip energyHumClip;

    [Header("효과음 피치 (표시등)")]
    [Tooltip("표시등 1 점등 Beep 피치.")]
    [SerializeField, Range(0.5f, 2f)] private float beepPitch1 = 1.0f;
    [Tooltip("표시등 2 점등 Beep 피치.")]
    [SerializeField, Range(0.5f, 2f)] private float beepPitch2 = 1.1f;
    [Tooltip("표시등 3 점등 Beep 피치.")]
    [SerializeField, Range(0.5f, 2f)] private float beepPitch3 = 1.2f;

    // ─────────────────────────────────────────────────────────────

    private static readonly int EmissionColorID = Shader.PropertyToID("_EmissionColor");

    // 런타임 머티리얼 인스턴스 관리
    // 렌더러 순서: [0]=light1, [1]=light2, [2]=light3, [3]=echoCoil, [4]=lumenCoil
    private Material[][] _originalMats;
    private Material[][] _runtimeMats;               // 생성한 런타임 인스턴스 (SetRendererColor 직접 기록용)
    private MaterialPropertyBlock[] _originalBlocks; // 제어권 인수 직전의 PropertyBlock (복원용)
    private bool _runtimeMatsCreated;

    // PropertyBlock — Start() / RestoreForPreview()에서 echoCoil 기본 발광 숨김 전용
    private MaterialPropertyBlock _hideBlock;

    private bool finalStateApplied;

    // 머티리얼 직접 발광 진단 테스트용
    private Material[][] _matTestBackup;
    private MaterialPropertyBlock[] _pbTestBackup;
    private bool _matTestActive;

    private void Awake()
    {
        if (mission == null) mission = FindFirstObjectByType<ElectricityCoreMission>();
        if (lightCue == null) lightCue = GetComponent<ElectricityLightCue>();
        if (lightCue == null) lightCue = GetComponentInParent<ElectricityLightCue>();

        if (lightCue == null)
            Debug.LogWarning(
                $"[ElectricityClearEffect] {name}: ElectricityLightCue를 찾지 못했습니다. " +
                "발광 제어권 충돌이 발생할 수 있습니다. Inspector에서 연결하세요.", this);

        _hideBlock = new MaterialPropertyBlock();
        _hideBlock.SetColor(EmissionColorID, Color.black);
    }

    private void Start()
    {
        // ElectricityCoil_low(echoCoil)는 M_ElectricityCore(Emi1)._EmissionColor = cyan이 항상 켜져 있다.
        // 런타임 머티리얼이 생성되기 전까지 PropertyBlock으로 숨긴다.
        HideDefaultEmission(echoCoil);

        // Late join: 이미 클리어된 뒤에 들어왔으면 애니메이션 없이 최종 상태를 즉시 적용한다.
        if (mission != null && mission.IsSpawned && mission.IsClear)
            ApplyFinalState();
    }

    private void OnDestroy()
    {
        StopHum();
        DestroyRuntimeMaterials();
    }

    // ── GreenhouseClearCutscene 호출 API ──────────────────────

    /// <summary>
    /// 실제 클리어 시 <see cref="GreenhouseClearCutscene"/> ElectricityShot FadeIn 완료 직후 호출한다.
    /// 순차 활성화 연출을 재생하고 최종 발광 상태를 영구 유지한다.
    /// </summary>
    public void PlayActual()
    {
        BeginSequence(preview: false);
    }

    /// <summary>
    /// 미리보기 시 호출한다. 순차 활성화 연출을 재생하되,
    /// <see cref="RestoreForPreview"/> 호출 시 꺼짐 상태로 복원한다.
    /// </summary>
    public void PlayPreview()
    {
        BeginSequence(preview: true);
    }

    /// <summary>
    /// 미리보기 종료 후 초기 상태(꺼짐)로 복원하고 발광 제어권을 <see cref="ElectricityLightCue"/>에 돌려준다.
    /// 실제 미션 완료로 최종 상태가 확정된 뒤에는 복원하지 않는다.
    /// </summary>
    public void RestoreForPreview()
    {
        if (finalStateApplied) return;

        StopAllCoroutines();
        StopBeep();
        StopHum();
        DestroyRuntimeMaterials();    // 원본 머티리얼 + 제어권 인수 전 PropertyBlock 복원
        HideDefaultEmission(echoCoil); // echoCoil 기본 하늘색 발광 재숨김
        ReleaseControl();
    }

    // ── 메인 연출 ─────────────────────────────────────────────

    // 시작 시마다 결정적으로 초기화한 뒤 단일 타임라인 코루틴을 시작한다.
    // (이전 시퀀스 코루틴·오디오 정지, 5개 대상 발광 검정 리셋, PropertyBlock 비움)
    private void BeginSequence(bool preview)
    {
        StopAllCoroutines();   // 이 컴포넌트가 시작한 코루틴만 대상
        StopBeep();
        StopHum();
        TakeControl();
        EnsureRuntimeMaterials();
        ResetTargetsToBlack();
        StartCoroutine(TimelineRoutine(preview));
    }

    // 모든 이벤트(Beep·점등·Hum·코일)를 하나의 공통 기준 시각(origin)에서의 절대 경과 시간으로 평가한다.
    // 측정된 결함: 이전 구현은 시작 시 상태를 결정적으로 초기화하지 않아 반복 미리보기에서
    // 이전 점등/Hum 상태가 남았고, 복원 시 표시등 PropertyBlock이 비어 베이크된 붉은 발광이 보였다.
    // 단일 절대 시계(double)로 모든 이벤트를 평가하면 Fade·Wait 단계별 deltaTime/대기 오차가
    // 누적되지 않는다. (특정 환경의 프레임 스톨을 원인으로 단정하지 않는다.)
    private IEnumerator TimelineRoutine(bool preview)
    {
        Renderer[] lights = { light1, light2, light3 };
        float[] lightStart = { 0f, indicatorInterval, indicatorInterval * 2f };
        float[] pitches = { beepPitch1, beepPitch2, beepPitch3 };
        bool[] lightDone = new bool[3];

        // 코일 시작: 표시등 3 시작 후 max(표시등 Fade, coilDelay - interval*2) 뒤 (기존 의미 유지)
        float coilStart = indicatorInterval * 2f +
                          Mathf.Max(indicatorFadeDuration, coilDelay - indicatorInterval * 2f);
        bool coilsDone = false, humStarted = false;
        int nextBeep = 0;

        double origin = Time.realtimeSinceStartupAsDouble;

        while (true)
        {
            double t = Time.realtimeSinceStartupAsDouble - origin;

            // Beep1/2/3은 각각 정확히 한 번씩 재생한다 (밀린 이벤트도 누락하지 않는다).
            while (nextBeep < 3 && t >= lightStart[nextBeep])
            {
                PlayBeep(pitches[nextBeep]);
                nextBeep++;
            }

            for (int i = 0; i < 3; i++)
            {
                if (lightDone[i] || t < lightStart[i]) continue;
                float k = Mathf.Clamp01((float)((t - lightStart[i]) / indicatorFadeDuration));
                SetRendererColor(lights[i], Color.Lerp(Color.black, indicatorOnColor, Mathf.SmoothStep(0f, 1f, k)));
                if (k >= 1f) lightDone[i] = true;
            }

            if (!humStarted && t >= coilStart)
            {
                humStarted = true;
                StartHum();
            }

            if (!coilsDone && t >= coilStart)
            {
                float k = Mathf.Clamp01((float)((t - coilStart) / coilFadeDuration));
                float s = Mathf.SmoothStep(0f, 1f, k);
                SetRendererColor(echoCoil,  Color.Lerp(Color.black, echoCoilOnColor,  s));
                SetRendererColor(lumenCoil, Color.Lerp(Color.black, lumenCoilOnColor, s));
                if (k >= 1f) coilsDone = true;
            }

            if (coilsDone && lightDone[0] && lightDone[1] && lightDone[2]) break;
            yield return null;
        }

        if (!preview)
            finalStateApplied = true;
    }

    // 5개 대상의 발광을 검정으로 되돌리고 PropertyBlock을 비운다 (제어권 인수 후 모든 시작 시점에 호출).
    private void ResetTargetsToBlack()
    {
        Renderer[] targets = GetAllTargetRenderers();
        for (int i = 0; i < targets.Length; i++)
        {
            if (targets[i] == null) continue;
            targets[i].SetPropertyBlock(new MaterialPropertyBlock());
            SetRendererColor(targets[i], Color.black);
        }
    }

    // ── 발광 제어권 ───────────────────────────────────────────

    private void TakeControl()
    {
        if (lightCue != null)
        {
            lightCue.ExternalOverride = true;
        }
        else
        {
            Debug.LogWarning("[ElectricityClearEffect] TakeControl: lightCue가 null — 덮어쓰기 충돌 가능", this);
        }
    }

    private void ReleaseControl()
    {
        if (lightCue != null)
        {
            lightCue.ExternalOverride = false;
        }
    }

    // ── 최종 상태 즉시 적용 (Late Join) ──────────────────────

    private void ApplyFinalState()
    {
        if (finalStateApplied) return;

        finalStateApplied = true;
        TakeControl();
        EnsureRuntimeMaterials();
        SetRendererColor(light1,    indicatorOnColor);
        SetRendererColor(light2,    indicatorOnColor);
        SetRendererColor(light3,    indicatorOnColor);
        SetRendererColor(echoCoil,  echoCoilOnColor);
        SetRendererColor(lumenCoil, lumenCoilOnColor);
        StartHum(); // Late Join: 표시등 Beep 없이 Hum만 재생
    }

    // ── 런타임 머티리얼 관리 ──────────────────────────────────

    /// <summary>
    /// 대상 렌더러 5개(표시등 3개 + 코일 2개)에 런타임 머티리얼 인스턴스를 생성하고
    /// _EMISSION 키워드를 활성화한다. 이미 생성되어 있으면 아무것도 하지 않는다.
    /// 공유 머티리얼 파일은 변경하지 않는다.
    /// </summary>
    private void EnsureRuntimeMaterials()
    {
        if (_runtimeMatsCreated) return;

        Renderer[] targets = GetAllTargetRenderers();
        _originalMats = new Material[targets.Length][];
        _runtimeMats = new Material[targets.Length][];
        _originalBlocks = new MaterialPropertyBlock[targets.Length];

        for (int i = 0; i < targets.Length; i++)
        {
            Renderer r = targets[i];
            if (r == null) continue;

            // 제어권 인수 직전의 PropertyBlock 보존 (ElectricityLightCue가 쓴 값 등) — 복원 시 되돌린다.
            _originalBlocks[i] = new MaterialPropertyBlock();
            r.GetPropertyBlock(_originalBlocks[i]);

            // 원본 sharedMaterials 보존
            _originalMats[i] = r.sharedMaterials;

            // 런타임 인스턴스 생성 (sharedMaterial 오염 방지)
            Material[] inst = new Material[r.sharedMaterials.Length];
            for (int s = 0; s < inst.Length; s++)
            {
                if (r.sharedMaterials[s] == null) continue;
                inst[s] = new Material(r.sharedMaterials[s]);
                inst[s].EnableKeyword("_EMISSION");
                inst[s].SetTexture("_EmissionMap", Texture2D.whiteTexture);
                inst[s].SetColor("_EmissionColor", Color.black); // 초기값 꺼짐
            }
            r.materials = inst;
            _runtimeMats[i] = inst;

            // PropertyBlock이 머티리얼 직접 제어를 덮어쓰지 않도록 빈 블록으로 교체
            r.SetPropertyBlock(new MaterialPropertyBlock());
        }

        _runtimeMatsCreated = true;
    }

    /// <summary>
    /// 런타임 머티리얼 인스턴스를 Destroy하고 원본 sharedMaterials를 복원한다.
    /// </summary>
    private void DestroyRuntimeMaterials()
    {
        if (!_runtimeMatsCreated) return;

        Renderer[] targets = GetAllTargetRenderers();
        for (int i = 0; i < targets.Length; i++)
        {
            Renderer r = targets[i];
            if (r == null) continue;

            // 원본 복원 후 우리가 만든 런타임 인스턴스만 Destroy
            if (_originalMats != null && _originalMats[i] != null)
                r.sharedMaterials = _originalMats[i];

            if (_runtimeMats != null && _runtimeMats[i] != null)
                foreach (Material m in _runtimeMats[i])
                    if (m != null) Destroy(m);

            // 제어권 인수 전 PropertyBlock 복원 (비어 있으면 빈 블록)
            if (_originalBlocks != null && _originalBlocks[i] != null)
                r.SetPropertyBlock(_originalBlocks[i]);
        }

        _originalMats = null;
        _runtimeMats = null;
        _originalBlocks = null;
        _runtimeMatsCreated = false;
    }

    private Renderer[] GetAllTargetRenderers()
        => new[] { light1, light2, light3, echoCoil, lumenCoil };

    // ── 렌더러 색상 설정 ──────────────────────────────────────

    // 런타임 머티리얼 인스턴스의 _EmissionColor를 직접 설정한다.
    // EnsureRuntimeMaterials() 호출 이후에만 사용한다. 생성 시 캐시한 인스턴스에 직접 기록한다.
    private void SetRendererColor(Renderer r, Color color)
    {
        if (r == null || _runtimeMats == null) return;
        Renderer[] targets = GetAllTargetRenderers();
        for (int i = 0; i < targets.Length; i++)
        {
            if (targets[i] != r || _runtimeMats[i] == null) continue;
            foreach (Material m in _runtimeMats[i])
                if (m != null) m.SetColor(EmissionColorID, color);
        }
    }

    // 런타임 머티리얼 생성 전에 PropertyBlock으로 echoCoil 기본 발광을 숨긴다.
    // EnsureRuntimeMaterials 이후에는 PropertyBlock이 빈 블록으로 교체되므로 불필요하다.
    private void HideDefaultEmission(Renderer r)
    {
        if (r == null) return;
        if (_hideBlock == null) // Awake 이후 도메인 리로드 등으로 비어도 null 블록(=발광 숨김 해제)을 쓰지 않도록 방어
        {
            _hideBlock = new MaterialPropertyBlock();
            _hideBlock.SetColor(EmissionColorID, Color.black);
        }
        r.SetPropertyBlock(_hideBlock);
    }

    // ── 오디오 헬퍼 ──────────────────────────────────────────

    // 표시등 점등 Beep을 PlayOneShot으로 한 번 재생한다.
    // AudioSource.pitch를 먼저 설정하면 PlayOneShot이 해당 피치를 적용한다.
    private void PlayBeep(float pitch)
    {
        if (beepAudioSource == null || indicatorBeepClip == null) return;
        beepAudioSource.pitch = pitch;
        beepAudioSource.PlayOneShot(indicatorBeepClip);
    }

    // Beep 재생 중인 소리를 정지한다 (시퀀스 재시작/복원 시).
    private void StopBeep()
    {
        if (beepAudioSource != null && beepAudioSource.isPlaying)
            beepAudioSource.Stop();
    }

    // 코일 Hum을 루프 재생한다. 이미 재생 중이면 중복 시작하지 않는다.
    private void StartHum()
    {
        if (humAudioSource == null || energyHumClip == null) return;
        if (humAudioSource.isPlaying) return;
        humAudioSource.clip = energyHumClip;
        humAudioSource.Play();
    }

    // 코일 Hum을 정지한다. 미리보기 복원 및 OnDestroy 시 호출.
    // 실제 클리어 후에는 호출하지 않으므로 Hum이 계속 재생된다.
    private void StopHum()
    {
        if (humAudioSource != null && humAudioSource.isPlaying)
            humAudioSource.Stop();
    }

    // ── ContextMenu 테스트 ────────────────────────────────────

    [ContextMenu("테스트: 순차 활성화 미리보기 (Play 모드)")]
    private void DebugPlayPreview()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("[ElectricityClearEffect] Play 모드에서만 재생됩니다.", this);
            return;
        }
        PlayPreview();
    }

    [ContextMenu("테스트: 꺼짐 상태로 복원 (Play 모드)")]
    private void DebugRestore()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("[ElectricityClearEffect] Play 모드에서만 실행됩니다.", this);
            return;
        }
        finalStateApplied = false;
        RestoreForPreview();
    }

    [ContextMenu("테스트: 최종 상태 즉시 적용 (Play 모드)")]
    private void DebugApplyFinal()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("[ElectricityClearEffect] Play 모드에서만 실행됩니다.", this);
            return;
        }
        finalStateApplied = false;
        ApplyFinalState();
    }

    // ── 머티리얼 직접 발광 진단 테스트 ──────────────────────────
    // 실제 연출 코드와 독립적으로 렌더링 문제를 분리하기 위한 테스트.
    // 별도 런타임 인스턴스를 생성하며 실제 _runtimeMats와는 다른 배열을 사용한다.

    [ContextMenu("테스트: 머티리얼 직접 발광 적용 (Play 모드)")]
    private void DebugDirectMaterialEmission()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("[DirectMatTest] Play 모드에서만 실행됩니다.", this);
            return;
        }
        if (_matTestActive)
        {
            Debug.LogWarning("[DirectMatTest] 이미 테스트 중입니다. 먼저 '복원' 메뉴를 실행하세요.", this);
            return;
        }

        TakeControl();

        Renderer[] targets = { light1, light2, light3, echoCoil, lumenCoil };
        string[]   names   = { "light1", "light2", "light3", "echoCoil", "lumenCoil" };
        string[] meshNames = { "ElecLight1_low", "ElecLight2_low", "ElecLight3_low",
                               "ElectricityCoil_low", "ElectricityEmiCoil_low" };

        // 중복 오브젝트 확인
        for (int i = 0; i < meshNames.Length; i++)
        {
            Renderer[] all = FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            int count = 0;
            foreach (Renderer r in all) if (r.name == meshNames[i]) count++;
            if (count > 1)
                Debug.LogWarning($"[DirectMatTest] '{meshNames[i]}' 동일 이름 오브젝트 {count}개 — 연결 대상 확인 필요", this);
            else
                Debug.Log($"[DirectMatTest] '{meshNames[i]}' 오브젝트 수={count}", this);
        }

        _matTestBackup = new Material[targets.Length][];
        _pbTestBackup  = new MaterialPropertyBlock[targets.Length];

        Color strongGreen  = new Color(0f, 50f, 0f);
        Color strongCyan   = new Color(0f, 10f, 20f);
        Color strongPurple = new Color(5f, 0f, 10f);

        for (int i = 0; i < targets.Length; i++)
        {
            Renderer r = targets[i];
            if (r == null)
            {
                Debug.LogWarning($"[DirectMatTest] {names[i]}=null — Inspector 연결 확인", this);
                continue;
            }

            MaterialPropertyBlock pb = new MaterialPropertyBlock();
            r.GetPropertyBlock(pb);
            _pbTestBackup[i] = pb;
            r.SetPropertyBlock(new MaterialPropertyBlock());

            _matTestBackup[i] = r.sharedMaterials;

            Material[] inst = new Material[r.sharedMaterials.Length];
            for (int s = 0; s < inst.Length; s++)
                inst[s] = r.sharedMaterials[s] != null ? new Material(r.sharedMaterials[s]) : null;
            r.materials = inst;

            Color emColor = i == 3 ? strongCyan : i == 4 ? strongPurple : strongGreen;

            foreach (Material m in r.materials)
            {
                if (m == null) continue;
                m.EnableKeyword("_EMISSION");
                m.SetTexture("_EmissionMap", Texture2D.whiteTexture);
                m.SetColor("_EmissionColor", emColor);
                if (i < 3) m.SetColor("_BaseColor", Color.green); // 표시등만 BaseColor 변경

                bool kw = m.IsKeywordEnabled("_EMISSION");
                Debug.Log($"[DirectMatTest] {names[i]} | mat={m.name} shader={m.shader?.name}\n" +
                          $"  _EMISSION={kw}  _EmissionColor={m.GetColor("_EmissionColor")}\n" +
                          $"  _EmissionMap={(m.GetTexture("_EmissionMap") != null ? m.GetTexture("_EmissionMap").name : "null")}", this);
            }

            Bounds b = r.bounds;
            Debug.Log($"[DirectMatTest] {names[i]} worldPos={r.transform.position}  " +
                      $"bounds={b.center} size={b.size}  " +
                      $"enabled={r.enabled}  active={r.gameObject.activeInHierarchy}", this);

            if (Camera.main != null)
            {
                Vector3 camPos = Camera.main.transform.position;
                Vector3 toObj  = b.center - camPos;
                float dist     = toObj.magnitude;
                if (Physics.Raycast(camPos, toObj.normalized, out RaycastHit hit, dist - 0.05f))
                    Debug.LogWarning($"[DirectMatTest] {names[i]} 카메라 시선 차단: {hit.collider.name} " +
                                     $"(거리 {hit.distance:F2}m / 전체 {dist:F2}m)", this);
                else
                    Debug.Log($"[DirectMatTest] {names[i]} 카메라 시선 차단 없음 (dist={dist:F2}m)", this);
            }
        }

        _matTestActive = true;
        StartCoroutine(VerifyNextFrameRoutine(targets, names));
    }

    private IEnumerator VerifyNextFrameRoutine(Renderer[] targets, string[] names)
    {
        yield return null;
        Debug.Log("[DirectMatTest] ── 다음 프레임 머티리얼 유지 확인 ──", this);
        for (int i = 0; i < targets.Length; i++)
        {
            Renderer r = targets[i];
            if (r == null) continue;
            foreach (Material m in r.materials)
            {
                if (m == null) continue;
                Debug.Log($"[DirectMatTest][NextFrame] {names[i]} mat={m.name}  " +
                          $"_EMISSION={m.IsKeywordEnabled("_EMISSION")}  _EmissionColor={m.GetColor("_EmissionColor")}", this);
            }
        }
    }

    [ContextMenu("테스트: 머티리얼 직접 발광 복원 (Play 모드)")]
    private void DebugRestoreDirectMaterial()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("[DirectMatTest] Play 모드에서만 실행됩니다.", this);
            return;
        }
        if (!_matTestActive)
        {
            Debug.LogWarning("[DirectMatTest] 활성 테스트가 없습니다.", this);
            return;
        }

        Renderer[] targets = { light1, light2, light3, echoCoil, lumenCoil };
        string[]   names   = { "light1", "light2", "light3", "echoCoil", "lumenCoil" };

        for (int i = 0; i < targets.Length; i++)
        {
            Renderer r = targets[i];
            if (r == null) continue;

            if (_matTestBackup != null && _matTestBackup[i] != null)
            {
                foreach (Material m in r.materials)
                    if (m != null) Destroy(m);
                r.sharedMaterials = _matTestBackup[i];
                Debug.Log($"[DirectMatTest] {names[i]} 복원 완료", this);
            }

            if (_pbTestBackup != null && _pbTestBackup[i] != null)
                r.SetPropertyBlock(_pbTestBackup[i]);
        }

        _matTestBackup = null;
        _pbTestBackup  = null;
        _matTestActive = false;

        ReleaseControl();
        Debug.Log("[DirectMatTest] 복원 완료 — 제어권 반환", this);
    }

#if UNITY_EDITOR
    // ── Edit 모드 볼륨 업데이트 ───────────────────────────────
    // Inspector에서 컴포넌트 헤더 우클릭 → "볼륨 업데이트: Beep 1.0 / Hum 0.7"
    // Setup 메뉴 재실행 없이 현재 씬의 AudioSource 볼륨을 즉시 반영한다.

    [ContextMenu("볼륨 업데이트: Beep 1.0 / Hum 0.7")]
    private void ApplyVolumeUpdate()
    {
        bool changed = false;

        if (beepAudioSource != null)
        {
            beepAudioSource.volume = 1.0f;
            UnityEditor.EditorUtility.SetDirty(beepAudioSource);
            changed = true;
        }
        else
            Debug.LogWarning("[ElectricityClearEffect] beepAudioSource가 null — Inspector 연결 확인", this);

        if (humAudioSource != null)
        {
            humAudioSource.volume = 0.7f;
            UnityEditor.EditorUtility.SetDirty(humAudioSource);
            changed = true;
        }
        else
            Debug.LogWarning("[ElectricityClearEffect] humAudioSource가 null — Inspector 연결 확인", this);

        if (changed)
        {
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
            Debug.Log("[ElectricityClearEffect] 볼륨 업데이트 완료: Beep=1.0, Hum=0.7\n" +
                      "씬을 저장(Ctrl+S)해야 다음 실행에도 유지됩니다.", this);
        }
    }
#endif
}
