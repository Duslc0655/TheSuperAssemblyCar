using UnityEngine;

/// <summary>
/// 城市路網上的 AI 駕駛：沿 RoadRoute 行駛（純追蹤轉向）、IDM 跟車、過彎與進路口前先減速、
/// 路口通行權（別的方向有車就在停止線等）。只透過 IVehicleController 控制車子，
/// 所以 NPC 的簡易車和玩家用方塊組的車（VehicleDriver）都能開。
/// 放在車子的根物件上。
/// </summary>
public class RoadDriver : MonoBehaviour
{
    [System.Serializable]
    public struct Profile
    {
        public float wheelbase;
        public float maxSteerDeg;
        public float highSpeedSteerFactor;   // 全速時剩下的轉角比例（方塊車才有，NPC 車 = 1）
        public float accel;                  // m/s^2
        public float brake;                  // m/s^2
        public float maxSpeedKmh;
        public Vector3 size;                 // 寬、高、長
    }

    public Profile profile;
    public float speedFactor = 1f;          // 個性：1 = 開到速限，0.8 = 開得比較慢
    public float speedLimitKmh = 45f;
    [Tooltip("關卡給的暫時速限（施工、學區、快到終點），<= 0 表示沒有")]
    public float externalLimitKmh = 0f;
    public float maxLateralAccel = 3f;      // 過彎容許的側向加速度
    public float comfortDecel = 2f;         // 只是要降到速限時，最多用這麼大的減速（m/s^2），不要急煞
    public float timeHeadway = 1.4f;        // 跟車時距（秒）
    public float minGap = 2.5f;             // 停車時與前車距離（公尺）
    public float senseInterval = 0.1f;
    public float senseRange = 45f;
    public float junctionPatience = 15f;    // 在路口等超過這麼久就硬闖，避免卡死
    public bool debugDraw = false;

    public RoadRoute Route => route;
    public bool WaitingAtJunction { get; private set; }
    public float StuckTime { get; private set; }

    IVehicleController ctrl;
    RoadRoute route;
    RoadNetwork net;
    int targetIndex;
    float senseTimer;
    float gap = float.MaxValue;
    float leaderSpeed;
    float waitTimer;
    readonly System.Collections.Generic.List<int> held = new System.Collections.Generic.List<int>();
    readonly Collider[] buf = new Collider[12];

    // ───────── 建立 ─────────

    public void Init(IVehicleController c, RoadRoute r, int startIndex, Profile p)
    {
        ctrl = c; route = r; net = r.Network; targetIndex = startIndex; profile = p;
        senseTimer = Random.value * senseInterval;
    }

    public static Profile ProfileFor(VehicleSpec s)
    {
        return new Profile
        {
            wheelbase = s.wheelbase, maxSteerDeg = s.maxSteerDeg, highSpeedSteerFactor = 1f,
            accel = s.accel, brake = s.brake, maxSpeedKmh = s.maxSpeedKmh, size = s.size
        };
    }

    // 玩家用方塊組的車：從車體大小和 VehicleDriver 的參數估計
    public static Profile ProfileFor(VehicleDriver d)
    {
        Vector3 size = d.LocalBounds.size;
        if (size.sqrMagnitude < 0.01f) size = new Vector3(2f, 1.5f, 3f);
        return new Profile
        {
            wheelbase = Mathf.Max(1.5f, size.z * 0.7f),
            maxSteerDeg = d.maxSteerAngle,
            highSpeedSteerFactor = d.highSpeedSteerFactor,
            accel = 2.5f,
            brake = 5f,
            maxSpeedKmh = Mathf.Clamp(d.EstimatedMaxSpeedKmh, 5f, 45f),
            size = size
        };
    }

    public static float LateralFor(VehicleKind k)
    {
        switch (k)
        {
            case VehicleKind.Bicycle: return 0.88f;
            case VehicleKind.Motorcycle: return 0.68f;
            default: return 0.5f;
        }
    }

    // ───────── 駕駛 ─────────

    void OnDisable()
    {
        ReleaseAll();
        if (ctrl != null && ctrl.VehicleTransform != null) ctrl.SetInput(0f, 0f, 1f, false);
    }

    void ReleaseAll()
    {
        if (net != null) foreach (int n in held) net.Leave(n, this);
        held.Clear();
    }

