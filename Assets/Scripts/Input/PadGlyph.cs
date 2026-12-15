using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>手把按鍵（畫面提示用；名稱用 Xbox 配置）。</summary>
public enum PadBtn { A, B, X, Y, LB, RB, LT, RT, L3, R3, Start, View, DpadH, DpadV, Dpad, LStick, RStick, MouseL, MouseR, Arrows, ArrowsH, ArrowsV, MouseRDel }

/// <summary>
/// 手把按鍵圖示（程式畫的，漫畫風墨線）：A／B／X／Y 彩色圓鈕、LB／RB／LT／RT 圓角鍵、Start／View、十字鍵、搖桿。
/// 用法：
///   PadGlyph.Badge(按鈕, PadBtn.Start)          → 在按鈕角落貼一個按鍵圖示（只在手把模式出現）
///   PadGlyph.Make(parent, PadBtn.A, 34)          → 單一圖示
///   new PadPrompts(parent) .Set(...)              → 一排「圖示＋說明」（像魔物獵人右下角）
/// </summary>
public static class PadGlyph
{
    static readonly Color Ink = new Color(0.10f, 0.08f, 0.10f, 1f);
    static readonly Color Key = new Color(0.20f, 0.20f, 0.23f, 1f);
    // PS 手把：A=✕（藍）B=○（紅）X=□（粉）Y=△（綠）——Input System 的 south/east/west/north
    public static readonly Color ColA = new Color(0.45f, 0.68f, 1f), ColB = new Color(1f, 0.40f, 0.42f),
                                 ColX = new Color(0.95f, 0.55f, 0.85f), ColY = new Color(0.30f, 0.86f, 0.72f);

