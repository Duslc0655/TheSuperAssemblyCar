using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 自動車殼：玩家照樣用格子自由拼，遊戲依照「主體」方塊之間的關係，自動把外觀換成像車的樣子。
/// 只影響外觀；碰撞、重量、物理完全照舊。由 CarDecor.Apply 呼叫（車廠和城市都會跑）。
///
/// 規則（以一般轎車為準：下層車身＋中層車門／引擎蓋／後車廂＋上層車艙）：
///   - 一格一格畫（主體 2×2×2、薄板 2×2×1 都拆成格）：相連的格子之間不畫縫，露在外面的邊角自動倒角 → 一整片車身
///   - 「車艙」＝比車頭（最前面一排）還高的主體。車艙的側面＝側窗；
///     車艙前面是引擎蓋 → 斜的擋風玻璃；後面是後車廂 → 斜的後窗
///     （整台車一樣高、沒有引擎蓋的話，最上層有東西墊著的主體當車艙，像廂型車）
///   - 車頭：每一欄最上面＝大燈（左右兩邊）／水箱罩（中間），最下面＝保險桿
///   - 車尾：最上面＝尾燈，最下面＝保險桿＋車牌
///   - 車艙正下方那層的側面＝車門（門把）
///   - 輪子凸在車身外面 → 自動加擋泥板；輪子嵌在車身裡就不用
///   - 座椅前面空著、上面沒東西 → 擋風玻璃
/// </summary>
public static class CarShell
{
    public static bool Enabled = true;

    const string ShellName = "Shell";
    const string SeatDecorName = "ShellDecor";
    public const string SideGlassName = "SideGlass";
    const float C = 0.13f;          // 倒角大小（格子比例；半格網格一格 = 0.5 m）
    const float RunFront = 0.95f;   // 擋風玻璃整段往後斜多少格
    const float RunRear = 0.85f;    // 後窗整段往前斜多少格

