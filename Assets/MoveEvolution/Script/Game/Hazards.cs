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
        HideParts();
    }

    protected abstract void Build();

    /// <summary>NPC 駕駛在這一段要開多慢（0 = 不限）。</summary>
    public virtual float NpcLimitAt(float s) { return 0f; }

    public bool Inside(float s) { return s >= sStart && s <= Mathf.Min(sEnd, validUntil); }
    public bool CarInside => level != null && Inside(level.ProgressS) && level.OffRoute < halfWidth + 6f;
    /// <summary>玩家正沿著關卡路線開（沒有繞到別條路上）。</summary>
    public bool PlayerOnRoute => level != null && level.OffRoute < halfWidth + 6f;

    // ───── 繞路也躲不掉：事件綁在「這趟行程」上，不是綁在某條路上 ─────
    // 玩家離開路線、導航重新規劃時，LevelRunner 會把還沒開始的事件（!Locked）搬到新路線前方，
    // 照原本的先後順序和相對距離重新鋪一次。所以事件平常藏起來，開到前方 RevealAhead 公尺內才顯示，玩家看不到它搬家。
    public const float RevealAhead = 70f;
    public bool Revealed { get; private set; }
    readonly List<Renderer> hiddenParts = new List<Renderer>();
    protected bool retired;
    float validUntil = float.MaxValue;   // 路線改過之後，這個 s 以後已經換成別條路，事件在那之後不再生效
    protected float ValidUntil => validUntil;

    /// <summary>已經開始演（或演完）的事件不能搬走。</summary>
    public virtual bool Locked => Entered;

    /// <summary>被搬到新路線時，舊的這份收掉。</summary>
    public virtual void Retire()
    {
        retired = true;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    /// <summary>路線在 cutS 之後換成了別條路（只呼叫在 Locked、沒被搬走的事件上）。</summary>
    public virtual void OnRouteChanged(float cutS)
    {
        validUntil = Mathf.Min(validUntil, cutS);
    }

    void HideParts()
    {
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            if (!r.enabled || r.GetComponentInParent<SimpleVehicle>() != null) continue;   // 前車急煞的車子本身是普通車，照常顯示
            r.enabled = false;
            hiddenParts.Add(r);
        }
    }

    public void Reveal()
    {
        if (Revealed) return;
        Revealed = true;
        foreach (var r in hiddenParts) if (r != null) r.enabled = true;
        hiddenParts.Clear();
    }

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
        if (retired || level == null || level.Finished) return;
        if (!Revealed && PlayerOnRoute && level.ProgressS > sStart - RevealAhead && level.ProgressS <= sEnd) Reveal();
        if (CarInside)
        {
            if (!Entered) { Entered = true; Reveal(); OnEnter(); }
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
        // 一格物理最多踢前、後各一下（進度一次跳過好幾條時，不會好幾下疊在同一格）
        bool kickedF = false, kickedR = false;
        foreach (float l in lines)
        {
            if (l > ValidUntil) break;   // 路線改過，後面那段已經是別條路
            if (!kickedF && lastFront < l && sF >= l) { kickedF = true; Kick(rb, rb.worldCenterOfMass + fwd * half, v); }
            if (!kickedR && lastRear < l && sR >= l) { kickedR = true; Kick(rb, rb.worldCenterOfMass - fwd * half, v); }
        }
        lastFront = sF; lastRear = sR;
    }

    // 往上的速度變化：低速 0.35 m/s，每 1 m/s 多 0.12 m/s（強度可調）
    // 以前每壓過一條都直接「加」往上的速度，空中也照踢：50 km/h、強度 1.2 時每條踢 2.4 m/s，前後輪各一下，
    // 0.16 秒就加 4.8 m/s，重力只扣得掉 1.5 m/s → 越踢越高、車頭被抬起來，整台往斜上飛。
    // 現在：那一端的輪子要貼著地面才踢；而且只把那一端「抬到」dv，已經在往上彈就不再加。
    void Kick(Rigidbody rb, Vector3 at, float v)
    {
        float dv = (0.35f + 0.12f * v) * spec.strength;
        if (!Grounded(rb, at)) return;   // 已經離地：壓不到凸起
        float up = Vector3.Dot(rb.GetPointVelocity(at), Vector3.up);
        float add = dv - Mathf.Max(0f, up);
        if (add <= 0f) return;
        rb.AddForceAtPosition(Vector3.up * add * rb.mass, at, ForceMode.Impulse);
    }

    static readonly RaycastHit[] groundHits = new RaycastHit[16];
    // 這一端的車底離地面多近（車底以下 0.35 m 內有不是自己車子的東西＝著地）
    bool Grounded(Rigidbody rb, Vector3 at)
    {
        var car = level.Car;
        Bounds b = car.LocalBounds;
        float bottom = rb.transform.TransformPoint(new Vector3(b.center.x, b.min.y, b.center.z)).y;
        float reach = Mathf.Max(0f, at.y - bottom) + 0.35f;
        int n = Physics.RaycastNonAlloc(at, Vector3.down, groundHits, reach, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var c = groundHits[i].collider;
            if (c == null || c.transform.IsChildOf(car.transform)) continue;
            return true;
        }
        return false;
    }
}

