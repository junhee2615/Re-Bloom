using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>태양광의 HDR Additive 출력을 불규칙한 그루터기 실루엣에 적용한다.</summary>
public sealed class StumpEmissionOutline : MonoBehaviour
{
    [SerializeField] private Renderer[] targets;
    [SerializeField] private Material fillTemplate;
    [SerializeField] private Material maskTemplate;
    [SerializeField] private Volume successBloom;
    private Material fill, mask;
    private bool visible;
    public bool IsGlowing => visible;
    private static readonly HashSet<StumpEmissionOutline> active = new HashSet<StumpEmissionOutline>();
    private static readonly Dictionary<UniversalAdditionalCameraData, bool> cameras = new Dictionary<UniversalAdditionalCameraData, bool>();
    private static float nextCameraCheck;

    public void Apply(bool show, Color hdr, float width)
    {
        if (show && fill == null && fillTemplate != null && maskTemplate != null)
        {
            fill = new Material(fillTemplate);
            mask = new Material(maskTemplate);
            mask.SetFloat("_ZTest", (float)CompareFunction.LessEqual);
        }
        if (show && fill == null) return;
        if (show != visible)
        {
            visible = show;
            foreach (Renderer renderer in targets)
            {
                if (renderer == null) continue;
                var materials = new List<Material>(renderer.sharedMaterials);
                if (show) { materials.Add(mask); materials.Add(fill); }
                else { materials.Remove(mask); materials.Remove(fill); }
                renderer.sharedMaterials = materials.ToArray();
            }
            if (show) active.Add(this); else active.Remove(this);
        }
        if (show)
        {
            fill.SetColor("_OutlineColor", hdr);
            fill.SetFloat("_OutlineWidth", width);
            if (successBloom != null) successBloom.enabled = true;
            EnsurePlayerBloom();
        }
        else RestoreBloomIfUnused();
    }

    private static void EnsurePlayerBloom()
    {
        Camera camera = null;
        var player = NetworkPlayer.LocalInstance;
        HardwareRig rig = player != null ? player.HardwareRig : Object.FindFirstObjectByType<HardwareRig>();
        if (rig != null && rig.headTransform != null) camera = rig.headTransform.GetComponentInChildren<Camera>(true);
        if (camera == null) camera = Camera.main;
        if (camera == null) return;
        var data = camera.GetComponent<UniversalAdditionalCameraData>();
        if (data == null) return;
        if (!cameras.ContainsKey(data)) cameras.Add(data, data.renderPostProcessing);
        data.renderPostProcessing = true;
    }

    private void LateUpdate()
    {
        if (!visible || Time.unscaledTime < nextCameraCheck) return;
        nextCameraCheck = Time.unscaledTime + .5f;
        EnsurePlayerBloom();
    }

    private static void RestoreBloomIfUnused()
    {
        if (active.Count != 0) return;
        foreach (var pair in cameras) if (pair.Key != null) pair.Key.renderPostProcessing = pair.Value;
        cameras.Clear();
    }

    private void OnDisable()
    {
        Apply(false, Color.black, 0f);
        if (active.Count == 0 && successBloom != null) successBloom.enabled = false;
    }

    private void OnDestroy()
    {
        if (fill != null) Destroy(fill);
        if (mask != null) Destroy(mask);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        active.Clear(); cameras.Clear(); nextCameraCheck = 0f;
    }
}
