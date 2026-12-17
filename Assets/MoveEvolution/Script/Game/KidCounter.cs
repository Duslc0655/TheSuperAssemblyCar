using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 撞到小孩的 1/3 彩蛋「小孩反擊」：撞上去的瞬間時間幾乎停住，鏡頭「嘣、嘣、嘣」硬切三個鏡位，
/// 第四鏡小孩一拳打出黑閃（黑紅閃電＋畫面一黑一紅），整台車被打爛往後噴飛，慢動作看零件飛散，
/// 最後交給一般的失敗流程（FailCinematic 運鏡 → 大字卡：小孩：「對不起，我爸爸暑假帶我去學跆拳道。」）。
///
/// 時間軸（真實秒數，世界時間 0.01 倍幾乎停住）：
///   0.00 ~ 0.42  鏡 1：側面低角度遠景（車頭貼著小孩）
///   0.42 ~ 0.84  鏡 2：小孩特寫
///   0.84 ~ 1.30  鏡 3：小孩背後過肩看車子，鏡頭歪 14 度；小孩開始後仰、軀幹往後轉（蓄力）
///   1.30 ~ 1.48  鏡 4：另一側遠景，蓄力到底（1.36）→ 0.12 秒往前轟出重拳（整個膠囊往前撲、轉回來、拉長）
///   1.48         打擊幀（漫畫的 impact frame）：整個世界一瞬間變成白底黑線（去色＋最大對比＋過曝，只剩描邊和陰影是黑的），
///                從拳頭往外炸出黑色集中線；白 2 格 → 全黑 → 白 2 格 → 紅 → 淡掉。黑紅閃電劈 0.45 秒；時間回正常、車子炸開
///   1.60 ~ 2.80  慢動作 0.3 倍看零件飛散，鏡頭慢慢拉遠
///   2.80         時間回正常、還原鏡頭 → LevelRunner.FinishKidCounter（接一般失敗運鏡）
/// 每次切鏡：白光閃一下（0.08 秒）＋鏡頭震一下＋慢慢推近。
/// </summary>
[DefaultExecutionOrder(1000)]
public class KidCounter : MonoBehaviour
{
    /// <summary>測試用：整段演出的播放速度（0.1 = 慢 10 倍，方便看動作）。正式遊戲保持 1。</summary>
    public static float DebugSpeed = 1f;

    const float ShotLen = 0.42f;
    const float Shot3End = 1.30f;
    const float PunchAt = 1.48f;
    const float SlowEnd = 2.80f;
    const float FreezeScale = 0.01f;
    const float AfterScale = 0.3f;

    LevelRunner level;
    Transform kid;
    string detail;
    Camera cam;
    Behaviour orbit, brain;
    float baseFixed;
    float t;
    int shot = -1;
    bool punched, ended;

    Vector3 K, C, d, r;          // 小孩中心、車子、小孩→車子（水平）、右手邊
    Vector3 camPos, camLook; float camFov, camRoll, fov0;
    float shake;
    Vector3 contact;
    Rigidbody kidRb;
    Vector3 feet;            // 小孩腳底（膠囊繞腳底轉，腳才不會滑）
    Quaternion kidRot0;
    Vector3 kidScale0;
    float halfH;

    // 出拳動作（真實秒數）
    const float WindStart = 0.84f;   // 開始後仰蓄力
    const float WindEnd = 1.36f;     // 蓄力到底
    const float RecoverStart = 1.95f, RecoverEnd = 2.5f;   // 打完慢慢站回來
    const float LeanBack = -28f;     // 後仰（度，負的 = 往遠離車子的方向倒）
    const float TwistBack = -55f;    // 軀幹往後轉（書包會甩到另一邊）
    const float LeanHit = 32f;       // 出拳時往前撲
    const float TwistHit = 35f;      // 出拳時轉回來、甩過頭
    const float LungeDist = 0.25f;   // 出拳時整個人往前踏多少公尺

    Canvas canvas;
    Image flash, barTop, barBot;

    // 打擊幀（真實秒數，從出拳打中那一刻算；60 fps 一格約 0.017 秒）
    const float Impact1 = 0.034f;   // 第一次白底黑線：2 格
    const float BlackEnd = 0.074f;  // 全黑
    const float Impact2 = 0.108f;   // 第二次白底黑線：2 格
    const float RedEnd = 0.17f;     // 紅
    Volume impactVol;
    RawImage speedLines;
    UniversalAdditionalCameraData camData;
    bool postWasOn;
    int impactShown = -1;
    readonly List<LineRenderer> bolts = new List<LineRenderer>();
    Light boltLight;
    float boltTimer;