// ───────────────────────── 小孩從路口衝出來 ─────────────────────────
public class KidHazard : Hazard
{
    public override string Title => "學區：小孩可能衝出來";
    public override Color MarkerColor => new Color(1f, 0.9f, 0.1f, 0.45f);
    public override bool Locked => Entered || phase != 0;

    GameObject kid;
    Rigidbody kidRb;
    float sKid;
    int phase;        // 0 等待、1 衝出、2 嚇到停住、3 走掉、4 被撞飛（物理）、5 反擊演出中

    /// <summary>撞到小孩時觸發「小孩反擊」彩蛋的機率。</summary>
    public const float CounterChance = 1f / 3f;
    /// <summary>測試用：1 = 每次都反擊、0 = 每次都撞飛、-1 = 照機率。</summary>
    public static int ForceCounter = -1;
    float timer;
    Vector3 from, stopAt, to;
    Vector3 roadDir;              // 車道前進方向（車子從這個方向的後面開過來）
    Animator kidAnim;             // 小學生模型的動畫（跑、嚇到、走、出拳都是 Blender 做好的）
    PassengerAvatar kidAvatar;    // 被撞飛時用它變 ragdoll
    /// <summary>小學生模型放大倍數（模型原本 1.21 m → 約 1.27 m）。</summary>
    public const float KidScale = 1.05f;
    const float KidHeight = 1.21f * KidScale;
    const float RunSpeed = 3.2f, WalkSpeed = 1.5f;   // 走路動畫的步幅配 1.5 m/s，太快腳會滑

    protected override void Build()
    {
        sKid = (sStart + sEnd) * 0.5f;
        Vector3 lane = level.PointAt(sKid);
        Vector3 d = level.DirAt(sKid);
        roadDir = d;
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
            if (PlayerOnRoute && level.ProgressS > sKid - trigger && level.ProgressS < sKid)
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
        if (kidRb == null || phase >= 4) return;
        Vector3 p = kidRb.position;
        Vector3 target = phase == 1 ? stopAt : to;
        if (phase == 2)
        {
            Face(-roadDir);   // 嚇到：轉向開過來的車
            if (timer > 2.2f) { phase = 3; timer = 0f; if (kidAnim) kidAnim.CrossFadeInFixedTime("Walk", 0.3f); }
            return;
        }
        float speed = phase == 1 ? RunSpeed : WalkSpeed;
        Vector3 goal = new Vector3(target.x, p.y, target.z);
        Vector3 next = Vector3.MoveTowards(p, goal, speed * Time.fixedDeltaTime);
        kidRb.MovePosition(next);
        Face(goal - p);
        if ((next - goal).sqrMagnitude < 0.01f)
        {
            if (phase == 1) { phase = 2; timer = 0f; if (kidAnim) kidAnim.CrossFadeInFixedTime("Scared", 0.12f); }
            else if (phase == 3) { Destroy(kid); kid = null; kidRb = null; }
        }
    }

    void Face(Vector3 dir)
    {
        dir.y = 0f;
        if (kidRb == null || dir.sqrMagnitude < 1e-4f) return;
        kidRb.MoveRotation(Quaternion.RotateTowards(kidRb.rotation, Quaternion.LookRotation(dir.normalized, Vector3.up), 600f * Time.fixedDeltaTime));
    }

