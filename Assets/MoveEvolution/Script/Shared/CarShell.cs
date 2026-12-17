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

    static Material paintMat, glassMat, blackMat, headMat, tailMat, chromeMat, basketMat, headOnMat, yellowMat, laserMat, orangeMat, kiteMat;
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
        steelPaint = paintMat;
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
        laserMat = Make(src, "MAT_Shell_Laser", new Color(1f, 0.15f, 0.1f), 0.9f);   // 雷射：發紅光
        laserMat.EnableKeyword("_EMISSION");
        laserMat.SetColor("_EmissionColor", new Color(4f, 0.4f, 0.25f));
        orangeMat = Make(src, "MAT_Shell_Orange", new Color(1f, 0.5f, 0.1f), 0.6f);
        kiteMat = Make(src, "MAT_Shell_Kite", new Color(0.2f, 0.75f, 0.95f), 0.4f);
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
        eq.Upgrade();   // 尾翼／保險桿：新的 wing、guard 跟舊的勾選同步
        bool on = Enabled && PartFactory.UseModels && !HasTwoWheelChassis(blocks);   // 機車上的主體當貨箱，不畫汽車車殼

        // 清掉上一次的車殼；主體、薄板原本的外觀藏起來（改由車殼畫）
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            var t = kv.Value.transform;
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                var ch = t.GetChild(i);
                if (ch.name == ShellName || ch.name == SeatDecorName || ch.name == SolidName)
                {
                    ch.SetParent(null);
                    Object.Destroy(ch.gameObject);
                }
            }
            var vis = t.Find("Visual");
            if (vis != null && (IsBodyLike(kv.Value) || ProceduralBasket(kv.Value))) vis.gameObject.SetActive(!on);   // 載物籃有美術模型就用模型，不換成程式畫的紅籃子
        }
        if (!HasTwoWheelChassis(blocks) && PartFactory.UseModels) Gear(blocks, cellSize);   // 懸吊、方向盤跟著選的配件換
        if (!on) { Recapture(blocks); return; }
        EnsureMaterials();
        paintMat = PaintFor(MostCommonMat(blocks));   // 尾翼等跟車身同色的配件：用車上最多的那種材質；車殼本身照每一塊自己的材質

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
            shell.gameObject.AddComponent<MeshRenderer>().sharedMaterial = PaintFor(MatOfBlock(go));   // 每一塊自己的材質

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
        BoxUVs(blocks);   // 木紋、裝甲板、奈米紋路要有貼圖座標（沒貼圖的材質會跳過）
        Recapture(blocks);
    }

    // ───── 撞散的主體、薄板：車殼只畫外面那幾面（裡面的面拿掉了），掉下來會像空殼 → 換成一顆完整的方塊 ─────
    const string SolidName = "SolidShell";

    /// <summary>把這塊主體／薄板的車殼換成完整的方塊（同樣的車漆、材質）。沒有車殼的零件不動。</summary>
    public static void Solidify(BlockInfo b)
    {
        if (b == null || b.def == null || !b.def.IsBodyLike) return;
        Transform t = b.transform;
        if (t.Find(SolidName) != null) return;
        Material mat = null; Color col = Color.white; bool found = false;
        for (int i = 0; i < t.childCount; i++)
        {
            var ch = t.GetChild(i);
            if (ch.name != ShellName || !ch.gameObject.activeSelf) continue;
            foreach (var r in ch.GetComponentsInChildren<MeshRenderer>())
            {
                var m = r.sharedMaterial;
                if (!found && m != null && m.name.Contains("Paint")) { mat = m; col = PartVisual.GetColor(r, 0); found = true; }
            }
            ch.gameObject.SetActive(false);
        }
        if (!found) return;
        float cs = b.cellSize > 0f ? b.cellSize : 0.5f;
        var g = new GameObject(SolidName);
        g.transform.SetParent(t, false);
        g.transform.localScale = Vector3.one * cs;
        var all = new bool[] { true, true, true, true, true, true };
        var mesh = BuildBox(all, new Vector3(b.size.x, b.size.y, b.size.z) * 0.5f, C, Vector3.zero);
        if (mat.mainTexture != null)
        {
            var v = mesh.vertices; var n = mesh.normals;
            if (n == null || n.Length != v.Length) { mesh.RecalculateNormals(); n = mesh.normals; }
            var uv = new Vector2[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 a = new Vector3(Mathf.Abs(n[i].x), Mathf.Abs(n[i].y), Mathf.Abs(n[i].z));
                uv[i] = a.x >= a.y && a.x >= a.z ? new Vector2(v[i].z, v[i].y) : a.y >= a.z ? new Vector2(v[i].x, v[i].z) : new Vector2(v[i].x, v[i].y);
            }
            mesh.uv = uv;
        }
        OwnedMesh.Assign(g, mesh);
        var mr = g.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        PartVisual.SetColor(mr, 0, col);
    }

    /// <summary>奈米癒合：飛回車上以後換回原本的車殼。</summary>
    public static void Unsolidify(BlockInfo b)
    {
        if (b == null) return;
        Transform t = b.transform;
        var s = t.Find(SolidName);
        if (s == null) return;
        s.SetParent(null);
        Object.Destroy(s.gameObject);
        for (int i = 0; i < t.childCount; i++) if (t.GetChild(i).name == ShellName) t.GetChild(i).gameObject.SetActive(true);
    }

    // ───── 材質（車體 》材質）：車殼的車漆材質換成各種材質的版本（名字都有 Paint，車漆照樣塗得上去）─────
    static Material steelPaint;
    static Material[] matPaints;

    static int MatOfBlock(GameObject g)
    {
        var bi = g != null ? g.GetComponent<BlockInfo>() : null;
        return bi != null ? EquipmentCatalog.ClampMat(bi.mat) : 0;
    }

    static int MostCommonMat(Dictionary<Vector3Int, GameObject> blocks)
    {
        var n = new int[EquipmentCatalog.MatNames.Length];
        foreach (var kv in blocks)
        {
            var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (bi != null && bi.def != null && bi.def.IsBodyLike) n[EquipmentCatalog.ClampMat(bi.mat)]++;
        }
        int best = 0;
        for (int i = 1; i < n.Length; i++) if (n[i] > n[best]) best = i;
        return best;
    }

    static bool IsMatPaint(Material m)
    {
        if (m == steelPaint) return true;
        if (matPaints != null) foreach (var x in matPaints) if (x == m) return true;
        return false;
    }

    static Material PaintFor(int m)
    {
        if (matPaints == null)
        {
            matPaints = new Material[6];
            matPaints[0] = steelPaint;
            matPaints[1] = Variant("MAT_Shell_Paint_Wood", new Color(0.66f, 0.46f, 0.26f), 0.2f, 0f, MatTex(1));
            matPaints[2] = Variant("MAT_Shell_Paint_Armor", new Color(0.40f, 0.45f, 0.33f), 0.3f, 0.55f, MatTex(2));
            var nano = Variant("MAT_Shell_Paint_Nano", new Color(0.62f, 0.68f, 0.74f), 0.75f, 0.6f, MatTex(3));
            nano.EnableKeyword("_EMISSION");
            nano.SetTexture("_EmissionMap", MatTex(4));
            nano.SetColor("_EmissionColor", new Color(0.2f, 1.6f, 1.4f));
            matPaints[3] = nano;
            matPaints[4] = Transparent(Variant("MAT_Shell_Paint_Jelly", new Color(0.45f, 0.92f, 0.55f, 0.72f), 0.95f, 0f, null));
            matPaints[5] = Transparent(Variant("MAT_Shell_Paint_Glass", new Color(0.78f, 0.9f, 1f, 0.32f), 1f, 0f, null));
        }
        return matPaints[Mathf.Clamp(m, 0, matPaints.Length - 1)] ?? steelPaint;
    }

    static Material Variant(string name, Color c, float smooth, float metal, Texture tex)
    {
        var m = new Material(steelPaint) { name = name };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        m.color = c;
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
        if (tex != null) { m.mainTexture = tex; if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex); }
        return m;
    }

    // URP Lit 改成半透明
    static Material Transparent(Material m)
    {
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHATEST_ON");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        return m;
    }

    // 程式畫的貼圖（灰階，車漆顏色乘上去）：1 木紋（橫的木板＋紋路）、2 裝甲板（接縫＋鉚釘）、3 奈米（細格子）、4 奈米發光線
    static Texture2D MatTex(int kind)
    {
        const int N = 128;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "MatTex" + kind };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float v = 1f;
                switch (kind)
                {
                    case 1:
                    {
                        int plank = y / 32; float py = (y % 32) / 32f;
                        float grain = Mathf.Sin((x * 0.09f + plank * 3.1f + Mathf.Sin(y * 0.21f + plank) * 1.6f) * 2.2f);
                        v = 0.78f + 0.12f * grain + 0.06f * Mathf.PerlinNoise(x * 0.05f, y * 0.4f + plank * 7f);
                        if (py < 0.06f || py > 0.94f) v = 0.35f;                         // 木板之間的縫
                        if ((x + plank * 40) % 128 < 3) v = 0.4f;                         // 木板接頭
                        break;
                    }
                    case 2:
                    {
                        int px0 = x % 64, py0 = y % 64;
                        v = 0.85f + 0.08f * Mathf.PerlinNoise(x * 0.08f, y * 0.08f);
                        if (px0 < 3 || py0 < 3) v = 0.35f;                                  // 裝甲板接縫
                        float d = Mathf.Min(Vector2.Distance(new Vector2(px0, py0), new Vector2(10, 10)), Vector2.Distance(new Vector2(px0, py0), new Vector2(54, 10)),
                                            Mathf.Min(Vector2.Distance(new Vector2(px0, py0), new Vector2(10, 54)), Vector2.Distance(new Vector2(px0, py0), new Vector2(54, 54))));
                        if (d < 4f) v = d < 2.5f ? 1f : 0.45f;                              // 鉚釘
                        break;
                    }
                    case 3: v = (x % 32 < 2 || y % 32 < 2) ? 0.7f : 1f; break;
                    case 4: v = (x % 32 < 2 || y % 32 < 2) ? 1f : 0f; break;
                }
                byte b = (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);
                px[y * N + x] = new Color32(b, b, b, 255);
            }
        t.SetPixels32(px);
        t.Apply(true);
        return t;
    }

    // 車殼網格沒有貼圖座標：照面的方向投影（每一格貼一次）
    static void BoxUVs(Dictionary<Vector3Int, GameObject> blocks)
    {
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            foreach (var mr in kv.Value.GetComponentsInChildren<MeshRenderer>(true))
            {
                var sm = mr.sharedMaterial;
                if (sm == null || sm.mainTexture == null || !IsMatPaint(sm) || mr.GetComponent<OwnedMesh>() == null) continue;   // 只改車殼自己的網格（內建方塊網格是共用的，不能改）
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                var mesh = mf.sharedMesh;
                var v = mesh.vertices; var n = mesh.normals;
                if (n == null || n.Length != v.Length) { mesh.RecalculateNormals(); n = mesh.normals; }
                var uv = new Vector2[v.Length];
                for (int i = 0; i < v.Length; i++)
                {
                    Vector3 a = new Vector3(Mathf.Abs(n[i].x), Mathf.Abs(n[i].y), Mathf.Abs(n[i].z));
                    uv[i] = a.x >= a.y && a.x >= a.z ? new Vector2(v[i].z, v[i].y) : a.y >= a.z ? new Vector2(v[i].x, v[i].z) : new Vector2(v[i].x, v[i].y);
                }
                mesh.uv = uv;
            }
        }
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
            g.AddComponent<MeshRenderer>().sharedMaterial = PaintFor(MatOfBlock(host));   // 輪拱跟著那一塊的材質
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
                    if (eq.wing == 1)
                    {
                        // 擾流板：貼在車尾上緣的一小片斜板
                        Box(host, "SpoilerLip", blackMat, new Vector3(cx, 0.56f, -0.38f), new Vector3(w * 0.9f, 0.05f, 0.3f), new Vector3(-14f, 0f, 0f));
                    }
                    else if (eq.wing == 4)
                    {
                        // 風箏：車尾一根短桿，一條線拉到後上方的菱形風箏（會在空中飄）
                        Box(host, "KitePole", blackMat, new Vector3(cx, 0.75f, -0.3f), new Vector3(0.06f, 0.5f, 0.06f));
                        var kite = new GameObject("Kite").transform;
                        kite.SetParent(host, false);
                        kite.localPosition = new Vector3(cx, 4.2f, -3.2f);
                        Box(kite, "KiteSail", kiteMat, Vector3.zero, new Vector3(1.1f, 1.1f, 0.04f), new Vector3(20f, 0f, 45f));
                        Box(kite, "KiteStripe", yellowMat, new Vector3(0f, 0f, -0.03f), new Vector3(1.5f, 0.12f, 0.03f), new Vector3(20f, 0f, 0f));
                        Box(kite, "KiteTail", orangeMat, new Vector3(0f, -1.2f, 0.2f), new Vector3(0.06f, 1.4f, 0.06f), new Vector3(15f, 0f, 0f));
                        kite.gameObject.AddComponent<KiteSway>();
                        Vector3 a = new Vector3(cx, 1f, -0.3f), b = kite.localPosition;
                        Box(host, "KiteLine", blackMat, (a + b) * 0.5f, new Vector3(0.02f, (b - a).magnitude, 0.02f),
                            Quaternion.FromToRotation(Vector3.up, b - a).eulerAngles);
                    }
                    else
                    {
                        // 大尾翼（流彩大尾翼：翼片發光，兩端拖彩虹光尾）
                        var wingMat = eq.wing == 3 ? paintMat : blackMat;   // 流彩大尾翼：跟車身同色
                        Box(host, "SpoilerWing", wingMat, new Vector3(cx, 0.95f, -0.15f), new Vector3(w * 0.92f, 0.07f, 0.55f), new Vector3(-8f, 0f, 0f));
                        Box(host, "SpoilerPostL", blackMat, new Vector3(cx - w * 0.3f, 0.72f, -0.1f), new Vector3(0.08f, 0.45f, 0.12f));
                        Box(host, "SpoilerPostR", blackMat, new Vector3(cx + w * 0.3f, 0.72f, -0.1f), new Vector3(0.08f, 0.45f, 0.12f));
                        if (eq.wing == 3)
                            for (int k = -1; k <= 1; k += 2)
                            {
                                var tip = new GameObject("RainbowTip").transform;
                                tip.SetParent(host, false);
                                tip.localPosition = new Vector3(cx + k * w * 0.44f, 0.95f, -0.4f);
                                var rt = tip.gameObject.AddComponent<RainbowTrail>();
                                rt.width = 0.35f * host.lossyScale.x;
                                rt.colorSource = paintMat;   // 光尾的顏色跟著車漆
                            }
                    }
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

    // ───── 懸吊、方向盤（配件 》懸吊／方向盤）：基底模型裡已經拿掉，改成照選的配件畫 ─────
    // 懸吊：每個輪子內側一支（掛在底座上，不會跟著輪子轉）；方向盤：最前排、最左邊那張椅子的正前方。
    static void Gear(Dictionary<Vector3Int, GameObject> blocks, float cellSize)
    {
        GameObject chassis = null;
        foreach (var kv in blocks)
        {
            var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (bi != null && bi.def != null && bi.def.chassisId != null) { chassis = kv.Value; break; }
        }

        if (chassis != null)
        {
            var model = Resources.Load<GameObject>("GearModels/Susp_" + Mathf.Clamp(eq.suspType, 0, 4));
            if (model != null)
            {
                Transform ct = chassis.transform;
                var holder = new GameObject(SeatDecorName).transform;
                holder.SetParent(ct, false);
                foreach (var kv in blocks)
                {
                    if (!IsWheel(kv.Value)) continue;
                    Vector3 lp = ct.InverseTransformPoint(kv.Value.transform.position);
                    float side = lp.x >= 0f ? 1f : -1f;   // 右輪 +1、左輪 −1
                    var g = Object.Instantiate(model, holder, false);
                    g.name = "Suspension";
                    g.transform.localPosition = new Vector3(lp.x - side * cellSize * 1.2f, lp.y + cellSize * 0.45f, lp.z);
                    float sc = cellSize * 1.15f;
                    g.transform.localScale = new Vector3(side > 0f ? sc : -sc, sc, sc);   // 左邊鏡射：上端都往車內斜
                }
            }
        }

        // 方向盤
        GameObject seat = null; Vector3Int best = default;
        foreach (var kv in blocks)
        {
            if (TypeOf(kv.Value) != PartType.Interior) continue;
            if (seat == null || kv.Key.z > best.z || (kv.Key.z == best.z && kv.Key.x < best.x)) { seat = kv.Value; best = kv.Key; }
        }
        if (seat != null)
        {
            var sm = Resources.Load<GameObject>("GearModels/Steer_" + Mathf.Clamp(eq.wheel, 0, 4));
            if (sm != null)
            {
                var sbi = seat.GetComponent<BlockInfo>();
                float wx = sbi != null && sbi.size.x > 1 ? -(sbi.size.x - 1) * 0.5f * cellSize : 0f;   // 沙發：坐左邊那個位置
                var holder = new GameObject(SeatDecorName).transform;
                holder.SetParent(seat.transform, false);
                var g = Object.Instantiate(sm, holder, false);
                g.name = "SteeringWheel";
                g.transform.localPosition = new Vector3(wx, cellSize * 0.3f, cellSize * 0.85f);
                g.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // 模型的轉向柱朝 -Z：轉過來讓轉向柱插進儀表板、盤面朝駕駛（上緣往前傾）
                g.transform.localScale = Vector3.one * cellSize * 0.5f;
            }
        }
    }

    static Transform Ball(Transform parent, string name, Material m, Vector3 pos, Vector3 size)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        g.name = name;
        Object.Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = size;
        g.GetComponent<Renderer>().sharedMaterial = m;
        return g.transform;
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
        if (front && eq.guard == 3)   // 鏟雪板：車頭一片往前斜的黃色大鏟子
        {
            // 側面看是「ㄈ」字：兩格高的直板，上緣往前伸比較長、下緣往前伸比較短（開口朝前，把東西兜住推開）
            float cx = (l + r) * 0.5f, w = r - l + 0.14f, sz = Mathf.Sign(z);
            float zb = Mathf.Abs(z) + 0.35f;   // 直板離車頭的位置
            Box(shell, "Plow", yellowMat, new Vector3(cx, 0.38f, sz * zb), new Vector3(w, 2f, 0.08f));
            Box(shell, "PlowTop", yellowMat, new Vector3(cx, 1.34f, sz * (zb + 0.33f)), new Vector3(w, 0.08f, 0.66f));      // 上面：長
            Box(shell, "PlowBottom", yellowMat, new Vector3(cx, -0.58f, sz * (zb + 0.17f)), new Vector3(w, 0.08f, 0.34f));  // 下面：短
            Box(shell, "PlowEdge", blackMat, new Vector3(cx, -0.6f, sz * (zb + 0.34f)), new Vector3(w, 0.1f, 0.06f));       // 下緣刀口
            Box(shell, "PlowArm", blackMat, new Vector3(cx, -0.1f, sz * (Mathf.Abs(z) + 0.17f)), new Vector3(0.14f, 0.14f, 0.36f));
            Box(shell, "PlowArmTop", blackMat, new Vector3(cx, 0.8f, sz * (Mathf.Abs(z) + 0.17f)), new Vector3(0.14f, 0.14f, 0.36f));
        }
        else if (front && eq.guard == 4)   // 雷射：一道紅光＋兩端的發射器
        {
            Box(shell, "LaserBeam", laserMat, new Vector3((l + r) * 0.5f, -0.2f, z * 1.12f), new Vector3(r - l + 0.02f, 0.04f, 0.04f));
            Box(shell, "LaserEmitter", blackMat, new Vector3((l + r) * 0.5f, -0.2f, z * 1.04f), new Vector3(0.14f, 0.12f, 0.1f));
        }
        else if (front && eq.guard == 5)   // 橡皮鴨鴨：每一格車頭坐一隻黃色小鴨
        {
            var duck = new GameObject("Duck").transform;
            duck.SetParent(shell, false);
            duck.localPosition = new Vector3((l + r) * 0.5f, -0.28f, z * 1.15f);
            Ball(duck, "DuckBody", yellowMat, Vector3.zero, new Vector3(0.36f, 0.26f, 0.4f));
            Ball(duck, "DuckHead", yellowMat, new Vector3(0f, 0.2f, 0.1f), Vector3.one * 0.22f);
            Box(duck, "DuckBeak", orangeMat, new Vector3(0f, 0.18f, 0.23f), new Vector3(0.12f, 0.04f, 0.1f));
            Ball(duck, "DuckEyeL", blackMat, new Vector3(-0.07f, 0.25f, 0.19f), Vector3.one * 0.04f);
            Ball(duck, "DuckEyeR", blackMat, new Vector3(0.07f, 0.25f, 0.19f), Vector3.one * 0.04f);
        }
        else if (eq.guard == 1)   // 防刮桿：前後多一條薄薄的黑色橡膠條
            Box(shell, "Bumper", blackMat, new Vector3((l + r) * 0.5f, hasLamp ? -0.33f : -0.21f, z * 1.03f), new Vector3(r - l + 0.02f, hasLamp ? 0.14f : 0.24f, 0.12f));
        else if (eq.guard == 2)   // 防撞鋼管：粗一點的鍍鉻保險桿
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
