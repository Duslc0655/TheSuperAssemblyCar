using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.InputSystem;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

// 開始畫面：灰色布幕 + 標題 + 「按任意鍵進入遊戲」（鍵盤、滑鼠、手把任何一個鍵）。UI 在執行時自動生成，不需要手動拉 Canvas。
// 按下開始後布幕淡出，並呼叫 CameraIntro 播放鏡頭（全景 → 車廠正面）。
[DisallowMultipleComponent]
public class TitleScreen : MonoBehaviour
{
    [Header("文字")]
    public string title = "移動演化";
    public string subtitle = "Super Assembly Car";
    public string startLabel = "按任意鍵進入遊戲";

    [Header("Logo（Resources 路徑，找不到就用文字標題）")]
    public string logoResource = "UI/TitleLogo";
    public Vector2 logoPos = new Vector2(0, 205);
    public float logoHeight = 490f;

    [Header("外觀")]
    public Color clothColor = new Color(0.45f, 0.45f, 0.45f, 1f);
    public Color buttonColor = new Color(0.22f, 0.22f, 0.22f, 1f);
    public float fadeSeconds = 0.8f;

    [Header("背景")]
    [Tooltip("開啟：背景是城市上空繞圈的模糊畫面；關閉：舊的米白紙／灰布")] public bool scenicBackground = true;
    [Tooltip("按下開始後模糊淡掉的秒數")] public float blurClearSeconds = 1.2f;
    [Tooltip("模糊層數（建議 3～6），越多越糊")] public int blurLevels = 4;
    [Tooltip("模糊強度（建議 0.8～2），越大越糊")] public float blurStrength = 1.2f;
    [Tooltip("模糊畫面的顏色（調暗一點標題比較清楚）")] public Color blurTint = new Color(0.9f, 0.9f, 0.9f, 1f);

    [Header("開始後")]
    public CameraIntro cameraIntro;

    CanvasGroup group;
    Font font;
    Text pressText;      // 「按任意鍵進入遊戲」（會閃）
    TitleBlur blur;
    bool started;

    void Awake()
    {
        // 從車廠按「出發實測」過來：不顯示開始畫面和開場運鏡
        if (TestDriveSession.GoingToCity) { enabled = false; return; }
        startLabel = "按任意鍵進入遊戲";   // 場景裡存的舊字（遊戲開始）一律換掉
        if (cameraIntro == null) cameraIntro = FindFirstObjectByType<CameraIntro>();
        // 運鏡結束後在車廠門口顯示「進入車廠」
        if (GetComponent<FactoryEntrance>() == null)
            gameObject.AddComponent<FactoryEntrance>().cameraIntro = cameraIntro;
        EnsureEventSystem();
        Build();
        if (scenicBackground)
        {
            Camera c = cameraIntro != null && cameraIntro.cam != null ? cameraIntro.cam : Camera.main;
            blur = TitleBlur.Create(c, transform, 99, blurLevels, blurStrength, blurTint);   // 在標題 (100) 底下
            if (cameraIntro != null) cameraIntro.StartIdle();
        }
    }

    static void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() != null) return;
        var es = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
        es.AddComponent<InputSystemUIInputModule>();
#else
        es.AddComponent<StandaloneInputModule>();
