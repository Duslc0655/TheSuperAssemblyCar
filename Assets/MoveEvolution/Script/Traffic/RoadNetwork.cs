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
    // 同一時間只讓「同一個方向來的車」進路口；別的方向要在停止線前等。

    class Junction
    {
        public int approach = -1;
        public readonly Dictionary<object, float> holders = new Dictionary<object, float>();
    }
    readonly Junction[] junctions;

    public bool TryEnter(int node, object who, int approachKey, bool force = false)
    {
        var j = junctions[node];
        Purge(j);
        if (j.holders.ContainsKey(who)) { j.holders[who] = Time.time; return true; }
        if (j.holders.Count == 0 || j.approach == approachKey || force)
        {
            if (j.holders.Count == 0) j.approach = approachKey;
            j.holders[who] = Time.time;
            return true;
        }
        return false;
    }

    public void KeepAlive(int node, object who)
    {
        var j = junctions[node];
        if (j.holders.ContainsKey(who)) j.holders[who] = Time.time;
    }

    public void Leave(int node, object who)
    {
        var j = junctions[node];
        j.holders.Remove(who);
        if (j.holders.Count == 0) j.approach = -1;
    }

    static readonly List<object> stale = new List<object>();
    static void Purge(Junction j)
    {
        stale.Clear();
        foreach (var kv in j.holders)
            if (Time.time - kv.Value > 3f || (kv.Key is Object o && o == null)) stale.Add(kv.Key);
        foreach (var s in stale) j.holders.Remove(s);
        if (j.holders.Count == 0) j.approach = -1;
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
