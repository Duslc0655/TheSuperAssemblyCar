using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 街機搖桿的必殺技：搓招 ↓↘→ ＋ 攻擊鍵 → 從車頭發射波動拳。
///   一般：鍵盤 S → （S＋D）→ D ＋ 滑鼠左鍵；手把 ↓ ↘ → ＋ □（輕：慢）／ ×（中）／ ○（重：快）。滑鼠固定是中
///   OD  ：同樣的搓招 ＋ 兩個攻擊鍵一起按（鍵盤：滑鼠左右鍵一起；手把：□×、□○、×○ 任兩個）→ 藍＋黃、打兩下
/// 方向用「數字鍵盤表示法」記：2 = 下、3 = 右下、6 = 右（格鬥遊戲的慣例，右 = 前）。
/// 搓完方向後 ButtonGrace 秒內按攻擊鍵才算；整個方向從 ↓ 到 → 要在 Window 秒內。
/// 兩個鍵「一起按」：前後差 SimulWindow 秒內都算。先按下第一個鍵時會等一下下（最多 SimulWindow 秒）看有沒有第二個，
/// 沒有就出一般的；所以一般波動拳會晚 0.07 秒出來（感覺不出來）。
/// </summary>
public class HadoukenMotion
{
    public enum Shot { None, Light, Medium, Heavy, OD }

    public const float Window = 0.5f;        // ↓ 到 → 最多幾秒
    public const float ButtonGrace = 0.3f;   // 搓完方向後幾秒內要按攻擊鍵
    public const float Cooldown = 0.6f;      // 兩發之間至少隔幾秒（OD 出完也一樣）
    public const float SimulWindow = 0.07f;  // 兩個攻擊鍵前後差幾秒內算「一起按」

    struct Step { public int dir; public float t; }
    readonly List<Step> hist = new List<Step>();
    int lastDir = 5;
    float lastFire = -99f;

    // 已經按了第一個攻擊鍵、搓招也成立，正在等看看有沒有第二個鍵
    int pendingBtn = -1;
    float pendingAt;

    /// <summary>每格呼叫一次；回傳這一格要發哪一種。</summary>
    public Shot Update()
    {
        float now = Time.time;
        int d = Dir();
        if (d != lastDir) { hist.Add(new Step { dir = d, t = now }); lastDir = d; }
        while (hist.Count > 0 && now - hist[0].t > Window + ButtonGrace + 0.3f) hist.RemoveAt(0);

        int a = -1, b = -1;
        PressedButtons(ref a, ref b);

        // 等第二個鍵中
        if (pendingBtn >= 0)
        {
            int other = a >= 0 && a != pendingBtn ? a : b >= 0 && b != pendingBtn ? b : -1;
            if (other >= 0 && Pair(pendingBtn, other)) return Fire(now, Shot.OD);
            if (now - pendingAt >= SimulWindow) return Fire(now, Strength(pendingBtn));
            return Shot.None;
        }

        if (a < 0 || now - lastFire < Cooldown) return Shot.None;
        if (!MotionDone(now)) return Shot.None;
        if (b >= 0 && Pair(a, b)) return Fire(now, Shot.OD);   // 同一格就兩個一起按
        pendingBtn = a; pendingAt = now;
        return Shot.None;
    }

    Shot Fire(float now, Shot s)
    {
        lastFire = now;
        pendingBtn = -1;
        hist.Clear();
        return s;
    }

    // 單按一個鍵的輕重：□ 輕、○ 重，其他（×、滑鼠）中
    static Shot Strength(int btn) { return btn == 2 ? Shot.Light : btn == 4 ? Shot.Heavy : Shot.Medium; }

    // 哪兩個鍵算 OD：滑鼠左＋右；手把 □×○ 任兩個（混著按也算）
    static bool Pair(int x, int y)
    {
        if (x == y) return false;
        bool mouseX = x <= 1, mouseY = y <= 1;
        if (mouseX && mouseY) return true;     // 左鍵＋右鍵
        if (!mouseX && !mouseY) return true;   // 手把任兩個
        return false;
    }

