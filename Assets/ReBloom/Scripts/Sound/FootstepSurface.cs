using UnityEngine;

public enum FootstepSurfaceType
{
    Dirt,
    Hard,
    Water
}

/// <summary>
/// 발밑 레이가 이 콜라이더(또는 자식 콜라이더)에 닿았을 때 사용할 바닥 재질(Dirt/Hard).
/// 컴포넌트가 없는 바닥은 Dirt로 처리된다. 물은 FootstepWaterZone으로 따로 판정한다.
/// </summary>
public class FootstepSurface : MonoBehaviour
{
    [SerializeField] private FootstepSurfaceType surfaceType = FootstepSurfaceType.Hard;

    public FootstepSurfaceType SurfaceType => surfaceType;
}
