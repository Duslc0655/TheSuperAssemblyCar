using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 路上的考驗。每種事件放在規劃路線的某一段（sStart ~ sEnd），車子開進去就生效。
/// 事件位置是固定的，每次重玩都一樣：玩家才分得出是車子設計的問題還是運氣。
/// </summary>
public abstract class Hazard : MonoBehaviour
{
    public LevelRunner level;
    public HazardSpec spec;
    public float sStart, sEnd;
    public Vector3 pos, dir, right;
    public float halfWidth;
    public Vector3 roadCenter;

    // 統計（給診斷書）
    public bool Entered { get; protected set; }
    public float PeakVerticalG, PeakHorizontalG, PeakPassengerG;
    public float SecondsInside;

    public abstract string Title { get; }
    public virtual string Warning => "前方：" + Title;
    public virtual Color MarkerColor => new Color(1f, 0.6f, 0.1f, 0.45f);

    public static Hazard Create(HazardKind k, LevelRunner lv)
    {
        var go = new GameObject("Hazard_" + k);
        go.transform.SetParent(lv.transform, false);
        switch (k)
        {
            case HazardKind.Bumps: return go.AddComponent<BumpsHazard>();
            case HazardKind.KidCrossing: return go.AddComponent<KidHazard>();
            case HazardKind.Rain: return go.AddComponent<RainHazard>();
            case HazardKind.SideWind: return go.AddComponent<WindHazard>();
            case HazardKind.FallingBarrels: return go.AddComponent<BarrelHazard>();
            case HazardKind.SuddenStop: return go.AddComponent<SuddenStopHazard>();
        }
        Destroy(go);
        return null;
    }

    public void Init(LevelRunner lv, HazardSpec h, float s)
    {
        level = lv; spec = h;
        sStart = s; sEnd = s + h.length;
        pos = lv.PointAt(s);
        dir = lv.DirAt(s);
        right = Vector3.Cross(Vector3.up, dir);
        halfWidth = lv.net.HalfWidthNear(pos, out roadCenter);
        transform.position = pos;
        BuildMarker();
        Build();
    }

    protected abstract void Build();

    /// <summary>NPC 駕駛在這一段要開多慢（0 = 不限）。</summary>
    public virtual float NpcLimitAt(float s) { return 0f; }

    public bool Inside(float s) { return s >= sStart && s <= sEnd; }
    public bool CarInside => level != null && Inside(level.ProgressS) && level.OffRoute < halfWidth + 6f;

    // 路面上的半透明色塊：小地圖上也看得到
    void BuildMarker()
    {
        for (float s = sStart; s <= sEnd; s += Mathf.Max(4f, (sEnd - sStart) / 8f))
        {
            Vector3 p = level.PointAt(s);
            float y = LevelFx.GroundY(p, p.y);
            var m = LevelFx.Prim(PrimitiveType.Cylinder, transform, new Vector3(p.x, y + 0.04f, p.z),
                                 new Vector3(5f, 0.01f, 5f), MarkerColor, false, true);
            m.name = "Marker";
        }
        // 路邊的三角錐
        Vector3 c0 = pos + right * (halfWidth + 0.8f);
        var cone = LevelFx.Prim(PrimitiveType.Cylinder, transform, new Vector3(c0.x, LevelFx.GroundY(c0, c0.y) + 0.45f, c0.z),
                                new Vector3(0.45f, 0.45f, 0.45f), new Color(1f, 0.45f, 0.05f));
        cone.name = "Cone";
    }

    protected virtual void Update()
    {
        if (level == null || level.Finished) return;
        if (CarInside)
        {
            if (!Entered) { Entered = true; OnEnter(); }
            SecondsInside += Time.deltaTime;
            var m = level.Monitor;
            if (m != null)
            {
                PeakVerticalG = Mathf.Max(PeakVerticalG, m.VerticalG);
                PeakHorizontalG = Mathf.Max(PeakHorizontalG, m.HorizontalG);
                PeakPassengerG = Mathf.Max(PeakPassengerG, m.PassengerG);
            }
        }
    }

    protected virtual void OnEnter()
    {
        if (level.Hud != null) level.Hud.Banner(Title, MarkerColor);
    }
}

