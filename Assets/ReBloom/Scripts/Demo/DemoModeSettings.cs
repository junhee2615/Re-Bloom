using UnityEngine;

/// <summary>
/// 시연 모드 설정. Resources/DemoModeSettings 에 하나 두고 DemoMode 가 불러 쓴다.
/// </summary>
[CreateAssetMenu(fileName = "DemoModeSettings", menuName = "ReBloom/Demo Mode Settings")]
public class DemoModeSettings : ScriptableObject
{
    [Tooltip("시연 모드가 켜지거나 꺼질 때 재생할 효과음")]
    public AudioClip toggleClip;

    [Range(0f, 1f)]
    public float toggleVolume = 1f;
}
