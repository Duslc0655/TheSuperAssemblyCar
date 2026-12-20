using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 實測關卡畫面（原則：圖示＋數字，文字收起來）：
///   上方：剩幾公尺、用時／目標（一行）
///   左下：每位乘客一個表情頭像（笑 → 普通 → 難過），貨物一個箱子圖示，顏色＝狀態；淋雨時頭上冒雨滴；底下一條 G 力表
///   右下：小地圖
///   結算：最多 3 張問題卡（圖示＋一句原因＋一句建議），完整數據按「詳細數據」才展開
/// 失敗時：先收掉所有 HUD、上下黑邊＋失敗原因字幕，播 FailCinematic（慢動作運鏡），
/// 播完只留一顆【查看診斷】按鈕，玩家自己點才打開結算（再點一次收起來）。
/// </summary>
public class LevelHud : MonoBehaviour
{
    LevelRunner level;
    Canvas canvas;
    Text info, banner;
    float bannerTimer;
    Image gBar;
    Text gText;
    GameObject resultPanel;

    // 乘客／貨物頭像
    class Slot { public Image icon, badge; public Image[] pics; public Text value; public UiIcon shown; }

    // 開場路線字卡：「委託人 →」＋定位針＋目的地
    RectTransform routeRow;
    CanvasGroup routeGroup;
    Text routeFrom, routeTo;
    Image routePin;
    float routeTimer;
    readonly List<Slot> riderSlots = new List<Slot>();
    readonly List<Slot> loadSlots = new List<Slot>();

    // 小地圖
    Camera mapCam;
    RenderTexture mapRT;
    RectTransform arrow;
    const float MapSize = 75f;

    // 失敗運鏡
    readonly List<GameObject> hudParts = new List<GameObject>();
    bool failCine;
    RectTransform barTop, barBot;
    CanvasGroup caption, diagGroup;
    Button diagBtn;
    Text diagLabel;
    float letter, letterTarget, capAlpha, capTarget, diagAlpha, diagTarget;
    const float LetterboxH = 130f;
    FailCaption funny;   // 失敗大字卡（運鏡結束後蓋上來）

    public void Setup(LevelRunner lv)
    {
        level = lv;
        UiKit.EnsureEventSystem();
        canvas = UiKit.NewCanvas("LevelHud", 70);
        canvas.transform.SetParent(transform, false);
        BuildInfo();
        BuildStatus();
        BuildMinimap();
        ShowRoute(lv.commission.client + "　→", lv.commission.destinationName, new Color(0.3f, 0.8f, 1f));
    }

    // ───────── 上方資訊 ─────────

    void BuildInfo()
    {
        var bg = UiKit.Panel(canvas.transform, "InfoBg", new Color(0f, 0f, 0f, 0.55f));
        UiKit.Anchor(bg.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -16f), new Vector2(520f, 60f));
        IconKit.Add(bg.rectTransform, UiIcon.Clock, Color.white, new Vector2(0f, 0.5f), new Vector2(34f, 0f), 36f);
        info = UiKit.Label(bg.rectTransform, "Info", "", 28, FontStyle.Bold, Color.white);
        info.supportRichText = true;
        info.rectTransform.anchorMin = Vector2.zero; info.rectTransform.anchorMax = Vector2.one;
        info.rectTransform.offsetMin = new Vector2(56f, 0f); info.rectTransform.offsetMax = new Vector2(-10f, 0f);
        hudParts.Add(bg.gameObject);

