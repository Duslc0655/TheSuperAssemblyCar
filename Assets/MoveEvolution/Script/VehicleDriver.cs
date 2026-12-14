using System.Collections.Generic;
using UnityEngine;

public class VehicleDriver : MonoBehaviour, IVehicleController
{
    [Header("駕駛")]
    public float enginePower = 30f;         // 每個引擎提供的總扭力，平分給所有驅動輪
    public float topSpeed = 1200f;          // 輪胎最高轉速（度/秒）
    public float coastBrakeTorque = 3f;     // 放開油門時的滑行阻力
    public float maxBrakeTorque = 30f;      // brake = 1 時的煞車力
    public float handbrakeTorque = 60f;     // 手煞車
    public float forwardSign = 1f;          // 如果前進時車子倒退，改成 -1

    [Header("轉向")]
    public float maxSteerAngle = 30f;           // 前輪最大轉角（度）
    public float highSpeedSteerFactor = 0.35f;  // 全速時剩下的轉角比例
    public float steerSpring = 200f;            // 轉向彈簧的力道
    public float steerDamper = 20f;
    public float steerSign = 1f;                // 如果按 D 輪胎往左轉，改成 -1

    [Header("試駕開始時")]
    public float wheelScale = 1.3f;
    public float liftHeight = 0.2f;

    [Header("油量")]
    public bool useFuel = false;            // 零件改版後沒有油箱，預設不耗油
    public float fuelBase = 20f;

    [Header("撞擊")]
    public float strengthMultiplier = 1f;
    public float burstSpeed = 3f;
    public bool logImpacts = true;

    [Header("顯示")]
    public bool showHud = true;             // NPC 的車要關掉

    // ── 介面 IVehicleController ──

    public void SetInput(float throttle, float steer, float brake, bool handbrake = false)
    {
        inThrottle = Mathf.Clamp(throttle, -1f, 1f);
        inSteer = Mathf.Clamp(steer, -1f, 1f);
        inBrake = Mathf.Clamp01(brake);
        inHandbrake = handbrake;
    }

    public Transform VehicleTransform
    {
        get { return mainChunk != null ? mainChunk.transform : null; }
    }

    public float CurrentSpeedKmh
    {
        get { return mainChunk != null ? mainChunk.rb.linearVelocity.magnitude * 3.6f : 0f; }
    }

    public float EstimatedMaxSpeedKmh
    {
        get
        {
            if (!IsOperational) return 0f;
            float radius = 0.5f * cellSize * wheelCells * wheelScale * avgWheelMul;
            return topSpeed * Mathf.Deg2Rad * radius * 3.6f;
        }
    }

    public float TotalMass
    {
        get
        {
            if (mainChunk == null) return 0f;
            float m = mainChunk.rb.mass;
            foreach (var w in wheels) if (IsDriving(w)) m += w.info.def.mass;
            return m;
        }
    }

    public bool IsOperational
    {
        get { return mainChunk != null && Fuel > 0f && EngineCount > 0 && CountDriveWheels() > 0; }
    }

    public Bounds LocalBounds { get { return cachedBounds; } }

    // 主車體的剛體（側風、G 力計算用）；被撞散時會換成最大的那一塊
    public Rigidbody MainBody { get { return mainChunk != null ? mainChunk.rb : null; } }
    // 主車體上還在的方塊（找座位、載物籃用）
    public List<BlockInfo> MainBlocks { get { return mainChunk != null ? mainChunk.blocks : new List<BlockInfo>(); } }
    public bool IsFlippedNow { get { return mainChunk != null && Vector3.Dot(mainChunk.transform.up, Vector3.up) < 0.35f; } }

    // ── 給編輯器（GridBuilder）用的 ──

    public Transform CenterTransform { get { return VehicleTransform; } }
    public string Error { get; private set; }
    public int EngineCount { get; private set; }
    public float Fuel { get; private set; }
    public float FuelMax { get; private set; }

