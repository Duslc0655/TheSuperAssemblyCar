using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 車子的外觀（只影響樣子，不影響性能和物理）：車漆顏色＋車身兩側的貼紙。
/// 存在藍圖裡（CarBlueprint.paint / sticker），所以開到城市也一樣。
///   車漆：只塗「主體」方塊；美術模型有自己的顏色，不塗。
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

    public static void Apply(Dictionary<Vector3Int, GameObject> blocks, int paint, int sticker, float cellSize)
    {
        if (blocks == null) return;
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
            if (info == null || info.def == null || info.def.type != PartType.Body) continue;
            bodies.Add(kv.Key);

            var pv = kv.Value.GetComponent<PartVisual>();
            if (pv != null && !pv.IsModel) pv.SetBase(paint > 0 ? PaintColor(paint) : info.def.color);
        }

        if (sticker <= 0 || sticker >= Stickers.Length || bodies.Count == 0) return;
        int minX = int.MaxValue, maxX = int.MinValue;
        foreach (var c in bodies) { minX = Mathf.Min(minX, c.x); maxX = Mathf.Max(maxX, c.x); }
        Place(blocks, bodies, maxX, +1, sticker, cellSize);
        if (minX != maxX) Place(blocks, bodies, minX, -1, sticker, cellSize);
        else Place(blocks, bodies, minX, -1, sticker, cellSize);   // 只有一排：兩面都貼在同一排上
    }

    // 在 x == column 那一排主體裡，挑最靠近中間（前後、上下）的一格，貼在朝外（side）那一面
    static void Place(Dictionary<Vector3Int, GameObject> blocks, List<Vector3Int> bodies, int column, int side, int sticker, float cellSize)
    {
        Vector3 avg = Vector3.zero; int n = 0;
        foreach (var c in bodies) if (c.x == column) { avg += new Vector3(c.x, c.y, c.z); n++; }
        if (n == 0) return;
        avg /= n;
        Vector3Int best = default; float bestD = float.MaxValue;
        foreach (var c in bodies)
        {
            if (c.x != column) continue;
            // 外面還有方塊擋著就不貼這格
            if (blocks.ContainsKey(new Vector3Int(c.x + side, c.y, c.z))) continue;
            float d = (new Vector3(c.x, c.y, c.z) - avg).sqrMagnitude - c.y * 0.01f;   // 一樣近就選高一點的
            if (d < bestD) { bestD = d; best = c; }
        }
        if (bestD == float.MaxValue) return;

        var sprite = IconKit.Get(Stickers[sticker]);
        var go = new GameObject(StickerName);
        go.transform.SetParent(blocks[best].transform, false);
        go.transform.localPosition = new Vector3(side * 0.505f * cellSize, 0f, 0f);
        // 圖案朝外：sprite 的正面（-Z 看過去）要對著車外
        go.transform.localRotation = Quaternion.LookRotation(new Vector3(-side, 0f, 0f), Vector3.up);
        float w = Mathf.Max(0.01f, sprite.bounds.size.x);
        go.transform.localScale = Vector3.one * (1.0f * cellSize / w);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = StickerColors[sticker];
    }
}
