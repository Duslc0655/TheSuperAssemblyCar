using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// 從城市的道路模型（Road_ 開頭、有 MeshCollider 的物件）自動算出路網：
// 1. 由上往下打射線，把道路面積畫成 1m 格子的地圖
// 2. 把道路「削細」成一條條中心線（骨架化）
// 3. 分叉點 = 路口，中間的線 = 道路，修掉路口裡的小毛刺
// 4. 存成 Assets/MoveEvolution/Resources/RoadNetwork.json，執行時 NPC 讀這個檔開車
// 道路模型改了以後，打開城市場景，從選單「移動演化 > 產生城市路網」重跑一次就好。
public static class RoadNetworkBaker
{
    public const string OutPath = "Assets/MoveEvolution/Resources/RoadNetwork.json";
    const float Cell = 1f;

    [MenuItem("移動演化/產生城市路網（從道路模型）")]
    static void Menu()
    {
        string msg = Bake(true, null);
        Debug.Log("[RoadNetwork] " + msg);
        EditorUtility.DisplayDialog("城市路網", msg, "OK");
    }

    // ───────── 暫存資料 ─────────
    static int W, H, ox, oz;
    static bool[] road;
    static float[] hgt;
    static float[] edt;
    static byte[] skel;

    class GNode { public Vector2 pos; public float r; public bool alive = true; public List<int> edges = new List<int>(); }
    class GEdge { public int a, b; public List<Vector2> pts; public bool alive = true; public float Len() { float l = 0; for (int i = 1; i < pts.Count; i++) l += Vector2.Distance(pts[i - 1], pts[i]); return l; } }
    static List<GNode> nodes;
    static List<GEdge> edges;

