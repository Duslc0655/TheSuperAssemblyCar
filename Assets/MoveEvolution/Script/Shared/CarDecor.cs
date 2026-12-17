using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 車子的外觀（只影響樣子，不影響性能和物理）：車漆顏色＋貼紙。
/// 每一塊主體、薄板自己記（BlockInfo.paint / stickers，存在藍圖的 BlueprintBlock 裡），所以開到城市也一樣。
///   車漆：車廠用刷子一塊一塊塗；方塊整塊換色，美術模型只換名字有 Paint 的材質。
///   貼紙：貼在玩家點的那一面中間（每一面最多一張）。圖案先用 IconKit 的圖示，之後美術畫好再換。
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

    public static void Apply(Dictionary<Vector3Int, GameObject> blocks, float cellSize, Equipment equip = null)
    {
        if (blocks == null) return;
        CarShell.Apply(blocks, cellSize, equip);   // 先換車殼外觀（含配備、每一塊的材質），車漆才會塗到車殼上
        Color? trailCol = null;
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            // 先拿掉舊貼紙
            for (int i = kv.Value.transform.childCount - 1; i >= 0; i--)
            {
                var ch = kv.Value.transform.GetChild(i);
                if (ch.name == StickerName) { ch.SetParent(null); Object.Destroy(ch.gameObject); }
            }
            var info = kv.Value.GetComponent<BlockInfo>();
            if (info == null || info.def == null || !info.def.IsBodyLike) continue;

            int paint = Mathf.Clamp(info.paint, 0, Paints.Length - 1);
            if (paint > 0 && trailCol == null) trailCol = PaintColor(paint);
            var pv = kv.Value.GetComponent<PartVisual>();
            if (pv != null)
            {
                // 果凍、玻璃：塗了車漆也要保留透明度
                Color pc = PaintColor(paint);
                int mt = EquipmentCatalog.ClampMat(info.mat);
                if (mt == 4) pc.a = 0.72f; else if (mt == 5) pc.a = 0.32f;
                if (pv.IsModel) pv.SetPaint(paint > 0 ? pc : (Color?)null);   // 模型：只塗車漆材質
                else pv.SetBase(paint > 0 ? PaintColor(paint) : info.def.color);
            }

            if (info.stickers != null)
                for (int f = 0; f < 6 && f < info.stickers.Length; f++)
                    if (info.stickers[f] > 0 && info.stickers[f] < Stickers.Length) Place(kv.Value, info, f, info.stickers[f], cellSize);
        }

        // 流彩大尾翼：光尾跟著車漆顏色（車上第一個有塗的顏色）
        Color tc = trailCol ?? new Color(0.75f, 0.75f, 0.80f);
        foreach (var kv in blocks)
            if (kv.Value != null)
                foreach (var rt in kv.Value.GetComponentsInChildren<RainbowTrail>(true)) rt.paintColor = tc;
    }

    /// <summary>在這一塊的第 face 面（BlockInfo.FaceDirs）中間貼一張貼紙，朝外。</summary>
    static void Place(GameObject host, BlockInfo info, int face, int sticker, float cellSize)
    {
        var sprite = IconKit.Get(Stickers[sticker]);
        if (sprite == null) return;
        Vector3Int d = BlockInfo.FaceDirs[face];
        Vector3 n = new Vector3(d.x, d.y, d.z);
        Vector3 sz = new Vector3(info.size.x, info.size.y, info.size.z);
        float half = Mathf.Abs(Vector3.Dot(n, sz)) * 0.5f;
        // 這一面的寬、高（另外兩軸）
        float a = d.x != 0 ? sz.y : sz.x;
        float b = d.z != 0 ? sz.y : sz.z;
        var g = new GameObject(StickerName);
        g.transform.SetParent(host.transform, false);
        g.transform.localPosition = n * (half * cellSize + 0.012f);
        // 圖案朝外：sprite 的正面（-Z 看過去）要對著外面；上下兩面用車頭方向當「上」
        g.transform.localRotation = Quaternion.LookRotation(-n, d.y != 0 ? Vector3.forward : Vector3.up);
        float w = Mathf.Max(0.01f, sprite.bounds.size.x);
        g.transform.localScale = Vector3.one * (0.85f * Mathf.Min(a, b) * cellSize / w);
        var sr = g.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = StickerColors[sticker];
    }
}