    void Spawn()
    {
        // 根物件在腳底：碰撞膠囊＋kinematic 剛體（給 KidHit 判斷被車撞），底下掛小學生模型
        kid = new GameObject("Kid");
        kid.transform.SetParent(transform, true);
        Vector3 run = stopAt - from; run.y = 0f;
        kid.transform.SetPositionAndRotation(from, Quaternion.LookRotation(run.sqrMagnitude > 0.01f ? run.normalized : roadDir, Vector3.up));
        var cc = kid.AddComponent<CapsuleCollider>();
        cc.center = new Vector3(0f, KidHeight * 0.5f, 0f); cc.height = KidHeight; cc.radius = 0.22f;
        kidRb = kid.AddComponent<Rigidbody>();
        kidRb.isKinematic = true;
        kidRb.interpolation = RigidbodyInterpolation.Interpolate;
        var hit = kid.AddComponent<KidHit>();
        hit.level = level;
        hit.hazard = this;

        var prefab = Resources.Load<GameObject>("Characters/Schoolkid");
        if (prefab != null)
        {
            // 先在關掉的物件底下生、縮放好再放出來：ragdoll 關節是啟用那一刻建的，大小才會對
            var holder = new GameObject("KidHolder");
            holder.SetActive(false);
            var av = Instantiate(prefab, holder.transform);
            av.name = "Schoolkid";
            av.transform.localPosition = Vector3.zero;
            av.transform.localRotation = Quaternion.identity;
            av.transform.localScale = Vector3.one * KidScale;
            av.transform.SetParent(kid.transform, false);
            Destroy(holder);
            kidAvatar = av.GetComponent<PassengerAvatar>();
            kidAnim = av.GetComponent<Animator>();
            if (kidAnim != null)
            {
                kidAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                kidAnim.Play("Run", 0, 0f);
            }
        }
        else
        {
            // 沒有模型時的備案：黃色膠囊
            var cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Destroy(cap.GetComponent<Collider>());
            cap.transform.SetParent(kid.transform, false);
            cap.transform.localPosition = Vector3.up * KidHeight * 0.5f;
            cap.transform.localScale = new Vector3(0.45f, KidHeight * 0.5f, 0.45f);
            cap.GetComponent<Renderer>().sharedMaterial = LevelFx.Lit(new Color(1f, 0.85f, 0.2f));
        }
    }

    /// <summary>
    /// 玩家的車撞到小孩：
    ///   2/3：小孩變成物理物件，被車子撞飛（照撞擊時的車速往前上方飛、亂轉）
    ///   1/3：小孩反擊彩蛋（KidCounter）——小孩站著不動，一拳把車子打爛
    /// </summary>
    public void OnPlayerHit(Collision c)
    {
        if (phase >= 4 || kidRb == null || level == null || level.Finished || level.HoldFinish) return;
        float kmh = level.Monitor != null ? Mathf.Abs(level.Monitor.Speed) * 3.6f : 0f;
        bool counter = ForceCounter >= 0 ? ForceCounter == 1 : Random.value < CounterChance;
        if (counter)
        {
            phase = 5;
            KidCounter.Play(level, kid.transform, "車速 " + kmh.ToString("0") + " km/h 撞上小孩……結果車子被小孩一拳打爛");
            return;
        }
        phase = 4;
        Launch();
        level.Finish(false, FailKind.HitPedestrian, "車速 " + kmh.ToString("0") + " km/h 時撞到衝出來的小孩");
    }

    // 撞飛：照車子的速度往前（＋往上）噴，車速越快飛越高
    void Launch()
    {
        var body = level.Car != null ? level.Car.MainBody : null;
        Vector3 v = body != null ? body.linearVelocity : Vector3.zero;
        float sp = v.magnitude;
        if (kidAvatar != null)
        {
            // 小學生模型：整個人變 ragdoll 飛出去（根物件的碰撞膠囊關掉）
            var cc = kid.GetComponent<Collider>(); if (cc) cc.enabled = false;
            kidRb.detectCollisions = false;
            kidAvatar.Ragdoll(v * 1.25f + Vector3.up * (2.5f + sp * 0.35f), Random.insideUnitSphere * (4f + sp * 0.6f));
            kidAvatar.transform.SetParent(transform, true);   // 掛回關卡物件底下，關卡清掉時一起清
            return;
        }
        kidRb.isKinematic = false;
        kidRb.useGravity = true;
        kidRb.mass = 25f;
        kidRb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        kidRb.linearVelocity = v * 1.25f + Vector3.up * (2.5f + sp * 0.35f);
        kidRb.angularVelocity = Random.insideUnitSphere * (4f + sp * 0.6f);
    }
}