        var bb = UiKit.Panel(canvas.transform, "BannerBg", new Color(0f, 0f, 0f, 0f));
        UiKit.Anchor(bb.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -100f), new Vector2(1200f, 80f));
        banner = UiKit.Label(bb.rectTransform, "Banner", "", 44, FontStyle.Bold, Color.white);
        UiKit.Stretch(banner.rectTransform);
        banner.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);
        hudParts.Add(bb.gameObject);

        routeRow = UiKit.NewUI("Route", bb.rectTransform);
        UiKit.Stretch(routeRow);
        routeGroup = routeRow.gameObject.AddComponent<CanvasGroup>();
        routeGroup.alpha = 0f;
        routeGroup.blocksRaycasts = false;
        routeFrom = UiKit.Label(routeRow, "From", "", 44, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
        routeFrom.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);
        routeTo = UiKit.Label(routeRow, "To", "", 44, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
        routeTo.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);
        routeFrom.horizontalOverflow = routeTo.horizontalOverflow = HorizontalWrapMode.Overflow;
        routePin = UiPics.Add(routeRow, UiPics.Pin, Color.white, new Vector2(0.5f, 0.5f), Vector2.zero, 62f);
    }

    /// <summary>開場：「林阿嬤 →」📍「住宅區（東）阿嬤家」，整組置中，跟一般字卡一樣淡出。</summary>
    void ShowRoute(string from, string to, Color c)
    {
        if (routeRow == null) return;
        routeFrom.text = from; routeTo.text = to;
        routeFrom.color = routeTo.color = c;
        float wa = routeFrom.preferredWidth, wb = routeTo.preferredWidth;
        const float pin = 62f, g1 = 14f, g2 = 6f;
        float x0 = -(wa + g1 + pin + g2 + wb) * 0.5f;
        UiKit.Anchor(routeFrom.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x0, 0f), new Vector2(wa + 4f, 80f));
        routePin.rectTransform.anchoredPosition = new Vector2(x0 + wa + g1 + pin * 0.5f, 4f);
        UiKit.Anchor(routeTo.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x0 + wa + g1 + pin + g2, 0f), new Vector2(wb + 4f, 80f));
        banner.text = "";
        bannerTimer = 0f;
        routeTimer = 3.5f;
        routeGroup.alpha = 1f;
    }

    public void Banner(string text, Color c)
    {
        if (banner == null || failCine) return;
        banner.text = text;
        banner.color = c;
        bannerTimer = 3.5f;
        routeTimer = 0f;
        if (routeGroup != null) routeGroup.alpha = 0f;
    }

    // ───────── 左下：乘客與貨物頭像 ─────────

    void BuildStatus()
    {
        var m = level.Monitor;
        // 寬度固定＝時速表的寬（VehicleDriver 的時速框：300 × 1.35），時速表疊在正上方剛好對齊；
        // 乘客＋貨物多的時候每一格變窄（最寬 120），少的時候置中
        const float w = 405f;
        int n = m.riders.Count + m.loads.Count;
        float itemW = Mathf.Min(120f, (w - 20f) / Mathf.Max(1, n));
        float x0 = 10f + ((w - 20f) - n * itemW) * 0.5f;
        var bg = UiKit.Panel(canvas.transform, "StatusBg", new Color(0.05f, 0.05f, 0.06f, 0.72f));
        UiKit.Anchor(bg.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f, 24f), new Vector2(w, 196f));
        hudParts.Add(bg.gameObject);
        var pr = bg.rectTransform;

        int k = 0;
        foreach (var r in m.riders) riderSlots.Add(AddSlot(pr, x0 + (k++) * itemW, itemW, UiIcon.FaceHappy, r.spec.name, r.seat == null));
        foreach (var l in m.loads) loadSlots.Add(AddSlot(pr, x0 + (k++) * itemW, itemW, UiIcon.Cargo, l.spec.name, l.box == null, UiPics.Cargo(l.spec.name)));

        // G 力表：一條細條＋數字
        gText = UiKit.Label(pr, "GText", "", 20, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
        UiKit.Anchor(gText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(14f, 10f), new Vector2(90f, 26f));
        var gBg = UiKit.Panel(pr, "GBg", new Color(0.2f, 0.2f, 0.2f, 1f));
        UiKit.Anchor(gBg.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(100f, 17f), new Vector2(w - 116f, 12f));
        gBar = UiKit.Panel(gBg.rectTransform, "G", new Color(0.4f, 0.9f, 0.5f));
        gBar.rectTransform.anchorMin = Vector2.zero; gBar.rectTransform.anchorMax = new Vector2(0f, 1f);
        gBar.rectTransform.pivot = new Vector2(0f, 0.5f);
        gBar.rectTransform.offsetMin = Vector2.zero; gBar.rectTransform.offsetMax = Vector2.zero;
    }

    Slot AddSlot(RectTransform parent, float x, float w, UiIcon icon, string name, bool missing, string[] pics = null)
    {
        var s = new Slot { shown = icon };
        float cx = x + w * 0.5f;
        s.icon = IconKit.Add(parent, icon, IconKit.Level(100f), new Vector2(0f, 1f), new Vector2(cx, -52f), 68f);
        if (pics != null && pics.Length > 0)
        {
            // 有組員的圖就用圖（例：雞蛋和青菜 → 雞蛋＋青菜兩個並排），顏色一樣照狀態變
            s.icon.enabled = false;
            s.pics = new Image[pics.Length];
            float size = pics.Length > 1 ? 54f : 68f;
            for (int j = 0; j < pics.Length; j++)
                s.pics[j] = UiPics.Add(parent, pics[j], IconKit.Level(100f), new Vector2(0f, 1f), new Vector2(cx + (j - (pics.Length - 1) * 0.5f) * 50f, -52f), size);
        }
        s.badge = IconKit.Add(parent, UiIcon.Rain, IconKit.RainColor, new Vector2(0f, 1f), new Vector2(cx + 34f, -22f), 32f);
        s.badge.gameObject.SetActive(false);
        var nm = UiKit.Label(parent, "Name", name, 18, FontStyle.Normal, missing ? new Color(1f, 0.5f, 0.4f) : new Color(1f, 1f, 1f, 0.85f));
        UiKit.Anchor(nm.rectTransform, new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(cx, -92f), new Vector2(w - 6f, 24f));
        nm.horizontalOverflow = HorizontalWrapMode.Overflow;
        s.value = UiKit.Label(parent, "Value", "", 22, FontStyle.Bold, Color.white);
        UiKit.Anchor(s.value.rectTransform, new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(cx, -118f), new Vector2(w - 6f, 28f));
        return s;
    }

    static void SetFill(Image bar, float frac, Color c)
    {
        var r = bar.rectTransform;
        r.anchorMax = new Vector2(Mathf.Clamp01(frac), 1f);
        r.offsetMax = Vector2.zero;
        bar.color = c;
    }

    // ───────── 小地圖 ─────────

    void BuildMinimap()
    {
        mapRT = new RenderTexture(512, 512, 16);
        var camGo = new GameObject("MinimapCamera");
        camGo.transform.SetParent(transform, false);
        mapCam = camGo.AddComponent<Camera>();
        mapCam.orthographic = true;
        mapCam.orthographicSize = MapSize;
        mapCam.clearFlags = CameraClearFlags.SolidColor;
        mapCam.backgroundColor = new Color(0.1f, 0.12f, 0.1f);
        mapCam.targetTexture = mapRT;
        mapCam.nearClipPlane = 1f;
        mapCam.farClipPlane = 400f;
        mapCam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        mapCam.depth = -10;

        var frame = UiKit.Panel(canvas.transform, "MapFrame", new Color(0f, 0f, 0f, 0.8f));
        UiKit.Anchor(frame.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-24f, 24f), new Vector2(330f, 330f));
        hudParts.Add(frame.gameObject);
        var rawGo = UiKit.NewUI("Map", frame.rectTransform);
        var raw = rawGo.gameObject.AddComponent<RawImage>();
        raw.texture = mapRT;
        rawGo.anchorMin = Vector2.zero; rawGo.anchorMax = Vector2.one;
        rawGo.offsetMin = new Vector2(5f, 5f); rawGo.offsetMax = new Vector2(-5f, -5f);

        var a = UiKit.Label(rawGo, "Arrow", "▲", 34, FontStyle.Bold, new Color(1f, 0.25f, 0.2f));
        arrow = a.rectTransform;
        UiKit.Anchor(arrow, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(40f, 40f));
        a.gameObject.AddComponent<Outline>().effectColor = Color.white;

        var n = UiKit.Label(rawGo, "North", "北", 20, FontStyle.Bold, Color.white);
        UiKit.Anchor(n.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(40f, 26f));
    }

    void OnDestroy()
    {
        if (mapRT != null) { mapRT.Release(); Destroy(mapRT); }
    }

    // ───────── 每格 ─────────

    void LateUpdate()
    {
        if (failCine) AnimateCinematicUi(Time.unscaledDeltaTime);
        if (level == null || level.Monitor == null) return;
        var m = level.Monitor;

        if (routeTimer > 0f)
        {
            routeTimer -= Time.deltaTime;
            routeGroup.alpha = Mathf.Clamp01(routeTimer / 0.6f);
        }
        if (bannerTimer > 0f)
        {
            bannerTimer -= Time.deltaTime;
            var c = banner.color; c.a = Mathf.Clamp01(bannerTimer / 0.6f); banner.color = c;
        }

        bool late = level.Elapsed > level.TargetTime;
        info.text = "剩 " + level.DistanceToGoal.ToString("0") + " m　" +
                    (late ? "<color=#ff8a70>" : "") + Diagnosis.Clock(level.Elapsed) + (late ? "</color>" : "") + " / " + Diagnosis.Clock(level.TargetTime) +
                    (Time.time - level.LastRerouteTime < 2.5f ? ""   // 重新規劃路線時不顯示字（藍線自己換掉就好）
                     : level.NavOff > 15f ? "　<color=#ffb050>偏離路線</color>" : "");

        for (int i = 0; i < m.riders.Count && i < riderSlots.Count; i++)
        {
            var r = m.riders[i];
            var s = riderSlots[i];
            if (r.seat == null)
            {
                SetIcon(s, UiIcon.FaceDizzy, IconKit.Level(0f));
                s.value.text = "沒座位";
                s.value.color = new Color(1f, 0.5f, 0.4f);
            }
            else
            {
                SetIcon(s, IconKit.Face(r.comfort), IconKit.Level(r.comfort));
                s.value.text = r.comfort.ToString("0") + "%";
                s.value.color = Color.white;
            }
            s.badge.gameObject.SetActive(!r.covered && m.InRain);
        }
        for (int i = 0; i < m.loads.Count && i < loadSlots.Count; i++)
        {
            var l = m.loads[i];
            var s = loadSlots[i];
            SetIcon(s, UiIcon.Cargo, l.box == null ? IconKit.Level(0f) : IconKit.Level(l.integrity));
            s.value.text = l.box == null ? "沒籃子" : l.integrity.ToString("0") + "%";
            s.value.color = l.box == null ? new Color(1f, 0.5f, 0.4f) : Color.white;
            s.badge.gameObject.SetActive(l.spec.fearsWater && !l.covered && m.InRain);
        }

        float limit = 1f;
        foreach (var r in m.riders) limit = Mathf.Min(limit, r.spec.comfortG);
        gText.text = "G " + m.PassengerG.ToString("0.00");
        SetFill(gBar, m.PassengerG / 1f, m.PassengerG < limit ? new Color(0.4f, 0.9f, 0.5f) : m.PassengerG < limit * 2f ? new Color(1f, 0.8f, 0.3f) : new Color(1f, 0.35f, 0.3f));

        // 小地圖跟著車
        Transform body = level.Car != null ? level.Car.VehicleTransform : null;
        if (body != null && mapCam != null && mapCam.enabled)
        {
            mapCam.transform.position = new Vector3(body.position.x, body.position.y + 150f, body.position.z);
            Vector3 f = body.forward; f.y = 0f;
            float heading = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            arrow.localEulerAngles = new Vector3(0f, 0f, -heading);
        }
    }

    static void SetIcon(Slot s, UiIcon icon, Color c)
    {
        if (s.shown != icon) { s.icon.sprite = IconKit.Get(icon); s.shown = icon; }
        s.icon.color = c;
        if (s.pics != null) foreach (var p in s.pics) if (p != null) p.color = c;
    }

    // ───────── 失敗運鏡 ─────────

    /// <summary>過場演出（小孩反擊）開始時先把 HUD 收起來。</summary>
    public void HideForCutscene()
    {
        foreach (var g in hudParts) if (g != null) g.SetActive(false);
        var city = transform.Find("CityTestDriveCanvas");
        if (city != null) { var c = city.GetComponent<Canvas>(); if (c != null) c.enabled = false; }
        if (level.Car != null) level.Car.showHud = false;
        if (mapCam != null) mapCam.enabled = false;
    }

    void BeginFailCinematic()
    {
        failCine = true;
        // 收掉所有 HUD：關卡資訊、狀態、小地圖、左上的城市面板、車子的時速表
        foreach (var g in hudParts) if (g != null) g.SetActive(false);
        var city = transform.Find("CityTestDriveCanvas");
        if (city != null) { var c = city.GetComponent<Canvas>(); if (c != null) c.enabled = false; }
        if (level.Car != null) level.Car.showHud = false;
        if (mapCam != null) mapCam.enabled = false;

        BuildCinematicUi();
        funny = gameObject.AddComponent<FailCaption>();
        funny.Begin(level, canvas);
        letterTarget = 1f;
        capTarget = 1f;

        var fc = gameObject.AddComponent<FailCinematic>();
        fc.Play(level, OnFailCinematicDone);
    }

    void BuildCinematicUi()
    {
        // 上下黑邊
        barTop = UiKit.Panel(canvas.transform, "LetterboxTop", Color.black).rectTransform;
        barTop.anchorMin = new Vector2(0f, 1f); barTop.anchorMax = new Vector2(1f, 1f);
        barTop.pivot = new Vector2(0.5f, 1f); barTop.anchoredPosition = Vector2.zero; barTop.sizeDelta = new Vector2(0f, 0f);
        barBot = UiKit.Panel(canvas.transform, "LetterboxBottom", Color.black).rectTransform;
        barBot.anchorMin = new Vector2(0f, 0f); barBot.anchorMax = new Vector2(1f, 0f);
        barBot.pivot = new Vector2(0.5f, 0f); barBot.anchoredPosition = Vector2.zero; barBot.sizeDelta = new Vector2(0f, 0f);

        // 下方黑邊裡的字幕：任務失敗＋原因
        var capRoot = UiKit.NewUI("Caption", canvas.transform);
        UiKit.Anchor(capRoot, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(1600f, LetterboxH - 20f));
        caption = capRoot.gameObject.AddComponent<CanvasGroup>();
        caption.alpha = 0f;
        caption.blocksRaycasts = false;
        var head = UiKit.Label(capRoot, "Head", "任務失敗", 40, FontStyle.Bold, new Color(1f, 0.35f, 0.28f));
        UiKit.Anchor(head.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(1600f, 50f));
        string detail = string.IsNullOrEmpty(level.FailDetail) ? level.commission.client : level.FailDetail;
        var sub = UiKit.Label(capRoot, "Detail", detail, 24, FontStyle.Normal, new Color(1f, 1f, 1f, 0.85f));
        UiKit.Anchor(sub.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -56f), new Vector2(1600f, 40f));

        // 運鏡結束後才出現的【查看診斷】
        diagBtn = UiKit.Button(canvas.transform, "DiagBtn", "查看診斷", 32, new Color(0.75f, 0.2f, 0.16f, 1f));
        UiKit.Anchor((RectTransform)diagBtn.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(340f, 72f));
        diagLabel = diagBtn.GetComponentInChildren<Text>();
        diagGroup = diagBtn.gameObject.AddComponent<CanvasGroup>();
        diagGroup.alpha = 0f;
        diagBtn.onClick.AddListener(ToggleResult);
        diagBtn.gameObject.SetActive(false);
    }

    void OnFailCinematicDone()
    {
        letterTarget = 0f;
        capTarget = 0f;
        diagTarget = 1f;
        if (diagBtn != null) diagBtn.gameObject.SetActive(true);
        if (funny != null) funny.Show();
    }

    void AnimateCinematicUi(float dt)
    {
        letter = Mathf.MoveTowards(letter, letterTarget, dt / 0.35f);
        float h = LetterboxH * letter * letter * (3f - 2f * letter);
        if (barTop != null) barTop.sizeDelta = new Vector2(0f, h);
        if (barBot != null) barBot.sizeDelta = new Vector2(0f, h);
        capAlpha = Mathf.MoveTowards(capAlpha, capTarget, dt / 0.4f);
        if (caption != null) caption.alpha = capAlpha;
        diagAlpha = Mathf.MoveTowards(diagAlpha, diagTarget, dt / 0.5f);
        if (diagGroup != null) diagGroup.alpha = diagAlpha;
    }

    bool gearPageShown;

    void ToggleResult()
    {
        // 委託失敗：診斷表單前面先跳一頁「齒輪 −1」
        if (!level.Success && level.commission != null && !gearPageShown)
        {
            gearPageShown = true;
            if (diagBtn != null) diagBtn.gameObject.SetActive(false);
            if (funny != null) funny.SetVisible(false);
            GearUi.FailPage(canvas.transform, level.GearsLeft, level.GearBroke,
                () => { if (diagBtn != null) diagBtn.gameObject.SetActive(true); ToggleResult(); });
            return;
        }
        if (resultPanel == null) BuildResult();
        else resultPanel.SetActive(!resultPanel.activeSelf);
        if (diagLabel != null) diagLabel.text = resultPanel.activeSelf ? "收起診斷" : "查看診斷";
        if (funny != null) funny.SetVisible(!resultPanel.activeSelf);
        if (diagBtn != null) diagBtn.transform.SetAsLastSibling();   // 按鈕要蓋在結算面板上面
    }

    // ───────── 結算 ─────────

    /// <summary>LevelRunner 結算時呼叫：成功直接跳結算；失敗先播運鏡，播完由玩家點【查看診斷】打開。</summary>
    public void ShowResult()
    {
        if (!level.Success && !failCine) { BeginFailCinematic(); return; }
        if (resultPanel != null) { resultPanel.SetActive(true); return; }
        BuildResult();
    }

    void BuildResult()
    {
        var dim = UiKit.Panel(canvas.transform, "ResultDim", new Color(0f, 0f, 0f, 0.55f));
        UiKit.Stretch(dim.rectTransform);
        resultPanel = dim.gameObject;

        var p = UiKit.Panel(dim.rectTransform, "Result", new Color(0.95f, 0.94f, 0.90f, 0.98f));
        UiKit.Anchor(p.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, failCine ? -40f : 0f), new Vector2(1100f, 760f));
        var pr = p.rectTransform;
        Color ink = new Color(0.15f, 0.15f, 0.15f);

        string head = (level.Success ? "送達　" : "任務失敗　") + level.commission.client;
        var t = UiKit.Label(pr, "Head", head, 46, FontStyle.Bold, level.Success ? new Color(0.1f, 0.5f, 0.25f) : new Color(0.75f, 0.2f, 0.15f));
        UiKit.Anchor(t.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -22f), new Vector2(1000f, 60f));

        string stars = level.Success ? new string('★', level.Stars) + new string('☆', 3 - level.Stars) : "差評";
        string sub = stars + "　　符合度 " + Mathf.RoundToInt(level.Spec.matchPercent) + "%　　+" + level.PointsGained + " 點" +
                     (level.Bonus > 0 ? "（bonus " + level.Bonus + "）" : "") + (level.ChallengeBonus > 0 ? "（齒輪挑戰 +" + level.ChallengeBonus + "）" : "") + "　　點數 " + PlayerProgress.Points + "　口碑 " + PlayerProgress.Reputation;
        var s = UiKit.Label(pr, "Sub", sub, 28, FontStyle.Bold, new Color(0.85f, 0.55f, 0.05f));
        UiKit.Anchor(s.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -86f), new Vector2(1000f, 40f));

        // 問題卡（最多 3 張）
        var cardsRoot = UiKit.NewUI("Cards", pr);
        UiKit.Stretch(cardsRoot);
        var cards = Diagnosis.Cards(level);
        const float cw = 320f, gap = 24f;
        float total = cards.Count * cw + (cards.Count - 1) * gap;
        for (int i = 0; i < cards.Count; i++)
            BuildCard(cardsRoot, cards[i], -total * 0.5f + cw * 0.5f + i * (cw + gap), cw);

        // 完整數據（預設收起來）
        var raw = UiKit.Panel(pr, "Detail", new Color(0.95f, 0.94f, 0.90f, 1f));
        raw.rectTransform.anchorMin = Vector2.zero; raw.rectTransform.anchorMax = Vector2.one;
        raw.rectTransform.offsetMin = new Vector2(30f, 176f); raw.rectTransform.offsetMax = new Vector2(-30f, -140f);
        var body = UiKit.Label(raw.rectTransform, "Text", string.Join("\n", level.Report), 21, FontStyle.Normal, ink, TextAnchor.UpperLeft);
        UiKit.Stretch(body.rectTransform);
        body.lineSpacing = 1.05f;
        raw.gameObject.SetActive(false);

        var more = UiKit.Button(pr, "Btn_Detail", "詳細數據", 22, new Color(0.45f, 0.45f, 0.48f, 1f));
        UiKit.Anchor((RectTransform)more.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 118f), new Vector2(220f, 44f));
        var moreLabel = more.GetComponentInChildren<Text>();
        more.onClick.AddListener(() =>
        {
            bool show = !raw.gameObject.activeSelf;
            raw.gameObject.SetActive(show);
            cardsRoot.gameObject.SetActive(!show);
            moreLabel.text = show ? "收起數據" : "詳細數據";
        });

        // 現在買得起的零件
        var afford = new List<string>();
        foreach (var d in PartCatalog.All)
            if (!PlayerProgress.IsUnlocked(d) && d.unlockCost <= PlayerProgress.Points) afford.Add(d.displayName);
        if (afford.Count > 0 && level.Success)   // 失敗頁不顯示「可以解鎖」
        {
            var uc = new Color(0.1f, 0.45f, 0.7f);
            var u = UiKit.Label(pr, "Unlock", string.Join("、", afford), 21, FontStyle.Bold, uc);
            UiKit.Anchor(u.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(18f, 170f), new Vector2(940f, 30f));
            float uw = Mathf.Min(u.preferredWidth, 940f);
            UiPics.Add(pr, UiPics.Unlock, uc, new Vector2(0.5f, 0f), new Vector2(18f - uw * 0.5f - 22f, 186f), 34f);
        }

        // 失敗：只有「回車庫調整」「再跑一次」（不能直接跳下一位委託人）
        bool fail = !level.Success && level.commission != null;
        AddButton(pr, "回車庫調整", new Vector2(fail ? -175f : -350f, 36f), new Color(0.2f, 0.35f, 0.6f), ReturnToFactory, UiPics.WrenchBig);
        AddButton(pr, "再跑一次", new Vector2(fail ? 175f : 0f, 36f), new Color(0.35f, 0.35f, 0.38f), () => TestDriveSession.GoToCity(TestDriveSession.Blueprint, TestDriveSession.NpcDrive), UiPics.Retry);
        if (!fail)
            AddButton(pr, "下一位委託人", new Vector2(350f, 36f), new Color(0.13f, 0.45f, 0.26f), () => TestDriveSession.BackToFactory(true), UiPics.Person);
    }

    /// <summary>回車廠：委託失敗後要先確認（消耗 1 或 0 個齒輪，用完就不再扣）；過關、自由試駕直接回去。</summary>
    void ReturnToFactory()
    {
        var c = level.commission;
        if (level.Success || c == null) { TestDriveSession.BackToFactory(false); return; }
        GearUi.Confirm(canvas.transform, PlayerProgress.Gears(c.id), PlayerProgress.ReturnCost(c.id), () =>
        {
            PlayerProgress.SpendReturn(c.id);   // 齒輪用完也不會重來，照常回車廠
            TestDriveSession.BackToFactory(false);
        }, null);
    }

    void BuildCard(RectTransform parent, Diagnosis.Card c, float x, float w)
    {
        var card = UiKit.Panel(parent, "Card", Color.white);
        UiKit.Anchor(card.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(x, -146f), new Vector2(w, 340f));
        var cr = card.rectTransform;
        // 上方色條
        var strip = UiKit.Panel(cr, "Strip", c.color);
        strip.rectTransform.anchorMin = new Vector2(0f, 1f); strip.rectTransform.anchorMax = new Vector2(1f, 1f);
        strip.rectTransform.pivot = new Vector2(0.5f, 1f);
        strip.rectTransform.offsetMin = new Vector2(0f, -8f); strip.rectTransform.offsetMax = Vector2.zero;

        if (!string.IsNullOrEmpty(c.pic) && UiPics.Get(c.pic) != null) UiPics.Add(cr, c.pic, c.color, new Vector2(0.5f, 1f), new Vector2(0f, -76f), 96f);
        else IconKit.Add(cr, c.icon, c.color, new Vector2(0.5f, 1f), new Vector2(0f, -76f), 96f);
        var title = UiKit.Label(cr, "Title", c.title, 26, FontStyle.Bold, new Color(0.15f, 0.15f, 0.15f));
        UiKit.Anchor(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -134f), new Vector2(w - 24f, 40f));
        var detail = UiKit.Label(cr, "Detail", c.detail, 19, FontStyle.Normal, new Color(0.38f, 0.38f, 0.38f), TextAnchor.UpperCenter);
        UiKit.Anchor(detail.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -180f), new Vector2(w - 28f, 80f));
        if (!string.IsNullOrEmpty(c.fix))
        {
            var fix = UiKit.Label(cr, "Fix", "→ " + c.fix, 21, FontStyle.Bold, new Color(0.10f, 0.42f, 0.70f), TextAnchor.UpperCenter);
            UiKit.Anchor(fix.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 18f), new Vector2(w - 28f, 64f));
        }
    }

    void AddButton(RectTransform parent, string label, Vector2 pos, Color c, UnityEngine.Events.UnityAction onClick, string pic = null)
    {
        var b = UiKit.Button(parent, "Btn_" + label, label, 30, c);
        UiKit.Anchor((RectTransform)b.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), pos, new Vector2(300f, 64f));
        b.onClick.AddListener(onClick);
        if (pic != null) UiPics.AddToButton(b, pic, 38f);
    }
}
