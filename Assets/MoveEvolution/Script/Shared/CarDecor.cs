using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 車子的外觀（只影響樣子，不影響性能和物理）：車漆顏色＋車身兩側的貼紙。
/// 存在藍圖裡（CarBlueprint.paint / sticker），所以開到城市也一樣。
///   車漆：只塗「主體」；方塊整塊換色，美術模型只換名字有 Paint 的材質。
///   貼紙：貼在最右邊、最左邊那一排主體的中間，兩側各一張。圖案先用 IconKit 的圖示，之後美術畫好再換。
/// 由車廠組裝畫面（AssemblyHud 的「外觀」分頁）設定，GridBuilder 和 VehicleFactory 會呼叫 Apply。
/// </summary>
public static class CarDecor
{
    // 0 = 原色（零件表的灰色）
    public static readonly Color[] Paints =
    {
        new Color(0.75f, 0.75f, 0.80f),   // 原色
        new Color(0.86f, 0.22f, 0.20f),   // 紅
        new Color(0.96f, 0.56f, 0.16f),   // 橘
        new Color(0.98f, 0.84f, 0.25f),   // 黃
        new Color(0.35f, 0.75f, 0.38f),   // 綠
        new Color(0.25f, 0.52f, 0.90f),   // 藍
        new Color(0.95f, 0.55f, 0.72f),   // 粉
        new Color(0.18f, 0.18f, 0.20f),   // 黑
        new Color(0.96f, 0.96f, 0.94f),   // 白
    };
    public static readonly string[] PaintNames = { "原色", "紅", "橘", "黃", "綠", "藍", "粉", "黑", "白" };

    // 0 = 不貼
    public static readonly UiIcon[] Stickers = { UiIcon.FaceHappy, UiIcon.FaceHappy, UiIcon.Rain, UiIcon.Wind, UiIcon.Flood, UiIcon.Clock, UiIcon.CarFlip };
    public static readonly Color[] StickerColors =
    {
        Color.white,
        new Color(1f, 0.85f, 0.25f),
        IconKit.RainColor,
        IconKit.WindColor,
        IconKit.FloodColor,
        Color.white,
        new Color(1f, 0.55f, 0.20f),
    };
    public static readonly string[] StickerNames = { "不貼", "笑臉", "雨滴", "颱風", "淹水", "時鐘", "翻車" };

    const string StickerName = "Decor_Sticker";

    public static Color PaintColor(int i) { return Paints[Mathf.Clamp(i, 0, Paints.Length - 1)]; }

    public static void Apply(Dictionary<Vector3Int, GameObject> blocks, int paint, int sticker, float cellSize, Equipment equip = null)
    {
        if (blocks == null) return;
        CarShell.Apply(blocks, cellSize, equip);   // 先換車殼外觀（含配備），車漆才會塗到車殼上
        var bodies = new List<Vector3Int>();
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            // 先拿掉舊貼紙
            for (int i = kv.Value.transform.childCount - 1; i >= 0; i--)
            {
                var ch = kv.Value.transform.GetChild(i);
                if (ch.name == StickerName) Object.Destroy(ch.gameObject);
            }
            var info = kv.Value.GetComponent<BlockInfo>();
            if (info == null || info.def == null || !info.def.IsBodyLike) continue;
            if (info.def.type == PartType.Body) bodies.Add(kv.Key);   // 貼紙只貼在完整的主體上

            var pv = kv.Value.GetComponent<PartVisual>();
            if (pv == null) continue;
            // 果凍、玻璃：塗了車漆也要保留透明度
            Color pc = PaintColor(paint);
            int mt = EquipmentCatalog.MatOf(equip);
            if (mt == 4) pc.a = 0.72f; else if (mt == 5) pc.a = 0.32f;
            if (pv.IsModel) pv.SetPaint(paint > 0 ? pc : (Color?)null);   // 模型：只塗車漆材質
            else pv.SetBase(paint > 0 ? PaintColor(paint) : info.def.color);
        }

