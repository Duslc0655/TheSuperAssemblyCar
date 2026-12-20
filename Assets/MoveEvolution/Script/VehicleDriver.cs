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
    [Tooltip("水晶球方向盤：左右顛倒")]
    public bool invertSteer;
    [Tooltip("水晶球方向盤：別的車、行人、障礙物這些會動的東西直接穿過去（地面、建築照樣會撞）")]
    public bool ghostThrough;
    [Tooltip("水晶球還能穿幾次；用完水晶球碎掉，不能再穿、方向恢復正常")]
    public int ghostCharges = 3;
    const int GhostChargesMax = 3;
    [Tooltip("街機搖桿：搓招 ↓↘→＋攻擊鍵 從車頭發射波動拳（Hadouken.cs、PlayerVehicleInput）")]
    public bool hadouken;

    [Header("懸吊（Equipment.suspType）")]
    [Tooltip("力場懸吊：從下面來的撞擊（落地）不會撞壞零件")]
    public bool fallImmune;
    [Tooltip("果凍懸吊：落地會彈起來，車身像果凍一樣晃")]
    public bool jelly;

    [Header("尾翼、保險桿的特殊效果（Equipment）")]
    [Tooltip("保險桿：3 鏟雪板 4 雷射 5 橡皮鴨鴨")]
    public int guardKind;
    [Tooltip("風箏：開越快拉越大力，車尾被拉起來")]
    public bool kite;
    float guardCooldown;

    // 車體材質：每一塊主體、薄板自己的（BlockInfo.mat：0 鋼板 1 木板 2 防彈裝甲 3 奈米癒合 4 果凍 5 玻璃）
    bool hasNano;   // 車上有奈米癒合的方塊：要跑 NanoStep
    float matBounceCooldown;
    static PhysicsMaterial jellyPhys;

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
    public float shatterStart = 0.35f;      // 撞擊力超過耐受力的幾成，分塊零件（Piece_*）就開始噴碎片

    [Header("顯示")]
    public bool showHud = true;             // NPC 的車要關掉

    [Header("兩輪平衡（機車）")]
    // 機車遊戲常用的做法：重心偷偷放到路面高度（略低）→ 停著不倒（像騎士撐腳）、過彎不會被甩倒；壓車角度由程式照速度和轉彎算。
    // 撞太大力或倒太斜就「摔車」：扶正力關掉，車子真的倒下去，不會自己起來。
    public float keelCells = 0.5f;          // 不倒翁：重心比路面再低幾格（停著自己站好）
    public float rollDamping = 5f;          // 左右擺的阻尼（1/秒）
    public float maxLeanDeg = 30f;          // 過彎最多壓多斜
    public float leanGain = 70f;            // 往目標壓車角度轉的力道
    float targetLean;
    public float twoWheelSteerMul = 0.55f;  // 機車的前輪轉角（比汽車小，高速才不會一下子急轉）
    public float crashImpactDv = 5f;        // 側面／正面撞擊造成的速度變化超過這個（m/s）就摔車
    public float crashTiltDeg = 40f;        // 車身倒超過這個角度就摔車（壓車壓太低）
    public bool IsTwoWheel { get; private set; }

    [Header("機車操控輔助（GTA 式：不打滑、照方向盤轉）")]
    public bool bikeAssist = true;
    public float bikeSteerRise = 3.5f;     // 按住 A／D：方向從 0 打到底的速度（1/秒，3.5 ≈ 0.3 秒打滿）
    public float bikeSteerReturn = 6f;     // 放開：回正的速度（1/秒）
    public float bikeMaxLatAcc = 6f;       // 過彎最大側向加速度（m/s²，約 0.6 G）：高速轉彎自動變緩
    public float bikeYawResponse = 8f;     // 車頭跟上目標轉速的快慢（1/秒）
    public float bikeGrip = 10f;           // 側滑吃掉的速度（1/秒）：越大越不會甩尾
    float bikeSteer;
    public bool IsCrashed { get { return crashed; } }
    /// <summary>機車底盤撞散了（TripMonitor：馬上判失敗、乘客甩出去）。</summary>
    public bool ChassisBroken { get; private set; }
    public float crumbleFraction = 0.6f;    // 分塊零件碎掉幾成，就當作整個零件撞散
    public float LeanDeg { get; private set; }
    bool crashed;
    float crashGraceUntil;

    // ── 介面 IVehicleController ──

    public void SetInput(float throttle, float steer, float brake, bool handbrake = false)
    {
        inThrottle = Mathf.Clamp(throttle, -1f, 1f);
        inSteer = Mathf.Clamp(steer, -1f, 1f) * (invertSteer ? -1f : 1f);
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
    /// <summary>目前的轉向輸入（-1 左 ～ 1 右，玩家和 NPC 都一樣）。給車上的角色轉方向盤用。</summary>
    public float SteerAmount { get { return Mathf.Clamp(inSteer * steerSign, -1f, 1f); } }
    /// <summary>目前的油門輸入（-1 倒車 ～ 1）。給引擎聲用。</summary>
    public float ThrottleInput { get { return inThrottle; } }
    /// <summary>有沒有在踩煞車或拉手煞車。給輪胎聲用。</summary>
    public bool BrakeInput { get { return inBrake > 0.05f || inHandbrake; } }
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
        int bodyLikeN = 0, jellyN = 0;
        hasNano = false;
        float maxWheelR = 1f, wheelMulSum = 0f; int wheelCount = 0;
        int minWheelZ = int.MaxValue, maxWheelZ = int.MinValue;
        foreach (var kv in blocks)
        {
            BlockInfo info = kv.Value.GetComponent<BlockInfo>();
            info.cell = kv.Key;
            info.broken = false;
            info.chunk = null;
            if (info.def.IsBodyLike)
            {
                ApplyMaterial(info);
                bodyLikeN++;
                if (info.mat == 4) jellyN++;
                if (info.mat == 3) hasNano = true;
            }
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
        if (jellyN > 0 && jellyN * 2 >= bodyLikeN) jelly = true;   // 一半以上是果凍：整台 Q 彈晃動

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
        ApplyEngine();
        // 兩顆輪子、而且前後排成一直線 → 機車（要平衡）
        IsTwoWheel = wheels.Count == 2 && wheels[0].info.cell.x == wheels[1].info.cell.x;
        if (IsTwoWheel) maxSteerAngle *= twoWheelSteerMul;
        return true;
    }

    // ───────────────────────── 車體材質 ─────────────────────────
    // 主體、薄板換成這台車的材質：重量、耐撞照倍率（從零件表的原本數值算，重複組裝不會越乘越多）
    void ApplyMaterial(BlockInfo info)
    {
        var orig = CarLibrary.FindPart(info.def.PartKey) ?? info.def;
        int m = EquipmentCatalog.ClampMat(info.mat);
        if (m == 0) { info.def = orig; ResetPhys(info); return; }
        var d = orig.Clone();
        d.mass *= EquipmentCatalog.MatMassMul[m];
        d.strength *= EquipmentCatalog.MatStrengthMul[m];
        info.def = d;
        ResetPhys(info);
        if (m == 4)
        {
            if (jellyPhys == null)
                jellyPhys = new PhysicsMaterial("JellyBody") { bounciness = 0.85f, dynamicFriction = 0.4f, staticFriction = 0.4f, bounceCombine = PhysicsMaterialCombine.Maximum };
            foreach (var c in info.GetComponents<Collider>()) c.sharedMaterial = jellyPhys;
        }
    }

    /// <summary>撞到的是不是果凍方塊（果凍方塊撞到東西會彈開）。</summary>
    static bool JellyContact(Collision col)
    {
        for (int i = 0; i < col.contactCount; i++)
        {
            var bi = col.GetContact(i).thisCollider.GetComponent<BlockInfo>();
            if (bi != null && bi.mat == 4 && bi.def != null && bi.def.IsBodyLike) return true;
        }
        return false;
    }

    static void ResetPhys(BlockInfo info)
    {
        foreach (var c in info.GetComponents<Collider>()) if (c.sharedMaterial != null && c.sharedMaterial.name == "JellyBody") c.sharedMaterial = null;
    }

    // 奈米癒合：被撞掉的主體、薄板記住原本的位置，過一陣子自己飛回來黏好
    class NanoPiece { public BlockInfo block; public Vector3 localPos; public Quaternion localRot; public float brokeAt; public float flyStart = -1f; public Vector3 fromPos; public Quaternion fromRot; }
    readonly List<NanoPiece> nanoPieces = new List<NanoPiece>();
    const float NanoWait = 2.5f, NanoFly = 1.2f;

    void NanoRemember(BlockInfo b)
    {
        var t = mainChunk.transform;
        nanoPieces.Add(new NanoPiece
        {
            block = b,
            localPos = t.InverseTransformPoint(b.transform.position),
            localRot = Quaternion.Inverse(t.rotation) * b.transform.rotation,
            brokeAt = Time.time,
        });
    }

    void NanoStep()
    {
        if (nanoPieces.Count == 0 || mainChunk == null) return;
        var mt = mainChunk.transform;
        for (int i = nanoPieces.Count - 1; i >= 0; i--)
        {
            var p = nanoPieces[i];
            var b = p.block;
            if (b == null || b.chunk == null) { nanoPieces.RemoveAt(i); continue; }
            if (Time.time - p.brokeAt < NanoWait) continue;
            var debris = b.chunk;
            if (p.flyStart < 0f)
            {
                // 開始飛回來：碎塊變成不受物理影響，碰撞先關掉
                p.flyStart = Time.time;
                p.fromPos = b.transform.position; p.fromRot = b.transform.rotation;
                if (debris.rb != null) debris.rb.isKinematic = true;
                foreach (var c in b.GetComponents<Collider>()) c.enabled = false;
            }
            float k = Mathf.Clamp01((Time.time - p.flyStart) / NanoFly);
            float e = k * k * (3f - 2f * k);
            Vector3 target = mt.TransformPoint(p.localPos);
            Quaternion trot = mt.rotation * p.localRot;
            b.transform.SetPositionAndRotation(Vector3.Lerp(p.fromPos, target, e), Quaternion.Slerp(p.fromRot, trot, e));
            if (k < 1f) continue;

            // 黏回去
            b.transform.SetParent(mt, true);
            b.transform.SetPositionAndRotation(target, trot);
            debris.blocks.Remove(b);
            if (debris.blocks.Count == 0 && debris != mainChunk) { chunks.Remove(debris); Destroy(debris.gameObject); }
            b.chunk = mainChunk;
            b.broken = false;
            mainChunk.blocks.Add(b);
            CarShell.Unsolidify(b);   // 黏回去：換回原本跟旁邊連在一起的車殼
            foreach (var c in b.GetComponents<Collider>()) c.enabled = true;
            mainChunk.RefreshMass();
            RefreshIgnores();
            RecomputeBounds();
            nanoPieces.RemoveAt(i);
        }
    }

    // ───────────────────────── 特殊保險桿 ─────────────────────────
    /// <summary>撞到的點在不在車頭（最前面一格以內）。</summary>
    bool IsFrontPoint(Vector3 world)
    {
        if (mainChunk == null) return false;
        Vector3 l = mainChunk.transform.InverseTransformPoint(world);
        float front = forwardSign > 0f ? cachedBounds.max.z : -cachedBounds.min.z;
        return l.z * forwardSign > front - cellSize * 1.2f && l.y > cachedBounds.min.y + cellSize * 0.2f;
    }

    /// <summary>車頭撞到東西：鏟開、切開或彈開。回傳 true = 這次撞擊不算傷害。</summary>
    bool GuardHit(Collision col)
    {
        if (mainChunk == null || col.contactCount == 0) return false;
        var cp = col.GetContact(0);
        if (cp.normal.y > 0.6f || !IsFrontPoint(cp.point)) return false;   // 地面、不是車頭
        var rb = mainChunk.rb;
        Vector3 fwd = Vector3.ProjectOnPlane(mainChunk.transform.forward * forwardSign, Vector3.up).normalized;
        float speed = Mathf.Abs(Vector3.Dot(rb.linearVelocity, fwd));
        var npc = col.collider.GetComponentInParent<SimpleVehicle>();
        bool prop = npc == null && col.rigidbody != null && !col.rigidbody.isKinematic && col.collider.name.Contains("Barrel");
        switch (guardKind)
        {
            case 3:   // 鏟雪板：往旁邊鏟開
            {
                var other = npc != null ? npc.Body : prop ? col.rigidbody : null;
                if (other == null) return true;
                float side = Vector3.Dot(other.worldCenterOfMass - rb.worldCenterOfMass, mainChunk.transform.right) >= 0f ? 1f : -1f;
                Vector3 push = (mainChunk.transform.right * side * 0.9f + fwd * 0.6f + Vector3.up * 0.35f).normalized * (speed * 0.9f + 3f);
                other.AddForce(push, ForceMode.VelocityChange);
                other.AddTorque(Vector3.up * side * 2f, ForceMode.VelocityChange);
                return true;
            }
            case 4:   // 雷射：水平切成上下兩半（上半截往上飛）
            {
                if (npc != null)
                {
                    if (npc.TwoWheel) { npc.MarkPlayerHit(); npc.Wreck(); }   // 機車有騎士：只撞倒，不切
                    else LaserCut.Cut(npc.gameObject, Vector3.up, rb.linearVelocity);
                    return true;
                }
                if (prop) { LaserCut.Cut(col.rigidbody.gameObject, Vector3.up, rb.linearVelocity); return true; }
                return false;
            }
            case 5:   // 橡皮鴨鴨：嘎一聲彈開
            {
                if (Time.time < guardCooldown) return true;
                guardCooldown = Time.time + 0.35f;
                float dv = col.relativeVelocity.magnitude;
                rb.AddForce(-fwd * (Mathf.Min(dv, 12f) * 0.7f + 1.5f) + Vector3.up * 1.2f, ForceMode.VelocityChange);
                if (col.rigidbody != null && !col.rigidbody.isKinematic) col.rigidbody.AddForce(fwd * Mathf.Min(dv, 12f) * 0.4f, ForceMode.VelocityChange);
                LaserCut.Quack(cp.point);
                return true;
            }
        }
        return false;
    }

    // 風箏：開越快往上拉越大力（拉在車尾上方），也會往後拖
    void KiteStep()
    {
        if (mainChunk == null) return;
        var rb = mainChunk.rb;
        var t = mainChunk.transform;
        float v = rb.linearVelocity.magnitude;
        float lift = Mathf.Min(0.011f * v * v, 7.5f);
        Vector3 tail = t.TransformPoint(new Vector3(cachedBounds.center.x, cachedBounds.max.y, forwardSign > 0f ? cachedBounds.min.z : cachedBounds.max.z));
        rb.AddForceAtPosition(Vector3.up * lift * TotalMass, tail, ForceMode.Force);
        if (v > 0.5f) rb.AddForce(-rb.linearVelocity.normalized * 0.003f * v * v * TotalMass, ForceMode.Force);
    }

    // ───────────────────────── 果凍懸吊 ─────────────────────────
    // 落地時往上彈（會一直彈好幾下）；車身外觀照一個彈簧值壓扁、拉長（只動外觀，碰撞不變）。
    float jellyX, jellyV, lastVy;
    readonly Dictionary<Transform, Vector3> jellyPos = new Dictionary<Transform, Vector3>();
    readonly Dictionary<Transform, Vector3> jellyScale = new Dictionary<Transform, Vector3>();

    void JellyStep()
    {
        if (mainChunk == null) return;
        var rb = mainChunk.rb;
        float dt = Time.fixedDeltaTime, s = cellSize / 0.5f;
        float vy = rb.linearVelocity.y;
        float dvy = vy - lastVy;
        // 落地（往下掉得很快、突然停住）：彈回去
        if (lastVy < -2.5f * s && dvy > 2f * s) rb.AddForce(Vector3.up * (-lastVy) * 0.55f, ForceMode.VelocityChange);
        jellyV -= dvy * 0.05f;
        lastVy = vy;
        jellyV += (-160f * jellyX - 3f * jellyV) * dt;
        jellyX = Mathf.Clamp(jellyX + jellyV * dt, -0.3f, 0.3f);
    }

    void LateUpdate()
    {
        if (!jelly || mainChunk == null) return;
        Transform ct = mainChunk.transform;
        Vector3 c = cachedBounds.center;
        float x = jellyX;
        Vector3 S = new Vector3(1f + 0.5f * x, 1f - x, 1f + 0.5f * x);   // 壓扁時往兩邊胖
        foreach (var b in mainChunk.blocks)
        {
            if (b == null || b.broken) continue;
            Transform bt = b.transform;
            Vector3 pb = ct.InverseTransformPoint(bt.position);
            Vector3 delta = Vector3.Scale(pb - c, S) + c - pb;                // 方塊中心要移多少（車身座標）
            Vector3 offLocal = bt.InverseTransformVector(ct.TransformVector(delta));
            Vector3 f;
            Vector3 dx = ct.InverseTransformDirection(bt.right), dy = ct.InverseTransformDirection(bt.up), dz = ct.InverseTransformDirection(bt.forward);
            f = new Vector3(Abs3(dx, S), Abs3(dy, S), Abs3(dz, S));
            for (int i = 0; i < bt.childCount; i++)
            {
                Transform v = bt.GetChild(i);
                if (v.GetComponent<Collider>() != null) continue;
                Vector3 p0, s0;
                if (!jellyPos.TryGetValue(v, out p0)) { p0 = v.localPosition; jellyPos[v] = p0; jellyScale[v] = v.localScale; }
                s0 = jellyScale[v];
                v.localPosition = Vector3.Scale(p0, f) + offLocal;
                v.localScale = Vector3.Scale(s0, f);
            }
        }
    }

    static float Abs3(Vector3 d, Vector3 S) { return Mathf.Abs(d.x) * S.x + Mathf.Abs(d.y) * S.y + Mathf.Abs(d.z) * S.z; }

    // ───────────────────────── 引擎（EngineCatalog）─────────────────────────
    // 一台車只有一顆引擎零件（底盤自帶的動力另外算一顆）。沒裝引擎零件 = 汽油引擎的手感、沒有特殊效果。
    EngineDef engine;
    BlockInfo engineBlock;
    float engineTorqueMul = 1f;
    float turboSpool;            // 渦輪：0 → 1，油門踩越久越滿
    float windEnergy = 1f;       // 發條：1 = 剛上緊，越跑越少，停下來回滿
    readonly HashSet<Collider> ownColliders = new HashSet<Collider>();
    readonly RaycastHit[] hoverHits = new RaycastHit[8];
    float hoverBottomY;

    /// <summary>目前裝的引擎（沒裝引擎零件是 null）。</summary>
    public EngineDef Engine => engine;
    /// <summary>發條剩多少（0–1，給 HUD 用）。</summary>
    public float WindEnergy => windEnergy;
    public bool IsHovering => engine != null && engine.kind == EngineKind.Hover;

    void ApplyEngine()
    {
        engine = null; engineBlock = null; engineTorqueMul = 1f;
        if (mainChunk == null) return;
        foreach (var b in mainChunk.blocks)
            if (b.def.type == PartType.Engine) { engineBlock = b; engine = EngineCatalog.Of(b.def); break; }
        if (engine == null) return;
        topSpeed *= engine.speedMul;
        engineTorqueMul = engine.torqueMul;
        turboSpool = 0f; windEnergy = 1f;
        ownColliders.Clear();
        foreach (var c in GetComponentsInChildren<Collider>(true)) ownColliders.Add(c);
        foreach (var w in wheels) if (w.col != null) ownColliders.Add(w.col);
        if (engine.kind == EngineKind.Hover) hoverBottomY = WheelBottomLocalY();
    }

    /// <summary>這一格的引擎倍率：扭力、極速（渦輪、發條、電動會隨狀況變）。</summary>
    void EngineFactors(float speed, float topMs, float thr, bool hasPower, out float tq, out float sp)
    {
        tq = 1f; sp = 1f;
        if (engine == null) return;
        float dt = Time.fixedDeltaTime;
        switch (engine.kind)
        {
            case EngineKind.Turbo:
                turboSpool = Mathf.Clamp01(turboSpool + (Mathf.Abs(thr) > 0.1f && hasPower ? dt / 3.5f : -dt / 1.5f));
                tq = Mathf.Lerp(0.5f, 1.9f, turboSpool);
                sp = Mathf.Lerp(0.85f, 1f, turboSpool);
                break;
            case EngineKind.WindUp:
                bool moving = speed > 0.3f * cellSize / 0.5f;
                if (Mathf.Abs(thr) > 0.05f && hasPower) windEnergy -= dt / 10f;   // 一直踩：大約 10 秒就沒力
                else if (!moving) windEnergy += dt / 2.5f;                           // 停下來：2.5 秒上緊
                windEnergy = Mathf.Clamp01(windEnergy);
                tq = Mathf.Lerp(0.25f, 2.6f, windEnergy);
                sp = Mathf.Lerp(0.3f, 1.6f, windEnergy);
                break;
            default:
                if (engine.id == "Electric") tq = Mathf.Lerp(1.3f, 0.75f, Mathf.Clamp01(speed / topMs));   // 電動：起步最猛，越快越沒力
                break;
        }
    }

    /// <summary>噴射引擎：從引擎的位置往前直推（推力在車身後上方 → 很容易抬頭、翻車）。</summary>
    void JetThrust(float thr)
    {
        if (thr <= 0.01f || mainChunk == null || engineBlock == null || engineBlock.chunk != mainChunk) return;
        var rb = mainChunk.rb;
        float s = cellSize / 0.5f;
        Vector3 fwd = mainChunk.transform.forward * forwardSign;
        // 每一顆噴射引擎各推一次（放兩顆就兩倍推力）
        foreach (var b in mainChunk.blocks)
            if (b != null && !b.broken && b.def.type == PartType.Engine)
                rb.AddForceAtPosition(fwd * thr * TotalMass * 12f * s, b.transform.position, ForceMode.Force);
    }

    /// <summary>
    /// 反重力：四個角往下打射線，像彈簧一樣把車身撐在地面上方（不靠輪子）；
    /// 油門直接往前推、方向鍵直接轉車頭；側向幾乎沒摩擦力，轉彎會一直滑。
    /// </summary>
    void HoverStep(float thr, bool braking, float topMs)
    {
        var rb = mainChunk.rb;
        var t = mainChunk.transform;
        float s = cellSize / 0.5f;
        float m = TotalMass;
        Bounds lb = cachedBounds;
        float gap = 0.45f * s;   // 輪子底部離地多高
        float shrink = 0.8f;
        Vector3 c = lb.center;
        Vector2[] k = { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1) };
        foreach (var q in k)
        {
            Vector3 local = new Vector3(c.x + q.x * lb.extents.x * shrink, hoverBottomY, c.z + q.y * lb.extents.z * shrink);
            Vector3 p = t.TransformPoint(local);
            float h = GroundBelow(p + Vector3.up * 0.5f * s, 4f * s) - 0.5f * s;
            if (h > 3.5f * s) continue;   // 底下沒有地面：自由落下
            float vy = Vector3.Dot(rb.GetPointVelocity(p), Vector3.up);
            float acc = Mathf.Clamp(Physics.gravity.magnitude + (gap - h) * 45f / s - vy * 7f, 0f, 60f);
            rb.AddForceAtPosition(Vector3.up * acc * m * 0.25f, p, ForceMode.Force);
        }

        // 扶正（只擋前後左右傾，不擋轉向）
        Vector3 av = rb.angularVelocity;
        Vector3 tilt = Vector3.Cross(t.up, Vector3.up);
        rb.AddTorque(tilt * 30f - (av - Vector3.up * av.y) * 5f, ForceMode.Acceleration);

        Vector3 fwd = Vector3.ProjectOnPlane(t.forward * forwardSign, Vector3.up).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Vector3 v = rb.linearVelocity;
        float vF = Vector3.Dot(v, fwd), vR = Vector3.Dot(v, right);
        float accel = 6f * s * engineTorqueMul;
        if (!braking && ((thr > 0f && vF < topMs) || (thr < 0f && vF > -topMs * 0.4f)))
            rb.AddForce(fwd * thr * accel * m, ForceMode.Force);
        // 方向鍵直接轉車頭（倒車時反過來）
        float yawTarget = inSteer * steerSign * 1.6f * (vF < -0.3f ? -1f : 1f);
        rb.AddTorque(Vector3.up * (yawTarget - av.y) * 5f, ForceMode.Acceleration);
        // 側滑：只有一點點側向阻力；煞車＝整台慢下來
        rb.AddForce(-right * vR * 0.6f * m, ForceMode.Force);
        Vector3 flat = Vector3.ProjectOnPlane(v, Vector3.up);
        rb.AddForce(-flat * (braking ? 2.5f : 0.15f) * m, ForceMode.Force);
    }

    /// <summary>從 origin 往下多遠碰到「不是自己的」東西（沒碰到回傳很大的數）。</summary>
    float GroundBelow(Vector3 origin, float maxDist)
    {
        int n = Physics.RaycastNonAlloc(origin, Vector3.down, hoverHits, maxDist, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var col = hoverHits[i].collider;
            if (col == null || ownColliders.Contains(col) || col.attachedRigidbody == MainBody) continue;
            if (hoverHits[i].distance < best) best = hoverHits[i].distance;
        }
        return best;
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
                foreach (var b in comps[i]) { c.blocks.Remove(b); CarShell.Solidify(b); }   // 斷開的那一群：主體變完整方塊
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

    // ───────── 水晶球方向盤：穿透障礙物（3 次） ─────────
    // 車子附近有 Rigidbody 的東西（NPC 車、行人、三角錐、瓦斯桶、別人掉的零件……）全部跟自己的碰撞體互相忽略；
    // 沒有 Rigidbody 的（地面、建築、路燈）照樣會撞。自己車上的東西（乘客、貨物、零件）不算。
    // 真的穿進某個東西裡面才算用掉一次（0.6 秒內連續穿過的算同一次，例如行人的手腳、一堆瓦斯桶）；
    // 穿的時候整台車變成粉紫色的靈魂狀態（GhostAura）。用完 3 次：等車子從東西裡完全出來，
    // 水晶球碎掉（音效＋碎片），碰撞恢復，左右顛倒也解除，方向變回正常。
    readonly HashSet<Collider> ghostIgnored = new HashSet<Collider>();
    readonly List<Collider> ghostOwn = new List<Collider>();
    readonly List<Collider> ghostPairA = new List<Collider>(), ghostPairB = new List<Collider>();   // 忽略過的碰撞（碎掉時要還原）
    readonly HashSet<Object> ghostCounted = new HashSet<Object>();
    static readonly Collider[] ghostBuf = new Collider[96];
    int ghostOwnCount = -1;
    float ghostLastCount = -99f;
    bool ghostBreakPending;

    void GhostStep()
    {
        if (mainChunk == null || mainChunk.rb == null) return;
        // 自己的碰撞體變了（撞斷、零件掉了）：重新整理
        GetComponentsInChildren(true, ghostOwn);
        if (ghostOwn.Count != ghostOwnCount) { ghostOwnCount = ghostOwn.Count; ghostIgnored.Clear(); }

        Vector3 c = mainChunk.rb.worldCenterOfMass;
        float r = 6f + mainChunk.rb.linearVelocity.magnitude * 0.3f;   // 開越快看越遠，免得高速時來不及
        int n = Physics.OverlapSphereNonAlloc(c, r, ghostBuf, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var o = ghostBuf[i];
            if (o == null || o.isTrigger || o.attachedRigidbody == null) continue;
            if (o.transform.IsChildOf(transform)) continue;   // 自己車上的
            if (!ghostIgnored.Add(o)) continue;
            foreach (var mine in ghostOwn)
                if (mine != null && !mine.isTrigger) { Physics.IgnoreCollision(mine, o, true); ghostPairA.Add(mine); ghostPairB.Add(o); }
        }

        // 車子現在佔的範圍
        Bounds car = default(Bounds);
        bool any = false;
        foreach (var mine in ghostOwn)
        {
            if (mine == null || mine.isTrigger || !mine.enabled) continue;
            if (!any) { car = mine.bounds; any = true; } else car.Encapsulate(mine.bounds);
        }
        if (!any) return;
        car.Expand(-0.2f);   // 擦邊不算

        bool inside = false;
        for (int i = 0; i < n; i++)
        {
            var o = ghostBuf[i];
            if (o == null || o.isTrigger || o.attachedRigidbody == null || o.transform.IsChildOf(transform)) continue;
            if (!o.bounds.Intersects(car)) continue;
            inside = true;
            var npc = o.GetComponentInParent<SimpleVehicle>();
            Object key = npc != null ? (Object)npc : o.attachedRigidbody;
            if (ghostCounted.Add(key) && Time.time - ghostLastCount > 0.6f && !ghostBreakPending)
            {
                ghostLastCount = Time.time;
                ghostCharges--;
                Sfx.Play("ghost_pass", 0.8f, 1f, 0.08f, 0.2f);
                var lv = FindAnyObjectByType<LevelRunner>();
                // 剩幾次／總共幾次：用一次 2/3、再一次 1/3、用完 0/3
                int left = Mathf.Clamp(ghostCharges, 0, GhostChargesMax);
                if (lv != null && lv.Hud != null) lv.Hud.Banner("靈魂穿透 " + left + "/" + GhostChargesMax, new Color(0.85f, 0.5f, 1f));
                if (ghostCharges <= 0) ghostBreakPending = true;
            }
        }
        if (inside) GhostAura.For(this).Keep(0.35f);

        // 用完了：等車子完全從東西裡出來才碎（不然碰撞一恢復，兩台車卡在一起會被彈飛）
        if (ghostBreakPending && !inside) BreakCrystal();
    }

    void BreakCrystal()
    {
        ghostBreakPending = false;
        ghostThrough = false;
        invertSteer = false;   // 水晶球碎了：方向恢復正常（往左打就往左）
        inSteer = -inSteer;   // 這一格就照正常方向
        for (int i = 0; i < ghostPairA.Count; i++)
            if (ghostPairA[i] != null && ghostPairB[i] != null) Physics.IgnoreCollision(ghostPairA[i], ghostPairB[i], false);
        ghostPairA.Clear(); ghostPairB.Clear();
        ghostIgnored.Clear();
        GhostAura.For(this).Shatter();
        var lv = FindAnyObjectByType<LevelRunner>();
        if (lv != null && lv.Hud != null) lv.Hud.Banner("水晶球碎了！方向恢復正常", new Color(0.85f, 0.5f, 1f));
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

    float impactSfxAt;

    /// <summary>撞擊聲：只看撞進去的速度（垂直於接觸面），開在地上滑過去不算。</summary>
    void ImpactSound(Collision col)
    {
        if (col.contactCount == 0 || Time.time < impactSfxAt) return;
        var cp = col.GetContact(0);
        float v = Mathf.Abs(Vector3.Dot(col.relativeVelocity, cp.normal));
        if (v < 3f) return;
        impactSfxAt = Time.time + 0.15f;
        if (v > 11f) Sfx.At("crash_heavy", cp.point, Mathf.Clamp01(0.4f + v / 30f));
        else Sfx.At("crash_light", cp.point, Mathf.Clamp01(v / 11f) * 0.8f);
        // 撞到牆、房子這種固定不動的東西（沒有剛體、接觸面不是地面）：再疊一層水泥／磚塊碎裂聲
        if (v > 6f && col.rigidbody == null && Mathf.Abs(cp.normal.y) < 0.6f)
            Sfx.At("break_rock", cp.point, Mathf.Clamp01(v / 20f), 1f, 0.1f, 0.1f);
    }

    public void ReportImpact(Collision col)
    {
        ImpactSound(col);
        // 機車：被撞或撞到牆（接觸面是側面／正面，不是地面）超過 crashImpactDv 就摔車
        if (IsTwoWheel && !crashed && mainChunk != null && col.contactCount > 0 && Mathf.Abs(col.GetContact(0).normal.y) < 0.7f)
        {
            float dv = col.impulse.magnitude / Mathf.Max(0.01f, mainChunk.rb.mass);
            if (dv > crashImpactDv) Crash(col.GetContact(0).point);
        }
        // 果凍：撞到東西就抖一下
        if (jelly && mainChunk != null) jellyV += Mathf.Min(col.impulse.magnitude / Mathf.Max(0.01f, mainChunk.rb.mass), 8f) * 0.15f;
        // 果凍車身：撞到牆、車子（不是地面）會被彈開
        if (mainChunk != null && col.contactCount > 0 && Time.time > matBounceCooldown && JellyContact(col))
        {
            var cp0 = col.GetContact(0);
            if (Mathf.Abs(cp0.normal.y) < 0.6f)
            {
                float dv = col.relativeVelocity.magnitude;
                if (dv > 1.5f)
                {
                    matBounceCooldown = Time.time + 0.25f;
                    Vector3 away = cp0.normal; if (Vector3.Dot(away, mainChunk.rb.worldCenterOfMass - cp0.point) < 0f) away = -away;
                    mainChunk.rb.AddForce(away * Mathf.Min(dv, 12f) * 0.7f + Vector3.up * 1f, ForceMode.VelocityChange);
                }
            }
        }

        if (guardKind >= 3 && GuardHit(col)) return;   // 鏟雪板、雷射、橡皮鴨鴨：車頭不會撞壞

        var sums = new Dictionary<BlockInfo, float>();
        var points = new Dictionary<BlockInfo, Vector3>();
        for (int i = 0; i < col.contactCount; i++)
        {
            ContactPoint cp = col.GetContact(i);
            if (fallImmune && cp.normal.y > 0.6f) continue;   // 力場懸吊：從下面撞上來的（落地）不算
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
            // 零件模型有分塊（Piece_*）：撞得夠大力，撞擊點附近的碎塊先噴掉（還沒撞散也會爛）
            if (kv.Value > limit * shatterStart && !(bi.mat == 3 && bi.def.IsBodyLike)) Shatter(bi, points[bi], kv.Value / limit);   // 奈米：整塊飛走再飛回來，不碎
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
        if (changed) ChassisCollapse();
        if (changed)
        {
            AttachWheels();
            RefreshIgnores();
            RecountDrive();
            RecomputeBounds();
        }
    }

    /// <summary>
    /// 四輪車：底座撞壞，或上面的東西跟底座斷開 → 沒連在底座上的零件全部解體（底座壞掉的話連輪子都飛掉）。
    /// </summary>
    void ChassisCollapse()
    {
        if (IsTwoWheel) return;
        BlockInfo ch = null;
        foreach (var c in chunks)
            foreach (var b in c.blocks)
                if (b != null && b.def != null && b.def.chassisId != null) ch = b;
        if (ch == null) return;   // 沒有底座的車（舊存檔）照原本的規則
        bool chassisGone = ch.broken;
        var victims = new List<BlockInfo>();
        foreach (var c in chunks)
            foreach (var b in c.blocks)
            {
                if (b == null || b.broken) continue;
                if (b.def.IsWheel && !chassisGone) continue;           // 底座還在：輪子留在底座上
                if (!chassisGone && b.chunk == ch.chunk) continue;     // 還連在底座上的不拆
                victims.Add(b);
            }
        Vector3 center = ch.transform.position - Vector3.up * cellSize;
        foreach (var v in victims)
            if (!v.broken) BreakBlock(v, center + Random.insideUnitSphere * cellSize);
        if (mainChunk == null || mainChunk.blocks.Count == 0) PickMainChunk();
    }

    /// <summary>主車體不見了：改用有底座的那一塊（底座撞爛也算），沒有就挑最重的。</summary>
    void PickMainChunk()
    {
        VehicleChunk best = null; float bestM = -1f;
        foreach (var c in chunks)
        {
            if (c == null || c.blocks.Count == 0 || c.rb == null) continue;
            bool hasChassis = false;
            foreach (var b in c.blocks) if (b != null && b.def != null && b.def.chassisId != null) { hasChassis = true; break; }
            float m = c.rb.mass + (hasChassis ? 100000f : 0f);
            if (m > bestM) { bestM = m; best = c; }
        }
        mainChunk = best;
    }

    void BreakBlock(BlockInfo b, Vector3 point)
    {
        b.broken = true;
        Sfx.At(b.mat == 5 ? "break_glass" : b.mat == 1 ? "break_wood" : "break_metal", point, 0.75f, 1f, 0.15f, 0.06f);   // 玻璃碎、木頭裂、金屬噹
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

        bool nano = b.mat == 3 && b.def.IsBodyLike && b.chunk != null && b.chunk == mainChunk;
        if (nano) NanoRemember(b);
        else Shatter(b, point, 99f);
        CarShell.Solidify(b);   // 掉下來的主體、薄板變成完整的方塊（不然只剩外面幾面，像空殼）   // 整個零件撞散：分塊全部炸開
        if (b.def.chassisId != null && IsTwoWheel) { ChassisBroken = true; crashed = true; }   // 機車底盤撞爛：整台報銷
        VehicleChunk old = b.chunk;
        if (old == null) return;
        old.blocks.Remove(b);

        VehicleChunk debris = CreateChunk(new List<BlockInfo> { b }, old);
        debris.rb.linearVelocity += dir * burstSpeed;

        if (old.blocks.Count == 0)
        {
            chunks.Remove(old);
            Destroy(old.gameObject);
            if (old == mainChunk) PickMainChunk();   // 主車體整塊拆光了：鏡頭改跟剩下的（不然鏡頭會掉到地圖底下）
        }
        else
        {
            Resplit(old);
        }
    }

    // ───────────────────────── 分塊碎裂 ─────────────────────────
    // 零件模型裡名字是 Piece_ 開頭的子物件（Blender 分好塊，例如速克達的後照鏡、座墊、前車殼）。
    // 撞擊力 / 耐受力 = ratio：超過 shatterStart 就把撞擊點附近的碎塊噴掉，越大力範圍越大；ratio ≥ 1（零件撞散）全部噴掉。
    // 碎塊只是外觀，不影響重量和碰撞；過幾秒自己消失。
    void Shatter(BlockInfo b, Vector3 point, float ratio)
    {
        if (b == null) return;
        var list = new List<MeshRenderer>();
        foreach (var r in b.GetComponentsInChildren<MeshRenderer>())
            if (r.name.StartsWith("Piece_")) list.Add(r);
        if (list.Count == 0) return;
        int total;
        if (!pieceTotal.TryGetValue(b, out total)) { total = list.Count; pieceTotal[b] = total; }   // 第一次被撞時記下原本有幾塊

        float radius = cellSize * (1.5f + 5f * Mathf.Min(ratio, 1f));
        Rigidbody body = b.chunk != null ? b.chunk.rb : null;
        Vector3 baseVel = body != null ? body.GetPointVelocity(point) : Vector3.zero;
        Collider[] own = GetComponentsInChildren<Collider>();
        int left = list.Count;
        foreach (var r in list)
        {
            Vector3 c = r.bounds.center;
            if (ratio < 1f && (c - point).magnitude > radius) continue;
            DetachPiece(r, c - point, baseVel, ratio, own);
            left--;
        }

        // 外觀碎掉超過 crumbleFraction：這個零件真的撞散（不然輪子、乘客、籃子會黏在看不見的底盤上）
        if (!b.broken && left <= total * (1f - crumbleFraction) && pendingSet.Add(b))
            pending.Add(new PendingBreak { block = b, point = point });
    }

    readonly Dictionary<BlockInfo, int> pieceTotal = new Dictionary<BlockInfo, int>();

    static void DetachPiece(MeshRenderer r, Vector3 away, Vector3 baseVel, float ratio, Collider[] own)
    {
        var go = r.gameObject;
        go.transform.SetParent(null, true);
        go.name = "Debris_" + go.name.Substring(6);   // 改名：不會再被當成還沒掉的碎塊
        var col = go.AddComponent<BoxCollider>();      // 自動貼合網格大小
        foreach (var o in own) if (o != null) Physics.IgnoreCollision(col, o);   // 不要卡在車上爆開
        var rb = go.AddComponent<Rigidbody>();
        rb.mass = 0.15f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        Vector3 dir = away.sqrMagnitude > 1e-4f ? away.normalized : Random.onUnitSphere;
        dir = (dir + Vector3.up * 0.6f + Random.insideUnitSphere * 0.35f).normalized;
        rb.linearVelocity = baseVel + dir * Random.Range(1.5f, 1.5f + 2.5f * Mathf.Min(ratio, 2f));
        rb.angularVelocity = Random.insideUnitSphere * 10f;
        Destroy(go, 10f + Random.value * 3f);
    }

    // ───────────────────────── 駕駛 ─────────────────────────

    bool carAudioAdded;

    void FixedUpdate()
    {
        if (!carAudioAdded) { carAudioAdded = true; if (GetComponent<CarAudio>() == null) gameObject.AddComponent<CarAudio>(); }   // 引擎聲、輪胎聲
        ProcessPending();

        int driveWheels = CountDriveWheels();
        bool hover = IsHovering && mainChunk != null && engineBlock != null && engineBlock.chunk == mainChunk && !engineBlock.broken;
        bool hasPower = Fuel > 0f && EngineCount > 0 && (driveWheels > 0 || hover);
        float torquePerWheel = hasPower && driveWheels > 0 ? EngineCount * enginePower * tireTorqueMul * engineTorqueMul / driveWheels : 0f;

        // 下雨了：輪胎換成濕地摩擦力
        if (CityWeather.Wet != tiresWet) { tiresWet = CityWeather.Wet; SetTireMaterials(); }

        bool braking = inBrake > 0.05f || inHandbrake;
        float thr = braking ? 0f : inThrottle;   // 煞車優先於油門

        // 前輪轉角：速度越快，能轉的角度越小
        float speed = mainChunk != null ? mainChunk.rb.linearVelocity.magnitude : 0f;
        float topMs = Mathf.Max(EstimatedMaxSpeedKmh / 3.6f, 1f);
        // 機車：方向鍵是數位的（一按就 100%），先平滑成慢慢打方向
        if (IsTwoWheel && bikeAssist)
        {
            float rate = Mathf.Abs(inSteer) > Mathf.Abs(bikeSteer) && Mathf.Sign(inSteer) == Mathf.Sign(bikeSteer == 0f ? inSteer : bikeSteer) ? bikeSteerRise : bikeSteerReturn;
            bikeSteer = Mathf.MoveTowards(bikeSteer, inSteer, rate * Time.fixedDeltaTime);
        }
        else bikeSteer = inSteer;
        float steerAngle = bikeSteer * maxSteerAngle
                         * Mathf.Lerp(1f, highSpeedSteerFactor, Mathf.Clamp01(speed / topMs))
                         * steerSign;

        if (jelly) JellyStep();
        if (kite) KiteStep();
        if (hasNano) NanoStep();
        if (ghostThrough) GhostStep();

        // 引擎：渦輪／發條／電動的倍率；噴射往前推；反重力整台浮起來（輪子只是掛著空轉）
        float eTq, eSp;
        EngineFactors(speed, topMs, thr, hasPower, out eTq, out eSp);
        torquePerWheel *= eTq;
        if (hasPower && engine != null && engine.kind == EngineKind.Jet) JetThrust(thr);
        if (hover && hasPower)
        {
            HoverStep(thr, braking, topMs);
            foreach (var w in wheels)
            {
                if (w.joint == null) continue;
                JointMotor fm = w.joint.motor; fm.force = 0f; fm.targetVelocity = 0f; w.joint.motor = fm;
            }
            return;
        }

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
                m.targetVelocity = thr * topSpeed * eSp * forwardSign;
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

        if (IsTwoWheel) { if (bikeAssist && !tireStrafe) BikeAssist(speed, topMs); Balance(); }
    }

    // ───────────────────────── 機車操控輔助 ─────────────────────────
    // 物理輪胎（球形碰撞＋摩擦）沒有「側向抓地」的輪胎模型：後輪一滑就變成動摩擦，甩起來停不住。
    // 這裡像 GTA 一樣直接控制車頭：轉速 = 速度 × tan(前輪角) ÷ 軸距（腳踏車模型），再用側向加速度上限壓住；
    // 側滑速度每格吃掉一部分 → 車子往車頭方向走，不會打滑外拋。只在輪子著地時作用（飛起來、摔車不管）。
    void BikeAssist(float speed, float topMs)
    {
        if (mainChunk == null || crashed || wheels.Count < 2 || wheels[0].rb == null || wheels[1].rb == null || !BikeGrounded()) return;
        var rb = mainChunk.rb;
        float dt = Time.fixedDeltaTime;
        Vector3 fwd = Vector3.ProjectOnPlane(mainChunk.transform.forward, Vector3.up);
        if (fwd.sqrMagnitude < 0.01f) return;
        fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Vector3 v = rb.linearVelocity;
        float vF = Vector3.Dot(v, fwd);

        // 目標轉速（往右為正）：D 就是往右，不管模型的 steerSign
        float L = Mathf.Max(0.5f, Vector3.Distance(wheels[0].rb.position, wheels[1].rb.position));
        float ang = bikeSteer * maxSteerAngle * Mathf.Lerp(1f, highSpeedSteerFactor, Mathf.Clamp01(speed / topMs)) * Mathf.Deg2Rad;
        float yaw = vF * Mathf.Tan(ang) / L;
        float yawMax = bikeMaxLatAcc / Mathf.Max(Mathf.Abs(vF), 1f);
        yaw = Mathf.Clamp(yaw, -yawMax, yawMax);
        float wy = rb.angularVelocity.y;
        rb.angularVelocity += Vector3.up * ((yaw - wy) * (1f - Mathf.Exp(-bikeYawResponse * dt)));

        // 吃掉側滑
        float vSide = Vector3.Dot(v, right);
        rb.linearVelocity -= right * (vSide * (1f - Mathf.Exp(-bikeGrip * dt)));
    }

    bool BikeGrounded()
    {
        foreach (var w in wheels)
        {
            if (w.rb == null || w.chunk != mainChunk) continue;
            var sc = w.col as SphereCollider;
            float r = sc != null ? sc.radius * w.info.transform.lossyScale.x : 0.3f;
            if (Physics.Raycast(w.rb.position, Vector3.down, r + 0.2f, ~0, QueryTriggerInteraction.Ignore)) return true;
        }
        return false;
    }

    // ───────────────────────── 兩輪平衡 ─────────────────────────

    void Balance()
    {
        if (mainChunk == null) return;
        var rb = mainChunk.rb;
        var t = mainChunk.transform;
        float dt = Time.fixedDeltaTime;

        if (crashed) return;   // 倒了就是倒了：扶正力不再開（城市判翻車；車廠按 T 回組裝會重新擺好）

        // 重心放在路面高度：過彎的離心力和地面摩擦力在同一個高度，不會把車子往外甩倒；再往下一點點當不倒翁（停著不倒）。
        // 只有「載貨疊高」多出來的重心高度照算 → 疊越高越晃、越容易摔。
        mainChunk.RefreshMass();
        Vector3 c = rb.centerOfMass;
        float ground = WheelBottomLocalY();
        if (baseComHeight < 0f) baseComHeight = c.y - ground;            // 第一次：空車重心離地多高
        float extra = Mathf.Max(0f, (c.y - ground) - baseComHeight);     // 載貨墊高了多少
        rb.centerOfMass = new Vector3(c.x, ground - keelCells * cellSize + extra, c.z);

        // 左右晃的阻尼（不然會像鐘擺一直擺）
        Vector3 fwd = t.forward;
        float rate = Vector3.Dot(rb.angularVelocity, fwd);
        rb.angularVelocity -= fwd * rate * Mathf.Clamp01(rollDamping * dt);

        Vector3 flatFwd = Vector3.ProjectOnPlane(fwd, Vector3.up);
        if (flatFwd.sqrMagnitude > 0.01f)
        {
            flatFwd.Normalize();
            LeanDeg = -Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(t.up, flatFwd), flatFwd);   // 正＝往右壓
            // 過彎壓車：輪子是球形碰撞，車子不會自己壓，這裡補一個「往目標角度轉」的力。
            // 目標 = atan(速度 × 轉彎角速度 / g)，往彎內；低速（撐腳）不壓。
            float spd = Vector3.Dot(rb.linearVelocity, flatFwd);
            float want = Mathf.Atan2(spd * rb.angularVelocity.y, 9.81f) * Mathf.Rad2Deg * Mathf.Clamp01((Mathf.Abs(spd) - 1f) / 4f);
            targetLean = Mathf.Lerp(targetLean, Mathf.Clamp(want, -maxLeanDeg, maxLeanDeg), Mathf.Clamp01(dt * 5f));
            float acc = -leanGain * (targetLean - LeanDeg) * Mathf.Deg2Rad;   // 繞車頭軸轉「負」的角度 = 往右倒
            rb.AddTorque(fwd * Mathf.Clamp(acc, -30f, 30f), ForceMode.Acceleration);
        }
        if (Time.time > crashGraceUntil && Vector3.Angle(t.up, Vector3.up) > crashTiltDeg) Crash(t.position + t.up);
    }

    float baseComHeight = -1f;


    // 輪子最低點（貼地的地方）在主車體座標裡的高度
    float WheelBottomLocalY()
    {
        var t = mainChunk.transform;
        float sum = 0f; int n = 0;
        foreach (var w in wheels)
        {
            if (w.rb == null || w.chunk != mainChunk) continue;
            var sc = w.col as SphereCollider;
            float r = sc != null ? sc.radius * w.info.transform.lossyScale.x : 0f;
            sum += t.InverseTransformPoint(w.rb.position).y - r; n++;
        }
        return n > 0 ? sum / n : 0f;
    }

    /// <summary>
    /// 整台車被打爛（小孩反擊彩蛋）：離 point 最近的方塊先散，打散 (1 - keepFraction) 的方塊，
    /// 全部的碎塊、輪胎再往 push 方向噴飛＋亂轉。
    /// </summary>
    public void BlowApart(Vector3 point, Vector3 push, float keepFraction = 0.15f)
    {
        var list = new List<BlockInfo>();
        foreach (var c in chunks) if (c != null) foreach (var b in c.blocks) if (b != null && !b.broken) list.Add(b);
        list.Sort((a, b) => (a.transform.position - point).sqrMagnitude.CompareTo((b.transform.position - point).sqrMagnitude));
        int n = Mathf.CeilToInt(list.Count * (1f - keepFraction));
        for (int i = 0; i < n; i++) if (list[i] != null && !list[i].broken) BreakBlock(list[i], point);
        float m = push.magnitude;
        foreach (var c in chunks)
        {
            if (c == null || c.rb == null) continue;
            c.rb.linearVelocity += push + Random.insideUnitSphere * m * 0.25f;
            c.rb.angularVelocity += Random.insideUnitSphere * 6f;
        }
        foreach (var w in wheels) if (w.rb != null) w.rb.linearVelocity += push * 0.8f + Random.insideUnitSphere * 3f;
    }

    /// <summary>摔車：扶正力關掉，往撞擊的反方向推倒。</summary>
    public void Crash(Vector3 hitPoint)
    {
        if (!IsTwoWheel || crashed || mainChunk == null) return;
        crashed = true;
        mainChunk.RefreshMass();   // 重心回到真正的位置 → 真的倒下去
        var t = mainChunk.transform;
        float side = Vector3.Dot(hitPoint - t.position, t.right) >= 0f ? 1f : -1f;   // 右邊被撞 → 往左倒
        mainChunk.rb.AddTorque(t.forward * side * 2.5f, ForceMode.VelocityChange);
    }

    void OnDestroy()
    {
        foreach (var c in chunks)
            if (c != null) Destroy(c.gameObject);
        foreach (var w in wheels)
            if (w.knuckle != null) Destroy(w.knuckle.gameObject);
    }

    GUIStyle hudBox;

    /// <summary>時速框這一格在螢幕上的位置（GUI 座標：原點左上）。氣象快報用來避開它。</summary>
    public static Rect HudScreenRect;
    RectTransform statusPanel;
    float statusLookAt;

    RectTransform StatusPanel()
    {
        if (statusPanel == null && Time.unscaledTime >= statusLookAt)
        {
            statusLookAt = Time.unscaledTime + 1f;
            var go = GameObject.Find("StatusBg");
            statusPanel = go != null ? go.transform as RectTransform : null;
        }
        return statusPanel != null && statusPanel.gameObject.activeInHierarchy ? statusPanel : null;
    }

    void OnGUI()
    {
        if (!showHud || mainChunk == null) return;
        if (FactoryExitCutscene.AnyPlaying) return;   // 出車過場不顯示時速框

        // 底部只放時速；操作說明移到畫面上方（車廠選單的操作指南）
        string warn = EngineCount == 0 ? "主車體沒有引擎"
                    : CountDriveWheels() == 0 ? "主車體沒有輪胎"
                    : (useFuel && Fuel <= 0f) ? "沒油了"
                    : null;
        // 漫畫風（UiKit.Comic）：米白圓角框＋墨線＋右下硬陰影、粉圓字型，放在分格框上面
        bool comic = UiKit.Comic;
        float ui = Screen.height / 1080f;   // 跟 uGUI 一樣以 1080p 為準縮放
        float w = 300f * (comic ? ui * 1.35f : 1f);
        // 有左下乘客欄（舒適度那一排）就跟它一樣寬
        var st = StatusPanel();
        Vector3[] stc = null;
        if (st != null)
        {
            stc = new Vector3[4];
            st.GetWorldCorners(stc);   // Overlay 畫布：螢幕像素，原點在左下；GUI 的原點在左上
            w = stc[2].x - stc[0].x;
        }
        float h = (46f + (useFuel ? 22f : 0f) + (warn != null ? 26f : 0f)) * (comic ? ui * 1.35f : 1f);
        float bottom = comic ? (UiKit.FrameGutter + UiKit.FrameLine + 24f) * ui : 10f;
        Rect r = new Rect((Screen.width - w) / 2f, Screen.height - h - bottom, w, h);
        // 有左下乘客欄（舒適度那一排，LevelHud 的 StatusBg）：疊在它正上方，左右對齊、一樣寬。
        // 沒有乘客欄（車廠試駕、自由開）：直接降到左下角底部
        r.x = 24f * ui;
        r.y = Screen.height - 24f * ui - h;
        if (stc != null)
        {
            r.x = stc[0].x;
            r.y = Screen.height - stc[1].y - h - 10f * ui;
        }
        HudScreenRect = r;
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