public class KidHit : MonoBehaviour
{
    public LevelRunner level;
    public KidHazard hazard;
    void OnCollisionEnter(Collision c)
    {
        if (level == null || level.Finished) return;
        if (!level.IsPlayerCar(c.collider)) return;
        if (hazard != null) hazard.OnPlayerHit(c);
        else level.Finish(false, FailKind.HitPedestrian, "撞到衝出來的小孩");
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
// 路邊停一台載滿瓦斯桶的卡車（Blender 做的 Props/GasTruck，貨斗上 16 顆），屁股朝著瓦斯桶要滾過去的方向。
// 卡車盡量垂直路邊停（屁股貼路緣、車身伸出路外），放不下就往前後找，再不行就停在路肩、屁股朝玩家。
// 玩家開到前面 30 m：卡車屁股滾出 3 顆瓦斯桶（Props/GasCan）。撞到瓦斯桶（或用力撞上卡車）→ GasBlast 連環大爆炸。
public class BarrelHazard : Hazard
{
    public override string Title => "前方卡車掉落瓦斯桶";
    public override Color MarkerColor => new Color(1f, 0.3f, 0.2f, 0.45f);
    public override bool Locked => Entered || dropped;
    bool dropped, collidersOn;
    float sDrop;
    readonly List<GameObject> barrels = new List<GameObject>();
    readonly List<GameObject> truckCans = new List<GameObject>();
    Transform truck;
    Vector3 rollDir;            // 瓦斯桶滾出去的方向（＝卡車屁股朝的方向）
    const float TruckHalfLen = 3.55f;
    const float CanRadius = 0.234f, CanLength = 1.29f;
    public GasBlast Blast { get; private set; }

    protected override void Build()
    {
        sDrop = (sStart + sEnd) * 0.5f;
        PlaceTruck();
        Blast = gameObject.AddComponent<GasBlast>();
        Blast.Setup(level, truck, truckCans, barrels);
        foreach (var h in GetComponentsInChildren<GasHit>(true)) h.blast = Blast;
    }

    void PlaceTruck()
    {
        float[] tries = { 0f, 5f, -5f, 10f, -10f, 15f, -15f, 20f, -20f };
        bool found = false;
        Vector3 tPos = Vector3.zero; Quaternion tRot = Quaternion.identity;
        foreach (float ds in tries)
        {
            float s = sDrop + ds;
            if (s < 5f || s > level.TotalLength - 5f) continue;
            Vector3 p = level.PointAt(s), d = level.DirAt(s);
            Vector3 rtv = Vector3.Cross(Vector3.up, d);
            Vector3 c; float hw = level.net.HalfWidthNear(p, out c);
            foreach (float sign in new[] { 1f, -1f })
            {
                Vector3 side = rtv * sign;
                Vector3 pos = c + side * (hw + 0.4f + TruckHalfLen);
                pos.y = LevelFx.GroundY(pos, p.y);
                Quaternion rot = Quaternion.LookRotation(side, Vector3.up);   // 車頭朝路外、屁股朝馬路
                if (Blocked(pos, rot)) continue;
                tPos = pos; tRot = rot; rollDir = -side; sDrop = s; found = true;
                break;
            }
            if (found) break;
        }
        if (!found)
        {
            // 路邊都是房子：停在路肩、車頭朝前，瓦斯桶從屁股往玩家這邊滾
            Vector3 p = level.PointAt(sDrop), d = level.DirAt(sDrop);
            Vector3 rtv = Vector3.Cross(Vector3.up, d);
            Vector3 c; float hw = level.net.HalfWidthNear(p, out c);
            tPos = c + rtv * Mathf.Max(0f, hw - 1.3f) + d * 6f;
            tPos.y = LevelFx.GroundY(tPos, p.y);
            tRot = Quaternion.LookRotation(d, Vector3.up);
            rollDir = -d;
        }

        var prefab = Resources.Load<GameObject>("Props/GasTruck");
        if (prefab != null) truck = Instantiate(prefab, transform).transform;
        else
        {
            truck = new GameObject().transform;
            truck.SetParent(transform, false);
            LevelFx.Prim(PrimitiveType.Cube, truck, Vector3.zero, new Vector3(2.3f, 2.2f, 7f), new Color(0.3f, 0.5f, 0.8f)).transform.localPosition = new Vector3(0f, 1.5f, 0f);
        }
        truck.name = "GasTruck";
        truck.SetPositionAndRotation(tPos, tRot);
        var box = truck.gameObject.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 1.54f, 0f);
        box.size = new Vector3(2.28f, 2.16f, 6.99f);
        truck.gameObject.AddComponent<GasHit>().truckBody = true;
        foreach (var t in truck.GetComponentsInChildren<Transform>())
        {
            if (!t.name.StartsWith("GasCan_")) continue;
            var cc = t.gameObject.AddComponent<CapsuleCollider>();
            cc.direction = 1; cc.radius = CanRadius; cc.height = CanLength;
            t.gameObject.AddComponent<GasHit>();
            truckCans.Add(t.gameObject);
        }
        // 顯示出來之前沒有碰撞（看不到的東西不能撞到）
        foreach (var col in truck.GetComponentsInChildren<Collider>(true)) col.enabled = false;
    }

    static readonly Collider[] overlap = new Collider[16];
    bool Blocked(Vector3 pos, Quaternion rot)
    {
        Vector3 center = pos + rot * new Vector3(0f, 1.7f, 0f);   // 離地 0.7～2.7 m：地面、路緣不算
        int n = Physics.OverlapBoxNonAlloc(center, new Vector3(1.25f, 1f, TruckHalfLen), overlap, rot, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var c = overlap[i];
            if (c == null || c.attachedRigidbody != null) continue;   // 會動的（車子）不算
            if (c.transform.IsChildOf(level.transform)) continue;     // 關卡自己的東西不算
            return true;
        }
        return false;
    }

    public override float NpcLimitAt(float s)
    {
        return (s > sStart - 20f && s < sEnd) ? 25f : 0f;
    }

    protected override void Update()
    {
        base.Update();
        if (!collidersOn && Revealed && truck != null)
        {
            collidersOn = true;
            foreach (var col in truck.GetComponentsInChildren<Collider>(true)) col.enabled = true;
        }
        if (dropped || level == null || level.Finished) return;
        if (PlayerOnRoute && level.ProgressS > sDrop - 30f && level.ProgressS < sDrop)
        {
            dropped = true;
            Drop();
            if (level.Hud != null) level.Hud.Banner("瓦斯桶滾過來了！", new Color(1f, 0.3f, 0.2f));
        }
    }

    void Drop()
    {
        var prefab = Resources.Load<GameObject>("Props/GasCan");
        Vector3 R = rollDir;
        Vector3 axis = Vector3.Cross(Vector3.up, R);   // 瓦斯桶躺平，軸跟滾的方向垂直
        Vector3 from = truck != null ? truck.TransformPoint(new Vector3(0f, 1.7f, -3.3f)) : level.PointAt(sDrop) + Vector3.up;
        for (int k = 0; k < 3; k++)
        {
            Vector3 p = from + axis * ((k - 1) * 0.8f) + Vector3.up * (k * 0.15f) + R * 0.6f;
            GameObject b;
            if (prefab != null)
            {
                b = Instantiate(prefab, transform);
                var cc = b.AddComponent<CapsuleCollider>();
                cc.direction = 1; cc.radius = CanRadius; cc.height = CanLength;
            }
            else
            {
                b = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                b.transform.SetParent(transform, true);
                b.transform.localScale = new Vector3(0.47f, 0.645f, 0.47f);
                b.GetComponent<Renderer>().sharedMaterial = LevelFx.Lit(new Color(0.2f, 0.45f, 0.85f));
            }
            b.name = "GasBarrel";
            b.transform.position = p;
            b.transform.rotation = Quaternion.LookRotation(Vector3.up, axis);   // 長軸（Y）橫著放
            var rb = b.AddComponent<Rigidbody>();
            rb.mass = 8f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            float v = 3.2f + k * 0.5f;
            rb.linearVelocity = R * v;
            rb.angularVelocity = axis * (v / CanRadius);   // 滾動（不打滑）
            b.AddComponent<GasHit>().blast = Blast;
            barrels.Add(b);
        }
        Invoke(nameof(Cleanup), 20f);
    }

    void Cleanup()
    {
        if (Blast != null && Blast.Blown) return;
        foreach (var b in barrels) if (b != null) Destroy(b);
        barrels.Clear();
    }
}

// ───────────────────────── 前車急煞（上班車潮） ─────────────────────────
// 關卡一開始，前車就先停在路線上的車道裡等（挑離路口遠、接得上正確車道的位置，不會再生成後就往旁邊歪去撞）。
// 玩家從後面開到 StartGap 以內，前車開始往前開，並配合玩家速度保持在前面；
// 開到急煞點、玩家又跟在 BrakeGap 以內，就突然急煞。只對玩家發動一次，之後變成普通 NPC 自己逛，
// 離玩家很遠又不在畫面裡時才清掉。
public class SuddenStopHazard : Hazard
{
    public override string Title => "上班車潮：前車急煞";
    public override Color MarkerColor => new Color(1f, 0.5f, 0.6f, 0.45f);