    static readonly Vector3Int[] Dir =
    {
        new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0),
        new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0),
        new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1),
    };

    static Material paintMat, glassMat, blackMat, headMat, tailMat, chromeMat, basketMat, headOnMat, yellowMat;
    static Equipment eq = new Equipment();   // 這次 Apply 用的配備（外觀）

    static void EnsureMaterials()
    {
        if (paintMat != null) return;
        var body = PartFactory.FindModel(PartType.Body);
        Material src = null;
        if (body != null)
        {
            var r = body.GetComponentInChildren<Renderer>();
            if (r != null) src = r.sharedMaterial;
        }
        if (src == null) src = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        paintMat = new Material(src) { name = "MAT_Shell_Paint" };
        glassMat = Make(src, "MAT_Shell_Glass", new Color(0.22f, 0.27f, 0.32f), 0.95f);
        blackMat = Make(src, "MAT_Shell_Black", new Color(0.15f, 0.15f, 0.16f), 0.40f);
        headMat = Make(src, "MAT_Shell_Headlight", new Color(1f, 0.97f, 0.82f), 0.90f);
        tailMat = Make(src, "MAT_Shell_Taillight", new Color(0.85f, 0.13f, 0.12f), 0.80f);
        chromeMat = Make(src, "MAT_Shell_Chrome", new Color(0.91f, 0.91f, 0.92f), 0.85f);
        headMat.EnableKeyword("_EMISSION");
        headMat.SetColor("_EmissionColor", new Color(0.35f, 0.33f, 0.25f));
        headOnMat = Make(src, "MAT_Shell_HeadlightOn", new Color(1f, 0.98f, 0.85f), 0.95f);   // 裝了大燈：亮起來
        headOnMat.EnableKeyword("_EMISSION");
        headOnMat.SetColor("_EmissionColor", new Color(2.2f, 2.0f, 1.5f));
        basketMat = Make(src, "MAT_Shell_Basket", new Color(0.86f, 0.22f, 0.16f), 0.45f);   // 紅色塑膠菜籃
        yellowMat = Make(src, "MAT_Shell_Yellow", new Color(0.98f, 0.78f, 0.10f), 0.6f);
    }

    static Material Make(Material src, string name, Color c, float smooth)
    {
        var m = new Material(src) { name = name };
        m.color = c;
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        return m;
    }

    static PartType? TypeOf(GameObject g)
    {
        if (g == null) return null;
        var bi = g.GetComponent<BlockInfo>();
        if (bi == null || bi.def == null) return null;
        return bi.def.type;
    }

    static bool IsBody(GameObject g) { return TypeOf(g) == PartType.Body; }
    static bool IsWheel(GameObject g) { var t = TypeOf(g); return t == PartType.Wheel || t == PartType.BigWheel; }

    public static void Apply(Dictionary<Vector3Int, GameObject> blocks, float cellSize, Equipment equip = null)
    {
        if (blocks == null) return;
        eq = equip ?? new Equipment();
        bool on = Enabled && PartFactory.UseModels && !HasTwoWheelChassis(blocks);   // 機車上的主體當貨箱，不畫汽車車殼

        // 清掉上一次的車殼；主體、薄板原本的外觀藏起來（改由車殼畫）
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            var t = kv.Value.transform;
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                var ch = t.GetChild(i);
                if (ch.name == ShellName || ch.name == SeatDecorName)
                {
                    ch.SetParent(null);
                    Object.Destroy(ch.gameObject);
                }
            }
            var vis = t.Find("Visual");
            if (vis != null && (IsBodyLike(kv.Value) || ProceduralBasket(kv.Value))) vis.gameObject.SetActive(!on);   // 載物籃有美術模型就用模型，不換成程式畫的紅籃子
        }
        if (!on) { Recapture(blocks); return; }
        EnsureMaterials();

        // ── 每一格被誰佔住（主體、輪胎 2×2×2，薄板 2×2×1）──
        var occ = new Dictionary<Vector3Int, GameObject>();
        var anchorOf = new Dictionary<GameObject, Vector3Int>();
        var bodies = new HashSet<Vector3Int>();
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            var bi = kv.Value.GetComponent<BlockInfo>();
            Vector3Int size = bi != null ? bi.size : Vector3Int.one;
            anchorOf[kv.Value] = kv.Key;
            bool bl = IsBodyLike(kv.Value);
            foreach (var c in PartDef.Cells(kv.Key, size))
            {
                occ[c] = kv.Value;
                if (bl) bodies.Add(c);
            }
        }
        if (bodies.Count == 0) { Baskets(blocks, occ, cellSize); SeatWindshields(blocks, occ, cellSize); Recapture(blocks); return; }

        // ── 整台車的輪廓 ──
        int maxZ = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
        foreach (var b in bodies) { maxZ = Mathf.Max(maxZ, b.z); minY = Mathf.Min(minY, b.y); maxY = Mathf.Max(maxY, b.y); }
        int hoodTop = int.MinValue;
        foreach (var b in bodies) if (b.z == maxZ) hoodTop = Mathf.Max(hoodTop, b.y);

        var cabin = new HashSet<Vector3Int>();
        foreach (var b in bodies) if (b.y > hoodTop) cabin.Add(b);
        if (cabin.Count == 0 && maxY > minY)   // 沒有引擎蓋（廂型車、整台一樣高）：最上層有墊東西的當車艙
            foreach (var b in bodies) if (b.y == maxY && bodies.Contains(b + Dir[3])) cabin.Add(b);

        var colTop = new Dictionary<Vector2Int, int>();
        var colBottom = new Dictionary<Vector2Int, int>();
        foreach (var b in bodies)
        {
            var k = new Vector2Int(b.x, b.z);
            int v;
            if (!colTop.TryGetValue(k, out v) || b.y > v) colTop[k] = b.y;
            if (!colBottom.TryGetValue(k, out v) || b.y < v) colBottom[k] = b.y;
        }

        // 車頭／車尾燈：每一欄最上面、不是車艙、前面（後面）是空的
        var frontLamp = new HashSet<Vector3Int>();
        var rearLamp = new HashSet<Vector3Int>();
        foreach (var b in bodies)
        {
            if (cabin.Contains(b) || colTop[new Vector2Int(b.x, b.z)] != b.y) continue;
            if (!bodies.Contains(b + Dir[4]) && ClearAhead(occ, b, 1)) frontLamp.Add(b);
            if (!bodies.Contains(b + Dir[5]) && ClearAhead(occ, b, -1)) rearLamp.Add(b);
        }

        // 雨刷只放兩支：車艙寬度的 1/4、3/4 那兩欄
        int cMinX = int.MaxValue, cMaxX = int.MinValue;
        foreach (var b in cabin) { cMinX = Mathf.Min(cMinX, b.x); cMaxX = Mathf.Max(cMaxX, b.x); }
        int wiperA = cMinX + (cMaxX - cMinX + 1) / 4, wiperB = cMaxX - (cMaxX - cMinX + 1) / 4;

        // ── 一格一格畫：每個零件底下一個「Shell」，每一格一個子物件 ──
        var shells = new Dictionary<GameObject, Transform>();
        var cellObj = new Dictionary<Vector3Int, Transform>();
        foreach (var cell in bodies)
        {
            var go = occ[cell];
            Transform shellRoot;
            if (!shells.TryGetValue(go, out shellRoot))
            {
                shellRoot = new GameObject(ShellName).transform;
                shellRoot.SetParent(go.transform, false);
                shellRoot.localScale = Vector3.one * cellSize;
                shells[go] = shellRoot;
            }
            var bi = go.GetComponent<BlockInfo>();
            Vector3Int a = anchorOf[go];
            Vector3 partCenter = new Vector3(a.x + bi.size.x * 0.5f, a.y + bi.size.y * 0.5f, a.z + bi.size.z * 0.5f);
            var shell = new GameObject("C").transform;
            shell.SetParent(shellRoot, false);
            shell.localPosition = new Vector3(cell.x + 0.5f, cell.y + 0.5f, cell.z + 0.5f) - partCenter;
            cellObj[cell] = shell;

            bool[] e = new bool[6];
            for (int d = 0; d < 6; d++) e[d] = !bodies.Contains(cell + Dir[d]);

            bool isCabin = cabin.Contains(cell);
            int fi = 0, fh = 1, ri = 0, rh = 1;
            bool slopeF = isCabin && e[4] && SlopeSegment(cabin, bodies, cell, 4, out fi, out fh);
            bool slopeR = isCabin && e[5] && SlopeSegment(cabin, bodies, cell, 5, out ri, out rh);
            if (!slopeF) { fi = 0; fh = 1; }
            if (!slopeR) { ri = 0; rh = 1; }

            Vector2[] profile = null;
            Mesh mesh;
            if (slopeF || slopeR)
            {
                float zfB = slopeF ? 0.5f - RunFront * fi / fh : 0.5f, zfT = slopeF ? 0.5f - RunFront * (fi + 1) / fh : 0.5f;
                float zbB = slopeR ? -0.5f + RunRear * ri / rh : -0.5f, zbT = slopeR ? -0.5f + RunRear * (ri + 1) / rh : -0.5f;
                mesh = BuildWedge(e, slopeF, slopeR, zfB, zfT, zbB, zbT, out profile);
            }
            else mesh = BuildMesh(e);
            OwnedMesh.Assign(shell.gameObject, mesh);   // 網格跟著物件一起刪，不然每次重畫都會留下舊網格
            shell.gameObject.AddComponent<MeshRenderer>().sharedMaterial = paintMat;

            if (isCabin)
            {
                bool openR = !bodies.Contains(cell + Dir[0]), openL = !bodies.Contains(cell + Dir[1]);
                if (slopeF) SlopeGlass(shell, true, profile, openR, openL, fi, fh, cell.x == wiperA || cell.x == wiperB);
                else if (e[4] && ClearAhead(occ, cell, 1)) FlatWindow(shell, 4);
                if (slopeR) SlopeGlass(shell, false, profile, openR, openL, ri, rh, false);
                else if (e[5] && ClearAhead(occ, cell, -1)) FlatWindow(shell, 5);
                for (int s = 0; s < 2; s++)
                {
                    int side = s == 0 ? 1 : -1;
                    if (!WindowSide(occ, cabin, cell, side)) continue;
                    // 上下前後的格子也是同一片窗 → 那一邊不留框，整片連起來
                    bool up = WindowSide(occ, cabin, cell + Dir[2], side), dn = WindowSide(occ, cabin, cell + Dir[3], side);
                    bool fw = WindowSide(occ, cabin, cell + Dir[4], side), bk = WindowSide(occ, cabin, cell + Dir[5], side);
                    SideWindow(shell, e, profile, side, up, dn, fw, bk);
                }
            }
            else
            {
                int bottom = colBottom[new Vector2Int(cell.x, cell.z)];
                if (frontLamp.Contains(cell)) FrontLamps(shell, RowSide(frontLamp, cell), e);
                if (rearLamp.Contains(cell)) RearLamps(shell, RowSide(rearLamp, cell), e);
                bool frontOpen = e[4] && ClearAhead(occ, cell, 1);
                bool rearOpen = e[5] && ClearAhead(occ, cell, -1);
                if (cell.y == bottom && frontOpen) Bumper(shell, true, e, frontLamp.Contains(cell));
                if (cell.y == bottom && rearOpen)
                {
                    Bumper(shell, false, e, rearLamp.Contains(cell));
                    if (IsRearMiddle(bodies, occ, cell)) Plate(shell, rearLamp.Contains(cell));
                }
                // 車門把手：正上方那一層是車艙、側面朝外；大約每 1 公尺（2 格）一個
                if (HasCabinAbove(cabin, cell) && (cell.z & 1) == 0)
                {
                    if (!occ.ContainsKey(cell + Dir[0]) && SideOuter(occ, cell, 1)) DoorHandle(shell, +1);
                    if (!occ.ContainsKey(cell + Dir[1]) && SideOuter(occ, cell, -1)) DoorHandle(shell, -1);
                }
            }
        }

        Fenders(blocks, occ, bodies, shells, cellSize);
        Baskets(blocks, occ, cellSize);
        EquipmentLooks(bodies, cabin, colTop, frontLamp, cellObj);
        SeatWindshields(blocks, occ, cellSize);
        Recapture(blocks);
    }

    static bool HasTwoWheelChassis(Dictionary<Vector3Int, GameObject> blocks)
    {
        foreach (var kv in blocks)
        {
            var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (bi == null || bi.def == null || bi.def.chassisId == null) continue;
            var c = ChassisCatalog.Find(bi.def.chassisId);
            if (c != null && c.IsTwoWheel) return true;
        }
        return false;
    }

    // 載物籃沒有美術模型時，才用程式畫的紅色塑膠籃（相鄰的會拼成一個大籃子）
    static bool ProceduralBasket(GameObject g)
    {
        if (TypeOf(g) != PartType.CargoBox) return false;
        var pv = g.GetComponent<PartVisual>();
        return pv == null || !pv.IsModel;
    }

    static bool IsBodyLike(GameObject g)
    {
        var bi = g != null ? g.GetComponent<BlockInfo>() : null;
        return bi != null && bi.def != null && bi.def.IsBodyLike;
    }

    // 斜玻璃的那一整段（同一欄往上往下、都是車艙、前面空著）；最下面那格的前下方要是引擎蓋（後車廂）才斜
    // 回傳這格在那一段的第幾格（i）、整段幾格（h）
    static bool SlopeSegment(HashSet<Vector3Int> cabin, HashSet<Vector3Int> bodies, Vector3Int cell, int face, out int i, out int h)
    {
        Vector3Int f = Dir[face];
        int yb = cell.y, yt = cell.y;
        while (true)
        {
            var below = new Vector3Int(cell.x, yb - 1, cell.z);
            if (cabin.Contains(below) && !bodies.Contains(below + f)) yb--; else break;
        }
        while (true)
        {
            var above = new Vector3Int(cell.x, yt + 1, cell.z);
            if (cabin.Contains(above) && !bodies.Contains(above + f)) yt++; else break;
        }
        i = cell.y - yb; h = yt - yb + 1;
        return bodies.Contains(new Vector3Int(cell.x, yb - 1, cell.z) + f);
    }

    // 這格的 side 那一面要不要開側窗：是車艙、外面沒有東西、而且是車子的外側
    static bool WindowSide(Dictionary<Vector3Int, GameObject> occ, HashSet<Vector3Int> cabin, Vector3Int cell, int side)
    {
        if (!cabin.Contains(cell)) return false;
        var outCell = cell + (side > 0 ? Dir[0] : Dir[1]);
        return !occ.ContainsKey(outCell) && SideOuter(occ, cell, side);
    }

    static bool HasCabinAbove(HashSet<Vector3Int> cabin, Vector3Int cell)
    {
        foreach (var c in cabin) if (c.y == cell.y + 1 && c.z == cell.z) return true;
        return false;
    }

    // 同 x、y 往前（dir=+1）或往後：除了輪子之外都沒東西
    static bool ClearAhead(Dictionary<Vector3Int, GameObject> occ, Vector3Int cell, int dir)
    {
        foreach (var kv in occ)
        {
            var c = kv.Key;
            if (c.x != cell.x || c.y != cell.y) continue;
            if ((c.z - cell.z) * dir <= 0) continue;
            if (IsWheel(kv.Value)) continue;
            return false;
        }
        return true;
    }

    // 同 y、z 往 x 那一側（dir）已經沒有任何零件 → 這面是車子的外側
    static bool SideOuter(Dictionary<Vector3Int, GameObject> occ, Vector3Int cell, int dir)
    {
        foreach (var c in occ.Keys)
            if (c.y == cell.y && c.z == cell.z && (c.x - cell.x) * dir > 0) return false;
        return true;
    }

    // 燈的位置：同一層的燈位裡，最左／最右那一格放燈；隔壁那格留車身；中間是水箱罩
    // 回傳：1 = 右燈、-1 = 左燈、2 = 只有一格寬（放兩顆）、0 = 水箱罩、3 = 什麼都不放
    static int RowSide(HashSet<Vector3Int> group, Vector3Int cell)
    {
        int minX = int.MaxValue, maxX = int.MinValue;
        foreach (var b in group) if (b.y == cell.y) { minX = Mathf.Min(minX, b.x); maxX = Mathf.Max(maxX, b.x); }
        if (minX == maxX) return 2;
        if (cell.x == maxX) return 1;
        if (cell.x == minX) return -1;
        if (maxX - minX >= 4 && (cell.x == minX + 1 || cell.x == maxX - 1)) return 3;
        return 0;
    }

    // 車尾最下面那一排的正中間（放車牌）
    static bool IsRearMiddle(HashSet<Vector3Int> bodies, Dictionary<Vector3Int, GameObject> occ, Vector3Int cell)
    {
        int minX = int.MaxValue, maxX = int.MinValue;
        foreach (var b in bodies)
        {
            if (b.y != cell.y || bodies.Contains(b + Dir[5]) || !ClearAhead(occ, b, -1)) continue;
            minX = Mathf.Min(minX, b.x); maxX = Mathf.Max(maxX, b.x);
        }
        return cell.x == Mathf.FloorToInt((minX + maxX) * 0.5f);
    }

    // ─────────────── 網格 ───────────────

    static Mesh BuildMesh(bool[] e) { return BuildBox(e, Vector3.one * 0.5f, C, Vector3.zero); }

    // 車艙的斜面格（擋風玻璃／後窗）：側面是梯形，不倒角。zf/zb = 前後緣在這格底部（B）、頂部（T）的位置
    static Mesh BuildWedge(bool[] e, bool slopeF, bool slopeR, float zfB, float zfT, float zbB, float zbT, out Vector2[] profile)
    {
        // 輪廓（z, y），逆時針（從 +x 看）
        var P = new[] { new Vector2(zbB, -0.5f), new Vector2(zfB, -0.5f), new Vector2(zfT, 0.5f), new Vector2(zbT, 0.5f) };
        profile = P;

        var v = new List<Vector3>();
        var tri = new List<int>();
        System.Func<Vector2, float, Vector3> V = (p, x) => new Vector3(x, p.y, p.x);

        if (e[3]) Quad(v, tri, V(P[0], -0.5f), V(P[1], -0.5f), V(P[1], 0.5f), V(P[0], 0.5f), Vector3.down);
        if (slopeF || e[4]) Quad(v, tri, V(P[1], -0.5f), V(P[2], -0.5f), V(P[2], 0.5f), V(P[1], 0.5f), Normal2(P[1], P[2]));
        if (e[2]) Quad(v, tri, V(P[2], -0.5f), V(P[3], -0.5f), V(P[3], 0.5f), V(P[2], 0.5f), Vector3.up);
        if (slopeR || e[5]) Quad(v, tri, V(P[3], -0.5f), V(P[0], -0.5f), V(P[0], 0.5f), V(P[3], 0.5f), Normal2(P[3], P[0]));
        if (e[0]) Quad(v, tri, V(P[0], 0.5f), V(P[1], 0.5f), V(P[2], 0.5f), V(P[3], 0.5f), Vector3.right);
        if (e[1]) Quad(v, tri, V(P[0], -0.5f), V(P[1], -0.5f), V(P[2], -0.5f), V(P[3], -0.5f), Vector3.left);
        return Finish(v, tri);
    }

    // 凸多邊形每條邊各自往內縮 d[k]（邊 k = 點 k → 點 k+1）
    static Vector2[] InsetEdges(Vector2[] poly, float[] d)
    {
        int n = poly.Length;
        float area = 0f;
        for (int i = 0; i < n; i++) { var a = poly[i]; var b = poly[(i + 1) % n]; area += a.x * b.y - b.x * a.y; }
        float sgn = area >= 0 ? 1f : -1f;
        var outp = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            int ip = (i - 1 + n) % n;
            Vector2 p0 = poly[ip], p1 = poly[i], p2 = poly[(i + 1) % n];
            Vector2 d1 = (p1 - p0).normalized, d2 = (p2 - p1).normalized;
            Vector2 n1 = new Vector2(-d1.y, d1.x) * sgn, n2 = new Vector2(-d2.y, d2.x) * sgn;
            Vector2 a1 = p0 + n1 * d[ip], a2 = p1 + n2 * d[i];
            float den = d1.x * d2.y - d1.y * d2.x;
            if (Mathf.Abs(den) < 1e-5f) outp[i] = p1 + n1 * d[ip];
            else
            {
                float t = ((a2.x - a1.x) * d2.y - (a2.y - a1.y) * d2.x) / den;
                outp[i] = a1 + d1 * t;
            }
        }
        return outp;
    }

    // ─────────────── 裝飾 ───────────────

    const float WinM = 0.08f;    // 窗框寬
    const float BeltM = 0.16f;   // 窗戶下緣離車身的距離（腰線）

    // 側窗：一般格子＝側面平的那一塊（避開倒角）；斜面格＝照梯形輪廓。旁邊也是窗戶的那一邊不留框
    static void SideWindow(Transform shell, bool[] e, Vector2[] wedge, int side, bool up, bool dn, bool fw, bool bk)
    {
        Vector2[] poly;
        float[] d;
        if (wedge != null)
        {
            poly = wedge;   // 邊：0 下、1 前、2 上、3 後
            d = new[] { dn ? 0f : BeltM, fw ? 0f : WinM, up ? 0f : WinM, bk ? 0f : WinM };
        }
        else
        {
            float z0 = -0.5f + (e[5] ? C : 0f), z1 = 0.5f - (e[4] ? C : 0f);
            float y0 = -0.5f + (e[3] ? C : 0f), y1 = 0.5f - (e[2] ? C : 0f);
            poly = new[] { new Vector2(z0, y0), new Vector2(z1, y0), new Vector2(z1, y1), new Vector2(z0, y1) };
            d = new[] { dn ? 0f : BeltM, fw ? 0f : WinM, up ? 0f : WinM, bk ? 0f : WinM };
        }
        var frame = InsetEdges(poly, new[] { 0.01f, 0.01f, 0.01f, 0.01f });
        var glass = InsetEdges(poly, d);
        SidePoly(shell, "SideFrame", blackMat, frame, side * 0.503f, side);
        SidePoly(shell, SideGlassName, glassMat, glass, side * 0.507f, side);
    }

    // 斜面玻璃：鋪滿斜面；整段的最下、最上留一點框；左右是車身邊緣時留框
    static void SlopeGlass(Transform shell, bool front, Vector2[] P, bool openRight, bool openLeft, int i, int h, bool wiperHere)
    {
        Vector2 a = front ? P[1] : P[0], b = front ? P[2] : P[3];   // 下 → 上
        Vector3 A = new Vector3(0f, a.y, a.x), B = new Vector3(0f, b.y, b.x);
        Vector3 nrm = front ? Normal2(P[1], P[2]) : Normal2(P[3], P[0]);
        float xr = openRight ? 0.5f - 0.07f : 0.5f, xl = openLeft ? -0.5f + 0.07f : -0.5f;
        Vector3 lo = Vector3.Lerp(A, B, i == 0 ? 0.12f : 0f), hi = Vector3.Lerp(A, B, i == h - 1 ? 0.9f : 1f);

        var v = new List<Vector3>(); var t = new List<int>();
        Vector3 o1 = nrm * 0.004f;
        Quad(v, t, A + o1 + Vector3.right * -0.5f, A + o1 + Vector3.right * 0.5f, B + o1 + Vector3.right * 0.5f, B + o1 + Vector3.right * -0.5f, nrm);
        var fr = new GameObject("SlopeFrame"); fr.transform.SetParent(shell, false);
        OwnedMesh.Assign(fr, Finish(v, t));
        fr.AddComponent<MeshRenderer>().sharedMaterial = blackMat;

        v = new List<Vector3>(); t = new List<int>();
        Vector3 o2 = nrm * 0.008f;
        Quad(v, t, lo + o2 + Vector3.right * xl, lo + o2 + Vector3.right * xr, hi + o2 + Vector3.right * xr, hi + o2 + Vector3.right * xl, nrm);
        var gl = new GameObject(front ? "Windshield" : "RearWindow"); gl.transform.SetParent(shell, false);
        OwnedMesh.Assign(gl, Finish(v, t));
        gl.AddComponent<MeshRenderer>().sharedMaterial = glassMat;

        // 雨刷：擋風玻璃最下面那一格，貼著玻璃斜放一支黑色雨刷
        if (front && eq.wiper && wiperHere && i == 0)
        {
            Vector3 up = (B - A).normalized;
            Vector3 basePt = Vector3.Lerp(A, B, 0.12f) + nrm * 0.02f;
            var w = Box(shell, "Wiper", blackMat, basePt + up * 0.3f, new Vector3(0.04f, 0.04f, 1.1f));
            w.localRotation = Quaternion.LookRotation(Quaternion.AngleAxis(-35f, nrm) * up, nrm);
        }
    }

    static void DoorHandle(Transform shell, int side)
    {
        Box(shell, "DoorHandle", chromeMat, new Vector3(side * 0.51f, 0.2f, 0f), new Vector3(0.03f, 0.08f, 0.3f));
    }

    // 擋泥板：輪子凸在車身外（同一欄前後都沒有車身）時，在輪子上方加一片弧形車漆擋泥板，
    // 掛在旁邊的車身上（輪子會轉，不能掛在輪子上）
    static void Fenders(Dictionary<Vector3Int, GameObject> blocks, Dictionary<Vector3Int, GameObject> occ, HashSet<Vector3Int> bodies,
                        Dictionary<GameObject, Transform> shells, float cellSize)
    {
        float cx = 0f; foreach (var b in bodies) cx += b.x + 0.5f; cx /= bodies.Count;
        foreach (var kv in blocks)
        {
            if (!IsWheel(kv.Value)) continue;
            var bi = kv.Value.GetComponent<BlockInfo>();
            Vector3Int a = kv.Key, s = bi.size;
            // 前後有車身 → 嵌在車身裡
            bool inset = false;
            for (int x = 0; x < s.x && !inset; x++)
                for (int y = 0; y < s.y && !inset; y++)
                    if (bodies.Contains(new Vector3Int(a.x + x, a.y + y, a.z + s.z)) || bodies.Contains(new Vector3Int(a.x + x, a.y + y, a.z - 1))) inset = true;
            if (inset) continue;
            float wcx = a.x + s.x * 0.5f;
            int inward = wcx > cx ? -1 : 1;
            var hostCell = new Vector3Int(inward > 0 ? a.x + s.x : a.x - 1, a.y, a.z);
            GameObject host;
            if (!occ.TryGetValue(hostCell, out host) || !bodies.Contains(hostCell)) continue;
            Transform hs;
            if (!shells.TryGetValue(host, out hs)) continue;
            Vector3 d = host.transform.InverseTransformPoint(kv.Value.transform.position) / cellSize;   // 輪子中心（格）
            float mul = bi.def.WheelRadiusMul;
            float R = 0.5f * s.y * 1.3f * mul + 0.12f;
            float half = 0.37f * s.x * 0.5f;
            float xin = d.x + inward * half, xout = d.x - inward * (half + 0.15f);
            var g = new GameObject("Fender");
            g.transform.SetParent(hs, false);
            g.transform.localPosition = new Vector3(0f, d.y, d.z);
            OwnedMesh.Assign(g, ArcMesh(Mathf.Min(xin, xout), Mathf.Max(xin, xout), R, 0.12f, 12f, 168f));
            g.AddComponent<MeshRenderer>().sharedMaterial = paintMat;
        }
    }

    // 座椅：前面空著、上面沒東西 → 擋風玻璃
    static void SeatWindshields(Dictionary<Vector3Int, GameObject> blocks, Dictionary<Vector3Int, GameObject> occ, float cellSize)
    {
        foreach (var kv in blocks)
        {
            if (TypeOf(kv.Value) != PartType.Interior) continue;
            var c = kv.Key;
            if (occ.ContainsKey(c + Dir[4]) || occ.ContainsKey(c + Dir[2])) continue;
            var deco = new GameObject(SeatDecorName).transform;
            deco.SetParent(kv.Value.transform, false);
            deco.localScale = Vector3.one * cellSize;
            var holder = new GameObject("Windshield").transform;
            holder.SetParent(deco, false);
            holder.localPosition = new Vector3(0f, -0.15f, 0.42f);
            holder.localEulerAngles = new Vector3(-28f, 0f, 0f);
            Box(holder, "Glass", glassMat, new Vector3(0f, 0.3f, 0f), new Vector3(0.86f, 0.6f, 0.03f));
            Box(holder, "FrameTop", blackMat, new Vector3(0f, 0.61f, 0f), new Vector3(0.9f, 0.04f, 0.05f));
            Box(holder, "FrameL", blackMat, new Vector3(-0.44f, 0.3f, 0f), new Vector3(0.04f, 0.64f, 0.05f));
            Box(holder, "FrameR", blackMat, new Vector3(0.44f, 0.3f, 0f), new Vector3(0.04f, 0.64f, 0.05f));
        }
    }

    // 載物籃：每一格一個籃底；旁邊也是籃子的那一面不畫籃壁 → 相鄰的籃子拼成一個大籃子
    static void Baskets(Dictionary<Vector3Int, GameObject> blocks, Dictionary<Vector3Int, GameObject> occ, float cellSize)
    {
        foreach (var kv in blocks)
        {
            if (!ProceduralBasket(kv.Value)) continue;
            var c = kv.Key;
            var deco = new GameObject(SeatDecorName).transform;
            deco.SetParent(kv.Value.transform, false);
            deco.localScale = Vector3.one * cellSize;
            Box(deco, "BasketFloor", basketMat, new Vector3(0f, -0.46f, 0f), new Vector3(1f, 0.08f, 1f));
            const float H = 0.62f, T = 0.07f, y = -0.46f + H * 0.5f;
            for (int d = 0; d < 6; d++)
            {
                if (d == 2 || d == 3) continue;
                GameObject n;
                if (occ.TryGetValue(c + Dir[d], out n) && ProceduralBasket(n)) continue;   // 隔壁也是籃子：打通
                Vector3 dir = Dir[d];
                bool alongX = d >= 4;   // 前後的壁沿 x 方向
                Vector3 pos = dir * (0.5f - T * 0.5f) + Vector3.up * y;
                Vector3 size = alongX ? new Vector3(1f, H, T) : new Vector3(T, H, 1f);
                Box(deco, "BasketWall", basketMat, pos, size);
                // 籃壁上的格子洞：橫條
                Box(deco, "BasketRim", basketMat, pos + Vector3.up * (H * 0.5f), alongX ? new Vector3(1f, 0.05f, T * 1.6f) : new Vector3(T * 1.6f, 0.05f, 1f));
            }
        }
    }

    // 配備的外觀：尾翼、涉水管、喇叭（大燈、雨刷、保險桿在各自的地方處理）
    static void EquipmentLooks(HashSet<Vector3Int> bodies, HashSet<Vector3Int> cabin, Dictionary<Vector2Int, int> colTop,
                               HashSet<Vector3Int> frontLamp, Dictionary<Vector3Int, Transform> cellObj)
    {
        if (eq.spoiler)
        {
            // 車尾最後一排、最高（不算車艙）的那一層：橫跨整個車寬的尾翼
            int minZ = int.MaxValue;
            foreach (var b in bodies) if (!cabin.Contains(b)) minZ = Mathf.Min(minZ, b.z);
            int topY = int.MinValue, minX = int.MaxValue, maxX = int.MinValue;
            foreach (var b in bodies) if (b.z == minZ && !cabin.Contains(b)) topY = Mathf.Max(topY, b.y);
            foreach (var b in bodies) if (b.z == minZ && b.y == topY) { minX = Mathf.Min(minX, b.x); maxX = Mathf.Max(maxX, b.x); }
            if (topY > int.MinValue)
            {
                int mid = Mathf.FloorToInt((minX + maxX) * 0.5f);
                Transform host;
                if (cellObj.TryGetValue(new Vector3Int(mid, topY, minZ), out host))
                {
                    float w = maxX - minX + 1, cx = (minX + maxX + 1) * 0.5f - (mid + 0.5f);
                    Box(host, "SpoilerWing", blackMat, new Vector3(cx, 0.95f, -0.15f), new Vector3(w * 0.92f, 0.07f, 0.55f), new Vector3(-8f, 0f, 0f));
                    Box(host, "SpoilerPostL", blackMat, new Vector3(cx - w * 0.3f, 0.72f, -0.1f), new Vector3(0.08f, 0.45f, 0.12f));
                    Box(host, "SpoilerPostR", blackMat, new Vector3(cx + w * 0.3f, 0.72f, -0.1f), new Vector3(0.08f, 0.45f, 0.12f));
                }
            }
        }

        if (eq.snorkel)
        {
            // 最前面、最右邊的那一格車艙（沒有車艙就用車頭最右上）：外側立一根黑色進氣管
            Vector3Int best = default; bool found = false;
            foreach (var b in (cabin.Count > 0 ? cabin : bodies))
            {
                if (!found || b.z > best.z || (b.z == best.z && (b.x > best.x || (b.x == best.x && b.y < best.y)))) { best = b; found = true; }
            }
            Transform host;
            if (found && cellObj.TryGetValue(best, out host))
            {
                Box(host, "SnorkelPipe", blackMat, new Vector3(0.62f, 0.3f, 0f), new Vector3(0.14f, 1.8f, 0.14f));
                Box(host, "SnorkelHead", blackMat, new Vector3(0.62f, 1.22f, 0.08f), new Vector3(0.2f, 0.2f, 0.3f));
            }
        }

        if (eq.horn)
        {
            // 車頭水箱罩中間：一個黃色喇叭
            Vector3Int best = default; bool found = false;
            int minX = int.MaxValue, maxX = int.MinValue;
            foreach (var b in frontLamp) { minX = Mathf.Min(minX, b.x); maxX = Mathf.Max(maxX, b.x); }
            int mid = Mathf.FloorToInt((minX + maxX) * 0.5f);
            foreach (var b in frontLamp) if (b.x == mid) { best = b; found = true; }
            Transform host;
            if (found && cellObj.TryGetValue(best, out host))
            {
                var horn = Box(host, "Horn", yellowMat, new Vector3(0f, 0.3f, 0.58f), new Vector3(0.18f, 0.18f, 0.2f));
                Box(host, "HornBell", yellowMat, new Vector3(0f, 0.3f, 0.72f), new Vector3(0.3f, 0.3f, 0.06f));
            }
        }
    }

    // 外觀換過之後，讓 PartVisual 重新抓一次 renderer（車漆、紅框染色才會作用在車殼上）
    static void Recapture(Dictionary<Vector3Int, GameObject> blocks)
    {
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            var pv = kv.Value.GetComponent<PartVisual>();
            if (pv != null) pv.Capture(pv.IsModel);
        }
    }

    /// <summary>車身零件（薄板、長條、小方塊）的外觀：整塊倒角的方塊。size、offset 是格子比例。</summary>
    public static Mesh PieceMesh(Vector3 size, Vector3 offset)
    {
        var e = new bool[] { true, true, true, true, true, true };
        float c = Mathf.Min(0.07f, Mathf.Min(size.x, Mathf.Min(size.y, size.z)) * 0.2f);
        return BuildBox(e, size * 0.5f, c, offset);
    }

    /// <summary>車漆材質（名字含 Paint，車漆會塗）。</summary>
    public static Material PaintMaterial { get { EnsureMaterials(); return paintMat; } }

    static float H(Vector3 h, int axis) { return axis == 0 ? h.x : axis == 1 ? h.y : h.z; }

    // 長方體：h = 半邊長，c = 倒角，center = 中心
    static Mesh BuildBox(bool[] e, Vector3 h, float c, Vector3 center)
    {
        var v = new List<Vector3>();
        var tri = new List<int>();

        for (int n = 0; n < 6; n++)
        {
            if (!e[n]) continue;
            Vector3 N = Dir[n];
            int na = n / 2, ua = (na + 1) % 3, va = (na + 2) % 3;
            var pts = new Vector3[4];
            int k = 0;
            foreach (int su in new[] { -1, 1 })
                foreach (int sv in new[] { -1, 1 })
                {
                    float eu = H(h, ua) - (e[AxisDir(ua, su)] ? c : 0f);
                    float ev = H(h, va) - (e[AxisDir(va, sv)] ? c : 0f);
                    pts[k++] = center + N * H(h, na) + Axis(ua) * su * eu + Axis(va) * sv * ev;
                }
            Quad(v, tri, pts[0], pts[1], pts[3], pts[2], N);
        }

        for (int a = 0; a < 6; a++)
            for (int b = a + 1; b < 6; b++)
            {
                if (a / 2 == b / 2 || !e[a] || !e[b]) continue;
                int w = 3 - a / 2 - b / 2;
                Vector3 A = Dir[a], B = Dir[b], W = Axis(w);
                float ha = H(h, a / 2), hb = H(h, b / 2), hw = H(h, w);
                var p = new Vector3[4];
                int k = 0;
                foreach (int sw in new[] { -1, 1 })
                {
                    float ew = hw - (e[AxisDir(w, sw)] ? c : 0f);
                    p[k++] = center + A * ha + B * (hb - c) + W * sw * ew;
                    p[k++] = center + B * hb + A * (ha - c) + W * sw * ew;
                }
                Quad(v, tri, p[0], p[1], p[3], p[2], (A + B).normalized);
            }

        foreach (int sx in new[] { 0, 1 })
            foreach (int sy in new[] { 2, 3 })
                foreach (int sz in new[] { 4, 5 })
                {
                    if (!e[sx] || !e[sy] || !e[sz]) continue;
                    Vector3 X = Dir[sx], Y = Dir[sy], Z = Dir[sz];
                    Tri(v, tri, center + X * h.x + Y * (h.y - c) + Z * (h.z - c),
                                center + Y * h.y + X * (h.x - c) + Z * (h.z - c),
                                center + Z * h.z + X * (h.x - c) + Y * (h.y - c), (X + Y + Z).normalized);
                }
        return Finish(v, tri);
    }

    // 輪廓邊 a→b（逆時針）往外的法線，轉成 3D（z, y）
    static Vector3 Normal2(Vector2 a, Vector2 b)
    {
        Vector2 d = (b - a).normalized;
        Vector2 n = new Vector2(d.y, -d.x);
        return new Vector3(0f, n.y, n.x);
    }

    static Mesh Finish(List<Vector3> v, List<int> tri)
    {
        var m = new Mesh { name = "CarShell" };
        m.SetVertices(v);
        m.SetTriangles(tri, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static int AxisDir(int axis, int sign) { return axis * 2 + (sign > 0 ? 0 : 1); }
    static Vector3 Axis(int a) { return a == 0 ? Vector3.right : a == 1 ? Vector3.up : Vector3.forward; }

    static void Quad(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
    {
        Tri(v, t, a, b, c, outward);
        Tri(v, t, a, c, d, outward);
    }

    static void Tri(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
    {
        if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f) { var tmp = b; b = c; c = tmp; }
        int i = v.Count;
        v.Add(a); v.Add(b); v.Add(c);
        t.Add(i); t.Add(i + 1); t.Add(i + 2);
    }

    // 平面多邊形（在 x = x0 的平面上，輪廓用 z, y）
    static void SidePoly(Transform parent, string name, Material m, Vector2[] poly, float x0, int side)
    {
        var v = new List<Vector3>();
        var tri = new List<int>();
        Vector3 c = Vector3.zero;
        foreach (var p in poly) c += new Vector3(x0, p.y, p.x);
        c /= poly.Length;
        for (int i = 0; i < poly.Length; i++)
        {
            var a = poly[i]; var b = poly[(i + 1) % poly.Length];
            Tri(v, tri, c, new Vector3(x0, a.y, a.x), new Vector3(x0, b.y, b.x), Vector3.right * side);
        }
        var g = new GameObject(name);
        g.transform.SetParent(parent, false);
        OwnedMesh.Assign(g, Finish(v, tri));
        g.AddComponent<MeshRenderer>().sharedMaterial = m;
    }

    static Transform Box(Transform parent, string name, Material m, Vector3 pos, Vector3 size, Vector3 euler = default)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = name;
        Object.Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localEulerAngles = euler;
        g.transform.localScale = size;
        g.GetComponent<MeshRenderer>().sharedMaterial = m;
        return g.transform;
    }

    // 直立的前／後窗（廂型車那種）
    static void FlatWindow(Transform shell, int face)
    {
        Vector3 N = Dir[face];
        Box(shell, "WindowFrame", blackMat, N * 0.5f + Vector3.up * 0.06f, new Vector3(0.82f, 0.66f, 0.02f));
        Box(shell, "Window", glassMat, N * 0.505f + Vector3.up * 0.06f, new Vector3(0.72f, 0.56f, 0.03f));
    }

    // 車頭燈：side 1 右、-1 左、2 單格、0 中間
    static void FrontLamps(Transform shell, int side, bool[] e)
    {
        if (side == 3) return;   // 燈旁邊那格：留車身
        Vector3 f = Vector3.forward * 0.5f;
        float y = 0.12f;
        if (side == 2)
        {
            Box(shell, "Headlight", eq.lights ? headOnMat : headMat, f + new Vector3(-0.27f, y, 0.01f), new Vector3(0.22f, 0.16f, 0.04f));
            Box(shell, "Headlight", eq.lights ? headOnMat : headMat, f + new Vector3(0.27f, y, 0.01f), new Vector3(0.22f, 0.16f, 0.04f));
            Box(shell, "Grille", blackMat, f + new Vector3(0f, y - 0.04f, 0.005f), new Vector3(0.26f, 0.22f, 0.03f));
        }
        else if (side == 1 || side == -1)
        {
            float edge = side * (e[side > 0 ? 0 : 1] ? 0.5f - C : 0.5f);
            Box(shell, "Headlight", eq.lights ? headOnMat : headMat, f + new Vector3(edge - side * 0.24f, y, 0.01f), new Vector3(0.44f, 0.18f, 0.04f));
            Box(shell, "HeadlightRim", chromeMat, f + new Vector3(edge - side * 0.24f, y, 0.004f), new Vector3(0.5f, 0.24f, 0.03f));
            if (eq.lights) Beam(shell, f + new Vector3(edge - side * 0.24f, y, 0.06f));
        }
        else
        {
            Box(shell, "Grille", blackMat, f + new Vector3(0f, y - 0.04f, 0.005f), new Vector3(1f, 0.26f, 0.03f));
            for (int i = 0; i < 3; i++)
                Box(shell, "GrilleBar", chromeMat, f + new Vector3(0f, y - 0.12f + i * 0.08f, 0.02f), new Vector3(1f, 0.02f, 0.02f));
        }
    }

    // 裝了大燈：真的打光（聚光燈往前、稍微往下）
    static void Beam(Transform shell, Vector3 pos)
    {
        var g = new GameObject("HeadBeam");
        g.transform.SetParent(shell, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);
        var l = g.AddComponent<Light>();
        l.type = LightType.Spot;
        l.range = 16f;
        l.spotAngle = 70f;
        l.intensity = 4f;
        l.color = new Color(1f, 0.95f, 0.8f);
        l.shadows = LightShadows.None;
    }

    static void RearLamps(Transform shell, int side, bool[] e)
    {
        if (side == 3) return;
        Vector3 b = Vector3.back * 0.5f;
        float y = 0.14f;
        if (side == 2)
        {
            Box(shell, "Taillight", tailMat, b + new Vector3(-0.29f, y, -0.01f), new Vector3(0.18f, 0.16f, 0.04f));
            Box(shell, "Taillight", tailMat, b + new Vector3(0.29f, y, -0.01f), new Vector3(0.18f, 0.16f, 0.04f));
        }
        else if (side == 1 || side == -1)
        {
            float edge = side * (e[side > 0 ? 0 : 1] ? 0.5f - C : 0.5f);
            Box(shell, "Taillight", tailMat, b + new Vector3(edge - side * 0.22f, y, -0.01f), new Vector3(0.4f, 0.18f, 0.04f));
        }
        else Box(shell, "TrunkLine", blackMat, b + new Vector3(0f, y + 0.1f, -0.005f), new Vector3(1f, 0.02f, 0.02f));
    }

    // 保險桿：沿著底部一條黑色橫條；這格同時有燈就放低一點
    static void Bumper(Transform shell, bool front, bool[] e, bool hasLamp)
    {
        float l = e[1] ? -0.5f + C : -0.5f, r = e[0] ? 0.5f - C : 0.5f;
        float z = (front ? 1f : -1f) * 0.53f;
        if (eq.bumper)   // 裝了保險桿：粗一點的鍍鉻保險桿
            Box(shell, "Bumper", chromeMat, new Vector3((l + r) * 0.5f, hasLamp ? -0.32f : -0.2f, z * 1.06f), new Vector3(r - l + 0.02f, hasLamp ? 0.18f : 0.28f, 0.16f));
        else
            Box(shell, "Bumper", blackMat, new Vector3((l + r) * 0.5f, hasLamp ? -0.34f : -0.22f, z), new Vector3(r - l, hasLamp ? 0.12f : 0.2f, 0.08f));
    }

    static void Plate(Transform shell, bool hasLamp)
    {
        Box(shell, "Plate", chromeMat, new Vector3(0f, hasLamp ? -0.12f : 0.06f, -0.51f), new Vector3(0.36f, 0.16f, 0.03f));
    }

    // 繞 X 軸的弧形板（中心在原點的 y-z 平面），角度 0° = 車頭方向 (+z)，90° = 正上方
    static Mesh ArcMesh(float xa, float xb, float r, float thick, float a0, float a1)
    {
        var v = new List<Vector3>(); var t = new List<int>();
        int seg = 12;
        System.Func<float, float, float, Vector3> P = (x, rr, deg) => new Vector3(x, Mathf.Sin(deg * Mathf.Deg2Rad) * rr, Mathf.Cos(deg * Mathf.Deg2Rad) * rr);
        for (int i = 0; i < seg; i++)
        {
            float d0 = Mathf.Lerp(a0, a1, i / (float)seg), d1 = Mathf.Lerp(a0, a1, (i + 1) / (float)seg), dm = (d0 + d1) * 0.5f;
            Vector3 outN = P(0, 1, dm);
            float ro = r + thick, ri = r;
            Quad(v, t, P(xa, ro, d0), P(xb, ro, d0), P(xb, ro, d1), P(xa, ro, d1), outN);
            Quad(v, t, P(xa, ri, d0), P(xb, ri, d0), P(xb, ri, d1), P(xa, ri, d1), -outN);
            Quad(v, t, P(xa, ri, d0), P(xa, ro, d0), P(xa, ro, d1), P(xa, ri, d1), Vector3.left);
            Quad(v, t, P(xb, ri, d0), P(xb, ro, d0), P(xb, ro, d1), P(xb, ri, d1), Vector3.right);
        }
        Vector3 e0 = P(0, 1, a0 - 90f), e1 = P(0, 1, a1 + 90f);
        Quad(v, t, P(xa, r, a0), P(xb, r, a0), P(xb, r + thick, a0), P(xa, r + thick, a0), e0);
        Quad(v, t, P(xa, r, a1), P(xb, r, a1), P(xb, r + thick, a1), P(xa, r + thick, a1), e1);
        return Finish(v, t);
    }

}
