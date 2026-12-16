using UnityEngine;

namespace ReBloom.Cutscenes
{
    /// <summary>
    /// VR 컷씬 시작 시 실제 HMD의 XR Origin 기준 로컬 수평(Yaw) 방향을 한 번 캡처하고,
    /// 그 값을 재생 내내 그대로 유지해 각 샷의 의도된 Yaw를 "HMD가 바라보던 방향 = 샷 정면"이
    /// 되도록 보정한다. 반드시 hmd의 로컬 Yaw(XR Origin 기준)를 써야 한다 — hmd의 월드 Yaw를
    /// 쓰면 XR Origin이 이미 0도가 아닌 다른 방향으로 회전해 있던 경우(예: 직전 로코모션/다른
    /// 컷씬으로 Origin이 돌아간 뒤) 보정이 그 차이만큼 어긋난다.
    /// Pitch/Roll은 다루지 않으며, 캐릭터 몸통의 forward는 참조하지 않는다.
    /// 로컬 연출 전용이며 네트워크 상태에는 관여하지 않는다.
    /// </summary>
    public sealed class HmdYawAlignment
    {
        // 거의 수직(위/아래)을 보고 있어 수평 성분이 불안정한 경우를 거르는 임계값.
        // forward.sqrMagnitude < 이 값이면 ProjectOnPlane 결과가 노이즈에 가깝다고 본다.
        private const float MinHorizontalSqrMagnitude = 0.0025f; // 수평 성분 비율 약 5% 미만 제외

        // 세션 내 마지막으로 유효했던 HMD 로컬 수평 방향. 플레이어가 수직을 보고 있어도
        // 새 컷씬이 안전한 기준 방향을 쓸 수 있도록 Play()를 넘어 유지한다.
        private static float lastValidLocalYaw;
        private static bool hasLastValidYaw;

        private float capturedLocalYaw;
        private bool captured;

        /// <summary>컷씬 재생 시작 직전, 정확히 한 번 호출한다. HMD가 없으면 보정을 비활성화한다.</summary>
        public void Capture(Transform hmd)
        {
            captured = false;
            if (hmd == null) return;
            // hmd.localRotation: XR Origin(의 바로 아래 Camera Offset) 기준 로컬 회전.
            // XR Origin의 현재 월드 Yaw와 무관하게 HMD가 실제로 향한 "물리적" 방향을 얻는다.
            if (TryGetHorizontalYaw(hmd.localRotation, out float yaw))
            {
                lastValidLocalYaw = yaw;
                hasLastValidYaw = true;
            }
            else
            {
                // 거의 수직으로 보고 있다: 마지막 유효 기록, 없으면 안전한 기본값(0도)을 쓴다.
                yaw = hasLastValidYaw ? lastValidLocalYaw : 0f;
            }
            capturedLocalYaw = yaw;
            captured = true;
        }

        /// <summary>컷씬이 재생되지 않을 때 상태를 비워 다음 재생이 항상 새로 캡처하도록 한다.</summary>
        public void Reset() => captured = false;

        public bool HasCapture => captured;

        /// <summary>
        /// 샷이 의도한 Yaw(도)를 HMD 기준으로 보정한 XR Origin Yaw 회전을 반환한다.
        /// 결과: (origin.yaw + hmd의 origin 기준 로컬 Yaw) == desiredShotYawDegrees.
        /// </summary>
        public Quaternion AlignOriginYaw(float desiredShotYawDegrees)
        {
            float offset = captured ? capturedLocalYaw : 0f;
            return Quaternion.Euler(0f, desiredShotYawDegrees - offset, 0f);
        }

        /// <summary>샷 회전에서 Yaw만 추출해 보정한다. Pitch/Roll은 무시한다.</summary>
        public Quaternion AlignOriginYaw(Quaternion desiredShotRotation)
        {
            if (!TryGetHorizontalYaw(desiredShotRotation, out float shotYaw))
                return AlignOriginYaw(0f);
            return AlignOriginYaw(shotYaw);
        }

        private static bool TryGetHorizontalYaw(Quaternion rotation, out float yawDegrees)
        {
            Vector3 forward = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up);
            if (forward.sqrMagnitude < MinHorizontalSqrMagnitude) { yawDegrees = 0f; return false; }
            yawDegrees = Quaternion.LookRotation(forward.normalized, Vector3.up).eulerAngles.y;
            return true;
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            hasLastValidYaw = false;
            lastValidLocalYaw = 0f;
        }
    }
}