    bool spent;   // 已經對玩家演過（或被超車、不用演了）
    public override bool Locked => Entered || spent || phase == Phase.Braking;

    // ───── 前車被波動拳轟掉：這一關的急煞直接解除，算玩家處理掉了 ─────
    /// <summary>前車在急煞之前（或急煞中）被波動拳轟飛報廢了。</summary>
    public bool Blasted { get; private set; }
    static readonly List<SuddenStopHazard> all = new List<SuddenStopHazard>();
    void OnEnable() { all.Add(this); }
    void OnDisable() { all.Remove(this); }

    /// <summary>Hadouken 打到 NPC 車時呼叫：是哪一關的急煞前車，那一關就解除。</summary>
    public static void NotifyBlasted(SimpleVehicle v)
    {
        if (v == null) return;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            var h = all[i];
            if (h != null && h.lead == v && !h.spent && !h.retired) h.OnBlasted();
        }
    }

    void OnBlasted()
    {
        Blasted = true;
        Entered = true;          // 診斷書不會寫成「還沒開到」；之後開進來也不再跳「前方事件」
        spent = true;
        phase = Phase.Normal;    // 報廢的前車照普通 NPC 的規則清掉（救護拖吊會來收）
        timer = 0f;
        if (leadDriver != null) leadDriver.enabled = false;
        // 這一關失效：路面的粉紅色圈圈、路邊三角錐收掉
        foreach (Transform c in transform)
            if (c.name == "Marker" || c.name == "Cone") Destroy(c.gameObject);
        if (level != null && level.Hud != null) level.Hud.Banner("前車被轟飛了！急煞解除", new Color(1f, 0.8f, 0.25f));
    }

