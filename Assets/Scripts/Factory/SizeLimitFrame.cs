using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 組裝時的尺寸紅框：依目前訂單的車型（汽車／機車）限制寬度、高度、長度。
/// 紅框固定在格子中央（左右、前後都以原點置中，從地面往上算）。
///   H：切換「常駐顯示」（預設）／「只在超出時顯示」
/// 紅框外不能放零件（GridBuilder.placeCheck）。預覽方塊在框外時會變紅。
/// 換訂單或讀檔後若有方塊在框外：紅框閃爍、那些方塊變紅，也不能出發實測。
/// 由 FactoryMenu 自動加上。
/// </summary>
public class SizeLimitFrame : MonoBehaviour
{
    public GridBuilder builder;
    public float lineWidth = 0.06f;

    // 預設常駐顯示；H 切換成「只在超出或預覽方塊在框外時出現」；切到城市再回來也記得
    public static bool AlwaysShow = true;

    static readonly Color FrameColor = new Color(0.95f, 0.12f, 0.10f);
    static readonly Color OutTint = new Color(1f, 0.15f, 0.12f);

    public string Status { get; private set; } = "";
    public int OutsideCount { get; private set; }

    Transform frameRoot;
    readonly Transform[] edges = new Transform[12];
    readonly Renderer[] edgeRenderers = new Renderer[12];
    Vector3 lastMin, lastMax;

    readonly Dictionary<GameObject, bool> tinted = new Dictionary<GameObject, bool>();
    GameObject lastGhost;
    Color ghostBase;
    bool ghostRed;
    bool wasActive;

    // ───────── 規則（出發實測的檢查也用這個） ─────────

    // 置中：寬度是偶數時剛好以原點左右對稱（10 格 = -5..4），奇數跟以前一樣
    public static int MinX(SizeLimit lim) { return -(lim.width / 2); }
    public static int MinZ(SizeLimit lim) { return -(lim.length / 2); }

    /// <summary>零件佔的每一格都在框內。</summary>
    public static bool InBounds(Vector3Int anchor, Vector3Int size, SizeLimit lim)
    {
        return InBounds(anchor, lim) && InBounds(anchor + size - Vector3Int.one, lim);
    }

    public static bool InBounds(Vector3Int c, SizeLimit lim)
    {
        int x0 = MinX(lim), z0 = MinZ(lim);
        return c.x >= x0 && c.x < x0 + lim.width
            && c.y >= 0 && c.y < lim.height
            && c.z >= z0 && c.z < z0 + lim.length;
    }

    /// <summary>藍圖有沒有方塊在紅框外。</summary>
    public static bool Check(CarBlueprint bp, CustomerOrder order, out string error)
    {
        error = null;
        if (bp == null || order == null) return true;
        var lim = VehicleClasses.Limit(order.vehicleClass);
        int n = 0;
        foreach (var b in bp.blocks)
        {
            var d = CarLibrary.FindPart(b.part);
            var size = d != null ? d.FootprintFor(b.Rotation) : Vector3Int.one;
            if (!InBounds(b.Anchor, size, lim)) n++;
        }
        if (n == 0) return true;
        error = "有 " + n + " 個方塊超出紅框（" + VehicleClasses.Describe(order.vehicleClass) + "）";
        return false;
    }

    // ───────── 紅框 ─────────