    // 這一格剛按下的攻擊鍵（最多記兩個）：0 滑鼠左、1 滑鼠右、2 □、3 ×、4 ○
    static void PressedButtons(ref int a, ref int b)
    {
        void Add(int id, ref int x, ref int y) { if (x < 0) x = id; else if (y < 0 && id != x) y = id; }
        var m = Mouse.current;
        if (m != null)
        {
            if (m.leftButton.wasPressedThisFrame) Add(0, ref a, ref b);
            if (m.rightButton.wasPressedThisFrame) Add(1, ref a, ref b);
        }
        var p = Gamepad.current;
        if (p != null)
        {
            if (p.buttonWest.wasPressedThisFrame) Add(2, ref a, ref b);
            if (p.buttonSouth.wasPressedThisFrame) Add(3, ref a, ref b);
            if (p.buttonEast.wasPressedThisFrame) Add(4, ref a, ref b);
        }
    }

    // 從最新的一步往回找：最後一步是 ↘ 或 →（剛搓完不久），往前（中間可以夾 ↘、→、放開）找得到 ↓
    bool MotionDone(float now)
    {
        int k = hist.Count - 1;
        while (k >= 0 && hist[k].dir != 3 && hist[k].dir != 6) k--;
        if (k < 0) return false;
        float endT = hist[k].t;
        if (now - endT > ButtonGrace && lastDir != 3 && lastDir != 6) return false;   // 還按著 → 也算
        bool sawForward = false;
        for (int i = k; i >= 0; i--)
        {
            int dir = hist[i].dir;
            if (endT - hist[i].t > Window) return false;
            if (dir == 3 || dir == 6) { sawForward = true; continue; }
            if (dir == 5) continue;               // 鍵盤放開 S 再按 D 中間會有一下「沒按」
            if (dir == 2) return sawForward;
            return false;                          // 搓到別的方向（← ↑）就不算
        }
        return false;
    }

    static int Dir()
    {
        float x = 0f, y = 0f;
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) x -= 1f;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) y -= 1f;
        }
        var p = Gamepad.current;
        if (p != null)
        {
            Vector2 s = p.leftStick.ReadValue() + p.dpad.ReadValue();
            x += s.x; y += s.y;
        }
        bool right = x > 0.5f, left = x < -0.5f, down = y < -0.5f, up = y > 0.5f;
        if (down && right) return 3;
        if (down && !left) return 2;
        if (right && !up) return 6;
        if (left || up) return 0;    // 其他方向
        return 5;                    // 沒按
    }
}

/// <summary>
/// 波動拳本體：粒子疊出來的能量火球（核心＋本體＋翻滾的能量殼＋火焰尾＋旋渦＋火花＋光），從車頭往前飛。
///   一般：藍色，打一下。
///   OD  ：藍色外殼＋黃色核心與光暈、拖尾藍轉黃、火花藍黃混著，大一點、快一點；打到東西會連打兩下（第二下隔 SecondHitDelay 秒，再轟一次）。
/// 打到 NPC 車：算玩家撞的（MarkPlayerHit）、報廢、往前上方轟飛並亂轉；打到油桶也會推飛。
/// 打到牆、建築：炸開消失。路上的小孩等關卡事件不會被打到（直接穿過去）。地面、路緣不算（球貼著路飛）。
/// </summary>
public class Hadouken : MonoBehaviour
{
    public const float Speed = 24f;        // m/s，再加上車子往前的速度（OD ×1.15）
    public const float LightSpeedMul = 0.65f;   // 輕（□）：慢波動，15.6 m/s
    public const float HeavySpeedMul = 1.5f;    // 重（○）：快波動，36 m/s
    public const float Radius = 0.45f;     // OD ×1.25
    public const float Life = 2.5f;        // 飛幾秒沒打到東西就消散
    public const float LaunchSpeed = 15f;  // NPC 被打到往前飛的速度（m/s）
    public const float LaunchUp = 9f;      // 往上的速度（m/s）
    public const float SecondHitDelay = 0.18f;   // OD 第二下隔幾秒
    public const float SecondHitMul = 0.6f;      // OD 第二下的力道（第一下的幾成）
    public const float FlyHeight = 1.4f;         // 球心離地面幾公尺（OD 球比較大，再加高一點），飛的時候跟著路面高低走

