using UnityEngine;

/// <summary>
/// 使用 WASD、方向鍵與升降鍵控制攝影機在場景中的移動。
/// </summary>
public class CameraController : MonoBehaviour
{
    [Header("Movement")]
    [SerializeField, Tooltip("一般移動速度")]
    private float moveSpeed = 5f;

    [SerializeField, Tooltip("按住 Shift 時的移動速度倍率")]
    private float sprintMultiplier = 2f;

    [SerializeField, Tooltip("移動平滑時間")]
    private float smoothTime = 0.08f;

    [SerializeField, Tooltip("水平移動時是否保持攝影機的 Y 座標")]
    private bool moveOnXZPlane = true;

    [Header("Keys")]
    [SerializeField] private KeyCode sprintKey = KeyCode.LeftShift;
    [SerializeField] private KeyCode moveUpKey = KeyCode.E;
    [SerializeField] private KeyCode moveDownKey = KeyCode.Q;

    private Vector3 currentVelocity;

    private void Update()
    {
        float horizontal = GetAxis(
            KeyCode.A,
            KeyCode.D,
            KeyCode.LeftArrow,
            KeyCode.RightArrow);

        float forward = GetAxis(
            KeyCode.S,
            KeyCode.W,
            KeyCode.DownArrow,
            KeyCode.UpArrow);

        float elevation = 0f;
        if (Input.GetKey(moveUpKey))
            elevation += 1f;
        if (Input.GetKey(moveDownKey))
            elevation -= 1f;

        Vector3 moveDirection = transform.right * horizontal
                              + transform.forward * forward
                              + transform.up * elevation;

        if (moveOnXZPlane)
        {
            moveDirection.y = elevation;
        }

        if (moveDirection.sqrMagnitude > 1f)
            moveDirection.Normalize();

        float speed = moveSpeed;
        if (Input.GetKey(sprintKey))
            speed *= sprintMultiplier;

        Vector3 targetPosition = transform.position + moveDirection * speed * Time.deltaTime;
        transform.position = Vector3.SmoothDamp(
            transform.position,
            targetPosition,
            ref currentVelocity,
            smoothTime,
            Mathf.Infinity,
            Time.deltaTime);
    }

    /// <summary>
    /// 讀取成對按鍵的軸向輸入。
    /// </summary>
    private static float GetAxis(
        KeyCode negativePrimary,
        KeyCode positivePrimary,
        KeyCode negativeAlternative,
        KeyCode positiveAlternative)
    {
        float value = 0f;

        if (Input.GetKey(negativePrimary) || Input.GetKey(negativeAlternative))
            value -= 1f;
        if (Input.GetKey(positivePrimary) || Input.GetKey(positiveAlternative))
            value += 1f;

        return value;
    }
}
