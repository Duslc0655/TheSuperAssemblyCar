using System.Collections.Generic;
using UnityEngine;

public enum FailKind { None, PassengerComfort, PassengerEjected, CargoBroken, CargoWet, CargoLost, Flipped, HitPedestrian, CarBroken, Fell, PassengerInjured }

/// <summary>
/// 一趟委託實測的總管：
///   1. 用路網規劃從車廠到終點的路線（玩家看導航線開；NPC 模式照這條路開）
///   2. 依委託把事件（施工、小孩、雨、側風、瓦斯桶、前車急煞）放在路線上
///   3. 追蹤車子走到哪、離終點多遠，到終點就結算
/// 乘客/貨物的 G 力判定在 TripMonitor，畫面在 LevelHud。
/// 由 CityTestDrive 在有接委託時加上。
/// </summary>
public class LevelRunner : MonoBehaviour
{
    public Commission commission;
    public CityTestDrive drive;
    public RoadNetwork net;

    public int goalNode = -1;
    public int goalEdge = -1;          // 終點在某條路中間（exactDestination）時是那條路，否則 -1
    public const float ExactFinishRadius = 3.5f;   // 房子門口的終點：綠圈半徑（公尺），車子任何部分碰到就算到
    public Vector3 goalPos;
    public float finishRadius = 10f;

    // 規劃好的路線（車道點）與累積距離
    public readonly List<Vector3> planned = new List<Vector3>();
    readonly List<float> cum = new List<float>();
    public float TotalLength => cum.Count > 0 ? cum[cum.Count - 1] : 0f;

    public float ProgressS { get; private set; }
    public float OffRoute { get; private set; }
    public float DistanceToGoal => navLine != null ? NavRemaining : Mathf.Max(0f, TotalLength - ProgressS);
    public float Elapsed { get; private set; }
    public float TargetTime { get; private set; }

    public bool Finished { get; private set; }
    public bool Success { get; private set; }
    public FailKind FailReason { get; private set; }
    public string FailDetail { get; private set; }
    public int Stars { get; private set; }
    public int PointsGained { get; private set; }
    public int Bonus { get; private set; }
    public int GearsLeft { get; private set; } = PlayerProgress.MaxGears;   // 失敗後剩幾個齒輪
    public bool GearBroke { get; private set; }       // 這次失敗有沒有真的扣到齒輪（已經用完就沒扣）
    public int ChallengeBonus { get; private set; }   // 這次拿到的齒輪挑戰獎勵（0 = 沒有）
    public List<string> Report { get; private set; }

    public VehicleDriver Car => drive != null ? drive.Car : null;
    public VehicleProfile Profile;          // 含貨物的影響
    public readonly List<Hazard> hazards = new List<Hazard>();
    public TripMonitor Monitor { get; private set; }
    public float CellSize { get; private set; } = 1f;
    public OrderCheck Spec { get; private set; }           // 組裝規格的檢查（需求符合度、必須條件）
    public LevelHud Hud { get; private set; }

    int lastIdx;
    bool started;
    int spliceIdx;                    // 路線改過的接點：進度只在這之後找（迴轉時才不會對到舊路）
    int onRouteIdx; float onRouteT;   // 最後一次確實開在路線上的位置
    [Tooltip("繞路後，還沒發生的事件至少搬到玩家前方幾公尺（要比 Hazard.RevealAhead 大，玩家才看不到搬家）")]
    public float relocateAhead = 90f;

    // ───────── 建立 ─────────

    /// <summary>CityTestDrive 生成車子之後馬上呼叫（要比 NPC 開始開車更早，路線才會往終點走）。</summary>
    public void Setup(CityTestDrive d, Commission c)
    {
        drive = d; commission = c;
        net = RoadNetwork.Instance;
        if (net == null || c == null) { enabled = false; return; }
        goalNode = net.NearestNode(c.destination);
        if (c.exactDestination)
        {
            // 終點是路中間的某一點（房子門口）：路線開上那條路、到那個點為止；綠圈縮小、圓心在道路中線，兩個車道都碰得到
            goalPos = c.destination;
            bool fwd; float dist;
            if (!net.FindNearest(goalPos, Vector3.zero, out goalEdge, out fwd, out dist)) goalEdge = -1;
            finishRadius = ExactFinishRadius;
        }
        else
        {
            goalEdge = -1;
            goalPos = net.Node(goalNode).p;
            // 車道在路口半徑外就轉進下一條路了，所以終點範圍要比路口半徑大一點
            finishRadius = Mathf.Clamp(net.Node(goalNode).r + 4f, 8f, 22f);
        }
    }