    public static void Play(LevelRunner lv, Transform kid, string detail)
    {
        var go = new GameObject("KidCounter");
        var k = go.AddComponent<KidCounter>();
        k.level = lv; k.kid = kid; k.detail = detail;
        k.Begin();
    }

    void Begin()
    {
        level.HoldFinish = true;   // 演出中其他失敗（乘客被甩、車子壞）先不算，最後統一算「被小孩打爛」
        if (level.Hud != null) level.Hud.HideForCutscene();
        if (level.Car != null) level.Car.SetInput(0f, 0f, 1f, true);

        baseFixed = Time.fixedDeltaTime;
        SetTime(FreezeScale);

        cam = Camera.main;
        if (cam != null)
        {
            fov0 = cam.fieldOfView;
            orbit = cam.GetComponent("OrbitCamera") as Behaviour;
            if (orbit != null && orbit.enabled) orbit.enabled = false; else orbit = null;
            brain = cam.GetComponent("CinemachineBrain") as Behaviour;
            if (brain != null && brain.enabled) brain.enabled = false; else brain = null;
        }

        K = kid.position;
        Transform body = level.Car != null ? level.Car.VehicleTransform : null;
        C = body != null ? body.position : K + Vector3.forward * 2f;
        d = C - K; d.y = 0f;
        if (d.sqrMagnitude < 0.01f) d = body != null ? -body.forward : Vector3.forward;
        d.Normalize();
        r = Vector3.Cross(Vector3.up, d);
        contact = K + d * 0.3f + Vector3.up * 0.05f;

        BuildUi();
        kidRb = kid.GetComponent<Rigidbody>();
        kidRot0 = kid.rotation;
        kidScale0 = kid.localScale;
        halfH = kidScale0.y;   // Unity 膠囊高 2，縮放 y 就是半高
        feet = kid.position - Vector3.up * halfH;
    }

    void BuildUi()
    {
        canvas = UiKit.NewCanvas("KidCounterCanvas", 90);
        canvas.transform.SetParent(transform, false);
        barTop = UiKit.Panel(canvas.transform, "Top", Color.black);
        UiKit.Anchor(barTop.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(4000f, 110f));
        barBot = UiKit.Panel(canvas.transform, "Bottom", Color.black);
        UiKit.Anchor(barBot.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(4000f, 110f));
        flash = UiKit.Panel(canvas.transform, "Flash", new Color(1f, 1f, 1f, 0f));
        var fr = flash.rectTransform;
        fr.anchorMin = Vector2.zero; fr.anchorMax = Vector2.one; fr.offsetMin = fr.offsetMax = Vector2.zero;
        flash.raycastTarget = false;

        // 集中線（黑色、從打擊點往外炸）：畫在閃光底下，打擊幀才出現
        var lg = UiKit.NewUI("SpeedLines", canvas.transform);
        lg.SetSiblingIndex(flash.transform.GetSiblingIndex());
        speedLines = lg.gameObject.AddComponent<RawImage>();
        speedLines.texture = SpeedLineTex();
        speedLines.color = Color.black;
        speedLines.raycastTarget = false;
        speedLines.enabled = false;

        // 白底黑線的後製：去色、對比拉滿、過曝 → 亮的全部變白，只剩描邊、陰影、黑色閃電是黑的
        var vg = new GameObject("ImpactFrameVolume");
        vg.transform.SetParent(transform, false);
        impactVol = vg.AddComponent<Volume>();
        impactVol.isGlobal = true;
        impactVol.priority = 1000f;
        impactVol.weight = 0f;
        var prof = ScriptableObject.CreateInstance<VolumeProfile>();
        var ca = prof.Add<ColorAdjustments>(true);
        ca.saturation.Override(-100f);
        ca.contrast.Override(100f);
        ca.postExposure.Override(5f);   // 亮到連路面、陰影的灰都變白，只剩描邊這種真正的黑
        ca.colorFilter.Override(Color.white);
        var bl = prof.Add<Bloom>(true);
        bl.intensity.Override(0f);   // 不要泛光，邊緣才會銳利
        var tm = prof.Add<Tonemapping>(true);
        tm.mode.Override(TonemappingMode.None);   // 色調映射會把白壓成米黃，關掉才是純白
        var vi = prof.Add<Vignette>(true);
        vi.intensity.Override(0f);
        var dof = prof.Add<DepthOfField>(true);
        dof.mode.Override(DepthOfFieldMode.Off);   // 景深模糊關掉，黑線才會銳利
        impactVol.sharedProfile = prof;
        if (cam != null)
        {
            camData = cam.GetComponent<UniversalAdditionalCameraData>();
            if (camData != null) { postWasOn = camData.renderPostProcessing; camData.renderPostProcessing = true; }
        }
    }

