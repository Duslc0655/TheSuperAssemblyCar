using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 執行時的城市路網：讀 Resources/RoadNetwork.json，提供車道座標、路口通行權。
/// 靠右行駛。每台車拿一條 RoadRoute 沿著走。
/// </summary>
public class RoadNetwork
{
    public const string ResourceName = "RoadNetwork";

    static RoadNetwork instance;
    static bool tried;

    public static RoadNetwork Instance
    {
        get
        {
            if (instance == null && !tried)
            {
                tried = true;
                var ta = Resources.Load<TextAsset>(ResourceName);
                if (ta != null)
                {
                    var d = JsonUtility.FromJson<RoadNetworkData>(ta.text);
                    if (d != null && d.edges.Count > 0) instance = new RoadNetwork(d);
                }
                if (instance == null) Debug.LogWarning("[RoadNetwork] 找不到 Resources/RoadNetwork.json，請在城市場景執行選單「移動演化 > 產生城市路網」。");
            }
            return instance;
        }
    }

    // 換場景時清掉路口佔用狀態
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; tried = false; }

    public readonly RoadNetworkData data;
    readonly List<int>[] nodeEdges;

    public int NodeCount => data.nodes.Count;
    public int EdgeCount => data.edges.Count;
    public RoadEdgeData Edge(int e) => data.edges[e];
    public RoadNodeData Node(int n) => data.nodes[n];
    public List<int> EdgesAt(int n) => nodeEdges[n];
    public int Degree(int n) => nodeEdges[n].Count;
    public int Other(int e, int n) => data.edges[e].a == n ? data.edges[e].b : data.edges[e].a;
    public int EndNode(int e, bool forward) => forward ? data.edges[e].b : data.edges[e].a;
    public int StartNode(int e, bool forward) => forward ? data.edges[e].a : data.edges[e].b;

    RoadNetwork(RoadNetworkData d)
    {
        data = d;
        nodeEdges = new List<int>[d.nodes.Count];
        for (int i = 0; i < nodeEdges.Length; i++) nodeEdges[i] = new List<int>();
        for (int e = 0; e < d.edges.Count; e++)
        {
            nodeEdges[d.edges[e].a].Add(e);
            if (d.edges[e].b != d.edges[e].a) nodeEdges[d.edges[e].b].Add(e);
        }
        junctions = new Junction[d.nodes.Count];
        for (int i = 0; i < junctions.Length; i++) junctions[i] = new Junction();
    }

    // ───────── 車道 ─────────

    /// <summary>
    /// 把一條路的車道點加進 list。lateral：0 = 路中央、1 = 路邊（汽車約 0.5、機車 0.65、腳踏車 0.85）。
    /// 頭尾在路口半徑內的點會被去掉，路口裡交給轉彎曲線。
    /// </summary>
    public void AppendLane(List<Vector3> outPts, int e, bool forward, float lateral, float vehicleHalfWidth)
    {
        var ed = data.edges[e];
        int n = ed.pts.Count;
        Vector3 startC = data.nodes[StartNode(e, forward)].p, endC = data.nodes[EndNode(e, forward)].p;
        float rs = data.nodes[StartNode(e, forward)].r + 1f, re = data.nodes[EndNode(e, forward)].r + 1f;
        if (Degree(StartNode(e, forward)) == 1) rs = 0f;
        if (Degree(EndNode(e, forward)) == 1) re = 0f;

        int added = 0;
        for (int k = 0; k < n; k++)
        {
            int i = forward ? k : n - 1 - k;
            Vector3 p = ed.pts[i];
            if (Flat(p - startC) < rs || Flat(p - endC) < re) continue;
            outPts.Add(LanePoint(ed, i, forward, lateral, vehicleHalfWidth));
            added++;
        }
        if (added == 0)
        {
            // 兩個路口幾乎貼在一起：只放一個中點
            int mid = n / 2;
            outPts.Add(LanePoint(ed, mid, forward, lateral, vehicleHalfWidth));
        }
    }

    Vector3 LanePoint(RoadEdgeData ed, int i, bool forward, float lateral, float vehicleHalfWidth)
    {
        int n = ed.pts.Count;
        Vector3 d = ed.pts[Mathf.Min(i + 1, n - 1)] - ed.pts[Mathf.Max(i - 1, 0)];
        d.y = 0f;
        if (!forward) d = -d;
        if (d.sqrMagnitude < 1e-6f) return ed.pts[i];
        Vector3 right = Vector3.Cross(Vector3.up, d.normalized);
        float hw = ed.hw[i];
        float off = Mathf.Clamp(hw * lateral, 0.8f, Mathf.Max(0.8f, hw - vehicleHalfWidth - 0.4f));

        // 往右急轉時，右邊是彎的內側：偏移不能大於轉彎半徑，不然車道會打結
        int ip = forward ? Mathf.Max(i - 2, 0) : Mathf.Min(i + 2, n - 1);
        int inx = forward ? Mathf.Min(i + 2, n - 1) : Mathf.Max(i - 2, 0);
        Vector3 va = ed.pts[i] - ed.pts[ip], vb = ed.pts[inx] - ed.pts[i];
        va.y = 0f; vb.y = 0f;
        if (va.sqrMagnitude > 1e-4f && vb.sqrMagnitude > 1e-4f)
        {
            float turn = Vector3.SignedAngle(va, vb, Vector3.up) * Mathf.Deg2Rad;
            if (turn > 0.02f)
            {
                float radius = (va.magnitude + vb.magnitude) * 0.5f / turn;
                off = Mathf.Min(off, Mathf.Max(0.5f, radius * 0.6f));
            }
        }
        return ed.pts[i] + right * off;
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    /// <summary>找離 p 最近的路段；forward 表示順著 heading 的方向。</summary>
    public bool FindNearest(Vector3 p, Vector3 heading, out int edge, out bool forward, out float dist)
    {
        edge = -1; forward = true; dist = float.MaxValue;
        heading.y = 0f;
        for (int e = 0; e < data.edges.Count; e++)
        {
            var pts = data.edges[e].pts;
            for (int i = 1; i < pts.Count; i++)
            {
                Vector3 a = pts[i - 1], b = pts[i];
                Vector3 ab = b - a; ab.y = 0f;
                Vector3 ap = p - a; ap.y = 0f;
                float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude);
                float d = (ap - ab * t).magnitude;
                if (d < dist)
                {
                    dist = d; edge = e;
                    forward = heading.sqrMagnitude < 1e-6f || Vector3.Dot(ab, heading) >= 0f;
                }
            }
        }
        return edge >= 0;
    }

    /// <summary>離 p 最近的道路中心點的半路寬（公尺）。</summary>
    public float HalfWidthNear(Vector3 p, out Vector3 center)
    {
        float best = float.MaxValue, hw = 3f;
        center = p;
        foreach (var ed in data.edges)
            for (int i = 0; i < ed.pts.Count; i++)
            {
                float d = Flat(ed.pts[i] - p);
                if (d < best) { best = d; hw = ed.hw[i]; center = ed.pts[i]; }
            }
        return hw;
    }

    // ───────── 路口通行權 ─────────
    // 看每台車「這次穿過路口的路線」會不會交叉：不交叉的（對向直行、各自右轉…）可以同時進。
    // 會交叉時照台灣無號誌路口的路權（道路交通安全規則第 102 條）排先後：
    //   路寬的（幹道／多線道）先 → 直行車先於轉彎車 → 左方車讓右方車；
    //   有人等超過 RotateAfter 秒就改成先到先走（壅塞時輪流通行），避免有人一直等不到、或三方互讓卡死。

    /// <summary>一台車這次穿過路口的路線。</summary>
    public class Movement
    {
        public int approach = -1;      // 從哪條路、哪個方向來
        public int turn;               // -1 左轉、0 直行、1 右轉
        public Vector2[] path;         // 路口內的路線（xz）；null = 不知道，當成跟所有方向都衝突
        public float halfWidth = 1f;   // 車寬的一半（兩輪車窄，可以和汽車並排）
        public float roadHalfWidth;    // 來的那條路的半路寬（判斷幹道／多線道）
        public Vector3 inDir;          // 進路口的行進方向
    }

    public const float RotateAfter = 4f;      // 等超過這麼久就輪流（先到先走）
    public const float MainRoadMargin = 1.5f; // 半路寬差超過這麼多才算幹道 vs 支道

    class Holder { public Movement m; public float time; }
    class Waiter { public Movement m; public float since, seen; public int id; }

    class Junction
    {
        public readonly Dictionary<object, Holder> holders = new Dictionary<object, Holder>();
        public readonly Dictionary<object, Waiter> waiters = new Dictionary<object, Waiter>();
    }
    readonly Junction[] junctions;

    /// <summary>只知道從哪來（舊的呼叫方式）：路線不明，當成跟其他方向都衝突。</summary>
    public bool TryEnter(int node, object who, int approachKey, bool force = false)
    {
        return TryEnter(node, who, new Movement { approach = approachKey, inDir = ApproachDir(approachKey) }, force);
    }

    /// <summary>無號誌路口：路線沒跟路口裡的車交叉、也沒有路權比自己大的車在等，就可以進。force = 直接進（緊急車輛、等太久）。</summary>
    public bool TryEnter(int node, object who, Movement m, bool force = false)
    {
        return Admit(node, who, m, force, false);
    }

    /// <summary>紅綠燈路口（呼叫前已確認是綠燈或來不及停的黃燈）：上一組時相的車還在路口裡就先等；同一組裡一樣看路線交叉和路權（左轉讓對向直行）。</summary>
    public bool TryEnterSignal(int node, object who, Movement m)
    {
        return Admit(node, who, m, false, true);
    }

    bool Admit(int node, object who, Movement m, bool force, bool signal)
    {
        var j = junctions[node];
        Purge(j);
        float now = Time.time;
        Holder self;
        if (j.holders.TryGetValue(who, out self)) { self.time = now; return true; }

        if (!force)
        {
            int myGroup = signal ? TrafficSignals.GroupOf(node, m.approach) : 0;
            foreach (var kv in j.holders)
            {
                var h = kv.Value.m;
                if (signal && TrafficSignals.GroupOf(node, h.approach) != myGroup) { Queue(j, who, m, now); return false; }
                if (Conflicts(m, h)) { Queue(j, who, m, now); return false; }
            }
            var me = Queue(j, who, m, now);
            foreach (var kv in j.waiters)
            {
                if (ReferenceEquals(kv.Key, who)) continue;
                var w = kv.Value;
                if (now - w.seen > 0.4f) continue;
                if (signal && TrafficSignals.GroupOf(node, w.m.approach) != myGroup) continue;   // 那邊是紅燈
                if (!Conflicts(m, w.m)) continue;
                if (Before(w, me, now)) return false;
            }
        }
        j.waiters.Remove(who);
        j.holders[who] = new Holder { m = m, time = now };
        return true;
    }

    static int waiterIds;
    static Waiter Queue(Junction j, object who, Movement m, float now)
    {
        Waiter w;
        if (!j.waiters.TryGetValue(who, out w)) j.waiters[who] = w = new Waiter { since = now, id = ++waiterIds };
        w.m = m;
        w.seen = now;
        return w;
    }

    /// <summary>a 是否應該比 b 先走（對任兩台車結果一定是一先一後，不會互讓）。</summary>
    static bool Before(Waiter a, Waiter b, float now)
    {
        // 壅塞時輪流：有人等久了就先到先走
        if (now - a.since > RotateAfter || now - b.since > RotateAfter)
        {
            if (!Mathf.Approximately(a.since, b.since)) return a.since < b.since;
            return a.id < b.id;
        }
        // 1. 幹道／多線道先
        float dw = a.m.roadHalfWidth - b.m.roadHalfWidth;
        if (dw > MainRoadMargin) return true;
        if (dw < -MainRoadMargin) return false;
        // 2. 直行先於轉彎
        bool aStraight = a.m.turn == 0, bStraight = b.m.turn == 0;
        if (aStraight != bStraight) return aStraight;
        // 3. 左方車讓右方車：b 從 a 的右邊來（b 的行進方向是 a 往左轉 90°）→ b 先
        float ang = Vector3.SignedAngle(a.m.inDir, b.m.inDir, Vector3.up);
        if (ang < -45f && ang > -135f) return false;
        if (ang > 45f && ang < 135f) return true;
        // 4. 都一樣：先到先走
        if (!Mathf.Approximately(a.since, b.since)) return a.since < b.since;
        return a.id < b.id;
    }

    static bool Conflicts(Movement a, Movement b)
    {
        if (a.approach >= 0 && a.approach == b.approach) return false;   // 同一條路來的：排隊跟車，交給跟車距離
        if (a.path == null || b.path == null || a.path.Length < 2 || b.path.Length < 2) return true;
        float clear = a.halfWidth + b.halfWidth + 0.5f;
        float clear2 = clear * clear;
        for (int i = 1; i < a.path.Length; i++)
            for (int k = 1; k < b.path.Length; k++)
                if (SegSegDist2(a.path[i - 1], a.path[i], b.path[k - 1], b.path[k]) < clear2) return true;
        return false;
    }

    static float SegSegDist2(Vector2 p1, Vector2 q1, Vector2 p2, Vector2 q2)
    {
        if (SegIntersect(p1, q1, p2, q2)) return 0f;
        return Mathf.Min(Mathf.Min(PtSeg2(p1, p2, q2), PtSeg2(q1, p2, q2)), Mathf.Min(PtSeg2(p2, p1, q1), PtSeg2(q2, p1, q1)));
    }

    static float PtSeg2(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        return (a + ab * t - p).sqrMagnitude;
    }

    static bool SegIntersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float Cross(Vector2 o, Vector2 p, Vector2 q) => (p.x - o.x) * (q.y - o.y) - (p.y - o.y) * (q.x - o.x);
        float d1 = Cross(c, d, a), d2 = Cross(c, d, b), d3 = Cross(a, b, c), d4 = Cross(a, b, d);
        return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
    }

    public void KeepAlive(int node, object who)
    {
        Holder h;
        if (junctions[node].holders.TryGetValue(who, out h)) h.time = Time.time;
    }

    public void Leave(int node, object who)
    {
        var j = junctions[node];
        j.holders.Remove(who);
        j.waiters.Remove(who);
    }

    /// <summary>不在停止線前等了（出口塞住、轉去別的路）：不要再佔著路權讓別人等。</summary>
    public void StopWaiting(int node, object who)
    {
        junctions[node].waiters.Remove(who);
    }

    static readonly List<object> stale = new List<object>();
    static void Purge(Junction j)
    {
        float now = Time.time;
        stale.Clear();
        foreach (var kv in j.holders)
            if (now - kv.Value.time > 3f || (kv.Key is Object o && o == null)) stale.Add(kv.Key);
        foreach (var s in stale) j.holders.Remove(s);
        stale.Clear();
        foreach (var kv in j.waiters)
            if (now - kv.Value.seen > 0.6f || (kv.Key is Object o && o == null)) stale.Add(kv.Key);
        foreach (var s in stale) j.waiters.Remove(s);
    }

    /// <summary>approachKey（路段 × 2 + 是否順向）進路口的行進方向（水平、單位向量）。</summary>
    public Vector3 ApproachDir(int approachKey)
    {
        int e = approachKey >> 1;
        bool fwd = (approachKey & 1) == 1;
        if (e < 0 || e >= data.edges.Count) return Vector3.forward;
        var p = data.edges[e].pts;
        int n = p.Count;
        if (n < 2) return Vector3.forward;
        Vector3 d = fwd ? p[n - 1] - p[Mathf.Max(0, n - 3)] : p[0] - p[Mathf.Min(n - 1, 2)];
        d.y = 0f;
        return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
    }

    /// <summary>approachKey 那條路在路口端的半路寬。</summary>
    public float ApproachHalfWidth(int approachKey)
    {
        int e = approachKey >> 1;
        bool fwd = (approachKey & 1) == 1;
        if (e < 0 || e >= data.edges.Count) return 4f;
        var hw = data.edges[e].hw;
        if (hw == null || hw.Count == 0) return 4f;
        return fwd ? hw[hw.Count - 1] : hw[0];
    }

    // ───────── 到目的地的距離（給「開到某個地方」用） ─────────
    readonly Dictionary<int, float[]> distCache = new Dictionary<int, float[]>();

    public float[] DistancesTo(int goal)
    {
        float[] dist;
        if (distCache.TryGetValue(goal, out dist)) return dist;
        dist = new float[NodeCount];
        for (int i = 0; i < dist.Length; i++) dist[i] = float.MaxValue;
        dist[goal] = 0f;
        var done = new bool[NodeCount];
        for (int it = 0; it < NodeCount; it++)
        {
            int u = -1; float best = float.MaxValue;
            for (int i = 0; i < dist.Length; i++) if (!done[i] && dist[i] < best) { best = dist[i]; u = i; }
            if (u < 0) break;
            done[u] = true;
            foreach (int e in nodeEdges[u])
            {
                int v = Other(e, u);
                float nd = dist[u] + data.edges[e].length;
                if (nd < dist[v]) dist[v] = nd;
            }
        }
        distCache[goal] = dist;
        return dist;
    }

    public int NearestNode(Vector3 p)
    {
        int best = -1; float bd = float.MaxValue;
        for (int i = 0; i < NodeCount; i++)
        {
            float d = Flat(data.nodes[i].p - p);
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }
}