    static readonly Color Core = new Color(0.85f, 0.97f, 1f, 1f);
    static readonly Color Blue = new Color(0.25f, 0.6f, 1f, 1f);
    static readonly Color Gold = new Color(1f, 0.82f, 0.25f, 1f);
    static readonly Color GoldCore = new Color(1f, 0.97f, 0.75f, 1f);

    Vector3 vel, dir;
    float age, radius;
    bool od;
    readonly HashSet<Collider> ignore = new HashSet<Collider>();
    readonly List<ParticleSystem> worldFx = new List<ParticleSystem>();   // 世界座標的特效（球消失後要留下來燒完）
    TrailRenderer trail;
    Light lamp;
    bool dying;

    public static void Fire(VehicleDriver d, HadoukenMotion.Shot shot = HadoukenMotion.Shot.Medium)
    {
        if (shot == HadoukenMotion.Shot.None) return;
        bool od = shot == HadoukenMotion.Shot.OD;
        float speedMul = od ? 1.15f : shot == HadoukenMotion.Shot.Light ? LightSpeedMul : shot == HadoukenMotion.Shot.Heavy ? HeavySpeedMul : 1f;
        var t = d != null ? d.VehicleTransform : null;
        if (t == null) return;
        Sfx.Play("hadouken", od ? 1f : 0.85f, od ? 0.85f : 1f, 0.05f, 0.1f);
        Vector3 dir = Vector3.ProjectOnPlane(t.forward * d.forwardSign, Vector3.up);
        if (dir.sqrMagnitude < 0.01f) return;
        dir.Normalize();

        // 車頭前面一點點、車身中間的高度
        var rends = d.GetComponentsInChildren<Renderer>();
        Bounds b = new Bounds(t.position, Vector3.one);
        bool first = true;
        foreach (var r in rends)
        {
            if (r is TrailRenderer || r is ParticleSystemRenderer) continue;
            if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
        }
        float reach = Mathf.Abs(dir.x) * b.extents.x + Mathf.Abs(dir.z) * b.extents.z;
        float r0 = Radius * (od ? 1.25f : 1f);
        Vector3 pos = new Vector3(b.center.x, b.center.y, b.center.z) + dir * (reach + 0.9f + r0);
        // 高度：照車頭前面那塊地面往上抬，不會一出來就擦到地板
        float gy;
        pos.y = (GroundY(pos + Vector3.up * 3f, out gy) ? gy : b.min.y) + FlyHeight + (od ? 0.25f : 0f);

        var go = new GameObject(od ? "HadoukenOD" : "Hadouken");
        go.transform.position = pos;
        var h = go.AddComponent<Hadouken>();
        h.od = od;
        h.dir = dir;
        h.radius = Radius * (od ? 1.25f : 1f);
        var rb = t.GetComponent<Rigidbody>();
        float carF = rb != null ? Mathf.Max(0f, Vector3.Dot(rb.linearVelocity, dir)) : 0f;
        h.vel = dir * (Speed * speedMul + carF);
        foreach (var c in d.GetComponentsInChildren<Collider>()) h.ignore.Add(c);
        h.owner = d;
        h.Build();
        if (od) CarODFlash.Play(d);   // OD：整台車亮黃閃兩下（致敬 SF6 的 OD 閃光）
    }

    VehicleDriver owner;