// ───────────────────────── 施工顛簸路 ─────────────────────────
// 方塊車底盤很低，真的放凸起物會整台卡住，所以凸起只是外觀（沒有碰撞），
// 前後輪壓過每一條時，用「往上踢一下」模擬顛簸：車速越快踢越大。
// 車內感受到的 G 力 = 這一下的垂直加速度 × 避震比例（GScale），由 TripMonitor 量。
public class BumpsHazard : Hazard
{
    public override string Title => "施工顛簸路面";
    public override string Warning => "前方施工路面不平，請減速";

    readonly List<float> lines = new List<float>();
    float lastFront = float.MinValue, lastRear = float.MinValue;

    protected override void Build()
    {
        for (float s = sStart + 2f; s < sEnd; s += 2.2f)
        {
            lines.Add(s);
            Vector3 p = level.PointAt(s);
            Vector3 d = level.DirAt(s);
            Vector3 c; float hw = level.net.HalfWidthNear(p, out c);
            Vector3 mid = c + d * Vector3.Dot(p - c, d);   // 以道路中心橫跨整條路
            mid.y = LevelFx.GroundY(p, p.y) + 0.04f;
            var bump = LevelFx.Prim(PrimitiveType.Cube, transform, mid, new Vector3(2f * hw + 1f, 0.08f, 0.35f),
                                    lines.Count % 2 == 0 ? new Color(0.95f, 0.65f, 0.1f) : new Color(0.15f, 0.15f, 0.15f));
            bump.transform.rotation = Quaternion.LookRotation(d, Vector3.up);
            bump.name = "Bump";
        }
    }

    public override float NpcLimitAt(float s)
    {
        return (s > sStart - 25f && s < sEnd) ? 12f : 0f;
    }

    void FixedUpdate()
    {
        if (level == null || level.Finished || level.Car == null) return;
        var rb = level.Car.MainBody;
        if (rb == null || level.OffRoute > halfWidth + 3f) return;
        float half = Mathf.Max(0.8f, level.Profile.trackWidth > 0f ? level.Car.LocalBounds.size.z * 0.35f : 1f);
        float sF = level.ProgressS + half, sR = level.ProgressS - half;
        float v = Mathf.Abs(Vector3.Dot(rb.linearVelocity, rb.transform.forward));
        Vector3 fwd = rb.transform.forward;
        foreach (float l in lines)
        {
            if (lastFront < l && sF >= l) Kick(rb, rb.worldCenterOfMass + fwd * half, v);
            if (lastRear < l && sR >= l) Kick(rb, rb.worldCenterOfMass - fwd * half, v);
        }
        lastFront = sF; lastRear = sR;
    }

    // 往上的速度變化：低速 0.35 m/s，每 1 m/s 多 0.12 m/s（強度可調）
    void Kick(Rigidbody rb, Vector3 at, float v)
    {
        float dv = (0.35f + 0.12f * v) * spec.strength;
        rb.AddForceAtPosition(Vector3.up * dv * rb.mass, at, ForceMode.Impulse);
    }
}

// ───────────────────────── 小孩從路口衝出來 ─────────────────────────
public class KidHazard : Hazard
{
    public override string Title => "學區：小孩可能衝出來";
    public override Color MarkerColor => new Color(1f, 0.9f, 0.1f, 0.45f);

    GameObject kid;
    Rigidbody kidRb;
    float sKid;
    int phase;        // 0 等待、1 衝出、2 嚇到停住、3 走掉
    float timer;
    Vector3 from, stopAt, to;

    protected override void Build()
    {
        sKid = (sStart + sEnd) * 0.5f;
        Vector3 lane = level.PointAt(sKid);
        Vector3 d = level.DirAt(sKid);
        Vector3 rt = Vector3.Cross(Vector3.up, d);
        float y = LevelFx.GroundY(lane, lane.y);
        Vector3 c; float hw = level.net.HalfWidthNear(lane, out c);
        float laneOff = Vector3.Dot(lane - c, rt);
        from = c + rt * (hw + 1.5f); from.y = y;
        stopAt = c + rt * laneOff; stopAt.y = y;
        to = c - rt * (hw + 2f); to.y = y;
    }

    public override float NpcLimitAt(float s)
    {
        return (s > sStart - 30f && s < sEnd) ? 20f : 0f;
    }