/// <summary>
/// 一台車要走的路線：車道點 + 路口轉彎曲線，一直往前自動延伸（到路口隨機選路，或往目的地走）。
/// 點的編號是絕對編號，舊的點會被丟掉但編號不變。
/// </summary>
public class RoadRoute
{
    public struct Crossing
    {
        public int node;
        public int entry;      // 停止線（進路口前最後一個車道點）
        public int exit;       // 出路口後第一個車道點
        public int approach;   // 從哪條路、哪個方向來
    }

    readonly RoadNetwork net;
    readonly float lateral, halfWidth;
    readonly List<Vector3> pts = new List<Vector3>();
    readonly List<Crossing> crossings = new List<Crossing>();
    int baseIndex;
    int curEdge;
    bool curForward;

    public int goalNode = -1;     // >= 0 時往這個路口走，到了以後再隨機逛
    public int goalEdge = -1;     // >= 0 時往這條路走（救護拖吊車開去事故現場、回車庫用），優先於 goalNode
    public RoadNetwork Network => net;
    public int CurrentEdge => curEdge;

    public RoadRoute(RoadNetwork net, int edge, bool forward, float lateral, float halfWidth)
    {
        this.net = net; this.lateral = lateral; this.halfWidth = halfWidth;
        curEdge = edge; curForward = forward;
        var lane = new List<Vector3>();
        net.AppendLane(lane, edge, forward, lateral, halfWidth);
        foreach (var q in lane) Push(q);
    }

