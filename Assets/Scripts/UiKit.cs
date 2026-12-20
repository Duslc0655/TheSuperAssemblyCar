using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

// 執行時生成 uGUI 的小工具：中文字型、Canvas、面板、文字、按鈕。
// 漫畫風（Comic = true）：
//   字型：jf open 粉圓（Assets/Style/Resources/ComicFont.ttf，SIL OFL 授權，可自由使用）
//   面板、按鈕：圓角＋墨線外框＋往右下偏的硬陰影（像漫畫的對話框）；深色面板再加一圈米白邊
//   大標題（亮色字）：加深色描邊
// 進度條的填色、全畫面閃光、黑邊、鎖頭小零件這類「功能性」的方塊不套（見 Plain 名單）。
// 想關掉：把 Comic 改成 false，就回到原本的方塊樣式和系統字型。
public static class UiKit
{
    public static bool Comic = true;

    static Font font;

    public static Font Font
    {
        get
        {
            if (font == null)
            {
                if (Comic) font = Resources.Load<Font>("ComicFont");
                if (font == null)
                {
                    string[] names = {
                        "Microsoft JhengHei UI", "Microsoft JhengHei", "Microsoft YaHei UI", "Microsoft YaHei",
                        "PingFang TC", "Noto Sans CJK TC", "Noto Sans TC", "Arial"
                    };
                    font = Font.CreateDynamicFontFromOSFont(names, 64);
                }
                if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            return font;
        }
    }

    // ───────── 漫畫風樣式 ─────────

    public static readonly Color Ink = new Color(0.10f, 0.08f, 0.10f, 1f);
    public static readonly Color Cream = new Color(1f, 0.96f, 0.88f, 1f);

    // 這些名字的方塊是功能性的（填色、閃光、黑邊、小零件），維持原本的直角方塊
    static readonly HashSet<string> Plain = new HashSet<string>
    {
        "Fill", "Track", "Flash", "Fade", "LetterboxTop", "LetterboxBottom", "ResultDim", "Dim",
        "Hole", "E", "Tail", "Portrait", "Lock", "Strip", "G", "GBg", "Body", "ArcL", "ArcR", "ArcT", "Icon",
        "BarTop", "BarBottom", "FrameStrip",
    };

    static Sprite inkSprite;

    /// <summary>圓角＋墨線外框的 9 宮格圖（白色填滿，Image.color 會把填色染掉，黑框維持黑色）。</summary>
    public static Sprite InkSprite
    {
        get
        {
            if (inkSprite != null) return inkSprite;
            const int N = 64, R = 16;
            const float Border = 3.5f;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    // 到圓角矩形邊緣的距離（負 = 在裡面）
                    float cx = Mathf.Clamp(x + 0.5f, R, N - R), cy = Mathf.Clamp(y + 0.5f, R, N - R);
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy)) - (R - 0.5f);
                    float alpha = Mathf.Clamp01(0.5f - d);
                    float ink = Mathf.Clamp01(d + Border + 0.5f);   // 靠近邊緣 = 墨線
                    byte v = (byte)Mathf.RoundToInt(Mathf.Lerp(255f, 26f, ink));
                    px[y * N + x] = new Color32(v, v, v, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            inkSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(R + 2, R + 2, R + 2, R + 2));
            inkSprite.name = "ComicInk";
            return inkSprite;
        }
    }

    static bool ShouldStyle(string name)
    {
        return Comic && !Plain.Contains(name) && !name.StartsWith("Icon");
    }

    static void ApplyInk(Image img, Color color)
    {
        img.sprite = InkSprite;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 1.4f;
        // 硬陰影：往右下偏，像漫畫格
        var sh = img.gameObject.AddComponent<Shadow>();
        sh.effectColor = new Color(0f, 0f, 0f, 0.45f);
        sh.effectDistance = new Vector2(5f, -5f);
        // 深色面板：黑框看不出來，外面再加一圈米白邊
        float luma = color.r * 0.299f + color.g * 0.587f + color.b * 0.114f;
        if (luma < 0.35f && color.a > 0.5f)
        {
            var ol = img.gameObject.AddComponent<Outline>();
            ol.effectColor = new Color(Cream.r, Cream.g, Cream.b, 0.85f);
            ol.effectDistance = new Vector2(2f, -2f);
        }
    }

    // ───────── 漫畫分格框（蓋在所有畫面最上層） ─────────
    // 外圈米白留白＋墨線框。放在最上層的 UI，開始畫面、過場黑邊、結算畫面都會被同一個框框住。
    public const float FrameGutter = 12f, FrameLine = 4f;   // 1080p 下的像素

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void CreateFrame()
    {
        if (!Comic || GameObject.Find("ComicFrame") != null) return;
        var canvas = NewCanvas("ComicFrame", 500);
        Object.DontDestroyOnLoad(canvas.gameObject);
        canvas.GetComponent<GraphicRaycaster>().enabled = false;
        var paper = new Color(0.97f, 0.95f, 0.9f, 1f);
        float g = FrameGutter, l = FrameLine;
        // 留白：上下左右四條
        Strip(canvas.transform, paper, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -g), new Vector2(0, 0));
        Strip(canvas.transform, paper, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 0), new Vector2(0, g));
        Strip(canvas.transform, paper, new Vector2(0, 0), new Vector2(0, 1), new Vector2(0, 0), new Vector2(g, 0));
        Strip(canvas.transform, paper, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-g, 0), new Vector2(0, 0));
        // 墨線
        Strip(canvas.transform, Ink, new Vector2(0, 1), new Vector2(1, 1), new Vector2(g, -g - l), new Vector2(-g, -g));
        Strip(canvas.transform, Ink, new Vector2(0, 0), new Vector2(1, 0), new Vector2(g, g), new Vector2(-g, g + l));
        Strip(canvas.transform, Ink, new Vector2(0, 0), new Vector2(0, 1), new Vector2(g, g), new Vector2(g + l, -g));
        Strip(canvas.transform, Ink, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-g - l, g), new Vector2(-g, -g));
    }

    static void Strip(Transform parent, Color c, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        var img = Panel(parent, "FrameStrip", c);
        img.raycastTarget = false;
        img.rectTransform.anchorMin = aMin; img.rectTransform.anchorMax = aMax;
        img.rectTransform.offsetMin = oMin; img.rectTransform.offsetMax = oMax;
    }

    // ───────── 基本工具 ─────────

    public static void EnsureEventSystem()
    {
        if (Object.FindFirstObjectByType<EventSystem>() != null) return;
        var es = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
        es.AddComponent<InputSystemUIInputModule>();
#else
        es.AddComponent<StandaloneInputModule>();
#endif
    }

    public static Canvas NewCanvas(string name, int sortingOrder)
    {
        var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        return canvas;
    }

    public static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    public static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
    }

    public static RectTransform Anchor(RectTransform r, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        r.anchorMin = r.anchorMax = anchor;
        r.pivot = pivot;
        r.sizeDelta = size;
        r.anchoredPosition = pos;
        return r;
    }

    public static Image Panel(Transform parent, string name, Color color)
    {
        var r = NewUI(name, parent);
        var img = r.gameObject.AddComponent<Image>();
        img.color = color;
        if (ShouldStyle(name)) ApplyInk(img, color);
        return img;
    }

    public static Text Label(Transform parent, string name, string text, int size, FontStyle style, Color color,
                             TextAnchor align = TextAnchor.MiddleCenter)
    {
        var r = NewUI(name, parent);
        var t = r.gameObject.AddComponent<Text>();
        t.font = Font;
        t.text = text;
        t.fontSize = size;
        t.fontStyle = Comic && style == FontStyle.Bold ? FontStyle.Normal : style;   // 粉圓本身就夠粗，假粗體會糊
        t.color = color;
        t.alignment = align;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        t.lineSpacing = 1.15f;
        // 大標題（亮色字）：加深色描邊，像漫畫標題字
        float luma = color.r * 0.299f + color.g * 0.587f + color.b * 0.114f;
        if (Comic && size >= 34 && luma > 0.6f)
        {
            var ol = r.gameObject.AddComponent<Outline>();
            ol.effectColor = new Color(Ink.r, Ink.g, Ink.b, 0.9f * color.a);
            ol.effectDistance = new Vector2(2.5f, -2.5f);
        }
        return t;
    }

    public static Button Button(Transform parent, string name, string label, int fontSize, Color baseColor)
    {
        var r = NewUI(name, parent);
        var img = r.gameObject.AddComponent<Image>();
        img.color = Color.white;
        if (Comic) ApplyInk(img, baseColor);
        var b = r.gameObject.AddComponent<Button>();
        SetButtonColor(b, baseColor);
        b.onClick.AddListener(() => Sfx.Ui("ui_click"));   // 每顆按鈕按下去都會「喀」一聲
        var t = Label(r, "Label", label, fontSize, FontStyle.Bold, Color.white);
        Stretch(t.rectTransform);
        return b;
    }

    public static void SetButtonColor(Button b, Color baseColor)
    {
        var cb = b.colors;
        cb.normalColor = baseColor;
        cb.highlightedColor = Color.Lerp(baseColor, Color.white, 0.18f);
        cb.selectedColor = new Color(0.36f, 0.80f, 0.42f, 1f);   // 手把選到：亮綠底（滑鼠不會留選取）
        cb.pressedColor = Color.Lerp(baseColor, Color.black, 0.35f);
        cb.disabledColor = new Color(baseColor.r, baseColor.g, baseColor.b, 0.4f);
        cb.fadeDuration = 0.08f;
        b.colors = cb;
    }
}
