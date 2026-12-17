using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerVehicleInput : MonoBehaviour
{
    IVehicleController vehicle;

    /// <summary>現在有幾台車在給玩家開（GamepadNav：開車時不操作選單）。</summary>
    public static int ActiveCount { get; private set; }
    void OnEnable() { ActiveCount++; }
    void OnDisable() { ActiveCount = Mathf.Max(0, ActiveCount - 1); }

    void Update()
    {
        if (vehicle == null) vehicle = GetComponent<IVehicleController>();
        if (vehicle == null) return;

        // 鍵盤 WASD／方向鍵，手把 RT 油門、LT 倒車、左搖桿轉向（GameInput）
        float throttle = GameInput.Throttle;
        float back = GameInput.Reverse;
        float steer = GameInput.Steer;
        float brake = GameInput.Brake;
        bool handbrake = GameInput.Handbrake;

        // 街機搖桿：搓 ↓↘→＋攻擊鍵 → 波動拳；＋兩個攻擊鍵一起按 → OD 波動拳（開車照常，方向盤跟一般的一樣）
        var drv = vehicle as VehicleDriver;
        if (drv != null && drv.hadouken)
        {
            if (motion == null) motion = new HadoukenMotion();
            var shot = motion.Update();
            if (shot != HadoukenMotion.Shot.None) Hadouken.Fire(drv, shot == HadoukenMotion.Shot.OD);   // OD：兩個攻擊鍵一起按
        }

        if (back > 0f)
        {
            if (ForwardSpeed() > 1f) brake = Mathf.Max(brake, back);   // 還在往前衝，S／LT 先當煞車
            else throttle = -back;
        }

        vehicle.SetInput(throttle, steer, brake, handbrake);
    }

    HadoukenMotion motion;

    float ForwardSpeed()
    {
        Transform t = vehicle.VehicleTransform;
        if (t == null) return 0f;
        Rigidbody rb = t.GetComponent<Rigidbody>();
        return rb == null ? 0f : Vector3.Dot(rb.linearVelocity, t.forward);
    }
}