    static readonly Sprite[] psSym = new Sprite[4];
    /// <summary>PS 的四個符號（0 ✕、1 ○、2 □、3 △），白色線條，Image.color 染色。</summary>
    static Sprite PsSymbol(int kind)
    {
        if (psSym[kind] != null) return psSym[kind];
        const int N = 64;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[N * N];
        float t = 0.13f, px1 = 2f / N;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                Vector2 p = new Vector2((x + 0.5f) / N * 2f - 1f, (y + 0.5f) / N * 2f - 1f);
                float d;
                switch (kind)
                {
                    case 0: d = Mathf.Min(Seg(p, new Vector2(-0.62f, -0.62f), new Vector2(0.62f, 0.62f)), Seg(p, new Vector2(-0.62f, 0.62f), new Vector2(0.62f, -0.62f))) - t; break;
                    case 1: d = Mathf.Abs(p.magnitude - 0.62f) - t; break;
                    case 2: { float q = Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.y)) - 0.56f; d = Mathf.Abs(q) - t; break; }
                    default:
                        {
                            Vector2 a = new Vector2(0f, 0.72f), b = new Vector2(-0.70f, -0.52f), c = new Vector2(0.70f, -0.52f);
                            d = Mathf.Min(Seg(p, a, b), Mathf.Min(Seg(p, b, c), Seg(p, c, a))) - t; break;
                        }
                }
                byte al = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - d / px1) * 255f);
                px[y * N + x] = new Color32(255, 255, 255, al);
            }
        tex.SetPixels32(px);
        tex.Apply();
        psSym[kind] = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        return psSym[kind];
    }

    static float Seg(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a; float h = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        return (p - a - ab * h).magnitude;
    }
    /// <summary>十字鍵亮起來的黃色（外觀格子的手把選取框也用這個）。</summary>
    public static readonly Color Yellow = new Color(1f, 0.85f, 0.2f);

    static Sprite circle;
    /// <summary>圓形＋墨線外框（白色填滿，Image.color 染色）。</summary>
    public static Sprite Circle
    {
        get
        {
            if (circle != null) return circle;
            const int N = 64;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[N * N];
            float R = N * 0.5f - 1f;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(N * 0.5f, N * 0.5f)) - R;
                    float a = Mathf.Clamp01(0.5f - d);
                    float ink = Mathf.Clamp01(d + 5f + 0.5f);
                    byte v = (byte)Mathf.RoundToInt(Mathf.Lerp(255f, 26f, ink));
                    px[y * N + x] = new Color32(v, v, v, (byte)Mathf.RoundToInt(a * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            circle = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
            circle.name = "PadCircle";
            return circle;
        }
    }

    static Sprite triangle;
    /// <summary>朝上的實心三角形（方向鍵的箭頭用；不靠字型裡有沒有箭頭字）。</summary>
    static Sprite Triangle
    {
        get
        {
            if (triangle != null) return triangle;
            const int N = 32;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float fy = (y + 0.5f) / N, fx = (x + 0.5f) / N;
                    float half = (1f - fy) * 0.5f;              // 上面尖、下面寬
                    float d = Mathf.Min(fx - (0.5f - half), (0.5f + half) - fx, fy - 0.08f) * N;
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(d + 0.5f) * 255f);
                    px[y * N + x] = new Color32(255, 255, 255, a);
                }
            tex.SetPixels32(px);
            tex.Apply();
            triangle = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
            return triangle;
        }
    }

    /// <summary>圖示寬度（高 = size）：肩鍵、扳機比較寬。</summary>
    public static float WidthOf(PadBtn b, float size)
    {
        switch (b)
        {
            case PadBtn.LB: case PadBtn.RB: case PadBtn.LT: case PadBtn.RT: return size * 1.55f;
            case PadBtn.MouseL: case PadBtn.MouseR: case PadBtn.MouseRDel: return size * 0.78f;
            case PadBtn.Arrows: return size * 1.5f;
            case PadBtn.ArrowsH: case PadBtn.ArrowsV: return size * 1.05f;
            default: return size;
        }
    }

    public static RectTransform Make(Transform parent, PadBtn b, float size)
    {
        var root = UiKit.NewUI("Pad_" + b, parent);
        root.sizeDelta = new Vector2(WidthOf(b, size), size);
        switch (b)
        {
            case PadBtn.A: Face(root, ColA, 0); break;
            case PadBtn.B: Face(root, ColB, 1); break;
            case PadBtn.X: Face(root, ColX, 2); break;
            case PadBtn.Y: Face(root, ColY, 3); break;
            case PadBtn.LB: Shoulder(root, "L1", false); break;
            case PadBtn.RB: Shoulder(root, "R1", false); break;
            case PadBtn.LT: Shoulder(root, "L2", true); break;
            case PadBtn.RT: Shoulder(root, "R2", true); break;
            case PadBtn.L3: Stick(root, "L", true); break;
            case PadBtn.R3: Stick(root, "R", true); break;
            case PadBtn.LStick: Stick(root, "L", false); break;
            case PadBtn.RStick: Stick(root, "R", false); break;
            case PadBtn.Start: StartIcon(root); break;
            case PadBtn.View: ViewIcon(root); break;
            case PadBtn.DpadH: Dpad(root, true, false); break;
            case PadBtn.DpadV: Dpad(root, false, true); break;
            case PadBtn.Dpad: Dpad(root, true, true); break;
            case PadBtn.MouseL: MouseIcon(root, true); break;
            case PadBtn.MouseR: MouseIcon(root, false); break;
            case PadBtn.MouseRDel: MouseIcon(root, false, new Color(0.92f, 0.22f, 0.20f)); break;   // 右鍵刪除：紅色
            case PadBtn.Arrows: ArrowKeys(root); break;
            case PadBtn.ArrowsH: ArrowPair(root, true); break;    // ← →
            case PadBtn.ArrowsV: ArrowPair(root, false); break;   // ↑ ↓
        }
        return root;
    }

    /// <summary>鍵盤按鍵的圖示（米白鍵帽＋墨線，上面寫字）；寬度跟著字變。</summary>
    public static RectTransform MakeKey(Transform parent, string label, float size)
    {
        // 深色鍵帽＋白字（跟手把按鍵同一種風格），底下一層影子
        var root = UiKit.NewUI("Key_" + label, parent);
        var sh = Img(root, "Shadow", UiKit.InkSprite, new Color(0f, 0f, 0f, 0.4f));
        UiKit.Stretch(sh.rectTransform);
        sh.rectTransform.offsetMin = new Vector2(2f, -2f); sh.rectTransform.offsetMax = new Vector2(2f, -2f);
        var bg = Img(root, "Bg", UiKit.InkSprite, Key);
        UiKit.Stretch(bg.rectTransform);
        var t = Txt(root, label, Color.white, size * (label.Length > 1 ? 0.42f : 0.56f));
        float w = Mathf.Max(size, t.preferredWidth + size * 0.45f);
        root.sizeDelta = new Vector2(w, size);
        return root;
    }

    /// <summary>按鈕角落貼一個鍵盤按鍵，只在鍵鼠模式顯示（手把模式顯示 Badge 的手把圖示）。</summary>
    public static RectTransform KeyBadge(Component target, string key, float size = 30f, Vector2? corner = null)
    {
        var c = corner ?? new Vector2(0f, 1f);
        var g = MakeKey(target.transform, key, size);
        g.anchorMin = g.anchorMax = c;
        g.pivot = new Vector2(0.5f, 0.5f);
        g.anchoredPosition = new Vector2(c.x < 0.5f ? 4f : -4f, c.y > 0.5f ? -4f : 4f);
        PadOnly.Add(g.gameObject, true);
        foreach (var gr in g.GetComponentsInChildren<Graphic>()) gr.raycastTarget = false;
        return g;
    }

    /// <summary>手把圖示＋鍵盤按鍵一起貼（手把模式顯示手把的，鍵鼠模式顯示鍵盤的）。</summary>
    public static void Badges(Component target, PadBtn b, string key, float size = 34f, Vector2? corner = null)
    {
        Badge(target, b, size, corner);
        KeyBadge(target, key, size * 0.9f, corner);
    }

    /// <summary>在按鈕（或任何 UI）左上角貼一個按鍵圖示，只在手把模式顯示。</summary>
    public static RectTransform Badge(Component target, PadBtn b, float size = 34f, Vector2? corner = null)
    {
        var c = corner ?? new Vector2(0f, 1f);
        var g = Make(target.transform, b, size);
        g.anchorMin = g.anchorMax = c;
        g.pivot = new Vector2(0.5f, 0.5f);
        g.anchoredPosition = new Vector2(c.x < 0.5f ? 4f : -4f, c.y > 0.5f ? -4f : 4f);
        PadOnly.Add(g.gameObject);
        foreach (var gr in g.GetComponentsInChildren<Graphic>()) gr.raycastTarget = false;
        return g;
    }

    // ───────── 各種圖示 ─────────

    static Image Img(RectTransform parent, string name, Sprite s, Color c)
    {
        var r = UiKit.NewUI(name, parent);
        var img = r.gameObject.AddComponent<Image>();
        img.sprite = s;
        img.color = c;
        img.raycastTarget = false;
        if (s == UiKit.InkSprite) { img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = 2.2f; }
        return img;
    }

    static Text Txt(RectTransform parent, string s, Color c, float size)
    {
        var t = UiKit.Label(parent, "T", s, Mathf.Max(10, Mathf.RoundToInt(size)), FontStyle.Bold, c);
        UiKit.Stretch(t.rectTransform);
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.raycastTarget = false;
        foreach (var o in t.GetComponents<Outline>()) Object.Destroy(o);
        return t;
    }

    /// <summary>PS 面鍵：深色圓鈕＋彩色符號（✕○□△）。</summary>
    static void Face(RectTransform r, Color col, int symbol)
    {
        var shadow = Img(r, "Shadow", Circle, new Color(0f, 0f, 0f, 0.4f));
        UiKit.Stretch(shadow.rectTransform);
        shadow.rectTransform.offsetMin = new Vector2(2f, -2f); shadow.rectTransform.offsetMax = new Vector2(2f, -2f);
        var bg = Img(r, "Bg", Circle, Key);
        UiKit.Stretch(bg.rectTransform);
        var sym = Img(r, "Sym", PsSymbol(symbol), col);
        UiKit.Stretch(sym.rectTransform);
        float k = r.sizeDelta.y * 0.2f;
        sym.rectTransform.offsetMin = new Vector2(k, k); sym.rectTransform.offsetMax = new Vector2(-k, -k);
    }

    static void Shoulder(RectTransform r, string label, bool trigger)
    {
        var bg = Img(r, "Bg", UiKit.InkSprite, Key);
        UiKit.Stretch(bg.rectTransform);
        if (trigger) bg.rectTransform.offsetMax = new Vector2(0f, 0f);
        var t = Txt(r, label, Color.white, r.sizeDelta.y * 0.5f);
        if (trigger)
        {
            // 扳機：上面一條亮邊，看起來像按下去的板機
            var hl = Img(r, "Edge", null, new Color(1f, 1f, 1f, 0.35f));
            hl.rectTransform.anchorMin = new Vector2(0.2f, 1f); hl.rectTransform.anchorMax = new Vector2(0.8f, 1f);
            hl.rectTransform.offsetMin = new Vector2(0f, -6f); hl.rectTransform.offsetMax = new Vector2(0f, -3f);
        }
    }

    static void Stick(RectTransform r, string side, bool press)
    {
        var bg = Img(r, "Bg", Circle, Key);
        UiKit.Stretch(bg.rectTransform);
        var ring = Img(r, "Ring", Circle, new Color(0.42f, 0.42f, 0.46f));
        UiKit.Stretch(ring.rectTransform);
        float k = r.sizeDelta.y * 0.18f;
        ring.rectTransform.offsetMin = new Vector2(k, k); ring.rectTransform.offsetMax = new Vector2(-k, -k);
        Txt(r, press ? side + "3" : side, Color.white, r.sizeDelta.y * (press ? 0.38f : 0.48f));
    }

    static void StartIcon(RectTransform r)
    {
        var bg = Img(r, "Bg", Circle, Key);
        UiKit.Stretch(bg.rectTransform);
        float s = r.sizeDelta.y;
        for (int i = 0; i < 3; i++)
        {
            var bar = Img(r, "Bar" + i, null, Color.white);
            bar.rectTransform.anchorMin = bar.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            bar.rectTransform.sizeDelta = new Vector2(s * 0.42f, Mathf.Max(2f, s * 0.075f));
            bar.rectTransform.anchoredPosition = new Vector2(0f, (1 - i) * s * 0.15f);
        }
    }

    static void ViewIcon(RectTransform r)
    {
        var bg = Img(r, "Bg", Circle, Key);
        UiKit.Stretch(bg.rectTransform);
        float s = r.sizeDelta.y, t = Mathf.Max(2f, s * 0.06f);
        // 兩個疊在一起的小方框
        Frame(r, new Vector2(-s * 0.06f, s * 0.06f), s * 0.3f, t, new Color(1f, 1f, 1f, 0.6f));
        var front = Img(r, "Front", null, Color.white);
        front.rectTransform.anchorMin = front.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        front.rectTransform.sizeDelta = new Vector2(s * 0.3f, s * 0.3f);
        front.rectTransform.anchoredPosition = new Vector2(s * 0.07f, -s * 0.07f);
    }

    static void Frame(RectTransform r, Vector2 c, float w, float t, Color col)
    {
        Vector2[] pos = { new Vector2(0, w / 2), new Vector2(0, -w / 2), new Vector2(-w / 2, 0), new Vector2(w / 2, 0) };
        Vector2[] size = { new Vector2(w + t, t), new Vector2(w + t, t), new Vector2(t, w + t), new Vector2(t, w + t) };
        for (int i = 0; i < 4; i++)
        {
            var e = Img(r, "F" + i, null, col);
            e.rectTransform.anchorMin = e.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            e.rectTransform.sizeDelta = size[i];
            e.rectTransform.anchoredPosition = c + pos[i];
        }
    }

    /// <summary>滑鼠：深色圓角身體，按的那一邊（左鍵／右鍵）塗綠（可指定顏色，例如右鍵刪除用紅色）。</summary>
    static void MouseIcon(RectTransform r, bool left, Color? btnCol = null)
    {
        var body = Img(r, "Body", UiKit.InkSprite, Key);
        UiKit.Stretch(body.rectTransform);
        var btn = Img(r, "Btn", null, btnCol ?? new Color(0.36f, 0.80f, 0.42f));
        var br = btn.rectTransform;
        br.anchorMin = new Vector2(left ? 0.18f : 0.52f, 0.55f);
        br.anchorMax = new Vector2(left ? 0.48f : 0.82f, 0.86f);
        br.offsetMin = br.offsetMax = Vector2.zero;
        var mid = Img(r, "Mid", null, new Color(1f, 1f, 1f, 0.8f));
        mid.rectTransform.anchorMin = new Vector2(0.49f, 0.52f); mid.rectTransform.anchorMax = new Vector2(0.51f, 0.9f);
        mid.rectTransform.offsetMin = mid.rectTransform.offsetMax = Vector2.zero;
        var line = Img(r, "Line", null, new Color(1f, 1f, 1f, 0.8f));
        line.rectTransform.anchorMin = new Vector2(0.1f, 0.52f); line.rectTransform.anchorMax = new Vector2(0.9f, 0.54f);
        line.rectTransform.offsetMin = line.rectTransform.offsetMax = Vector2.zero;
    }

    static readonly Sprite[] undoArrow = new Sprite[2];
    /// <summary>上一步／下一步的彎箭頭（黑色，程式畫的）；redo = 往右彎。</summary>
    public static Sprite UndoArrow(bool redo)
    {
        int k = redo ? 1 : 0;
        if (undoArrow[k] != null) return undoArrow[k];
        const int N = 96;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[N * N];
        Vector2 c = new Vector2(0.2f, -0.6f);
        const float R = 0.78f, T = 0.13f, a0 = 25f, a1 = 150f;
        Vector2 end = c + R * new Vector2(Mathf.Cos(a1 * Mathf.Deg2Rad), Mathf.Sin(a1 * Mathf.Deg2Rad));
        Vector2 dir = new Vector2(-Mathf.Sin(a1 * Mathf.Deg2Rad), Mathf.Cos(a1 * Mathf.Deg2Rad));
        Vector2 perp = new Vector2(-dir.y, dir.x);
        Vector2 tip = end + dir * 0.42f, b1 = end - dir * 0.04f + perp * 0.34f, b2 = end - dir * 0.04f - perp * 0.34f;
        float pxw = 2f / N;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                Vector2 p = new Vector2((x + 0.5f) / N * 2f - 1f, (y + 0.5f) / N * 2f - 1f);
                if (redo) p.x = -p.x;
                Vector2 q = p - c;
                float ang = Mathf.Atan2(q.y, q.x) * Mathf.Rad2Deg;
                float d = ang >= a0 && ang <= a1 ? Mathf.Abs(q.magnitude - R) - T : 9f;
                // 箭頭（三角形）
                float e1 = Edge(p, tip, b1), e2 = Edge(p, b1, b2), e3 = Edge(p, b2, tip);
                float tri = Mathf.Max(e1, Mathf.Max(e2, e3));
                if (Edge(b1, tip, b2) < 0f) tri = Mathf.Max(-e1, Mathf.Max(-e2, -e3));
                d = Mathf.Min(d, tri);
                byte al = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - d / pxw) * 255f);
                px[y * N + x] = new Color32(20, 16, 18, al);
            }
        tex.SetPixels32(px);
        tex.Apply();
        undoArrow[k] = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        return undoArrow[k];
    }

    // 點到邊的有號距離（三角形內側為負，順時針三角形）
    static float Edge(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = (b - a).normalized;
        return ab.x * (p.y - a.y) - ab.y * (p.x - a.x);
    }

    /// <summary>鍵盤上的四個方向鍵（倒 T 字排的小鍵帽）。</summary>
    static void ArrowKeys(RectTransform r)
    {
        float H = r.sizeDelta.y, W = r.sizeDelta.x;
        float k = H * 0.48f, gap = H * 0.04f;
        float[] rot = { 0f, 90f, 180f, -90f };   // 三角形朝上，轉成 ↑ ← ↓ →
        Vector2[] pos = { new Vector2(0f, k * 0.5f + gap * 0.5f), new Vector2(-(k + gap), -(k * 0.5f + gap * 0.5f)),
                          new Vector2(0f, -(k * 0.5f + gap * 0.5f)), new Vector2(k + gap, -(k * 0.5f + gap * 0.5f)) };
        for (int i = 0; i < 4; i++)
        {
            var c = UiKit.NewUI("K" + i, r);
            c.anchorMin = c.anchorMax = new Vector2(0.5f, 0.5f);
            c.sizeDelta = new Vector2(k, k);
            c.anchoredPosition = pos[i];
            var bg = Img(c, "Bg", UiKit.InkSprite, Key);
            UiKit.Stretch(bg.rectTransform);
            bg.pixelsPerUnitMultiplier = 4f;
            var tri = Img(c, "Arrow", Triangle, Color.white);
            tri.rectTransform.anchorMin = tri.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            tri.rectTransform.sizeDelta = new Vector2(k * 0.46f, k * 0.46f);
            tri.rectTransform.localRotation = Quaternion.Euler(0f, 0f, rot[i]);
        }
    }

    // 兩顆方向鍵並排：← →（左右）或 ↑ ↓（上下）
    static void ArrowPair(RectTransform r, bool horizontal)
    {
        float H = r.sizeDelta.y;
        float k = H * 0.5f, gap = H * 0.05f;
        float[] rot = horizontal ? new[] { 90f, -90f } : new[] { 0f, 180f };
        for (int i = 0; i < 2; i++)
        {
            var c = UiKit.NewUI("K" + i, r);
            c.anchorMin = c.anchorMax = new Vector2(0.5f, 0.5f);
            c.sizeDelta = new Vector2(k, k);
            c.anchoredPosition = new Vector2((i == 0 ? -1f : 1f) * (k + gap) * 0.5f, 0f);
            var bg = Img(c, "Bg", UiKit.InkSprite, Key);
            UiKit.Stretch(bg.rectTransform);
            bg.pixelsPerUnitMultiplier = 4f;
            var tri = Img(c, "Arrow", Triangle, Color.white);
            tri.rectTransform.anchorMin = tri.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            tri.rectTransform.sizeDelta = new Vector2(k * 0.46f, k * 0.46f);
            tri.rectTransform.localRotation = Quaternion.Euler(0f, 0f, rot[i]);
        }
    }

    static void Dpad(RectTransform r, bool h, bool v)
    {
        float s = r.sizeDelta.y, arm = s * 0.34f;
        var on = Yellow;
        // 墨線底（十字），粗一點才看得清楚
        foreach (var vert in new[] { false, true })
        {
            var o = Img(r, vert ? "OV" : "OH", null, Ink);
            o.rectTransform.anchorMin = o.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            o.rectTransform.sizeDelta = vert ? new Vector2(arm + 9f, s + 5f) : new Vector2(s + 5f, arm + 9f);
        }
        foreach (var vert in new[] { false, true })
        {
            var f = Img(r, vert ? "V" : "H", null, (vert ? v : h) ? on : new Color(0.55f, 0.55f, 0.58f));
            f.rectTransform.anchorMin = f.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            f.rectTransform.sizeDelta = vert ? new Vector2(arm - 2f, s - 6f) : new Vector2(s - 6f, arm - 2f);
        }
        var mid = Img(r, "Mid", null, Ink);
        mid.rectTransform.anchorMin = mid.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        mid.rectTransform.sizeDelta = new Vector2(arm * 0.45f, arm * 0.45f);
    }
}