    public static string Bake(bool save, string previewPngPath)
    {
        var cols = new List<MeshCollider>();
        foreach (var mc in Object.FindObjectsByType<MeshCollider>(FindObjectsSortMode.None))
            if (mc.enabled && mc.gameObject.activeInHierarchy && mc.gameObject.name.StartsWith("Road_")) cols.Add(mc);
        if (cols.Count == 0) return "場景裡找不到 Road_ 開頭、有 MeshCollider 的道路物件。請先打開城市場景（SampleScene）。";

        Rasterize(cols);
        Close();
        RemoveSmallBlobs(60);
        ComputeEdt();
        Thin();
        BuildGraph();
        Prune();
        var data = Export();

        if (save)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OutPath));
            File.WriteAllText(OutPath, JsonUtility.ToJson(data));
            AssetDatabase.ImportAsset(OutPath);
        }
        if (!string.IsNullOrEmpty(previewPngPath)) WritePreview(data, previewPngPath);

        float total = 0; int dead = 0;
        var deg = new int[data.nodes.Count];
        foreach (var e in data.edges) { total += e.length; deg[e.a]++; deg[e.b]++; }
        foreach (var d in deg) if (d == 1) dead++;
        return "道路物件 " + cols.Count + " 個 → 路口/端點 " + data.nodes.Count + " 個（死路 " + dead + "）、路段 " + data.edges.Count +
               " 條、總長 " + total.ToString("0") + " m" + (save ? "\n已存到 " + OutPath : "");
    }

    // ───────── 1. 道路面積 ─────────
    static void Rasterize(List<MeshCollider> cols)
    {
        Bounds all = cols[0].bounds;
        foreach (var c in cols) all.Encapsulate(c.bounds);
        ox = Mathf.FloorToInt(all.min.x) - 3;
        oz = Mathf.FloorToInt(all.min.z) - 3;
        W = Mathf.CeilToInt(all.size.x / Cell) + 7;
        H = Mathf.CeilToInt(all.size.z / Cell) + 7;
        road = new bool[W * H];
        hgt = new float[W * H];
        var isMedian = new bool[W * H];

        foreach (var c in cols)
        {
            bool median = c.gameObject.name.Contains("Median");
            Bounds b = c.bounds;
            int x0 = Mathf.Max(0, Mathf.FloorToInt((b.min.x - ox) / Cell)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt((b.max.x - ox) / Cell));
            int z0 = Mathf.Max(0, Mathf.FloorToInt((b.min.z - oz) / Cell)), z1 = Mathf.Min(H - 1, Mathf.CeilToInt((b.max.z - oz) / Cell));
            float top = b.max.y + 2f, len = b.size.y + 4f;
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    Vector3 p = new Vector3(ox + (x + 0.5f) * Cell, top, oz + (z + 0.5f) * Cell);
                    RaycastHit hit;
                    if (!c.Raycast(new Ray(p, Vector3.down), out hit, len)) continue;
                    int i = z * W + x;
                    if (!road[i]) { road[i] = true; hgt[i] = hit.point.y; isMedian[i] = median; }
                    else if (!median && (isMedian[i] || hit.point.y < hgt[i])) { hgt[i] = hit.point.y; isMedian[i] = false; }
                }
        }
    }

    // 補掉模型接縫的小縫隙（先膨脹一格再侵蝕一格）
    static void Close()
    {
        var dil = new bool[W * H];
        for (int z = 1; z < H - 1; z++)
            for (int x = 1; x < W - 1; x++)
            {
                bool any = false;
                for (int dz = -1; dz <= 1 && !any; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (road[(z + dz) * W + x + dx]) { any = true; break; }
                dil[z * W + x] = any;
            }
        var ero = new bool[W * H];
        for (int z = 1; z < H - 1; z++)
            for (int x = 1; x < W - 1; x++)
            {
                bool all = true;
                for (int dz = -1; dz <= 1 && all; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (!dil[(z + dz) * W + x + dx]) { all = false; break; }
                ero[z * W + x] = all;
            }
        // 新補上的格子借用鄰居的高度
        for (int z = 1; z < H - 1; z++)
            for (int x = 1; x < W - 1; x++)
            {
                int i = z * W + x;
                if (!ero[i] || road[i]) continue;
                float sum = 0; int n = 0;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int j = (z + dz) * W + x + dx;
                        if (road[j]) { sum += hgt[j]; n++; }
                    }
                if (n > 0) hgt[i] = sum / n;
            }
        for (int i = 0; i < road.Length; i++) road[i] = road[i] || ero[i];
    }

    static void RemoveSmallBlobs(int minCells)
    {
        var seen = new bool[W * H];
        var stack = new Stack<int>();
        var blob = new List<int>();
        for (int s = 0; s < road.Length; s++)
        {
            if (!road[s] || seen[s]) continue;
            blob.Clear();
            stack.Push(s); seen[s] = true;
            while (stack.Count > 0)
            {
                int i = stack.Pop(); blob.Add(i);
                int x = i % W, z = i / W;
                if (x > 0) Visit(i - 1, seen, stack);
                if (x < W - 1) Visit(i + 1, seen, stack);
                if (z > 0) Visit(i - W, seen, stack);
                if (z < H - 1) Visit(i + W, seen, stack);
            }
            if (blob.Count < minCells) foreach (int i in blob) road[i] = false;
        }
    }

    static void Visit(int j, bool[] seen, Stack<int> stack)
    {
        if (road[j] && !seen[j]) { seen[j] = true; stack.Push(j); }
    }

    // 每格離路邊多遠（倒角距離），中心線上的值 ≈ 半路寬
    static void ComputeEdt()
    {
        const float D1 = 1f, D2 = 1.41421f;
        edt = new float[W * H];
        for (int i = 0; i < edt.Length; i++) edt[i] = road[i] ? 1e6f : 0f;
        for (int z = 0; z < H; z++)
            for (int x = 0; x < W; x++)
            {
                int i = z * W + x;
                if (edt[i] == 0) continue;
                float v = edt[i];
                v = Mathf.Min(v, Get(x - 1, z) + D1);
                v = Mathf.Min(v, Get(x, z - 1) + D1);
                v = Mathf.Min(v, Get(x - 1, z - 1) + D2);
                v = Mathf.Min(v, Get(x + 1, z - 1) + D2);
                edt[i] = v;
            }
        for (int z = H - 1; z >= 0; z--)
            for (int x = W - 1; x >= 0; x--)
            {
                int i = z * W + x;
                if (edt[i] == 0) continue;
                float v = edt[i];
                v = Mathf.Min(v, Get(x + 1, z) + D1);
                v = Mathf.Min(v, Get(x, z + 1) + D1);
                v = Mathf.Min(v, Get(x + 1, z + 1) + D2);
                v = Mathf.Min(v, Get(x - 1, z + 1) + D2);
                edt[i] = v;
            }
        for (int i = 0; i < edt.Length; i++) edt[i] *= Cell;
    }

    static float Get(int x, int z) { return (x < 0 || z < 0 || x >= W || z >= H) ? 0f : edt[z * W + x]; }

    // ───────── 2. 骨架化（Zhang-Suen） ─────────
    static readonly int[] NX = { 0, 1, 1, 1, 0, -1, -1, -1 };   // P2..P9，順時針
    static readonly int[] NZ = { -1, -1, 0, 1, 1, 1, 0, -1 };

    static int S(int x, int z) { return (x < 0 || z < 0 || x >= W || z >= H) ? 0 : skel[z * W + x]; }

    static void Thin()
    {
        skel = new byte[W * H];
        for (int i = 0; i < road.Length; i++) skel[i] = (byte)(road[i] ? 1 : 0);
        var del = new List<int>();
        var p = new int[8];
        bool changed = true;
        int guard = 0;
        while (changed && guard++ < 200)
        {
            changed = false;
            for (int step = 0; step < 2; step++)
            {
                del.Clear();
                for (int z = 1; z < H - 1; z++)
                    for (int x = 1; x < W - 1; x++)
                    {
                        if (skel[z * W + x] == 0) continue;
                        int b = 0;
                        for (int k = 0; k < 8; k++) { p[k] = S(x + NX[k], z + NZ[k]); b += p[k]; }
                        if (b < 2 || b > 6) continue;
                        int a = 0;
                        for (int k = 0; k < 8; k++) if (p[k] == 0 && p[(k + 1) % 8] == 1) a++;
                        if (a != 1) continue;
                        // p[0]=P2 p[2]=P4 p[4]=P6 p[6]=P8
                        if (step == 0) { if (p[0] * p[2] * p[4] != 0 || p[2] * p[4] * p[6] != 0) continue; }
                        else { if (p[0] * p[2] * p[6] != 0 || p[0] * p[4] * p[6] != 0) continue; }
                        del.Add(z * W + x);
                    }
                foreach (int i in del) skel[i] = 0;
                if (del.Count > 0) changed = true;
            }
        }
    }

    static int Crossing(int x, int z)
    {
        int a = 0;
        for (int k = 0; k < 8; k++)
            if (S(x + NX[k], z + NZ[k]) == 0 && S(x + NX[(k + 1) % 8], z + NZ[(k + 1) % 8]) == 1) a++;
        return a;
    }

    // ───────── 3. 骨架 → 圖 ─────────
    static Vector2 CellPos(int i) { return new Vector2(ox + (i % W + 0.5f) * Cell, oz + (i / W + 0.5f) * Cell); }

    static void BuildGraph()
    {
        nodes = new List<GNode>();
        edges = new List<GEdge>();

        // 端點（crossing=1）與分叉（crossing>=3）是節點格
        var nodeOf = new int[W * H];
        for (int i = 0; i < nodeOf.Length; i++) nodeOf[i] = -1;
        var nodePix = new List<int>();
        for (int z = 1; z < H - 1; z++)
            for (int x = 1; x < W - 1; x++)
            {
                int i = z * W + x;
                if (skel[i] == 0) continue;
                int cn = Crossing(x, z);
                if (cn != 2) nodePix.Add(i);
            }

        // 3 格內的節點格合併成同一個路口
        var parent = new int[nodePix.Count];
        for (int k = 0; k < parent.Length; k++) parent[k] = k;
        var idxOf = new Dictionary<int, int>();
        for (int k = 0; k < nodePix.Count; k++) idxOf[nodePix[k]] = k;
        for (int k = 0; k < nodePix.Count; k++)
        {
            int x = nodePix[k] % W, z = nodePix[k] / W;
            for (int dz = -3; dz <= 3; dz++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    int xx = x + dx, zz = z + dz;
                    if (xx < 0 || zz < 0 || xx >= W || zz >= H) continue;
                    int j;
                    if (idxOf.TryGetValue(zz * W + xx, out j)) Union(parent, k, j);
                }
        }
        var clusterId = new Dictionary<int, int>();
        var sums = new List<Vector2>(); var counts = new List<int>(); var maxR = new List<float>();
        for (int k = 0; k < nodePix.Count; k++)
        {
            int root = Find(parent, k);
            int cid;
            if (!clusterId.TryGetValue(root, out cid))
            {
                cid = sums.Count; clusterId[root] = cid;
                sums.Add(Vector2.zero); counts.Add(0); maxR.Add(0f);
            }
            sums[cid] += CellPos(nodePix[k]); counts[cid]++;
            maxR[cid] = Mathf.Max(maxR[cid], edt[nodePix[k]]);
            nodeOf[nodePix[k]] = cid;
        }
        for (int c = 0; c < sums.Count; c++)
            nodes.Add(new GNode { pos = sums[c] / counts[c], r = maxR[c] });

        // 沿骨架走，連接節點
        var visited = new bool[W * H];
        foreach (int start in nodePix)
        {
            int sx = start % W, sz = start / W;
            for (int k = 0; k < 8; k++)
            {
                int q = (sz + NZ[k]) * W + sx + NX[k];
                if (skel[q] == 0 || nodeOf[q] >= 0 || visited[q]) continue;
                Trace(start, q, nodeOf, visited);
            }
        }
    }

    static void Trace(int start, int first, int[] nodeOf, bool[] visited)
    {
        int a = nodeOf[start];
        var chain = new List<int> { start };
        int prev = start, cur = first;
        int end = -1;
        for (int guard = 0; guard < 100000; guard++)
        {
            visited[cur] = true;
            chain.Add(cur);
            int x = cur % W, z = cur / W;

            // 碰到節點格就結束（剛出發時不要馬上撞回自己的路口）
            int hitNode = -1;
            for (int k = 0; k < 8; k++)
            {
                int q = (z + NZ[k]) * W + x + NX[k];
                if (q == prev || nodeOf[q] < 0) continue;
                if (nodeOf[q] == a && chain.Count < 6) continue;
                hitNode = q; break;
            }
            if (hitNode >= 0) { chain.Add(hitNode); end = nodeOf[hitNode]; break; }

            // 下一格：先找上下左右，再找斜角
            int next = -1;
            for (int pass = 0; pass < 2 && next < 0; pass++)
                for (int k = pass; k < 8; k += 2)
                {
                    int q = (z + NZ[k]) * W + x + NX[k];
                    if (q == prev || skel[q] == 0 || visited[q] || nodeOf[q] >= 0) continue;
                    next = q; break;
                }
            if (next < 0)
            {
                // 走到頭卻沒有節點：在這裡補一個端點
                nodes.Add(new GNode { pos = CellPos(cur), r = 0f });
                end = nodes.Count - 1;
                break;
            }
            prev = cur; cur = next;
        }
        if (end < 0) return;

        var pts = new List<Vector2>();
        pts.Add(nodes[a].pos);
        for (int i = 1; i < chain.Count - 1; i++) pts.Add(CellPos(chain[i]));
        pts.Add(nodes[end].pos);
        if (end == a)
        {
            // 繞一圈回到同一個路口：從中間切成兩段
            if (pts.Count < 15) return;
            int mid = pts.Count / 2;
            nodes.Add(new GNode { pos = pts[mid], r = 0f });
            int m = nodes.Count - 1;
            AddEdge(a, m, pts.GetRange(0, mid + 1));
            AddEdge(m, a, pts.GetRange(mid, pts.Count - mid));
            return;
        }
        AddEdge(a, end, pts);
    }

    static void AddEdge(int a, int b, List<Vector2> pts)
    {
        var e = new GEdge { a = a, b = b, pts = pts };
        edges.Add(e);
        nodes[a].edges.Add(edges.Count - 1);
        nodes[b].edges.Add(edges.Count - 1);
    }

    static int Find(int[] p, int i) { while (p[i] != i) { p[i] = p[p[i]]; i = p[i]; } return i; }
    static void Union(int[] p, int a, int b) { a = Find(p, a); b = Find(p, b); if (a != b) p[a] = b; }

    // ───────── 修整 ─────────
    static int Degree(int n)
    {
        int d = 0;
        foreach (int e in nodes[n].edges) if (edges[e].alive) d += (edges[e].a == n ? 1 : 0) + (edges[e].b == n ? 1 : 0);
        return d;
    }

    static int Other(GEdge e, int n) { return e.a == n ? e.b : e.a; }

    static void KillEdge(int ei)
    {
        edges[ei].alive = false;
    }

    static void Prune()
    {
        PruneLoop();
        Reconnect();
        PruneLoop();
        KeepBigComponents();
    }

    // 模型接縫太寬時骨架會斷掉，留下假的死路：接到附近、方向對得上的路口
    static void Reconnect()
    {
        for (int n = 0; n < nodes.Count; n++)
        {
            if (!nodes[n].alive || Degree(n) != 1) continue;
            GEdge own = null;
            foreach (int ei in nodes[n].edges) if (edges[ei].alive) { own = edges[ei]; break; }
            if (own == null) continue;
            var pts = own.a == n ? own.pts : Reversed(own.pts);
            Vector2 inward = pts[Mathf.Min(3, pts.Count - 1)] - pts[0];
            Vector2 outward = inward.sqrMagnitude > 1e-4f ? -inward.normalized : Vector2.zero;
            int other = Other(own, n);
            int best = -1; float bestD = 18f;
            for (int m = 0; m < nodes.Count; m++)
            {
                if (m == n || m == other || !nodes[m].alive) continue;
                Vector2 d = nodes[m].pos - nodes[n].pos;
                float dist = d.magnitude;
                if (dist >= bestD || dist < 0.01f) continue;
                if (outward != Vector2.zero && Vector2.Dot(outward, d / dist) < 0f) continue;
                best = m; bestD = dist;
            }
            if (best >= 0) AddEdge(n, best, new List<Vector2> { nodes[n].pos, nodes[best].pos });
        }
    }

    static void PruneLoop()
    {
        for (int iter = 0; iter < 50; iter++)
        {
            bool changed = false;

            // 路口裡的小毛刺：一頭是死路、而且很短
            for (int ei = 0; ei < edges.Count; ei++)
            {
                var e = edges[ei];
                if (!e.alive) continue;
                int da = Degree(e.a), db = Degree(e.b);
                if (da == 1 && db == 1) { if (e.Len() < 25f) { KillEdge(ei); changed = true; } continue; }
                if (da != 1 && db != 1) continue;
                int hub = da == 1 ? e.b : e.a;
                if (e.Len() < nodes[hub].r * 1.4f + 5f) { KillEdge(ei); changed = true; }
            }

            // 兩個路口靠太近：合併成一個
            for (int ei = 0; ei < edges.Count; ei++)
            {
                var e = edges[ei];
                if (!e.alive || e.a == e.b) continue;
                float lim = Mathf.Min(14f, 0.8f * (nodes[e.a].r + nodes[e.b].r));
                if (e.Len() >= lim) continue;
                if (Degree(e.a) < 3 || Degree(e.b) < 3) continue;
                Merge(e.a, e.b);
                KillEdge(ei);
                changed = true;
            }

            // 只連兩條路的節點不是路口：把兩條路接起來
            for (int n = 0; n < nodes.Count; n++)
            {
                if (!nodes[n].alive) continue;
                var live = new List<int>();
                foreach (int ei in nodes[n].edges) if (edges[ei].alive && !live.Contains(ei)) live.Add(ei);
                if (live.Count == 0) { nodes[n].alive = false; continue; }
                if (live.Count != 2) continue;
                var e1 = edges[live[0]]; var e2 = edges[live[1]];
                if (e1.a == e1.b || e2.a == e2.b) continue;
                int p = Other(e1, n), q = Other(e2, n);
                if (p == q) continue;   // 會變成自己連自己，先留著
                var pts = new List<Vector2>(e1.a == n ? Reversed(e1.pts) : e1.pts);   // p → n
                var tail = e2.a == n ? e2.pts : Reversed(e2.pts);                     // n → q
                for (int i = 1; i < tail.Count; i++) pts.Add(tail[i]);
                KillEdge(live[0]); KillEdge(live[1]);
                nodes[n].alive = false;
                AddEdge(p, q, pts);
                changed = true;
            }
            if (!changed) break;
        }
    }

    static void KeepBigComponents()
    {
        // 只留夠大的連通路網
        var comp = new int[nodes.Count];
        for (int i = 0; i < comp.Length; i++) comp[i] = -1;
        var compLen = new List<float>();
        for (int s = 0; s < nodes.Count; s++)
        {
            if (!nodes[s].alive || comp[s] >= 0) continue;
            int id = compLen.Count; compLen.Add(0f);
            var st = new Stack<int>(); st.Push(s); comp[s] = id;
            while (st.Count > 0)
            {
                int n = st.Pop();
                foreach (int ei in nodes[n].edges)
                {
                    var e = edges[ei];
                    if (!e.alive) continue;
                    int o = Other(e, n);
                    if (comp[o] < 0) { comp[o] = id; st.Push(o); compLen[id] += e.Len(); }
                }
            }
        }
        foreach (var e in edges)
            if (e.alive && compLen[comp[e.a]] < 150f) e.alive = false;
        for (int n = 0; n < nodes.Count; n++) if (nodes[n].alive && Degree(n) == 0) nodes[n].alive = false;
    }

    static List<Vector2> Reversed(List<Vector2> l) { var r = new List<Vector2>(l); r.Reverse(); return r; }

    static void Merge(int keep, int gone)
    {
        var k = nodes[keep]; var g = nodes[gone];
        k.pos = (k.pos + g.pos) * 0.5f;
        k.r = Mathf.Max(k.r, g.r, Vector2.Distance(k.pos, g.pos) + Mathf.Min(k.r, g.r));
        foreach (int ei in g.edges)
        {
            var e = edges[ei];
            if (e.a == gone) e.a = keep;
            if (e.b == gone) e.b = keep;
            if (!k.edges.Contains(ei)) k.edges.Add(ei);
        }
        g.edges.Clear();
        g.alive = false;
    }

    // ───────── 4. 輸出 ─────────
    static RoadNetworkData Export()
    {
        var data = new RoadNetworkData { cellSize = Cell };
        var map = new int[nodes.Count];
        for (int n = 0; n < nodes.Count; n++)
        {
            map[n] = -1;
            if (!nodes[n].alive) continue;
            map[n] = data.nodes.Count;
            data.nodes.Add(new RoadNodeData { p = To3(nodes[n].pos), r = nodes[n].r });
        }
        foreach (var e in edges)
        {
            if (!e.alive || e.a == e.b || map[e.a] < 0 || map[e.b] < 0) continue;
            var pts = new List<Vector2>(e.pts);
            pts[0] = nodes[e.a].pos;
            pts[pts.Count - 1] = nodes[e.b].pos;
            pts = Smooth(pts, 3);
            pts = Simplify(pts, 0.35f);
            pts = Resample(pts, 2.5f);
            pts = Smooth(pts, 2);   // 再磨一次，把直角轉角磨圓（半徑約 5m）

            var ed = new RoadEdgeData { a = map[e.a], b = map[e.b] };
            for (int i = 0; i < pts.Count; i++)
            {
                ed.pts.Add(To3(pts[i]));
                ed.hw.Add(HalfWidthAt(pts[i]));
            }
            for (int i = 1; i < ed.pts.Count; i++) ed.length += Vector3.Distance(ed.pts[i - 1], ed.pts[i]);
            data.edges.Add(ed);
        }
        return data;
    }

    static Vector3 To3(Vector2 p) { return new Vector3(p.x, HeightAt(p), p.y); }

    static int IndexAt(Vector2 p)
    {
        int x = Mathf.Clamp(Mathf.FloorToInt((p.x - ox) / Cell), 0, W - 1);
        int z = Mathf.Clamp(Mathf.FloorToInt((p.y - oz) / Cell), 0, H - 1);
        return z * W + x;
    }

    static float HeightAt(Vector2 p)
    {
        int i = IndexAt(p);
        if (road[i]) return hgt[i];
        int x = i % W, z = i / W;
        for (int rr = 1; rr <= 4; rr++)
            for (int dz = -rr; dz <= rr; dz++)
                for (int dx = -rr; dx <= rr; dx++)
                {
                    int xx = x + dx, zz = z + dz;
                    if (xx < 0 || zz < 0 || xx >= W || zz >= H) continue;
                    int j = zz * W + xx;
                    if (road[j]) return hgt[j];
                }
        return 0f;
    }

    static float HalfWidthAt(Vector2 p)
    {
        int i = IndexAt(p);
        int x = i % W, z = i / W;
        float best = 0f;
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int xx = x + dx, zz = z + dz;
                if (xx < 0 || zz < 0 || xx >= W || zz >= H) continue;
                best = Mathf.Max(best, edt[zz * W + xx]);
            }
        return Mathf.Max(1.5f, best);
    }

    static List<Vector2> Smooth(List<Vector2> p, int win)
    {
        if (p.Count < 3) return p;
        var r = new List<Vector2>(p.Count);
        for (int i = 0; i < p.Count; i++)
        {
            if (i == 0 || i == p.Count - 1) { r.Add(p[i]); continue; }
            int w = Mathf.Min(win, Mathf.Min(i, p.Count - 1 - i));
            Vector2 s = Vector2.zero;
            for (int k = -w; k <= w; k++) s += p[i + k];
            r.Add(s / (2 * w + 1));
        }
        return r;
    }

    static List<Vector2> Simplify(List<Vector2> p, float eps)
    {
        if (p.Count < 3) return p;
        var keep = new bool[p.Count];
        keep[0] = keep[p.Count - 1] = true;
        var st = new Stack<Vector2Int>();
        st.Push(new Vector2Int(0, p.Count - 1));
        while (st.Count > 0)
        {
            var s = st.Pop();
            float dmax = 0; int idx = -1;
            for (int i = s.x + 1; i < s.y; i++)
            {
                float d = DistToSeg(p[i], p[s.x], p[s.y]);
                if (d > dmax) { dmax = d; idx = i; }
            }
            if (idx >= 0 && dmax > eps)
            {
                keep[idx] = true;
                st.Push(new Vector2Int(s.x, idx));
                st.Push(new Vector2Int(idx, s.y));
            }
        }
        var r = new List<Vector2>();
        for (int i = 0; i < p.Count; i++) if (keep[i]) r.Add(p[i]);
        return r;
    }

    static float DistToSeg(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        return Vector2.Distance(p, a + ab * t);
    }

    static List<Vector2> Resample(List<Vector2> p, float step)
    {
        float total = 0;
        for (int i = 1; i < p.Count; i++) total += Vector2.Distance(p[i - 1], p[i]);
        int n = Mathf.Max(1, Mathf.RoundToInt(total / step));
        float d = total / n;
        var r = new List<Vector2> { p[0] };
        int seg = 1; float segStart = 0f;
        for (int k = 1; k < n; k++)
        {
            float target = k * d;
            while (seg < p.Count - 1 && segStart + Vector2.Distance(p[seg - 1], p[seg]) < target)
            {
                segStart += Vector2.Distance(p[seg - 1], p[seg]);
                seg++;
            }
            float sl = Vector2.Distance(p[seg - 1], p[seg]);
            float t = sl < 1e-5f ? 0f : (target - segStart) / sl;
            r.Add(Vector2.Lerp(p[seg - 1], p[seg], Mathf.Clamp01(t)));
        }
        r.Add(p[p.Count - 1]);
        return r;
    }

    // ───────── 預覽圖 ─────────
    static void WritePreview(RoadNetworkData data, string path)
    {
        int s = 2;
        var tex = new Texture2D(W * s, H * s, TextureFormat.RGB24, false);
        var px = new Color32[W * s * H * s];
        for (int z = 0; z < H * s; z++)
            for (int x = 0; x < W * s; x++)
            {
                int i = (z / s) * W + x / s;
                px[z * W * s + x] = road[i] ? new Color32(90, 90, 90, 255) : new Color32(20, 30, 20, 255);
            }
        var rnd = new System.Random(3);
        var deg = new int[data.nodes.Count];
        foreach (var e in data.edges) { deg[e.a]++; deg[e.b]++; }
        foreach (var e in data.edges)
        {
            var c = new Color32((byte)rnd.Next(120, 256), (byte)rnd.Next(120, 256), (byte)rnd.Next(60, 200), 255);
            for (int i = 1; i < e.pts.Count; i++) Line(px, W * s, H * s, e.pts[i - 1], e.pts[i], s, c);
        }
        for (int n = 0; n < data.nodes.Count; n++)
        {
            var c = deg[n] == 1 ? new Color32(255, 0, 255, 255) : new Color32(255, 40, 40, 255);
            Disc(px, W * s, H * s, data.nodes[n].p, s, Mathf.Max(2f, data.nodes[n].r), c, true);
        }
        tex.SetPixels32(px);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
    }

    static void Line(Color32[] px, int w, int h, Vector3 a, Vector3 b, int s, Color32 c)
    {
        Vector2 pa = new Vector2((a.x - ox) * s, (a.z - oz) * s), pb = new Vector2((b.x - ox) * s, (b.z - oz) * s);
        int n = Mathf.CeilToInt(Vector2.Distance(pa, pb)) + 1;
        for (int i = 0; i <= n; i++)
        {
            Vector2 p = Vector2.Lerp(pa, pb, i / (float)n);
            for (int dz = 0; dz < 2; dz++)
                for (int dx = 0; dx < 2; dx++)
                {
                    int x = (int)p.x + dx, z = (int)p.y + dz;
                    if (x >= 0 && z >= 0 && x < w && z < h) px[z * w + x] = c;
                }
        }
    }

    static void Disc(Color32[] px, int w, int h, Vector3 center, int s, float r, Color32 c, bool ring)
    {
        float cx = (center.x - ox) * s, cz = (center.z - oz) * s, R = r * s;
        for (int z = (int)(cz - R - 2); z <= (int)(cz + R + 2); z++)
            for (int x = (int)(cx - R - 2); x <= (int)(cx + R + 2); x++)
            {
                if (x < 0 || z < 0 || x >= w || z >= h) continue;
                float d = Mathf.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz));
                if (d <= 3f || (ring && Mathf.Abs(d - R) < 1f)) px[z * w + x] = c;
            }
    }
}