    /// <summary>生成車道點時順便檢查路燈、號誌桿、路牌、圍欄：擋到就把點往路中央推（最多 2.4 公尺）。</summary>
    public static bool ClearanceCheck = true;
    static readonly Collider[] clearBuf = new Collider[8];

    Vector3 Clear(Vector3 q, Vector3 dir)
    {
        float groundY = q.y;
        RaycastHit hit;
        if (Physics.Raycast(q + Vector3.up * 2f, Vector3.down, out hit, 5f, ~0, QueryTriggerInteraction.Ignore)
            && hit.collider.attachedRigidbody == null) groundY = hit.point.y;
        Vector3 half = new Vector3(halfWidth + 0.3f, 0.5f, 1.5f);
        Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);
        Vector3 left = -Vector3.Cross(Vector3.up, dir);   // 靠右行駛：左邊 = 路中央
        Vector3 Base(Vector3 p) { p.y = groundY + 0.95f; return p; }

        if (!Blocked(Base(q), half, rot)) return q;
        for (float s = 0.3f; s <= 2.41f; s += 0.3f)
        {
            if (!Blocked(Base(q + left * s), half, rot)) return q + left * s;
            if (s <= 1.2f && !Blocked(Base(q - left * s), half, rot)) return q - left * s;
        }
        return q;
    }

    static bool Blocked(Vector3 c, Vector3 half, Quaternion rot)
    {
        int n = Physics.OverlapBoxNonAlloc(c, half, clearBuf, rot, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++) if (clearBuf[i].attachedRigidbody == null) return true;
        return false;
    }

    // 加一個點；會往回折的點（彎太急、車道偏移後打結）丟掉，免得車子原地打轉
    int skipped;
    void Push(Vector3 q)
    {
        int n = pts.Count;
        if (n >= 1 && ClearanceCheck)
        {
            Vector3 dir = q - pts[n - 1]; dir.y = 0f;
            if (dir.sqrMagnitude > 0.04f) q = Clear(q, dir.normalized);
        }
        if (n >= 1)
        {
            Vector3 d = q - pts[n - 1]; d.y = 0f;
            if (d.magnitude < 0.5f) return;
            if (n >= 2 && skipped < 3)
            {
                Vector3 pd = pts[n - 1] - pts[n - 2]; pd.y = 0f;
                if (Vector3.Angle(pd, d) > 120f) { skipped++; return; }
            }
        }
        skipped = 0;
        pts.Add(q);
    }

    /// <summary>從某個位置、朝某個方向，接上最近的車道。startIndex = 前方最近的點。</summary>
    public static RoadRoute FromPosition(RoadNetwork net, Vector3 pos, Vector3 heading, float lateral, float halfWidth, out int startIndex)
    {
        startIndex = 0;
        int e; bool fwd; float d;
        if (!net.FindNearest(pos, heading, out e, out fwd, out d)) return null;
        var r = new RoadRoute(net, e, fwd, lateral, halfWidth);
        startIndex = r.FirstAhead(pos, heading);
        return r;
    }

    public int FirstAhead(Vector3 pos, Vector3 heading)
    {
        heading.y = 0f;
        int best = baseIndex; float bd = float.MaxValue;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 v = pts[i] - pos; v.y = 0f;
            if (heading.sqrMagnitude > 1e-6f && Vector3.Dot(v, heading) < 1f) continue;
            if (v.sqrMagnitude < bd) { bd = v.sqrMagnitude; best = baseIndex + i; }
        }
        return best;
    }

    public Vector3 Point(int i)
    {
        int guard = 0;
        while (i - baseIndex >= pts.Count - 1 && guard++ < 8) Extend();
        int k = Mathf.Clamp(i - baseIndex, 0, pts.Count - 1);
        return pts[k];
    }

    /// <summary>丟掉 keepFrom 之前的點（保留幾個給感測用）。</summary>
    public void Trim(int keepFrom)
    {
        int drop = keepFrom - 4 - baseIndex;
        if (drop < 32) return;
        pts.RemoveRange(0, drop);
        baseIndex += drop;
        crossings.RemoveAll(c => c.exit < baseIndex);
    }

    /// <summary>從 index 開始，下一個還沒出去的路口。</summary>
    public bool NextCrossing(int index, out Crossing c)
    {
        foreach (var x in crossings)
            if (x.exit >= index) { c = x; return true; }
        c = default;
        return false;
    }

    void Extend()
    {
        int node = net.EndNode(curEdge, curForward);
        int next = ChooseNext(node);
        bool nextForward = net.Edge(next).a == node;
        if (net.Edge(next).a == net.Edge(next).b) nextForward = !curForward;

        int approach = curEdge * 2 + (curForward ? 1 : 0);
        Vector3 p0 = pts[pts.Count - 1];
        Vector3 d0 = pts.Count >= 2 ? p0 - pts[pts.Count - 2] : (net.Node(node).p - p0);

        var lane = new List<Vector3>();
        net.AppendLane(lane, next, nextForward, lateral, halfWidth);
        Vector3 p1 = lane[0];
        Vector3 d1 = lane.Count >= 2 ? lane[1] - lane[0] : (p1 - net.Node(node).p);
        d0.y = 0; d1.y = 0;
        d0 = d0.sqrMagnitude > 1e-6f ? d0.normalized : Vector3.forward;
        d1 = d1.sqrMagnitude > 1e-6f ? d1.normalized : d0;

        int entry = baseIndex + pts.Count - 1;
        float dist = Vector3.Distance(p0, p1);
        float h = Mathf.Max(1f, dist * 0.4f);
        Vector3 c0 = p0 + d0 * h, c1 = p1 - d1 * h;
        int steps = Mathf.Clamp(Mathf.CeilToInt(dist / 2f), 2, 20);
        for (int s = 1; s < steps; s++)
        {
            float t = s / (float)steps, u = 1f - t;
            Vector3 q = u * u * u * p0 + 3f * u * u * t * c0 + 3f * u * t * t * c1 + t * t * t * p1;
            Push(q);
        }
        int exit = baseIndex + pts.Count;
        foreach (var q in lane) Push(q);
        crossings.Add(new Crossing { node = node, entry = entry, exit = exit, approach = approach });

        curEdge = next;
        curForward = nextForward;
        if (goalNode >= 0 && net.EndNode(curEdge, curForward) == goalNode) { /* 抵達後繼續隨機逛 */ }
    }

    int ChooseNext(int node)
    {
        var options = net.EdgesAt(node);
        if (options.Count == 1) return options[0];   // 死路：只好迴轉

        Vector3 inDir = DirInto(curEdge, curForward);
        float[] goalDist = goalNode >= 0 && goalNode != node ? net.DistancesTo(goalNode) : null;
        float[] ga = null, gb = null;
        if (goalEdge >= 0 && goalEdge < net.EdgeCount)
        {
            ga = net.DistancesTo(net.Edge(goalEdge).a);
            gb = net.DistancesTo(net.Edge(goalEdge).b);
        }

        int best = -1; float bestScore = float.MinValue;
        foreach (int e in options)
        {
            if (e == curEdge && options.Count > 1 && net.Edge(e).a != net.Edge(e).b) continue;
            int far = net.Other(e, node);
            bool fwd = net.Edge(e).a == node;
            Vector3 outDir = DirOutOf(e, fwd);
            float ang = Vector3.Angle(inDir, outDir);
            if (ang > 150f) continue;   // 太急的迴轉不走

            float score;
            if (ga != null) score = e == goalEdge ? 1e9f : -(Mathf.Min(ga[far], gb[far]) + net.Edge(e).length);
            else if (goalDist != null) score = -(goalDist[far] + net.Edge(e).length);
            else
            {
                score = Random.value * (ang < 30f ? 2f : 1f);
                if (net.Degree(far) == 1) score -= 5f;  // 避開死路
            }
            if (score > bestScore) { bestScore = score; best = e; }
        }
        if (best < 0)
        {
            foreach (int e in options) if (e != curEdge) { best = e; break; }
            if (best < 0) best = options[0];
        }
        return best;
    }

    Vector3 DirInto(int e, bool forward)
    {
        var p = net.Edge(e).pts;
        int n = p.Count;
        Vector3 d = forward ? p[n - 1] - p[Mathf.Max(0, n - 3)] : p[0] - p[Mathf.Min(n - 1, 2)];
        d.y = 0f;
        return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
    }

    Vector3 DirOutOf(int e, bool forward)
    {
        var p = net.Edge(e).pts;
        int n = p.Count;
        Vector3 d = forward ? p[Mathf.Min(n - 1, 2)] - p[0] : p[Mathf.Max(0, n - 3)] - p[n - 1];
        d.y = 0f;
        return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
    }
}