    protected override void Update()
    {
        base.Update();
        if (level == null || level.Finished) return;
        var m = level.Monitor;
        float v = m != null ? Mathf.Max(0f, m.Speed) : 0f;
        if (phase == 0)
        {
            // 依車速決定什麼時候衝出：留給駕駛大約 2.2 秒反應＋煞車
            float trigger = Mathf.Max(14f, v * 2.2f);
            if (level.ProgressS > sKid - trigger && level.ProgressS < sKid)
            {
                Spawn();
                phase = 1;
                if (level.Hud != null) level.Hud.Banner("小孩衝出來了！快煞車！", new Color(1f, 0.3f, 0.2f));
            }
            return;
        }
        if (kid == null) return;
        timer += Time.deltaTime;
    }

    void FixedUpdate()
    {
        if (kidRb == null) return;
        Vector3 p = kidRb.position;
        Vector3 target = phase == 1 ? stopAt : to;
        if (phase == 2)
        {
            if (timer > 2.2f) { phase = 3; timer = 0f; }
            return;
        }
        float speed = phase == 1 ? 3.2f : 2f;
        Vector3 goal = new Vector3(target.x, p.y, target.z);
        Vector3 next = Vector3.MoveTowards(p, goal, speed * Time.fixedDeltaTime);
        kidRb.MovePosition(next);
        if ((next - goal).sqrMagnitude < 0.01f)
        {
            if (phase == 1) { phase = 2; timer = 0f; }
            else if (phase == 3) { Destroy(kid); kid = null; kidRb = null; }
        }
    }

    void Spawn()
    {
        kid = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        kid.name = "Kid";
        kid.transform.SetParent(transform, true);
        kid.transform.position = from + Vector3.up * 0.6f;
        kid.transform.localScale = new Vector3(0.45f, 0.6f, 0.45f);
        kid.GetComponent<Renderer>().sharedMaterial = LevelFx.Lit(new Color(1f, 0.85f, 0.2f));
        kidRb = kid.AddComponent<Rigidbody>();
        kidRb.isKinematic = true;
        kidRb.interpolation = RigidbodyInterpolation.Interpolate;
        var hit = kid.AddComponent<KidHit>();
        hit.level = level;
        // 書包
        LevelFx.Prim(PrimitiveType.Cube, kid.transform, kid.transform.position + Vector3.up * 0.1f - right * 0.2f,
                     new Vector3(0.3f, 0.35f, 0.2f), new Color(0.9f, 0.2f, 0.2f));
    }
}

public class KidHit : MonoBehaviour
{
    public LevelRunner level;
    void OnCollisionEnter(Collision c)
    {
        if (level == null || level.Finished) return;
        if (level.IsPlayerCar(c.collider))
            level.Finish(false, FailKind.HitPedestrian, "車速 " + (level.Monitor != null ? (level.Monitor.Speed * 3.6f).ToString("0") : "?") + " km/h 時撞到衝出來的小孩");
    }
}

// ───────────────────────── 陣雨 ─────────────────────────
public class RainHazard : Hazard
{
    public override string Title => "午後雷陣雨";
    public override Color MarkerColor => new Color(0.3f, 0.5f, 1f, 0.4f);
    ParticleSystem rain;

    protected override void Build()
    {
        // 雨區上方一片烏雲（小地圖、遠處都看得到）
        Vector3 mid = level.PointAt((sStart + sEnd) * 0.5f);
        float len = sEnd - sStart;
        LevelFx.Prim(PrimitiveType.Cylinder, transform, mid + Vector3.up * 22f, new Vector3(len, 1.5f, len), new Color(0.25f, 0.27f, 0.32f, 0.6f), false, true).name = "Cloud";
        rain = LevelFx.Rain(transform);
    }

    protected override void Update()
    {
        base.Update();
        if (rain == null || level == null) return;
        bool on = CarInside && !level.Finished;
        Transform body = level.Car != null ? level.Car.VehicleTransform : null;
        if (body != null) rain.transform.position = body.position + Vector3.up * 14f;
        if (on && !rain.isPlaying) rain.Play();
        if (!on && rain.isPlaying) rain.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }
}

// ───────────────────────── 強側風 ─────────────────────────
public class WindHazard : Hazard
{
    public override string Title => "強側風";
    public override Color MarkerColor => new Color(0.8f, 0.95f, 1f, 0.45f);

