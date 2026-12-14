using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 車廠組裝畫面（照 12/13 的 UI 草圖）：
///   上方中間：負荷條（已用 / 上限），旁邊「?」打開操作說明（F1 也可以）
///   左上：返回訂單、車廠內試駕、點數
///   中間：車子（中鍵拖曳旋轉視角）
///   右上：委託卡（頭像、名字、一句台詞、怪天氣、需求清單：達成綠點、沒達成紅點、會出事的地方橘色三角）
///   下方：分頁「車體／輪胎／配件／外觀」＋零件格子（右上角數字 = 用掉的負荷，主體是 +1 上限；鎖住的顯示鎖頭和點數）
///   右下：駕駛模式切換、GO（出發實測）
/// 邏輯都還是 GridBuilder（放零件、試駕）和 FactoryMenu（出發、訂單）在做，這裡只負責畫面。
/// 委託人頭像：放 Resources/Portraits/c{委託編號}（例如 c1.png，Texture Type 設 Sprite）就會自動換上，沒有就用表情圖示。
/// </summary>
public class AssemblyHud : MonoBehaviour
{
    enum Tab { Body, Wheel, Parts, Equip }
    static readonly string[] TabNames = { "車體", "輪胎", "配件", "配備" };

    // 車體分頁裡再分三塊：基底（底盤）、主體（方塊主體、薄板）、外觀（車漆、貼紙）
    enum BodySub { Base, Body, Look }
    static readonly string[] BodySubNames = { "基底", "主體", "外觀" };
    BodySub bodySub = BodySub.Base;

    // 顏色
    static readonly Color Panel = new Color(0.08f, 0.08f, 0.09f, 0.86f);
    static readonly Color TileCol = new Color(0.20f, 0.21f, 0.23f, 1f);
    static readonly Color TileSel = new Color(0.24f, 0.55f, 0.32f, 1f);
    static readonly Color TabOff = new Color(0.16f, 0.16f, 0.18f, 0.92f);
    static readonly Color TabOn = new Color(0.24f, 0.55f, 0.32f, 1f);
    static readonly Color Good = new Color(0.40f, 0.90f, 0.50f);
    static readonly Color Bad = new Color(1f, 0.38f, 0.32f);
    static readonly Color Warn = new Color(1f, 0.70f, 0.25f);
    static readonly Color Dim = new Color(1f, 1f, 1f, 0.55f);
    static readonly Color Go = new Color(0.16f, 0.58f, 0.30f, 1f);

    FactoryMenu menu;
    GridBuilder builder;
    Canvas canvas;
    GameObject root, driveRoot;

    // 上方
    RectTransform loadFill;
    Image loadFillImg;
    Text loadText, pointsText;
    GameObject guideBox;
    GameObject guideHint;           // 第一次進來：箭頭提示打開操作說明
    RectTransform guideHintRect;
    Vector2 guideHintPos;
    const string GuideSeenKey = "SAC_GuideSeen";
    GameObject flashBox;
    Text flashText;
    float flashUntil;
    string lastHint = "";

    // 委託卡
    Text cardName, cardSub, cardQuote, cardList;
    Image portrait;
    RectTransform weatherRow;
    int cardFor = -1;
    RectTransform cardRect, needLabel;
    GameObject cardHeader;          // 頭像、名字、台詞、怪天氣（收起時藏起來）
    Text foldText;
    static bool cardFolded = true;  // 預設收起來（只剩需求）；換場景回來也記得

    // 下方
    Button[] tabBtns;
    RectTransform tileArea;
    RectTransform area;   // 這次格子要畫在哪（車體分頁時是右邊那一塊，左邊放「基底／主體／外觀」）
    Text tipText;
    Text driveText;
    Tab tab = Tab.Body;
    Tab builtTab = (Tab)(-1);
    int lastSelected = -1;
    readonly List<TileView> tiles = new List<TileView>();
    string hoverTip;

    float nextRefresh;

    class TileView
    {
        public int part = -1;          // 零件編號（PartCatalog.All）；外觀格子是 -1
        public int paint = -1, sticker = -1;
        public int eqBig = -1, eqSmall = -1;   // 配備分頁：大的（等級）、小的（勾選）
        public string chassis;                 // 底盤清單：底盤代號
        public string tire;                    // 輪胎分頁：輪胎代號
        public Text level;                     // 配備等級的字
        public Button btn;
        public GameObject lockObj;
        public Text badge;
        public Image frame;
        public GameObject sel;        // 選中時的白框
    }

    // ───────── 建立 ─────────

    public void Init(FactoryMenu m, GridBuilder b)
    {
        menu = m;
        builder = b;
        canvas = UiKit.NewCanvas("AssemblyHudCanvas", 55);
        canvas.transform.SetParent(transform, false);

        root = UiKit.NewUI("Assembly", canvas.transform).gameObject;
        UiKit.Stretch((RectTransform)root.transform);
        BuildTop(root.transform);
        BuildCard(root.transform);
        BuildBottom(root.transform);
        BuildGo(root.transform);

        // 試駕中：只留一顆回去的按鈕
        driveRoot = UiKit.NewUI("TestDrive", canvas.transform).gameObject;
        UiKit.Stretch((RectTransform)driveRoot.transform);
        var back = UiKit.Button(driveRoot.transform, "Back", "T　回到組裝", 26, new Color(0.25f, 0.25f, 0.28f, 0.95f));
        UiKit.Anchor((RectTransform)back.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(240f, 64f));
        back.onClick.AddListener(() => { if (builder != null) builder.ToggleTestDriveFromUI(); });

        root.SetActive(false);
        driveRoot.SetActive(false);
    }

    void BuildTop(Transform parent)
    {
        // 負荷條
        var bar = UiKit.Panel(parent, "LoadBar", Panel);
        UiKit.Anchor(bar.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-30f, -22f), new Vector2(760f, 58f));
        var track = UiKit.Panel(bar.rectTransform, "Track", new Color(1f, 1f, 1f, 0.10f));
        track.rectTransform.anchorMin = Vector2.zero; track.rectTransform.anchorMax = Vector2.one;
        track.rectTransform.offsetMin = new Vector2(8f, 8f); track.rectTransform.offsetMax = new Vector2(-8f, -8f);
        loadFillImg = UiKit.Panel(track.rectTransform, "Fill", Good);
        loadFill = loadFillImg.rectTransform;
        loadFill.anchorMin = Vector2.zero; loadFill.anchorMax = new Vector2(0f, 1f);
        loadFill.offsetMin = loadFill.offsetMax = Vector2.zero;
        loadText = UiKit.Label(bar.rectTransform, "Text", "", 26, FontStyle.Bold, Color.white);
        loadText.supportRichText = true;
        UiKit.Stretch(loadText.rectTransform);
        var sh = loadText.gameObject.AddComponent<Shadow>(); sh.effectColor = new Color(0, 0, 0, 0.8f);

        // ?
        var help = UiKit.Button(parent, "Help", "?", 34, new Color(0.25f, 0.25f, 0.28f, 0.95f));
        UiKit.Anchor((RectTransform)help.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(390f, -22f), new Vector2(58f, 58f));
        help.onClick.AddListener(ToggleGuide);