#endif
    }

    static Font LoadFont()
    {
        string[] names = {
            "Microsoft JhengHei UI", "Microsoft JhengHei", "Microsoft YaHei UI", "Microsoft YaHei",
            "PingFang TC", "Noto Sans CJK TC", "Noto Sans TC", "Arial"
        };
        Font f = Font.CreateDynamicFontFromOSFont(names, 64);
        return f != null ? f : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    void Build()
    {
        if (UiKit.Comic) { BuildComic(); return; }
        font = LoadFont();

        var canvasGO = new GameObject("TitleCanvas",
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
        canvasGO.transform.SetParent(transform, false);
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        group = canvasGO.GetComponent<CanvasGroup>();

        // 灰色布幕
        if (!scenicBackground)
        {
            var cloth = NewUI("Cloth", canvasGO.transform);
            Stretch(cloth);
            cloth.gameObject.AddComponent<Image>().color = clothColor;
        }

        // 標題（有 Logo 就用圖）
        if (!AddLogo(canvasGO.transform))
        {
        Place(NewText("Title", canvasGO.transform, title, 150, FontStyle.Bold, Color.white),
              new Vector2(0, 140), new Vector2(1600, 230));
        Place(NewText("Subtitle", canvasGO.transform, subtitle, 40, FontStyle.Normal, new Color(1f, 1f, 1f, 0.75f)),
              new Vector2(0, 30), new Vector2(1200, 70));
        }

        // 按任意鍵進入遊戲
        var pt = NewText("PressAnyKey", canvasGO.transform, startLabel, 54, FontStyle.Bold, Color.white);
        Place(pt, new Vector2(0, -190), new Vector2(1200, 115));
        pressText = pt.GetComponent<Text>();
    }

    // 漫畫封面版：米白紙＋墨線分格框、黃色爆炸星星、歪歪的大標題、紅色標籤、天氣圖示
    void BuildComic()
    {
        font = UiKit.Font;
        var canvas = UiKit.NewCanvas("TitleCanvas", 100);
        canvas.transform.SetParent(transform, false);
        group = canvas.gameObject.AddComponent<CanvasGroup>();
        var root = canvas.transform;

        // 紙（分格框由 UiKit 的 ComicFrame 蓋在最上層）
        if (!scenicBackground)
        {
            var paper = NewUI("Paper", root);
            Stretch(paper);
            paper.gameObject.AddComponent<Image>().color = new Color(0.99f, 0.93f, 0.78f, 1f);
        }

        // 標題 Logo（取代爆炸星星＋文字標題＋紅標籤）
        if (!AddLogo(root))
        {
        // 爆炸星星（三個轉不同角度的方塊疊起來）
        var burst = NewUI("Burst", root);
        Place(burst, new Vector2(0, 170), new Vector2(10, 10));
        burst.localScale = new Vector3(2.3f, 0.72f, 1f);   // 整顆壓扁成橢圓形
        for (int i = 0; i < 3; i++)
        {
            var sq = UiKit.Panel(burst, "Star" + i, new Color(1f, 0.82f, 0.22f, 1f));
            UiKit.Anchor(sq.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(360, 360));
            sq.rectTransform.localRotation = Quaternion.Euler(0, 0, i * 30f);
        }

        // 大標題（歪一點、黃字粗黑邊＋硬陰影）
        var titleT = UiKit.Label(root, "Title", title, 140, FontStyle.Normal, Color.white);
        UiKit.Anchor(titleT.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 165), new Vector2(1700, 220));
        titleT.horizontalOverflow = HorizontalWrapMode.Overflow;
        titleT.color = new Color(1f, 0.86f, 0.25f, 1f);
        titleT.rectTransform.localRotation = Quaternion.Euler(0, 0, 3f);
        foreach (var o in titleT.GetComponents<Outline>()) Destroy(o);
        InkOutline(titleT, 6f);
        var sh = titleT.gameObject.AddComponent<Shadow>(); sh.effectColor = new Color(0.85f, 0.25f, 0.18f, 1f); sh.effectDistance = new Vector2(10f, -12f);

        // 紅色標籤：中文副標
        var tag = UiKit.Panel(root, "Tag", new Color(0.85f, 0.22f, 0.18f, 1f));
        UiKit.Anchor(tag.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(380, 30), new Vector2(300, 84));
        tag.rectTransform.localRotation = Quaternion.Euler(0, 0, -6f);
        var tagT = UiKit.Label(tag.rectTransform, "T", subtitle, 52, FontStyle.Normal, Color.white);
        UiKit.Stretch(tagT.rectTransform);
        }

        // 世界觀一句話＋天氣圖示
        var line = UiKit.Label(root, "Tagline", "天氣調節塔壞掉的怪天鎮——今天，也只有你的車廠拼得出撐得過去的車。", 30, FontStyle.Normal, UiKit.Ink);
        UiKit.Anchor(line.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -70), new Vector2(1500, 50));
        var icons = new[] { UiIcon.Rain, UiIcon.Wind, UiIcon.Flood };
        var cols = new[] { IconKit.RainColor, IconKit.WindColor, IconKit.FloodColor };
        for (int i = 0; i < 3; i++)
            IconKit.Add(root, icons[i], cols[i], new Vector2(0.5f, 0.5f), new Vector2(-110 + i * 110, -140), 80f);

        // 按任意鍵進入遊戲（墨線白字，會一閃一閃）
        pressText = UiKit.Label(root, "PressAnyKey", startLabel, 56, FontStyle.Normal, Color.white);
        UiKit.Anchor(pressText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -290), new Vector2(1200, 120));
        foreach (var o in pressText.GetComponents<Outline>()) Destroy(o);
        InkOutline(pressText, 4f);
    }

    // 粗墨線：Outline 只往四個斜角偏移，線一粗字的上下左右就會有縫。
    // 再補「上下」「左右」兩層，八個方向都蓋到，邊框才是一整圈連起來的。
    static void InkOutline(Text t, float d)
    {
        float k = d * 0.75f;
        var a = t.gameObject.AddComponent<Outline>(); a.effectColor = UiKit.Ink; a.effectDistance = new Vector2(k, -k);
        var b = t.gameObject.AddComponent<Outline>(); b.effectColor = UiKit.Ink; b.effectDistance = new Vector2(d, 0f);
        var c = t.gameObject.AddComponent<Outline>(); c.effectColor = UiKit.Ink; c.effectDistance = new Vector2(0f, d);
    }

    void Update()
    {
        if (started || group == null) return;
        if (pressText != null)
        {
            var c = pressText.color;
            c.a = 0.45f + 0.55f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 2.5f));
            pressText.color = c;
        }
        if (AnyPressed()) OnStartPressed();
    }

    /// <summary>鍵盤任何鍵、滑鼠任何鍵、手把任何鍵。</summary>
    static bool AnyPressed()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.anyKey.wasPressedThisFrame) return true;
        var m = Mouse.current;
        if (m != null && (m.leftButton.wasPressedThisFrame || m.rightButton.wasPressedThisFrame || m.middleButton.wasPressedThisFrame)) return true;
        var gp = Gamepad.current;
        if (gp != null)
            foreach (var ctl in gp.allControls)
            {
                var b = ctl as UnityEngine.InputSystem.Controls.ButtonControl;
                if (b != null && !b.synthetic && b.wasPressedThisFrame) return true;
            }
        return false;
    }

    void OnStartPressed()
    {
        if (started) return;
        started = true;
        group.interactable = false;
        StartCoroutine(FadeOutAndPlay());
    }

    IEnumerator FadeOutAndPlay()
    {
        yield return null;   // 等一格：同一個按鍵不要又被開場運鏡當成「跳過」
        if (cameraIntro != null) cameraIntro.Play();
        if (blur != null) blur.Clear(blurClearSeconds);
        float t = 0f;
        while (t < fadeSeconds)
        {
            t += Time.unscaledDeltaTime;
            group.alpha = 1f - Mathf.Clamp01(t / fadeSeconds);
            yield return null;
        }
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.gameObject.SetActive(false);
    }

    /// <summary>放上標題 Logo 圖，成功回傳 true。</summary>
    bool AddLogo(Transform parent)
    {
        if (string.IsNullOrEmpty(logoResource)) return false;
        var sp = Resources.Load<Sprite>(logoResource);
        if (sp == null) return false;
        var r = NewUI("Logo", parent);
        var img = r.gameObject.AddComponent<Image>();
        img.sprite = sp;
        img.preserveAspect = true;
        img.raycastTarget = false;
        float aspect = sp.rect.width / sp.rect.height;
        Place(r, logoPos, new Vector2(logoHeight * aspect, logoHeight));
        return true;
    }

    // ---- UI helpers ----
    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
    }

    static void Place(RectTransform r, Vector2 pos, Vector2 size)
    {
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
        r.sizeDelta = size;
        r.anchoredPosition = pos;
    }

    RectTransform NewText(string name, Transform parent, string s, int size, FontStyle style, Color color)
    {
        var r = NewUI(name, parent);
        var t = r.gameObject.AddComponent<Text>();
        t.font = font;
        t.text = s;
        t.fontSize = size;
        t.fontStyle = style;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return r;
    }
}