/// <summary>掛在 UI 上：只在手把模式顯示（inverse = 只在鍵鼠模式顯示）。用 CanvasGroup 透明度切換，物件本身一直開著。</summary>
public class PadOnly : MonoBehaviour
{
    public bool inverse;
    CanvasGroup cg;
    int last = -1;

    public static PadOnly Add(GameObject g, bool inverse = false)
    {
        var p = g.GetComponent<PadOnly>();
        if (p == null) p = g.AddComponent<PadOnly>();
        p.inverse = inverse;
        p.Apply(true);
        return p;
    }

    void LateUpdate() { Apply(false); }

    void Apply(bool force)
    {
        if (cg == null) { cg = GetComponent<CanvasGroup>(); if (cg == null) cg = gameObject.AddComponent<CanvasGroup>(); }
        int on = GamepadNav.PadMode != inverse ? 1 : 0;
        if (!force && on == last) return;
        last = on;
        cg.alpha = on;
        cg.blocksRaycasts = on == 1 && inverse;   // 手把圖示本身不擋滑鼠
        cg.interactable = on == 1;
    }
}

/// <summary>
/// 一排按鍵提示（圖示＋字），像魔物獵人右下角的操作提示。內容一樣就不重建。
/// align：0 = 靠左排、1 = 靠右排。
/// </summary>
public class PadPrompts
{
    public readonly RectTransform root;
    readonly float size, align;
    string key = null;

