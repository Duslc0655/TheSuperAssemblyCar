using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public enum UiIcon { Rain, Wind, Flood, Seat, Cargo, FaceHappy, FaceOk, FaceSad, FaceDizzy, Car, CarFlip, Clock }

/// <summary>
/// 執行時用程式畫的單色圖示（白色圖形＋透明背景，用 Image.color 上色），不需要任何圖檔。
/// 怪天鎮的天氣：雨（藍）、風（青）、淹水（土黃）；另外有座椅、貨物、表情、車子、時鐘。
/// 之後美術畫好正式圖示，只要把 Get() 改成讀圖檔就好，其他介面不用動。
/// </summary>
public static class IconKit
{
    const int N = 64;
    static readonly Dictionary<UiIcon, Sprite> cache = new Dictionary<UiIcon, Sprite>();

    public static readonly Color RainColor = new Color(0.30f, 0.55f, 0.95f);
    public static readonly Color WindColor = new Color(0.30f, 0.70f, 0.72f);
    public static readonly Color FloodColor = new Color(0.65f, 0.48f, 0.25f);

    public static Sprite Get(UiIcon icon)
    {
        Sprite s;
        if (!cache.TryGetValue(icon, out s) || s == null)
        {
            s = Build(Shape(icon));
            cache[icon] = s;
        }
        return s;
    }

    /// <summary>在 parent 裡放一個圖示（pos 是圖示中心，相對 anchor）。</summary>
    public static Image Add(Transform parent, UiIcon icon, Color color, Vector2 anchor, Vector2 pos, float size)
    {
        var r = UiKit.NewUI("Icon_" + icon, parent);
        var img = r.gameObject.AddComponent<Image>();
        img.sprite = Get(icon);
        img.color = color;
        img.preserveAspect = true;
        img.raycastTarget = false;
        UiKit.Anchor(r, anchor, new Vector2(0.5f, 0.5f), pos, new Vector2(size, size));
        return img;
    }

    // ───────── 對應表 ─────────

    public static UiIcon ForHazard(HazardKind k)
    {
        switch (Commission.HazardCategory(k))
        {
            case "雨": return UiIcon.Rain;
            case "風": return UiIcon.Wind;
            default: return UiIcon.Flood;
        }
    }

    public static Color HazardColor(HazardKind k)
    {
        switch (Commission.HazardCategory(k))
        {
            case "雨": return RainColor;
            case "風": return WindColor;
            default: return FloodColor;
        }
    }

    /// <summary>舒適度／完整度（0–100）→ 表情。</summary>
    public static UiIcon Face(float pct)
    {
        return pct > 60f ? UiIcon.FaceHappy : pct > 30f ? UiIcon.FaceOk : UiIcon.FaceSad;
    }

    /// <summary>0–100 → 綠／黃／紅。</summary>
    public static Color Level(float pct)
    {
        return pct > 60f ? new Color(0.40f, 0.90f, 0.50f) : pct > 30f ? new Color(1f, 0.80f, 0.30f) : new Color(1f, 0.35f, 0.30f);
    }

    // ───────── 畫圖（距離場：每個像素算到圖形邊緣的距離，邊緣自動反鋸齒） ─────────

