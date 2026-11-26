using UnityEngine;

/// <summary>
/// Lobby 씬에 붙여 두는 시연 모드 토글. F9 를 누를 때마다 DemoMode.Requested 를 뒤집는다.
/// Host PC 에서 누른 값만 Stage2 에서 쓰인다.
/// </summary>
public class DemoModeLobbyToggle : MonoBehaviour
{
    private void Update()
    {
        if (!DemoMode.TogglePressed())
            return;

        DemoMode.Requested = !DemoMode.Requested;
        DemoMode.PlayToggleSound();
        Debug.Log($"[DemoMode] Lobby 에서 시연 모드 {(DemoMode.Requested ? "ON" : "OFF")}");
    }
}