    System.Collections.IEnumerator Start()
    {
        // 先等出車廠過場播完（車子停在大門口）才規劃路線、開始計時
        while (drive != null && drive.InCutscene) yield return null;
        yield return new WaitForFixedUpdate();
        if (net == null || Car == null || Car.VehicleTransform == null) { enabled = false; yield break; }
        PlanRoute();
        TargetTime = TotalLength / 4.5f + 20f;   // 平均 4.5 m/s（約 16 km/h，含路口等待）＋ 20 秒

        CellSize = drive != null ? drive.CellSize : 1f;
        Profile = VehicleProfile.From(TestDriveSession.Blueprint, CellSize);
        foreach (var cg in commission.cargo)
        {
            Profile.windArea += cg.size.y * cg.size.z * CellSize * CellSize;   // 高的貨物也會吃風
            Profile.mass += cg.mass;
        }

        BuildNavLine();
        BuildGoalMarker();
        PlaceHazards();

        Monitor = gameObject.AddComponent<TripMonitor>();
        Monitor.Setup(this);
        Hud = gameObject.AddComponent<LevelHud>();
        Hud.Setup(this);
        started = true;
    }

    void PlanRoute()
    {
        Transform body = Car.VehicleTransform;
        TraceRoute(body.position, body.forward, planned);

        cum.Clear();
        cum.Add(0f);
        for (int i = 1; i < planned.Count; i++) cum.Add(cum[i - 1] + Flat(planned[i] - planned[i - 1]));
    }

    /// <summary>從某個位置、朝某個方向，沿路網找到終點的最短路（車道點）。</summary>
    bool TraceRoute(Vector3 pos, Vector3 heading, List<Vector3> outPts)
    {
        int idx;
        var r = RoadRoute.FromPosition(net, pos, heading, 0.5f, 1f, out idx);
        if (r == null) return false;
        r.goalNode = goalNode;
        r.goalEdge = goalEdge;
        outPts.Clear();
        outPts.Add(new Vector3(pos.x, r.Point(idx).y, pos.z));
        float len = 0f;
        for (int i = idx; i < idx + 4000 && len < 4000f; i++)
        {
            RoadRoute.Crossing c;
            Vector3 p = r.Point(i);
            if (goalEdge >= 0)
            {
                if (Flat(p - goalPos) < 8f) break;   // 開到房子門口（對向車道離中線也才 3~4 m）
            }
            else if (r.NextCrossing(i, out c) && c.node == goalNode && i >= c.entry) break;
            len += Vector3.Distance(outPts[outPts.Count - 1], p);
            outPts.Add(p);
            r.Trim(i);
        }
        outPts.Add(goalPos);
        return true;
    }

    public Vector3 PointAt(float s)
    {
        int i = IndexAt(s);
        float seg = cum[i + 1] - cum[i];
        float t = seg > 1e-4f ? (s - cum[i]) / seg : 0f;
        return Vector3.Lerp(planned[i], planned[i + 1], Mathf.Clamp01(t));
    }

    public Vector3 DirAt(float s)
    {
        int i = IndexAt(s);
        Vector3 d = planned[i + 1] - planned[i]; d.y = 0f;
        return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
    }

