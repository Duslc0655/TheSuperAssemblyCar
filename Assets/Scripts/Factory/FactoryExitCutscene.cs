using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 出車廠過場：車子從停車場那側的捲門開出來，沿停車場走道開到東側大門口停下，之後交給玩家／NPC。
/// 鏡頭固定在停車場外，看得到車廠、停車場和馬路。
/// 過場中車子的剛體全部暫停物理（kinematic），由程式沿著路線帶著走。
/// 由 CityTestDrive 播放；按 Esc 時 CityTestDrive 會呼叫 Skip()。
///
/// 路線點是從城市模型（SuperAssemblyCar_City.fbx）量出來的，座標以城市模型的根物件為準，
/// 所以城市整個搬動也沒關係；但車廠、停車位、大門改了位置的話要重量。
/// </summary>
public class FactoryExitCutscene : MonoBehaviour
{
    // ───────── 路線（城市模型根物件的座標，只用 x、z） ─────────
    static readonly Vector2[] RouteLocal =
    {
        new Vector2(-133.98f, 47.30f),   // 捲門裡（只用來決定起步方向）
        new Vector2(-134.53f, 44.35f),   // 捲門外，起點
        new Vector2(-135.06f, 37.92f),   // 開出第一排車位
        new Vector2(-131.36f, 35.42f),   // 轉進走道
        new Vector2(-123.86f, 34.42f),   // 走道
        new Vector2(-115.86f, 33.40f),   // 走道盡頭（大門內）
    };
    // 終點：大門口（剛過柵欄桿、還沒上人行道），車頭朝外面的支道
    static readonly Vector2 EndLocal = new Vector2(-109.40f, 33.90f);
    static readonly Vector3 EndHeadingLocal = new Vector3(0.983f, 0f, -0.187f);
    static readonly Vector3 CamPosLocal = new Vector3(-137.86f, 13.91f, 7.92f);
    static readonly Vector3 CamLookLocal = new Vector3(-119.86f, 0.41f, 31.92f);

    const string AnchorObject = "Factory_Parking";   // 用來找城市模型的根物件
    static readonly string[] GroundPrefixes = { "Road_", "Terrain_", "Prop_Sidewalk", "Factory_Parking", "Factory_Driveways" };

    public float speed = 7f;                 // 過場裡車子的平均速度（m/s）
    public float minDuration = 4f, maxDuration = 9f;
    public float fadeIn = 0.7f;
    public float cameraFov = 55f;