    void FixedUpdate()
    {
        if (ctrl == null || route == null) return;
        Transform body = ctrl.VehicleTransform;
        if (body == null || !ctrl.IsOperational) { ReleaseAll(); return; }

        float dt = Time.fixedDeltaTime;
        Vector3 pos = body.position;
        Vector3 fwd = body.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) return;
        fwd.Normalize();
        float v = ForwardSpeed(body);
        float limit = Mathf.Min(profile.maxSpeedKmh, speedLimitKmh);
        if (externalLimitKmh > 0f) limit = Mathf.Min(limit, externalLimitKmh);
        float topMs = Mathf.Max(0.5f, limit / 3.6f * speedFactor);

        // 1) 目標點（前視距離隨速度變大）
        float ld = Mathf.Max(4f, v * 0.9f + 3f);
        for (int k = 0; k < 6; k++)
        {
            Vector3 d = route.Point(targetIndex) - pos; d.y = 0;
            if (d.magnitude < ld || Vector3.Dot(fwd, d) < 0f) targetIndex++;
            else break;
        }
        route.Trim(targetIndex);
        Vector3 to = route.Point(targetIndex) - pos; to.y = 0;
        float dist = Mathf.Max(0.1f, to.magnitude);
        float alpha = Vector3.SignedAngle(fwd, to, Vector3.up) * Mathf.Deg2Rad;

        // 2) 純追蹤轉向（方塊車高速時能轉的角度變小，先除回來）
        float steerDeg = Mathf.Atan(2f * profile.wheelbase * Mathf.Sin(alpha) / dist) * Mathf.Rad2Deg;
        float effMax = profile.maxSteerDeg * Mathf.Lerp(1f, profile.highSpeedSteerFactor, Mathf.Clamp01(Mathf.Abs(v) / Mathf.Max(1f, profile.maxSpeedKmh / 3.6f)));
        float steer = Mathf.Clamp(steerDeg / Mathf.Max(1f, effMax), -1f, 1f);

        // 3) 期望速度：速限、眼前的彎、前方路線上的彎（提早減速）
        float kappaNow = 2f * Mathf.Abs(Mathf.Sin(alpha)) / dist;
        float v0 = Mathf.Min(topMs, Mathf.Sqrt(maxLateralAccel / Mathf.Max(kappaNow, 1e-3f)));
        v0 = Mathf.Min(v0, CurveLimitAhead(pos, v));
        v0 = Mathf.Max(Mathf.Min(2f, topMs), v0);

        // 4) 感測前方的車
        senseTimer -= dt;
        if (senseTimer <= 0f) { senseTimer = senseInterval; Sense(body, v); }
        float g = gap, lv = leaderSpeed;

        // 5) 路口通行權
        float stopGap = JunctionGap(pos, v);
        if (stopGap < g) { g = stopGap; lv = 0f; }

        // 6) IDM
        float aMax = profile.accel;
        float b = profile.brake * 0.6f;
        float free = 1f - Mathf.Pow(Mathf.Max(0f, v) / v0, 4f);
        float inter = 0f;
        if (g < senseRange)
        {
            float dv = v - lv;
            float sStar = minGap + Mathf.Max(0f, v * timeHeadway + v * dv / (2f * Mathf.Sqrt(aMax * b)));
            inter = Mathf.Pow(sStar / Mathf.Max(g, 0.1f), 2f);
        }
        float acc = Mathf.Max(aMax * free, -comfortDecel) - aMax * inter;

        float throttle = acc > 0f ? Mathf.Clamp01(acc / aMax) : 0f;
        float brake = acc < 0f ? Mathf.Clamp01(-acc / profile.brake) : 0f;
        if (g < 0.8f && v < 0.5f) { throttle = 0f; brake = 1f; }
        ctrl.SetInput(throttle, steer, brake, false);