    int IndexAt(float s)
    {
        if (cum.Count < 2) return 0;
        s = Mathf.Clamp(s, 0f, TotalLength);
        int lo = 0, hi = cum.Count - 2;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (cum[mid] <= s) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    // ───────── 動態導航線（像 Google 地圖）─────────
    // 線從玩家車子接出去、開過的部分會消失；偏離或逆向開一陣子，就從目前位置重新規劃到終點的路。
    // 注意：路上的事件（施工、小孩…）和進度判定仍然用一開始的 planned 路線，導航線只負責指路。

    [Header("導航線")]
    [Tooltip("離導航線超過這個距離（公尺）…")]
    public float rerouteOffDistance = 9f;
    [Tooltip("…持續這麼久（秒）就重新規劃")]
    public float rerouteDelay = 0.8f;
    [Tooltip("逆著導航方向開超過這麼久（秒）也重新規劃（例如迴轉了）")]
    public float wrongWayDelay = 1.2f;
    [Tooltip("兩次重新規劃之間至少隔幾秒")]
    public float rerouteCooldown = 2.5f;

    readonly List<Vector3> nav = new List<Vector3>();
    readonly List<float> navCum = new List<float>();
    LineRenderer navLine;
    int navIdx, drawnFrom = -1;
    float navT, offTimer, wrongTimer, lastReroute = -99f;
    Vector3 lastCarPos; bool hasLastCarPos;
    Vector3[] navBuf = new Vector3[0];

    public float NavOff { get; private set; }            // 離導航線多遠（公尺）
    public float NavRemaining { get; private set; }      // 照導航線還要開多遠
    public float LastRerouteTime => lastReroute;
    public int RerouteCount { get; private set; }

    // 任務失敗：導航線在 NavFadeTime 秒內漸淡，淡完就關掉
    const float NavFadeTime = 1.2f;
    float navFade;
    void FadeNavOnFail()
    {
        FadeHazardHints();
        if (Success || navLine == null || !navLine.gameObject.activeSelf) return;
        navFade += FadeDt / NavFadeTime;
        var m = navLine.sharedMaterial;
        if (m != null) { var c = m.color; c.a = 0.55f * Mathf.Clamp01(1f - navFade); m.color = c; }
        if (navFade >= 1f) navLine.gameObject.SetActive(false);
    }

    // 任務失敗（或小孩反擊一開始）：路面上的事件提示色塊（前車急煞的紅圈、小孩的黃圈…）和綠色終點跟導航線一起漸淡，淡完就關掉
    bool failFading, fadeUnscaled;
    public bool FailFading => failFading;   // 小孩反擊演出中：MusicPlayer 先把音樂收掉
    float hintFade;
    readonly List<Material> hintMats = new List<Material>();
    readonly List<float> hintAlpha0 = new List<float>();
    readonly List<Renderer> hintRends = new List<Renderer>();
    // 小孩反擊演出時世界時間幾乎停住，要用真實秒數淡，不然會卡住不動
    float FadeDt => fadeUnscaled ? Time.unscaledDeltaTime : Time.deltaTime;

    /// <summary>小孩反擊（黑閃）一開始就呼叫：導航線和路面提示馬上開始淡掉，不用等演完結算。</summary>
    public void BeginFailFade()
    {
        failFading = true;
        fadeUnscaled = true;
    }

    void FadeHazardHints()
    {
        if (Success || hintFade >= 1f) return;
        if (hintRends.Count == 0)
        {
            foreach (var hz in hazards)
            {
                if (hz == null) continue;
                foreach (Transform c in hz.transform)
                {
                    if (c.name != "Marker") continue;
                    var r = c.GetComponent<Renderer>();
                    if (r == null || r.sharedMaterial == null) continue;
                    hintRends.Add(r); hintMats.Add(r.sharedMaterial); hintAlpha0.Add(r.sharedMaterial.color.a);
                }
            }
            // 綠色終點（地上的圓盤＋光柱）也一起淡掉
            var goal = transform.Find("Goal");
            if (goal != null)
                foreach (var r in goal.GetComponentsInChildren<Renderer>())
                    if (r.sharedMaterial != null) { hintRends.Add(r); hintMats.Add(r.sharedMaterial); hintAlpha0.Add(r.sharedMaterial.color.a); }
            if (hintRends.Count == 0) { hintFade = 1f; return; }
        }
        hintFade = Mathf.Min(1f, hintFade + FadeDt / NavFadeTime);
        for (int i = 0; i < hintMats.Count; i++)
        {
            if (hintMats[i] == null) continue;
            var c = hintMats[i].color; c.a = hintAlpha0[i] * (1f - hintFade); hintMats[i].color = c;
            if (hintFade >= 1f && hintRends[i] != null) hintRends[i].enabled = false;
        }
    }

    void BuildNavLine()
    {
        var go = new GameObject("NavLine");
        go.transform.SetParent(transform, false);
        navLine = go.AddComponent<LineRenderer>();
        navLine.useWorldSpace = true;
        navLine.widthMultiplier = 1.4f;
        navLine.sharedMaterial = LevelFx.Unlit(new Color(0.2f, 0.8f, 1f, 0.55f));
        navLine.numCornerVertices = 2;
        navLine.alignment = LineAlignment.TransformZ;
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // 平躺在地上
        navLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        navLine.receiveShadows = false;
        SetNav(planned);
        NavRemaining = TotalLength;
    }

    void SetNav(List<Vector3> pts)
    {
        nav.Clear(); nav.AddRange(pts);
        navCum.Clear(); navCum.Add(0f);
        for (int i = 1; i < nav.Count; i++) navCum.Add(navCum[i - 1] + Flat(nav[i] - nav[i - 1]));
        navIdx = 0; navT = 0f; drawnFrom = -1;
    }

    void UpdateNav()
    {
        if (navLine == null || nav.Count < 2) return;
        Transform body = Car != null ? Car.VehicleTransform : null;
        if (body == null) return;
        Vector3 p = body.position;
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);

        // 速度方向（用位移算，不依賴哪種車的剛體）
        Vector3 vel = hasLastCarPos ? (p - lastCarPos) / dt : Vector3.zero;
        vel.y = 0f;
        lastCarPos = p; hasLastCarPos = true;
        float speed = vel.magnitude;

        // 只往前找最近的點：開過的就不再回頭，線自然會被「吃掉」
        float best = float.MaxValue; int bi = navIdx; float bt = navT;
        int to = Mathf.Min(nav.Count - 2, navIdx + 40);
        for (int i = navIdx; i <= to; i++)
        {
            Vector3 a = nav[i], b = nav[i + 1];
            Vector3 ab = b - a; ab.y = 0f;
            Vector3 ap = p - a; ap.y = 0f;
            float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude);
            if (i == navIdx) t = Mathf.Max(t, navT);
            float d = (ap - ab * t).magnitude;
            if (d < best) { best = d; bi = i; bt = t; }
        }
        navIdx = bi; navT = bt;
        NavOff = best;
        float done = navCum[bi] + (navCum[bi + 1] - navCum[bi]) * bt;
        NavRemaining = Mathf.Max(0f, navCum[navCum.Count - 1] - done) + Mathf.Min(best, 30f);

