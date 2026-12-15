using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 城市 NPC 車流：在 RoadNetwork 上生成腳踏車、機車、汽車，讓它們自己選路開。
/// 車子集中在玩家（或主攝影機）附近：離太遠、又不在畫面裡的車會被收回，換到玩家附近、畫面外的地方重生，
/// 所以同樣的車數，玩家身邊看起來會熱鬧很多。
/// 報廢、掉出地圖、卡太久的車也會被清掉補新的。
/// 進城市場景時由 CityBootstrap 自動加上，不用手動放。
/// </summary>
public class CityTraffic : MonoBehaviour
{
    [Header("數量")]
    public int bicycles = 6;
    public int motorcycles = 22;
    public int sedans = 22;
    public int buses = 2;
    public int trucks = 4;

    [Header("集中在玩家附近")]
    [Tooltip("這個物件附近不生成 NPC（例如玩家的車）；也是車流集中的中心。沒設就用主攝影機")]
    public Transform keepClearOf;
    public float keepClearRadius = 25f;
    [Tooltip("重生時，離中心的距離範圍（公尺）")]
    public float spawnRingMin = 35f;
    public float spawnRingMax = 160f;
    [Tooltip("離中心超過這個距離、又不在畫面裡的車會被收回重生")]
    public float recycleDistance = 210f;

    [Header("清除")]
    public float wreckLifetime = 10f;
    [Tooltip("卡住超過幾秒、而且不在畫面中，就清掉重生")]
    public float stuckLimit = 12f;
    [Tooltip("就算在畫面中，卡超過這麼久也清掉")]
    public float stuckLimitVisible = 30f;
    public float spawnClearRadius = 6f;

    class Slot { public VehicleKind kind; public SimpleVehicle car; public RoadDriver driver; }
    readonly List<Slot> slots = new List<Slot>();
    RoadNetwork net;
    float checkTimer;
    bool started;
    Camera cam;
    readonly Plane[] frustum = new Plane[6];

    void Start()
    {
        net = RoadNetwork.Instance;
        if (net == null) { enabled = false; return; }
        cam = Camera.main;

        var kinds = new List<VehicleKind>();
        for (int i = 0; i < bicycles; i++) kinds.Add(VehicleKind.Bicycle);
        for (int i = 0; i < motorcycles; i++) kinds.Add(VehicleKind.Motorcycle);
        for (int i = 0; i < sedans; i++) kinds.Add(VehicleKind.Sedan);
        for (int i = 0; i < trucks; i++) kinds.Add(VehicleKind.Truck);
        for (int i = 0; i < buses; i++) kinds.Add(VehicleKind.Bus);
        foreach (var k in kinds)
        {
            var s = new Slot { kind = k };
            TrySpawn(s);
            slots.Add(s);
        }
        started = true;
    }

    Vector3? Focus()
    {
        if (keepClearOf != null) return keepClearOf.position;
        if (cam == null) cam = Camera.main;
        if (cam != null) return cam.transform.position;
        return null;
    }

    void Update()
    {
        checkTimer -= Time.deltaTime;
        if (checkTimer > 0f) return;
        checkTimer = 0.5f;

        if (cam == null) cam = Camera.main;
        if (cam != null) GeometryUtility.CalculateFrustumPlanes(cam, frustum);
        Vector3? focus = Focus();

        foreach (var s in slots)
        {
            // 報廢的車交給救護拖吊勤務（等車來收，不會憑空消失），這個名額馬上補一台新車
            if (s.car != null && s.car.Wrecked && RescueService.Active)
            {
                s.car.transform.SetParent(RescueService.Instance.transform, true);
                s.car = null; s.driver = null;
                TrySpawn(s);
                continue;
            }
            bool dead = s.car == null
                     || s.car.WreckAge > wreckLifetime
                     || s.car.transform.position.y < -30f;
            if (!dead && s.driver != null)
            {
                bool visible = Visible(s.car.transform.position, 4f);
                float stuck = s.driver.StuckTime;
                if (stuck > stuckLimitVisible || (stuck > stuckLimit && !visible)) dead = true;
                else if (focus.HasValue && !visible && Flat(s.car.transform.position - focus.Value) > recycleDistance) dead = true;
            }
            if (!dead) continue;
            if (s.car != null) Destroy(s.car.gameObject);
            s.car = null; s.driver = null;
            TrySpawn(s);
        }
    }

    bool Visible(Vector3 p, float radius)
    {
        if (cam == null) return false;
        return GeometryUtility.TestPlanesAABB(frustum, new Bounds(p, Vector3.one * radius * 2f));
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    bool TrySpawn(Slot s)
    {
        var spec = VehicleSpec.Get(s.kind);
        float lateral = RoadDriver.LateralFor(s.kind);
        Vector3? focus = Focus();

        // 前面幾次只找「玩家附近一圈、畫面外」的位置，找不到再放寬到整張地圖
        for (int tries = 0; tries < 40; tries++)
        {
            bool strict = tries < 28 && focus.HasValue;
            int e = Random.Range(0, net.EdgeCount);
            var ed = net.Edge(e);
            if (net.Degree(ed.a) == 1 || net.Degree(ed.b) == 1) continue;
            if (ed.length < net.Node(ed.a).r + net.Node(ed.b).r + 10f) continue;
            bool fwd = Random.value < 0.5f;

            var route = new RoadRoute(net, e, fwd, lateral, spec.size.x * 0.5f);
            int lanePts = Mathf.Max(1, (int)((ed.length - net.Node(ed.a).r - net.Node(ed.b).r) / 2.5f));
            int idx = Random.Range(0, Mathf.Max(1, lanePts - 4));   // 不要一出生就在路口前
            Vector3 p = route.Point(idx);
            Vector3 dir = route.Point(idx + 1) - p; dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) continue;

            if (focus.HasValue)
            {
                float d = Flat(focus.Value - p);
                if (d < keepClearRadius) continue;
                if (strict && (d < spawnRingMin || d > spawnRingMax)) continue;
            }
            if (started && strict && Visible(p, 3f)) continue;    // 開場以後不要在玩家眼前憑空冒出來
            if (HasBodyNear(p, spawnClearRadius)) continue;

            float y = p.y;
            RaycastHit hit;
            if (Physics.Raycast(p + Vector3.up * 4f, Vector3.down, out hit, 10f, ~0, QueryTriggerInteraction.Ignore)) y = hit.point.y;
            p.y = y + spec.size.y * 0.5f + 0.05f;

            var car = SimpleVehicle.Create(s.kind, p, Quaternion.LookRotation(dir.normalized, Vector3.up));
            car.transform.SetParent(transform, true);
            var drv = car.gameObject.AddComponent<RoadDriver>();
            drv.Init(car, route, idx + 1, RoadDriver.ProfileFor(spec));
            drv.speedFactor = Random.Range(0.8f, 1f);
            s.car = car; s.driver = drv;
            return true;
        }
        return false;
    }

    static readonly Collider[] probe = new Collider[16];
    static bool HasBodyNear(Vector3 p, float r)
    {
        int n = Physics.OverlapSphereNonAlloc(p, r, probe, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++) if (probe[i].attachedRigidbody != null) return true;
        return false;
    }
}
