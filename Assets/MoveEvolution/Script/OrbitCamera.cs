using UnityEngine;
using UnityEngine.InputSystem;

public class OrbitCamera : MonoBehaviour
{
    public Transform followTarget;      // 試駕時由 GridBuilder 自動設定
    public Vector3 center = new Vector3(0, 1, 0);
    public float distance = 11f;
    public float minDistance = 3f;
    public float maxDistance = 30f;
    public float rotateSpeed = 0.2f;
    public float zoomSpeed = 1f;
    [Tooltip("開啟後鏡頭會慢慢轉到車子後方（城市實測用）")]
    public bool chase = false;
    public float chaseSpeed = 2.5f;

    float yaw, pitch;

    void Start()
    {
        Vector3 a = transform.eulerAngles;
        yaw = a.y;
        pitch = a.x > 180f ? a.x - 360f : a.x;
    }

    void LateUpdate()
    {
        var mouse = Mouse.current;
        var kb = Keyboard.current;
        if (mouse == null) return;

        bool altLeft = kb != null && kb.leftAltKey.isPressed && mouse.leftButton.isPressed;
        bool dragging = mouse.middleButton.isPressed || altLeft;
        if (dragging)
        {
            Vector2 d = mouse.delta.ReadValue();
            yaw += d.x * rotateSpeed;
            pitch = Mathf.Clamp(pitch - d.y * rotateSpeed, 5f, 85f);
        }
        else if (chase && followTarget != null)
        {
            Vector3 f = followTarget.forward; f.y = 0f;
            if (f.sqrMagnitude > 1e-4f)
                yaw = Mathf.LerpAngle(yaw, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 1f - Mathf.Exp(-chaseSpeed * Time.deltaTime));
        }

        float scroll = mouse.scroll.ReadValue().y;
        if (Mathf.Abs(scroll) > 0.01f)
            distance = Mathf.Clamp(distance - Mathf.Sign(scroll) * zoomSpeed, minDistance, maxDistance);

        Vector3 c = followTarget != null ? followTarget.position + Vector3.up * 0.5f : center;
        transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        transform.position = c - transform.forward * distance;
    }
}