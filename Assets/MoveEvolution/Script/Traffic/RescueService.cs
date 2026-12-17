using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 救護拖吊勤務：讓車禍現場不會憑空消失。
///   ‧ 港區空地上蓋一間醫院＋救護車庫（執行時用方塊蓋，不用改場景檔）
///   ‧ NPC 車報廢、玩家實測撞車失敗 → 登記成一個「事故」（附近的事故合併成同一個，兩台車相撞也只派一台）
///   ‧ 事故等幾秒後派救護拖吊車（全地圖最多 maxUnits 台同時出勤，其他排隊）：
///     從車庫開出來 → 到現場 → 場復人員把傷者抬上車、撿碎片丟上平台、把事故車拖上平台 → 開回車庫
///   ‧ 排隊太久、離玩家很遠又看不到的事故，才悄悄清掉（不然車禍一多，路上會堆滿事故車）
/// 由 CityBootstrap 在城市場景自動加上。
/// </summary>
public class RescueService : MonoBehaviour
{
    public static RescueService Instance { get; private set; }
    public static bool Active => Instance != null;
    /// <summary>出勤中的救護拖吊車（RoadDriver 用來判斷要不要讓道）。</summary>
    public static readonly List<Transform> Units = new List<Transform>();
    /// <summary>事故現場的碎片、飛出去的輪子、摔出去的騎士，有勤務時留多久（秒）。</summary>
    public const float LooseLife = 180f;

    [Header("勤務")]
    public int maxUnits = 5;
    [Tooltip("事故發生後幾秒才派車")]
    public float dispatchDelay = 4f;
    [Tooltip("玩家撞車失敗後幾秒才派車（先讓失敗運鏡播完）")]
    public float playerDispatchDelay = 5f;
    [Tooltip("多近的事故算同一個現場")]
    public float mergeRadius = 15f;
    [Tooltip("現場收東西的範圍")]
    public float gatherRadius = 14f;
    [Header("看不到的事故悄悄清掉")]
    public float quietCleanupAge = 40f;
    public float quietCleanupDistance = 100f;

    [Header("基地（港區空地，路在東邊）")]
    public Vector3 garageMin = new Vector3(-250f, 0f, 181f);
    public Vector3 garageMax = new Vector3(-232f, 0f, 197f);
    public Vector3 hospitalMin = new Vector3(-244f, 0f, 168f);
    public Vector3 hospitalMax = new Vector3(-228.5f, 0f, 179.5f);
    public float yardY = 4.49f;
    public float curbX = -223.1f;
    public float yardEdgeX = -225.7f;

    public class Incident
    {
        public Vector3 pos;
        public float readyAt;                 // 這個時間以後才派車
        public float created;
        public readonly List<GameObject> vehicles = new List<GameObject>();
        public bool player;
        public GameObject playerRoot;
        public TowUnit unit;
        public bool loading;                  // 已經開始把車拖上平台：之後的新事故另外開
    }

    public readonly List<Incident> incidents = new List<Incident>();

    // 基地的幾個點（世界座標）
    public Vector3 GarageInside { get; private set; }     // 車子在車庫裡停的位置（車身中心的地面點）
    public Vector3 DoorOutside { get; private set; }      // 車庫門口外
    public Vector3 Mouth { get; private set; }            // 斜坡接到馬路的點
    public Vector3 ExitDir => Vector3.right;               // 出車庫的方向（往東）
    public Vector3 RoadDir { get; private set; }          // 靠基地這一側車道的行進方向
    public int BaseEdge { get; private set; } = -1;