    // 往下找地面（不算車子、NPC、會動的東西）
    static readonly RaycastHit[] downHits = new RaycastHit[8];
    static bool GroundY(Vector3 from, out float y)
    {
        y = 0f;
        int n = Physics.RaycastNonAlloc(from, Vector3.down, downHits, 12f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue; bool found = false;
        for (int i = 0; i < n; i++)
        {
            var c = downHits[i].collider;
            if (c == null || (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic)) continue;   // 會動的東西（車子、碎片）不算地面
            if (c.GetComponentInParent<VehicleDriver>() != null || c.GetComponentInParent<SimpleVehicle>() != null) continue;
            if (downHits[i].distance < best) { best = downHits[i].distance; y = downHits[i].point.y; found = true; }
        }
        return found;
    }

    /// <summary>自己的車（包括撞掉的碎片）：永遠打不到。</summary>
    bool IsMine(Collider c)
    {
        if (ignore.Contains(c)) return true;
        var vd = c.GetComponentInParent<VehicleDriver>();
        if (vd != null && vd == owner) { ignore.Add(c); return true; }
        if (owner != null && c.transform.IsChildOf(owner.transform)) { ignore.Add(c); return true; }
        return false;
    }

    // ───────── 外觀 ─────────
    // 全部用粒子疊出來（不再用實心球）：
    //   核心   ：加亮的白色柔光，快速閃爍
    //   本體   ：亮藍白的一團，讓白天亮背景下也看得出實體
    //   能量殼 ：一團一團的藍色火焰塊在球表面翻滾，輪廓不規則，像燒起來的能量
    //   火焰尾 ：從球後面拖出去的火舌（世界座標，球往前飛就自然留在後面），越往後越細越淡，還會被雜訊吹得飄動
    //   旋渦   ：繞著飛行方向打轉的小光點
    //   火花   ：往後噴的拉長亮點
    //   ＋點光源、細的光痕
    // OD：核心、旋渦換金色，火焰尾藍轉金，火花藍金混著。
    // 打到東西或消散時，世界座標的火焰尾和火花會留在原地自然燒完，不會一下子全部不見。

    void Build()
    {
        transform.rotation = Quaternion.LookRotation(dir);
        float R = radius;
        Color coreC = od ? GoldCore : Core;
        Color accent = od ? Gold : new Color(0.6f, 0.88f, 1f, 1f);

        // 核心
        var core = HadoukenFx.System(transform, "FxCore", HadoukenFx.GlowAdd, false, -10f);
        {
            var m = core.main; m.startLifetime = 0.12f; m.startSpeed = 0f;
            m.startSize = HadoukenFx.FireballMat != null ? new ParticleSystem.MinMaxCurve(R * 1.5f, R * 1.9f) : new ParticleSystem.MinMaxCurve(R * 2.4f, R * 3.1f);
            m.startColor = coreC;
            var e = core.emission; e.rateOverTime = 45f;
            var s = core.shape; s.enabled = false;
        }
        HadoukenFx.FadeOut(core);

        // 主體：Blender 渲染的藍色火球（4×4 共 16 格循環動畫）。
        // 兩顆錯開時間、各自隨機旋轉交疊播放，火焰不會一直是同一個樣子。找不到貼圖就退回下面程式畫的本體＋能量殼。
        var fbMat = HadoukenFx.FireballMat;
        if (fbMat != null)
        {
            var ball = HadoukenFx.System(transform, "FxFireball", fbMat, false, 0f);
            var m = ball.main; m.startLifetime = 16f / 30f; m.startSpeed = 0f;   // 30 fps 播完 16 格
            m.startSize = new ParticleSystem.MinMaxCurve(R * 3.8f, R * 4.3f);   // 火焰約佔貼圖的 6 成
            m.startColor = Color.white;
            var e = ball.emission; e.rateOverTime = 4.5f;
            e.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)2) });
            var s = ball.shape; s.enabled = false;
            HadoukenFx.Flipbook(ball);
            HadoukenFx.Spin(ball, 1.5f);
            HadoukenFx.FadeInOut(ball);
        }
        else
        {
        var body = HadoukenFx.System(transform, "FxBody", HadoukenFx.WispAlpha, false, 0f);
        {
            var m = body.main; m.startLifetime = 0.18f; m.startSpeed = 0f;
            m.startSize = new ParticleSystem.MinMaxCurve(R * 2.2f, R * 2.8f);
            m.startColor = od ? new Color(1f, 0.95f, 0.7f, 0.9f) : new Color(0.75f, 0.92f, 1f, 0.9f);
            var e = body.emission; e.rateOverTime = 45f;
            var s = body.shape; s.shapeType = ParticleSystemShapeType.Sphere; s.radius = R * 0.25f;
        }
        HadoukenFx.Spin(body, 6f);
        HadoukenFx.SizeOverLife(body, 1f, 0.85f);
        HadoukenFx.FadeOut(body);

        // 能量殼
        var shellPs = HadoukenFx.System(transform, "FxShell", HadoukenFx.WispAlpha, false, 5f);
        {
            var m = shellPs.main; m.startLifetime = 0.22f; m.startSpeed = 0f;
            m.startSize = new ParticleSystem.MinMaxCurve(R * 1.4f, R * 2.1f);
            m.startColor = new ParticleSystem.MinMaxGradient(new Color(0.35f, 0.7f, 1f, 0.9f), new Color(0.1f, 0.38f, 1f, 0.8f));
            var e = shellPs.emission; e.rateOverTime = od ? 95f : 75f;
            var s = shellPs.shape; s.shapeType = ParticleSystemShapeType.Sphere; s.radius = R * 0.85f;
        }
        HadoukenFx.Spin(shellPs, 6f);
        HadoukenFx.SizeOverLife(shellPs, 0.6f, 1.1f);
        HadoukenFx.FadeOut(shellPs);
        }

        // 火焰尾
        bool sheetTail = !od && fbMat != null;   // 一般版的火焰尾也用火球貼圖；OD 的尾巴要藍轉金，維持程式畫的
        var flame = HadoukenFx.System(transform, "FxFlame", sheetTail ? fbMat : HadoukenFx.WispAlpha, true, 10f);
        {
            var m = flame.main; m.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.28f); m.startSpeed = 0f;
            m.startSize = sheetTail ? new ParticleSystem.MinMaxCurve(R * 2.0f, R * 2.8f) : new ParticleSystem.MinMaxCurve(R * 1.3f, R * 1.9f);
            m.startColor = Color.white;
            var e = flame.emission; e.rateOverTime = od ? 150f : 130f;
            var s = flame.shape; s.shapeType = ParticleSystemShapeType.Sphere; s.radius = R * 0.6f;
            var iv = flame.inheritVelocity; iv.enabled = true; iv.mode = ParticleSystemInheritVelocityMode.Initial; iv.curve = 0.55f;
            var nz = flame.noise; nz.enabled = true; nz.strength = 1.2f; nz.frequency = 1.5f; nz.scrollSpeed = 1f; nz.quality = ParticleSystemNoiseQuality.Low;
            var col = flame.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(od ? new[] { new GradientColorKey(GoldCore, 0f), new GradientColorKey(Blue, 0.35f), new GradientColorKey(Gold, 1f) }
                         : new[] { new GradientColorKey(new Color(0.8f, 0.95f, 1f), 0f), new GradientColorKey(Blue, 0.35f), new GradientColorKey(new Color(0.1f, 0.25f, 0.9f), 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.08f), new GradientAlphaKey(0.7f, 0.35f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
        }
        HadoukenFx.Spin(flame, 4f);
        if (sheetTail) HadoukenFx.Flipbook(flame);
        HadoukenFx.SizeOverLife(flame, 1f, 0.15f);
        worldFx.Add(flame);

        // 旋渦：繞著飛行方向（球的 z 軸）打轉
        var swirl = HadoukenFx.System(transform, "FxSwirl", HadoukenFx.GlowAdd, false, -5f);
        {
            var m = swirl.main; m.startLifetime = 0.35f; m.startSpeed = 0f;
            m.startSize = new ParticleSystem.MinMaxCurve(0.1f, od ? 0.28f : 0.22f);
            m.startColor = accent;
            var e = swirl.emission; e.rateOverTime = od ? 70f : 50f;
            var s = swirl.shape; s.shapeType = ParticleSystemShapeType.Sphere; s.radius = R * 1.05f; s.radiusThickness = 0f;
            var v = swirl.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.Local;
            v.x = new ParticleSystem.MinMaxCurve(0f); v.y = new ParticleSystem.MinMaxCurve(0f); v.z = new ParticleSystem.MinMaxCurve(0f);
            v.orbitalX = new ParticleSystem.MinMaxCurve(0f); v.orbitalY = new ParticleSystem.MinMaxCurve(0f); v.orbitalZ = new ParticleSystem.MinMaxCurve(14f);
        }
        HadoukenFx.FadeOut(swirl);

        // 火花：往後噴
        var sparks = HadoukenFx.System(transform, "FxSparks", HadoukenFx.GlowAdd, true, -3f);
        {
            var m = sparks.main; m.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.4f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(2f, 7f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.11f);
            m.startColor = od ? new ParticleSystem.MinMaxGradient(Blue, Gold) : new ParticleSystem.MinMaxGradient(Core, accent);
            var e = sparks.emission; e.rateOverTime = od ? 85f : 60f;
            var s = sparks.shape; s.shapeType = ParticleSystemShapeType.Cone; s.angle = 35f; s.radius = R * 0.5f; s.rotation = new Vector3(0f, 180f, 0f);
            var iv = sparks.inheritVelocity; iv.enabled = true; iv.mode = ParticleSystemInheritVelocityMode.Initial; iv.curve = 0.5f;
            var r = sparks.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch; r.lengthScale = 2.5f; r.velocityScale = 0.04f;
        }
        HadoukenFx.FadeOut(sparks);
        worldFx.Add(sparks);

        lamp = gameObject.AddComponent<Light>();
        lamp.type = LightType.Point;
        lamp.color = od ? Color.Lerp(Blue, Gold, 0.5f) : Blue;
        lamp.range = od ? 11f : 9f;
        lamp.intensity = od ? 5f : 4f;

        // 細的光痕
        var tg = new GameObject("FxTrail");
        tg.transform.SetParent(transform, false);
        trail = tg.AddComponent<TrailRenderer>();
        trail.time = 0.15f;
        trail.minVertexDistance = 0.1f;
        trail.widthCurve = new AnimationCurve(new Keyframe(0f, R * 1.3f), new Keyframe(1f, 0f));
        var tgc = new Gradient();
        tgc.SetKeys(new[] { new GradientColorKey(coreC, 0f), new GradientColorKey(od ? Gold : Blue, 1f) },
                    new[] { new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0f, 1f) });
        trail.colorGradient = tgc;
        trail.sharedMaterial = HadoukenFx.GlowAdd;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        foreach (var ps in GetComponentsInChildren<ParticleSystem>()) ps.Play();
    }

    // 收掉球：世界座標的火焰、火花、光痕留在原地燒完再刪
    void Die()
    {
        foreach (var ps in worldFx)
        {
            if (ps == null) continue;
            ps.transform.SetParent(null, true);
            ps.transform.localScale = Vector3.one;
            ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            Destroy(ps.gameObject, 1f);
        }
        worldFx.Clear();
        if (trail != null)
        {
            trail.transform.SetParent(null, true);
            trail.emitting = false;
            Destroy(trail.gameObject, trail.time + 0.1f);
        }
        Destroy(gameObject);
    }

    // ───────── 飛行、命中 ─────────

    static readonly RaycastHit[] hits = new RaycastHit[16];

    void FixedUpdate()
    {
        if (dying) return;
        float dt = Time.fixedDeltaTime;
        age += dt;
        if (age > Life) { Fizzle(); return; }

        // 貼著路面飛：前面的地面高一點（坡道）就跟著抬高，不會撞進斜坡
        float gy;
        if (GroundY(transform.position + vel.normalized * 0.5f + Vector3.up * 2f, out gy))
        {
            float want = gy + FlyHeight + (od ? 0.25f : 0f);
            Vector3 p = transform.position;
            if (p.y < want) { p.y = Mathf.MoveTowards(p.y, want, 12f * dt); transform.position = p; }
        }

        Vector3 step = vel * dt;
        int n = Physics.SphereCastNonAlloc(transform.position, radius, step.normalized, hits, step.magnitude, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue; int bi = -1;
        for (int i = 0; i < n; i++)
        {
            var c = hits[i].collider;
            if (c == null || IsMine(c)) continue;
            bool isNpc = c.GetComponentInParent<SimpleVehicle>() != null;
            if (hits[i].normal.y > 0.6f && !isNpc) continue;   // 地面、路緣：貼著飛過去
            if (hits[i].distance <= 0f && !isNpc) { ignore.Add(c); continue; }   // 一開始就重疊（擦到地板、路緣）：不算撞到，穿過去
            if (c.GetComponentInParent<Hazard>() != null && !c.name.Contains("Barrel")) { ignore.Add(c); continue; }   // 小孩等關卡事件：穿過去
            float dist = hits[i].distance <= 0f ? 0f : hits[i].distance;
            if (dist < best) { best = dist; bi = i; }
        }
        if (bi >= 0)
        {
            var h = hits[bi];
            transform.position += step.normalized * best;
            Vector3 point = h.distance <= 0f ? transform.position : h.point;
            if (od) StartCoroutine(TwoHits(h.collider, point));
            else { Hit(h.collider, point, 1f); Die(); }
            return;
        }
        transform.position += step;
    }

    void Update()
    {
        if (dying) return;
        if (lamp != null) lamp.intensity = (od ? 5f : 4f) + Mathf.Sin(Time.time * 25f) + Random.Range(-0.4f, 0.4f);
    }

    // OD：停在撞到的地方，第一下 → 等一下 → 第二下（同一個目標再轟一次），然後消失
    IEnumerator TwoHits(Collider c, Vector3 point)
    {
        dying = true;
        vel = Vector3.zero;
        Hit(c, point, 1f);
        float t = 0f;
        while (t < SecondHitDelay)
        {
            t += Time.deltaTime;
            float k = 1f + Mathf.Sin(t / SecondHitDelay * Mathf.PI) * 0.35f;   // 第二下之前鼓起來
            transform.localScale = Vector3.one * k;
            yield return null;
        }
        if (c != null) point = c.ClosestPoint(transform.position);
        Hit(c, point, SecondHitMul);
        Die();
    }

    void Hit(Collider c, Vector3 point, float power)
    {
        if (c != null)
        {
            var npc = c.GetComponentInParent<SimpleVehicle>();
            if (npc != null && npc.spec.kind != VehicleKind.TowAmbulance)   // 救護拖吊車不打（不然沒人收拾事故現場）
            {
                npc.MarkPlayerHit();
                npc.Wreck();
                SuddenStopHazard.NotifyBlasted(npc);   // 打掉的是「前車急煞」那台：這一關的急煞解除，算玩家處理掉了
                var body = npc.Body;
                if (body != null)
                {
                    body.AddForce((dir * LaunchSpeed + Vector3.up * LaunchUp) * power, ForceMode.VelocityChange);
                    body.AddTorque((Random.onUnitSphere * 5f + Vector3.up * Random.Range(-3f, 3f)) * power, ForceMode.VelocityChange);
                }
            }
            else if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic && c.name.Contains("Barrel"))
            {
                c.attachedRigidbody.AddForce((dir * LaunchSpeed * 0.8f + Vector3.up * LaunchUp * 0.6f) * power, ForceMode.VelocityChange);
            }
        }
        // 打中的聲音只在這裡播（hadouken.wav 只剩發射的「咻」）；OD 第二下小聲一點、高一點
        Sfx.At("hadouken_hit", point, power >= 1f ? 1f : 0.8f, od ? (power >= 1f ? 0.9f : 1.05f) : 1f, 0.05f);
        var go = new GameObject("HadoukenBurst");
        go.transform.position = point;
        go.AddComponent<HadoukenBurst>().od = od;
    }

    void Fizzle()
    {
        dying = true;
        StartCoroutine(Shrink());
    }

    IEnumerator Shrink()
    {
        Vector3 s0 = transform.localScale;
        for (float t = 0f; t < 0.2f; t += Time.deltaTime)
        {
            transform.localScale = s0 * (1f - t / 0.2f);
            transform.position += vel * Time.deltaTime * 0.3f;
            yield return null;
        }
        Die();
    }
}