    bool playing;
    public bool Playing { get => playing; private set { if (playing == value) return; playing = value; playingCount += value ? 1 : -1; } }
    /// <summary>有出車過場正在播（VehicleDriver 用來藏底部的時速框）。</summary>
    public static bool AnyPlaying => playingCount > 0;
    /// <summary>下黑邊現在多高（畫布單位，0～110）。氣象快報用來站在黑邊上、跟著黑邊收下來。</summary>
    public static float BottomBarHeight;
    static int playingCount;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)] static void ResetStatic() { playingCount = 0; BottomBarHeight = 0f; }

    System.Action onDone;
    Transform car;
    Vector3 endPos;
    Quaternion endRot;
    float heightOffset;

    readonly List<Vector3> pts = new List<Vector3>();
    readonly List<float> cum = new List<float>();
    float length, duration, time, lastS;

    readonly List<Rigidbody> bodies = new List<Rigidbody>();
    readonly List<bool> wasKinematic = new List<bool>();
    readonly List<RigidbodyInterpolation> wasInterp = new List<RigidbodyInterpolation>();
    readonly List<Transform> wheelVisuals = new List<Transform>();
    float wheelRadius = 0.3f;

    Camera cam;
    float oldFov;

    GameObject ui;
    Image fade;
    RectTransform barTop, barBottom;

    static readonly RaycastHit[] hits = new RaycastHit[32];

    // ───────── 給 CityTestDrive 決定出生點 ─────────

    static Transform CityRoot()
    {
        foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            if (r.name == AnchorObject) return r.transform.parent != null ? r.transform.parent : r.transform;
        return null;
    }

    /// <summary>過場結束的位置（車廠大門口，已貼地）與方向；找不到車廠時回傳 false。</summary>
    public static bool TryGetEnd(out Vector3 pos, out Quaternion rot)
    {
        var root = CityRoot();
        pos = Vector3.zero; rot = Quaternion.identity;
        if (root == null) return false;
        Vector3 p = root.TransformPoint(new Vector3(EndLocal.x, 0f, EndLocal.y));
        float g = Ground(p, p.y);
        pos = new Vector3(p.x, g + 0.05f, p.z);
        Vector3 h = root.TransformDirection(EndHeadingLocal); h.y = 0f;
        rot = Quaternion.LookRotation(h.normalized, Vector3.up);
        return true;
    }

    // ───────── 播放 ─────────

    /// <summary>開始播放；找不到車廠時回傳 false（直接開始實測）。</summary>
    public bool Play(Transform carRoot, Vector3 finalPos, Quaternion finalRot, float cellSize, float wheelScale, System.Action done)
    {
        car = carRoot;
        endPos = finalPos;
        endRot = finalRot;
        onDone = done;
        cam = Camera.main;
        var root = CityRoot();
        if (car == null || cam == null || root == null) return false;

        Vector3 endF = Flat(endRot * Vector3.forward).normalized;
        if (endF.sqrMagnitude < 0.5f) endF = Vector3.forward;
        Vector3 E = Flat(endPos);

        var ctrl = new List<Vector3>();
        foreach (var p in RouteLocal) ctrl.Add(Flat(root.TransformPoint(new Vector3(p.x, 0f, p.y))));
        ctrl.Add(E);
        ctrl.Add(E + endF * 5f);

        pts.Clear();
        for (int i = 1; i < ctrl.Count - 2; i++)
            for (int k = 0; k < 16; k++)
                pts.Add(CatmullRom(ctrl[i - 1], ctrl[i], ctrl[i + 1], ctrl[i + 2], k / 16f));
        pts.Add(E);

        cum.Clear();
        length = 0f;
        for (int i = 0; i < pts.Count; i++)
        {
            if (i > 0) length += Vector3.Distance(pts[i - 1], pts[i]);
            cum.Add(length);
        }
        if (length < 2f) return false;
        duration = Mathf.Clamp(length / speed, minDuration, maxDuration);

        // 貼地：只看路面、地形、人行道、停車場、車道，打不到就沿用前一點
        float endGround = Ground(endPos, endPos.y - 0.05f);
        heightOffset = Mathf.Clamp(endPos.y - endGround, 0.02f, 0.5f);
        float last = Ground(pts[0] + Vector3.up * endPos.y, endGround);
        for (int i = 0; i < pts.Count; i++)
        {
            float g = Ground(pts[i] + Vector3.up * last, last);
            if (Mathf.Abs(g - last) > 1f) g = last;   // 一步跳太多就不信
            pts[i] = new Vector3(pts[i].x, g, pts[i].z);
            last = g;
        }
        pts[pts.Count - 1] = new Vector3(E.x, endGround, E.z);

        Freeze();
        foreach (var info in car.GetComponentsInChildren<BlockInfo>(true))
            if (info.def != null && info.def.type == PartType.Wheel && info.transform.childCount > 0)
                wheelVisuals.Add(info.transform.GetChild(0));
        wheelRadius = Mathf.Max(0.05f, 0.5f * cellSize * 2f * wheelScale);   // 輪胎佔 2×2×2 格

        // 固定鏡頭
        oldFov = cam.fieldOfView;
        cam.fieldOfView = cameraFov;
        cam.transform.position = root.TransformPoint(CamPosLocal);
        cam.transform.rotation = Quaternion.LookRotation(root.TransformPoint(CamLookLocal) - cam.transform.position, Vector3.up);

        BuildUI();
        time = 0f;
        lastS = 0f;
        Playing = true;
        Apply(0f);
        return true;
    }

    public void Skip()
    {
        if (Playing) Finish();
    }

    void LateUpdate()
    {
        if (!Playing) return;
        if (car == null) { Finish(); return; }

        time += Time.deltaTime;
        float u = Mathf.Clamp01(time / duration);
        Apply(u);

        if (fade != null)
            fade.color = new Color(0f, 0f, 0f, 1f - Mathf.Clamp01(time / fadeIn));
        float bar = Mathf.Clamp01(time / 0.5f) * Mathf.Clamp01((duration - time) / 0.4f);
        if (barTop != null) barTop.sizeDelta = new Vector2(0f, 110f * bar);
        if (barBottom != null) barBottom.sizeDelta = new Vector2(0f, 110f * bar);
        BottomBarHeight = 110f * bar;

        if (u >= 1f) Finish();
    }

    void Apply(float u)
    {
        // 起步、停下都慢一點，中間等速
        const float a = 0.15f, k = 2f * a * (1f - a);
        float e = u < a ? u * u / k
                : u > 1f - a ? 1f - (1f - u) * (1f - u) / k
                : (u - a * 0.5f) / (1f - a);
        float s = Mathf.Clamp01(e) * length;

        Vector3 p = Sample(s);
        Vector3 fwd = Flat(Sample(s + 0.8f) - Sample(s - 0.8f));
        Quaternion rot = fwd.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : car.rotation;
        if (u >= 1f) { p = endPos; rot = endRot; }
        else p += Vector3.up * heightOffset;
        car.SetPositionAndRotation(p, rot);

        // 輪胎跟著轉（只是外觀）
        float deg = (s - lastS) / wheelRadius * Mathf.Rad2Deg;
        lastS = s;
        foreach (var w in wheelVisuals) if (w != null) w.Rotate(Vector3.up, -deg, Space.Self);
    }

    void Finish()
    {
        Playing = false;
        if (car != null) car.SetPositionAndRotation(endPos, endRot);
        Unfreeze();
        if (cam != null) cam.fieldOfView = oldFov;
        if (ui != null) Destroy(ui);
        BottomBarHeight = 0f;
        var cb = onDone;
        onDone = null;
        if (cb != null) cb();
    }

    // ───────── 物理暫停 ─────────

    void Freeze()
    {
        bodies.Clear(); wasKinematic.Clear(); wasInterp.Clear();
        foreach (var rb in car.GetComponentsInChildren<Rigidbody>(true))
        {
            bodies.Add(rb);
            wasKinematic.Add(rb.isKinematic);
            wasInterp.Add(rb.interpolation);
            if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.interpolation = RigidbodyInterpolation.None;
            rb.isKinematic = true;
        }
    }

    void Unfreeze()
    {
        Physics.SyncTransforms();
        for (int i = 0; i < bodies.Count; i++)
        {
            var rb = bodies[i];
            if (rb == null) continue;
            rb.isKinematic = wasKinematic[i];
            rb.interpolation = wasInterp[i];
            if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        }
        bodies.Clear();
    }

    void OnDestroy()
    {
        if (Playing) { Playing = false; Unfreeze(); }
        if (ui != null) Destroy(ui);
        BottomBarHeight = 0f;
    }

    // ───────── 畫面 ─────────

    void BuildUI()
    {
        var canvas = UiKit.NewCanvas("ExitCutsceneCanvas", 80);
        ui = canvas.gameObject;

        barTop = UiKit.Panel(canvas.transform, "BarTop", Color.black).rectTransform;
        barTop.anchorMin = new Vector2(0f, 1f); barTop.anchorMax = new Vector2(1f, 1f);
        barTop.pivot = new Vector2(0.5f, 1f);
        barTop.anchoredPosition = Vector2.zero; barTop.sizeDelta = Vector2.zero;

        barBottom = UiKit.Panel(canvas.transform, "BarBottom", Color.black).rectTransform;
        barBottom.anchorMin = new Vector2(0f, 0f); barBottom.anchorMax = new Vector2(1f, 0f);
        barBottom.pivot = new Vector2(0.5f, 0f);
        barBottom.anchoredPosition = Vector2.zero; barBottom.sizeDelta = Vector2.zero;

        // 有接委託就用委託人的名字（OrderBook 可能還是上一張訂單）
        var cm = TestDriveSession.CurrentCommission;
        var order = OrderBook.Current;
        string title = cm != null ? cm.client + " 的委託｜出車" : order != null ? order.customer + " 的訂單｜出車" : "出車";
        var t = UiKit.Label(barBottom, "Title", title, 34, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
        t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one;
        t.rectTransform.offsetMin = new Vector2(60f, 0f); t.rectTransform.offsetMax = new Vector2(-60f, 0f);
        // 跳過：手把顯示 Options、鍵盤顯示 Esc（跟著現在用哪一種切換）
        foreach (bool pad in new[] { true, false })
        {
            var sp = new PadPrompts(barBottom, pad ? "SkipPad" : "SkipKey", 34f, 1f, pad);
            sp.root.anchorMin = sp.root.anchorMax = new Vector2(1f, 0.5f);
            sp.root.sizeDelta = new Vector2(0f, 38f);
            sp.root.anchoredPosition = new Vector2(-60f, 0f);
            sp.Set(new List<PadPrompts.Item> { pad ? new PadPrompts.Item("跳過", PadBtn.Start) : new PadPrompts.Item("跳過", new[] { "Esc" }) });
        }

        fade = UiKit.Panel(canvas.transform, "Fade", Color.black);
        UiKit.Stretch(fade.rectTransform);
        fade.raycastTarget = false;
    }

    // ───────── 工具 ─────────

    static Vector3 Flat(Vector3 v) { return new Vector3(v.x, 0f, v.z); }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    Vector3 Sample(float s)
    {
        if (s <= 0f) return pts[0];
        if (s >= length) return pts[pts.Count - 1];
        int lo = 0, hi = cum.Count - 1;
        while (hi - lo > 1) { int m = (lo + hi) / 2; if (cum[m] < s) lo = m; else hi = m; }
        float seg = cum[hi] - cum[lo];
        return Vector3.Lerp(pts[lo], pts[hi], seg > 1e-5f ? (s - cum[lo]) / seg : 0f);
    }

    static bool IsGround(Collider c)
    {
        string n = c.name;
        foreach (var p in GroundPrefixes) if (n.StartsWith(p)) return true;
        return false;
    }

    // 地面高度：只看路面類的碰撞體，在 p 上下 4 m 內找最高的
    static float Ground(Vector3 p, float fallback)
    {
        int n = Physics.RaycastNonAlloc(p + Vector3.up * 4f, Vector3.down, hits, 8f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            var col = hits[i].collider;
            if (col.attachedRigidbody != null || !IsGround(col)) continue;
            if (hits[i].point.y > best) best = hits[i].point.y;
        }
        return float.IsNegativeInfinity(best) ? fallback : best;
    }
}