    class Wheel
    {
        public BlockInfo info;
        public Rigidbody rb;
        public Collider col;
        public HingeJoint joint;        // 輪胎的滾動關節
        public HingeJoint steerJoint;   // 轉向節連到車身的轉向關節（只有轉向輪有）
        public Rigidbody knuckle;       // 看不見的轉向節（只有轉向輪有）
        public VehicleChunk chunk;
        public bool steered;
        public TireDef tire;            // 輪胎種類（摩擦力、雨天）
    }

    struct PendingBreak
    {
        public BlockInfo block;
        public Vector3 point;
    }

    readonly List<Wheel> wheels = new List<Wheel>();
    readonly List<VehicleChunk> chunks = new List<VehicleChunk>();
    readonly Dictionary<Vector3Int, BlockInfo> solids = new Dictionary<Vector3Int, BlockInfo>();
    readonly List<PendingBreak> pending = new List<PendingBreak>();
    readonly HashSet<BlockInfo> pendingSet = new HashSet<BlockInfo>();
    VehicleChunk mainChunk;
    Bounds cachedBounds;
    float inThrottle, inSteer, inBrake;
    bool inHandbrake;
    float cellSize = 1f;
    float avgWheelMul = 1f;
    float wheelCells = 2f;   // 輪胎直徑佔幾格（半格網格是 2）

