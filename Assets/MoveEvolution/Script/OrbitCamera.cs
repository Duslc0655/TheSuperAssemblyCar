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

    [Header("速度感（開越快視野越廣、車子看起來越小）")]
    public bool speedEffect = true;
    [Tooltip("達到這個時速（km/h）時效果全開")]
    public float fullEffectKmh = 70f;
    [Tooltip("全速時 FOV 比平常多幾度")]
    public float extraFov = 20f;
    [Tooltip("全速時鏡頭再往後拉多遠（距離的比例，0.25 = 多 25%）")]
    public float extraDistanceRatio = 0.2f;
    [Tooltip("加速時變寬的快慢；減速時用一半速度慢慢收回來")]
    public float fovResponse = 2.5f;

    float yaw, pitch;
    float baseFov = -1f;
    float effect;          // 0 = 靜止，1 = 全速（已經平滑過）
    Camera cam;

    void Start()
    {
        Vector3 a = transform.eulerAngles;
        yaw = a.y;
        pitch = a.x > 180f ? a.x - 360f : a.x;
    }

    void OnEnable()
    {
        cam = GetComponent<Camera>();
        if (cam != null) baseFov = cam.fieldOfView;   // 每次重新啟用都以當下的 FOV 當基準（過場結束後會還原）
        effect = 0f;
    }

    void OnDisable()
    {
        // 交給過場運鏡前把 FOV 還原，過場才會拿到正常的 FOV
        if (cam != null && baseFov > 0f) cam.fieldOfView = baseFov;
        effect = 0f;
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

        UpdateSpeedEffect();

        float dist = distance * (1f + extraDistanceRatio * effect);
        Vector3 c = followTarget != null ? followTarget.position + Vector3.up * 0.5f : center;
        transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        transform.position = c - transform.forward * dist;
    }

    void UpdateSpeedEffect()
    {
        float target = 0f;
        if (speedEffect && followTarget != null)
        {
            var rb = followTarget.GetComponentInParent<Rigidbody>();
            if (rb != null)
            {
                // 只看水平速度，掉落、彈跳不算
                Vector3 v = rb.linearVelocity; v.y = 0f;
                float k = Mathf.Clamp01(v.magnitude * 3.6f / Mathf.Max(1f, fullEffectKmh));
                target = k * k * (3f - 2f * k);   // 低速幾乎不變，中高速才明顯
            }
        }
        // 加速時跟得比較快，減速時慢慢收回，不會一放油門畫面就猛縮
        float rate = target > effect ? fovResponse : fovResponse * 0.5f;
        effect = Mathf.Lerp(effect, target, 1f - Mathf.Exp(-rate * Time.deltaTime));

        if (cam != null && baseFov > 0f)
            cam.fieldOfView = Mathf.Clamp(baseFov + extraFov * effect, 1f, 120f);
    }
}
