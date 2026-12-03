using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 乘客與貨物的物理判定（G 力），還有翻車、車壞、抵達終點。
///   G 力 = 主車體加速度（低通濾波 0.1 秒）÷ 9.81
///   垂直方向（顛簸）會先乘上避震比例 GScale 才傳到車內
///   水平方向（急煞、急轉）直接傳到乘客；沒有固定網的貨物超過 slideG 就飛出去
/// 乘客、貨物會真的坐在座椅/載物籃上，失敗時被甩出去。
/// </summary>
public class TripMonitor : MonoBehaviour
{
    public class Rider
    {
        public PassengerSpec spec;
        public float comfort = 100f;
        public bool covered;
        public Transform seat;
        public GameObject visual;
        public float lossBump, lossBrake, lossRain;
        public float peakG;
        public float wetSeconds;
    }

    public class Load
    {
        public CargoSpec spec;
        public float integrity = 100f;
        public bool covered, secured;
        public Transform box;
        public GameObject visual;
        public float lossBump, lossBrake, lossRain;
        public float peakG;
        public float wetSeconds;
    }

    public readonly List<Rider> riders = new List<Rider>();
    public readonly List<Load> loads = new List<Load>();

    public float Speed { get; private set; }          // 前進速度 m/s
    public float HorizontalG { get; private set; }
    public float VerticalG { get; private set; }
    public float PassengerG { get; private set; }     // 傳到乘客的 G（垂直已乘避震）
    public float PeakHorizontalG { get; private set; }
    public float PeakVerticalG { get; private set; }
    public float MinComfort { get; private set; } = 100f;
    public float MinIntegrity { get; private set; } = 100f;
    public bool InRain { get; private set; }
    public float FlipTimer { get; private set; }
    public string LastFlipContext;

    LevelRunner level;
    Vector3 vPrev;
    bool hasPrev;
    Vector3 accF, accSlow;   // 0.1 秒（舒適度）與 0.25 秒（甩飛、貨物滑出）的濾波
    public float PassengerGSlow { get; private set; }
    public float HorizontalGSlow { get; private set; }
    float brokenTimer;
    float lastSpikeLog = -10f;
    float graceTimer = 1.5f;   // 剛生成時車子會落地彈一下，不算

    public void Setup(LevelRunner lv)
    {
        level = lv;
        var c = lv.commission;
        var car = lv.Car;
        var map = new Dictionary<Vector3Int, PartDef>();
        foreach (var b in TestDriveSession.Blueprint.blocks)
        {
            var d = CarLibrary.FindPart(b.part);
            if (d != null) map[new Vector3Int(b.x, b.y, b.z)] = d;
        }

        // 座椅與載物籃（前面的先坐）
        var seats = new List<BlockInfo>();
        var boxes = new List<BlockInfo>();
        foreach (var bi in car.MainBlocks)
        {
            if (bi.def.seats > 0) seats.Add(bi);
            if (bi.def.cargoSlots > 0) boxes.Add(bi);
        }
        seats.Sort((a, b) => b.cell.z.CompareTo(a.cell.z));
        boxes.Sort((a, b) => b.cell.z.CompareTo(a.cell.z));

        for (int i = 0; i < c.passengers.Count; i++)
        {
            var r = new Rider { spec = c.passengers[i] };
            if (i < seats.Count)
            {
                r.seat = seats[i].transform;
                r.covered = VehicleProfile.HasRoofAbove(map, seats[i].cell);
                r.visual = MakePassenger(r.seat, r.spec);
            }
            riders.Add(r);
        }
        for (int i = 0; i < c.cargo.Count; i++)
        {
            var l = new Load { spec = c.cargo[i] };
            if (i < boxes.Count)
            {
                l.box = boxes[i].transform;
                l.covered = VehicleProfile.HasRoofAbove(map, boxes[i].cell);
                l.secured = VehicleProfile.HasNetNear(map, boxes[i].cell);
                l.visual = MakeCargo(l.box, l.spec);
                AttachMass(l);
            }
            loads.Add(l);
        }
    }

    GameObject MakePassenger(Transform seat, PassengerSpec p)
    {
        float c = level.CellSize;   // 城市裡車子縮小，乘客也一起縮
        float h = 0.5f * p.height * c;
        var g = LevelFx.Prim(PrimitiveType.Capsule, seat, seat.position + seat.up * (0.3f * c + h), new Vector3(0.45f * c, h, 0.45f * c), p.color);
        g.transform.rotation = seat.rotation;
        g.name = "Passenger_" + p.name;
        LevelFx.Prim(PrimitiveType.Sphere, g.transform, g.transform.position + seat.up * (h + 0.15f), Vector3.one * 0.7f, new Color(0.95f, 0.82f, 0.7f)).name = "Head";
        return g;
    }