    static readonly Vector3Int[] Dirs =
    {
        new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0),
        new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0),
        new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1)
    };

    // ───────────────────────── 建立 ─────────────────────────

    public bool Build(Dictionary<Vector3Int, GameObject> blocks)
    {
        var solidList = new List<BlockInfo>();
        float maxWheelR = 1f, wheelMulSum = 0f; int wheelCount = 0;
        int minWheelZ = int.MaxValue, maxWheelZ = int.MinValue;
        foreach (var kv in blocks)
        {
            BlockInfo info = kv.Value.GetComponent<BlockInfo>();
            info.cell = kv.Key;
            info.broken = false;
            info.chunk = null;
            if (info.def.IsWheel)
            {
                maxWheelR = Mathf.Max(maxWheelR, info.def.WheelRadiusMul);
                wheelMulSum += info.def.WheelRadiusMul; wheelCount++;
                minWheelZ = Mathf.Min(minWheelZ, kv.Key.z);
                maxWheelZ = Mathf.Max(maxWheelZ, kv.Key.z);
                wheelCells = info.size.y;
                continue;
            }
            foreach (var c in info.Cells()) solids[c] = info;   // 多格零件：每一格都記
            solidList.Add(info);
        }
        if (solidList.Count == 0) { Error = "至少要有一個非輪胎的方塊"; return false; }

        // 至少前後兩排輪胎，最前面那一排才是轉向輪
        bool hasFrontAxle = maxWheelZ > minWheelZ;

        // 格子大小記在 BlockInfo（車身零件的碰撞比一格小，不能用碰撞大小推算）
        if (solidList[0].cellSize > 0f) cellSize = solidList[0].cellSize;

        avgWheelMul = wheelCount > 0 ? wheelMulSum / wheelCount : 1f;
        // 大輪胎比一格還大，要多抬高一點，不然一生成就卡進地面
        float extraLift = Mathf.Max(0f, 0.5f * cellSize * wheelCells * (wheelScale * maxWheelR - 1f));
        foreach (var go in blocks.Values) go.transform.position += Vector3.up * (liftHeight + extraLift);

        // 非輪胎方塊：相連的算同一群，每一群一個剛體
        foreach (var comp in FindComponents(solidList))
        {
            VehicleChunk c = CreateChunk(comp, null);
            if (mainChunk == null || c.rb.mass > mainChunk.rb.mass) mainChunk = c;
        }

        // 輪胎各自一個剛體
        foreach (var kv in blocks)
        {
            BlockInfo info = kv.Value.GetComponent<BlockInfo>();
            if (!info.def.IsWheel) continue;
            wheels.Add(MakeWheel(info, hasFrontAxle && info.cell.z == maxWheelZ));
        }

        AttachWheels();
        RefreshIgnores();
        RecountDrive();
        RecomputeBounds();
        Fuel = FuelMax;
        ApplyTires();
        return true;
    }

    // ───────────────────────── 輪胎（TireCatalog）─────────────────────────
    // 四顆輪胎平均：極速、扭力、轉向；每顆輪胎自己的摩擦力（下雨用濕地值）；全部是麥克納姆輪 → 橫移
    float tireTorqueMul = 1f;
    bool tireStrafe;
    bool tiresWet;

    void ApplyTires()
    {
        if (wheels.Count == 0) return;
        float sp = 0f, tq = 0f, st = 0f; int n = 0, strafeN = 0;
        foreach (var w in wheels)
        {
            var t = w.tire ?? TireCatalog.Find(TireCatalog.Default);
            sp += t.speedMul; tq += t.torqueMul; st += t.steerMul; n++;
            if (t.strafe) strafeN++;
        }
        topSpeed *= sp / n;
        tireTorqueMul = tq / n;
        maxSteerAngle *= st / n;
        tireStrafe = strafeN == n;
        tiresWet = CityWeather.Wet;
        SetTireMaterials();
    }

    void SetTireMaterials()
    {
        foreach (var w in wheels)
        {
            var t = w.tire ?? TireCatalog.Find(TireCatalog.Default);
            if (w.col != null) w.col.sharedMaterial = t.Material(tiresWet);
        }
    }

    Wheel MakeWheel(BlockInfo info, bool steered)
    {
        GameObject go = info.gameObject;
        BoxCollider box = go.GetComponent<BoxCollider>();
        float cell = box.size.x;
        DestroyImmediate(box);
        SphereCollider sphere = go.AddComponent<SphereCollider>();
        sphere.radius = 0.5f * cell * wheelScale * info.def.WheelRadiusMul;

        Transform visual = go.transform.GetChild(0);
        Vector3 s = visual.localScale;
        visual.localScale = new Vector3(s.x * wheelScale, s.y, s.z * wheelScale);

        Rigidbody rb = go.AddComponent<Rigidbody>();
        rb.mass = info.def.mass;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.solverIterations = 20;
        rb.solverVelocityIterations = 10;
        rb.maxAngularVelocity = 100f;

        VehicleChunk vc = go.AddComponent<VehicleChunk>();
        vc.driver = this;
        vc.rb = rb;

        return new Wheel { info = info, rb = rb, col = sphere, steered = steered, tire = TireCatalog.Of(info.def) };
    }

    // ───────────────────────── 結構 ─────────────────────────

    static List<List<BlockInfo>> FindComponents(List<BlockInfo> list)
    {
        var lookup = new Dictionary<Vector3Int, BlockInfo>();
        foreach (var b in list) foreach (var c in b.Cells()) lookup[c] = b;

        var visited = new HashSet<BlockInfo>();
        var result = new List<List<BlockInfo>>();
        foreach (var start in list)
        {
            if (visited.Contains(start)) continue;
            var comp = new List<BlockInfo>();
            var queue = new Queue<BlockInfo>();
            queue.Enqueue(start);
            visited.Add(start);
            while (queue.Count > 0)
            {
                BlockInfo cur = queue.Dequeue();
                comp.Add(cur);
                foreach (var c in cur.Cells())
                    foreach (var d in Dirs)
                    {
                        BlockInfo n;
                        if (lookup.TryGetValue(c + d, out n) && n != cur && visited.Add(n))
                            queue.Enqueue(n);
                    }
            }
            result.Add(comp);
        }
        return result;
    }

    static float TotalMassOf(List<BlockInfo> list)
    {
        float m = 0f;
        foreach (var b in list) m += b.def.mass;
        return m;
    }

    VehicleChunk CreateChunk(List<BlockInfo> comp, VehicleChunk from)
    {
        Vector3 com = Vector3.zero;
        float m = 0f;
        foreach (var b in comp)
        {
            com += b.transform.position * b.def.mass;
            m += b.def.mass;
        }
        com /= Mathf.Max(m, 0.0001f);

        GameObject go = new GameObject("Chunk");
        go.transform.SetParent(transform, false);
        go.transform.position = com;
        go.transform.rotation = from != null ? from.transform.rotation : transform.rotation;

        Rigidbody rb = go.AddComponent<Rigidbody>();
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.solverIterations = 12;
        rb.solverVelocityIterations = 6;

        VehicleChunk chunk = go.AddComponent<VehicleChunk>();
        chunk.driver = this;
        chunk.rb = rb;
        foreach (var b in comp)
        {
            b.transform.SetParent(go.transform, true);
            b.chunk = chunk;
            chunk.blocks.Add(b);
        }
        chunk.RefreshMass();

        if (from != null && from.rb != null)
        {
            rb.linearVelocity = from.rb.GetPointVelocity(com);
            rb.angularVelocity = from.rb.angularVelocity;
        }
        chunks.Add(chunk);
        return chunk;
    }

    void Resplit(VehicleChunk c)
    {
        List<List<BlockInfo>> comps = FindComponents(c.blocks);
        if (comps.Count > 1)
        {
            int keep = 0;
            float best = -1f;
            for (int i = 0; i < comps.Count; i++)
            {
                float m = TotalMassOf(comps[i]);
                if (m > best) { best = m; keep = i; }
            }
            for (int i = 0; i < comps.Count; i++)
            {
                if (i == keep) continue;
                foreach (var b in comps[i]) c.blocks.Remove(b);
                CreateChunk(comps[i], c);
            }
        }
        c.RefreshMass();
    }

    void RecomputeBounds()
    {
        if (mainChunk == null) { cachedBounds = new Bounds(Vector3.zero, Vector3.zero); return; }
        Transform t = mainChunk.transform;
        bool first = true;
        Bounds result = new Bounds(Vector3.zero, Vector3.zero);
        foreach (var b in mainChunk.blocks)
        {
            Bounds one = new Bounds(t.InverseTransformPoint(b.transform.position), new Vector3(b.size.x, b.size.y, b.size.z) * cellSize);
            if (first) { result = one; first = false; } else result.Encapsulate(one);
        }
        foreach (var w in wheels)
        {
            if (!IsDriving(w)) continue;
            Bounds one = new Bounds(t.InverseTransformPoint(w.info.transform.position), new Vector3(w.info.size.x, w.info.size.y, w.info.size.z) * cellSize);
            if (first) { result = one; first = false; } else result.Encapsulate(one);
        }
        cachedBounds = result;
    }

    // ───────────────────────── 輪胎 ─────────────────────────

    bool HasNeighborIn(Wheel w, VehicleChunk chunk)
    {
        foreach (var c in w.info.Cells())
            foreach (var d in Dirs)
            {
                BlockInfo n;
                if (solids.TryGetValue(c + d, out n) && !n.broken && n.chunk == chunk)
                    return true;
            }
        return false;
    }

    void AttachWheels()
    {
        foreach (var w in wheels)
        {
            if (w.info.broken) continue;
            if (w.chunk != null && HasNeighborIn(w, w.chunk)) continue;

            VehicleChunk best = null;
            float bestMass = -1f;
            foreach (var c in w.info.Cells())
                foreach (var d in Dirs)
                {
                    BlockInfo n;
                    if (!solids.TryGetValue(c + d, out n)) continue;
                    if (n.broken || n.chunk == null) continue;
                    if (n.chunk.rb.mass > bestMass) { bestMass = n.chunk.rb.mass; best = n.chunk; }
                }

            if (best == null) ReleaseWheel(w);
            else Reconnect(w, best);
        }
    }

    Rigidbody CreateKnuckle()
    {
        GameObject go = new GameObject("Knuckle");
        go.transform.SetParent(transform, false);
        Rigidbody rb = go.AddComponent<Rigidbody>();
        rb.mass = 1f;
        rb.inertiaTensor = Vector3.one * 0.1f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.solverIterations = 20;
        rb.solverVelocityIterations = 10;
        return rb;
    }

    void Reconnect(Wheel w, VehicleChunk target)
    {
        if (w.joint != null) DestroyImmediate(w.joint);
        if (w.steerJoint != null) DestroyImmediate(w.steerJoint);

        Rigidbody rollAnchor = target.rb;

        if (w.steered)
        {
            // 車身 ──(垂直軸，負責左右轉)── 轉向節 ──(橫向軸，負責滾動)── 輪胎
            if (w.knuckle == null) w.knuckle = CreateKnuckle();
            w.knuckle.transform.SetPositionAndRotation(w.info.transform.position, target.transform.rotation);
            w.knuckle.linearVelocity = w.rb.linearVelocity;
            w.knuckle.angularVelocity = Vector3.zero;

            HingeJoint sj = w.knuckle.gameObject.AddComponent<HingeJoint>();
            sj.connectedBody = target.rb;
            sj.anchor = Vector3.zero;
            sj.axis = Vector3.up;
            sj.useLimits = true;
            sj.limits = new JointLimits { min = -maxSteerAngle, max = maxSteerAngle };
            sj.useSpring = true;
            sj.spring = new JointSpring { spring = steerSpring, damper = steerDamper, targetPosition = 0f };
            w.steerJoint = sj;
            rollAnchor = w.knuckle;
        }

        HingeJoint hj = w.info.gameObject.AddComponent<HingeJoint>();
        hj.connectedBody = rollAnchor;
        hj.anchor = Vector3.zero;
        hj.axis = Vector3.right;
        hj.useMotor = true;
        hj.motor = new JointMotor { force = coastBrakeTorque, targetVelocity = 0f, freeSpin = false };
        w.joint = hj;
        w.chunk = target;
    }

    void ReleaseWheel(Wheel w)
    {
        if (w.joint != null) DestroyImmediate(w.joint);
        if (w.steerJoint != null) DestroyImmediate(w.steerJoint);
        if (w.knuckle != null) Destroy(w.knuckle.gameObject);
        w.joint = null;
        w.steerJoint = null;
        w.knuckle = null;
        w.chunk = null;
    }

    void RefreshIgnores()
    {
        foreach (var w in wheels)
        {
            if (w.col == null) continue;
            var seen = new HashSet<BlockInfo>();
            foreach (var kv in solids)
            {
                if (kv.Value == null || !seen.Add(kv.Value)) continue;
                Collider c = kv.Value.GetComponent<Collider>();
                if (c == null) continue;
                Physics.IgnoreCollision(w.col, c, w.chunk != null && kv.Value.chunk == w.chunk);
            }
            foreach (var o in wheels)
            {
                if (o == w || o.col == null) continue;
                Physics.IgnoreCollision(w.col, o.col, w.chunk != null && w.chunk == o.chunk);
            }
        }
    }

    void RecountDrive()
    {
        EngineCount = 0;
        if (mainChunk != null)
        {
            foreach (var b in mainChunk.blocks)
                if (b.def.type == PartType.Engine || b.def.chassisEngine) EngineCount++;   // 底盤自帶引擎
        }
        FuelMax = useFuel ? fuelBase : 1f;
        Fuel = useFuel ? Mathf.Min(Fuel, FuelMax) : FuelMax;
    }

    bool IsDriving(Wheel w)
    {
        return w.joint != null && w.chunk != null && w.chunk == mainChunk;
    }

    int CountDriveWheels()
    {
        int n = 0;
        foreach (var w in wheels) if (IsDriving(w)) n++;
        return n;
    }

    // ───────────────────────── 撞擊 ─────────────────────────

    public void ReportImpact(Collision col)
    {
        var sums = new Dictionary<BlockInfo, float>();
        var points = new Dictionary<BlockInfo, Vector3>();
        for (int i = 0; i < col.contactCount; i++)
        {
            ContactPoint cp = col.GetContact(i);
            BlockInfo bi = cp.thisCollider.GetComponent<BlockInfo>();
            if (bi == null) continue;
            float cur;
            sums.TryGetValue(bi, out cur);
            sums[bi] = cur + cp.impulse.magnitude;
            if (!points.ContainsKey(bi)) points[bi] = cp.point;
        }

        foreach (var kv in sums)
        {
            BlockInfo bi = kv.Key;
            if (bi.broken) continue;
            float limit = bi.def.strength * strengthMultiplier;
            if (logImpacts && kv.Value > limit * 0.3f)
                Debug.Log(bi.def.displayName + " 受到衝量 " + kv.Value.ToString("0.0") + " / 耐受 " + limit.ToString("0"));
            if (kv.Value > limit && pendingSet.Add(bi))
                pending.Add(new PendingBreak { block = bi, point = points[bi] });
        }
    }

    void ProcessPending()
    {
        if (pending.Count == 0) return;
        var list = new List<PendingBreak>(pending);
        pending.Clear();
        pendingSet.Clear();

        bool changed = false;
        foreach (var p in list)
        {
            if (p.block == null || p.block.broken) continue;
            BreakBlock(p.block, p.point);
            changed = true;
        }
        if (changed)
        {
            AttachWheels();
            RefreshIgnores();
            RecountDrive();
            RecomputeBounds();
        }
    }

    void BreakBlock(BlockInfo b, Vector3 point)
    {
        b.broken = true;
        Vector3 dir = b.transform.position - point;
        dir.y += 0.3f;
        dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.up;

        if (b.def.IsWheel)
        {
            foreach (var w in wheels)
            {
                if (w.info != b) continue;
                ReleaseWheel(w);
                w.rb.linearVelocity += dir * burstSpeed * 0.5f;
            }
            return;
        }

        VehicleChunk old = b.chunk;
        if (old == null) return;
        old.blocks.Remove(b);

        VehicleChunk debris = CreateChunk(new List<BlockInfo> { b }, old);
        debris.rb.linearVelocity += dir * burstSpeed;

        if (old.blocks.Count == 0)
        {
            chunks.Remove(old);
            Destroy(old.gameObject);
        }
        else
        {
            Resplit(old);
        }
    }

    // ───────────────────────── 駕駛 ─────────────────────────

    void FixedUpdate()
    {
        ProcessPending();

        int driveWheels = CountDriveWheels();
        bool hasPower = Fuel > 0f && EngineCount > 0 && driveWheels > 0;
        float torquePerWheel = hasPower ? EngineCount * enginePower * tireTorqueMul / driveWheels : 0f;

        // 下雨了：輪胎換成濕地摩擦力
        if (CityWeather.Wet != tiresWet) { tiresWet = CityWeather.Wet; SetTireMaterials(); }

        bool braking = inBrake > 0.05f || inHandbrake;
        float thr = braking ? 0f : inThrottle;   // 煞車優先於油門

        // 前輪轉角：速度越快，能轉的角度越小
        float speed = mainChunk != null ? mainChunk.rb.linearVelocity.magnitude : 0f;
        float topMs = Mathf.Max(EstimatedMaxSpeedKmh / 3.6f, 1f);
        float steerAngle = inSteer * maxSteerAngle
                         * Mathf.Lerp(1f, highSpeedSteerFactor, Mathf.Clamp01(speed / topMs))
                         * steerSign;

        // 麥克納姆輪：方向鍵直接左右橫移（車頭不轉）
        if (tireStrafe && mainChunk != null && Mathf.Abs(inSteer) > 0.01f)
        {
            var body = mainChunk.rb;
            body.AddForce(body.transform.right * inSteer * steerSign * 7f, ForceMode.Acceleration);
            steerAngle = 0f;
        }

        foreach (var w in wheels)
        {
            if (w.joint == null) continue;

            if (w.steerJoint != null)
            {
                JointSpring sp = w.steerJoint.spring;
                sp.targetPosition = steerAngle;
                w.steerJoint.spring = sp;
            }

            JointMotor m = w.joint.motor;
            if (inHandbrake)
            {
                m.force = handbrakeTorque;
                m.targetVelocity = 0f;
            }
            else if (inBrake > 0.05f)
            {
                m.force = coastBrakeTorque + inBrake * maxBrakeTorque;
                m.targetVelocity = 0f;
            }
            else if (hasPower && IsDriving(w) && Mathf.Abs(thr) > 0.01f)
            {
                m.force = torquePerWheel * Mathf.Abs(thr);
                m.targetVelocity = thr * topSpeed * forwardSign;
            }
            else
            {
                m.force = coastBrakeTorque;
                m.targetVelocity = 0f;
            }
            w.joint.motor = m;
        }

        if (useFuel && hasPower && !braking)
            Fuel = Mathf.Max(0f, Fuel - Mathf.Abs(inThrottle) * EngineCount * Time.fixedDeltaTime);
    }

    void OnDestroy()
    {
        foreach (var c in chunks)
            if (c != null) Destroy(c.gameObject);
        foreach (var w in wheels)
            if (w.knuckle != null) Destroy(w.knuckle.gameObject);
    }

    GUIStyle hudBox;

    void OnGUI()
    {
        if (!showHud || mainChunk == null) return;

        // 底部只放時速；操作說明移到畫面上方（車廠選單的操作指南）
        string warn = EngineCount == 0 ? "主車體沒有引擎"
                    : CountDriveWheels() == 0 ? "主車體沒有輪胎"
                    : (useFuel && Fuel <= 0f) ? "沒油了"
                    : null;
        // 漫畫風（UiKit.Comic）：米白圓角框＋墨線＋右下硬陰影、粉圓字型，放在分格框上面
        bool comic = UiKit.Comic;
        float ui = Screen.height / 1080f;   // 跟 uGUI 一樣以 1080p 為準縮放
        float w = 300f * (comic ? ui * 1.35f : 1f);
        float h = (46f + (useFuel ? 22f : 0f) + (warn != null ? 26f : 0f)) * (comic ? ui * 1.35f : 1f);
        float bottom = comic ? (UiKit.FrameGutter + UiKit.FrameLine + 24f) * ui : 10f;
        Rect r = new Rect((Screen.width - w) / 2f, Screen.height - h - bottom, w, h);
        if (comic)
        {
            if (hudBox == null)
            {
                hudBox = new GUIStyle();
                hudBox.normal.background = UiKit.InkSprite.texture;
                hudBox.border = new RectOffset(14, 14, 14, 14);
            }
            var old = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            GUI.Box(new Rect(r.x + 5f * ui, r.y + 5f * ui, r.width, r.height), "", hudBox);   // 硬陰影
            GUI.backgroundColor = new Color(1f, 0.96f, 0.88f, 1f);
            GUI.Box(r, "", hudBox);
            GUI.backgroundColor = old;
        }
        else GUI.Box(r, "");

        var lbl = new GUIStyle(GUI.skin.label) { fontSize = comic ? Mathf.RoundToInt(32 * ui) : 22, alignment = TextAnchor.MiddleCenter, fontStyle = comic ? FontStyle.Normal : FontStyle.Bold };
        if (comic) lbl.font = UiKit.Font;
        lbl.normal.textColor = comic ? UiKit.Ink : Color.white;
        float y = r.y + 8f * (comic ? ui : 1f);
        GUI.Label(new Rect(r.x, y, w, 30 * (comic ? ui * 1.35f : 1f)), CurrentSpeedKmh.ToString("0") + " km/h", lbl);
        y += 36f * (comic ? ui * 1.35f : 1f);

        if (useFuel)
        {
            float frac = FuelMax > 0f ? Fuel / FuelMax : 0f;
            Rect bar = new Rect(r.x + 14, y, w - 28, 12);
            GUI.color = Color.gray;
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = Color.Lerp(Color.red, Color.green, frac);
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * frac, bar.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            y += 22f;
        }

        if (warn != null)
        {
            var wl = new GUIStyle(lbl) { fontSize = 16, fontStyle = FontStyle.Normal };
            wl.normal.textColor = comic ? new Color(0.8f, 0.2f, 0.15f) : new Color(1f, 0.55f, 0.45f);
            if (comic) wl.fontSize = Mathf.RoundToInt(18 * ui);
            GUI.Label(new Rect(r.x, y - 4f, w, 24), warn, wl);
        }
    }
}