    /// <param name="padOnly">true = 只在手把模式顯示；false = 只在鍵鼠模式顯示（滑鼠提示用）</param>
    readonly bool vertical;

    /// <param name="vertical">true = 一項一行，從下往上疊</param>
    public PadPrompts(Transform parent, string name, float glyphSize = 34f, float align = 1f, bool padOnly = true, bool vertical = false)
    {
        this.vertical = vertical;
        root = UiKit.NewUI(name, parent);
        size = glyphSize;
        this.align = align;
        PadOnly.Add(root.gameObject, !padOnly);
    }

    public struct Item
    {
        public PadBtn[] btns; public string text; public string[] keys;
        public Item(string text, params PadBtn[] btns) { this.text = text; this.btns = btns; keys = null; }
        /// <summary>鍵盤按鍵（寫字的鍵帽）＋滑鼠／手把圖示。</summary>
        public Item(string text, string[] keys, params PadBtn[] btns) { this.text = text; this.btns = btns; this.keys = keys; }
    }

    public void Set(List<Item> items)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var it in items)
        {
            foreach (var b in it.btns) sb.Append((int)b).Append(',');
            if (it.keys != null) foreach (var key in it.keys) sb.Append(key).Append(',');
            sb.Append(it.text).Append('|');
        }
        string k = sb.ToString();
        if (k == key) return;
        key = k;

        for (int i = root.childCount - 1; i >= 0; i--) Object.Destroy(root.GetChild(i).gameObject);

        // 先排好每一個的寬度，再依對齊方式放
        var widths = new List<float>();
        var made = new List<RectTransform>();
        float fs = size * 0.62f, total = 0f;
        foreach (var it in items)
        {
            var g = UiKit.NewUI("Item", root);
            float x = 0f;
            foreach (var b in it.btns)
            {
                var gl = PadGlyph.Make(g, b, size);
                gl.anchorMin = gl.anchorMax = new Vector2(0f, 0.5f);
                gl.pivot = new Vector2(0f, 0.5f);
                gl.anchoredPosition = new Vector2(x, 0f);
                x += PadGlyph.WidthOf(b, size) + 3f;
            }
            if (it.keys != null)
                foreach (var key in it.keys)
                {
                    var kg = PadGlyph.MakeKey(g, key, size);
                    kg.anchorMin = kg.anchorMax = new Vector2(0f, 0.5f);
                    kg.pivot = new Vector2(0f, 0.5f);
                    kg.anchoredPosition = new Vector2(x, 0f);
                    x += kg.sizeDelta.x + 3f;
                }
            var t = UiKit.Label(g, "Text", it.text, Mathf.RoundToInt(fs), FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            var sh = t.gameObject.AddComponent<Outline>(); sh.effectColor = new Color(0f, 0f, 0f, 0.85f); sh.effectDistance = new Vector2(2f, -2f);
            float tw = t.preferredWidth;
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            t.rectTransform.pivot = new Vector2(0f, 0.5f);
            t.rectTransform.sizeDelta = new Vector2(tw + 4f, size);
            t.rectTransform.anchoredPosition = new Vector2(x + 3f, 0f);
            float w = x + 6f + tw;
            g.sizeDelta = new Vector2(w, size);
            widths.Add(w); made.Add(g);
            total += w;
        }
        if (vertical)
        {
            // 一項一行：第一項在最下面，往上疊；靠 align 那一邊對齊
            for (int i = 0; i < made.Count; i++)
            {
                var g = made[i];
                g.anchorMin = g.anchorMax = new Vector2(align, 0f);
                g.pivot = new Vector2(0f, 0f);
                g.anchoredPosition = new Vector2(-widths[i] * align, i * (size + 8f));
            }
            return;
        }
        float gap = size * 0.7f;
        total += gap * Mathf.Max(0, items.Count - 1);
        float cx = -total * align;
        for (int i = 0; i < made.Count; i++)
        {
            var g = made[i];
            g.anchorMin = g.anchorMax = new Vector2(align, 0.5f);
            g.pivot = new Vector2(0f, 0.5f);
            g.anchoredPosition = new Vector2(cx, 0f);
            cx += widths[i] + gap;
        }
    }
}
