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

        // 街機搖桿：按左／右的那一下車頭轉 90 度、按下（倒車鍵）的那一下迴轉 180 度；不倒車、方向盤不轉
        var drv = vehicle as VehicleDriver;
        if (drv != null && drv.arcadeSteer)
        {
            int dir = steer > 0.5f ? 1 : steer < -0.5f ? -1 : 0;
            if (dir != 0 && dir != lastArcadeDir) drv.ArcadeTurn(90f * dir);
            lastArcadeDir = dir;
            bool down = back > 0.5f;
            if (down && !lastArcadeDown) drv.ArcadeTurn(180f);
            lastArcadeDown = down;
            vehicle.SetInput(throttle, 0f, brake, handbrake);
            return;
        }

        if (back > 0f)
        {
            if (ForwardSpeed() > 1f) brake = Mathf.Max(brake, back);   // 還在往前衝，S／LT 先當煞車
            else throttle = -back;
        }

        vehicle.SetInput(throttle, steer, brake, handbrake);
    }

    int lastArcadeDir;
    bool lastArcadeDown;

    float ForwardSpeed()
    {
        Transform t = vehicle.VehicleTransform;
        if (t == null) return 0f;
        Rigidbody rb = t.GetComponent<Rigidbody>();
        return rb == null ? 0f : Vector3.Dot(rb.linearVelocity, t.forward);
    }
}