    // 被搬到新路線時：前車不要憑空消失，放它變成普通 NPC 開走；路面標記收掉
    public override void Retire()
    {
        if (lead == null) { base.Retire(); return; }
        retired = true;
        lead.transform.SetParent(level.transform, true);   // 前車脫離這個物件，之後這個物件收掉也不會連帶刪車
        foreach (Transform c in transform) Destroy(c.gameObject);
        BecomeNormal();
    }

    public override void OnRouteChanged(float cutS)
    {
        base.OnRouteChanged(cutS);
        RebuildCum();
        leadIdx = Mathf.Clamp(leadIdx, 0, Mathf.Max(0, cum.Count - 2));
    }

    // 想調手感就改這幾個
    const float RunUp = 45f;          // 前車停在急煞點前多遠的地方等
    const float StartGap = 40f;       // 玩家在前車後方多近，前車開始往前開
    const float BrakeGap = 30f;       // 到急煞點時玩家要跟在這距離內才急煞（太遠就放慢等玩家跟上）
    const float CruiseKmh = 32f;      // 帶頭開的速度
    const float BrakeHold = 3.5f;     // 急煞停住多久才變普通 NPC
    const float GiveUpTime = 35f;     // 開出去這麼久都等不到時機，就直接急煞
    const float RecycleDistance = 210f;

    enum Phase { Waiting, Leading, Braking, Normal }

    SimpleVehicle lead;
    RoadDriver leadDriver;
    Phase phase = Phase.Waiting;
    float timer;
    float sBrake, sLead;
    int leadIdx;
    readonly List<float> cum = new List<float>();

    protected override void Build()
    {
        sBrake = (sStart + sEnd) * 0.5f;
        RebuildCum();
        PlaceLead();
    }

    void RebuildCum()
    {
        var pl = level.planned;
        cum.Clear();
        cum.Add(0f);
        for (int i = 1; i < pl.Count; i++)
        {
            Vector3 d = pl[i] - pl[i - 1]; d.y = 0f;
            cum.Add(cum[i - 1] + d.magnitude);
        }
    }

    public override float NpcLimitAt(float s)
    {
        return (s > sStart - 30f && s < sEnd) ? 30f : 0f;
    }

