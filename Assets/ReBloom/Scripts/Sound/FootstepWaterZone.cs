using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 실제 물 평면(waterSurface) 위에서, 발 밑 지면이 현재 수면 높이 이하일 때만 Water로 판정한다.
/// - waterSurface 오브젝트가 비활성(activeInHierarchy=false)이면 물이 아니다.
/// - waterRenderer가 연결되고 enabled일 때만 물이다(정화로 숨겨진 수면 제외).
/// - 수면 높이는 waterSurface의 현재 월드 Y(미션 중 상승해도 따라감).
/// - XZ 범위는 waterSurface MeshFilter의 로컬 바운즈로 판정한다(회전한 평면도 정확).
/// - 지면이 수면보다 높으면(다리 위, 마른 땅) 물이 아니다.
/// </summary>
public class FootstepWaterZone : MonoBehaviour
{
    private static readonly List<FootstepWaterZone> zones = new List<FootstepWaterZone>();

    [Tooltip("실제 물 평면 Transform. 월드 Y가 수면 높이다.")]
    [SerializeField] private Transform waterSurface;

    [Tooltip("실제 수면 Renderer. 연결되어 있고 enabled일 때만 물로 본다.")]
    [SerializeField] private Renderer waterRenderer;

    [Tooltip("지면이 수면보다 이 값 이하로만 높아도 젖은 것으로 본다(m).")]
    [SerializeField] private float wadeTolerance = 0.05f;

    [Tooltip("수면 아래로 이 깊이보다 깊은 지면은 대상이 아니다(m).")]
    [SerializeField] private float maxDepth = 2f;

    private MeshFilter meshFilter;

    private void OnEnable() { if (!zones.Contains(this)) zones.Add(this); }
    private void OnDisable() { zones.Remove(this); }

    public bool IsWet(Vector3 feet, float groundY)
    {
        if (waterSurface == null || !waterSurface.gameObject.activeInHierarchy) return false;
        if (waterRenderer == null || !waterRenderer.enabled || !waterRenderer.gameObject.activeInHierarchy) return false;

        if (meshFilter == null) meshFilter = waterSurface.GetComponent<MeshFilter>();
        // 잘못 연결된 구역이 씬 전체를 물로 분류하지 않도록 범위가 없으면 제외한다.
        if (meshFilter == null || meshFilter.sharedMesh == null) return false;
        Bounds mb = meshFilter.sharedMesh.bounds;
        Vector3 local = waterSurface.InverseTransformPoint(
            new Vector3(feet.x, waterSurface.position.y, feet.z)) - mb.center;
        if (Mathf.Abs(local.x) > mb.extents.x || Mathf.Abs(local.z) > mb.extents.z) return false;

        float waterY = waterSurface.position.y;
        return groundY <= waterY + wadeTolerance && groundY >= waterY - maxDepth;
    }

    public static bool AnyWet(Vector3 feet, float groundY)
    {
        for (int i = 0; i < zones.Count; i++)
            if (zones[i] != null && zones[i].IsWet(feet, groundY)) return true;
        return false;
    }
}
