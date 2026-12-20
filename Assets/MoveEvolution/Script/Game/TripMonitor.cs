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
        public float hurt;       // 受傷程度 0–100（急煞、撞擊；裝安全氣囊減半）
        public BlockInfo seatPart;     // 座椅零件本體
        public VehicleChunk seatChunk; // 出發時座椅連在哪一塊車身上（換了＝座椅被撞斷、飛走了）
        public string seatKind;  // 坐的是哪種椅子（null 車用椅、Seat_Sofa、Seat_Plastic、Seat_Eject）
    }

    public class Load
    {
        public CargoSpec spec;
        public float integrity = 100f;
        public bool covered, secured;
        public Transform box;
        public string boxKind;   // 放在哪種載物欄（null 木板籃、Cargo_Safe、Cargo_Dimension、Cargo_Piggy）
        public GameObject visual;
        public float lossBump, lossBrake, lossRain;
        public float peakG;
        public float wetSeconds;
        public float hurt;       // 受傷程度 0–100（急煞、撞擊；裝安全氣囊減半）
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
    const float SevereMul = 2.2f;   // 超過耐受幾倍才會被甩出去（繫著安全帶）
    static Equipment Equip => TestDriveSession.Blueprint != null && TestDriveSession.Blueprint.equip != null ? TestDriveSession.Blueprint.equip : new Equipment();

    static PhysicsMaterial bodyMat;
    bool ejectFired;
    bool bikeDropped;

    /// <summary>小豬撲滿平安送到：每一隻多給的點數。</summary>
    public int PiggyBonus
    {
        get { int n = 0; foreach (var l in loads) if (l.boxKind == "Cargo_Piggy" && l.integrity > 0f) n++; return n * 15; }
    }   // 被甩出去的乘客：有摩擦、幾乎不彈，倒下去就躺著

    public void Setup(LevelRunner lv)
    {
        level = lv;
        var c = lv.commission;
        var car = lv.Car;
        // 每一格 → 零件（主體 2×2×2 佔 8 格，遮雨判斷要看每一格）
        var map = VehicleProfile.CellMap(VehicleProfile.PartsOf(TestDriveSession.Blueprint));

        // 座椅與載物籃（前面的先坐）
        var seats = new List<BlockInfo>();
        var seatT = new List<Transform>();
        var boxes = new List<BlockInfo>();
        foreach (var bi in car.MainBlocks)
        {
            if (bi.def.seats > 0) seats.Add(bi);
            if (bi.def.cargoSlots > 0) boxes.Add(bi);
        }
        seats.Sort((a, b) => b.cell.z.CompareTo(a.cell.z));
        // 一個零件有好幾個座位（機車底盤：騎士＋後座）：模型裡的 SeatMarker_0、_1 標座位，沒有標記就坐零件中心
        var seatOwner = new List<BlockInfo>();
        foreach (var bi in seats)
            for (int k = 0; k < bi.def.seats; k++)
            {
                var mk = FindDeep(bi.transform, "SeatMarker_" + k);
                bool multiSeat = bi.def.type == PartType.Interior && bi.def.seats > 1;   // 沙發：沒有標記就左右排開
                if (mk == null && k > 0 && !multiSeat) break;
                Transform st = bi.transform;
                if (mk == null && multiSeat)
                {
                    st = new GameObject("SeatAnchor_" + k).transform;
                    st.SetParent(bi.transform, false);
                    float off = (k - (bi.def.seats - 1) * 0.5f) * level.CellSize * bi.def.Footprint.x / Mathf.Max(1, bi.def.seats);
                    st.SetPositionAndRotation(bi.transform.position + bi.transform.right * off, bi.transform.rotation);
                }
                else if (mk != null)
                {
                    // 標記在模型裡，模型被縮成格子大小（城市 0.25 倍）；乘客直接掛在標記下會跟著縮小。
                    // 改在零件本體（縮放 1）底下放一個錨點，位置對齊標記
                    st = new GameObject("SeatAnchor_" + k).transform;
                    st.SetParent(bi.transform, false);
                    st.SetPositionAndRotation(mk.position, bi.transform.rotation);
                }
                seatT.Add(st);
                seatOwner.Add(bi);
            }
        boxes.Sort((a, b) => b.cell.z.CompareTo(a.cell.z));
        // 一個載物欄可以放好幾件（次元箱：全部都裝得下）
        var slots = new List<BlockInfo>();
        foreach (var bi in boxes) for (int k = 0; k < Mathf.Min(bi.def.cargoSlots, 30); k++) slots.Add(bi);
        boxes = slots;

        for (int i = 0; i < c.passengers.Count; i++)
        {
            var r = new Rider { spec = c.passengers[i] };
            if (i < seatT.Count)
            {
                r.seat = seatT[i];
                r.seatKind = seatOwner[i].def.variant;
                r.seatPart = seatOwner[i];
                r.seatChunk = seatOwner[i].chunk;
                bool gridRoof = VehicleProfile.HasRoofAbove(map, seatOwner[i].cell);
                r.covered = gridRoof || RoofAbovePhysical(seatOwner[i], car.transform);
                Debug.Log("[遮雨] 座位 " + seatOwner[i].name + " → 乘客 " + r.spec.name + "：" + (r.covered ? "有遮" : "沒遮（正上方沒有車身方塊）") + (gridRoof ? "（格子判定）" : r.covered ? "（射線判定）" : ""));
                r.visual = MakePassenger(r.seat, r.spec, CushionDrop(seatOwner[i]));
            }
            riders.Add(r);
        }
        for (int i = 0; i < c.cargo.Count; i++)
        {
            var l = new Load { spec = c.cargo[i] };
            if (i < boxes.Count)
            {
                l.box = boxes[i].transform;
                l.boxKind = boxes[i].def.variant;
                bool closed = l.boxKind == "Cargo_Safe" || l.boxKind == "Cargo_Dimension";   // 關起來的箱子：不淋雨、不會掉
                bool gridRoofB = VehicleProfile.HasRoofAbove(map, boxes[i].cell);
                l.covered = closed || gridRoofB || RoofAbovePhysical(boxes[i], car.transform);
                Debug.Log("[遮雨] 載物籃 " + boxes[i].name + " → " + l.spec.name + "：" + (l.covered ? "有遮" : "沒遮（正上方沒有車身方塊）"));
                l.secured = closed || Equip.secure > 0;   // 「固定」配備
                l.visual = MakeCargo(l.box, l.spec);
                if (closed) l.visual.SetActive(false);   // 鎖在箱子裡／在異次元裡，看不到
                if (l.boxKind != "Cargo_Dimension") AttachMass(l);   // 次元箱：貨物在異次元，沒有重量
            }
            loads.Add(l);
        }
        if (car.IsTwoWheel) SetupBikeHands(seatOwner);
        else
        {
            // 汽車：坐最前面的（委託人本人）轉方向盤；其他人是被載的，手放大腿上
            for (int i = 1; i < riders.Count; i++)
            {
                var pa = riders[i].visual != null ? riders[i].visual.GetComponent<PassengerAvatar>() : null;
                if (pa != null) pa.SetLapHands();
            }
        }
    }

    // 機車：駕駛的手抓龍頭兩端的握把（照 Piece_Handlebar 網格最長的那一軸），後座的手扶駕駛的腰
    void SetupBikeHands(List<BlockInfo> seatOwner)
    {
        var driverOf = new Dictionary<BlockInfo, Rider>();
        for (int i = 0; i < riders.Count && i < seatOwner.Count; i++)
        {
            var r = riders[i];
            var pa = r.visual != null ? r.visual.GetComponent<PassengerAvatar>() : null;
            var owner = seatOwner[i];
            if (pa == null || owner == null || r.seat == null) continue;
            Rider driver;
            if (!driverOf.TryGetValue(owner, out driver))
            {
                driverOf[owner] = r;
                var bar = FindDeep(owner.transform, "Piece_Handlebar");
                var mf = bar != null ? bar.GetComponentInChildren<MeshFilter>() : null;
                if (mf == null || mf.sharedMesh == null) continue;
                var b = mf.sharedMesh.bounds; var e = b.extents;
                Vector3 ax = e.x >= e.y && e.x >= e.z ? Vector3.right : e.y >= e.z ? Vector3.up : Vector3.forward;
                float half = Vector3.Dot(e, ax) * 0.85f;
                Vector3 pA = mf.transform.TransformPoint(b.center + ax * half), pB = mf.transform.TransformPoint(b.center - ax * half);
                var pivot = new GameObject("GripPivot").transform;
                pivot.SetParent(bar, false); pivot.position = (pA + pB) * 0.5f; pivot.rotation = owner.transform.rotation;
                var right = r.visual.transform.right;
                bool aIsLeft = Vector3.Dot(pA - pivot.position, right) < 0f;
                var gl = new GameObject("Grip_L").transform; gl.SetParent(pivot, false); gl.position = aIsLeft ? pA : pB;
                var gr = new GameObject("Grip_R").transform; gr.SetParent(pivot, false); gr.position = aIsLeft ? pB : pA;
                pa.SetHands(gl, gr, pivot, owner.transform);
            }
            else if (driver.seat != null)
            {
                // 後座：手扶在駕駛的腰兩側
                var s = driver.seat;
                var wl = new GameObject("Waist_L").transform; wl.SetParent(s, false);
                wl.position = s.position + s.up * 0.25f - s.right * 0.17f - s.forward * 0.02f;
                var wr = new GameObject("Waist_R").transform; wr.SetParent(s, false);
                wr.position = s.position + s.up * 0.25f + s.right * 0.17f - s.forward * 0.02f;
                pa.SetHands(wl, wr, null, null);
            }
        }
    }

    const float MotoFlipDeg = 50f;   // 機車傾斜到這個角度就判翻車

    static Transform FindDeep(Transform t, string name)
    {
        foreach (var c in t.GetComponentsInChildren<Transform>(true)) if (c.name == name) return c;
        return null;
    }

    // 遮雨的第二道判斷：從座位／載物籃頂上往車頂方向打 5 條射線（中間＋四個角），
    // 有 3 條以上打到「車子自己的其他方塊」（薄板、主體、引擎…不管哪一種）就算有遮。
    // 格子判斷只看座位正上方那一欄，薄板偏半格、或用了別的零件當車頂就會漏掉；射線看的是實際的樣子，畫面上有蓋到就算。
    static readonly RaycastHit[] roofHits = new RaycastHit[24];
    static bool RoofAbovePhysical(BlockInfo part, Transform carRoot)
    {
        if (part == null || carRoot == null) return false;
        Physics.SyncTransforms();
        var col0 = part.GetComponent<Collider>();
        if (col0 == null) return false;
        Bounds b = col0.bounds;
        Vector3 up = part.transform.up;
        Vector3 rt = part.transform.right * (b.extents.x * 0.6f), fw = part.transform.forward * (b.extents.z * 0.6f);
        Vector3 top = b.center + up * b.extents.y;
        Vector3[] offs = { Vector3.zero, rt + fw, rt - fw, -rt + fw, -rt - fw };
        int hit = 0;
        foreach (var o in offs)
        {
            int n = Physics.RaycastNonAlloc(top + o + up * 0.01f, up, roofHits, 10f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = roofHits[i].collider;
                if (c == null || c == col0 || !c.transform.IsChildOf(carRoot)) continue;
                var bi = c.GetComponent<BlockInfo>();
                if (bi == null || bi == part || bi.def == null || bi.def.IsWheel) continue;
                hit++;
                break;
            }
        }
        return hit >= 3;
    }

    // 坐墊在座椅中心往下多少（公尺）：座椅模型的坐墊在高度 37.5% 的地方（1×2×1 時 = 往下 0.25 格；2×4×2 = 往下 0.5 格）
    // 機車底盤的座位標記沿用舊值
    float CushionDrop(BlockInfo seatPart)
    {
        if (seatPart != null && seatPart.def.type == PartType.Interior) return 0.125f * seatPart.def.Footprint.y * level.CellSize + 0.05f;   // +5 cm：坐進椅墊，頭頂才塞得進上方 1 格
        return 0.25f * level.CellSize;
    }

    GameObject MakePassenger(Transform seat, PassengerSpec p, float drop)
    {
        float c = level.CellSize;   // 城市裡車子縮小，乘客也一起縮
        // 有做好 3D 角色（PassengerAvatar.Library）的乘客：用角色模型坐下；沒有的照舊用膠囊
        var avatarPrefab = PassengerAvatar.LoadPrefab(p.name);
        if (avatarPrefab != null)
        {
            // 先生在關閉的空物件底下：縮放、擺好位置之後才打開，物理關節才會用縮小後的尺寸建立
            //（關節一建立就記住骨頭間距；先建好再縮小，甩出去時會被扯開＝阿嬤解體）
            var holder = new GameObject("AvatarHolder");
            holder.SetActive(false);
            holder.transform.SetParent(seat, false);
            var av = Instantiate(avatarPrefab, holder.transform);
            var pa = av.GetComponent<PassengerAvatar>();
            // 真人尺寸：成人坐高 0.92 m × 委託單上的身高係數（阿嬤 0.9、小孩 0.65）
            float s = PassengerAvatar.RealSeatedHeight * p.height / Mathf.Max(0.01f, pa.seatedHeight);
            float ps = Mathf.Max(1e-4f, seat.lossyScale.x);
            av.transform.localScale = Vector3.one * (s / ps);
            av.transform.rotation = seat.rotation;
            av.transform.position = seat.position + seat.up * (-drop - pa.seatHeight * s);
            av.transform.SetParent(seat, true);   // 這時候才啟用（Awake、關節建立）
            Destroy(holder);
            av.name = "Passenger_" + p.name;
            pa.Bind(level.Car);
            return av;
        }
        // 座椅 1×2×1：坐墊在中心往下 0.25 格；乘客照座椅寬度做（比一格稍微大一點，看起來坐滿）
        // 膠囊人也用真人尺寸（跟 3D 角色同一個標準）：0.84 m × 身高係數 ≈ 坐高 0.92 m
        float pc = PassengerAvatar.RealSeatedHeight / 1.1f;
        float h = 0.5f * p.height * pc;
        var g = LevelFx.Prim(PrimitiveType.Capsule, seat, seat.position + seat.up * (-drop + h) + seat.forward * (0.08f * c), new Vector3(0.45f * pc, h, 0.45f * pc), p.color);
        g.transform.rotation = seat.rotation;
        g.name = "Passenger_" + p.name;
        LevelFx.Prim(PrimitiveType.Sphere, g.transform, g.transform.position + seat.up * (h + 0.15f), Vector3.one * 0.7f, new Color(0.95f, 0.82f, 0.7f)).name = "Head";
        return g;
    }

    GameObject MakeCargo(Transform box, CargoSpec cg)
    {
        float c = level.CellSize;
        // 載物籃 1×1×1：籃底在中心往下 0.42 格
        var g = LevelFx.Prim(PrimitiveType.Cube, box, box.position + box.up * ((-0.42f + cg.size.y * 0.5f) * c), cg.size * c, cg.color);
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
        if (level == null) return;
        // 座椅被撞飛：坐在上面的人一起變 ragdoll 飛出去（結束後的失敗鏡頭裡也照樣檢查）
        var torn = SeatsTornOff();
        if (torn != null && !level.Finished)
        {
            level.Finish(false, FailKind.PassengerEjected, torn.spec.name + " 的座椅被撞飛，連人一起摔出車外");
            return;
        }
        if (level.Finished)
        {
            // 彈射椅：任務失敗時把乘客彈上天
            if (!ejectFired && !level.Success) { ejectFired = true; FireEjectSeats(); }
            // 機車：任何失敗（翻車、舒適度歸零、受傷…）人都摔下車變 ragdoll，不會黏在車上
            if (!bikeDropped && !level.Success && level.Car != null && level.Car.IsTwoWheel)
            {
                bikeDropped = true;
                foreach (var r in riders) ThrowPassenger(r.visual);
            }
            return;
        }
        var car = level.Car;
        var rb = car != null ? car.MainBody : null;
        if (rb == null) { level.Finish(false, FailKind.CarBroken, "車子撞散了，找不到主車體"); return; }
        // 機車底盤撞爛：馬上失敗，騎士和乘客被甩出去
        if (car.ChassisBroken)
        {
            foreach (var r in riders) ThrowPassenger(r.visual);
            level.Finish(false, FailKind.CarBroken, "機車撞爛了");
            return;
        }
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
        if (Equip.suspType == 3) gs = 0f;   // 力場懸吊：上下的衝擊（落地、坑洞）完全不會傳到乘客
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
            // 機車：一傾斜到 50 度就馬上判翻車（不用等）；汽車照舊：倒超過約 70 度、持續 1.2 秒
            bool flipped = car.IsTwoWheel ? tilt >= MotoFlipDeg : (FlipTimer > 1.2f && car.IsFlippedNow);
            if (flipped)
            {
                foreach (var r in riders) ThrowPassenger(r.visual);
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
            // 乘客都有繫安全帶：一般的急煞、撞擊是「受傷」；只有非常嚴重（耐受的 2.2 倍以上）才會整個人飛出去
            float sev = r.seatKind == "Seat_Plastic" ? 1.4f : SevereMul;   // 塑料椅：比較容易被甩出去
            if (r.seat != null && PassengerGSlow > r.spec.ejectG * sev)
            {
                ThrowPassenger(r.visual);
                level.Finish(false, FailKind.PassengerEjected, r.spec.name + " 承受 " + PassengerGSlow.ToString("0.00") + " G（耐受 " + r.spec.ejectG.ToString("0.0") + " G 的 " + sev.ToString("0.#") + " 倍以上）" + (r.seatKind == "Seat_Plastic" ? "，塑料椅整張翻掉" : "，連安全帶都拉不住") + "，飛出車外");
                return;
            }
            if (r.seat != null && PassengerGSlow > r.spec.ejectG)
            {
                r.hurt += (PassengerGSlow - r.spec.ejectG) * 220f * dt * (Equip.airbag ? 0.5f : 1f);
                if (r.hurt >= 100f)
                {
                    ThrowPassenger(r.visual);   // 受傷的那一位變 ragdoll，其他人照樣坐著
                    level.Finish(false, FailKind.PassengerInjured, r.spec.name + " 承受 " + PassengerGSlow.ToString("0.00") + " G，超過耐受 " + r.spec.ejectG.ToString("0.0") + " G，撞到受傷" + (Equip.airbag ? "（有安全氣囊）" : ""));
                    return;
                }
            }
            if (r.comfort <= 0f)
            {
                ThrowPassenger(r.visual);   // 舒適度歸零的那一位變 ragdoll，其他人照樣坐著
                level.Finish(false, FailKind.PassengerComfort, r.spec.name + " 的舒適度歸零");
                return;
            }
        }

        // 貨物
        foreach (var l in loads)
        {
            float gc = Mathf.Sqrt(HorizontalG * 0.6f * HorizontalG * 0.6f + vert * vert);
            l.peakG = Mathf.Max(l.peakG, gc);
            if (l.boxKind == "Cargo_Piggy" && l.box != null && gc > 1.6f)
            {
                // 小豬撲滿撞破：貨物跟著沒了
                l.integrity = 0f;
                if (l.visual != null) Throw(l.visual);
                level.Finish(false, FailKind.CargoLost, "撞太大力（" + gc.ToString("0.0") + " G），小豬撲滿破掉了，" + l.spec.name + " 跟著飛出去");
                return;
            }
            if (l.boxKind == "Cargo_Dimension")
            {
                // 次元箱：不怕震、不怕雨，但在異次元裡放越久壞越多
                l.integrity -= 0.6f * dt; l.lossBump += 0.6f * dt;
                if (l.integrity <= 0f)
                {
                    level.Finish(false, FailKind.CargoBroken, l.spec.name + " 在次元箱裡放太久，壞掉了");
                    return;
                }
                continue;
            }
            if (l.boxKind == "Cargo_Safe") continue;   // 保險箱：不會壞、不會掉、不怕雨
            if (gc > l.spec.fragileG)
            {
                float loss = (gc - l.spec.fragileG) * 200f * dt;
                float shareV = vert * vert / Mathf.Max(gc * gc, 1e-6f);
                l.lossBump += loss * shareV; l.lossBrake += loss * (1f - shareV);
                l.integrity -= loss * (Equip.secure >= 2 ? 0.6f : 1f);   // 固定 Lv2：貨物比較不怕震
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

        // 抵達終點：車子一碰到綠圈就立刻成功（不用減速、不用等）
        if (level.AtGoal())
            level.Finish(true, FailKind.None, "");
    }

    /// <summary>
    /// 座椅被撞飛（座椅零件撞斷，或連著車身的方塊斷掉、整群掉下來）：坐在上面的人變 ragdoll 飛出去，
    /// 不會再黏在飛走的椅子上。回傳第一個被甩出去的乘客（沒有就 null）。
    /// </summary>
    Rider SeatsTornOff()
    {
        Rider first = null;
        foreach (var r in riders)
        {
            if (ReferenceEquals(r.seatChunk, null) || r.visual == null) continue;   // 沒位子坐／已經不見
            if (r.visual.GetComponent<Rigidbody>() != null) continue;              // 已經飛出去了
            var part = r.seatPart;
            bool tornOff = part == null || part.broken || part.chunk != r.seatChunk;
            if (!tornOff) continue;
            Rigidbody from = part != null && part.chunk != null ? part.chunk.rb : null;
            Debug.Log("[TripMonitor] " + r.spec.name + " 的座椅被撞飛 → 變 ragdoll");
            ThrowPassenger(r.visual, from);
            if (first == null) first = r;
        }
        return first;
    }

    string FlipContext()
    {
        foreach (var h in level.hazards)
            if (h is WindHazard && h.CarInside) return "wind";
        if (HorizontalG > 0.3f) return "turn";
        return "other";
    }

    // 彈射椅：失敗時乘客連人帶椅往上噴（沒被甩出去的才噴）
    void FireEjectSeats()
    {
        foreach (var r in riders)
        {
            if (r.seatKind != "Seat_Eject" || r.visual == null || r.visual.GetComponent<Rigidbody>() != null) continue;
            Sfx.Play("boing", 0.9f, 1f, 0.1f, 0.1f);   // 彈射椅：彈簧
            ThrowPassenger(r.visual);
            var paE = r.visual.GetComponent<PassengerAvatar>();
            if (paE != null)
            {
                float se = level.CellSize / 0.5f;
                paE.AddVelocity(Vector3.up * 22f * Mathf.Sqrt(Mathf.Max(0.25f, se)), Random.insideUnitSphere * 12f);
                continue;
            }
            var rb = r.visual.GetComponent<Rigidbody>();
            if (rb == null) continue;
            float s = level.CellSize / 0.5f;
            rb.linearVelocity += Vector3.up * 22f * Mathf.Sqrt(Mathf.Max(0.25f, s)) + Random.insideUnitSphere * 2f;
            rb.angularVelocity = Random.insideUnitSphere * 12f;
        }
    }

    // 貨物：方塊碰撞體剛好就是貨物的形狀
    void Throw(GameObject g)
    {
        if (g == null) return;
        Sfx.Play("pop", 0.7f, 1f, 0.15f);   // 貨物掉出去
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

    // 乘客：以前用方塊碰撞體，只包到身體中間一段、底部又是平的，重心在正中間 → 落地會晃回來站好（不倒翁）。
    // 現在身體用整支膠囊、頭用球；兩端是圓的站不住，重心偏上半身，會像真的人一樣倒下去躺著。
    void ThrowPassenger(GameObject g, Rigidbody from = null)
    {
        if (g == null || g.GetComponent<Rigidbody>() != null) return;
        // 3D 角色：切成 ragdoll
        var pa = g.GetComponent<PassengerAvatar>();
        if (pa != null)
        {
            if (pa.IsRagdoll) return;
            Sfx.Play("yeet", 0.75f, 1f, 0.12f, 0.1f);   // 乘客飛出去：滑笛往上
            var carA = level.Car;
            var bodyA = carA != null ? carA.MainBody : null;
            Vector3 va = from != null ? from.GetPointVelocity(g.transform.position) : bodyA != null ? bodyA.linearVelocity : Vector3.zero;   // 跟著飛走的座椅的速度
            pa.Ragdoll(va + Vector3.up * 3f + Random.insideUnitSphere * 1.5f, Random.insideUnitSphere * 6f);
            if (carA != null && pa.hips != null) StartCoroutine(IgnoreCarBriefly(pa.hips.gameObject, carA.transform, 0.4f));
            return;
        }
        Sfx.Play("yeet", 0.75f, 1f, 0.12f, 0.1f);
        g.transform.SetParent(null, true);

        if (bodyMat == null)
        {
            bodyMat = new PhysicsMaterial("PassengerBody")
            {
                dynamicFriction = 0.7f,
                staticFriction = 0.8f,
                bounciness = 0.05f,
                frictionCombine = PhysicsMaterialCombine.Maximum,
                bounceCombine = PhysicsMaterialCombine.Minimum,
            };
        }

        // 身體：跟膠囊模型一樣大（Unity 膠囊模型本身是半徑 0.5、高 2）
        var cap = g.AddComponent<CapsuleCollider>();
        cap.direction = 1;
        cap.radius = 0.5f;
        cap.height = 2f;
        cap.center = Vector3.zero;
        cap.sharedMaterial = bodyMat;

        // 頭
        var head = g.transform.Find("Head");
        if (head != null)
        {
            var sc = head.gameObject.AddComponent<SphereCollider>();
            sc.radius = 0.5f;
            sc.sharedMaterial = bodyMat;
        }

        var rb = g.AddComponent<Rigidbody>();
        rb.mass = 0.6f;
        rb.linearDamping = 0.05f;
        rb.angularDamping = 0.4f;   // 倒下後滾一下就停，不會一直轉
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        // 重心放在胸口：身體半高的 40% 處（頭重腳輕），再往前偏一點，倒下去不會剛好平衡
        // （centerOfMass 是公尺，不吃縮放，所以用實際大小換算；城市裡人偶有縮小）
        Vector3 s = g.transform.lossyScale;
        rb.centerOfMass = new Vector3(0f, 0.4f * s.y, 0.15f * s.z);

        // 剛甩出來時還跟車子疊在一起：先忽略跟自己車子的碰撞 0.4 秒，免得被車身擠飛或卡住
        var car = level.Car;
        if (car != null) StartCoroutine(IgnoreCarBriefly(g, car.transform, 0.4f));

        var body = from != null ? from : car != null ? car.MainBody : null;
        Vector3 v = body != null ? body.linearVelocity : Vector3.zero;
        rb.linearVelocity = v + Vector3.up * 3f + Random.insideUnitSphere * 1.5f;
        rb.angularVelocity = Random.insideUnitSphere * 6f;
    }

    /// <summary>爆炸：所有乘客變 ragdoll，往爆炸的反方向、往上炸飛。</summary>
    public void BlastPassengers(Vector3 center, float speed)
    {
        foreach (var r in riders)
        {
            if (r.visual == null) continue;
            ThrowPassenger(r.visual);
            Vector3 dir = r.visual.transform.position - center; dir.y = 0f;
            dir = (dir.sqrMagnitude > 1e-4f ? dir.normalized * 0.7f : Vector3.zero) + Vector3.up;
            dir.Normalize();
            var pa = r.visual.GetComponent<PassengerAvatar>();
            if (pa != null) { pa.AddVelocity(dir * speed, Random.insideUnitSphere * 8f); continue; }
            var rb = r.visual.GetComponent<Rigidbody>();
            if (rb != null) { rb.linearVelocity += dir * speed; rb.angularVelocity += Random.insideUnitSphere * 8f; }
        }
    }

    System.Collections.IEnumerator IgnoreCarBriefly(GameObject person, Transform carRoot, float seconds)
    {
        var mine = person.GetComponentsInChildren<Collider>();
        var theirs = carRoot.GetComponentsInChildren<Collider>();
        foreach (var a in mine) foreach (var b in theirs) if (a != null && b != null) Physics.IgnoreCollision(a, b, true);
        yield return new WaitForSeconds(seconds);   // 遊戲時間：慢動作時也跟著變慢
        foreach (var a in mine) foreach (var b in theirs) if (a != null && b != null) Physics.IgnoreCollision(a, b, false);
    }
}
