using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;

[DefaultExecutionOrder(300)]
public class LocomotionHeightLock : MonoBehaviour
{
    [Header("기능 ON/OFF")]
    [Tooltip("체크하면 직접 이동(Smooth Locomotion) 중 카메라 Y축 높이를 고정합니다.")]
    [SerializeField] private bool enableHeightLock = false;

    [Header("전환 설정")]
    [Tooltip("조이스틱을 놓았을 때 원래 높이로 복귀하는 속도 (높을수록 빠름)")]
    [SerializeField] private float returnSpeed = 5f;

    [Tooltip("왼쪽 조이스틱 입력 감지 임계값")]
    [SerializeField] private float inputThreshold = 0.1f;

    [Tooltip("보정량 최대 크기(m). Camera Offset은 XR Origin이 CharacterController의 높이/중심을 매 프레임 다시 계산하는 데 쓰는 바로 그 Transform이므로, 보정량이 크면 장애물과 겹친 상태에서 캡슐 높이가 갑자기 크게 바뀌어 Overlap Recovery가 플레이어를 위/아래로 튕겨낼 수 있다. 자연스러운 머리 흔들림만 상쇄하도록 작은 값으로 제한한다.")]
    [SerializeField] private float maxCompensation = 0.15f;

    [Tooltip("보정량이 초당 변할 수 있는 최대 크기(m/s). 상한값(maxCompensation)만으로는 한 프레임 안에서 +최대치에서 -최대치로 급변하는 것을 막지 못한다 - 이 값으로 프레임 간 변화 속도 자체를 제한해, Camera Offset(=CharacterController 높이 계산 기준)이 매끄럽게만 움직이게 한다.")]
    [SerializeField] private float maxChangePerSecond = 0.6f;

    [Header("참조 (비워두면 자동 탐색)")]
    [SerializeField] private XROrigin xrOrigin;
    [SerializeField] private Transform cameraOffsetTransform;
    [SerializeField] private Transform mainCameraTransform;

    [Header("디버그 (읽기 전용)")]
    [SerializeField] private bool isLocomotionActive;
    [SerializeField] private float lockedHmdLocalY;
    [SerializeField] private float currentCompensation;

    private bool wasLocomotionActive;
    private bool isCompensating;
    private float savedOffsetY;

    public bool EnableHeightLock
    {
        get => enableHeightLock;
        set => enableHeightLock = value;
    }

    private void OnEnable()
    {
        FindReferences();
    }

    private void FindReferences()
    {
        if (xrOrigin == null)
            xrOrigin = GetComponentInParent<XROrigin>();
        if (xrOrigin == null)
            xrOrigin = GetComponent<XROrigin>();
        if (xrOrigin == null)
            return;

        if (cameraOffsetTransform == null)
        {
            GameObject offsetObj = xrOrigin.CameraFloorOffsetObject;
            if (offsetObj != null)
                cameraOffsetTransform = offsetObj.transform;
        }

        if (mainCameraTransform == null && xrOrigin.Camera != null)
            mainCameraTransform = xrOrigin.Camera.transform;
    }

    private void LateUpdate()
    {
        if (cameraOffsetTransform == null || mainCameraTransform == null || xrOrigin == null)
            return;

        float hmdLocalY = mainCameraTransform.localPosition.y;
        bool joystickActive = ReadLeftJoystick();
        isLocomotionActive = joystickActive;

        if (enableHeightLock && joystickActive)
        {
            if (!wasLocomotionActive)
            {
                savedOffsetY = cameraOffsetTransform.localPosition.y;
                lockedHmdLocalY = hmdLocalY;
                wasLocomotionActive = true;
            }

            float targetCompensation = Mathf.Clamp(lockedHmdLocalY - hmdLocalY, -maxCompensation, maxCompensation);
            currentCompensation = Mathf.MoveTowards(
                currentCompensation, targetCompensation, maxChangePerSecond * Time.deltaTime);
            isCompensating = true;
        }
        else
        {
            wasLocomotionActive = false;

            if (isCompensating)
            {
                currentCompensation = Mathf.Lerp(
                    currentCompensation, 0f, Time.deltaTime * returnSpeed);

                if (Mathf.Abs(currentCompensation) < 0.0005f)
                {
                    currentCompensation = 0f;
                    isCompensating = false;

                    Vector3 pos = cameraOffsetTransform.localPosition;
                    pos.y = savedOffsetY;
                    cameraOffsetTransform.localPosition = pos;
                    return;
                }
            }
        }

        if (isCompensating)
        {
            Vector3 pos = cameraOffsetTransform.localPosition;
            pos.y = savedOffsetY + currentCompensation;
            cameraOffsetTransform.localPosition = pos;
        }
    }

    private bool ReadLeftJoystick()
    {
        InputDevice leftHand = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if (leftHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 axis))
            return axis.magnitude > inputThreshold;
        return false;
    }

    private void OnDisable()
    {
        if (isCompensating && cameraOffsetTransform != null)
        {
            Vector3 pos = cameraOffsetTransform.localPosition;
            pos.y = savedOffsetY;
            cameraOffsetTransform.localPosition = pos;
        }

        currentCompensation = 0f;
        wasLocomotionActive = false;
        isCompensating = false;
    }
}