    void Awake()
    {
        frameRoot = new GameObject("SizeLimitFrame").transform;
        frameRoot.SetParent(transform, false);
        for (int i = 0; i < 12; i++)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Edge" + i;
            DestroyImmediate(go.GetComponent<Collider>());   // 不能擋到放零件的射線
            go.transform.SetParent(frameRoot, false);
            var r = go.GetComponent<Renderer>();
            // 一定要自己給 URP 材質：內建方塊的預設材質打包後不支援 URP，會變粉紅色
            r.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "SizeLimitFrame" };
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            edges[i] = go.transform;
            edgeRenderers[i] = r;
        }
        SetFrameColor(FrameColor);
        frameRoot.gameObject.SetActive(false);
    }

    void OnDisable()
    {
        if (frameRoot != null) frameRoot.gameObject.SetActive(false);
        ClearTints();
        Status = "";
    }

    void LateUpdate()
    {
        var order = OrderBook.Current;
        bool active = builder != null && builder.isActiveAndEnabled && !builder.IsTestDriving && order != null;
        if (!active)
        {
            if (wasActive) { frameRoot.gameObject.SetActive(false); ClearTints(); Status = ""; OutsideCount = 0; }
            if (zoneRoot != null) zoneRoot.gameObject.SetActive(false);
            wasActive = false;
            return;
        }
        wasActive = true;

        AlwaysShow = true;   // 紅框常駐顯示，不能關

        var lim = VehicleClasses.Limit(order.vehicleClass);
        float cs = builder.cellSize;
        UpdateZones(cs);

        // 已放的方塊
        int outside = 0, count = 0;
        int minX = int.MaxValue, maxX = int.MinValue, maxY = -1, minZ = int.MaxValue, maxZ = int.MinValue;
        foreach (var kv in builder.Blocks)
        {
            Vector3Int c = kv.Key;
            var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            Vector3Int sz = bi != null ? bi.size : Vector3Int.one;
            bool ok = InBounds(c, sz, lim);
            if (!ok) outside++;
            Tint(kv.Value, !ok);
            count++;
            minX = Mathf.Min(minX, c.x); maxX = Mathf.Max(maxX, c.x + sz.x - 1);
            maxY = Mathf.Max(maxY, c.y + sz.y - 1);
            minZ = Mathf.Min(minZ, c.z); maxZ = Mathf.Max(maxZ, c.z + sz.z - 1);
        }
        if (tinted.Count > count + 32) PruneTints();
        OutsideCount = outside;

        // 預覽方塊
        bool ghostOut = false;
        GameObject g = builder.Ghost;
        if (g != lastGhost)
        {
            lastGhost = g;
            ghostRed = false;
            var gr = g != null ? g.GetComponentInChildren<Renderer>(true) : null;
            if (gr != null) ghostBase = PartVisual.GetColor(gr, 0);
        }
        if (g != null && g.activeSelf)
        {
            ghostOut = !InBounds(builder.GhostAnchor, builder.GhostSize, lim);
        }
        SetGhostRed(g, ghostOut);

        // 紅框大小照訂單
        int x0 = MinX(lim), z0 = MinZ(lim);
        Vector3 mn = new Vector3(x0 * cs, 0.02f, z0 * cs);
        Vector3 mx = new Vector3((x0 + lim.width) * cs, lim.height * cs, (z0 + lim.length) * cs);
        if (mn != lastMin || mx != lastMax) { SetBox(mn, mx); lastMin = mn; lastMax = mx; }

        bool warn = outside > 0 || ghostOut;
        frameRoot.gameObject.SetActive(AlwaysShow || warn);
        if (warn)
        {
            float k = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 9f);
            SetFrameColor(Color.Lerp(FrameColor * 0.5f, new Color(1f, 0.55f, 0.45f), k));
        }
        else SetFrameColor(FrameColor);

        // 給操作指南顯示的文字
        int w = count > 0 ? maxX - minX + 1 : 0;
        int h = maxY + 1;
        int l = count > 0 ? maxZ - minZ + 1 : 0;
        string s = "訂單｜" + order.customer + "　" + VehicleClasses.Describe(order.vehicleClass)
                 + "　（目前 寬 " + w + "、高 " + h + "、長 " + l + "）\n"
                 + "紅框｜常駐顯示";
        if (outside > 0) s += "　<color=#ff7a6e>有 " + outside + " 個方塊超出紅框，不能出發實測</color>";
        else if (ghostOut) s += "　<color=#ff7a6e>紅框外不能放零件</color>";
        Status = s;
    }

    // ───────── 機車載貨區（綠框）─────────

    Transform zoneRoot;
    string lastZoneKey;
    static Material zoneMat;

    void UpdateZones(float cs)
    {
        if (zoneRoot == null) { zoneRoot = new GameObject("CargoZones").transform; zoneRoot.SetParent(transform, false); }
        zoneRoot.gameObject.SetActive(true);
        var ch = builder.CurrentChassis;
        string key = ch != null && ch.cargoZones != null ? ch.id + cs : "";
        if (key == lastZoneKey) return;
        lastZoneKey = key;
        for (int i = zoneRoot.childCount - 1; i >= 0; i--) Destroy(zoneRoot.GetChild(i).gameObject);
        if (key == "") return;
        if (zoneMat == null)
        {
            zoneMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            var g = new Color(0.25f, 0.95f, 0.35f);
            zoneMat.SetColor("_BaseColor", g);
            zoneMat.EnableKeyword("_EMISSION");
            zoneMat.SetColor("_EmissionColor", g * 0.8f);
        }
        float t = lineWidth * 0.6f;
        foreach (var z in ch.CargoZonesWorld())
        {
            Vector3 mn = new Vector3(z.xMin, z.yMin, z.zMin) * cs + Vector3.one * 0.01f;
            Vector3 mx = new Vector3(z.xMax, z.yMax, z.zMax) * cs - Vector3.one * 0.01f;
            Vector3 c = (mn + mx) * 0.5f, s = mx - mn;
            float[] xs = { mn.x, mx.x }, ys = { mn.y, mx.y }, zs = { mn.z, mx.z };
            foreach (float y in ys) foreach (float zz in zs) ZoneEdge(new Vector3(c.x, y, zz), new Vector3(s.x + t, t, t));
            foreach (float x in xs) foreach (float zz in zs) ZoneEdge(new Vector3(x, c.y, zz), new Vector3(t, s.y + t, t));
            foreach (float x in xs) foreach (float y in ys) ZoneEdge(new Vector3(x, y, c.z), new Vector3(t, t, s.z + t));
        }
    }

    void ZoneEdge(Vector3 pos, Vector3 size)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        DestroyImmediate(go.GetComponent<Collider>());   // 不能擋到放零件的射線
        go.name = "ZoneEdge";
        go.transform.SetParent(zoneRoot, false);
        go.transform.position = pos;
        go.transform.localScale = size;
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = zoneMat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    void SetBox(Vector3 mn, Vector3 mx)
    {
        float t = lineWidth;
        Vector3 c = (mn + mx) * 0.5f, s = mx - mn;
        float[] xs = { mn.x, mx.x }, ys = { mn.y, mx.y }, zs = { mn.z, mx.z };
        int k = 0;
        foreach (float y in ys) foreach (float z in zs) Place(k++, new Vector3(c.x, y, z), new Vector3(s.x + t, t, t));
        foreach (float x in xs) foreach (float z in zs) Place(k++, new Vector3(x, c.y, z), new Vector3(t, s.y + t, t));
        foreach (float x in xs) foreach (float y in ys) Place(k++, new Vector3(x, y, c.z), new Vector3(t, t, s.z + t));
    }

    void Place(int i, Vector3 pos, Vector3 size)
    {
        edges[i].position = pos;
        edges[i].localScale = size;
    }

    Color lastFrameColor = new Color(-1, -1, -1);
    void SetFrameColor(Color c)
    {
        if (c == lastFrameColor) return;
        lastFrameColor = c;
        foreach (var r in edgeRenderers)
        {
            if (r == null) continue;   // 切場景時紅框已經被拆掉
            var m = r.material;
            m.color = c;
            if (m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", c * 0.9f);
            }
        }
    }

    // ───────── 變紅 ─────────

    void Tint(GameObject block, bool red)
    {
        if (block == null) return;
        bool cur;
        tinted.TryGetValue(block, out cur);
        if (cur == red) return;
        tinted[block] = red;
        ApplyTint(block, red);
    }

    static void ApplyTint(GameObject block, bool red)
    {
        // 零件記得自己原本的顏色（美術模型有自己的貼圖色），還原時用它
        var pv = block.GetComponent<PartVisual>();
        if (pv != null) { pv.SetTint(red ? (Color?)OutTint : null, 0.7f); return; }

        var info = block.GetComponent<BlockInfo>();
        Color baseC = info != null && info.def != null ? info.def.color : Color.white;
        Color c = red ? Color.Lerp(baseC, OutTint, 0.7f) : baseC;
        foreach (var r in block.GetComponentsInChildren<Renderer>()) PartVisual.SetColor(r, c);
    }

    void ClearTints()
    {
        foreach (var kv in tinted)
            if (kv.Key != null && kv.Value) ApplyTint(kv.Key, false);
        tinted.Clear();
        if (lastGhost != null) SetGhostRed(lastGhost, false);
    }

    void PruneTints()
    {
        var dead = new List<GameObject>();
        foreach (var k in tinted.Keys) if (k == null) dead.Add(k);
        foreach (var k in dead) tinted.Remove(k);
    }

    void SetGhostRed(GameObject g, bool red)
    {
        if (g == null || red == ghostRed) return;
        ghostRed = red;
        // 每個材質槽各自還原（模型有好幾種顏色，不能全部還原成同一色）
        var pv = g.GetComponent<PartVisual>();
        if (pv != null) { pv.SetTint(red ? (Color?)new Color(1f, 0.3f, 0.25f) : null, 1f); return; }
        Color c = red ? new Color(1f, 0.3f, 0.25f) : ghostBase;
        foreach (var r in g.GetComponentsInChildren<Renderer>(true)) PartVisual.SetColor(r, c);
    }
}
