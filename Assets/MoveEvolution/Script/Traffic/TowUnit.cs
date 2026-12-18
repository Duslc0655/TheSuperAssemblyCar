using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 一台出勤中的救護拖吊車（RescueService 派出來，掛在 SimpleVehicle 上）：
///   出車庫（照固定路線下斜坡接上車道）→ 沿路網開到事故現場（RoadDriver，緊急車輛：路口優先、其他車讓道）
///   → 停車，2～3 名場復人員下車：兩人用擔架把傷者抬上救護廂、另一人撿碎片丟上平台
///   → 把事故車拖上平台 → 人員上車 → 開回車庫，進門後消失。
/// 警示燈一路閃。
/// </summary>
public class TowUnit : MonoBehaviour
{
    enum St { ExitGarage, ToScene, Working, Return, EnterGarage, Done }

    const float Lateral = 0.15f;       // 走靠路中央的位置，一般車往右讓開就過得去
    const float CruiseKmh = 60f;

    RescueService svc;
    SimpleVehicle car;
    RoadDriver drv;
    RescueService.Incident inc;                                   // 目前這一件
    readonly List<RescueService.Incident> jobs = new List<RescueService.Incident>();   // 還要處理的（路上順便收的會插到最前面）
    float doorWait;
    Transform bed, door;
    St st;
    float stTime;

    readonly List<Vector3> manual = new List<Vector3>();
    int manualIdx;
    float manualStuck, reverseT;
    RoadRoute pendingRoute;
    int pendingIdx;
    float bestDist = float.MaxValue, rising;
    float bedStack = 0.02f;

    VehicleLights lights;   // 警示燈（紅黃交替閃＋紅色點光源）交給 VehicleLights

    public void Begin(RescueService s, SimpleVehicle c, RescueService.Incident i)
    {
        svc = s; car = c; inc = i;
        jobs.Add(i);
        bed = FindDeep(transform, "Tow_BedAnchor");
        door = FindDeep(transform, "Tow_CrewDoor");
        if (bed == null) { bed = new GameObject("Tow_BedAnchor").transform; bed.SetParent(transform, false); bed.localPosition = new Vector3(0f, -0.4f, -2.4f); }
        if (door == null) { door = new GameObject("Tow_CrewDoor").transform; door.SetParent(transform, false); door.localPosition = new Vector3(1.3f, -1.6f, 1f); }
        lights = GetComponent<VehicleLights>();
        if (lights == null) lights = gameObject.AddComponent<VehicleLights>();
        lights.beacons = true;

        drv = gameObject.AddComponent<RoadDriver>();
        drv.enabled = false;
        drv.emergency = true;
        drv.speedLimitKmh = CruiseKmh;
        drv.junctionPatience = 1.5f;

        // 出車庫：門口 → 斜坡接馬路 → 基地這一側車道上前面一點的點，然後交給 RoadDriver
        var net = RoadNetwork.Instance;
        Vector3 join = svc.Mouth + svc.RoadDir * 12f;
        pendingRoute = RoadRoute.FromPosition(net, join, svc.RoadDir, Lateral, car.spec.size.x * 0.5f, out pendingIdx);
        manual.Clear();
        manual.Add(svc.DoorOutside);
        manual.Add(svc.Mouth);
        if (pendingRoute != null)
        {
            pendingRoute.goalEdge = EdgeNear(inc.pos);
            manual.Add(pendingRoute.Point(pendingIdx));
        }
        manualIdx = 0;
        Set(St.ExitGarage);
    }

    void Set(St s) { st = s; stTime = 0f; }

    bool parked;
    /// <summary>正在從車庫門進出（RescueService 用來開關捲門）。</summary>
    public bool WantsDoorOpen => (st == St.ExitGarage && manualIdx < 2) || (st == St.EnterGarage && !parked);