    // 風壓：每平方公尺受風面積產生多少推力（N）。翻車力矩 = 推力 × 受風中心高度
    // 校正（Play 模式實測）：基本款車子（受風 8 m²）完全不會倒；三片防雨棚的車（受風 17.5 m²、中心 1.9 m）
    // 在陣風較強時會翻；同一台車加 2 塊配重塊就撐得住（強度 1.15 的山區側風仍有風險）。
    // 城市裡車子縮成 0.5 倍：受風面積 ×1/4、力臂 ×1/2、輪距 ×1/2，翻車力矩相對變成 1/4，所以風壓 ×4（18 → 72）。
    public static float Pressure = 58f;
    ParticleSystem streaks;
    public float LastForce { get; private set; }
    public float PeakForce { get; private set; }
    public float PeakRoll { get; private set; }

    protected override void Build()
    {
        streaks = LevelFx.Wind(transform);
        // 路邊的風向旗
        for (int k = 0; k < 2; k++)
        {
            Vector3 p = level.PointAt(k == 0 ? sStart : sEnd) - right * (halfWidth + 1f);
            float y = LevelFx.GroundY(p, p.y);
            LevelFx.Prim(PrimitiveType.Cylinder, transform, new Vector3(p.x, y + 2f, p.z), new Vector3(0.1f, 2f, 0.1f), Color.white);
            var flag = LevelFx.Prim(PrimitiveType.Cube, transform, new Vector3(p.x, y + 3.6f, p.z) + right * 0.6f, new Vector3(1.2f, 0.5f, 0.05f), new Color(1f, 0.3f, 0.2f));
            flag.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }
    }

    public override float NpcLimitAt(float s)
    {
        return (s > sStart - 20f && s < sEnd) ? 25f : 0f;
    }

    protected override void Update()
    {
        base.Update();
        if (streaks == null || level == null) return;
        bool on = CarInside && !level.Finished;
        Transform body = level.Car != null ? level.Car.VehicleTransform : null;
        if (body != null) streaks.transform.position = body.position + Vector3.up * 2.5f - right * 8f;
        LevelFx.SetWindDirection(streaks, right * 18f);
        if (on && !streaks.isPlaying) streaks.Play();
        if (!on && streaks.isPlaying) streaks.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    void FixedUpdate()
    {
        LastForce = 0f;
        if (level == null || level.Finished || !CarInside) return;
        var rb = level.Car != null ? level.Car.MainBody : null;
        if (rb == null) return;
        // 陣風：0.75 ~ 1.25 倍來回變化
        float gust = 0.75f + 0.5f * Mathf.PerlinNoise(Time.time * 0.8f, 3.1f);
        float F = Pressure * spec.strength * level.Profile.windArea * gust;
        float h = Mathf.Max(0.5f, level.Profile.windCenterHeight);
        // 往路邊推一點（側滑），主要是讓車身往路邊側傾（翻車力矩）
        rb.AddForce(right * F * 0.35f, ForceMode.Force);
        rb.AddTorque(-dir * F * h, ForceMode.Force);
        LastForce = F;
        PeakForce = Mathf.Max(PeakForce, F);
        float roll = Vector3.Angle(rb.transform.up, Vector3.up);
        PeakRoll = Mathf.Max(PeakRoll, roll);
    }
}

// ───────────────────────── 卡車掉瓦斯桶 ─────────────────────────
public class BarrelHazard : Hazard
{
    public override string Title => "前方卡車掉落瓦斯桶";
    public override Color MarkerColor => new Color(1f, 0.3f, 0.2f, 0.45f);
    bool dropped;
    float sDrop;
    readonly List<GameObject> barrels = new List<GameObject>();

    protected override void Build()
    {
        sDrop = (sStart + sEnd) * 0.5f;
    }

    public override float NpcLimitAt(float s)
    {
        return (s > sStart - 20f && s < sEnd) ? 25f : 0f;
    }

    protected override void Update()
    {
        base.Update();
        if (dropped || level == null || level.Finished) return;
        if (level.ProgressS > sDrop - 30f && level.ProgressS < sDrop)
        {
            dropped = true;
            Drop();
            if (level.Hud != null) level.Hud.Banner("瓦斯桶滾過來了！", new Color(1f, 0.3f, 0.2f));
        }
    }