        // 偏離／逆向一陣子 → 從目前位置重新規劃
        Vector3 seg = nav[bi + 1] - nav[bi]; seg.y = 0f;
        bool far = best > rerouteOffDistance;
        bool wrong = speed > 3f && seg.sqrMagnitude > 1e-4f && Vector3.Dot(vel / speed, seg.normalized) < -0.5f;
        offTimer = far ? offTimer + Time.deltaTime : 0f;
        wrongTimer = wrong ? wrongTimer + Time.deltaTime : 0f;
        bool nearGoal = Flat(goalPos - p) < finishRadius * 1.5f;
        if (!nearGoal && Time.time - lastReroute > rerouteCooldown && (offTimer > rerouteDelay || wrongTimer > wrongWayDelay))
        {
            Vector3 heading = speed > 1f ? vel : body.forward;
            heading.y = 0f;
            Reroute(p, heading);
        }

        DrawNav(p);
    }

    void Reroute(Vector3 pos, Vector3 heading)
    {
        lastReroute = Time.time;
        offTimer = wrongTimer = 0f;
        var pts = new List<Vector3>();
        if (!TraceRoute(pos, heading, pts) || pts.Count < 2) return;
        SetNav(pts);
        RerouteCount++;
        SpliceRoute(pts);
    }

    // ───────── 繞路：把關卡路線接上新規劃的路，事件跟著搬過去 ─────────
    // planned 變成「開過的舊路線（到離開路線的地方）＋ 離開點 → 車子 ＋ 新規劃的路」。
    // 進度（ProgressS）因此是連續的，已經發生的事件位置不變；還沒發生的事件重新鋪到新路線前方。
    void SpliceRoute(List<Vector3> ahead)
    {
        if (planned.Count < 2 || ahead.Count < 2 || Finished) return;
        int keep = Mathf.Clamp(onRouteIdx, spliceIdx, planned.Count - 2);
        float cutS = Mathf.Lerp(cum[keep], cum[keep + 1], onRouteT);
        Vector3 cut = Vector3.Lerp(planned[keep], planned[keep + 1], onRouteT);
        float oldTotal = TotalLength;

        planned.RemoveRange(keep + 1, planned.Count - keep - 1);
        planned.Add(cut);
        planned.AddRange(ahead);
        cum.Clear();
        cum.Add(0f);
        for (int i = 1; i < planned.Count; i++) cum.Add(cum[i - 1] + Flat(planned[i] - planned[i - 1]));

        spliceIdx = keep + 1;             // 「離開點 → 車子」這一段
        lastIdx = onRouteIdx = spliceIdx;
        onRouteT = 1f;
        float carS = cum[spliceIdx + 1];
        ProgressS = carS;
        OffRoute = 0f;

        RelocateHazards(cutS, oldTotal, carS);
    }

    void RelocateHazards(float cutS, float oldTotal, float carS)
    {
        var order = new List<int>();
        for (int i = 0; i < hazards.Count; i++) if (hazards[i] != null) order.Add(i);
        order.Sort((a, b) => hazards[a].sStart.CompareTo(hazards[b].sStart));

        // 剩下的路變長／變短，事件之間的距離跟著等比例伸縮；順序不變
        float scale = Mathf.Max(1f, TotalLength - carS) / Mathf.Max(1f, oldTotal - cutS);
        // 已經開始演的事件留在原地；還沒發生的照順序重新排到新路線前方，彼此不重疊、也不壓到已經在演的事件
        float lockedEnd = float.MinValue;
        var todo = new List<int>();
        foreach (int i in order)
        {
            var h = hazards[i];
            if (h.Locked) { h.OnRouteChanged(cutS); continue; }
            todo.Add(i);
        }
        foreach (int i in order) if (hazards[i] != null && hazards[i].Locked) lockedEnd = Mathf.Max(lockedEnd, Mathf.Min(hazards[i].sEnd, carS));
        float lo = Mathf.Max(carS + relocateAhead, lockedEnd + HazardGap);
        float hi = TotalLength - 15f;
        // 剩下的路太短：最近可以排到玩家前方剛好看不到的地方（RevealAhead 外一點）
        if (hi - lo < 40f) lo = Mathf.Max(carS + Hazard.RevealAhead + 5f, lockedEnd + HazardGap);
        var specs = new List<HazardSpec>();
        var want = new List<float>();
        foreach (int i in todo) { specs.Add(hazards[i].spec); want.Add(carS + Mathf.Max(0f, hazards[i].sStart - cutS) * scale); }
        var laid = LayoutHazards(specs, want, lo, hi);
        int moved = 0;
        for (int k = 0; k < todo.Count; k++)
        {
            int i = todo[k];
            hazards[i].Retire();
            var nh = Hazard.Create(laid[k].spec.kind, this);
            if (nh == null) continue;
            nh.Init(this, laid[k].spec, laid[k].s);
            hazards[i] = nh;
            moved++;
        }
        if (moved > 0) Debug.Log("[LevelRunner] 玩家繞路：" + moved + " 個還沒發生的事件搬到新路線上");
    }

    void DrawNav(Vector3 carPos)
    {
        bool rebuilt = drawnFrom != navIdx;
        if (rebuilt)
        {
            int n = 1 + (nav.Count - (navIdx + 1));
            if (navBuf.Length != n) navBuf = new Vector3[n];
            for (int i = navIdx + 1, k = 1; i < nav.Count; i++, k++) navBuf[k] = nav[i] + Vector3.up * 0.25f;
            drawnFrom = navIdx;
        }
        // 第一個點永遠接在車子底下
        float y = Mathf.Lerp(nav[navIdx].y, nav[Mathf.Min(navIdx + 1, nav.Count - 1)].y, navT);
        navBuf[0] = new Vector3(carPos.x, y + 0.25f, carPos.z);
        if (rebuilt) { navLine.positionCount = navBuf.Length; navLine.SetPositions(navBuf); }
        else navLine.SetPosition(0, navBuf[0]);   // 只動車子底下那一點，不用每格重送整條線
    }

    void BuildGoalMarker()
    {
        var root = new GameObject("Goal");
        root.transform.SetParent(transform, false);
        float y = LevelFx.GroundY(goalPos, goalPos.y);
        var disc = LevelFx.Prim(PrimitiveType.Cylinder, root.transform, new Vector3(goalPos.x, y + 0.05f, goalPos.z),
                                new Vector3(finishRadius * 2f, 0.02f, finishRadius * 2f), new Color(0.2f, 1f, 0.4f, 0.35f), false, true);
        disc.name = "GoalDisc";
        var beam = LevelFx.Prim(PrimitiveType.Cylinder, root.transform, new Vector3(goalPos.x, y + 15f, goalPos.z),
                                new Vector3(1.2f, 15f, 1.2f), new Color(0.3f, 1f, 0.5f, 0.35f), false, true);
        beam.name = "GoalBeam";
    }

    // 事件之間至少空這麼多公尺：三個難關要分開、一關一關來，不會疊在一起
    public const float HazardGap = 20f;

    void PlaceHazards()
    {
        var specs = new List<HazardSpec>(commission.hazards);
        specs.Sort((a, b) => a.at.CompareTo(b.at));
        var want = new List<float>();
        foreach (var h in specs) want.Add(h.at * TotalLength);
        var laid = LayoutHazards(specs, want, 25f, TotalLength - 15f);
        for (int i = 0; i < specs.Count; i++)
        {
            Hazard hz = Hazard.Create(specs[i].kind, this);
            if (hz == null) continue;
            hz.Init(this, laid[i].spec, laid[i].s);
            hazards.Add(hz);
        }
    }

    struct Laid { public HazardSpec spec; public float s; }

    /// <summary>
    /// 把事件排在 [lo, hi] 之間、照順序、彼此至少隔 HazardGap 公尺，不重疊。
    /// 路不夠長時：先把事件縮短（最少剩原本的 4 成），還不夠就把間隔縮到 8 m。
    /// 以前的寫法是每個事件各自「夾在終點前」，路短的時候後面的事件（例如 60 m 的雷陣雨）會被往前推，壓到前一個事件上。
    /// </summary>
    List<Laid> LayoutHazards(List<HazardSpec> specs, List<float> want, float lo, float hi)
    {
        int n = specs.Count;
        var res = new List<Laid>();
        if (n == 0) return res;
        var len = new float[n];
        float sum = 0f;
        for (int i = 0; i < n; i++) { len[i] = OriginalLength(specs[i]); sum += len[i]; }
        float room = Mathf.Max(1f, hi - lo);
        float gap = HazardGap;
        if (sum + gap * (n - 1) > room)
        {
            float f = Mathf.Clamp((room - gap * (n - 1)) / sum, 0.4f, 1f);
            sum = 0f;
            for (int i = 0; i < n; i++) { len[i] *= f; sum += len[i]; }
            if (sum + gap * (n - 1) > room && n > 1) gap = Mathf.Max(8f, (room - sum) / (n - 1));
        }
        var st = new float[n];
        // 往後推：不早於 lo、不早於前一個的結尾＋間隔
        for (int i = 0; i < n; i++) st[i] = Mathf.Max(want[i], lo, i > 0 ? st[i - 1] + len[i - 1] + gap : lo);
        // 往前拉：不晚於終點前、不晚於下一個的開頭－間隔
        for (int i = n - 1; i >= 0; i--) st[i] = Mathf.Min(st[i], (i == n - 1 ? hi : st[i + 1] - gap) - len[i]);
        // 再保證不早於 lo（路真的太短時，寧可排到靠近終點也不要疊在一起）
        for (int i = 0; i < n; i++) st[i] = Mathf.Max(st[i], lo, i > 0 ? st[i - 1] + len[i - 1] + gap : lo);
        for (int i = 0; i < n; i++)
        {
            var o = specs[i];
            var sp = Mathf.Approximately(len[i], o.length) ? o : new HazardSpec { kind = o.kind, at = o.at, length = len[i], strength = o.strength };
            res.Add(new Laid { spec = sp, s = st[i] });
        }
        return res;
    }

    // 事件縮短過的話，從委託資料找回原本的長度（繞路多次才不會越縮越短）
    float OriginalLength(HazardSpec h)
    {
        foreach (var o in commission.hazards) if (o.kind == h.kind && Mathf.Approximately(o.at, h.at)) return o.length;
        return h.length;
    }

    // ───────── 每格 ─────────

    void Update()
    {
        if (Finished || failFading) FadeNavOnFail();
        if (Finished) return;
        if (!started) return;
        Elapsed += Time.deltaTime;
        TrackProgress();
        UpdateNav();
        DriveAssist();
    }

    void TrackProgress()
    {
        Transform body = Car != null ? Car.VehicleTransform : null;
        if (body == null) return;
        Vector3 p = body.position;
        float best = float.MaxValue; int bi = lastIdx; float bt = 0f;
        int from = Mathf.Max(spliceIdx, lastIdx - 10), to = Mathf.Min(planned.Count - 2, lastIdx + 60);
        for (int i = from; i <= to; i++)
        {
            Vector3 a = planned[i], b = planned[i + 1];
            Vector3 ab = b - a; ab.y = 0f;
            Vector3 ap = p - a; ap.y = 0f;
            float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude);
            float d = (ap - ab * t).magnitude;
            if (d < best) { best = d; bi = i; bt = t; }
        }
        // 離太遠（例如開錯路）就整條重找
        if (best > 25f)
            for (int i = spliceIdx; i < planned.Count - 1; i++)
            {
                Vector3 a = planned[i], b = planned[i + 1];
                Vector3 ab = b - a; ab.y = 0f;
                Vector3 ap = p - a; ap.y = 0f;
                float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude);
                float d = (ap - ab * t).magnitude;
                if (d < best) { best = d; bi = i; bt = t; }
            }
        lastIdx = bi;
        OffRoute = best;
        ProgressS = Mathf.Lerp(cum[bi], cum[bi + 1], bt);
        if (best < 8f) { onRouteIdx = bi; onRouteT = bt; }
    }

    // NPC 駕駛：依路上的事件和終點給速限，接近終點時停下來
    void DriveAssist()
    {
        var ai = drive.AI;
        Transform body = Car != null ? Car.VehicleTransform : null;
        if (ai == null || body == null) return;
        if (ai.Route != null && ai.Route.goalNode != goalNode) ai.Route.goalNode = goalNode;
        if (ai.Route != null && ai.Route.goalEdge != goalEdge) ai.Route.goalEdge = goalEdge;

        // 往前看 80 m：前面有限速路段就提早、溫和地減速（約 0.15 G）
        float limit = 0f;
        for (float ahead = 0f; ahead <= 80f; ahead += 4f)
            foreach (var h in hazards)
            {
                float l = h.NpcLimitAt(ProgressS + ahead);
                if (l <= 0f) continue;
                float vl = l / 3.6f;
                float allowed = Mathf.Sqrt(vl * vl + 2f * 1.5f * ahead) * 3.6f;
                limit = limit > 0f ? Mathf.Min(limit, allowed) : allowed;
            }
        float dGoal = Flat(goalPos - body.position);
        if (dGoal < 45f)
        {
            float l = Mathf.Clamp(dGoal * 0.6f, 6f, 30f);
            limit = limit > 0f ? Mathf.Min(limit, l) : l;
        }
        ai.externalLimitKmh = limit;
    }

    public bool AtGoal()
    {
        Transform body = Car != null ? Car.VehicleTransform : null;
        if (body == null) return false;
        if (ProgressS <= TotalLength * 0.5f) return false;
        if (Flat(goalPos - body.position) < finishRadius) return true;
        return CarTouchDistance() < finishRadius;
    }

    // 車子任何一塊碰撞體離終點圓心多遠（只看水平）：車頭一碰到綠圈就算到，不用整台開進去
    readonly List<Collider> carCols = new List<Collider>();
    float carColsAt = -99f;
    float CarTouchDistance()
    {
        var car = Car;
        if (car == null) return float.MaxValue;
        if (Time.time - carColsAt > 0.5f) { carColsAt = Time.time; car.GetComponentsInChildren(false, carCols); }
        float best = float.MaxValue;
        foreach (var col in carCols)
        {
            if (col == null || !col.enabled || col.isTrigger) continue;
            var rb = col.attachedRigidbody;
            if (rb != null && rb.transform != car.VehicleTransform && !rb.transform.IsChildOf(car.VehicleTransform)) continue;   // 撞掉飛出去的方塊不算
            Bounds b = col.bounds;
            float dx = Mathf.Max(0f, Mathf.Max(b.min.x - goalPos.x, goalPos.x - b.max.x));
            float dz = Mathf.Max(0f, Mathf.Max(b.min.z - goalPos.z, goalPos.z - b.max.z));
            best = Mathf.Min(best, Mathf.Sqrt(dx * dx + dz * dz));
        }
        return best;
    }

    public bool IsPlayerCar(Collider c)
    {
        return c != null && Car != null && c.transform.IsChildOf(Car.transform);
    }

    // ───────── 結算 ─────────

    /// <summary>演出中（例如小孩反擊）先擋住其他失敗判定，演完再由演出自己結算。</summary>
    public bool HoldFinish;
    /// <summary>這次失敗是「撞到小孩 → 反被小孩打爛」的彩蛋（大字卡換台詞）。</summary>
    public bool KidCounter { get; private set; }

    public void FinishKidCounter(string detail)
    {
        HoldFinish = false;
        KidCounter = true;
        Finish(false, FailKind.HitPedestrian, detail);
    }

    public void Finish(bool success, FailKind reason, string detail)
    {
        if (Finished || HoldFinish) return;
        Finished = true;
        if (success) Sfx.Ui("ui_confirm", 0.6f);   // 過關：輕輕確認一聲；失敗不放音效（撞擊聲本身就夠了）
        Success = success;
        FailReason = reason;
        FailDetail = detail;
        if (!success) RescueService.ReportPlayer(this, reason);   // 撞車類的失敗：救護拖吊車會來把人跟車載走

        // 停車：NPC 交出控制權，玩家的輸入也關掉
        if (drive.AI != null) drive.AI.enabled = false;
        drive.SetPlayerInput(false);
        if (Car != null) Car.SetInput(0f, 0f, 1f, true);

        float progress = TotalLength > 0f ? ProgressS / TotalLength : 0f;
        Spec = OrderCheck.Evaluate(commission.Order, TestDriveSession.Blueprint);
        if (success)
        {
            // 星數 = 抵達 ＋ 組裝規格（需求符合度 ≥ 70%）＋ 實測表現（舒適度、貨物都 ≥ 60%）
            Stars = 1;
            if (Spec.matchPercent >= 70f) Stars++;
            if (Monitor.MinComfort >= 60f && Monitor.MinIntegrity >= 60f) Stars++;
            // 必須條件沒達到：送到了也是差評
            if (!Spec.allMustOk) Stars = 1;
            Bonus = 0;
            if (Elapsed <= TargetTime) Bonus += 5;
            if (Monitor.MinComfort >= 90f) Bonus += 5;
            if (Monitor.MinIntegrity >= 99.5f) Bonus += 5;
            Bonus += Monitor.PiggyBonus;   // 小豬撲滿平安送到
        }
        // 齒輪挑戰：齒輪還沒用完就過關（第一次過關）→ 額外點數。要在 Record 前判斷（Record 會寫入最佳星數）
        ChallengeBonus = success && commission != null && PlayerProgress.ChallengeAvailable(commission.id) ? PlayerProgress.ChallengeBonus : 0;
        PointsGained = PlayerProgress.Record(commission, success, Stars, progress, Bonus);
        if (ChallengeBonus > 0) { PlayerProgress.Points += ChallengeBonus; PointsGained += ChallengeBonus; }
        // 齒輪：失敗 −1（送一次免費回車廠，用完就停在 0、不懲罰）；過關補滿
        if (commission != null)
        {
            if (success) PlayerProgress.RefillGears(commission.id);
            else { GearBroke = PlayerProgress.Gears(commission.id) > 0; GearsLeft = PlayerProgress.LoseGear(commission.id); }
        }
        Report = Diagnosis.Build(this);
        Hud.ShowResult();
    }
}