    // ───── 關卡開始就把前車停好 ─────
    void PlaceLead()
    {
        var spec = VehicleSpec.Get(VehicleKind.Sedan);
        float want = Mathf.Max(20f, sBrake - RunUp);
        // 從理想位置往前後找：離路口遠、接到的車道跟關卡路線一致、旁邊沒有別台車
        for (int k = 0; k <= 30; k++)
        {
            float off = ((k + 1) / 2) * 2.5f * (k % 2 == 1 ? 1f : -1f);
            float s = want + off;
            if (s < 15f || s > sBrake - 12f) continue;
            Vector3 p = level.PointAt(s), d = level.DirAt(s);
            if (NearJunction(p, 8f)) continue;
            int idx;
            var route = RoadRoute.FromPosition(level.net, p, d, 0.5f, spec.size.x * 0.5f, out idx);
            if (route == null) continue;
            Vector3 q = route.Point(idx), qd = route.Point(idx + 1) - q;
            qd.y = 0f;
            if (qd.sqrMagnitude < 1e-4f) continue;
            Vector3 rel = q - p; rel.y = 0f;
            float lat = Mathf.Abs(Vector3.Dot(rel, Vector3.Cross(Vector3.up, d)));
            if (lat > 1.2f || rel.magnitude > 6f || Vector3.Angle(qd, d) > 20f) continue;   // 接錯車道
            if (HasBodyNear(q, 5f)) continue;
            route.goalNode = level.goalNode;
            if (!FollowsPlan(route, idx, sBrake - s + 15f)) continue;   // 路口選了別條路：換個位置
            Spawn(spec, route, idx, s);
            return;
        }
        Debug.LogWarning("[SuddenStopHazard] 路線上找不到適合停前車的位置，這次不發動前車急煞。");
        phase = Phase.Normal;
    }

    void Spawn(VehicleSpec spec, RoadRoute route, int idx, float s)
    {
        Vector3 pos = route.Point(idx);
        Vector3 dir = route.Point(idx + 1) - pos; dir.y = 0f;
        float y = pos.y;
        RaycastHit hit;
        if (Physics.Raycast(pos + Vector3.up * 2f, Vector3.down, out hit, 5f, ~0, QueryTriggerInteraction.Ignore)
            && hit.collider.attachedRigidbody == null) y = hit.point.y;
        pos.y = y + spec.size.y * 0.5f + 0.05f;

        lead = SimpleVehicle.Create(VehicleKind.Sedan, pos, Quaternion.LookRotation(dir.normalized, Vector3.up));
        lead.name = "NPC_SuddenStopLead";
        lead.transform.SetParent(transform, true);
        foreach (var r in lead.GetComponentsInChildren<Renderer>())
            if (r.sharedMaterial != null && r.sharedMaterial.HasProperty("_BaseColor") && r.sharedMaterial.GetColor("_BaseColor").b > 0.5f)
                r.sharedMaterial.SetColor("_BaseColor", new Color(0.9f, 0.9f, 0.9f));

        leadDriver = lead.gameObject.AddComponent<RoadDriver>();
        leadDriver.Init(lead, route, idx + 1, RoadDriver.ProfileFor(spec));
        leadDriver.speedLimitKmh = CruiseKmh;
        leadDriver.enabled = false;                // 先停著等玩家
        lead.SetInput(0f, 0f, 1f, false);

        sLead = s;
        leadIdx = IndexAt(s);
        phase = Phase.Waiting;
    }

    // ───── 每格 ─────
    protected override void Update()
    {
        if (retired)
        {
            // 搬走後只剩前車在當普通 NPC：照普通 NPC 的規則清掉，清完這個物件也收掉
            if (lead != null && level != null) CleanupWhenDone();
            if (lead == null) Destroy(gameObject);
            return;
        }
        base.Update();
        if (lead == null || level == null) return;
        timer += Time.deltaTime;
        if (phase == Phase.Normal) { CleanupWhenDone(); return; }
        if (level.Finished || lead.Wrecked) { BecomeNormal(); return; }   // 關卡結束、前車被撞壞：不演了

        sLead = ProjectS(lead.transform.position);
        float gap = sLead - level.ProgressS;        // 玩家在前車後方多遠（負的 = 玩家已經超過去）
        bool playerOnRoute = level.OffRoute < 15f;

        switch (phase)
        {
            case Phase.Waiting:
                lead.SetInput(0f, 0f, 1f, false);
                if (playerOnRoute && gap < StartGap)
                {
                    if (gap < 4f) { BecomeNormal(); break; }   // 玩家已經從旁邊超過去了
                    phase = Phase.Leading;
                    timer = 0f;
                    leadDriver.enabled = true;
                }
                break;

            case Phase.Leading:
            {
                if (gap < 0f) { BecomeNormal(); break; }       // 被玩家超車
                // 玩家落後太多就放慢等，跟得上就照常開
                float lim = CruiseKmh;
                if (gap > BrakeGap) lim = Mathf.Lerp(CruiseKmh, 8f, Mathf.InverseLerp(BrakeGap, BrakeGap + 25f, gap));
                leadDriver.externalLimitKmh = lim;
                bool atPoint = sLead >= sBrake - 2f;
                bool ready = gap <= BrakeGap && lead.CurrentSpeedKmh > 12f;
                if ((atPoint && ready) || timer > GiveUpTime) StartBrake();
                break;
            }

            case Phase.Braking:
                lead.SetInput(0f, 0f, 1f, false);
                if (timer > BrakeHold) BecomeNormal();
                break;
        }
    }