        // 流彩大尾翼：光尾跟著車漆顏色
        Color trailCol = paint > 0 ? PaintColor(paint) : new Color(0.75f, 0.75f, 0.80f);
        foreach (var kv in blocks)
            if (kv.Value != null)
                foreach (var rt in kv.Value.GetComponentsInChildren<RainbowTrail>(true)) rt.paintColor = trailCol;

        if (sticker <= 0 || sticker >= Stickers.Length || bodies.Count == 0) return;
        // 每一格被誰佔住（主體是 2×2×2）
        var occ = new Dictionary<Vector3Int, GameObject>();
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            var bi = kv.Value.GetComponent<BlockInfo>();
            foreach (var c in PartDef.Cells(kv.Key, bi != null ? bi.size : Vector3Int.one)) occ[c] = kv.Value;
        }
        int minX = int.MaxValue, maxX = int.MinValue;
        foreach (var a in bodies)
        {
            var sz = blocks[a].GetComponent<BlockInfo>().size;
            minX = Mathf.Min(minX, a.x); maxX = Mathf.Max(maxX, a.x + sz.x - 1);
        }
        Place(blocks, occ, bodies, maxX, +1, sticker, cellSize);
        Place(blocks, occ, bodies, minX, -1, sticker, cellSize);
    }

    // 最外面（x == edge）那一排主體裡，挑最靠近中間（前後、上下）的一塊，貼在朝外（side）那一面
    static void Place(Dictionary<Vector3Int, GameObject> blocks, Dictionary<Vector3Int, GameObject> occ, List<Vector3Int> bodies, int edge, int side, int sticker, float cellSize)
    {
        var cand = new List<Vector3Int>();
        Vector3 avg = Vector3.zero;
        foreach (var a in bodies)
        {
            var sz = blocks[a].GetComponent<BlockInfo>().size;
            int outer = side > 0 ? a.x + sz.x - 1 : a.x;
            if (outer != edge) continue;
            // 外面還有零件擋著就不貼
            bool blocked = false;
            for (int y = 0; y < sz.y && !blocked; y++)
                for (int z = 0; z < sz.z && !blocked; z++)
                    if (occ.ContainsKey(new Vector3Int(edge + side, a.y + y, a.z + z))) blocked = true;
            if (blocked) continue;
            cand.Add(a);
            avg += blocks[a].transform.localPosition;
        }
        if (cand.Count == 0) return;
        avg /= cand.Count;
        Vector3Int best = default; float bestD = float.MaxValue;
        foreach (var a in cand)
        {
            var go = blocks[a];
            float d = (go.transform.localPosition - avg).sqrMagnitude - a.y * 0.001f;
            var sh = go.transform.Find("Shell");
            if (sh != null && sh.GetComponentsInChildren<Transform>(true) is Transform[] all)
                foreach (var t in all) if (t.name == CarShell.SideGlassName) { d += 1000f; break; }   // 側面是車窗，優先貼車門
            if (d < bestD) { bestD = d; best = a; }
        }

        var host = blocks[best];
        var bsz = host.GetComponent<BlockInfo>().size;
        var sprite = IconKit.Get(Stickers[sticker]);
        var g = new GameObject(StickerName);
        g.transform.SetParent(host.transform, false);
        g.transform.localPosition = new Vector3(side * (bsz.x * 0.5f + 0.01f) * cellSize, 0f, 0f);
        // 圖案朝外：sprite 的正面（-Z 看過去）要對著車外
        g.transform.localRotation = Quaternion.LookRotation(new Vector3(-side, 0f, 0f), Vector3.up);
        float w = Mathf.Max(0.01f, sprite.bounds.size.x);
        g.transform.localScale = Vector3.one * (0.9f * Mathf.Min(bsz.y, bsz.z) * cellSize / w);
        var sr = g.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = StickerColors[sticker];
    }
}