    void Drop()
    {
        Vector3 lane = level.PointAt(sDrop);
        Vector3 d = level.DirAt(sDrop);
        Vector3 rt = Vector3.Cross(Vector3.up, d);
        Vector3 c; float hw = level.net.HalfWidthNear(lane, out c);
        float y = LevelFx.GroundY(lane, lane.y);
        for (int k = 0; k < 3; k++)
        {
            Vector3 p = c + rt * (hw - 0.6f) + d * (k - 1) * 2.5f;
            p.y = y + 0.4f + k * 0.15f;
            var b = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            b.name = "GasBarrel";
            b.transform.SetParent(transform, true);
            b.transform.position = p;
            b.transform.rotation = Quaternion.LookRotation(Vector3.up, d) ;   // 躺平，軸沿著行進方向，才會橫向滾
            b.transform.localScale = new Vector3(0.6f, 0.45f, 0.6f);
            b.GetComponent<Renderer>().sharedMaterial = LevelFx.Lit(new Color(0.2f, 0.45f, 0.85f));
            var rb = b.AddComponent<Rigidbody>();
            rb.mass = 2f;
            rb.linearVelocity = -rt * (3.2f + k * 0.5f);
            rb.angularVelocity = d * (6f + k);
            barrels.Add(b);
        }
        Invoke(nameof(Cleanup), 20f);
    }

    void Cleanup()
    {
        foreach (var b in barrels) if (b != null) Destroy(b);
        barrels.Clear();
    }
}

// ───────────────────────── 前車急煞（上班車潮） ─────────────────────────
public class SuddenStopHazard : Hazard
{
    public override string Title => "上班車潮：前車急煞";
    public override Color MarkerColor => new Color(1f, 0.5f, 0.6f, 0.45f);

    SimpleVehicle lead;
    RoadDriver leadDriver;
    int phase;      // 0 還沒出現、1 前車在開、2 急煞中、3 結束
    float timer;
    float sBrake;

    protected override void Build()
    {
        sBrake = (sStart + sEnd) * 0.5f;
    }

    public override float NpcLimitAt(float s)
    {
        return (s > sStart - 30f && s < sEnd) ? 30f : 0f;
    }

    protected override void Update()
    {
        base.Update();
        if (level == null || level.Finished) return;
        if (phase == 0 && level.ProgressS > sStart - 55f && level.ProgressS < sBrake - 20f)
        {
            SpawnLead(level.ProgressS + 22f);
            phase = 1;
        }
        else if (phase == 1 && lead != null)
        {
            Vector3 b = level.PointAt(sBrake);
            Vector3 d = lead.transform.position - b; d.y = 0f;
            if (d.magnitude < 5f || timer > 25f)
            {
                phase = 2; timer = 0f;
                leadDriver.enabled = false;
                lead.SetInput(0f, 0f, 1f, false);
                if (level.Hud != null) level.Hud.Banner("前車急煞！", new Color(1f, 0.3f, 0.2f));
            }
        }
        else if (phase == 2 && lead != null)
        {
            lead.SetInput(0f, 0f, 1f, false);
            if (timer > 3.5f) { phase = 3; leadDriver.enabled = true; }
        }
        else if (phase == 3 && lead != null && timer > 30f)
        {
            Destroy(lead.gameObject);
        }
        timer += Time.deltaTime;
    }

    void SpawnLead(float s)
    {
        Vector3 p = level.PointAt(s);
        Vector3 d = level.DirAt(s);
        var spec = VehicleSpec.Get(VehicleKind.Sedan);
        p.y = LevelFx.GroundY(p, p.y) + spec.size.y * 0.5f + 0.05f;
        lead = SimpleVehicle.Create(VehicleKind.Sedan, p, Quaternion.LookRotation(d, Vector3.up));
        lead.transform.SetParent(transform, true);
        foreach (var r in lead.GetComponentsInChildren<Renderer>())
            if (r.sharedMaterial != null && r.sharedMaterial.HasProperty("_BaseColor") && r.sharedMaterial.GetColor("_BaseColor").b > 0.5f)
                r.sharedMaterial.SetColor("_BaseColor", new Color(0.9f, 0.9f, 0.9f));
        int idx;
        var route = RoadRoute.FromPosition(level.net, p, d, 0.5f, spec.size.x * 0.5f, out idx);
        route.goalNode = level.goalNode;
        leadDriver = lead.gameObject.AddComponent<RoadDriver>();
        leadDriver.Init(lead, route, idx, RoadDriver.ProfileFor(spec));
        leadDriver.speedLimitKmh = 32f;
        timer = 0f;
    }
}