    // 集中線貼圖：從中心放射的黑色楔形，粗細、長短隨機，中間留一個不規則的空洞
    static Texture2D speedTex;
    static Texture2D SpeedLineTex()
    {
        if (speedTex != null) return speedTex;
        const int N = 1024, Rays = 80;
        var rnd = new System.Random(7);
        var width = new float[Rays]; var inner = new float[Rays]; var on = new bool[Rays];
        for (int i = 0; i < Rays; i++)
        {
            on[i] = rnd.NextDouble() < 0.8;
            width[i] = 0.35f + (float)rnd.NextDouble() * 0.6f;           // 佔這一格角度的幾成
            inner[i] = 0.10f + (float)rnd.NextDouble() * 0.22f;          // 從多遠開始畫（中間空洞不規則）
        }
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float fx = (x + 0.5f) / N * 2f - 1f, fy = (y + 0.5f) / N * 2f - 1f;
                float rr = Mathf.Sqrt(fx * fx + fy * fy);
                float a = (Mathf.Atan2(fy, fx) / (Mathf.PI * 2f) + 0.5f) * Rays;
                int i = Mathf.Min(Rays - 1, (int)a);
                float f = a - i;                                  // 0~1：在這一格裡的位置
                float half = width[i] * 0.5f * Mathf.Clamp01((rr - inner[i]) / 0.5f + 0.2f);   // 越外面越粗（楔形）
                bool ink = on[i] && rr > inner[i] && Mathf.Abs(f - 0.5f) < half;
                px[y * N + x] = new Color32(255, 255, 255, (byte)(ink ? 255 : 0));
            }
        speedTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "SpeedLines", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        speedTex.SetPixels32(px);
        speedTex.Apply(false, true);
        return speedTex;
    }

    // 打擊幀時小孩變成全黑剪影（白色世界裡最搶眼），其他時候換回原本的材質
    readonly List<Renderer> kidRends = new List<Renderer>();
    readonly List<Material> kidMats = new List<Material>();
    void KidSilhouette(bool on)
    {
        if (kid == null) return;
        if (kidRends.Count == 0)
            foreach (var rr in kid.GetComponentsInChildren<Renderer>()) { kidRends.Add(rr); kidMats.Add(rr.sharedMaterial); }
        for (int i = 0; i < kidRends.Count; i++)
            if (kidRends[i] != null) kidRends[i].sharedMaterial = on ? BlackMat() : kidMats[i];
    }

    // 打擊幀：0 = 關、1 = 白底黑線、2 = 全黑、3 = 紅
    void ImpactFrame(int mode)
    {
        if (mode == impactShown) return;
        impactShown = mode;
        KidSilhouette(mode == 1);
        if (impactVol != null) impactVol.weight = mode == 1 ? 1f : 0f;
        if (speedLines != null)
        {
            speedLines.enabled = mode == 1;
            if (mode == 1 && cam != null)
            {
                // 集中線的中心對準拳頭打中的地方，每次換個角度
                Vector3 vp = cam.WorldToViewportPoint(contact);
                var rt = speedLines.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(Mathf.Clamp01(vp.x), Mathf.Clamp01(vp.y));
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = new Vector2(3000f, 3000f);
                rt.localEulerAngles = new Vector3(0f, 0f, Random.Range(0f, 360f));
            }
        }
        if (flash != null)
            flash.color = mode == 2 ? new Color(0f, 0f, 0f, 1f) : mode == 3 ? new Color(0.75f, 0.02f, 0.05f, 0.75f) : new Color(0f, 0f, 0f, 0f);
    }

    void LateUpdate()
    {
        if (ended) return;
        float dt = Time.unscaledDeltaTime * DebugSpeed;
        t += dt;

        int want = t < ShotLen ? 0 : t < ShotLen * 2f ? 1 : t < Shot3End ? 2 : 3;
        if (want != shot) Cut(want);

        KidPose();
        if (!punched && t >= PunchAt) Punch();
        if (punched)
        {
            // 慢動作：鏡頭慢慢拉遠、看著飛出去的車
            // 鏡頭以小孩為主，只稍微往飛走的車那邊帶（車最多算到 8 m 外），小孩一直留在畫面裡
            Transform body = level.Car != null ? level.Car.VehicleTransform : null;
            Vector3 lookWant = punchLook;
            if (body != null && body.gameObject.activeInHierarchy)
                lookWant = K + Vector3.ClampMagnitude(body.position - K, 8f) * 0.35f + Vector3.up * 0.4f;
            camLook = Vector3.Lerp(camLook, lookWant, 1f - Mathf.Exp(-2.5f * dt));
            Vector3 back = camPos - camLook; back.y = 0f;
            if (back.sqrMagnitude > 1e-4f && back.magnitude < 9f) camPos += back.normalized * 1.2f * dt;   // 慢慢退後，最遠 9 m
            camFov = Mathf.Lerp(camFov, 55f, 1f - Mathf.Exp(-1.5f * dt));
            if (t > PunchAt + 0.12f && Time.timeScale > AfterScale + 0.01f && t < SlowEnd) SetTime(AfterScale);
            Bolts(dt);
        }
        else
        {
            camFov = Mathf.Lerp(camFov, camFov * 0.96f, dt * 2f);   // 每一鏡慢慢推近
        }

        // 打擊幀：白底黑線 → 全黑 → 白底黑線 → 紅 → 淡掉
        if (punched)
        {
            float i = t - PunchAt;
            if (i < Impact1) ImpactFrame(1);
            else if (i < BlackEnd) ImpactFrame(2);
            else if (i < Impact2) ImpactFrame(1);
            else if (i < RedEnd) ImpactFrame(3);
            else ImpactFrame(0);
        }
        // 閃光淡掉（切鏡的白光、紅光）
        if (flash != null && (!punched || t - PunchAt >= RedEnd))
        {
            var c = flash.color;
            c.a = Mathf.MoveTowards(c.a, 0f, dt / 0.08f);
            flash.color = c;
        }

        ApplyCamera(dt);
        if (t >= SlowEnd) End();
    }

    // ───────── 小孩的出拳動作（直接動膠囊）─────────
    // 蓄力：慢慢後仰＋軀幹往後轉＋微微蹲低（壓扁）
    // 出拳：0.12 秒內往前撲、轉回來甩過頭、身體拉長、往前踏一步（最後幾格最快，打擊感）
    // 打完：停在出拳姿勢一下，再慢慢站回來
    void KidPose()
    {
        if (kid == null) return;
        float lean, twist, sy, lunge;
        if (t < WindStart) { lean = 0f; twist = 0f; sy = 1f; lunge = 0f; }
        else if (t < WindEnd)
        {
            float k = Smooth((t - WindStart) / (WindEnd - WindStart));
            lean = LeanBack * k; twist = TwistBack * k; sy = 1f - 0.08f * k; lunge = -0.05f * k;
        }
        else if (t < PunchAt)
        {
            float k = Mathf.Clamp01((t - WindEnd) / (PunchAt - WindEnd));
            k = k * k * k;   // 先慢後爆快
            lean = Mathf.Lerp(LeanBack, LeanHit, k); twist = Mathf.Lerp(TwistBack, TwistHit, k);
            sy = Mathf.Lerp(0.92f, 1.1f, k); lunge = Mathf.Lerp(-0.05f, LungeDist, k);
        }
        else if (t < RecoverStart)
        {
            float k = Mathf.Clamp01((t - PunchAt) / 0.08f);   // 打到後再多甩一點點（跟隨動作）
            lean = LeanHit + 4f * Mathf.Sin(k * Mathf.PI); twist = TwistHit + 6f * k; sy = Mathf.Lerp(1.1f, 1.04f, k); lunge = LungeDist;
        }
        else
        {
            float k = Smooth((t - RecoverStart) / (RecoverEnd - RecoverStart));
            lean = Mathf.Lerp(LeanHit + 4f * 0f, 0f, k); twist = Mathf.Lerp(TwistHit + 6f, 0f, k); sy = Mathf.Lerp(1.04f, 1f, k); lunge = Mathf.Lerp(LungeDist, LungeDist * 0.6f, k);
        }

        Quaternion rot = Quaternion.AngleAxis(lean, r) * Quaternion.AngleAxis(twist, Vector3.up) * kidRot0;
        Vector3 baseP = feet + d * lunge;
        Vector3 center = baseP + rot * (Vector3.up * halfH * sy);   // 繞腳底轉
        kid.localScale = new Vector3(kidScale0.x * (2f - sy), kidScale0.y * sy, kidScale0.z * (2f - sy));   // 拉長時變瘦、壓扁時變胖
        kid.SetPositionAndRotation(center, rot);
        if (kidRb != null) { kidRb.position = center; kidRb.rotation = rot; }
        // 打擊點跟著出拳的位置走（閃電從這裡劈出去）
        if (!punched) contact = center + d * (0.3f * kidScale0.x / 0.45f) + Vector3.up * 0.15f;
    }

    static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    void Cut(int s)
    {
        shot = s;
        Vector3 mid = Vector3.Lerp(K, C, 0.5f);
        switch (s)
        {
            case 0:   // 側面低角度遠景（挑比較空的那一側）
                camLook = mid + Vector3.up * 0.3f;
                camPos = OpenSide(camLook, r * 5.5f - d * 1.0f + Vector3.up * 0.4f, out side0);
                camFov = 50f; camRoll = 0f; break;
            case 1:   // 小孩特寫（從側前方，膝蓋到頭都入鏡）
                camLook = K + Vector3.up * 0.2f;
                camPos = OpenSide(camLook, r * 2.2f + d * 0.7f + Vector3.up * 0.25f, out _);
                camFov = 38f; camRoll = -6f; break;
            case 2:   // 小孩背後過肩看車子，歪鏡頭
                camPos = K - d * 1.8f - r * 0.5f + Vector3.up * 0.9f;
                camLook = C + Vector3.up * 0.3f; camFov = 55f; camRoll = 14f; break;
            default:  // 側面遠景看出拳（跟鏡 1 不同側；那一側太擠就換回鏡 1 那一側）
                camLook = K + d * 0.6f + Vector3.up * 0.3f;
                camPos = OpenSide(camLook, -side0 * r * 4.5f + d * 0.8f + Vector3.up * 0.7f, out _, 3f);
                camFov = 48f; camRoll = 0f; break;
        }
        if (s == 2) camPos = Unblock(camLook, camPos);
        punchLook = camLook;
        shake = s == 3 ? 0.06f : 0.12f;
        if (flash != null && s < 3) flash.color = new Color(1f, 1f, 1f, 0.7f);   // 嘣
    }

    void Punch()
    {
        punched = true;
        ImpactFrame(1);   // 打中的那一格就是白底黑線
        shake = 0.35f;
        SetTime(1f);
        var car = level.Car;
        if (car != null) car.BlowApart(contact, d * 18f + Vector3.up * 9f);
        BuildBolts();
    }

    // ───────── 黑閃：黑紅閃電從拳頭往外劈 ─────────

    void BuildBolts()
    {
        for (int i = 0; i < 7; i++)
        {
            bool red = i % 2 == 1;
            var go = new GameObject(red ? "BoltRed" : "BoltBlack");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 8;
            lr.useWorldSpace = true;
            lr.widthMultiplier = red ? 0.05f : 0.13f;
            lr.sharedMaterial = red ? LevelFx.Unlit(new Color(1f, 0.08f, 0.1f)) : BlackMat();   // 黑的不能被霧染色，用不吃霧的材質
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.numCapVertices = 2;
            bolts.Add(lr);
        }
        var lg = new GameObject("BlackFlashLight");
        lg.transform.SetParent(transform, false);
        lg.transform.position = contact;
        boltLight = lg.AddComponent<Light>();
        boltLight.type = LightType.Point;
        boltLight.color = new Color(1f, 0.1f, 0.12f);
        boltLight.range = 12f;
        boltLight.intensity = 14f;
        Reroll();
    }

    static Material blackMat;
    static Material BlackMat()
    {
        if (blackMat != null) return blackMat;
        var sh = Shader.Find("Sprites/Default");
        blackMat = sh != null ? new Material(sh) : LevelFx.Unlit(Color.black);
        blackMat.color = Color.black;
        blackMat.renderQueue = 3100;   // 畫在雨、粒子上面
        return blackMat;
    }

    void Reroll()
    {
        foreach (var lr in bolts)
        {
            Vector3 dir = (d * Random.Range(0.3f, 1f) + Random.onUnitSphere).normalized;
            float len = Random.Range(1.2f, 2.6f);
            Vector3 p = contact;
            for (int i = 0; i < lr.positionCount; i++)
            {
                lr.SetPosition(i, p);
                p += dir * (len / (lr.positionCount - 1)) + Random.insideUnitSphere * 0.18f;
            }
        }
    }

    void Bolts(float dt)
    {
        float age = t - PunchAt;
        bool on = age < 0.45f;
        foreach (var lr in bolts) if (lr != null) lr.enabled = on && Random.value > 0.15f;   // 一閃一閃
        if (on) { boltTimer -= dt; if (boltTimer <= 0f) { boltTimer = 0.04f; Reroll(); } }
        if (boltLight != null) boltLight.intensity = Mathf.Max(0f, 14f * (1f - age / 0.6f)) * (Random.value > 0.2f ? 1f : 0.3f);
    }

    // ───────── 鏡頭 ─────────

    void ApplyCamera(float dt)
    {
        if (cam == null) return;
        shake = Mathf.MoveTowards(shake, 0f, dt * 0.6f);
        Vector3 jitter = Random.insideUnitSphere * shake * 0.5f;
        Vector3 fwd = camLook - camPos;
        if (fwd.sqrMagnitude < 1e-4f) fwd = d;
        cam.transform.position = camPos + jitter;
        cam.transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up) * Quaternion.Euler(0f, 0f, camRoll + Random.Range(-1f, 1f) * shake * 20f);
        cam.fieldOfView = camFov;
    }

    float side0 = 1f;
    Vector3 punchLook;

    // 左右兩側都試：offset 是「右側」的位置，鏡像到左側比一比，挑不會被建築擋住、離得比較遠的那邊
    // prefer：只要那一側至少有這麼多公尺空間，就直接用 offset 給的那一側
    Vector3 OpenSide(Vector3 look, Vector3 offset, out float side, float prefer = 999f)
    {
        float lat = Vector3.Dot(offset, r);
        Vector3 mirror = offset - r * lat * 2f;
        Vector3 a = Unblock(look, look + offset), b = Unblock(look, look + mirror);
        float da = (a - look).magnitude, db = (b - look).magnitude;
        bool useA = da >= Mathf.Min(prefer, (look + offset - look).magnitude * 0.95f) || da >= db;
        side = (useA ? 1f : -1f) * Mathf.Sign(lat == 0f ? 1f : lat);
        return useA ? a : b;
    }

    // 鏡頭不要卡進牆、建築（自己的車和小孩不算）
    Vector3 Unblock(Vector3 from, Vector3 to)
    {
        Vector3 v = to - from;
        float len = v.magnitude;
        if (len < 0.01f) return to;
        foreach (var h in Physics.SphereCastAll(from, 0.2f, v / len, len, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.collider == null || h.distance <= 0f) continue;
            if (level.IsPlayerCar(h.collider) || h.collider.transform.IsChildOf(kid)) continue;
            len = Mathf.Min(len, Mathf.Max(0.8f, h.distance - 0.2f));
        }
        return from + v.normalized * len;
    }

    void SetTime(float ts)
    {
        Time.timeScale = ts;
        if (baseFixed > 0f) Time.fixedDeltaTime = baseFixed * ts;
    }

    void End()
    {
        if (ended) return;
        ended = true;
        SetTime(1f);
        if (cam != null) cam.fieldOfView = fov0;
        if (camData != null) camData.renderPostProcessing = postWasOn;
        if (orbit != null) orbit.enabled = true;
        if (brain != null) brain.enabled = true;
        if (level != null) level.FinishKidCounter(detail);
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        // 中途換場景（R 重來、回車廠）也要把時間和鏡頭還原
        if (impactVol != null && impactVol.sharedProfile != null) Destroy(impactVol.sharedProfile);
        if (!ended)
        {
            if (camData != null) camData.renderPostProcessing = postWasOn;
            Time.timeScale = 1f;
            if (baseFixed > 0f) Time.fixedDeltaTime = baseFixed;
            if (orbit != null) orbit.enabled = true;
            if (brain != null) brain.enabled = true;
        }
    }
}