        StuckTime = (Mathf.Abs(v) < 0.4f && !WaitingAtJunction) ? StuckTime + dt : 0f;
    }

    float ForwardSpeed(Transform body)
    {
        var rb = body.GetComponent<Rigidbody>();
        return rb != null ? Vector3.Dot(rb.linearVelocity, body.forward) : 0f;
    }

    // 往前看一段路，算出「為了能用安全速度過前面的彎，現在最多能多快」
    float CurveLimitAhead(Vector3 pos, float v)
    {
        float b = profile.brake * 0.5f;
        float look = Mathf.Max(20f, v * v / (2f * b) + 12f);
        float limit = float.MaxValue;
        float travelled = 0f;
        Vector3 prev = pos;
        Vector3 prevDir = Vector3.zero;
        for (int i = targetIndex; i < targetIndex + 40 && travelled < look; i++)
        {
            Vector3 p = route.Point(i);
            Vector3 seg = p - prev; seg.y = 0f;
            float len = seg.magnitude;
            if (len < 0.2f) continue;
            Vector3 dir = seg / len;
            if (prevDir != Vector3.zero)
            {
                float turn = Vector3.Angle(prevDir, dir) * Mathf.Deg2Rad;
                float kappa = turn / Mathf.Max(len, 1f);
                float vk = Mathf.Sqrt(maxLateralAccel / Mathf.Max(kappa, 1e-3f));
                limit = Mathf.Min(limit, Mathf.Sqrt(vk * vk + 2f * b * travelled));
            }
            travelled += len;
            prev = p; prevDir = dir;
        }
        return limit;
    }

    // 路口：拿得到通行權就過，拿不到就把停止線當成前方的障礙
    float JunctionGap(Vector3 pos, float v)
    {
        WaitingAtJunction = false;

        // 已經離開的路口放掉
        for (int k = held.Count - 1; k >= 0; k--)
        {
            int n = held[k];
            float dn = Flat(net.Node(n).p - pos);
            RoadRoute.Crossing cx;
            bool stillAhead = route.NextCrossing(targetIndex - 2, out cx) && cx.node == n;
            if (!stillAhead && dn > net.Node(n).r + profile.size.z) { net.Leave(n, this); held.RemoveAt(k); }
            else net.KeepAlive(n, this);
        }

        RoadRoute.Crossing c;
        if (!route.NextCrossing(targetIndex - 2, out c)) return float.MaxValue;
        if (held.Contains(c.node)) return float.MaxValue;

        Vector3 stop = route.Point(c.entry);
        float dStop = Flat(stop - pos) - profile.size.z * 0.5f;
        float brakeDist = v * v / (2f * profile.brake * 0.6f) + 6f;
        if (dStop > brakeDist) { waitTimer = 0f; return float.MaxValue; }

        bool force = waitTimer > junctionPatience;
        if (net.TryEnter(c.node, this, c.approach, force))
        {
            held.Add(c.node);
            waitTimer = 0f;
            return float.MaxValue;
        }
        // 已經快壓到停止線、煞不住了就直接進去
        if (dStop < 0.5f && v > 3f)
        {
            net.TryEnter(c.node, this, c.approach, true);
            held.Add(c.node);
            return float.MaxValue;
        }
        WaitingAtJunction = true;
        waitTimer += Time.fixedDeltaTime;
        return Mathf.Max(0f, dStop);
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    // 沿路線往前掃，只把有剛體的東西（車子、方塊車）當成障礙
    void Sense(Transform body, float v)
    {
        gap = float.MaxValue; leaderSpeed = 0f;
        float range = Mathf.Min(senseRange, 8f + Mathf.Max(0f, v) * 3f);
        float step = 2f;
        Vector3 half = new Vector3(profile.size.x * 0.5f + 0.2f, profile.size.y * 0.4f, step * 0.5f + 0.1f);
        float lift = profile.size.y * 0.5f + 0.15f;

        Vector3 front = body.position + body.forward * (profile.size.z * 0.5f);
        Vector3 prev = front;
        int idx = targetIndex;
        Vector3 next = route.Point(idx);
        float travelled = 0f;

        for (int guard = 0; guard < 24 && travelled < range; guard++)
        {
            Vector3 seg = next - prev; seg.y = 0;
            float len = seg.magnitude;
            if (len < 0.05f) { idx++; next = route.Point(idx); continue; }
            Vector3 dir = seg / len;
            Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);
            for (float s = 0f; s < len && travelled + s < range; s += step)
            {
                Vector3 c = prev + dir * s;
                c.y = Mathf.Lerp(prev.y, next.y, s / len);
                if (guard == 0) c.y = body.position.y;
                else c.y += lift;
                int n = Physics.OverlapBoxNonAlloc(c, half, buf, rot, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var col = buf[i];
                    var orb = col.attachedRigidbody;
                    if (orb == null) continue;
                    if (col.transform.IsChildOf(transform)) continue;
                    gap = Mathf.Max(0f, travelled + s - 0.5f);
                    leaderSpeed = Mathf.Max(0f, Vector3.Dot(orb.linearVelocity, dir));
                    if (debugDraw) Debug.DrawLine(body.position, c, Color.red, senseInterval);
                    return;
                }
                if (debugDraw) Debug.DrawLine(c, c + Vector3.up * 0.5f, Color.green, senseInterval);
            }
            travelled += len;
            prev = next;
            if (guard == 0) prev.y = next.y;
            idx++;
            next = route.Point(idx);
        }
    }

    void OnDrawGizmosSelected()
    {
        if (route == null) return;
        Gizmos.color = Color.cyan;
        for (int i = targetIndex; i < targetIndex + 30; i++)
            Gizmos.DrawLine(route.Point(i), route.Point(i + 1));
    }
}
