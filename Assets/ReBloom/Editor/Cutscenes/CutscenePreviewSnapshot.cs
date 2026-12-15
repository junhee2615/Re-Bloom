using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ReBloom.Cutscenes;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ReBloom.EditorTools.Cutscenes
{
    // A Play-mode rollback, not a scene save/Undo operation. Assets are restored in memory too.
    internal sealed class CutscenePreviewSnapshot
    {
        const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        readonly Scene scene;
        readonly HashSet<int> objectIds = new HashSet<int>();
        readonly HashSet<int> componentIds = new HashSet<int>();
        readonly HashSet<int> resourceIds = new HashSet<int>();
        readonly List<(Transform t, Transform parent, Vector3 p, Quaternion r, Vector3 s, bool active)> transforms = new List<(Transform, Transform, Vector3, Quaternion, Vector3, bool)>();
        readonly List<(Behaviour b, bool enabled)> behaviours = new List<(Behaviour, bool)>();
        readonly List<(Renderer r, Material[] mats, MaterialPropertyBlock block, MaterialPropertyBlock[] slots, bool enabled)> renderers = new List<(Renderer, Material[], MaterialPropertyBlock, MaterialPropertyBlock[], bool)>();
        readonly List<(Object o, string json)> native = new List<(Object, string)>();
        readonly List<(Object o, string json, bool dirty)> assets = new List<(Object, string, bool)>();
        readonly List<(object target, FieldInfo field, object value)> fields = new List<(object, FieldInfo, object)>();
        readonly List<Action> collections = new List<Action>();
        readonly HashSet<object> visited = new HashSet<object>(new ReferenceComparer());
        readonly List<(AudioSource a, AudioClip clip, float volume, float pitch, int samples, bool playing, bool loop)> audio = new List<(AudioSource, AudioClip, float, float, int, bool, bool)>();
        readonly List<(ParticleSystem ps, ParticleSystem.Particle[] particles, float time, bool playing, bool paused, uint seed, bool auto)> particles = new List<(ParticleSystem, ParticleSystem.Particle[], float, bool, bool, uint, bool)>();
        readonly List<(Animator a, RuntimeAnimatorController controller, bool enabled, bool events, AnimatorStateInfo[] states, object[] parameters)> animators = new List<(Animator, RuntimeAnimatorController, bool, bool, AnimatorStateInfo[], object[])>();
        readonly List<(Rigidbody b, Vector3 p, Quaternion r, Vector3 velocity, Vector3 angular, bool sleeping)> bodies = new List<(Rigidbody, Vector3, Quaternion, Vector3, Vector3, bool)>();
        readonly List<(PropertyInfo p, object value)> settings = new List<(PropertyInfo, object)>();
        readonly List<MonoBehaviour> scripts = new List<MonoBehaviour>();
        readonly HashSet<MonoBehaviour> affected;
        readonly List<(PlayableDirector director, double time, PlayState state)> directors = new List<(PlayableDirector, double, PlayState)>();
        public int TransformCount => transforms.Count;
        public int LastTransformDifferences { get; private set; }
        public int LastEnvironmentDifferences { get; private set; }
        public readonly List<string> Errors = new List<string>();

        internal static IEnumerable<Component> Components(Scene s) => s.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<Component>(true)).Where(x => x != null);
        public CutscenePreviewSnapshot(Scene s, IEnumerable<MonoBehaviour> touched)
        {
            scene = s;
            affected = new HashSet<MonoBehaviour>(touched);
            foreach (var o in Resources.FindObjectsOfTypeAll<Material>().Cast<Object>().Concat(Resources.FindObjectsOfTypeAll<RenderTexture>())
                .Concat(Resources.FindObjectsOfTypeAll<Mesh>()).Concat(Resources.FindObjectsOfTypeAll<Texture2D>())) resourceIds.Add(o.GetInstanceID());
            foreach (var p in typeof(RenderSettings).GetProperties(BindingFlags.Public | BindingFlags.Static))
                if (p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && !Attribute.IsDefined(p, typeof(ObsoleteAttribute)))
                    settings.Add((p, p.GetValue(null)));
            foreach (var c in Components(s))
            {
                componentIds.Add(c.GetInstanceID()); objectIds.Add(c.gameObject.GetInstanceID());
                if (c is Transform t) transforms.Add((t, t.parent, t.localPosition, t.localRotation, t.localScale, t.gameObject.activeSelf));
                if (c is Behaviour b) behaviours.Add((b, b.enabled));
                if (c is MonoBehaviour script && c.GetType().Assembly == typeof(CutsceneManager).Assembly)
                { scripts.Add(script); CaptureGraph(script, 0); }
                if (c is Camera || c is Light || c is Canvas || c is CanvasGroup || c is AudioSource || c is UniversalAdditionalCameraData || c is ParticleSystem ||
                    c.GetType().Namespace == "Unity.Cinemachine" || c.GetType().Namespace == "UnityEngine.Animations.Rigging" || c is Volume)
                    native.Add((c, EditorJsonUtility.ToJson(c)));
                if (c is Renderer renderer)
                {
                    var mats = renderer.sharedMaterials; var block = new MaterialPropertyBlock(); renderer.GetPropertyBlock(block);
                    var slots = new MaterialPropertyBlock[mats.Length];
                    for (int i = 0; i < slots.Length; i++) { slots[i] = new MaterialPropertyBlock(); renderer.GetPropertyBlock(slots[i], i); }
                    renderers.Add((renderer, mats, block, slots, renderer.enabled));
                }
                if (c is AudioSource source) audio.Add((source, source.clip, source.volume, source.pitch,
                    source.clip != null ? source.timeSamples : 0, source.isPlaying, source.loop));
                if (c is ParticleSystem ps)
                {
                    var data = new ParticleSystem.Particle[ps.particleCount]; ps.GetParticles(data);
                    particles.Add((ps, data, ps.time, ps.isPlaying, ps.isPaused, ps.randomSeed, ps.useAutoRandomSeed));
                }
                if (c is Animator animator)
                {
                    bool initialized = animator.isInitialized && animator.runtimeAnimatorController != null;
                    var states = initialized ? Enumerable.Range(0, animator.layerCount).Select(animator.GetCurrentAnimatorStateInfo).ToArray() : Array.Empty<AnimatorStateInfo>();
                    var values = (initialized ? animator.parameters : Array.Empty<AnimatorControllerParameter>()).Select(p => p.type == AnimatorControllerParameterType.Float ? (object)animator.GetFloat(p.nameHash) :
                        p.type == AnimatorControllerParameterType.Int ? animator.GetInteger(p.nameHash) : p.type == AnimatorControllerParameterType.Bool ? (object)animator.GetBool(p.nameHash) : false).ToArray();
                    animators.Add((animator, animator.runtimeAnimatorController, animator.enabled, animator.fireEvents, states, values));
                }
                if (c is Rigidbody body) bodies.Add((body, body.position, body.rotation, body.linearVelocity, body.angularVelocity, body.IsSleeping()));
                if (c is PlayableDirector director) directors.Add((director, director.time, director.state));
            }
            // Native routines may alter shared fog/volume assets or cached materials. No SaveAssets is used here.
            var referencedMaterials = new HashSet<Object>(renderers.SelectMany(v => v.mats).Cast<Object>());
            if (RenderSettings.skybox != null) referencedMaterials.Add(RenderSettings.skybox);
            foreach (var field in fields) if (field.value is Material material) referencedMaterials.Add(material);
            // Terrain owns disposable hidden detail-material caches. They are regenerated by Unity,
            // not scene assets or preview-owned materials; serializing them invalidates that cache.
            foreach (var asset in Resources.FindObjectsOfTypeAll<Material>().Where(m => EditorUtility.IsPersistent(m) || referencedMaterials.Contains(m)).Cast<Object>()
                .Concat(Resources.FindObjectsOfTypeAll<VolumeComponent>()).Concat(Resources.FindObjectsOfTypeAll<ScriptableRendererFeature>()).Distinct())
                assets.Add((asset, EditorJsonUtility.ToJson(asset), EditorUtility.IsDirty(asset)));
        }
        void CaptureGraph(object obj, int depth)
        {
            if (obj == null || depth > 7 || !visited.Add(obj)) return;
            var type = obj.GetType();
            if (obj is IList list)
            {
                object[] copy = list.Cast<object>().ToArray();
                collections.Add(() => { if (list.IsReadOnly) return; if (!list.IsFixedSize) list.Clear(); for (int i = 0; i < copy.Length; i++) { if (list.IsFixedSize) list[i] = copy[i]; else list.Add(copy[i]); } });
                foreach (var v in copy) if (!(v is Object)) CaptureGraph(v, depth + 1);
                return;
            }
            if (obj is IDictionary dict)
            {
                var copy = new List<DictionaryEntry>(); var iterator = dict.GetEnumerator();
                while (iterator.MoveNext()) copy.Add(iterator.Entry);
                collections.Add(() => { if (dict.IsReadOnly) return; dict.Clear(); foreach (var v in copy) dict.Add(v.Key, v.Value); });
                foreach (var v in copy) if (!(v.Value is Object)) CaptureGraph(v.Value, depth + 1);
                return;
            }
            if (type.Assembly != typeof(CutsceneManager).Assembly) return;
            for (var t = type; t != null && t.Assembly == typeof(CutsceneManager).Assembly; t = t.BaseType)
            foreach (var f in t.GetFields(InstanceFields))
            {
                if (f.IsLiteral || f.FieldType.IsPointer) continue;
                object value = f.GetValue(obj);
                if (!f.IsInitOnly) fields.Add((obj, f, value));
                if (value != null && !(value is Object) && !f.FieldType.IsValueType && !(value is string) && !(value is Delegate)) CaptureGraph(value, depth + 1);
            }
        }
        void Safe(Action action, string label)
        { try { action(); } catch (Exception ex) { Errors.Add(label + ": " + ex.GetBaseException().Message); } }

        public void Restore()
        {
            var owned = new HashSet<Object>(); var seen = new HashSet<object>(new ReferenceComparer());
            foreach (var script in scripts.Where(x => x != null)) CollectNewResources(script, owned, seen, 0);
            // Stop graphs before coroutines: stopped callbacks may start a final fade coroutine.
            foreach (var d in directors) if (d.director != null && (d.director.state == PlayState.Playing || Math.Abs(d.director.time - d.time) > .00001))
                Safe(() => d.director.Stop(), "Director.Stop");
            foreach (var v in fields)
                if (v.target is MonoBehaviour script && v.field.FieldType == typeof(Coroutine) && !ReferenceEquals(v.field.GetValue(script), v.value)) affected.Add(script);
            foreach (var script in affected) if (script != null) script.StopAllCoroutines();
            foreach (var p in particles) if (p.ps != null) p.ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            foreach (var a in audio) if (a.a != null) a.a.Stop();
            foreach (var script in scripts.Where(x => x != null))
            {
                foreach (var f in script.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    if (f.FieldType == typeof(ResonanceCutsceneOverride)) Safe(() => (f.GetValue(script) as ResonanceCutsceneOverride)?.Restore(), "Resonance.Restore");
            }
            // Protect pre-existing children if an effect temporarily parented them under a new object.
            foreach (var v in transforms) if (v.t != null && v.t.parent != v.parent) v.t.SetParent(v.parent, false);
            var created = Components(scene).Select(c => c.gameObject).Distinct().Where(x => !objectIds.Contains(x.GetInstanceID())).ToArray();
            var createdIds = new HashSet<int>(created.Select(x => x.GetInstanceID()));
            foreach (var go in created) if (go != null && (go.transform.parent == null || !createdIds.Contains(go.transform.parent.gameObject.GetInstanceID()))) Object.DestroyImmediate(go);
            foreach (var c in Components(scene).Reverse().ToArray())
                if (!(c is Transform) && !componentIds.Contains(c.GetInstanceID())) Safe(() => Object.DestroyImmediate(c), "Remove Preview component");
            foreach (var v in native) if (v.o != null) Safe(() => EditorJsonUtility.FromJsonOverwrite(v.json, v.o), v.o.name);
            foreach (var v in renderers) if (v.r != null)
            {
                v.r.sharedMaterials = v.mats; v.r.enabled = v.enabled; v.r.SetPropertyBlock(v.block);
                for (int i = 0; i < v.slots.Length; i++) v.r.SetPropertyBlock(v.slots[i], i);
            }
            foreach (var v in assets) if (v.o != null) Safe(() =>
            {
                if (EditorJsonUtility.ToJson(v.o) != v.json) EditorJsonUtility.FromJsonOverwrite(v.json, v.o);
                if (!v.dirty) EditorUtility.ClearDirty(v.o);
            }, "Restore asset " + v.o.name);
            foreach (var v in settings) Safe(() => v.p.SetValue(null, v.value), "RenderSettings." + v.p.Name);
            foreach (var v in bodies) if (v.b != null)
            { v.b.position = v.p; v.b.rotation = v.r; if (!v.b.isKinematic) { v.b.linearVelocity = v.velocity; v.b.angularVelocity = v.angular; } if (v.sleeping) v.b.Sleep(); }
            foreach (var v in transforms) if (v.t != null && v.t.gameObject.activeSelf != v.active) v.t.gameObject.SetActive(v.active);
            foreach (var v in behaviours) if (v.b != null && v.b.enabled != v.enabled) v.b.enabled = v.enabled;
            // Restore local control flags/caches after lifecycle callbacks, not before them.
            foreach (var v in fields) if (!(v.target is Object o) || o != null) Safe(() => v.field.SetValue(v.target, v.value), v.field.Name);
            foreach (var restore in collections) Safe(restore, "Collection");
            foreach (var v in animators) if (v.a != null) Safe(() =>
            {
                v.a.fireEvents = false; v.a.runtimeAnimatorController = v.controller;
                if (v.controller != null && v.a.isActiveAndEnabled)
                {
                    for (int i = 0; i < v.states.Length; i++) if (v.states[i].fullPathHash != 0) v.a.Play(v.states[i].fullPathHash, i, v.states[i].normalizedTime);
                    var ps = v.parameters.Length > 0 ? v.a.parameters : Array.Empty<AnimatorControllerParameter>();
                    for (int i = 0; i < Math.Min(ps.Length, v.parameters.Length); i++)
                        if (ps[i].type == AnimatorControllerParameterType.Float) v.a.SetFloat(ps[i].nameHash, (float)v.parameters[i]);
                        else if (ps[i].type == AnimatorControllerParameterType.Int) v.a.SetInteger(ps[i].nameHash, (int)v.parameters[i]);
                        else if (ps[i].type == AnimatorControllerParameterType.Bool) v.a.SetBool(ps[i].nameHash, (bool)v.parameters[i]);
                    v.a.Update(0);
                }
                v.a.fireEvents = v.events; v.a.enabled = v.enabled;
            }, "Animator");
            foreach (var v in transforms) if (v.t != null) { v.t.localPosition = v.p; v.t.localRotation = v.r; v.t.localScale = v.s; }
            foreach (var v in particles) if (v.ps != null) Safe(() =>
            {
                v.ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                v.ps.useAutoRandomSeed = false; v.ps.randomSeed = v.seed;
                v.ps.useAutoRandomSeed = v.auto;
                v.ps.Simulate(v.time, false, true, true); v.ps.SetParticles(v.particles, v.particles.Length);
                if (v.playing) v.ps.Play(false); else if (v.paused) v.ps.Pause(false); else v.ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }, "ParticleSystem");
            foreach (var v in audio) if (v.a != null) Safe(() =>
            {
                v.a.clip = v.clip; v.a.volume = v.volume; v.a.pitch = v.pitch; v.a.loop = v.loop;
                if (v.clip != null) { v.a.timeSamples = Math.Min(v.samples, Math.Max(0, v.clip.samples - 1)); if (v.playing) v.a.Play(); }
            }, "AudioSource");
            foreach (var v in directors) if (v.director != null)
            { v.director.time = v.time; if (v.state == PlayState.Playing) v.director.Play(); }
            foreach (var o in owned) if (o != null && !EditorUtility.IsPersistent(o)) Safe(() =>
            { if (o is RenderTexture texture) texture.Release(); Object.DestroyImmediate(o); }, "Dispose Preview resource");
            LastTransformDifferences = transforms.Count(v => v.t == null || v.t.parent != v.parent ||
                Vector3.Distance(v.t.localPosition, v.p) > 0.00001f || Quaternion.Angle(v.t.localRotation, v.r) > .01f ||
                Vector3.Distance(v.t.localScale, v.s) > .00001f || v.t.gameObject.activeSelf != v.active);
            LastEnvironmentDifferences = renderers.Count(v => v.r == null || v.r.enabled != v.enabled || !v.r.sharedMaterials.SequenceEqual(v.mats)) +
                assets.Count(v => v.o == null || EditorJsonUtility.ToJson(v.o) != v.json) +
                native.Count(v => v.o is Camera && EditorJsonUtility.ToJson(v.o) != v.json);
        }
        void CollectNewResources(object obj, HashSet<Object> result, HashSet<object> seen, int depth)
        {
            if (obj == null || depth > 7 || !seen.Add(obj)) return;
            if (obj is Object unityObject && unityObject == null) return;
            if (obj is Material || obj is Mesh || obj is RenderTexture || obj is Texture2D)
            { var o = (Object)obj; if (o != null && !resourceIds.Contains(o.GetInstanceID()) && !EditorUtility.IsPersistent(o)) result.Add(o); return; }
            if (obj is Object && !(obj is MonoBehaviour)) return;
            if (obj is IEnumerable sequence && !(obj is string))
            { foreach (var v in sequence) CollectNewResources(v, result, seen, depth + 1); return; }
            var type = obj.GetType();
            if (type.Assembly != typeof(CutsceneManager).Assembly) return;
            foreach (var f in type.GetFields(InstanceFields)) if (!f.FieldType.IsValueType && !(f.GetValue(obj) is Delegate))
                CollectNewResources(f.GetValue(obj), result, seen, depth + 1);
        }
        sealed class ReferenceComparer : IEqualityComparer<object>
        { public new bool Equals(object a, object b) => ReferenceEquals(a, b); public int GetHashCode(object v) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(v); }
    }
}