    RoadNetwork net;
    Transform door;
    TowUnit doorUser;   // 車庫門口同時只讓一台車進出（不然出車跟回車會在門口對頭卡住）
    float doorOpen, lastSpawn = -99f, tick;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Instance = null; Units.Clear(); }

    void Awake()
    {
        Instance = this;
        Units.Clear();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        Units.Clear();
    }

    void Start()
    {
        net = RoadNetwork.Instance;
        if (net == null) { enabled = false; return; }
        BuildBase();
    }

    // ───────── 醫院＋車庫 ─────────

    void BuildBase()
    {
        var root = new GameObject("RescueBase").transform;
        root.SetParent(transform, false);
        Color white = new Color(0.93f, 0.94f, 0.95f), gray = new Color(0.55f, 0.57f, 0.6f), dark = new Color(0.2f, 0.21f, 0.23f);
        Color red = new Color(0.8f, 0.06f, 0.05f), hivis = new Color(0.78f, 0.93f, 0.08f), glass = new Color(0.25f, 0.4f, 0.5f);
        float y0 = yardY;

        // 車庫：三面牆＋屋頂，東邊是門
        Vector3 gMin = new Vector3(garageMin.x, y0, garageMin.z), gMax = new Vector3(garageMax.x, y0 + 5.6f, garageMax.z);
        float wall = 0.4f;
        float doorZ0 = 183.5f, doorZ1 = 194.5f, doorH = 4.6f;
        Box(root, "Garage_WallW", new Vector3(gMin.x, y0, gMin.z), new Vector3(gMin.x + wall, gMax.y, gMax.z), white, true);
        Box(root, "Garage_WallN", new Vector3(gMin.x, y0, gMax.z - wall), new Vector3(gMax.x, gMax.y, gMax.z), white, true);
        Box(root, "Garage_WallS", new Vector3(gMin.x, y0, gMin.z), new Vector3(gMax.x, gMax.y, gMin.z + wall), white, true);
        Box(root, "Garage_WallE1", new Vector3(gMax.x - wall, y0, gMin.z), new Vector3(gMax.x, gMax.y, doorZ0), white, true);
        Box(root, "Garage_WallE2", new Vector3(gMax.x - wall, y0, doorZ1), new Vector3(gMax.x, gMax.y, gMax.z), white, true);
        Box(root, "Garage_Lintel", new Vector3(gMax.x - wall, y0 + doorH, doorZ0), new Vector3(gMax.x, gMax.y, doorZ1), white, true);
        Box(root, "Garage_Roof", new Vector3(gMin.x - 0.3f, gMax.y, gMin.z - 0.3f), new Vector3(gMax.x + 0.6f, gMax.y + 0.35f, gMax.z + 0.3f), gray, true);
        Box(root, "Garage_Floor", new Vector3(gMin.x, y0 - 0.05f, gMin.z), new Vector3(gMax.x, y0 + 0.01f, gMax.z), dark, false);
        Box(root, "Garage_Band", new Vector3(gMax.x, y0 + doorH + 0.15f, gMin.z + 0.4f), new Vector3(gMax.x + 0.05f, y0 + doorH + 0.6f, gMax.z - 0.4f), hivis, false);
        for (int i = 0; i < 2; i++)   // 門兩側的紅白警示柱
        {
            float z = i == 0 ? doorZ0 - 0.3f : doorZ1 + 0.3f;
            for (int k = 0; k < 4; k++)
                Box(root, "Garage_Post", new Vector3(gMax.x + 0.05f, y0 + k * 1.1f, z - 0.25f), new Vector3(gMax.x + 0.35f, y0 + (k + 1) * 1.1f, z + 0.25f), k % 2 == 0 ? red : white, false);
        }
        // 捲門（只有外觀，有車靠近就捲上去）
        door = Box(root, "Garage_Door", new Vector3(gMax.x - 0.25f, y0, doorZ0), new Vector3(gMax.x - 0.1f, y0 + doorH, doorZ1), gray, false).transform;
        // 招牌
        Box(root, "Garage_SignCrossH", new Vector3(gMax.x + 0.06f, gMax.y - 0.75f, 188.2f), new Vector3(gMax.x + 0.12f, gMax.y - 0.45f, 189.8f), red, false);
        Box(root, "Garage_SignCrossV", new Vector3(gMax.x + 0.06f, gMax.y - 1.35f, 188.85f), new Vector3(gMax.x + 0.12f, gMax.y + 0.15f, 189.15f), red, false);

        // 醫院：白色主樓＋玻璃帶＋紅十字＋入口雨遮
        Vector3 hMin = new Vector3(hospitalMin.x, y0, hospitalMin.z), hMax = new Vector3(hospitalMax.x, y0 + 11f, hospitalMax.z);
        Box(root, "Hospital", hMin, hMax, white, true);
        for (int f = 0; f < 3; f++)
        {
            float fy = y0 + 1.4f + f * 3.2f;
            Box(root, "Hospital_WindowE", new Vector3(hMax.x, fy, hMin.z + 0.8f), new Vector3(hMax.x + 0.05f, fy + 1.5f, hMax.z - 0.8f), glass, false);
            Box(root, "Hospital_WindowN", new Vector3(hMin.x + 0.8f, fy, hMax.z), new Vector3(hMax.x - 0.8f, fy + 1.5f, hMax.z + 0.05f), glass, false);
            Box(root, "Hospital_WindowS", new Vector3(hMin.x + 0.8f, fy, hMin.z - 0.05f), new Vector3(hMax.x - 0.8f, fy + 1.5f, hMin.z), glass, false);
        }
        float cz = (hMin.z + hMax.z) * 0.5f;
        Box(root, "Hospital_CrossH", new Vector3(hMax.x + 0.06f, hMax.y - 2.2f, cz - 1.6f), new Vector3(hMax.x + 0.14f, hMax.y - 1.2f, cz + 1.6f), red, false);
        Box(root, "Hospital_CrossV", new Vector3(hMax.x + 0.06f, hMax.y - 3.3f, cz - 0.5f), new Vector3(hMax.x + 0.14f, hMax.y - 0.1f, cz + 0.5f), red, false);
        Box(root, "Hospital_Roof", new Vector3(hMin.x - 0.3f, hMax.y, hMin.z - 0.3f), new Vector3(hMax.x + 0.3f, hMax.y + 0.4f, hMax.z + 0.3f), gray, true);
        Box(root, "Hospital_Canopy", new Vector3(hMax.x, y0 + 3.2f, cz - 3f), new Vector3(hMax.x + 2.5f, y0 + 3.45f, cz + 3f), hivis, false);
        Box(root, "Hospital_Door", new Vector3(hMax.x, y0, cz - 1.5f), new Vector3(hMax.x + 0.06f, y0 + 2.6f, cz + 1.5f), glass, false);

        // 斜坡：車庫門口（港區地面）接到馬路，順便蓋過人行道和路緣
        float midZ = (doorZ0 + doorZ1) * 0.5f;
        float roadY = GroundY(new Vector3(curbX + 1.5f, 0f, midZ), 4.05f);
        // 港區地面（y0）一直鋪到 x≈-225.7 才落到人行道：斜坡從港區地面邊緣、比地面低一點點開始接到馬路，上下都沒有坎
        Vector3 top0 = new Vector3(yardEdgeX - 0.8f, y0 - 0.02f, midZ);
        Vector3 top1 = new Vector3(curbX + 0.6f, roadY, midZ);
        Ramp(root, top0, top1, (doorZ1 - doorZ0) + 2.5f, dark);

        // 基地的關鍵點
        GarageInside = new Vector3((gMin.x + gMax.x) * 0.5f + 1.5f, y0, midZ);
        DoorOutside = new Vector3(gMax.x + 2.5f, y0, midZ);
        Mouth = new Vector3(curbX + 1.0f, roadY, midZ);

        // 接上路網：找靠基地這一側的車道方向
        int e; bool fwd; float d;
        if (net.FindNearest(Mouth, Vector3.zero, out e, out fwd, out d))
        {
            BaseEdge = e;
            Vector3 c; net.HalfWidthNear(Mouth, out c);
            Vector3 side = Mouth - c; side.y = 0f;
            side = side.sqrMagnitude > 1e-4f ? side.normalized : Vector3.left;
            RoadDir = Vector3.Cross(side, Vector3.up);    // 右手邊 = 基地這一側
        }
        else RoadDir = Vector3.back;
    }

    static float GroundY(Vector3 p, float fallback)
    {
        RaycastHit h;
        if (Physics.Raycast(new Vector3(p.x, 60f, p.z), Vector3.down, out h, 120f, ~0, QueryTriggerInteraction.Ignore)) return h.point.y;
        return fallback;
    }

    static Material Lit(Color c)
    {
        var sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        var m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        m.color = c;
        return m;
    }

    static readonly Dictionary<Color, Material> mats = new Dictionary<Color, Material>();
    static Material Mat(Color c)
    {
        Material m;
        if (!mats.TryGetValue(c, out m) || m == null) { m = Lit(c); mats[c] = m; }
        return m;
    }

    static GameObject Box(Transform parent, string name, Vector3 min, Vector3 max, Color c, bool collider)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = name;
        if (!collider) Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.position = (min + max) * 0.5f;
        g.transform.localScale = new Vector3(Mathf.Abs(max.x - min.x), Mathf.Abs(max.y - min.y), Mathf.Abs(max.z - min.z));
        g.GetComponent<Renderer>().sharedMaterial = Mat(c);
        g.isStatic = true;
        return g;
    }

    static void Ramp(Transform parent, Vector3 top0, Vector3 top1, float width, Color c)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = "Garage_Ramp";
        g.transform.SetParent(parent, false);
        Vector3 along = top1 - top0;
        float len = along.magnitude;
        Vector3 dir = along / len;
        Vector3 side = Vector3.Cross(Vector3.up, new Vector3(dir.x, 0f, dir.z)).normalized;
        Vector3 up = Vector3.Cross(dir, side);
        if (up.y < 0f) up = -up;
        const float thick = 1.2f;
        g.transform.rotation = Quaternion.LookRotation(dir, up);
        g.transform.position = (top0 + top1) * 0.5f - up * (thick * 0.5f);
        g.transform.localScale = new Vector3(width, thick, len);
        g.GetComponent<Renderer>().sharedMaterial = Mat(c);
    }

    // ───────── 事故登記 ─────────

    /// <summary>SimpleVehicle 報廢時呼叫。</summary>
    public static void Report(SimpleVehicle v)
    {
        if (Instance == null || v == null || v.spec.kind == VehicleKind.TowAmbulance) return;
        if (v.GetComponentInParent<TowCargo>() != null) return;
        Instance.Add(v.gameObject, v.transform.position, false, Instance.dispatchDelay);
    }

    /// <summary>LevelRunner 關卡失敗時呼叫：撞車類的失敗才派車。</summary>
    public static void ReportPlayer(LevelRunner lv, FailKind reason)
    {
        if (Instance == null || lv == null || lv.Car == null) return;
        bool crash = reason == FailKind.CarBroken || reason == FailKind.Flipped || reason == FailKind.PassengerEjected
                  || reason == FailKind.PassengerInjured || reason == FailKind.HitPedestrian || reason == FailKind.CargoLost;
        if (!crash) return;
        Transform body = lv.Car.VehicleTransform;
        Vector3 p = body != null ? body.position : lv.Car.transform.position;
        var inc = Instance.Add(lv.Car.gameObject, p, true, Instance.playerDispatchDelay);
        if (inc != null) inc.playerRoot = lv.Car.gameObject;
    }

    Incident Add(GameObject vehicle, Vector3 p, bool player, float delay)
    {
        foreach (var inc in incidents)
        {
            if (inc.loading) continue;
            if (Flat(inc.pos - p) > mergeRadius) continue;
            if (!inc.vehicles.Contains(vehicle)) inc.vehicles.Add(vehicle);
            if (player) { inc.player = true; inc.readyAt = Mathf.Max(inc.readyAt, Time.time + delay); }
            return inc;
        }
        var n = new Incident { pos = p, readyAt = Time.time + delay, created = Time.time, player = player };
        n.vehicles.Add(vehicle);
        incidents.Add(n);
        return n;
    }

    // ───────── 每格 ─────────

    void Update()
    {
        AnimateDoor();
        tick -= Time.deltaTime;
        if (tick > 0f) return;
        tick = 0.5f;

        Units.RemoveAll(u => u == null);
        incidents.RemoveAll(i => i.unit == null && i.vehicles.TrueForAll(v => v == null) && !i.player);

        Vector3 focus = Focus();
        // 排隊太久、遠又看不到：悄悄清掉（玩家的事故一定等車）
        for (int k = incidents.Count - 1; k >= 0; k--)
        {
            var inc = incidents[k];
            if (inc.unit != null || inc.player) continue;
            if (Time.time - inc.created < quietCleanupAge) continue;
            if (Flat(inc.pos - focus) < quietCleanupDistance || IncidentVisible(inc)) continue;
            ClearQuietly(inc);
            incidents.RemoveAt(k);
        }

        // 派車：玩家的優先，其次離玩家近的
        if (Units.Count >= maxUnits || Time.time - lastSpawn < 4f || GarageBlocked() || doorUser != null) return;
        Incident best = null; float bestScore = float.MaxValue;
        foreach (var inc in incidents)
        {
            if (inc.unit != null || Time.time < inc.readyAt) continue;
            float s = (inc.player ? -1e6f : 0f) + Flat(inc.pos - focus);
            if (s < bestScore) { bestScore = s; best = inc; }
        }
        if (best != null) Dispatch(best);
    }

    Vector3 Focus()
    {
        var drive = FindFocusCar();
        if (drive != null) return drive.position;
        var cam = Camera.main;
        return cam != null ? cam.transform.position : Vector3.zero;
    }

    Transform cachedPlayer; float playerLookup;
    Transform FindFocusCar()
    {
        if (cachedPlayer != null) return cachedPlayer;
        if (Time.time < playerLookup) return null;
        playerLookup = Time.time + 2f;
        var d = FindFirstObjectByType<CityTestDrive>();
        cachedPlayer = d != null ? d.CarTransform : null;
        return cachedPlayer;
    }

    bool GarageBlocked()
    {
        foreach (var u in Units)
            if (u != null && Flat(u.position - GarageInside) < 9f) return true;
        return false;
    }

    void Dispatch(Incident inc)
    {
        var spec = VehicleSpec.Get(VehicleKind.TowAmbulance);
        Vector3 p = GarageInside + Vector3.up * (spec.size.y * 0.5f + 0.05f);
        var car = SimpleVehicle.Create(VehicleKind.TowAmbulance, p, Quaternion.LookRotation(ExitDir, Vector3.up));
        car.name = "NPC_TowAmbulance";
        car.transform.SetParent(transform, true);
        var unit = car.gameObject.AddComponent<TowUnit>();
        unit.Begin(this, car, inc);
        inc.unit = unit;
        doorUser = unit;
        Units.Add(car.transform);
        lastSpawn = Time.time;
    }

    public bool TryDoor(TowUnit u)
    {
        if (doorUser == null || doorUser == u) { doorUser = u; return true; }
        return false;
    }

    public void ReleaseDoor(TowUnit u) { if (doorUser == u) doorUser = null; }

    public Incident FindIncident(GameObject v)
    {
        foreach (var i in incidents) if (i.vehicles.Contains(v)) return i;
        return null;
    }

    /// <summary>救護拖吊車在路上被事故車擋住：這起事故改由它順便處理。回傳 null = 別台已經在現場作業，不要搶。</summary>
    public Incident Claim(GameObject wreck, TowUnit u)
    {
        var x = FindIncident(wreck);
        if (x == null)
        {
            x = new Incident { pos = wreck.transform.position, readyAt = 0f, created = Time.time };
            x.vehicles.Add(wreck);
            incidents.Add(x);
        }
        else if (x.unit != null && x.unit != u)
        {
            if (x.unit.IsWorkingOn(x)) return null;
            x.unit.LoseJob(x);
        }
        x.unit = u;
        return x;
    }

    public void Complete(Incident x) { incidents.Remove(x); }

    /// <summary>平台載不下的事故車：重新登記，讓下一台來。</summary>
    public void Requeue(GameObject v)
    {
        if (v != null) Add(v, v.transform.position, false, 1f);
    }

    public void Finished(TowUnit u)
    {
        ReleaseDoor(u);
        incidents.RemoveAll(i => i.unit == u);
        Units.Remove(u != null ? u.transform : null);
    }

    /// <summary>捲門開了多少（0 = 全關、1 = 全開）。</summary>
    public float DoorOpenAmount => doorOpen;

    void AnimateDoor()
    {
        if (door == null) return;
        // 只有正在進出的車要開門；停進車庫裡的車不算（門才會關，關好了車才消失）
        bool want = false;
        foreach (var u in Units)
        {
            var tu = u != null ? u.GetComponent<TowUnit>() : null;
            if (tu != null && tu.WantsDoorOpen) { want = true; break; }
        }
        doorOpen = Mathf.MoveTowards(doorOpen, want ? 1f : 0f, Time.deltaTime * 0.6f);
        float h = 4.6f;
        var s = door.localScale;
        s.y = Mathf.Max(0.05f, h * (1f - doorOpen));
        door.localScale = s;
        var pos = door.position;
        pos.y = yardY + h - s.y * 0.5f;
        door.position = pos;
    }

    // ───────── 收現場（給 TowUnit 用） ─────────

    public class Scene
    {
        public readonly List<GameObject> vehicles = new List<GameObject>();
        public readonly List<Transform> injured = new List<Transform>();
        public readonly List<Transform> debris = new List<Transform>();
    }

    static readonly Collider[] gatherBuf = new Collider[256];

    /// <summary>找出現場要收走的東西：事故車、摔出去的人、碎片和飛出去的輪子／零件。</summary>
    public Scene Gather(Incident inc)
    {
        var sc = new Scene();
        foreach (var v in inc.vehicles) if (v != null && v.GetComponentInParent<TowCargo>() == null) sc.vehicles.Add(v);
        var seen = new HashSet<Transform>();
        var centers = new List<Vector3> { inc.pos };
        foreach (var v in sc.vehicles) centers.Add(v.transform.position);
        Transform playerCar = null;
        var drive = FindFirstObjectByType<CityTestDrive>();
        if (drive != null && drive.Car != null) playerCar = drive.Car.transform;

        foreach (var c in centers)
        {
            int n = Physics.OverlapSphereNonAlloc(c, gatherRadius, gatherBuf, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var rb = gatherBuf[i].attachedRigidbody;
                if (rb == null || rb.isKinematic) continue;
                Transform t = rb.transform;
                // ragdoll 的人：手腳身體各有碰撞體，全部算成同一個傷患（根物件）
                var rgp = t.GetComponentInParent<RagdollPart>();
                if (rgp != null && rgp.owner != null) { var ow = rgp.owner.transform; if (seen.Add(ow)) sc.injured.Add(ow); continue; }
                if (seen.Contains(t)) continue;
                seen.Add(t);
                if (t.GetComponentInParent<TowCargo>() != null || t.GetComponentInParent<TowUnit>() != null) continue;
                var sv = t.GetComponentInParent<SimpleVehicle>();
                if (sv != null)
                {
                    if (sv.Wrecked && sv.spec.kind != VehicleKind.TowAmbulance && !sc.vehicles.Contains(sv.gameObject))
                    {
                        sc.vehicles.Add(sv.gameObject);
                        if (!inc.vehicles.Contains(sv.gameObject)) inc.vehicles.Add(sv.gameObject);
                    }
                    continue;
                }
                if (playerCar != null && t.IsChildOf(playerCar))
                {
                    // 玩家的車：整台算一台事故車；沒在玩家事故裡就不要動玩家的車
                    if (inc.player && !sc.vehicles.Contains(playerCar.gameObject)) sc.vehicles.Add(playerCar.gameObject);
                    continue;
                }
                if (t.GetComponent<BlockInfo>() != null || t.GetComponentInChildren<BlockInfo>() != null)
                {
                    if (inc.player) sc.debris.Add(t);   // 玩家的車撞散出去的方塊
                    continue;
                }
                if (gatherBuf[i] is CapsuleCollider) sc.injured.Add(t);
                else sc.debris.Add(t);
            }
        }
        return sc;
    }

    void ClearQuietly(Incident inc)
    {
        var sc = Gather(inc);
        foreach (var t in sc.injured) if (t != null) Destroy(t.gameObject);
        foreach (var t in sc.debris) if (t != null) Destroy(t.gameObject);
        foreach (var v in sc.vehicles) if (v != null && v != inc.playerRoot) Destroy(v);
    }

    /// <summary>出勤太久、看不到的時候直接收工（例如卡在哪裡過不去）。</summary>
    public void ClearOffscreen(Incident inc)
    {
        if (inc == null) return;
        if (inc.player)
        {
            foreach (var v in inc.vehicles) if (v != null && v == inc.playerRoot) v.SetActive(false);
        }
        ClearQuietly(inc);
    }

    public bool IncidentVisible(Incident inc)
    {
        foreach (var v in inc.vehicles)
        {
            if (v == null) continue;
            foreach (var r in v.GetComponentsInChildren<Renderer>()) if (r.isVisible) return true;
        }
        return false;
    }

    public static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
}