    void StartBrake()
    {
        phase = Phase.Braking;
        timer = 0f;
        leadDriver.enabled = false;
        lead.SetInput(0f, 0f, 1f, false);
        if (level.Hud != null) level.Hud.Banner("前車急煞！", new Color(1f, 0.3f, 0.2f));
    }

    // 演完（或不用演了）就變成普通 NPC：照一般速限開，到路口隨機選路
    void BecomeNormal()
    {
        spent = true;
        phase = Phase.Normal;
        timer = 0f;
        if (leadDriver == null) return;
        leadDriver.externalLimitKmh = 0f;
        leadDriver.speedLimitKmh = 45f;
        leadDriver.speedFactor = Random.Range(0.8f, 1f);
        if (leadDriver.Route != null) leadDriver.Route.goalNode = -1;
        leadDriver.enabled = true;
    }

    // 普通 NPC 的清除規則跟 CityTraffic 一樣：報廢太久、掉出地圖、卡太久、離玩家很遠又看不到
    void CleanupWhenDone()
    {
        if (lead.Wrecked && RescueService.Active) { lead = null; return; }   // 報廢了：交給救護拖吊勤務
        bool dead = lead.WreckAge > 10f || lead.transform.position.y < -30f
                 || (leadDriver != null && leadDriver.StuckTime > 30f);
        if (!dead)
        {
            Transform body = level.Car != null ? level.Car.VehicleTransform : null;
            Vector3 focus = body != null ? body.position : (Camera.main != null ? Camera.main.transform.position : lead.transform.position);
            Vector3 d = lead.transform.position - focus; d.y = 0f;
            if (d.magnitude > RecycleDistance && !Visible()) dead = true;
        }
        if (dead) { Destroy(lead.gameObject); lead = null; }
    }

    bool Visible()
    {
        foreach (var r in lead.GetComponentsInChildren<Renderer>())
            if (r.isVisible) return true;
        return false;
    }

    // ───── 工具 ─────
    // 把前車的路線往前展開一段（路線在這時就決定好了，之後開車用的是同一份），確認一路都貼著玩家的路線
    bool FollowsPlan(RoadRoute route, int idx, float length)
    {
        var pl = level.planned;
        float travelled = 0f;
        Vector3 prev = route.Point(idx);
        for (int j = idx; j < idx + 120 && travelled < length; j++)
        {
            Vector3 x = route.Point(j);
            Vector3 dd = x - prev; dd.y = 0f;
            travelled += dd.magnitude;
            prev = x;
            float best = float.MaxValue;
            for (int i = 0; i < pl.Count - 1; i++)
            {
                Vector3 a = pl[i], b = pl[i + 1];
                Vector3 ab = b - a; ab.y = 0f;
                Vector3 ap = x - a; ap.y = 0f;
                float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude);
                best = Mathf.Min(best, (ap - ab * t).magnitude);
            }
            if (best > 2.5f) return false;
        }
        return true;
    }

    bool NearJunction(Vector3 p, float margin)
    {
        var net = level.net;
        for (int n = 0; n < net.NodeCount; n++)
        {
            if (net.Degree(n) < 2) continue;
            Vector3 d = net.Node(n).p - p; d.y = 0f;
            if (d.magnitude < net.Node(n).r + margin) return true;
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

    int IndexAt(float s)
    {
        int lo = 0, hi = Mathf.Max(0, cum.Count - 2);
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (cum[mid] <= s) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    // 前車位置投影到關卡路線上的距離（只往附近找，跟 LevelRunner 算玩家進度的方法一樣）
    float ProjectS(Vector3 p)
    {
        var pl = level.planned;
        if (pl.Count < 2) return sLead;
        float best = float.MaxValue, bs = sLead;
        int bi = leadIdx;
        int from = Mathf.Max(0, leadIdx - 5), to = Mathf.Min(pl.Count - 2, leadIdx + 40);
        for (int i = from; i <= to; i++)
        {
            Vector3 a = pl[i], b = pl[i + 1];
            Vector3 ab = b - a; ab.y = 0f;
            Vector3 ap = p - a; ap.y = 0f;
            float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude);
            float d = (ap - ab * t).magnitude;
            if (d < best) { best = d; bi = i; bs = Mathf.Lerp(cum[i], cum[i + 1], t); }
        }
        leadIdx = bi;
        return bs;
    }
}
