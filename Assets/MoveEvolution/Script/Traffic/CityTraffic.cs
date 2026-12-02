using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 城市 NPC 車流：在 RoadNetwork 上生成腳踏車、機車、汽車，讓它們自己選路開。
/// 報廢、掉出地圖、卡太久的車會被清掉，換個地方補一台新的。
/// 進城市場景時由 CityBootstrap 自動加上，不用手動放。
/// </summary>
public class CityTraffic : MonoBehaviour
{
    public int bicycles = 4;
    public int motorcycles = 12;
    public int sedans = 14;
    public float wreckLifetime = 10f;
    public float stuckLimit = 40f;
    public float spawnClearRadius = 6f;
    [Tooltip("這個物件附近不生成 NPC（例如玩家的車）")]
    public Transform keepClearOf;
    public float keepClearRadius = 25f;

    class Slot { public VehicleKind kind; public SimpleVehicle car; public RoadDriver driver; }
    readonly List<Slot> slots = new List<Slot>();
    RoadNetwork net;
    float checkTimer;

    void Start()
    {
        net = RoadNetwork.Instance;
        if (net == null) { enabled = false; return; }

        var kinds = new List<VehicleKind>();
        for (int i = 0; i < bicycles; i++) kinds.Add(VehicleKind.Bicycle);
        for (int i = 0; i < motorcycles; i++) kinds.Add(VehicleKind.Motorcycle);
        for (int i = 0; i < sedans; i++) kinds.Add(VehicleKind.Sedan);
        foreach (var k in kinds)
        {
            var s = new Slot { kind = k };
            TrySpawn(s);
            slots.Add(s);
        }
    }

    void Update()
    {
        checkTimer -= Time.deltaTime;
        if (checkTimer > 0f) return;
        checkTimer = 0.5f;

        foreach (var s in slots)
        {
            bool dead = s.car == null
                     || s.car.WreckAge > wreckLifetime
                     || s.car.transform.position.y < -30f
                     || (s.driver != null && s.driver.StuckTime > stuckLimit);
            if (!dead) continue;
            if (s.car != null) Destroy(s.car.gameObject);
            s.car = null; s.driver = null;
            TrySpawn(s);
        }
    }

    bool TrySpawn(Slot s)
    {
        var spec = VehicleSpec.Get(s.kind);
        float lateral = RoadDriver.LateralFor(s.kind);
        for (int tries = 0; tries < 12; tries++)
        {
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

            if (keepClearOf != null && Vector3.Distance(keepClearOf.position, p) < keepClearRadius) continue;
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