    static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        foreach (Transform c in t) { var r = FindDeep(c, name); if (r != null) return r; }
        return null;
    }

    static int EdgeNear(Vector3 p)
    {
        int e; bool f; float d;
        var net = RoadNetwork.Instance;
        return net != null && net.FindNearest(p, Vector3.zero, out e, out f, out d) ? e : -1;
    }

    // ───────── 開車 ─────────

    void FixedUpdate()
    {
        if (car == null) return;
        float dt = Time.fixedDeltaTime;
        stTime += dt;
        switch (st)
        {
            case St.ExitGarage:
                // 捲門還沒開好就先等
                if (manualIdx == 0 && svc.DoorOpenAmount < 0.9f && stTime < 8f) { car.SetInput(0f, 0f, 1f, true); break; }
                if (manualIdx >= 2) svc.ReleaseDoor(this);   // 下了斜坡，門口讓給別台
                if (Manual(14f, dt))
                {
                    if (pendingRoute == null) { Despawn(); return; }
                    drv.Init(car, pendingRoute, pendingIdx + 1, RoadDriver.ProfileFor(car.spec));
                    drv.enabled = true;
                    bestDist = float.MaxValue;
                    Set(St.ToScene);
                }
                break;

            case St.ToScene:
            {
                if (NothingLeft()) { NextJob(); break; }
                if (TryTakeBlocker()) break;
                float d = RescueService.Flat(inc.pos - transform.position);
                drv.externalLimitKmh = d < 40f ? Mathf.Lerp(12f, 35f, Mathf.InverseLerp(12f, 40f, d)) : 0f;
                if (d < bestDist - 0.05f) { bestDist = d; rising = 0f; }
                else if (d < 30f) rising += dt;
                if (d < 11f || (bestDist < 26f && rising > 0.6f))
                {
                    drv.enabled = false;
                    car.SetInput(0f, 0f, 1f, true);
                    Set(St.Working);
                    StartCoroutine(Work());
                    break;
                }
                // 卡太久、又沒人看到：直接收工（避免永遠到不了）
                if ((stTime > 160f || drv.StuckTime > 25f) && !Visible() && !svc.IncidentVisible(inc))
                {
                    svc.ClearOffscreen(inc);
                    Despawn();
                }
                break;
            }

            case St.Working:
                car.SetInput(0f, 0f, 1f, true);
                break;

            case St.Return:
            {
                if (TryTakeBlocker()) break;   // 回程路上也順手收
                Vector3 to = svc.Mouth - transform.position; to.y = 0f;
                if (to.magnitude < 24f && Vector3.Dot(transform.forward, to) > 0f)
                {
                    // 車庫門口有別台在進出：先停在路邊等（最多 20 秒）
                    if (!svc.TryDoor(this) && doorWait < 20f)
                    {
                        doorWait += dt;
                        drv.enabled = false;
                        car.SetInput(0f, 0f, 1f, true);
                        break;
                    }
                    svc.TryDoor(this);
                    // 進基地：先在馬路上偏一點，再轉進斜坡、車庫
                    Vector3 rightSide = Vector3.Cross(Vector3.up, svc.RoadDir);
                    float from = Mathf.Sign(Vector3.Dot(transform.position - svc.Mouth, svc.RoadDir));
                    if (from == 0f) from = 1f;
                    manual.Clear();
                    manual.Add(svc.Mouth + svc.RoadDir * from * 7f - rightSide * 2.5f);
                    manual.Add(svc.Mouth);
                    manual.Add(svc.DoorOutside);
                    manual.Add(svc.GarageInside);
                    manualIdx = 0;
                    drv.enabled = false;
                    Set(St.EnterGarage);
                    break;
                }
                if ((stTime > 200f || drv.StuckTime > 25f) && !Visible()) Despawn();
                break;
            }

            case St.EnterGarage:
                // 要進門了捲門還沒開好：先在門外停一下
                if (!parked && manualIdx >= 3 && svc.DoorOpenAmount < 0.9f) { car.SetInput(0f, 0f, 1f, true); break; }
                if (parked || Manual(10f, dt))
                {
                    car.SetInput(0f, 0f, 1f, true);
                    if (!parked) { parked = true; stTime = 0f; }
                    // 停好以後捲門放下來，完全關上才消失
                    if ((svc.DoorOpenAmount <= 0.001f && stTime > 0.5f) || stTime > 15f) Despawn();
                }
                else if (stTime > 60f && !Visible()) Despawn();
                break;
        }
    }

    // 路上被事故車擋住：拖吊車本來就是來收事故車的，就地停下來順便收（平台最多 3 台，滿了就繞過去）
    bool TryTakeBlocker()
    {
        if (drv.Blocker == null || drv.Gap > 8f) return false;
        var w = drv.Blocker.GetComponentInParent<SimpleVehicle>();
        if (w == null || !w.Wrecked || w.spec.kind == VehicleKind.TowAmbulance || TowCargo.Is(w.transform)) return false;
        if (inc == null || !inc.vehicles.Contains(w.gameObject) || st == St.Return)
        {
            if (!CanLoad(w.gameObject)) return false;
            var x = svc.Claim(w.gameObject, this);
            if (x == null) return false;
            jobs.Insert(0, x);
            inc = x;
            lostCurrent = false;
        }
        drv.enabled = false;
        car.SetInput(0f, 0f, 1f, true);
        Set(St.Working);
        StartCoroutine(Work());
        return true;
    }

    int loadedVehicles, bikesLoaded, loadMode;   // loadMode：0 還沒載、1 汽車、2 兩輪車
    const int MaxLoad = 2, MaxBikes = 4;

    static bool IsTwoWheel(GameObject g)
    {
        var sv = g != null ? g.GetComponent<SimpleVehicle>() : null;
        return sv != null && sv.TwoWheel;
    }

    bool CanLoad(GameObject g)
    {
        bool two = IsTwoWheel(g);
        if (two) return (loadMode == 0 || loadMode == 2) && bikesLoaded < MaxBikes;
        return (loadMode == 0 || loadMode == 1) && loadedVehicles < MaxLoad;
    }

    // 兩輪車排在平台上的位置（平台本身的前後座標，車頭側先放）
    static float BikeSlotZ(int i) => 1.45f - i * 0.95f;

    static float Volume(GameObject g)
    {
        if (g == null) return 0f;
        var b = WorldBounds(g);
        return b.size.x * b.size.y * b.size.z;
    }

    bool NothingLeft()
    {
        if (lostCurrent) return true;
        if (inc.player) return false;
        foreach (var v in inc.vehicles) if (v != null && !TowCargo.Is(v.transform)) return false;
        return true;
    }

    /// <summary>照 manual 的點開（純追蹤）。全部走完回傳 true。</summary>
    bool Manual(float maxKmh, float dt)
    {
        if (manualIdx >= manual.Count) { car.SetInput(0f, 0f, 1f, false); return true; }
        Vector3 pos = transform.position;
        Vector3 fwd = transform.forward; fwd.y = 0f; fwd.Normalize();
        Vector3 to = manual[manualIdx] - pos; to.y = 0f;
        bool last = manualIdx == manual.Count - 1;
        if (to.magnitude < (last ? 1.5f : 3.5f))
        {
            manualIdx++;
            if (manualIdx >= manual.Count) { car.SetInput(0f, 0f, 1f, false); return true; }
            to = manual[manualIdx] - pos; to.y = 0f;
            last = manualIdx == manual.Count - 1;
        }
        float alpha = Vector3.SignedAngle(fwd, to, Vector3.up);
        float v = car.ForwardSpeed;

        if (reverseT > 0f)
        {
            reverseT -= dt;
            car.SetInput(-0.6f, -Mathf.Sign(alpha), 0f, false);
            return false;
        }
        manualStuck = Mathf.Abs(v) < 0.3f ? manualStuck + dt : 0f;
        if (manualStuck > 3f) { manualStuck = 0f; reverseT = 1.5f; }

        float L = car.spec.wheelbase;
        float dist = Mathf.Max(2.5f, to.magnitude);
        float steerDeg = Mathf.Atan(2f * L * Mathf.Sin(alpha * Mathf.Deg2Rad) / dist) * Mathf.Rad2Deg;
        float steer = Mathf.Clamp(steerDeg / car.spec.maxSteerDeg, -1f, 1f);
        float want = maxKmh / 3.6f * Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(Mathf.Abs(alpha) / 90f));
        if (last) want = Mathf.Min(want, Mathf.Max(1.2f, to.magnitude * 0.6f));
        float thr = v < want ? Mathf.Clamp01((want - v) * 0.8f + 0.2f) : 0f;
        float brk = v > want + 0.5f ? Mathf.Clamp01((v - want) * 0.5f) : 0f;
        car.SetInput(thr, steer, brk, false);
        return false;
    }

    void StartReturn()
    {
        var net = RoadNetwork.Instance;
        int idx;
        Vector3 f = transform.forward; f.y = 0f;
        var route = RoadRoute.FromPosition(net, transform.position, f, Lateral, car.spec.size.x * 0.5f, out idx);
        if (route == null) { Despawn(); return; }
        route.goalEdge = svc.BaseEdge;
        drv.externalLimitKmh = 0f;
        drv.Init(car, route, idx, RoadDriver.ProfileFor(car.spec));
        drv.enabled = true;
        Set(St.Return);
    }

    void Despawn()
    {
        if (st == St.Done) return;
        st = St.Done;
        // 玩家的車不要真的刪掉（其他系統還拿著它），收起來就好
        if (inc != null && inc.playerRoot != null && inc.playerRoot.transform.IsChildOf(transform))
        {
            inc.playerRoot.transform.SetParent(svc.transform, true);
            inc.playerRoot.SetActive(false);
        }
        svc.Finished(this);
        Destroy(gameObject);
    }

    bool Visible()
    {
        foreach (var r in GetComponentsInChildren<Renderer>()) if (r.isVisible) return true;
        return false;
    }

    // ───────── 警示燈 ─────────

    void Update()
    {
        // 出勤中（出車庫 → 到現場 → 作業 → 回程）一直閃，收工才關
        if (lights != null) lights.beacons = st != St.Done;
    }

    // ───────── 場復 ─────────

    class Crew
    {
        public Transform t; public Transform body; public float phase;
        public Animator anim;          // 醫護人員模型（Blender 做的動畫）；沒有模型時是膠囊，anim = null
        public string move = "Walk";   // 走路時播哪一個：一般走路／捧著碎片走／抬擔架
        public bool holding;           // 手上捧著碎片：停下來時維持捧著的姿勢
        public string cur;
    }

    // 各種走法的動畫，原速播放時一秒走幾公尺（照 Blender 的步幅算）：實際速度除以它 = 動畫要播多快，腳才不會滑
    static float Stride(string s) => s == "CarryParts" ? 0.88f : s == "CarryStretcher" ? 0.6f : 1.0f;

    void Anim(Crew c, string s, float fade = 0.2f)
    {
        if (c.anim == null || c.cur == s) return;
        c.cur = s;
        c.anim.speed = 1f;
        c.anim.CrossFadeInFixedTime(s, fade);
    }

    void IdleAnim(Crew c)
    {
        if (c.anim == null) return;
        if (!c.holding) { Anim(c, "Idle"); return; }
        if (c.cur == "Hold") return;
        c.cur = "Hold";
        c.anim.speed = 1f;
        c.anim.CrossFade("PickUp", 0.2f, 0, 0.95f);   // 撿碎片動畫的最後：雙手捧在胸前
    }

    // 兩手中間、往前一點：碎片放這裡
    static Vector3 Hands(Crew c)
    {
        var l = c.anim.GetBoneTransform(HumanBodyBones.LeftHand); var r = c.anim.GetBoneTransform(HumanBodyBones.RightHand);
        if (l == null || r == null) return c.t.position + Vector3.up * 1.0f + c.t.forward * 0.3f;
        return (l.position + r.position) * 0.5f + c.t.forward * 0.06f;
    }

    static Material crewMat, helmetMat, injuredMat, stretcherMat;
    static Material M(ref Material m, Color c)
    {
        if (m != null) return m;
        var sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        m.color = c;
        return m;
    }

    static GameObject Prim(PrimitiveType type, Transform parent, Vector3 lp, Vector3 ls, Material m, string name)
    {
        var g = GameObject.CreatePrimitive(type);
        g.name = name;
        Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = lp;
        g.transform.localScale = ls;
        g.GetComponent<Renderer>().sharedMaterial = m;
        return g;
    }

    Crew SpawnCrew(int i)
    {
        var root = new GameObject("RescueCrew").transform;
        root.SetParent(svc.transform, true);
        Vector3 p = door.position + transform.forward * (i - 1.5f) * 0.8f + transform.right * 0.3f;
        p.y = Ground(p);
        root.position = p;
        root.rotation = Quaternion.LookRotation(transform.right, Vector3.up);
        var prefab = Resources.Load<GameObject>("Characters/Paramedic");
        if (prefab != null)
        {
            var av = Instantiate(prefab, root, false);
            av.name = "Paramedic";
            var an = av.GetComponent<Animator>();
            if (an != null) { an.applyRootMotion = false; an.cullingMode = AnimatorCullingMode.CullUpdateTransforms; an.Play("Idle", 0, 0f); }
            return new Crew { t = root, body = av.transform, phase = Random.value * 6f, anim = an, cur = "Idle" };
        }
        var body = Prim(PrimitiveType.Capsule, root, new Vector3(0f, 0.85f, 0f), new Vector3(0.5f, 0.85f, 0.42f), M(ref crewMat, new Color(0.78f, 0.93f, 0.08f)), "Body").transform;
        Prim(PrimitiveType.Sphere, body, new Vector3(0f, 1.0f, 0f), new Vector3(0.62f, 0.34f, 0.74f), M(ref helmetMat, new Color(0.95f, 0.95f, 0.95f)), "Helmet");
        Prim(PrimitiveType.Cube, body, new Vector3(0f, 0.15f, 0f), new Vector3(1.02f, 0.1f, 1.02f), M(ref helmetMat, new Color(0.95f, 0.95f, 0.95f)), "Band");
        return new Crew { t = root, body = body, phase = Random.value * 6f };
    }

    static readonly RaycastHit[] groundHits = new RaycastHit[8];
    static float Ground(Vector3 p)
    {
        int n = Physics.RaycastNonAlloc(p + Vector3.up * 2.5f, Vector3.down, groundHits, 8f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue, y = p.y;
        for (int i = 0; i < n; i++)
        {
            if (groundHits[i].collider.attachedRigidbody != null) continue;
            if (groundHits[i].distance < best) { best = groundHits[i].distance; y = groundHits[i].point.y; }
        }
        return y;
    }

    // animMove：位置由別人算好（抬擔架）時，用這個速度決定走路動畫
    void Step(Crew c, Vector3 dir, float speed, float dt, float animMove = -1f)
    {
        Vector3 p = c.t.position + dir * speed * dt;
        p.y = Ground(p);
        c.t.position = p;
        if (dir.sqrMagnitude > 1e-4f) c.t.rotation = Quaternion.Slerp(c.t.rotation, Quaternion.LookRotation(dir, Vector3.up), 1f - Mathf.Exp(-10f * dt));
        if (c.anim != null)
        {
            float mv = animMove >= 0f ? animMove : speed;
            if (mv > 0.05f) { Anim(c, c.move); c.anim.speed = Mathf.Clamp(mv / Stride(c.move), 0.6f, 1.7f); }
            else IdleAnim(c);
            return;
        }
        c.phase += dt * 9f;
        c.body.localPosition = new Vector3(0f, 0.85f + Mathf.Abs(Mathf.Sin(c.phase)) * 0.06f, 0f);
    }

    IEnumerator WalkTo(Crew c, Vector3 target, float speed = 1.6f)
    {
        float t = 0f;
        while (c.t != null && t < 25f)
        {
            Vector3 to = target - c.t.position; to.y = 0f;
            if (to.magnitude < 0.15f) break;
            float dt = Time.deltaTime;
            Step(c, to.normalized, Mathf.Min(speed, to.magnitude / Mathf.Max(dt, 1e-4f)), dt);
            t += dt;
            yield return null;
        }
        if (c.t != null) IdleAnim(c);
    }

    // 兩個人抬擔架一起走：前後各一人，擔架在中間
    IEnumerator WalkPair(Crew a, Crew b, Transform stretcher, Vector3 target, float speed = 1.0f)
    {
        Vector3 center = (a.t.position + b.t.position) * 0.5f;
        a.move = b.move = "CarryStretcher";
        float t = 0f;
        while (t < 30f)
        {
            Vector3 to = target - center; to.y = 0f;
            float dt = Time.deltaTime;
            if (to.magnitude < 0.2f) break;
            Vector3 dir = to.normalized;
            center += dir * Mathf.Min(speed * dt, to.magnitude);
            a.t.position = center + dir * 1.0f; b.t.position = center - dir * 1.0f;
            Step(a, dir, 0f, dt, speed); Step(b, dir, 0f, dt, speed);
            Vector3 sp = center; sp.y = Ground(center) + 0.95f;
            stretcher.position = sp;
            stretcher.rotation = Quaternion.LookRotation(dir, Vector3.up);
            t += dt;
            yield return null;
        }
        a.move = b.move = "Walk";
        IdleAnim(a); IdleAnim(b);
    }

    IEnumerator Run(IEnumerator e, System.Action done)
    {
        yield return StartCoroutine(e);
        done();
    }

    Vector3 SidePoint(float back, float side)
    {
        Vector3 p = transform.position - transform.forward * back + transform.right * side;
        p.y = Ground(p);
        return p;
    }

    IEnumerator Work()
    {
        yield return new WaitForSeconds(0.8f);
        var sc = svc.Gather(inc);
        // 四輪車沒有看得到的駕駛：先把駕駛抬出來放在車門旁
        foreach (var v in sc.vehicles)
        {
            var sv = v != null ? v.GetComponent<SimpleVehicle>() : null;
            if (sv != null && !sv.TwoWheel) sc.injured.Add(SpawnInjured(v.transform, sv.spec.size.x));
        }

        // 4 名場復人員：兩人抬擔架送傷者，另外兩人撿碎片丟上平台
        const int n = 4;
        var crew = new List<Crew>();
        for (int i = 0; i < n; i++) { crew.Add(SpawnCrew(i)); yield return new WaitForSeconds(0.35f); }

        bool aDone = false;
        int debrisDone = 0;
        StartCoroutine(Run(InjuredJob(crew[0], crew[1], sc.injured, sc.debris, false), () => aDone = true));
        StartCoroutine(Run(DebrisJob(crew[2], sc.debris, 35f), () => debrisDone++));
        StartCoroutine(Run(DebrisJob(crew[3], sc.debris, 35f), () => debrisDone++));
        float guard = 0f;
        while (!(aDone && debrisDone >= 2) && guard < 100f) { guard += Time.deltaTime; yield return null; }

        // 剩下沒撿完的碎片：一起收上平台
        bool tossed = false;
        foreach (var t in sc.debris)
            if (t != null && !TowCargo.Is(t)) { StartCoroutine(TossToBed(t, Random.Range(0.6f, 1.1f))); tossed = true; }
        if (tossed) yield return new WaitForSeconds(1.2f);

        // 事故車拖上平台（人員站到車尾兩側看著）
        inc.loading = true;
        var again = svc.Gather(inc);
        foreach (var v in again.vehicles) if (!sc.vehicles.Contains(v)) sc.vehicles.Add(v);
        for (int i = 0; i < crew.Count; i++)
            StartCoroutine(WalkTo(crew[i], SidePoint(car.spec.size.z * 0.5f - 0.5f + i * 0.9f, (i % 2 == 0 ? 1f : -1f) * 2.4f)));
        // 汽車：大的先上、往上疊（最多 MaxLoad 台）；機車、腳踏車：立著、橫的一台一台排在平台上（最多 MaxBikes 台）。
        // 一台拖吊車只載一種，第一台上去的決定；另一種和載不下的重新登記，讓下一台來。
        sc.vehicles.RemoveAll(v => v == null || TowCargo.Is(v.transform));
        sc.vehicles.Sort((x, y) => Volume(y).CompareTo(Volume(x)));
        foreach (var v in sc.vehicles)
        {
            if (v == null || TowCargo.Is(v.transform)) continue;
            if (!CanLoad(v)) { inc.vehicles.Remove(v); svc.Requeue(v); continue; }
            bool two = IsTwoWheel(v);
            if (loadMode == 0) loadMode = two ? 2 : 1;
            yield return StartCoroutine(LoadVehicle(v, two));
        }
        yield return new WaitForSeconds(0.6f);

        // 人員上車
        int back = 0;
        foreach (var c in crew) StartCoroutine(Run(WalkTo(c, door.position), () => back++));
        guard = 0f;
        while (back < crew.Count && guard < 30f) { guard += Time.deltaTime; yield return null; }
        foreach (var c in crew) if (c.t != null) Destroy(c.t.gameObject);
        yield return new WaitForSeconds(0.6f);
        NextJob();
    }

    // 這一件做完：還有排著的就接著去，沒有就回車庫
    void NextJob()
    {
        jobs.Remove(inc);
        if (inc.unit == this) svc.Complete(inc);   // 被別台收走的那件不歸我
        lostCurrent = false;
        jobs.RemoveAll(j => j == null);
        if (jobs.Count == 0) { StartReturn(); return; }
        inc = jobs[0];
        var net = RoadNetwork.Instance;
        int idx;
        Vector3 f = transform.forward; f.y = 0f;
        var route = RoadRoute.FromPosition(net, transform.position, f, Lateral, car.spec.size.x * 0.5f, out idx);
        if (route == null) { StartReturn(); return; }
        route.goalEdge = EdgeNear(inc.pos);
        drv.externalLimitKmh = 0f;
        drv.Init(car, route, idx, RoadDriver.ProfileFor(car.spec));
        drv.enabled = true;
        bestDist = float.MaxValue; rising = 0f;
        Set(St.ToScene);
    }

    public bool IsWorkingOn(RescueService.Incident x) => st == St.Working && inc == x;

    /// <summary>這件被路過的別台順便收了：之後在路上就直接接下一件。</summary>
    public void LoseJob(RescueService.Incident x)
    {
        if (inc != x) { jobs.Remove(x); return; }
        lostCurrent = true;
    }

    bool lostCurrent;

    Transform SpawnInjured(Transform vehicle, float width)
    {
        Vector3 f = vehicle.forward; f.y = 0f;
        if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
        f.Normalize();
        Vector3 left = -Vector3.Cross(Vector3.up, f);
        Vector3 p = vehicle.position + left * (width * 0.5f + 0.8f);
        float gy = Ground(p);
        // 路人 NPC 模型躺在車門旁（沒有模型才用膠囊）
        var prefab = Resources.Load<GameObject>("Characters/NPC_Generic");
        if (prefab != null)
        {
            var holder = new GameObject("InjuredHolder");
            holder.SetActive(false);
            var av = Instantiate(prefab, holder.transform);
            av.name = "Injured";
            av.transform.SetParent(null, true);
            Destroy(holder);
            SimpleVehicle.RandomLook(av);
            var pa = av.GetComponent<PassengerAvatar>();
            if (pa != null)
            {
                Vector3 hp = p; hp.y = gy + 0.12f;
                pa.Lie(null, hp, f);
                return av.transform;
            }
            Destroy(av);
        }
        p.y = gy + 0.25f;
        var g = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        g.name = "Injured";
        Destroy(g.GetComponent<Collider>());
        g.transform.position = p;
        g.transform.rotation = Quaternion.LookRotation(f, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);
        g.transform.localScale = new Vector3(0.45f, 0.85f, 0.42f);
        g.GetComponent<Renderer>().sharedMaterial = M(ref injuredMat, new Color(0.22f, 0.24f, 0.3f));
        return g.transform;
    }

    IEnumerator InjuredJob(Crew a, Crew b, List<Transform> injured, List<Transform> debris, bool alsoDebris)
    {
        foreach (var inj in new List<Transform>(injured))
        {
            if (inj == null || TowCargo.Is(inj)) continue;
            var ipa = inj.GetComponent<PassengerAvatar>();
            Vector3 p = ipa != null && ipa.hips != null ? ipa.hips.position : inj.position;   // 人物模型：以屁股為中心（根物件可能在腳底）
            p.y = Ground(p);
            Vector3 toTruck = door.position - p; toTruck.y = 0f;
            Vector3 dir = toTruck.sqrMagnitude > 1e-4f ? toTruck.normalized : transform.right;
            int arrived = 0;
            StartCoroutine(Run(WalkTo(a, p + dir * 1.0f), () => arrived++));
            StartCoroutine(Run(WalkTo(b, p - dir * 1.0f), () => arrived++));
            float g = 0f;
            while (arrived < 2 && g < 30f) { g += Time.deltaTime; yield return null; }
            if (inj == null) continue;

            // 擔架
            var stretcher = new GameObject("Stretcher").transform;
            stretcher.SetParent(svc.transform, true);
            Vector3 sp = p; sp.y = Ground(p) + 0.3f;
            stretcher.position = sp;
            stretcher.rotation = Quaternion.LookRotation(dir, Vector3.up);
            Prim(PrimitiveType.Cube, stretcher, Vector3.zero, new Vector3(0.6f, 0.06f, 1.9f), M(ref stretcherMat, new Color(0.95f, 0.6f, 0.1f)), "Bed");
            MakeCargo(inj);
            var pa = inj.GetComponent<PassengerAvatar>();
            if (pa != null)
            {
                // 人物模型（ragdoll 倒在地上的、或被抬出來的駕駛）：骨頭收回來，平躺在擔架上，頭朝前
                pa.Lie(stretcher, stretcher.position + Vector3.up * (0.03f + 0.12f * inj.lossyScale.y), stretcher.forward);
            }
            else
            {
                inj.SetParent(stretcher, true);
                inj.localPosition = new Vector3(0f, 0.25f, 0f);
                inj.localRotation = Quaternion.Euler(90f, 0f, 0f);
            }
            yield return new WaitForSeconds(0.5f);
            yield return StartCoroutine(WalkPair(a, b, stretcher, door.position + transform.right * 1.2f));
            yield return new WaitForSeconds(0.3f);
            // 抬進救護廂：NPC 的人直接收掉；玩家那邊的乘客收起來（其他系統可能還拿著它）
            if (inj != null && (inj.name == "Injured" || inj.name == "Capsule")) Destroy(stretcher.gameObject);
            else
            {
                if (inj != null) { inj.SetParent(svc.transform, true); inj.gameObject.SetActive(false); }
                Destroy(stretcher.gameObject);
            }
        }
        if (alsoDebris)
        {
            int done = 0;
            StartCoroutine(Run(DebrisJob(a, debris, 25f), () => done++));
            StartCoroutine(Run(DebrisJob(b, debris, 25f), () => done++));
            float g = 0f;
            while (done < 2 && g < 40f) { g += Time.deltaTime; yield return null; }
        }
    }

    IEnumerator DebrisJob(Crew c, List<Transform> debris, float timeLimit)
    {
        float start = Time.time;
        var hand = new List<Transform>();
        while (Time.time - start < timeLimit && c.t != null)
        {
            Transform pick = null; float bd = float.MaxValue;
            foreach (var t in debris)
            {
                if (t == null || TowCargo.Is(t)) continue;
                float d = RescueService.Flat(t.position - c.t.position);
                if (d < bd) { bd = d; pick = t; }
            }
            if (pick == null) break;
            yield return StartCoroutine(WalkTo(c, pick.position));
            if (c.t == null) yield break;
            // 蹲下撿（Med_PickUp）：第 28 格雙手抓到地上的東西 → 碎片收到手上，跟著手站起來
            if (c.anim != null) { Anim(c, "PickUp", 0.15f); yield return new WaitForSeconds(28f / 30f); }
            if (c.t == null) yield break;
            Transform grip = c.anim != null ? c.anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
            hand.Clear();
            foreach (var t in debris)
            {
                if (hand.Count >= 6) break;
                if (t == null || TowCargo.Is(t)) continue;
                if (RescueService.Flat(t.position - c.t.position) > 2.5f) continue;
                MakeCargo(t);
                if (grip != null)
                {
                    t.SetParent(grip, true);
                    t.position = Hands(c) + c.t.right * Random.Range(-0.08f, 0.08f) + Vector3.up * hand.Count * 0.05f;
                }
                else
                {
                    t.SetParent(c.t, true);
                    t.localPosition = new Vector3(Random.Range(-0.2f, 0.2f), 1.1f + hand.Count * 0.08f, 0.45f);
                }
                hand.Add(t);
            }
            if (c.anim != null) { c.holding = true; yield return new WaitForSeconds((54f - 28f) / 30f); }   // 站起來、捧到胸前
            else yield return new WaitForSeconds(0.3f);
            if (c.t == null) yield break;
            float side = Vector3.Dot(c.t.position - transform.position, transform.right) >= 0f ? 1f : -1f;
            if (c.anim != null) { c.move = "CarryParts"; c.cur = null; }   // 雙手捧著走過去
            yield return StartCoroutine(WalkTo(c, SidePoint(2.5f, side * 1.8f)));
            if (c.t == null) yield break;
            if (c.anim != null && bed != null)
            {
                // 面向平台，往上丟（Med_Toss）：第 14 格手舉到最高、碎片出手
                Vector3 fb = bed.position - c.t.position; fb.y = 0f;
                if (fb.sqrMagnitude > 1e-4f) c.t.rotation = Quaternion.LookRotation(fb.normalized, Vector3.up);
                Anim(c, "Toss", 0.1f);
                yield return new WaitForSeconds(13f / 30f);
            }
            foreach (var t in hand) if (t != null) StartCoroutine(TossToBed(t, 0.5f));
            c.holding = false;
            c.move = "Walk";
            yield return new WaitForSeconds(c.anim != null ? 26f / 30f : 0.4f);   // 丟完手收回來
            if (c.anim != null) c.cur = null;
        }
    }

    // 碎片丟上平台：拋物線飛過去，落在平台後半段
    IEnumerator TossToBed(Transform t, float dur)
    {
        MakeCargo(t);
        t.SetParent(null, true);
        Vector3 p0 = t.position;
        Quaternion r0 = t.rotation;
        Vector3 local = new Vector3(Random.Range(-0.85f, 0.85f), 0.12f + Random.value * 0.12f, Random.Range(-1.7f, 0.2f));
        Quaternion lr = Quaternion.Euler(0f, Random.Range(0f, 360f), Random.Range(-10f, 10f));
        float k = 0f;
        while (k < 1f && t != null && bed != null)
        {
            k += Time.deltaTime / dur;
            float e = Mathf.Clamp01(k);
            Vector3 p1 = bed.TransformPoint(local);
            t.position = Vector3.Lerp(p0, p1, e) + Vector3.up * Mathf.Sin(e * Mathf.PI) * 1.2f;
            t.rotation = Quaternion.Slerp(r0, bed.rotation * lr, e);
            yield return null;
        }
        if (t != null && bed != null)
        {
            t.SetParent(bed, true);
            t.localPosition = local;
            t.localRotation = lr;
        }
    }

    // 事故車拖上平台：先拉到車尾後面，再順著平台拉上去，扶正、對齊車身
    IEnumerator LoadVehicle(GameObject v, bool two)
    {
        MakeCargo(v.transform);
        Transform vt = v.transform;
        vt.SetParent(null, true);
        Vector3 p0 = vt.position;
        Quaternion r0 = vt.rotation;
        // 汽車順著平台；兩輪車轉 90 度橫著立在平台上
        Quaternion rot = two ? transform.rotation * Quaternion.Euler(0f, 90f, 0f) : transform.rotation;

        // 先轉到最終方向量外形：底部中心離 pivot 多遠、多高
        vt.rotation = rot;
        Bounds b = WorldBounds(v);
        Vector3 offset = vt.position - new Vector3(b.center.x, b.min.y, b.center.z);
        float h = b.size.y, len = Vector3.Dot(b.size, new Vector3(Mathf.Abs(transform.forward.x), 0f, Mathf.Abs(transform.forward.z)));
        vt.rotation = r0;

        Vector3 up = transform.up, fwd = transform.forward;
        Vector3 behind = bed.position - fwd * (1.9f + len * 0.5f + 0.6f);
        behind.y = Ground(behind);
        Vector3 pBehind = behind + offset;

        float dur1 = Mathf.Clamp(Vector3.Distance(p0, pBehind) / 3f, 0.8f, 2.5f);
        for (float k = 0f; k < 1f; k += Time.deltaTime / dur1)
        {
            if (vt == null) yield break;
            float e = Mathf.SmoothStep(0f, 1f, k);
            vt.position = Vector3.Lerp(p0, pBehind, e) + Vector3.up * Mathf.Sin(e * Mathf.PI) * 0.3f;
            vt.rotation = Quaternion.Slerp(r0, rot, e);
            yield return null;
        }
        Vector3 pBed = (two ? bed.TransformPoint(new Vector3(0f, 0.02f, BikeSlotZ(bikesLoaded))) : bed.position + up * bedStack) + offset;
        for (float k = 0f; k < 1f; k += Time.deltaTime / 2.2f)
        {
            if (vt == null) yield break;
            float e = Mathf.SmoothStep(0f, 1f, k);
            vt.position = Vector3.Lerp(pBehind, pBed, e) + up * Mathf.Sin(e * Mathf.PI) * 0.25f;
            vt.rotation = rot;
            yield return null;
        }
        if (vt == null) yield break;
        vt.position = pBed;
        vt.rotation = rot;
        vt.SetParent(bed, true);
        if (two) bikesLoaded++;
        else { bedStack += h; loadedVehicles++; }
    }

    static Bounds WorldBounds(GameObject g)
    {
        var rs = g.GetComponentsInChildren<MeshRenderer>();   // 只算車殼，冒煙的粒子不算
        if (rs.Length == 0) return new Bounds(g.transform.position, Vector3.one);
        Bounds b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
        return b;
    }

    // 收走的東西：物理關掉（不會再撞、不會再掉），其他系統看到 TowCargo 就不管它
    static void MakeCargo(Transform t)
    {
        if (t == null) return;
        foreach (var rb in t.GetComponentsInChildren<Rigidbody>())
        {
            if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.None;
        }
        foreach (var c in t.GetComponentsInChildren<Collider>()) c.enabled = false;
        foreach (var ps in t.GetComponentsInChildren<ParticleSystem>()) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        foreach (var vd in t.GetComponentsInChildren<VehicleDriver>()) vd.enabled = false;
        foreach (var pi in t.GetComponentsInChildren<PlayerVehicleInput>()) pi.enabled = false;
        foreach (var rd in t.GetComponentsInChildren<RoadDriver>()) rd.enabled = false;
        if (t.GetComponent<TowCargo>() == null) t.gameObject.AddComponent<TowCargo>();
    }
}