        // 第一次進來：箭頭指著「?」，打開過操作說明就不再出現
        var gh = UiKit.Panel(parent, "GuideHint", new Color(1f, 0.86f, 0.3f, 0.97f));
        gh.raycastTarget = false;
        guideHintPos = new Vector2(390f, -92f);
        UiKit.Anchor(gh.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), guideHintPos, new Vector2(300f, 92f));
        var ght = UiKit.Label(gh.rectTransform, "Text", "▲\n第一次玩？點「?」看操作說明", 21, FontStyle.Bold, new Color(0.12f, 0.1f, 0.12f));
        UiKit.Stretch(ght.rectTransform);
        guideHint = gh.gameObject;
        guideHintRect = gh.rectTransform;
        guideHint.SetActive(PlayerPrefs.GetInt(GuideSeenKey, 0) == 0);

        // 操作說明（預設收起來）
        var g = UiKit.Panel(parent, "Guide", new Color(0f, 0f, 0f, 0.78f));
        UiKit.Anchor(g.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -92f), new Vector2(860f, 210f));
        var gt = UiKit.Label(g.rectTransform, "Text",
            "<color=#ffd27a>左鍵</color> 放零件　<color=#ffd27a>右鍵</color> 拿掉　<color=#ffd27a>中鍵拖曳</color> 轉視角　<color=#ffd27a>滾輪</color> 拉近\n" +
            "<color=#ffd27a>1–0</color> 換零件　<color=#ffd27a>T</color> 車廠內試駕（WASD 開、Shift 煞車）\n" +
            "<color=#ffd27a>Q</color> 垂直轉　<color=#ffd27a>E</color> 水平轉（薄板：平放／直立，會貼在滑鼠點的那一面）\n" +
            "紅框外不能放零件（<color=#ffd27a>H</color> 隱藏／顯示紅框）；負荷條滿了要先拿掉零件。\n右上角的清單全部變綠就可以按 <color=#7be38f>GO</color>！",
            22, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
        gt.supportRichText = true;
        gt.rectTransform.anchorMin = Vector2.zero; gt.rectTransform.anchorMax = Vector2.one;
        gt.rectTransform.offsetMin = new Vector2(24f, 10f); gt.rectTransform.offsetMax = new Vector2(-24f, -10f);
        guideBox = g.gameObject;
        guideBox.SetActive(false);

        // 提示訊息（放不下、解鎖、還不能出發……）
        var f = UiKit.Panel(parent, "Flash", new Color(0.35f, 0.08f, 0.06f, 0.92f));
        UiKit.Anchor(f.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-30f, -92f), new Vector2(760f, 64f));
        flashText = UiKit.Label(f.rectTransform, "Text", "", 22, FontStyle.Bold, Color.white);
        flashText.rectTransform.anchorMin = Vector2.zero; flashText.rectTransform.anchorMax = Vector2.one;
        flashText.rectTransform.offsetMin = new Vector2(16f, 4f); flashText.rectTransform.offsetMax = new Vector2(-16f, -4f);
        flashBox = f.gameObject;
        flashBox.SetActive(false);

        // 左上：返回訂單、試駕、點數
        var orders = UiKit.Button(parent, "Orders", "‹ 訂單", 24, new Color(0.25f, 0.25f, 0.28f, 0.95f));
        UiKit.Anchor((RectTransform)orders.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -22f), new Vector2(150f, 58f));
        orders.onClick.AddListener(() => menu.OpenOrders());
        var drive = UiKit.Button(parent, "Try", "試駕 T", 24, new Color(0.25f, 0.25f, 0.28f, 0.95f));
        UiKit.Anchor((RectTransform)drive.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(184f, -22f), new Vector2(150f, 58f));
        drive.onClick.AddListener(() => { if (builder != null) builder.ToggleTestDriveFromUI(); });
        pointsText = UiKit.Label(parent, "Points", "", 24, FontStyle.Bold, new Color(1f, 0.85f, 0.45f), TextAnchor.MiddleLeft);
        UiKit.Anchor(pointsText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -86f), new Vector2(320f, 36f));
        pointsText.gameObject.AddComponent<Shadow>().effectColor = new Color(0, 0, 0, 0.8f);

        if (ShowTestSave) BuildTestSave(parent);
    }

    // ───────── 測試用：存檔／讀檔（正式版把 ShowTestSave 改成 false 就會消失） ─────────
    // 存在電腦的使用者資料夾（CarLibrary，不會進 Git），有 3 格。F5 存到第 1 格、F9 讀第 1 格。
    // 不檢查能不能開，組到一半也能存；車漆、貼紙也會一起存。

    public static bool ShowTestSave = true;
    const int TestSlots = 3;
    Text[] slotText;

    static string SlotName(int i) { return "TEST_" + (i + 1); }

    void BuildTestSave(Transform parent)
    {
        var box = UiKit.Panel(parent, "TestSave", new Color(0.30f, 0.22f, 0.05f, 0.85f));
        UiKit.Anchor(box.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -128f), new Vector2(310f, 46f + (TestSlots + 1) * 50f));
        var head = UiKit.Label(box.rectTransform, "Head", "測試存檔（F5 存 / F9 讀 第 1 格）", 17, FontStyle.Bold, new Color(1f, 0.85f, 0.45f), TextAnchor.MiddleLeft);
        UiKit.Anchor(head.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -6f), new Vector2(290f, 30f));
        slotText = new Text[TestSlots];
        for (int i = 0; i < TestSlots; i++)
        {
            int k = i;
            float y = -40f - i * 50f;
            slotText[i] = UiKit.Label(box.rectTransform, "Slot" + i, "", 18, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            UiKit.Anchor(slotText[i].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(150f, 44f));
            var sv = UiKit.Button(box.rectTransform, "Save" + i, "存", 20, new Color(0.20f, 0.45f, 0.70f, 1f));
            UiKit.Anchor((RectTransform)sv.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(166f, y), new Vector2(64f, 42f));
            sv.onClick.AddListener(() => SaveSlot(k));
            var ld = UiKit.Button(box.rectTransform, "Load" + i, "讀", 20, new Color(0.25f, 0.50f, 0.30f, 1f));
            UiKit.Anchor((RectTransform)ld.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(236f, y), new Vector2(64f, 42f));
            ld.onClick.AddListener(() => LoadSlot(k));
        }
        // 範例轎車（8×5×3）：看自動車殼效果用
        var smp = UiKit.Button(box.rectTransform, "Sample", "讀範例轎車（8×5×3）", 18, new Color(0.55f, 0.30f, 0.60f, 1f));
        UiKit.Anchor((RectTransform)smp.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -40f - TestSlots * 50f), new Vector2(286f, 42f));
        smp.onClick.AddListener(() => { if (builder == null) return; builder.LoadBlueprint(SampleSedan()); Flash("已讀取範例轎車"); });
        RefreshSlots();
    }

    void RefreshSlots()
    {
        if (slotText == null) return;
        for (int i = 0; i < TestSlots; i++)
        {
            var bp = CarLibrary.Load(SlotName(i));
            slotText[i].text = "第 " + (i + 1) + " 格　" + (bp != null ? "<color=#9fe3a8>" + bp.blocks.Count + " 個零件</color>" : "<color=#999999>空</color>");
            slotText[i].supportRichText = true;
        }
    }

    void SaveSlot(int i)
    {
        if (builder == null || builder.IsTestDriving) return;
        var bp = new CarBlueprint { name = SlotName(i), paint = builder.paint, sticker = builder.sticker, equip = builder.equip.Clone() };
        foreach (var kv in builder.Blocks)
        {
            var info = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (info == null || info.def == null) continue;
            bp.blocks.Add(BlueprintBlock.From(kv.Key, info.def, kv.Value.GetComponent<BlockInfo>().rot));
        }
        if (bp.blocks.Count == 0) { Flash("格子上沒有零件，不用存"); return; }
        CarLibrary.Save(bp);
        RefreshSlots();
        Flash("已存到第 " + (i + 1) + " 格（" + bp.blocks.Count + " 個零件）");
    }

    /// <summary>範例轎車（半格網格，寬 10、高 6、長 16）：
    /// 下層 2×2×2 主體＋嵌在車身裡的輪胎；中層車門、引擎蓋（引擎藏在薄板下面）、後車廂；
    /// 上層車艙用薄板做：兩側直立的牆（側窗）、前後斜的玻璃、平的車頂；座椅（1×2×1）在車艙裡。
    /// 配備：操縱 Lv1、懸吊 Lv1、大燈。</summary>
    public static CarBlueprint SampleSedan()
    {
        var bp = new CarBlueprint { name = "SampleSedan", paint = 1, sticker = 0 };
        bp.equip.steer = 1; bp.equip.susp = 1; bp.equip.lights = true;
        System.Action<int, int, int, string> add = (x, y, z, part) => bp.blocks.Add(new BlueprintBlock { x = x, y = y, z = z, part = part });
        System.Action<int, int, int, int> slab = (x, y, z, axis) =>
        {
            var b = new BlueprintBlock { x = x, y = y, z = z, part = "BodyHalf" };
            b.SetRotation(PartDef.SlabRotation(axis));
            bp.blocks.Add(b);
        };
        // 下層（y 0–1）：全寬車身，輪胎嵌在最外兩欄
        for (int z = -8; z <= 6; z += 2)
        {
            bool wheelRow = z == -6 || z == 4;
            add(-5, 0, z, wheelRow ? "Wheel" : "Body");
            add(3, 0, z, wheelRow ? "Wheel" : "Body");
            for (int x = -3; x <= 1; x += 2) add(x, 0, z, "Body");
        }
        // 中層（y 2–3）：兩側車門一整排；引擎蓋、後車廂
        for (int z = -8; z <= 6; z += 2) { add(-5, 2, z, "Body"); add(3, 2, z, "Body"); }
        for (int x = -3; x <= 1; x += 2)
        {
            add(x, 2, -8, "Body"); add(x, 2, -6, "Body");                 // 後車廂
            add(x, 2, 6, "Body");                                          // 車頭
            if (x == -1) { add(-1, 2, 4, "Engine"); slab(-1, 3, 4, 1); }   // 引擎藏在引擎蓋（薄板）下面
            else add(x, 2, 4, "Body");
        }
        // 車艙裡：座椅、方向盤
        add(-2, 2, 1, "Interior"); add(1, 2, 1, "Interior");
        add(-2, 2, -3, "Interior"); add(1, 2, -3, "Interior");
        // 上層車艙（y 4–5）：兩側直立薄板站在車門上（側窗）、前後一層平放薄板（斜玻璃的底）、車頂
        for (int z = -4; z <= 2; z += 2) { slab(-4, 4, z, 0); slab(3, 4, z, 0); }
        for (int x = -3; x <= 1; x += 2)
        {
            slab(x, 4, 2, 1);                                      // 擋風玻璃底
            slab(x, 4, -4, 1);                                     // 後窗底
            for (int z = -4; z <= 2; z += 2) slab(x, 5, z, 1);    // 車頂
        }
        return bp;
    }

    void LoadSlot(int i)
    {
        if (builder == null) return;
        var bp = CarLibrary.Load(SlotName(i));
        if (bp == null) { Flash("第 " + (i + 1) + " 格是空的"); return; }
        builder.LoadBlueprint(bp);
        Flash("已讀取第 " + (i + 1) + " 格（" + bp.blocks.Count + " 個零件）");
    }

    void BuildCard(Transform parent)
    {
        var card = UiKit.Panel(parent, "Card", new Color(0.96f, 0.95f, 0.91f, 0.97f));
        UiKit.Anchor(card.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -22f), new Vector2(470f, 660f));
        var cr = card.rectTransform;
        cardRect = cr;
        Color ink = new Color(0.15f, 0.15f, 0.15f), gray = new Color(0.45f, 0.45f, 0.45f);

        // 上半部（收起時整塊藏起來）
        var hd = UiKit.NewUI("Header", cr);
        UiKit.Stretch(hd);
        cardHeader = hd.gameObject;

        var pf = UiKit.Panel(hd, "PortraitFrame", new Color(0.85f, 0.83f, 0.78f));
        UiKit.Anchor(pf.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -18f), new Vector2(120f, 120f));
        portrait = UiKit.Panel(pf.rectTransform, "Portrait", Color.white);
        portrait.preserveAspect = true;
        portrait.rectTransform.anchorMin = Vector2.zero; portrait.rectTransform.anchorMax = Vector2.one;
        portrait.rectTransform.offsetMin = new Vector2(6f, 6f); portrait.rectTransform.offsetMax = new Vector2(-6f, -6f);

        cardName = UiKit.Label(hd, "Name", "", 34, FontStyle.Bold, ink, TextAnchor.MiddleLeft);
        UiKit.Anchor(cardName.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(152f, -20f), new Vector2(300f, 46f));
        cardSub = UiKit.Label(hd, "Sub", "", 20, FontStyle.Normal, new Color(0.32f, 0.32f, 0.32f), TextAnchor.UpperLeft);
        UiKit.Anchor(cardSub.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(152f, -68f), new Vector2(300f, 70f));

        cardQuote = UiKit.Label(hd, "Quote", "", 20, FontStyle.Normal, new Color(0.25f, 0.22f, 0.18f), TextAnchor.UpperLeft);
        UiKit.Anchor(cardQuote.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -148f), new Vector2(434f, 76f));

        var wl = UiKit.Label(hd, "WeatherLabel", "怪天氣", 18, FontStyle.Bold, gray, TextAnchor.MiddleLeft);
        UiKit.Anchor(wl.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -226f), new Vector2(200f, 24f));
        weatherRow = UiKit.NewUI("Weather", hd);
        UiKit.Anchor(weatherRow, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -250f), new Vector2(434f, 80f));

        var nl = UiKit.Label(cr, "NeedLabel", "需求", 18, FontStyle.Bold, gray, TextAnchor.MiddleLeft);
        UiKit.Anchor(nl.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -338f), new Vector2(200f, 24f));
        needLabel = nl.rectTransform;
        cardList = UiKit.Label(cr, "List", "", 21, FontStyle.Normal, ink, TextAnchor.UpperLeft);
        cardList.supportRichText = true;
        cardList.lineSpacing = 1.25f;
        UiKit.Anchor(cardList.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -366f), new Vector2(434f, 280f));

        // 收起／展開
        var fold = UiKit.Button(cr, "Fold", "", 18, new Color(0.55f, 0.53f, 0.48f, 1f));
        UiKit.Anchor((RectTransform)fold.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-10f, -10f), new Vector2(96f, 36f));
        foldText = fold.GetComponentInChildren<Text>();
        fold.onClick.AddListener(() => { cardFolded = !cardFolded; ApplyFold(); });
        ApplyFold();
    }

    void ApplyFold()
    {
        cardHeader.SetActive(!cardFolded);
        foldText.text = cardFolded ? "展開 ▼" : "收起 ▲";
        needLabel.anchoredPosition = new Vector2(18f, cardFolded ? -16f : -338f);
        cardList.rectTransform.anchoredPosition = new Vector2(18f, cardFolded ? -46f : -366f);
        FitCard();
    }

    // 收起時卡片高度跟著需求清單的行數走；展開時固定
    void FitCard()
    {
        float h = cardFolded ? 46f + cardList.preferredHeight + 18f : 660f;
        if (Mathf.Abs(cardRect.sizeDelta.y - h) > 0.5f) cardRect.sizeDelta = new Vector2(cardRect.sizeDelta.x, h);
    }

    void BuildBottom(Transform parent)
    {
        // 分頁
        tabBtns = new Button[TabNames.Length];
        for (int i = 0; i < TabNames.Length; i++)
        {
            int k = i;
            var b = UiKit.Button(parent, "Tab" + i, TabNames[i], 28, TabOff);
            UiKit.Anchor((RectTransform)b.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f + i * 186f, 226f), new Vector2(180f, 60f));
            b.onClick.AddListener(() => SetTab((Tab)k));
            tabBtns[i] = b;
        }

        // 零件格子
        var p = UiKit.Panel(parent, "Tiles", Panel);
        var pr = p.rectTransform;
        pr.anchorMin = new Vector2(0f, 0f); pr.anchorMax = new Vector2(1f, 0f);
        pr.pivot = new Vector2(0f, 0f);
        pr.offsetMin = new Vector2(24f, 24f);
        pr.offsetMax = new Vector2(-300f, 226f);
        tileArea = pr;

        // 零件說明（滑鼠停在格子上）
        tipText = UiKit.Label(parent, "Tip", "", 21, FontStyle.Normal, Color.white, TextAnchor.LowerLeft);
        tipText.gameObject.AddComponent<Shadow>().effectColor = new Color(0, 0, 0, 0.9f);
        UiKit.Anchor(tipText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(800f, 230f), new Vector2(780f, 56f));
    }

    void BuildGo(Transform parent)
    {
        var d = UiKit.Button(parent, "Drive", "", 22, new Color(0.25f, 0.25f, 0.28f, 0.95f));
        UiKit.Anchor((RectTransform)d.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-24f, 190f), new Vector2(252f, 56f));
        driveText = d.GetComponentInChildren<Text>();
        d.onClick.AddListener(() => menu.ToggleDriveFromUI());

        var go = UiKit.Button(parent, "Go", "", 30, Go);
        UiKit.Anchor((RectTransform)go.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-24f, 24f), new Vector2(252f, 154f));
        var t = go.GetComponentInChildren<Text>();
        t.supportRichText = true;
        t.text = "<size=72>GO</size>\n<size=22>出發實測</size>";
        t.lineSpacing = 0.9f;
        go.onClick.AddListener(() => menu.DepartFromUI());
    }

    // ───────── 零件分類 ─────────

    static Tab TabOf(PartType t)
    {
        switch (t)
        {
            case PartType.Body:
            case PartType.BodyHalf:
            case PartType.BodyBeam:
            case PartType.BodySmall:
                return Tab.Body;
            case PartType.Wheel:
            case PartType.BigWheel:
            case PartType.Suspension:
            case PartType.Steering:
                return Tab.Wheel;
            default:
                return Tab.Parts;
        }
    }

    void SetTab(Tab t)
    {
        tab = t;
        for (int i = 0; i < tabBtns.Length; i++)
            UiKit.SetButtonColor(tabBtns[i], i == (int)t ? TabOn : TabOff);
        BuildTiles();
    }

    void BuildTiles()
    {
        builtTab = tab;
        for (int i = tileArea.childCount - 1; i >= 0; i--) Destroy(tileArea.GetChild(i).gameObject);
        area = tileArea;
        tiles.Clear();
        hoverTip = null;

        if (tab == Tab.Equip) { BuildEquip(); RefreshTiles(); return; }
        if (tab == Tab.Body)
        {
            BuildBodySubTabs();
            if (bodySub == BodySub.Base) { BuildChassis(); RefreshTiles(); return; }
            if (bodySub == BodySub.Look) { BuildLook(); RefreshTiles(); return; }
            // 主體：下面照一般零件格子畫（方塊主體、薄板）
        }
        if (tab == Tab.Wheel) { BuildTires(); RefreshTiles(); return; }

        const float w = 150f, h = 174f, gap = 14f;
        int n = 0;
        for (int i = 0; i < PartCatalog.All.Length; i++)
        {
            var d = PartCatalog.All[i];
            if (TabOf(d.type) != tab) continue;
            tiles.Add(PartTile(i, d, new Vector2(14f + n * (w + gap), 14f), new Vector2(w, h)));
            n++;
        }
        RefreshTiles();
    }

    TileView PartTile(int index, PartDef d, Vector2 pos, Vector2 size)
    {
        var tv = new TileView { part = index };
        var b = UiKit.Button(area, "Part_" + d.type, "", 18, TileCol);
        var r = (RectTransform)b.transform;
        UiKit.Anchor(r, Vector2.zero, Vector2.zero, pos, size);
        tv.btn = b;
        tv.frame = b.GetComponent<Image>();
        b.onClick.AddListener(() => { builder.SelectPart(index); RefreshTiles(); });
        Hover(b.gameObject, d.displayName + "：" + d.description);

        // 圖示（美術的零件圖；沒有就用零件顏色的方塊）
        var tex = PartIconSet.Get(d.type);
        if (tex != null)
        {
            // 外框固定大小，圖照比例塞進去
            var box = UiKit.NewUI("IconBox", r);
            UiKit.Anchor(box, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(size.x - 34f, size.x - 34f));
            var ri = UiKit.NewUI("Icon", box).gameObject.AddComponent<RawImage>();
            ri.texture = tex;
            ri.raycastTarget = false;
            UiKit.Stretch(ri.rectTransform);
            var f = ri.gameObject.AddComponent<AspectRatioFitter>();
            f.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            f.aspectRatio = tex.width / (float)Mathf.Max(1, tex.height);
        }
        else if (d.IsBodyPiece)
        {
            // 車身零件：照實際比例畫一個有厚度的小方塊（正面＋往右上的深度）
            Vector3 sz = new Vector3(d.Footprint.x, d.Footprint.y, d.Footprint.z) * 0.5f;
            float u = 84f, depth = 28f * sz.z;
            Vector2 front = new Vector2(u * sz.x, u * sz.y);
            Vector2 basePos = new Vector2(-depth * 0.5f, -24f - (u - front.y) * 0.5f - depth * 0.5f);
            var back = UiKit.Panel(r, "IconBack", d.color * 0.7f);
            back.raycastTarget = false;
            UiKit.Anchor(back.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), basePos + new Vector2(depth, depth), front);
            var face = UiKit.Panel(r, "Icon", d.color);
            face.raycastTarget = false;
            UiKit.Anchor(face.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), basePos, front);
        }
        else
        {
            var sq = UiKit.Panel(r, "Icon", d.color);
            sq.raycastTarget = false;
            UiKit.Anchor(sq.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(80f, 80f));
        }

        var name = UiKit.Label(r, "Name", d.displayName, 22, FontStyle.Bold, Color.white);
        UiKit.Anchor(name.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(size.x, 30f));

        // 右上角：負荷
        var bd = UiKit.Panel(r, "Badge", new Color(0f, 0f, 0f, 0.55f));
        bd.raycastTarget = false;
        UiKit.Anchor(bd.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-4f, -4f), new Vector2(46f, 30f));
        tv.badge = UiKit.Label(bd.rectTransform, "N", "", 20, FontStyle.Bold, Color.white);
        UiKit.Stretch(tv.badge.rectTransform);
        if (d.loadCapacity > 0f) { tv.badge.text = "+" + d.loadCapacity.ToString("0.#"); tv.badge.color = Good; }
        else tv.badge.text = d.load.ToString("0.#");

        // 左上角：快捷鍵
        string key = index < 9 ? (index + 1).ToString() : index == 9 ? "0" : "";
        if (key.Length > 0)
        {
            var k = UiKit.Label(r, "Key", key, 18, FontStyle.Bold, Dim, TextAnchor.UpperLeft);
            UiKit.Anchor(k.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(8f, -4f), new Vector2(30f, 24f));
        }

        // 鎖住：變暗＋鎖頭＋點數
        var lk = UiKit.Panel(r, "Lock", new Color(0f, 0f, 0f, 0.62f));
        lk.raycastTarget = false;
        UiKit.Stretch(lk.rectTransform);
        Padlock(lk.rectTransform, new Vector2(0f, 22f));
        var cost = UiKit.Label(lk.rectTransform, "Cost", d.unlockCost + " 點解鎖", 20, FontStyle.Bold, new Color(1f, 0.85f, 0.45f));
        UiKit.Anchor(cost.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -30f), new Vector2(size.x, 28f));
        tv.lockObj = lk.gameObject;
        tv.sel = SelFrame(r);
        return tv;
    }

    // 選中時的白框（四條細邊）
    static GameObject SelFrame(RectTransform parent)
    {
        var f = UiKit.NewUI("Selected", parent);
        UiKit.Stretch(f);
        const float t = 4f;
        void E(Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var i = UiKit.Panel(f, "E", Color.white);
            i.raycastTarget = false;
            i.rectTransform.anchorMin = aMin; i.rectTransform.anchorMax = aMax;
            i.rectTransform.offsetMin = oMin; i.rectTransform.offsetMax = oMax;
        }
        E(new Vector2(0, 1), new Vector2(1, 1), new Vector2(-t, 0), new Vector2(t, t));
        E(new Vector2(0, 0), new Vector2(1, 0), new Vector2(-t, -t), new Vector2(t, 0));
        E(new Vector2(0, 0), new Vector2(0, 1), new Vector2(-t, 0), new Vector2(0, 0));
        E(new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 0), new Vector2(t, 0));
        f.gameObject.SetActive(false);
        return f.gameObject;
    }

    // 用幾個長方形拼一個鎖頭（不需要圖檔）
    static void Padlock(RectTransform parent, Vector2 c)
    {
        Color col = new Color(0.95f, 0.95f, 0.95f);
        void R(string n, Vector2 p, Vector2 s)
        {
            var i = UiKit.Panel(parent, n, col);
            i.raycastTarget = false;
            UiKit.Anchor(i.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), c + p, s);
        }
        R("Body", new Vector2(0f, -10f), new Vector2(44f, 34f));
        R("ArcL", new Vector2(-14f, 14f), new Vector2(7f, 22f));
        R("ArcR", new Vector2(14f, 14f), new Vector2(7f, 22f));
        R("ArcT", new Vector2(0f, 25f), new Vector2(35f, 7f));
        var hole = UiKit.Panel(parent, "Hole", new Color(0.15f, 0.15f, 0.15f));
        hole.raycastTarget = false;
        UiKit.Anchor(hole.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), c + new Vector2(0f, -10f), new Vector2(7f, 14f));
    }

    void BuildLook()
    {
        var l1 = UiKit.Label(area, "PaintLabel", "車漆", 22, FontStyle.Bold, Dim, TextAnchor.MiddleLeft);
        UiKit.Anchor(l1.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -14f), new Vector2(80f, 76f));
        for (int i = 0; i < CarDecor.Paints.Length; i++)
        {
            int k = i;
            var tv = new TileView { paint = i };
            var b = UiKit.Button(area, "Paint" + i, i == 0 ? "原色" : "", 16, CarDecor.Paints[i]);
            UiKit.Anchor((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(100f + i * 86f, -14f), new Vector2(76f, 76f));
            var lb = b.GetComponentInChildren<Text>(); lb.color = new Color(0.15f, 0.15f, 0.15f);
            b.onClick.AddListener(() => { builder.SetLook(k, builder.sticker); RefreshTiles(); });
            Hover(b.gameObject, "車漆：" + CarDecor.PaintNames[i] + "（只塗主體，不影響性能）");
            tv.btn = b;
            tv.frame = b.GetComponent<Image>();
            tv.sel = SelFrame((RectTransform)b.transform);
            tiles.Add(tv);
        }

        var l2 = UiKit.Label(area, "StickerLabel", "貼紙", 22, FontStyle.Bold, Dim, TextAnchor.MiddleLeft);
        UiKit.Anchor(l2.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -104f), new Vector2(80f, 76f));
        for (int i = 0; i < CarDecor.Stickers.Length; i++)
        {
            int k = i;
            var tv = new TileView { sticker = i };
            var b = UiKit.Button(area, "Sticker" + i, i == 0 ? "不貼" : "", 18, TileCol);
            UiKit.Anchor((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(100f + i * 86f, -104f), new Vector2(76f, 76f));
            if (i > 0) IconKit.Add(b.transform, CarDecor.Stickers[i], CarDecor.StickerColors[i], new Vector2(0.5f, 0.5f), Vector2.zero, 56f);
            b.onClick.AddListener(() => { builder.SetLook(builder.paint, k); RefreshTiles(); });
            Hover(b.gameObject, "貼紙：" + CarDecor.StickerNames[i] + "（貼在車身兩側）");
            tv.btn = b;
            tv.frame = b.GetComponent<Image>();
            tv.sel = SelFrame((RectTransform)b.transform);
            tiles.Add(tv);
        }
    }

    // ───────── 配備（固定配件）─────────
    // 左邊：操縱、懸吊、固定（－／＋ 調等級）；右邊：小配件（點一下裝上／拿掉）。每一級、每一個都佔負荷。

    void BuildEquip()
    {
        for (int i = 0; i < EquipmentCatalog.BigNames.Length; i++)
        {
            int k = i;
            float y = -12f - i * 62f;
            var tv = new TileView { eqBig = i };
            var name = UiKit.Label(area, "EqName" + i, EquipmentCatalog.BigNames[i], 24, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
            UiKit.Anchor(name.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, y), new Vector2(80f, 54f));
            Hover(name.gameObject, EquipmentCatalog.BigNames[i] + "：" + EquipmentCatalog.BigDesc[i] + "（每級負荷 " + EquipmentCatalog.BigLoad[i].ToString("0.#") + "）");
            name.raycastTarget = true;
            var minus = UiKit.Button(area, "EqMinus" + i, "－", 28, TileCol);
            UiKit.Anchor((RectTransform)minus.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(100f, y), new Vector2(54f, 54f));
            minus.onClick.AddListener(() => ChangeBig(k, -1));
            tv.level = UiKit.Label(area, "EqLv" + i, "", 24, FontStyle.Bold, Color.white);
            UiKit.Anchor(tv.level.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(158f, y), new Vector2(120f, 54f));
            var plus = UiKit.Button(area, "EqPlus" + i, "＋", 28, TileCol);
            UiKit.Anchor((RectTransform)plus.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(282f, y), new Vector2(54f, 54f));
            plus.onClick.AddListener(() => ChangeBig(k, +1));
            tv.badge = UiKit.Label(area, "EqLoad" + i, "", 19, FontStyle.Normal, Dim, TextAnchor.MiddleLeft);
            UiKit.Anchor(tv.badge.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(346f, y), new Vector2(110f, 54f));
            tv.btn = plus;
            tiles.Add(tv);
        }

        const float w = 150f, h = 86f, gap = 10f, x0 = 470f;
        for (int i = 0; i < EquipmentCatalog.SmallNames.Length; i++)
        {
            int k = i;
            int col = i % 4, row = i / 4;
            var tv = new TileView { eqSmall = i };
            var b = UiKit.Button(area, "EqSmall" + i, EquipmentCatalog.SmallNames[i], 22, TileCol);
            var r = (RectTransform)b.transform;
            UiKit.Anchor(r, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x0 + col * (w + gap), -12f - row * (h + gap)), new Vector2(w, h));
            b.onClick.AddListener(() => ToggleSmall(k));
            Hover(b.gameObject, EquipmentCatalog.SmallNames[i] + "：" + EquipmentCatalog.SmallDesc[i] + "（負荷 " + EquipmentCatalog.SmallLoad[i].ToString("0.#") + "）");
            var bd = UiKit.Panel(r, "Badge", new Color(0f, 0f, 0f, 0.55f));
            bd.raycastTarget = false;
            UiKit.Anchor(bd.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-4f, -4f), new Vector2(46f, 28f));
            var bt = UiKit.Label(bd.rectTransform, "N", EquipmentCatalog.SmallLoad[i].ToString("0.#"), 18, FontStyle.Bold, Color.white);
            UiKit.Stretch(bt.rectTransform);
            tv.btn = b;
            tv.frame = b.GetComponent<Image>();
            tv.sel = SelFrame(r);
            tiles.Add(tv);
        }
    }

    // ───────── 車體分頁左邊：基底／主體／外觀 ─────────

    void BuildBodySubTabs()
    {
        for (int i = 0; i < BodySubNames.Length; i++)
        {
            int k = i;
            var b = UiKit.Button(tileArea, "BodySub" + i, BodySubNames[i], 24, (int)bodySub == i ? TabOn : TabOff);
            UiKit.Anchor((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(14f, -14f - i * 60f), new Vector2(86f, 54f));
            b.onClick.AddListener(() => { bodySub = (BodySub)k; BuildTiles(); });
        }
        // 右邊這一塊才是格子
        var r = UiKit.NewUI("BodySubArea", tileArea);
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(104f, 0f); r.offsetMax = Vector2.zero;
        area = r;
    }

    // ───────── 基底（底盤清單）─────────
    // 四輪：轎車、掀背車、旅行車、雙門跑車、敞篷車、皮卡車、麵包車、多功能越野車、高爾夫球車

    void BuildChassis()
    {
        const float h = 174f, gap = 10f, w = 132f;
        float x = 14f;

        var o = OrderBook.Current;
        foreach (var cat in ChassisCatalog.Categories)
        {
            // 訂單是機車只列兩輪、汽車只列四輪（沒有訂單就全部列）
            if (o != null && (cat == "兩輪") != (o.vehicleClass == VehicleClass.Motorcycle)) continue;
            var label = UiKit.Label(area, "Cat_" + cat, cat, 22, FontStyle.Bold, Warn);
            UiKit.Anchor(label.rectTransform, Vector2.zero, Vector2.zero, new Vector2(x, 14f), new Vector2(34f, h));
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            x += 34f + 4f;
            foreach (var c in ChassisCatalog.InCategory(cat))
            {
                tiles.Add(ChassisTile(c, new Vector2(x, 14f), new Vector2(w, h)));
                x += w + gap;
            }
        }
    }

    // ───────── 輪胎（10 種，點了四顆輪子一起換）─────────

    void BuildTires()
    {
        const float h = 174f, gap = 10f, w = 132f;
        float x = 14f;
        foreach (var t in TireCatalog.All)
        {
            tiles.Add(TireTile(t, new Vector2(x, 14f), new Vector2(w, h)));
            x += w + gap;
        }
    }

    TileView TireTile(TireDef t, Vector2 pos, Vector2 size)
    {
        var tv = new TileView { tire = t.id };
        var b = UiKit.Button(area, "Tire_" + t.id, "", 18, TileCol);
        var r = (RectTransform)b.transform;
        UiKit.Anchor(r, Vector2.zero, Vector2.zero, pos, size);
        tv.btn = b;
        tv.frame = b.GetComponent<Image>();
        b.onClick.AddListener(() =>
        {
            if (!builder.SetTires(t)) Flash("車上還沒有輪子：先在「車體 → 主體」選一個底盤");
            RefreshTiles(); RefreshLoad();
        });
        string grip = "抓地 乾 " + t.grip.ToString("0.0#") + "／雨 " + t.wetGrip.ToString("0.0#");
        string spd = t.speedMul != 1f ? "　極速 ×" + t.speedMul.ToString("0.0#") : "";
        string str = t.strafe ? "　方向鍵＝橫移" : (t.steerMul != 1f ? "　轉向 ×" + t.steerMul.ToString("0.0#") : "");
        Hover(b.gameObject, t.name + "：" + t.description + "\n" + t.effect + "\n" + grip + spd + str + "　負荷 " + (t.load * 4f).ToString("0.#") + "（四顆）");

        var icon = t.Icon;
        if (icon != null)
        {
            var img = UiKit.NewUI("Icon", r).gameObject.AddComponent<Image>();
            img.sprite = icon;
            img.preserveAspect = true;
            img.raycastTarget = false;
            UiKit.Anchor(img.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(size.x - 24f, size.x - 24f));
        }
        var name = UiKit.Label(r, "Name", t.name, t.name.Length > 4 ? 17 : 20, FontStyle.Bold, Color.white);
        UiKit.Anchor(name.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(size.x, 30f));
        tv.sel = SelFrame(r);
        return tv;
    }

    TileView ChassisTile(ChassisDef c, Vector2 pos, Vector2 size)
    {
        var tv = new TileView { chassis = c.id };
        var b = UiKit.Button(area, "Chassis_" + c.id, "", 18, TileCol);
        var r = (RectTransform)b.transform;
        UiKit.Anchor(r, Vector2.zero, Vector2.zero, pos, size);
        tv.btn = b;
        tv.frame = b.GetComponent<Image>();
        b.onClick.AddListener(() => { builder.PlaceChassis(c); RefreshTiles(); RefreshLoad(); });
        Hover(b.gameObject, c.name + "（" + c.drive + "，" + c.TotalWidth + "×" + c.length + " 格）：" + c.description +
              "\n速度 " + c.speed.ToString("0.#") + "　靈活 " + c.agility.ToString("0.#") + "　穩定 " + c.stability.ToString("0.#") +
              "　舒適 " + c.comfort.ToString("0.#") + "　負荷上限 +" + c.loadCapacity.ToString("0.#"));

        var icon = c.Icon;
        if (icon != null)
        {
            var img = UiKit.NewUI("Icon", r).gameObject.AddComponent<Image>();
            img.sprite = icon;
            img.preserveAspect = true;
            img.raycastTarget = false;
            UiKit.Anchor(img.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(size.x - 8f, size.x - 8f));
        }
        var name = UiKit.Label(r, "Name", c.name, c.name.Length > 4 ? 17 : 21, FontStyle.Bold, Color.white);
        UiKit.Anchor(name.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(size.x, 30f));
        var bd = UiKit.Panel(r, "Badge", new Color(0f, 0f, 0f, 0.55f));
        bd.raycastTarget = false;
        UiKit.Anchor(bd.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-4f, -4f), new Vector2(46f, 26f));
        var dt = UiKit.Label(bd.rectTransform, "Drive", c.drive, 15, FontStyle.Bold, Color.white);
        UiKit.Stretch(dt.rectTransform);
        tv.sel = SelFrame(r);
        return tv;
    }

    // 換配備前先看負荷夠不夠（跟放零件一樣：超過就不給裝）
    bool EquipFits(Equipment next)
    {
        float delta = EquipmentCatalog.Load(next) - EquipmentCatalog.Load(builder.equip);
        if (delta <= 0f) return true;
        var st = builder.Stats;
        float cap = st.loadCapacity;
        var o = OrderBook.Current;
        if (o != null && o.maxBody > 0)
        {
            var bd = PartCatalog.Find(PartType.Body);
            cap = Mathf.Min(cap, o.maxBody * (bd != null ? bd.loadCapacity : 1f) + 0.001f) ;
        }
        if (st.load + delta > cap + 0.001f)
        {
            Flash("負荷不夠：還要 " + delta.ToString("0.#") + "，目前 " + st.load.ToString("0.#") + " / " + cap.ToString("0.#") + "。先加主體或拿掉別的東西");
            return false;
        }
        return true;
    }

    void ChangeBig(int i, int d)
    {
        var next = builder.equip.Clone();
        int cur = EquipmentCatalog.GetBig(next, i);
        EquipmentCatalog.SetBig(next, i, cur + d);
        if (EquipmentCatalog.GetBig(next, i) == cur) return;
        if (!EquipFits(next)) return;
        builder.SetEquip(next);
        RefreshTiles();
        RefreshLoad();
    }

    void ToggleSmall(int i)
    {
        var next = builder.equip.Clone();
        EquipmentCatalog.SetSmall(next, i, !EquipmentCatalog.GetSmall(next, i));
        if (!EquipFits(next)) return;
        builder.SetEquip(next);
        RefreshTiles();
        RefreshLoad();
    }

    void Hover(GameObject go, string text)
    {
        var h = go.AddComponent<HoverTip>();
        h.onEnter = () => hoverTip = text;
        h.onExit = () => { if (hoverTip == text) hoverTip = null; };
    }

    // ───────── 每格 ─────────

    void Update()
    {
        if (menu == null) return;
        bool show = menu.InAssembly && builder != null;
        bool driving = show && builder.IsTestDriving;
        if (root.activeSelf != (show && !driving)) root.SetActive(show && !driving);
        if (driveRoot.activeSelf != driving) driveRoot.SetActive(driving);
        if (!show || driving) { cardFor = -1; return; }

        if (builtTab != tab) SetTab(tab);

        // 第一次的箭頭提示：上下跳
        if (guideHint != null && guideHint.activeSelf)
            guideHintRect.anchoredPosition = guideHintPos + Vector2.down * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f)) * 10f;

        // 用數字鍵換零件時，分頁跟著跳過去
        int sel = builder.SelectedIndex;
        if (sel != lastSelected)
        {
            if (lastSelected >= 0 && tab != Tab.Equip)
            {
                var t = TabOf(PartCatalog.All[sel].type);
                if (t != tab) SetTab(t);
                if (t == Tab.Body && bodySub != BodySub.Body) { bodySub = BodySub.Body; BuildTiles(); }
            }
            lastSelected = sel;
            RefreshTiles();
        }

        // GridBuilder 的提示（放不下、解鎖……）
        string h = builder.Hint;
        if (!string.IsNullOrEmpty(h) && h != lastHint) Flash(h);
        lastHint = h;
        if (flashBox.activeSelf && Time.unscaledTime > flashUntil) { flashBox.SetActive(false); builder.Hint = ""; lastHint = ""; }

        tipText.text = hoverTip ?? "";

        // 測試存檔快捷鍵
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (ShowTestSave && kb != null && GUIUtility.keyboardControl == 0)
        {
            if (kb.f5Key.wasPressedThisFrame) SaveSlot(0);
            if (kb.f9Key.wasPressedThisFrame) LoadSlot(0);
        }

        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 0.2f;
            RefreshLoad();
            RefreshCard();
            RefreshTiles();
            driveText.text = FactoryMenu.DriveLabel;
        }
    }

    void OnEnable() { cardFor = -1; }

    public void ToggleGuide()
    {
        if (guideBox != null) guideBox.SetActive(!guideBox.activeSelf);
        if (guideHint != null && guideHint.activeSelf)
        {
            guideHint.SetActive(false);
            PlayerPrefs.SetInt(GuideSeenKey, 1);
            PlayerPrefs.Save();
        }
    }

    public void Flash(string msg)
    {
        if (flashText == null) return;
        flashText.text = msg;
        flashBox.SetActive(true);
        if (guideBox.activeSelf) guideBox.SetActive(false);
        flashUntil = Time.unscaledTime + 3f;
    }

    void RefreshLoad()
    {
        var st = builder.Stats;
        float cap = st.loadCapacity, used = st.load;
        var o = OrderBook.Current;
        float frac = cap > 0f ? Mathf.Clamp01(used / cap) : (used > 0f ? 1f : 0f);
        loadFill.anchorMax = new Vector2(frac, 1f);
        loadFillImg.color = st.Overloaded ? Bad : frac > 0.85f ? Warn : Good;
        string s = "負荷　" + used.ToString("0.#") + " / " + cap.ToString("0.#");
        if (st.Overloaded) s += "　<color=#ffb0a8>超載！</color>";
        if (o != null && o.maxBody > 0) s += "　<size=19><color=#dddddd>（主體 " + builder.Count(PartType.Body) + " / " + o.maxBody + " 格）</color></size>";
        loadText.text = s;
        pointsText.text = "點數 " + PlayerProgress.Points;
    }

    void RefreshTiles()
    {
        foreach (var tv in tiles)
        {
            if (tv.btn == null) continue;
            bool sel;
            if (tv.part >= 0)
            {
                var d = PartCatalog.All[tv.part];
                bool unlocked = PlayerProgress.IsUnlocked(d);
                if (tv.lockObj.activeSelf == unlocked) tv.lockObj.SetActive(!unlocked);
                sel = builder.SelectedIndex == tv.part;
                UiKit.SetButtonColor(tv.btn, sel ? TileSel : TileCol);
            }
            else if (tv.tire != null)
            {
                var cur = builder.ShownTire;
                sel = cur != null && cur.id == tv.tire;
                UiKit.SetButtonColor(tv.btn, sel ? TileSel : TileCol);
            }
            else if (tv.chassis != null)
            {
                var cur = builder.CurrentChassis;
                sel = cur != null && cur.id == tv.chassis;
                UiKit.SetButtonColor(tv.btn, sel ? TileSel : TileCol);
            }
            else if (tv.eqBig >= 0)
            {
                int lv = EquipmentCatalog.GetBig(builder.equip, tv.eqBig);
                if (tv.level != null) tv.level.text = "Lv " + lv + " / " + EquipmentCatalog.BigMax[tv.eqBig];
                if (tv.badge != null) tv.badge.text = "負荷 " + (lv * EquipmentCatalog.BigLoad[tv.eqBig]).ToString("0.#");
                sel = false;
            }
            else if (tv.eqSmall >= 0)
            {
                sel = EquipmentCatalog.GetSmall(builder.equip, tv.eqSmall);
                UiKit.SetButtonColor(tv.btn, sel ? TileSel : TileCol);
            }
            else
            {
                sel = tv.paint >= 0 ? builder.paint == tv.paint : builder.sticker == tv.sticker;
            }
            // 選中的格子加白框
            if (tv.sel != null && tv.sel.activeSelf != sel) tv.sel.SetActive(sel);
        }
    }

    // ───────── 委託卡 ─────────

    void RefreshCard()
    {
        var c = TestDriveSession.CurrentCommission;
        int id = c != null ? c.id : 0;
        if (id != cardFor) BuildCardStatic(c);
        cardFor = id;
        cardList.text = NeedList(c);
        FitCard();
    }

    void BuildCardStatic(Commission c)
    {
        for (int i = weatherRow.childCount - 1; i >= 0; i--) Destroy(weatherRow.GetChild(i).gameObject);
        if (c == null)
        {
            cardName.text = "自由試駕";
            cardSub.text = "沒有接委託，隨便組！";
            cardQuote.text = "";
            portrait.sprite = IconKit.Get(UiIcon.Car);
            portrait.color = new Color(0.35f, 0.35f, 0.38f);
            return;
        }
        cardName.text = c.client;
        cardSub.text = c.identity + "\n" + VehicleClasses.Name(c.vehicleClass) + "　→ " + c.destinationName;
        cardQuote.text = "「" + c.quote + "」";

        var art = Resources.Load<Sprite>("Portraits/c" + c.id);
        if (art != null) { portrait.sprite = art; portrait.color = Color.white; }
        else
        {
            portrait.sprite = IconKit.Get(UiIcon.FaceHappy);
            portrait.color = c.passengers.Count > 0 ? Color.Lerp(c.passengers[0].color, Color.black, 0.25f) : Color.gray;
        }

        const float hw = 104f;
        for (int i = 0; i < c.hazards.Count && i < 4; i++)
        {
            var k = c.hazards[i].kind;
            float cx = i * hw + hw * 0.5f;
            IconKit.Add(weatherRow, IconKit.ForHazard(k), IconKit.HazardColor(k), new Vector2(0f, 1f), new Vector2(cx, -26f), 50f);
            var t = UiKit.Label(weatherRow, "T", ShortHazard(k), 18, FontStyle.Bold, new Color(0.25f, 0.25f, 0.25f));
            UiKit.Anchor(t.rectTransform, new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(cx, -54f), new Vector2(hw, 22f));
        }
    }

    static string ShortHazard(HazardKind k)
    {
        switch (k)
        {
            case HazardKind.Bumps: return "坑洞路";
            case HazardKind.KidCrossing: return "衝出小孩";
            case HazardKind.Rain: return "雷陣雨";
            case HazardKind.SideWind: return "陣風帶";
            case HazardKind.FallingBarrels: return "滾來瓦斯桶";
            case HazardKind.SuddenStop: return "急煞車潮";
        }
        return k.ToString();
    }

    static string Dot(bool ok) { return ok ? "<color=#2e9e4a>●</color> " : "<color=#d9412f>●</color> "; }
    const string Tri = "<color=#e08a10>▲</color> ";

    string NeedList(Commission c)
    {
        var p = builder.Profile;
        var lines = new List<string>();

        if (c != null)
        {
            var names = new List<string>();
            foreach (var x in c.passengers) names.Add(x.name);
            lines.Add(Dot(p.seats >= c.passengers.Count) + "座椅 " + p.seats + " / " + c.passengers.Count + "<color=#888888>（" + string.Join("、", names) + "）</color>");
            if (c.cargo.Count > 0)
            {
                var cn = new List<string>();
                foreach (var x in c.cargo) cn.Add(x.name);
                lines.Add(Dot(p.cargoSlots >= c.cargo.Count) + "載物籃 " + p.cargoSlots + " / " + c.cargo.Count + "<color=#888888>（" + string.Join("、", cn) + "）</color>");
            }
        }
        lines.Add(Dot(p.engines > 0) + "引擎" + (p.engines > 0 ? " ×" + p.engines : "：還沒裝"));
        lines.Add(Dot(p.wheels > 0) + "輪胎" + (p.wheels > 0 ? " ×" + p.wheels : "：還沒裝"));

        var o = OrderBook.Current;
        if (c != null && o != null)
        {
            var parts = new List<PartDef>();
            foreach (var kv in builder.Blocks)
            {
                var info = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
                if (info != null) parts.Add(info.def);
            }
            parts.AddRange(EquipmentCatalog.Defs(builder.equip));
            var chk = OrderCheck.Evaluate(o, parts);
            if (o.musts != null)
                for (int i = 0; i < o.musts.Length; i++)
                {
                    var m = o.musts[i];
                    bool ok = chk.mustOk != null && i < chk.mustOk.Length && chk.mustOk[i];
                    lines.Add(Dot(ok) + OrderText.Name(m.stat) + " ≥ " + m.value.ToString("0.#") + "<color=#888888>（現在 " + chk.stats[m.stat].ToString("0.#") + "）</color>");
                }
            string pc = chk.matchPercent >= 70f ? "#2e9e4a" : "#c07a10";
            lines.Add("<color=#888888>需求符合度</color> <b><color=" + pc + ">" + Mathf.RoundToInt(chk.matchPercent) + "%</color></b>");

            // 照怪天氣預報，提醒可能會出事的地方（只講跟這趟有關的）
            bool rain = false, wind = false, brake = false, bumps = false;
            foreach (var h in c.hazards)
            {
                if (h.kind == HazardKind.Rain) rain = true;
                if (h.kind == HazardKind.SideWind) wind = true;
                if (h.kind == HazardKind.SuddenStop || h.kind == HazardKind.KidCrossing || h.kind == HazardKind.FallingBarrels) brake = true;
                if (h.kind == HazardKind.Bumps) bumps = true;
            }
            bool wetCargo = false;
            foreach (var g in c.cargo) if (g.fearsWater) wetCargo = true;
            if (rain && p.seats > 0 && p.coveredSeats < p.seats) lines.Add(Tri + "座位會淋雨：上面加主體或薄板");
            if (rain && wetCargo && p.cargoSlots > 0 && p.coveredCargo < p.cargoSlots) lines.Add(Tri + "貨物怕水：載物籃上面要遮");
            if (brake && p.cargoSlots > 0 && p.securedCargo < p.cargoSlots) lines.Add(Tri + "急煞貨物會飛：配備「固定」");
            if (bumps && p.suspension < 1f) lines.Add(Tri + "坑洞路很晃：升級「懸吊」");
            if (wind && p.wheels > 0 && p.TipRatio < 1.8f) lines.Add(Tri + "陣風會吹翻：壓低重心、裝尾翼");
        }
        if (p.wheels > 0 && p.TipRatio < 1.2f) lines.Add(Tri + "重心太高，轉彎容易翻");
        return string.Join("\n", lines);
    }
}

/// <summary>滑鼠移進 / 移出 uGUI 物件時通知（零件說明用）。</summary>
public class HoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public Action onEnter, onExit;
    public void OnPointerEnter(PointerEventData e) { onEnter?.Invoke(); }
    public void OnPointerExit(PointerEventData e) { onExit?.Invoke(); }
}
