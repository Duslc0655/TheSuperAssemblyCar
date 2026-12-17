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
    [Header("避障 / 脫困")]
    public float lookaheadGain = 0.45f;     // 前視距離 = 速度 × 這個 + 2.5，越小越貼車道、越不切彎
    public float lookaheadMax = 9f;
    public float whiskerSteer = 0.35f;      // 兩側探測到牆、柱子時往反方向修正的最大轉向量
    public float stuckBeforeReverse = 2.5f; // 停住超過幾秒（不是在等路口）就倒車脫困
    public float reverseTime = 1.3f;
    public bool debugDraw = false;
    [Header("緊急車輛")]
    [Tooltip("救護拖吊車：路口直接進、不用等")]
    public bool emergency;
    float yieldTarget, yieldShift;       // 讓道：往右偏多少（公尺）
    float yieldLimitKmh = -1f;           // 讓道時的速限，< 0 = 沒在讓
    // 借道：前面是停在路上的事故車（救護拖吊車則是任何堵住的車），對向又沒車，就往左借對向車道繞過去
    const float PassWidth = 3.6f;
    float passShift, passTarget, blockedFor;
    Transform passing;

    public RoadRoute Route => route;
    public bool WaitingAtJunction { get; private set; }
    /// <summary>方向燈：-1 左、0 不打、1 右（給 VehicleLights）。</summary>
    public int TurnSignal { get; private set; }
    /// <summary>正在等紅燈（停止線前）。</summary>
    public bool WaitingAtRed { get; private set; }
    /// <summary>在路口排隊（自己在停止線前等紅燈／等通行權，或緊跟著一台在排隊的車）：不算卡住。</summary>
    public bool InSignalQueue { get; private set; }
    public float StuckTime { get; private set; }
    /// <summary>前方擋路的車（剛體）和距離：救護拖吊車用來判斷是不是被事故車擋住。</summary>
    public Rigidbody Blocker { get; private set; }
    public float Gap => gap;
    bool oncoming;   // 擋路的是對向開過來的車

    IVehicleController ctrl;
    RoadRoute route;
    RoadNetwork net;
    int targetIndex;
    float senseTimer;
    float gap = float.MaxValue;
    float leaderSpeed;
    float waitTimer;
    float avoidSteer;          // 兩側探測的修正量
    float wallGap = float.MaxValue;   // 正前方（沿行進方向）靜態障礙的距離
    float reverseTimer, reverseCooldown;
    float stuckClock;          // 給倒車判斷用，不會因為倒車而歸零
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
            case VehicleKind.Bicycle: return 0.78f;      // 原本 0.88：太貼路緣，轉角常擦到人行道
            case VehicleKind.Motorcycle: return 0.62f;   // 原本 0.68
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
        heldCross.Clear();
        StopWaitingAt(-1);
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
        if (yieldLimitKmh >= 0f) topMs = Mathf.Min(topMs, Mathf.Max(0.05f, yieldLimitKmh / 3.6f));
        if (Mathf.Abs(passShift - passTarget) > 0.5f) topMs = Mathf.Min(topMs, 2.5f);   // 切出去、切回來的時候慢慢開

        // 1) 目標點（前視距離隨速度變大）
        float ld = Mathf.Clamp(v * lookaheadGain + 2.5f, 3f, lookaheadMax);
        for (int k = 0; k < 6; k++)
        {
            Vector3 d = route.Point(targetIndex) - pos; d.y = 0;
            if (d.magnitude < ld || Vector3.Dot(fwd, d) < 0f) targetIndex++;
            else break;
        }
        route.Trim(targetIndex);
        // 讓道：目標點往右偏
        yieldShift = Mathf.MoveTowards(yieldShift, yieldTarget, 1.2f * dt);
        passShift = Mathf.MoveTowards(passShift, passTarget, 2.5f * dt);
        Vector3 tp = route.Point(targetIndex);
        float latShift = LaneShift;
        if (Mathf.Abs(latShift) > 0.01f)
        {
            Vector3 pd = route.Point(targetIndex + 1) - tp; pd.y = 0f;
            if (pd.sqrMagnitude > 1e-4f) tp += Vector3.Cross(Vector3.up, pd.normalized) * latShift;
        }
        Vector3 to = tp - pos; to.y = 0;
        float dist = Mathf.Max(0.1f, to.magnitude);
        float alpha = Vector3.SignedAngle(fwd, to, Vector3.up) * Mathf.Deg2Rad;

        // 2) 純追蹤轉向（方塊車高速時能轉的角度變小，先除回來）
        float steerDeg = Mathf.Atan(2f * profile.wheelbase * Mathf.Sin(alpha) / dist) * Mathf.Rad2Deg;
        float effMax = profile.maxSteerDeg * Mathf.Lerp(1f, profile.highSpeedSteerFactor, Mathf.Clamp01(Mathf.Abs(v) / Mathf.Max(1f, profile.maxSpeedKmh / 3.6f)));
        float steer = Mathf.Clamp(steerDeg / Mathf.Max(1f, effMax), -1f, 1f);
        steer = Mathf.Clamp(steer + avoidSteer, -1f, 1f);

        // 3) 期望速度：速限、眼前的彎、前方路線上的彎（提早減速）
        float kappaNow = 2f * Mathf.Abs(Mathf.Sin(alpha)) / dist;
        float v0 = Mathf.Min(topMs, Mathf.Sqrt(maxLateralAccel / Mathf.Max(kappaNow, 1e-3f)));
        float curveLim = CurveLimitAhead(pos, v);
        bool curveBound = curveLim < v0;
        v0 = Mathf.Min(v0, curveLim);
        v0 = Mathf.Max(Mathf.Min(2f, topMs), v0);

        // 4) 感測前方的車
        senseTimer -= dt;
        if (senseTimer <= 0f) { senseTimer = senseInterval; Sense(body, v); SenseStatic(body, pos, to / dist, v); UpdateYield(pos, fwd); UpdatePass(pos, fwd); UpdateGhost(pos, fwd); UpdateTurnSignal(pos, v); }
        float g = gap, lv = leaderSpeed;
        if (oncoming && g > 2f) g = float.MaxValue;   // 對向會車：靠右慢慢錯開（UpdateYield），不要停在原地互等
        if (wallGap < g) { g = wallGap; lv = 0f; }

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
        // 只是要降到速限就溫和減速；是為了過前面的彎就照真的需要煞，不然會帶太快的速度進彎
        float acc = Mathf.Max(aMax * free, curveBound ? -profile.brake * 0.6f : -comfortDecel) - aMax * inter;

        float throttle = acc > 0f ? Mathf.Clamp01(acc / aMax) : 0f;
        float brake = acc < 0f ? Mathf.Clamp01(-acc / profile.brake) : 0f;
        if (g < 0.8f && v < 0.5f) { throttle = 0f; brake = 1f; }

        // 7) 脫困：卡在牆邊/柱子/車頭歪掉，就打反方向倒車一下再走
        RoadDriver leadDrv = Blocker != null ? Blocker.GetComponent<RoadDriver>() : null;
        InSignalQueue = WaitingAtJunction || (gap < 6f && leadDrv != null && leadDrv != this && leadDrv.InSignalQueue);
        bool stopped = Mathf.Abs(v) < 0.4f && !WaitingAtJunction && !InSignalQueue && (yieldLimitKmh < 0f || oncoming);   // 讓道、排隊等紅燈停下來不算卡住
        stuckClock = stopped || reverseTimer > 0f ? stuckClock + dt : 0f;
        if (reverseCooldown > 0f) reverseCooldown -= dt;
        bool blockedByCar = gap < 4f && !oncoming;   // 前面是同方向的車就乖乖等（塞車），不倒車；對向車頂住了可以倒車讓開
        if (reverseTimer <= 0f && reverseCooldown <= 0f && stuckClock > stuckBeforeReverse && !blockedByCar)
            reverseTimer = reverseTime;
        if (reverseTimer > 0f)
        {
            reverseTimer -= dt;
            if (reverseTimer <= 0f) reverseCooldown = 1.5f;
            // 倒車時方向盤反打，車頭才會轉向目標
            float rs = Mathf.Abs(alpha) > 0.05f ? -Mathf.Sign(alpha) : 0f;
            ctrl.SetInput(-0.6f, rs, 0f, false);
        }
        else ctrl.SetInput(throttle, steer, brake, false);

        // 給 CityTraffic 判斷要不要回收：停住（含倒車脫困中）累計的時間
        StuckTime = stuckClock;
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

    // 路口：
    //   1. 紅燈停、黃燈來得及就停
    //   2. 出口沒有一台車長的空位就停在停止線前，不要開進去卡在路口中間
    //   3. 路線沒跟路口裡的車交叉、也沒有路權比自己大的車在等（台灣規則，見 RoadNetwork），就進去
    //   拿不到就把停止線當成前方的障礙
    readonly System.Collections.Generic.Dictionary<int, RoadRoute.Crossing> heldCross = new System.Collections.Generic.Dictionary<int, RoadRoute.Crossing>();
    RoadNetwork.Movement curMove;
    int curMoveEntry = int.MinValue;
    float exitTimer, exitWait;
    bool exitClear = true;
    int waitingNode = -1;

    float JunctionGap(Vector3 pos, float v)
    {
        WaitingAtJunction = false;
        WaitingAtRed = false;
        float dt = Time.fixedDeltaTime;

        // 已經開出路口的放掉：車尾過了出口那一點就算離開（不用等到離路口中心很遠）
        for (int k = held.Count - 1; k >= 0; k--)
        {
            int n = held[k];
            RoadRoute.Crossing hc;
            bool gone;
            if (heldCross.TryGetValue(n, out hc))
            {
                Vector3 ex = route.Point(hc.exit);
                Vector3 dir = route.Point(hc.exit + 2) - ex; dir.y = 0f;
                Vector3 rel = pos - ex; rel.y = 0f;
                float along = dir.sqrMagnitude > 1e-4f ? Vector3.Dot(rel, dir.normalized) : 0f;
                gone = along > profile.size.z * 0.5f + 0.5f || Flat(net.Node(n).p - pos) > net.Node(n).r + profile.size.z + 10f;
            }
            else gone = Flat(net.Node(n).p - pos) > net.Node(n).r + profile.size.z;
            if (gone) { net.Leave(n, this); held.RemoveAt(k); heldCross.Remove(n); }
            else if (StuckTime < 5f) net.KeepAlive(n, this);   // 卡在路口裡動不了：3 秒後自動放掉路權，別的方向才不會一直等
        }

        RoadRoute.Crossing c;
        if (!route.NextCrossing(targetIndex - 2, out c)) { StopWaitingAt(-1); return float.MaxValue; }
        if (held.Contains(c.node)) { StopWaitingAt(-1); return float.MaxValue; }

        Vector3 stop = route.Point(c.entry);
        float dStop = Flat(stop - pos) - profile.size.z * 0.5f;
        float brakeDist = v * v / (2f * profile.brake * 0.6f) + 6f;
        if (dStop > brakeDist) { waitTimer = 0f; exitWait = 0f; StopWaitingAt(-1); return float.MaxValue; }

        var m = MovementFor(c);
        bool cantStop = dStop < 0.5f && v > 3f;   // 已經壓到停止線、煞不住了就直接進去

        if (emergency) { Take(c, m, true); return float.MaxValue; }

        // 1) 紅綠燈
        SignalState light = TrafficSignals.StateFor(c.node, c.approach);
        if (light != SignalState.None && cantStop) TrafficSignals.Report(c.node, c.approach, false);
        if (light != SignalState.None && !cantStop)
        {
            float comfortStop = v * v / (2f * profile.brake * 0.6f);
            bool mustStop = light == SignalState.Red || (light == SignalState.Yellow && dStop > comfortStop + 1f);
            TrafficSignals.Report(c.node, c.approach, mustStop);
            if (mustStop)
            {
                StopWaitingAt(c.node);
                WaitingAtJunction = true;
                WaitingAtRed = true;
                waitTimer = 0f;                                                        // 等紅燈不算沒耐心
                return Mathf.Max(0f, dStop);
            }
        }

        // 2) 出口有沒有空位（每 0.15 秒看一次）
        exitTimer -= dt;
        if (exitTimer <= 0f) { exitTimer = 0.15f; exitClear = ExitClear(c); }
        if (!exitClear && !cantStop && exitWait < junctionPatience * 2f)
        {
            StopWaitingAt(c.node);                                                     // 出口塞住的車不佔路權
            exitWait += dt;
            WaitingAtJunction = true;
            return Mathf.Max(0f, dStop);
        }

        // 3) 通行權
        bool ok = light != SignalState.None ? net.TryEnterSignal(c.node, this, m) : net.TryEnter(c.node, this, m);
        waitingNode = c.node;
        if (!ok && (cantStop || waitTimer > junctionPatience)) { Take(c, m, true); return float.MaxValue; }
        if (ok) { Take(c, m, false); return float.MaxValue; }
        WaitingAtJunction = true;
        waitTimer += dt;
        return Mathf.Max(0f, dStop);
    }

    void Take(RoadRoute.Crossing c, RoadNetwork.Movement m, bool force)
    {
        if (force) net.TryEnter(c.node, this, m, true);
        if (!held.Contains(c.node)) held.Add(c.node);
        heldCross[c.node] = c;
        waitTimer = 0f; exitWait = 0f; waitingNode = -1;
    }

    // 不在停止線前排路權了（離開、等紅燈、出口塞住）：把自己從等候名單拿掉，免得別人白等
    void StopWaitingAt(int node)
    {
        if (waitingNode >= 0 && net != null) net.StopWaiting(waitingNode, this);
        waitingNode = -1;
    }

    RoadNetwork.Movement MovementFor(RoadRoute.Crossing c)
    {
        if (curMove != null && curMoveEntry == c.entry) return curMove;
        int count = Mathf.Clamp(c.exit - c.entry + 1, 2, 40);
        var path = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            Vector3 p = route.Point(c.entry + i);
            path[i] = new Vector2(p.x, p.z);
        }
        curMove = new RoadNetwork.Movement
        {
            approach = c.approach,
            turn = TurnOf(c),
            path = path,
            halfWidth = profile.size.x * 0.5f,
            roadHalfWidth = net.ApproachHalfWidth(c.approach),
            inDir = net.ApproachDir(c.approach)
        };
        curMoveEntry = c.entry;
        return curMove;
    }

    // 路口裡要走的路線上、和出口車道上（出路口後一台車長＋停車距離）有停住的車 → 不要進去。
    // 路口裡停著的車（例如在別條路停止線前等的機車，剛好擋到大車轉彎的範圍）也算，不然大車開進去會跟它互卡。
    // 同方向、在前面的車不算（那是跟車，交給跟車距離）；在動的車不算（會讓開）。
    bool ExitClear(RoadRoute.Crossing c)
    {
        float need = profile.size.z + minGap + 1f;
        Vector3 half = new Vector3(profile.size.x * 0.5f + 0.25f, profile.size.y * 0.4f, 0.9f);
        float lift = profile.size.y * 0.5f + 0.15f;
        float after = 0f;
        Vector3 prev = route.Point(c.entry);
        for (int i = c.entry + 1; i < c.exit + 20 && after < need; i++)
        {
            Vector3 next = route.Point(i);
            Vector3 seg = next - prev; seg.y = 0f;
            float len = seg.magnitude;
            if (len < 0.05f) { prev = next; continue; }
            Vector3 dir = seg / len;
            Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);
            bool beyond = i > c.exit;
            for (float s = 0f; s < len && (!beyond || after + s < need); s += 1.5f)
            {
                Vector3 p = prev + dir * s;
                p.y = Mathf.Lerp(prev.y, next.y, s / len) + lift;
                int n = Physics.OverlapBoxNonAlloc(p, half, buf, rot, ~0, QueryTriggerInteraction.Ignore);
                for (int k = 0; k < n; k++)
                {
                    var orb = buf[k].attachedRigidbody;
                    if (orb == null || orb.transform.IsChildOf(transform) || TowCargo.Is(orb.transform)) continue;
                    if (orb.GetComponentInParent<IVehicleController>() == null) continue;            // 只看車
                    if (beyond) { if (Vector3.Dot(orb.linearVelocity, dir) > 2f) continue; }  // 出口：在開走的車沒關係
                    else
                    {
                        if (orb.linearVelocity.magnitude > 1.5f) continue;                       // 路口裡：在動的車會讓開
                        Vector3 of = orb.transform.forward; of.y = 0f;
                        if (of.sqrMagnitude > 1e-4f && Vector3.Dot(of.normalized, dir) > 0.7f) continue;   // 同方向的前車：跟車就好
                    }
                    return false;
                }
            }
            if (beyond) after += len;
            prev = next;
        }
        return true;
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    // 這個路口是左轉、直行還是右轉（看進路口和出路口的方向差）
    int TurnOf(RoadRoute.Crossing c)
    {
        Vector3 a = route.Point(c.entry) - route.Point(c.entry - 2);
        Vector3 b = route.Point(c.exit + 2) - route.Point(c.exit);
        a.y = 0f; b.y = 0f;
        if (a.sqrMagnitude < 0.01f || b.sqrMagnitude < 0.01f) return 0;
        float ang = Vector3.SignedAngle(a, b, Vector3.up);
        return ang > 35f ? 1 : ang < -35f ? -1 : 0;
    }

    // 方向燈：快到要轉彎的路口（約 30 公尺或 4 秒內）到出路口為止；借道切出去打左、切回來打右；讓道往右靠打右
    void UpdateTurnSignal(Vector3 pos, float v)
    {
        int sig = 0;
        RoadRoute.Crossing c;
        if (route.NextCrossing(targetIndex - 2, out c))
        {
            float d = Flat(route.Point(c.entry) - pos);
            if (held.Contains(c.node) || d < Mathf.Max(30f, v * 4f)) sig = TurnOf(c);
        }
        if (Mathf.Abs(passShift - passTarget) > 0.3f) sig = passTarget > passShift ? -1 : 1;
        else if (yieldTarget > 0.05f && Mathf.Abs(yieldShift - yieldTarget) > 0.15f) sig = 1;
        TurnSignal = sig;
    }

    // 後面有同方向的救護拖吊車開過來：往右靠、放慢，很近就停下來讓它過
    void UpdateYield(Vector3 pos, Vector3 fwd)
    {
        yieldTarget = 0f; yieldLimitKmh = -1f;
        if (oncoming)
        {
            // 對向車擋在路線上（窄路會車、大車轉彎切到對向）：雙方都往右靠、慢慢錯開
            yieldTarget = profile.size.x < 1.2f ? 0.6f : 1.4f;
            yieldLimitKmh = 4f;
            return;
        }
        if (emergency) return;
        var units = RescueService.Units;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u == null || u.IsChildOf(transform)) continue;
            if (!Driving(u)) continue;                                  // 停著作業、等門的不用讓
            Vector3 rel = u.position - pos; rel.y = 0f;
            float d = rel.magnitude;
            if (d > 40f) continue;
            if (Vector3.Dot(rel, fwd) > -1f) continue;                // 要真的在後面開過來（旁邊、前面都不用讓）
            Vector3 uf = u.forward; uf.y = 0f;
            if (uf.sqrMagnitude < 1e-4f || Vector3.Dot(uf.normalized, fwd) < 0.5f) continue;   // 不同方向
            if (Mathf.Abs(Vector3.Dot(rel, Vector3.Cross(Vector3.up, fwd))) > 5f) continue;  // 不同條路
            yieldTarget = profile.size.x < 1.2f ? 0.3f : 1.6f;          // 兩輪車本來就貼邊
            // 停著就沒辦法轉向：先慢慢開、往右靠好了才停
            bool shifted = Mathf.Abs(yieldShift - yieldTarget) < 0.15f;
            yieldLimitKmh = d < 15f ? (shifted ? 0f : 6f) : 12f;
            return;
        }
        // 對向的救護拖吊車借道開過來：往右靠、放慢
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u == null || !Driving(u)) continue;
            Vector3 rel = u.position - pos; rel.y = 0f;
            float d = rel.magnitude;
            if (d > 40f || Vector3.Dot(rel, fwd) < 0f) continue;
            Vector3 uf = u.forward; uf.y = 0f;
            if (uf.sqrMagnitude < 1e-4f || Vector3.Dot(uf.normalized, fwd) > -0.5f) continue;
            if (Mathf.Abs(Vector3.Dot(rel, Vector3.Cross(Vector3.up, fwd))) > 8f) continue;
            yieldTarget = profile.size.x < 1.2f ? 0.3f : 1.6f;
            yieldLimitKmh = 15f;
            return;
        }
    }

    float LaneShift => yieldShift - passShift;

    // 救護拖吊車有在開（> 2 m/s）才需要讓
    static bool Driving(Transform u)
    {
        var r = u.GetComponent<Rigidbody>();
        return r != null && r.linearVelocity.magnitude > 2f;
    }

    // 停在車道上作業／等待的救護拖吊車：跟事故車一樣當成路障，可以借道繞過
    static bool IsParkedTow(Transform t)
    {
        if (t == null || t.GetComponentInParent<TowUnit>() == null) return false;
        var r = t.GetComponentInParent<Rigidbody>();
        return r != null && r.linearVelocity.magnitude < 0.5f;
    }

    // 緊急車輛被一般車堵住超過 2 秒：直接穿過去（關掉彼此的碰撞、感測也不看它們），避免互相讓來讓去卡死。
    // 離開那些車一段距離後碰撞再打開。事故車不會穿，交給救護拖吊車收或借道繞過。
    bool ghost, ghostAll;   // ghostAll：連事故車也穿（平台滿了收不了、又繞不過去的時候）
    float ghostWait, ghostClear;
    Collider selfCol;
    readonly System.Collections.Generic.List<Collider> ghosted = new System.Collections.Generic.List<Collider>();

    void UpdateGhost(Vector3 pos, Vector3 fwd)
    {
        if (!emergency) return;
        if (selfCol == null) selfCol = GetComponent<Collider>();
        bool jammed = Blocker != null && gap < 10f && leaderSpeed < 0.5f;
        bool wreck = jammed && IsWreck(Blocker.transform);
        ghostWait = jammed ? ghostWait + senseInterval : 0f;
        if (!ghost && ghostWait > (wreck ? 5f : 2f)) { ghost = true; ghostAll = wreck; ghostClear = 0f; ghostWait = 0f; }
        else if (ghost && !ghostAll && wreck && ghostWait > 5f) { ghostAll = true; ghostWait = 0f; }   // 穿車流途中又被事故車擋住
        if (ghost && selfCol != null)
        {
            Vector3 half = new Vector3(profile.size.x * 0.5f + 0.6f, profile.size.y * 0.5f, profile.size.z * 0.5f + 5f);
            int n = Physics.OverlapBoxNonAlloc(pos + fwd * 4f, half, passBuf, Quaternion.LookRotation(fwd, Vector3.up), ~0, QueryTriggerInteraction.Ignore);
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                var c = passBuf[i];
                var rb = c.attachedRigidbody;
                if (rb == null || rb.transform.IsChildOf(transform) || TowCargo.Is(rb.transform)) continue;
                if (!ghostAll && IsWreck(rb.transform)) continue;
                if (!ghosted.Contains(c)) { Physics.IgnoreCollision(selfCol, c, true); ghosted.Add(c); }
                any = true;
            }
            ghostClear = any ? 0f : ghostClear + senseInterval;
            if (ghostClear > 3f) { ghost = false; ghostAll = false; }
        }
        for (int i = ghosted.Count - 1; i >= 0; i--)
        {
            var c = ghosted[i];
            if (c == null) { ghosted.RemoveAt(i); continue; }
            Vector3 d = c.bounds.center - pos; d.y = 0f;
            if (d.magnitude > profile.size.z + 6f)
            {
                if (selfCol != null) Physics.IgnoreCollision(selfCol, c, false);
                ghosted.RemoveAt(i);
            }
        }
    }

    static bool IsWreck(Transform t)
    {
        var sv = t != null ? t.GetComponentInParent<SimpleVehicle>() : null;
        return sv != null && sv.Wrecked && !TowCargo.Is(t);
    }

    void UpdatePass(Vector3 pos, Vector3 fwd)
    {
        if (passing != null)
        {
            // 超過要繞的車：原車道前面空了才切回去（救護拖吊車堵在車陣裡會一台一台超）
            if (Vector3.Dot(passing.position - pos, fwd) < -(profile.size.z * 0.5f + 6f))
            {
                Transform next = OwnLaneBlocker(pos, fwd);
                if (next != null) passing = next;
                else { passing = null; passTarget = 0f; }
            }
            return;
        }
        if (passing == null && passTarget > 0f) passTarget = 0f;   // 要繞的車不見了（被拖走）
        bool slow = Blocker != null && gap < 12f && leaderSpeed < 0.5f;
        bool can = slow && (IsWreck(Blocker.transform) || (!emergency && IsParkedTow(Blocker.transform)));
        blockedFor = can ? blockedFor + senseInterval : 0f;
        if (blockedFor < (emergency ? 1.5f : 1.0f)) return;
        float need = PassNeeded(Blocker, pos, fwd);
        if (!OncomingClear(pos, fwd, need)) return;
        passing = Blocker.transform;
        passTarget = need;
        blockedFor = 0f;
    }

    static readonly Collider[] passBuf = new Collider[24];

    // 對向車道前面 40 公尺內沒有會動的車才借道
    // 要往左偏多少才繞得過：擋路的東西最左邊在哪，再加自己半個車寬和一點空隙
    float PassNeeded(Rigidbody b, Vector3 pos, Vector3 fwd)
    {
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        float leftMost = 0f;
        bool any = false;
        foreach (var c in b.GetComponentsInChildren<Collider>())
        {
            if (!c.enabled) continue;
            Bounds bb = c.bounds;
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = new Vector3(i % 2 == 0 ? bb.min.x : bb.max.x, 0f, i < 2 ? bb.min.z : bb.max.z);
                Vector3 rel = corner - pos; rel.y = 0f;
                float lat = Vector3.Dot(rel, right);
                if (!any || lat < leftMost) { leftMost = lat; any = true; }
            }
        }
        if (!any) return PassWidth;
        return Mathf.Clamp(-leftMost + profile.size.x * 0.5f + 0.6f, 2f, 8f);
    }

    bool OncomingClear(Vector3 pos, Vector3 fwd, float shift)
    {
        Vector3 left = -Vector3.Cross(Vector3.up, fwd);
        Vector3 c = pos + fwd * 22f + left * shift + Vector3.up * (profile.size.y * 0.1f);
        Vector3 half = new Vector3(profile.size.x * 0.5f + 0.8f, profile.size.y * 0.45f, 21f);
        int n = Physics.OverlapBoxNonAlloc(c, half, passBuf, Quaternion.LookRotation(fwd, Vector3.up), ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var rb = passBuf[i].attachedRigidbody;
            if (rb == null || rb.transform.IsChildOf(transform) || TowCargo.Is(rb.transform)) continue;
            if (IsWreck(rb.transform)) continue;
            return false;
        }
        return true;
    }

    Transform OwnLaneBlocker(Vector3 pos, Vector3 fwd)
    {
        Vector3 c = pos + fwd * 9f + Vector3.up * (profile.size.y * 0.1f);
        Vector3 half = new Vector3(profile.size.x * 0.5f, profile.size.y * 0.4f, 6f);
        int n = Physics.OverlapBoxNonAlloc(c, half, passBuf, Quaternion.LookRotation(fwd, Vector3.up), ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var rb = passBuf[i].attachedRigidbody;
            if (rb == null || rb.transform.IsChildOf(transform) || TowCargo.Is(rb.transform)) continue;
            if (rb.linearVelocity.magnitude > 1f && !IsWreck(rb.transform)) continue;
            if (IsWreck(rb.transform) || (!emergency && IsParkedTow(rb.transform))) return rb.transform;
        }
        return null;
    }

    // 用射線找沒有剛體的東西（牆、路燈、柱子、圍欄）：兩側的用來往反方向修，正前方的當成要停的障礙
    static readonly RaycastHit[] rayBuf = new RaycastHit[8];
    void SenseStatic(Transform body, Vector3 pos, Vector3 pathDir, float v)
    {
        avoidSteer = 0f; wallGap = float.MaxValue;
        Vector3 fwd = body.forward; fwd.y = 0f; fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        float hw = profile.size.x * 0.5f;
        Vector3 front = pos + fwd * (profile.size.z * 0.5f - 0.1f);
        float sideLen = Mathf.Clamp(v * 0.6f + 2f, 2f, 6f);

        float dl = StaticRay(front - right * hw, Quaternion.AngleAxis(-22f, Vector3.up) * pathDir, sideLen);
        float dr = StaticRay(front + right * hw, Quaternion.AngleAxis(22f, Vector3.up) * pathDir, sideLen);
        float pushL = dl < sideLen ? 1f - dl / sideLen : 0f;   // 左邊有東西 → 往右
        float pushR = dr < sideLen ? 1f - dr / sideLen : 0f;
        avoidSteer = Mathf.Clamp(pushL - pushR, -1f, 1f) * whiskerSteer;

        // 正前方：車頭左右兩條沿著路線方向的射線，都只看近距離，免得路口對面的牆讓車子提早停
        float fLen = Mathf.Clamp(v * 0.8f + 2.5f, 2.5f, 9f);
        float c1 = StaticRay(front - right * (hw * 0.8f), pathDir, fLen);
        float c2 = StaticRay(front + right * (hw * 0.8f), pathDir, fLen);
        float c = Mathf.Min(c1, c2);
        if (c < fLen) wallGap = Mathf.Max(0f, c - 0.3f);
        if (debugDraw)
        {
            Debug.DrawRay(front - right * hw, Quaternion.AngleAxis(-22f, Vector3.up) * pathDir * Mathf.Min(dl, sideLen), dl < sideLen ? Color.magenta : Color.gray, senseInterval);
            Debug.DrawRay(front + right * hw, Quaternion.AngleAxis(22f, Vector3.up) * pathDir * Mathf.Min(dr, sideLen), dr < sideLen ? Color.magenta : Color.gray, senseInterval);
        }
    }

    float StaticRay(Vector3 origin, Vector3 dir, float len)
    {
        origin.y += profile.size.y * 0.1f;   // 車體中心略高，避開路緣和地面
        int n = Physics.RaycastNonAlloc(origin, dir, rayBuf, len, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var h = rayBuf[i];
            if (h.collider.attachedRigidbody != null) continue;      // 車子交給 Sense()
            if (h.normal.y > 0.6f) continue;                        // 地面、坡道
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (h.distance < best) best = h.distance;
        }
        return best;
    }

    // 沿路線往前掃，只把有剛體的東西（車子、方塊車）當成障礙
    void Sense(Transform body, float v)
    {
        gap = float.MaxValue; leaderSpeed = 0f; Blocker = null; oncoming = false;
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
                Vector3 c = prev + dir * s + Vector3.Cross(Vector3.up, dir) * LaneShift;   // 讓道、借道時看的是偏過去的那條線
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
                    if (ghost && (ghostAll || !IsWreck(orb.transform))) continue;   // 緊急車輛穿過去中
                    gap = Mathf.Max(0f, travelled + s - 0.5f);
                    leaderSpeed = Mathf.Max(0f, Vector3.Dot(orb.linearVelocity, dir));
                    Blocker = orb;
                    Vector3 of = orb.transform.forward; of.y = 0f;
                    oncoming = of.sqrMagnitude > 1e-4f && Vector3.Dot(of.normalized, dir) < -0.5f && !IsWreck(orb.transform);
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