    static Sprite Build(Func<Vector2, float> sdf)
    {
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float d = sdf(new Vector2(x + 0.5f, y + 0.5f));
                byte a = (byte)(Mathf.Clamp01(0.5f - d) * 255f);
                px[y * N + x] = new Color32(255, 255, 255, a);
            }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
    }

    static Func<Vector2, float> Shape(UiIcon icon)
    {
        switch (icon)
        {
            case UiIcon.Rain:
                return p => Min(
                    Circle(p, 22, 40, 10), Circle(p, 34, 45, 13), Circle(p, 46, 39, 9), Box(p, 34, 35, 15, 5, 4),
                    Seg(p, 22, 24, 18, 11, 4.5f), Seg(p, 34, 24, 30, 11, 4.5f), Seg(p, 46, 24, 42, 11, 4.5f));
            case UiIcon.Wind:
                return p => Min(
                    Poly(p, 5f, 8, 46, 42, 46, 48, 50, 46, 56, 41, 55),
                    Seg(p, 8, 32, 54, 32, 5f),
                    Poly(p, 5f, 8, 18, 36, 18, 42, 14, 40, 9, 35, 10));
            case UiIcon.Flood:
                return p => Min(Wave(p, 18f), Wave(p, 31f), Wave(p, 44f));
            case UiIcon.Seat:
                return p => Min(Box(p, 22, 38, 5, 16, 2.5f), Box(p, 34, 24, 16, 4.5f, 2.5f),
                                Seg(p, 22, 20, 20, 8, 4f), Seg(p, 46, 20, 48, 8, 4f));
            case UiIcon.Cargo:
                return p => Min(Mathf.Abs(Box(p, 32, 30, 20, 16, 3)) - 2.5f, Seg(p, 12, 38, 52, 38, 4f), Seg(p, 32, 38, 32, 46, 4f));
            case UiIcon.FaceHappy:
                return p => Min(Ring(p, 32, 32, 25, 5), Circle(p, 24, 38, 3.5f), Circle(p, 40, 38, 3.5f),
                                Poly(p, 4f, 20, 26, 26, 21, 32, 19, 38, 21, 44, 26));
            case UiIcon.FaceOk:
                return p => Min(Ring(p, 32, 32, 25, 5), Circle(p, 24, 38, 3.5f), Circle(p, 40, 38, 3.5f), Seg(p, 22, 22, 42, 22, 4f));
            case UiIcon.FaceSad:
                return p => Min(Ring(p, 32, 32, 25, 5), Circle(p, 24, 38, 3.5f), Circle(p, 40, 38, 3.5f),
                                Poly(p, 4f, 20, 17, 26, 22, 32, 24, 38, 22, 44, 17));
            case UiIcon.FaceDizzy:
                return p => Min(Ring(p, 32, 32, 25, 5),
                                Seg(p, 20, 34, 28, 42, 3.5f), Seg(p, 20, 42, 28, 34, 3.5f),
                                Seg(p, 36, 34, 44, 42, 3.5f), Seg(p, 36, 42, 44, 34, 3.5f),
                                Ring(p, 32, 21, 4.5f, 3f));
            case UiIcon.Car:
                return Car;
            case UiIcon.CarFlip:
                return p => Car(new Vector2(p.x, N - p.y));   // 上下顛倒：四輪朝天
            case UiIcon.Clock:
                return p => Min(Ring(p, 32, 32, 24, 5), Seg(p, 32, 32, 32, 47, 4.5f), Seg(p, 32, 32, 43, 32, 4.5f));
        }
        return p => Circle(p, 32, 32, 20);
    }

    static float Car(Vector2 p)
    {
        return Min(Box(p, 32, 30, 26, 8, 4), Box(p, 30, 42, 13, 6, 4), Circle(p, 17, 20, 6.5f), Circle(p, 47, 20, 6.5f));
    }

    static float Wave(Vector2 p, float baseY)
    {
        float d = float.MaxValue;
        Vector2 prev = new Vector2(6f, baseY + 3.5f * Mathf.Sin(6f * 0.3f));
        for (float x = 10f; x <= 58f; x += 4f)
        {
            var cur = new Vector2(x, baseY + 3.5f * Mathf.Sin(x * 0.3f));
            d = Mathf.Min(d, SegV(p, prev, cur, 4f));
            prev = cur;
        }
        return d;
    }

    static float Min(params float[] d)
    {
        float m = float.MaxValue;
        foreach (var v in d) if (v < m) m = v;
        return m;
    }

    static float Circle(Vector2 p, float cx, float cy, float r) { return Vector2.Distance(p, new Vector2(cx, cy)) - r; }
    static float Ring(Vector2 p, float cx, float cy, float r, float w) { return Mathf.Abs(Vector2.Distance(p, new Vector2(cx, cy)) - r) - w * 0.5f; }
    static float Seg(Vector2 p, float ax, float ay, float bx, float by, float w) { return SegV(p, new Vector2(ax, ay), new Vector2(bx, by), w); }

    static float SegV(Vector2 p, Vector2 a, Vector2 b, float w)
    {
        Vector2 pa = p - a, ba = b - a;
        float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(Vector2.Dot(ba, ba), 1e-5f));
        return (pa - ba * h).magnitude - w * 0.5f;
    }

    static float Poly(Vector2 p, float w, params float[] xy)
    {
        float d = float.MaxValue;
        for (int i = 0; i + 3 < xy.Length; i += 2)
            d = Mathf.Min(d, Seg(p, xy[i], xy[i + 1], xy[i + 2], xy[i + 3], w));
        return d;
    }

    static float Box(Vector2 p, float cx, float cy, float hx, float hy, float rad)
    {
        var q = new Vector2(Mathf.Abs(p.x - cx) - hx + rad, Mathf.Abs(p.y - cy) - hy + rad);
        return Vector2.Max(q, Vector2.zero).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - rad;
    }
}