    GameObject MakeCargo(Transform box, CargoSpec cg)
    {
        float c = level.CellSize;
        var g = LevelFx.Prim(PrimitiveType.Cube, box, box.position + box.up * ((0.225f + cg.size.y * 0.5f) * c), cg.size * c, cg.color);
        g.transform.rotation = box.rotation;
        g.name = "Cargo_" + cg.name;
        return g;
    }

    // 貨物的重量真的加在車上（高又重的貨物會讓車子更容易翻）
    void AttachMass(Load l)
    {
        var body = level.Car.MainBody;
        if (body == null || l.spec.mass <= 0f) return;
        var go = new GameObject("CargoMass_" + l.spec.name);
        go.transform.SetParent(level.Car.transform, true);
        go.transform.position = l.visual.transform.position;
        go.transform.rotation = body.rotation;
        var rb = go.AddComponent<Rigidbody>();
        rb.mass = l.spec.mass;
        rb.inertiaTensor = Vector3.one * 0.05f;
        rb.inertiaTensorRotation = Quaternion.identity;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        var j = go.AddComponent<FixedJoint>();
        j.connectedBody = body;
    }

    // ───────── 每個物理格 ─────────

    void FixedUpdate()
    {
        if (level == null || level.Finished) return;
        var car = level.Car;
        var rb = car != null ? car.MainBody : null;
        if (rb == null) { level.Finish(false, FailKind.CarBroken, "車子撞散了，找不到主車體"); return; }
        float dt = Time.fixedDeltaTime;

        Transform t = rb.transform;
        Vector3 v = rb.linearVelocity;
        Speed = Vector3.Dot(v, t.forward);
        if (hasPrev)
        {
            Vector3 a = (v - vPrev) / dt;
            accF += (a - accF) * (dt / (0.1f + dt));
            accSlow += (a - accSlow) * (dt / (0.25f + dt));
        }
        vPrev = v; hasPrev = true;

        if (graceTimer > 0f) { graceTimer -= dt; accF = Vector3.zero; accSlow = Vector3.zero; return; }

        float ax = Vector3.Dot(accF, t.right), az = Vector3.Dot(accF, t.forward), ay = Vector3.Dot(accF, t.up);
        HorizontalG = Mathf.Sqrt(ax * ax + az * az) / 9.81f;
        VerticalG = Mathf.Abs(ay) / 9.81f;
        float gs = level.Profile.GScale;
        float vert = VerticalG * gs;
        PassengerG = Mathf.Sqrt(HorizontalG * HorizontalG + vert * vert);
        float sx = Vector3.Dot(accSlow, t.right), sz = Vector3.Dot(accSlow, t.forward), sy = Vector3.Dot(accSlow, t.up);
        HorizontalGSlow = Mathf.Sqrt(sx * sx + sz * sz) / 9.81f;
        float vertSlow = Mathf.Abs(sy) / 9.81f * gs;
        PassengerGSlow = Mathf.Sqrt(HorizontalGSlow * HorizontalGSlow + vertSlow * vertSlow);
        if (PassengerG > 0.8f && Time.time - lastSpikeLog > 1f)
        {
            lastSpikeLog = Time.time;
            Debug.Log("[TripMonitor] G 力尖峰 " + PassengerG.ToString("0.00") + " G（水平 " + HorizontalG.ToString("0.00") + "、垂直 " + VerticalG.ToString("0.00") + "）速度 " + (Speed * 3.6f).ToString("0") + " km/h，位置 " + t.position.ToString("F0") + "，路線 " + level.ProgressS.ToString("0") + " m");
        }
        PeakHorizontalG = Mathf.Max(PeakHorizontalG, HorizontalG);
        PeakVerticalG = Mathf.Max(PeakVerticalG, VerticalG);

        // 車身已經傾斜超過 40 度：正在翻車，G 力判定先暫停，交給下面的翻車判定（診斷書才會寫對原因）
        float tilt = Vector3.Angle(t.up, Vector3.up);
        if (tilt > 40f)
        {
            if (FlipTimer == 0f) LastFlipContext = FlipContext();
            FlipTimer += dt;
            if (FlipTimer > 1.2f && car.IsFlippedNow)
            {
                foreach (var r in riders) Throw(r.visual);
                level.Finish(false, FailKind.Flipped, "車身傾斜 " + tilt.ToString("0") + " 度，翻車了");
            }
            return;
        }
        FlipTimer = 0f;

        InRain = false;
        foreach (var h in level.hazards) if (h is RainHazard && h.CarInside) InRain = true;

        // 乘客
        float pg2 = Mathf.Max(PassengerG * PassengerG, 1e-6f);
        foreach (var r in riders)
        {
            r.peakG = Mathf.Max(r.peakG, PassengerG);
            float over = PassengerG - r.spec.comfortG;
            if (over > 0f)
            {
                float loss = over * 160f * dt;
                float shareV = vert * vert / pg2;
                r.lossBump += loss * shareV;
                r.lossBrake += loss * (1f - shareV);
                r.comfort -= loss;
            }
            if (InRain && !r.covered)
            {
                r.comfort -= 4f * dt; r.lossRain += 4f * dt; r.wetSeconds += dt;
            }
            r.comfort = Mathf.Max(0f, r.comfort);
            if (r.seat != null && PassengerGSlow > r.spec.ejectG)
            {
                Throw(r.visual);
                level.Finish(false, FailKind.PassengerEjected, r.spec.name + " 承受 " + PassengerGSlow.ToString("0.00") + " G，超過耐受 " + r.spec.ejectG.ToString("0.0") + " G，被甩出車外");
                return;
            }
            if (r.comfort <= 0f)
            {
                level.Finish(false, FailKind.PassengerComfort, r.spec.name + " 的舒適度歸零");
                return;
            }
        }

        // 貨物
        foreach (var l in loads)
        {
            float gc = Mathf.Sqrt(HorizontalG * 0.6f * HorizontalG * 0.6f + vert * vert);
            l.peakG = Mathf.Max(l.peakG, gc);
            if (gc > l.spec.fragileG)
            {
                float loss = (gc - l.spec.fragileG) * 200f * dt;
                float shareV = vert * vert / Mathf.Max(gc * gc, 1e-6f);
                l.lossBump += loss * shareV; l.lossBrake += loss * (1f - shareV);
                l.integrity -= loss;
            }
            if (InRain && !l.covered && l.spec.fearsWater)
            {
                l.integrity -= 5f * dt; l.lossRain += 5f * dt; l.wetSeconds += dt;
            }
            l.integrity = Mathf.Max(0f, l.integrity);
            if (l.box != null && !l.secured && HorizontalGSlow > l.spec.slideG)
            {
                Throw(l.visual);
                level.Finish(false, FailKind.CargoLost, "水平 G 力 " + HorizontalGSlow.ToString("0.00") + " G 超過 " + l.spec.slideG.ToString("0.00") + " G，" + l.spec.name + " 沒有固定網，飛出車外");
                return;
            }
            if (l.integrity <= 0f)
            {
                bool wet = l.lossRain > l.lossBump + l.lossBrake;
                level.Finish(false, wet ? FailKind.CargoWet : FailKind.CargoBroken, l.spec.name + (wet ? " 淋雨受潮全毀" : " 被震壞了"));
                return;
            }
        }

        MinComfort = 100f; MinIntegrity = 100f;
        foreach (var r in riders) MinComfort = Mathf.Min(MinComfort, r.comfort);
        foreach (var l in loads) MinIntegrity = Mathf.Min(MinIntegrity, l.integrity);

        // 車子壞掉（引擎或輪胎掉了）
        if (!car.IsOperational) brokenTimer += dt; else brokenTimer = 0f;
        if (brokenTimer > 3f)
        {
            level.Finish(false, FailKind.CarBroken, car.EngineCount == 0 ? "撞擊後主車體上沒有引擎了" : "撞擊後主車體上沒有輪胎了");
            return;
        }
        if (t.position.y < -20f) { level.Finish(false, FailKind.Fell, "車子掉出地圖"); return; }

        // NPC 駕駛時卡住 20 秒以上（例如撞掉一個輪胎、卡在路邊）：算失敗，玩家親駕時可以自己按 R 重來
        var ai = level.drive != null ? level.drive.AI : null;
        if (ai != null && ai.enabled && ai.StuckTime > 20f)
        {
            level.Finish(false, FailKind.CarBroken, "車子卡住動不了 20 秒（可能撞掉輪胎或卡在路邊）");
            return;
        }

        // 抵達終點：進到終點範圍、速度低於 18 km/h
        if (level.AtGoal() && Mathf.Abs(Speed) < 5f)
            level.Finish(true, FailKind.None, "");
    }

    string FlipContext()
    {
        foreach (var h in level.hazards)
            if (h is WindHazard && h.CarInside) return "wind";
        if (HorizontalG > 0.3f) return "turn";
        return "other";
    }

    void Throw(GameObject g)
    {
        if (g == null) return;
        g.transform.SetParent(null, true);
        var col = g.AddComponent<BoxCollider>();
        col.size = Vector3.one;
        var rb = g.AddComponent<Rigidbody>();
        rb.mass = 0.5f;
        var body = level.Car != null ? level.Car.MainBody : null;
        Vector3 v = body != null ? body.linearVelocity : Vector3.zero;
        rb.linearVelocity = v + Vector3.up * 3f + Random.insideUnitSphere * 1.5f;
        rb.angularVelocity = Random.insideUnitSphere * 6f;
    }
}
