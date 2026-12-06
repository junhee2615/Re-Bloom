using UnityEngine;

/// <summary>Local particles driven by the existing discovery and mission state.</summary>
public sealed class RootMissionSparkle : MonoBehaviour
{
    [SerializeField] private RootMissionManager manager;
    [SerializeField, Min(0)] private int activationIndex;
    [SerializeField] private RootDiscoveryCutscene cutscene;
    [SerializeField] private ParticleSystem particles;
    [SerializeField] private Color color = new Color(.25f, .9f, .12f, .8f);
    [SerializeField, Min(0f)] private float emissionIntensity = 2f;
    [SerializeField, Min(.001f)] private float particleSize = .085f;
    [SerializeField, Min(0f)] private float emissionRate = 22f;
    [SerializeField, Min(.1f)] private float lifetime = 1.8f;
    [SerializeField, Min(0f)] private float riseSpeed = .22f;
    [SerializeField] private Vector3 emissionRange = new Vector3(2f, .18f, 1.5f);
    private bool revealed, emitting;

    public bool IsEmitting => emitting;

    private void Awake()
    {
        Configure();
        if (particles != null) particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    private void OnEnable()
    {
        if (activationIndex == 0 && cutscene != null) cutscene.TravelFinished += Reveal;
    }

    private void OnDisable()
    {
        if (activationIndex == 0 && cutscene != null) cutscene.TravelFinished -= Reveal;
        SetEmission(false);
    }

    public void Reveal() { if (activationIndex == 0) revealed = true; Refresh(); }

    private void Update() => Refresh();

    private void Refresh()
    {
        RootActivation root = manager != null ? manager.GetActivationRoot(activationIndex) : null;
        if (root == null) { SetEmission(false); return; }
        RootMissionNet net = RootMissionNet.Instance;
        bool started = root.MissionStarted || root.IsActivated ||
            (net != null && (net.HasStarted(activationIndex) || net.ActiveIndex > activationIndex));
        bool ready = activationIndex == 0
            ? revealed || manager.FirstRootGuideReady
            : manager.CanStartRootMission && root.IsRunning && (net == null || net.ActiveIndex == activationIndex);
        SetEmission(ready && !started);
    }

    private void SetEmission(bool value)
    {
        if (emitting == value || particles == null) return;
        emitting = value;
        if (value) particles.Play(true);
        else particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    [ContextMenu("Apply Sparkle Settings")]
    public void Configure()
    {
        if (particles == null) return;
        var main = particles.main;
        main.loop = true; main.playOnAwake = false; main.maxParticles = 80;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime * .7f, lifetime);
        main.startSize = new ParticleSystem.MinMaxCurve(particleSize * .5f, particleSize);
        main.startSpeed = 0f;
        // Particle vertex colors are Color32; put HDR intensity on the renderer instead.
        var properties = new MaterialPropertyBlock();
        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        renderer.GetPropertyBlock(properties);
        properties.SetColor("_BaseColor", new Color(emissionIntensity, emissionIntensity, emissionIntensity, 1f));
        renderer.SetPropertyBlock(properties);
        Color green = color;
        Color gold = new Color(1f, .78f, .25f, color.a);
        var palette = new Gradient();
        palette.SetKeys(new[] { new GradientColorKey(green, 0f), new GradientColorKey(green, .85f), new GradientColorKey(gold, 1f) },
            new[] { new GradientAlphaKey(color.a, 0f), new GradientAlphaKey(color.a, 1f) });
        var startColor = new ParticleSystem.MinMaxGradient(palette);
        startColor.mode = ParticleSystemGradientMode.RandomColor;
        main.startColor = startColor;
        var emission = particles.emission; emission.rateOverTime = emissionRate;
        var shape = particles.shape; shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.BoxShell; shape.scale = emissionRange;
        var velocity = particles.velocityOverLifetime; velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = 0f; velocity.y = riseSpeed; velocity.z = 0f;
        var fade = particles.colorOverLifetime; fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .25f), new GradientAlphaKey(.6f, .65f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;
        var size = particles.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, .4f), new Keyframe(.2f, 1f), new Keyframe(.7f, .8f), new Keyframe(1f, 0f)));
    }

    private void OnValidate() { if (!Application.isPlaying) Configure(); }
}
