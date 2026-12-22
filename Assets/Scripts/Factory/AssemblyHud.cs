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
    // 三層：分頁 》種類 》零件。例：車體 》基底 》轎車
    enum Tab { Body, Parts, Equip }
    static readonly string[] TabNames = { "車體", "配件", "配備" };
    enum Kind { Base, BodyBlocks, Look, Engine, Tires, Steer, Susp, Seat, Cargo, Wing, Guard, Material }
    static readonly Kind[][] KindsOf =
    {
        new[] { Kind.Base, Kind.BodyBlocks, Kind.Material, Kind.Look },
        new[] { Kind.Engine, Kind.Tires, Kind.Seat, Kind.Steer, Kind.Susp },   // 座椅排在方向盤前面（要先有椅子才能裝方向盤）
        new[] { Kind.Cargo, Kind.Wing, Kind.Guard },
    };
    static readonly string[] KindNames = { "基底", "主體", "外觀", "引擎", "輪胎", "方向盤", "懸吊", "座椅", "載物籃", "尾翼", "保險桿", "材質" };
    static readonly string[] KindIntro =
    {
        "車子的底盤：決定車型、輪距和基本性能。", "在底盤上疊方塊，蓋出車身。", "車漆顏色和貼紙：選好以後，點車上的方塊塗上去。",
        "讓車子跑得動的動力。", "四顆輪子一起換：抓地力、速度都不一樣。", "決定車子怎麼轉彎。", "避震器。",
        "給乘客坐的位子。", "放貨物的籃子，和綁貨物的固定架。", "裝在車尾。", "裝在車頭車尾。",
        "主體、薄板用什麼做：選好以後，點車上的方塊換上去（每一塊可以不一樣）。",
    };
    static readonly string[] KindUse =
    {
        "先選一台底盤，再往上加東西。", "主體加負荷上限、能遮雨；薄板當地板、車門、車頂。", "純外觀，不影響性能。左鍵塗、右鍵還原。",
        "越多越快，但很重。", "晴天、雨天、爛路各有適合的輪胎。", "有的穩、有的快、有的很怪。", "越好越穩、坐起來越舒服。",
        "委託的乘客要有位子坐。", "貨物要有籃子裝；有固定，急煞時貨物才不會飛出去。", "強風比較不會被吹翻。", "撞到東西比較不會壞。",
        "形狀不變：輕重、耐撞、負荷上限都不一樣，還有怪效果。左鍵換、右鍵換回鋼板。",
    };
    Kind? kind;   // null = 正在看「種類」清單；有值 = 正在看這個種類的零件

    // 下方面板三種大小：收起（只剩分頁）、預設（一排）、展開（好幾排）
    enum PanelSize { Collapsed, Normal, Expanded }
    static PanelSize panelSize = PanelSize.Normal;
    static readonly Color FocusCol = new Color(0.36f, 0.80f, 0.42f, 1f);   // 手把選到的格子（亮綠底）

    // 車體分頁裡再分三塊：基底（底盤）、主體（方塊主體、薄板）、外觀（車漆、貼紙）
    // 顏色
    static readonly Color Panel = new Color(0.08f, 0.08f, 0.09f, 0.86f);
    static readonly Color TileCol = new Color(0.20f, 0.21f, 0.23f, 1f);
    static readonly Color TileSel = new Color(0.24f, 0.55f, 0.32f, 1f);
    static readonly Color SelEdge = new Color(0.30f, 0.80f, 0.40f, 1f);     // 外觀：選中的綠邊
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
    static bool cardFolded = true;  // 一直收起來（只剩需求），展開鍵已藏起來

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
    // 手把（魔物獵人式：左手選、右手做）
    int padFocus = -1;              // 十字鍵選到的項目（padItems 的第幾個）
    class PadItem { public RectTransform rect; public TileView tv; }
    readonly List<PadItem> padItems = new List<PadItem>();
    RectTransform subCol, viewport, content;   // 格子面板：左邊小分類欄、可捲動的格子區
    ScrollRect scroll;
    bool rowLayout;                 // 這頁是一排格子（展開時會自動換行）
    Button sizeBtn;
    Text sizeText;
    RectTransform dpadGlyph;        // 十字鍵圖示：跟著黃框走，沒有黃框就回原位
    Vector2 dpadHome;
    Image tipBg;                    // 說明的底色框
    PadPrompts prompts;             // 右下的按鍵提示
    Button undoBtn, redoBtn;        // 左下：上一步／下一步
    readonly BuildHistory history = new BuildHistory();

    float nextRefresh;

    class TileView
    {
        public int part = -1;          // 零件編號（PartCatalog.All）；外觀格子是 -1
        public int paint = -1, sticker = -1;
        public int eqBig = -1, eqSmall = -1;   // 配備分頁：大的（等級）、小的（勾選）
        public string chassis;                 // 底盤清單：底盤代號
        public string tire;                    // 輪胎分頁：輪胎代號
        public Text level;                     // 配備等級的字
        public RectTransform nameRect;         // （保留）
        public int perfLevel = -1;             // 操縱／懸吊／固定：這格是第幾級
        public int kind = -1;                  // 種類格子：Kind
        public int choice = -1;                // 方向盤／尾翼／保險桿：這格是第幾個
        public System.Func<Equipment, int> choiceGet;
        public GameObject focusEdge;           // 外觀：手把選到的粗綠邊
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
        var back = UiKit.Button(driveRoot.transform, "Back", "回到組裝", 26, new Color(0.25f, 0.25f, 0.28f, 0.95f));
        UiKit.Anchor((RectTransform)back.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(240f, 64f));
        back.onClick.AddListener(() => { if (builder != null) builder.ToggleTestDriveFromUI(); });
        PadGlyph.Badges(back, PadBtn.View, "T", 34f);
        var dp = new PadPrompts(driveRoot.transform, "PadPrompts", 36f, 1f);
        dp.root.anchorMin = dp.root.anchorMax = new Vector2(1f, 0f);
        dp.root.sizeDelta = new Vector2(0f, 40f);
        dp.root.anchoredPosition = new Vector2(-40f, 60f);
        dp.Set(new List<PadPrompts.Item> {
            new PadPrompts.Item("油門", PadBtn.RT), new PadPrompts.Item("煞車／倒車", PadBtn.LT), new PadPrompts.Item("轉向", PadBtn.LStick),
            new PadPrompts.Item("手煞車", PadBtn.A), new PadPrompts.Item("回到組裝", PadBtn.View) });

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
        help.gameObject.SetActive(false);   // 操作說明（?）不用了：按鍵都寫在右下的操作指南

        // 第一次進來：箭頭指著「?」，打開過操作說明就不再出現
        var gh = UiKit.Panel(parent, "GuideHint", new Color(1f, 0.86f, 0.3f, 0.97f));
        gh.raycastTarget = false;
        guideHintPos = new Vector2(390f, -92f);
        UiKit.Anchor(gh.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), guideHintPos, new Vector2(300f, 92f));
        var ght = UiKit.Label(gh.rectTransform, "Text", "▲\n第一次玩？點「?」看操作說明", 21, FontStyle.Bold, new Color(0.12f, 0.1f, 0.12f));
        UiKit.Stretch(ght.rectTransform);
        guideHint = gh.gameObject;
        guideHintRect = gh.rectTransform;
        guideHint.SetActive(false);

        // 操作說明（預設收起來）
        var g = UiKit.Panel(parent, "Guide", new Color(0f, 0f, 0f, 0.78f));
        UiKit.Anchor(g.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -92f), new Vector2(900f, 290f));
        var gt = UiKit.Label(g.rectTransform, "Text",
            "<color=#ffd27a>左鍵</color> 放零件　<color=#ffd27a>右鍵</color> 拿掉　<color=#ffd27a>中鍵拖曳</color> 轉視角　<color=#ffd27a>滾輪</color> 拉近\n" +
            "<color=#ffd27a>1–0</color> 換零件　<color=#ffd27a>T</color> 車廠內試駕（WASD 開、Shift 煞車）\n" +
            "<color=#ffd27a>Q</color> 垂直轉　<color=#ffd27a>E</color> 水平轉（薄板：平放／直立，會貼在滑鼠點的那一面）\n" +
            "紅框外不能放零件（<color=#ffd27a>H</color> 隱藏／顯示紅框）；負荷條滿了要先拿掉零件。\n" +
            "<color=#9fd8ff>手把</color>　<color=#ffd27a>L1／R1</color> 換分頁　<color=#ffd27a>十字</color> 選　<color=#ffd27a>叉叉</color> 打開種類／放置／套用　<color=#ffd27a>圈圈</color> 返回　<color=#ffd27a>方塊</color> 拿掉　<color=#ffd27a>三角</color> 轉向\n" +
            "　　　<color=#ffd27a>左搖桿</color> 移游標　<color=#ffd27a>L2／R2</color> 上下層　<color=#ffd27a>右搖桿</color> 視角　<color=#ffd27a>L3</color> 面板大小　<color=#ffd27a>Create</color> 試駕　<color=#ffd27a>Options</color> 出發\n" +
            "右上角的清單全部變綠就可以按 <color=#7be38f>GO</color>！",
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
        var orders = UiKit.Button(parent, "Orders", "‹ 返回", 24, new Color(0.25f, 0.25f, 0.28f, 0.95f));
        UiKit.Anchor((RectTransform)orders.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -22f), new Vector2(150f, 58f));
        orders.onClick.AddListener(() =>
        {
            if (kind != null) { OpenKind(null); return; }   // 先回到種類
            menu.BackFromAssembly();                          // 再回到原本的按鈕：顧客訂單／自由組裝
        });
        PadGlyph.Badges(orders, PadBtn.B, "Esc", 34f);
        // 基礎款（取代車廠內試駕）：每張委託一台「剛好符合必須條件」的提示車，自由組裝沒有
        // 存檔（取代基礎款）：每張委託、自由組裝各自有 3 格
        basicBtn = UiKit.Button(parent, "Saves", "存檔・工具", 22, new Color(0.25f, 0.25f, 0.28f, 0.95f));
        UiKit.Anchor((RectTransform)basicBtn.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(184f, -22f), new Vector2(176f, 58f));
        basicBtn.onClick.AddListener(OpenSaves);
        UiPics.AddToButton(basicBtn, UiPics.Save, 30f);
        PadGlyph.Badges(basicBtn, PadBtn.View, "T", 34f);
        Hover(basicBtn.gameObject, "存檔・工具：把現在的車存起來或讀回之前存的車（每張委託、自由組裝各 3 格），還有上一步、下一步、重置車庫。");
        pointsText = UiKit.Label(parent, "Points", "", 24, FontStyle.Bold, new Color(1f, 0.85f, 0.45f), TextAnchor.MiddleLeft);
        UiKit.Anchor(pointsText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -86f), new Vector2(320f, 36f));
        pointsText.gameObject.AddComponent<Shadow>().effectColor = new Color(0, 0, 0, 0.8f);

    }

    // ───────── 測試用：存檔／讀檔（正式版把 ShowTestSave 改成 false 就會消失） ─────────
    // 存在電腦的使用者資料夾（CarLibrary，不會進 Git），有 3 格。F5 存到第 1 格、F9 讀第 1 格。
    // 不檢查能不能開，組到一半也能存；車漆、貼紙也會一起存。

    public static bool ShowTestSave = false;   // 左邊的測試存檔／讀檔拿掉了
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
        var bp = new CarBlueprint { name = SlotName(i), equip = builder.equip.Clone() };
        foreach (var kv in builder.Blocks)
        {
            var info = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (info == null || info.def == null) continue;
            bp.blocks.Add(BlueprintBlock.From(kv.Key, info));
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
        var bp = new CarBlueprint { name = "SampleSedan" };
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
        foreach (var b in bp.blocks) { var d = CarLibrary.FindPart(b.part); if (d != null && d.IsBodyLike) b.paint = 1; }   // 紅色車漆（每一塊）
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
        needLabel.anchoredPosition = new Vector2(46f, -338f);   // 左邊留給清單圖示
        UiPics.Add(nl.rectTransform, UiPics.OrderList, gray, new Vector2(0f, 0.5f), new Vector2(-15f, 0f), 26f);
        cardList = UiKit.Label(cr, "List", "", 21, FontStyle.Normal, ink, TextAnchor.UpperLeft);
        cardList.supportRichText = true;
        cardList.lineSpacing = 1.25f;
        UiKit.Anchor(cardList.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -366f), new Vector2(434f, 280f));

        // 收起／展開
        var fold = UiKit.Button(cr, "Fold", "", 18, new Color(0.55f, 0.53f, 0.48f, 1f));
        UiKit.Anchor((RectTransform)fold.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-10f, -10f), new Vector2(96f, 36f));
        foldText = fold.GetComponentInChildren<Text>();
        fold.onClick.AddListener(() => { cardFolded = !cardFolded; ApplyFold(); });
        fold.gameObject.SetActive(false);   // 需求卡一直是小版的（不給展開）
        ApplyFold();
    }

    void ApplyFold()
    {
        cardHeader.SetActive(!cardFolded);
        foldText.text = cardFolded ? "展開 ▼" : "收起 ▲";
        needLabel.anchoredPosition = new Vector2(46f, cardFolded ? -16f : -338f);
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
            b.onClick.AddListener(() =>
            {
                if (panelSize == PanelSize.Collapsed) { panelSize = PanelSize.Normal; ApplyPanelLayout(false); }
                SetTab((Tab)k);
            });
            tabBtns[i] = b;
        }
        // 手把提示：LB／RB 換分頁
        PadGlyph.Badges(tabBtns[0], PadBtn.LB, "1", 34f, new Vector2(0f, 1f));
        PadGlyph.Badges(tabBtns[tabBtns.Length - 1], PadBtn.RB, "3", 34f, new Vector2(1f, 1f));

        // 面板大小：收起／預設／展開（手把 L3）
        sizeBtn = UiKit.Button(parent, "PanelSize", "", 22, TabOff);
        UiKit.Anchor((RectTransform)sizeBtn.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f + TabNames.Length * 186f + 10f, 226f), new Vector2(130f, 60f));
        sizeText = sizeBtn.GetComponentInChildren<Text>();
        sizeBtn.onClick.AddListener(CyclePanelSize);
        PadGlyph.Badges(sizeBtn, PadBtn.L3, "Tab", 30f, new Vector2(1f, 1f));
        if (panelSize == PanelSize.Expanded) panelSize = PanelSize.Normal;

        // 上一步／下一步（Ctrl+Z／Ctrl+Y）
        undoBtn = HistoryBtn(parent, false);
        redoBtn = HistoryBtn(parent, true);

        // 零件格子面板：左邊小分類欄（車體分頁才有）＋可捲動的格子區（滾輪捲動）
        var p = UiKit.Panel(parent, "Tiles", Panel);
        var pr = p.rectTransform;
        pr.anchorMin = new Vector2(0f, 0f); pr.anchorMax = new Vector2(1f, 0f);
        pr.pivot = new Vector2(0f, 0f);
        pr.offsetMin = new Vector2(24f, 24f);
        pr.offsetMax = new Vector2(-300f, 226f);
        tileArea = pr;
        subCol = UiKit.NewUI("SubCol", pr);
        subCol.anchorMin = new Vector2(0f, 0f); subCol.anchorMax = new Vector2(0f, 1f); subCol.pivot = new Vector2(0f, 1f);
        subCol.offsetMin = Vector2.zero; subCol.offsetMax = new Vector2(104f, 0f);
        viewport = UiKit.NewUI("Viewport", pr);
        UiKit.Stretch(viewport);
        var vimg = viewport.gameObject.AddComponent<Image>();
        vimg.color = new Color(0f, 0f, 0f, 0f);   // 透明，只是讓滾輪打得到
        // 遮罩往上、左右多留一點：卡牌浮起來、放大時不會被切掉
        viewport.gameObject.AddComponent<RectMask2D>().padding = new Vector4(-18f, -6f, -18f, -44f);
        content = UiKit.NewUI("Content", viewport);
        content.anchorMin = content.anchorMax = new Vector2(0f, 1f);
        content.pivot = new Vector2(0f, 1f);
        scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.inertia = false;
        scroll.scrollSensitivity = 45f;

        // 手把提示：十字鍵（跟著選到的格子走，沒有就回到這裡）
        var dh = PadGlyph.Make(parent, PadBtn.Dpad, 32f);
        dh.anchorMin = dh.anchorMax = new Vector2(1f, 0f);
        dh.anchoredPosition = new Vector2(-300f - 26f, 226f);
        PadOnly.Add(dh.gameObject);
        foreach (var g in dh.GetComponentsInChildren<Graphic>()) g.raycastTarget = false;
        dpadGlyph = dh; dpadHome = dh.anchoredPosition;
        // 右下：目前能按什麼（跟著選到的格子變）
        // 直的一排，放在右下「駕駛模式（R3）」按鈕上方，不會蓋到分頁
        prompts = new PadPrompts(parent, "PadPrompts", 34f, 1f, true, true);
        prompts.root.anchorMin = prompts.root.anchorMax = new Vector2(1f, 0f);
        prompts.root.sizeDelta = Vector2.zero;
        prompts.root.anchoredPosition = new Vector2(-28f, 264f);
        // 同一個位置：鍵鼠模式顯示鍵盤／滑鼠的
        var kp = new PadPrompts(parent, "KeyPrompts", 32f, 1f, false, true);
        kp.root.anchorMin = kp.root.anchorMax = new Vector2(1f, 0f);
        kp.root.sizeDelta = Vector2.zero;
        kp.root.anchoredPosition = new Vector2(-28f, 264f);
        // 直排，第一項在最下面：確定、返回 固定在最下面兩個；上下層在最上面，下面接選擇
        kp.Set(new List<PadPrompts.Item>
        {
            new PadPrompts.Item("確定", new[] { "Space" }),   // 左鍵、Enter 也能確定，但不寫出來
            new PadPrompts.Item("返回", new[] { "Esc" }),
            new PadPrompts.Item("刪除", PadBtn.MouseRDel),       // 滑鼠右鍵（紅色）：拆指著的那一塊
            new PadPrompts.Item("全部移除", new[] { "E" }),      // E 單擊：重置車庫（先跳確認框）
            new PadPrompts.Item("轉向", new[] { "Q" }),
            new PadPrompts.Item("選擇", PadBtn.ArrowsH),
            new PadPrompts.Item("視角遠近", PadBtn.ArrowsV),
            new PadPrompts.Item("上下層", new[] { "Z", "C" }),
        });

        // 說明框：深藍底＋墨線，放在分頁（車體、輪胎……）上方；第一行名字、介紹，第二行「用處」
        tipBg = UiKit.Panel(parent, "TipBg", new Color(0.12f, 0.20f, 0.30f, 0.96f));
        tipBg.raycastTarget = false;
        UiKit.Anchor(tipBg.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f, 296f), new Vector2(760f, 80f));
        tipText = UiKit.Label(tipBg.rectTransform, "Tip", "", 21, FontStyle.Normal, Color.white, TextAnchor.UpperLeft);
        tipText.supportRichText = true;
        tipText.rectTransform.anchorMin = Vector2.zero; tipText.rectTransform.anchorMax = Vector2.one;
        tipText.rectTransform.offsetMin = new Vector2(18f, 10f); tipText.rectTransform.offsetMax = new Vector2(-18f, -10f);
        tipBg.gameObject.SetActive(false);

        ApplyPanelLayout(false);
    }

    // ───────── 上一步／下一步 ─────────

    /// <summary>米黃方塊＋黑色彎箭頭，上面寫「上一步／下一步」。</summary>
    Button HistoryBtn(Transform parent, bool redo)
    {
        var b = UiKit.Button(parent, redo ? "Redo" : "Undo", "", 18, new Color(1f, 0.91f, 0.70f, 1f));
        var r = (RectTransform)b.transform;
        UiKit.Anchor(r, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(60f, 60f));
        var ic = UiKit.NewUI("Arrow", r).gameObject.AddComponent<Image>();
        ic.sprite = PadGlyph.UndoArrow(redo);
        ic.preserveAspect = true;
        ic.raycastTarget = false;
        UiKit.Stretch(ic.rectTransform);
        ic.rectTransform.offsetMin = new Vector2(8f, 8f); ic.rectTransform.offsetMax = new Vector2(-8f, -8f);
        var lb = UiKit.Label(r, "Label", redo ? "下一步" : "上一步", 18, FontStyle.Bold, Color.white);
        UiKit.Anchor(lb.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 28f), new Vector2(90f, 26f));
        lb.raycastTarget = false;
        var ol = lb.gameObject.AddComponent<Outline>(); ol.effectColor = new Color(0f, 0f, 0f, 0.85f); ol.effectDistance = new Vector2(1.5f, -1.5f);
        b.gameObject.AddComponent<CanvasGroup>();
        b.onClick.AddListener(redo ? (UnityEngine.Events.UnityAction)DoRedo : DoUndo);
        Hover(b.gameObject, Tip(redo ? "下一步" : "上一步", redo ? "把剛剛取消的改動做回來。" : "取消剛剛的改動。", "鍵盤 " + (redo ? "Ctrl+Y" : "Ctrl+Z")));
        return b;
    }

    void DoUndo()
    {
        if (builder == null || builder.IsTestDriving) return;
        if (history.Undo(builder)) { RefreshTiles(); RefreshLoad(); }
        else Flash("沒有上一步了");
        RefreshHistoryBtns();
    }

    void DoRedo()
    {
        if (builder == null || builder.IsTestDriving) return;
        if (history.Redo(builder)) { RefreshTiles(); RefreshLoad(); }
        else Flash("沒有下一步了");
        RefreshHistoryBtns();
    }

    void RefreshHistoryBtns()
    {
        SetHistoryBtn(undoBtn, history.CanUndo);
        SetHistoryBtn(redoBtn, history.CanRedo);
    }

    static void SetHistoryBtn(Button b, bool on)
    {
        if (b == null) return;
        var cg = b.GetComponent<CanvasGroup>();
        float a = on ? 1f : 0.45f;
        if (cg != null && Mathf.Abs(cg.alpha - a) > 0.01f) cg.alpha = a;
    }

    // ───────── 面板大小 ─────────

    float PanelHeight => panelSize == PanelSize.Collapsed ? 0f : 202f;   // 展開（好幾排）已經拿掉，當成一排

    void CyclePanelSize()
    {
        // 只有兩種：收起（只剩分頁）↔ 一排（左右捲）。不再有整個大打開的展開頁
        panelSize = panelSize == PanelSize.Collapsed ? PanelSize.Normal : PanelSize.Collapsed;
        ApplyPanelLayout(true);
    }

    /// <summary>照面板大小擺：面板高度、分頁列、說明框、按鍵提示、十字鍵圖示的原位。</summary>
    void ApplyPanelLayout(bool rebuild)
    {
        float h = PanelHeight;
        float tabsY = h > 0f ? 24f + h : 24f;
        tileArea.gameObject.SetActive(h > 0f);
        tileArea.offsetMax = new Vector2(-300f, 24f + h);
        for (int i = 0; i < tabBtns.Length; i++)
            ((RectTransform)tabBtns[i].transform).anchoredPosition = new Vector2(24f + i * 186f, tabsY);
        ((RectTransform)sizeBtn.transform).anchoredPosition = new Vector2(24f + TabNames.Length * 186f + 10f, tabsY);
        // 按鈕上寫「按了會變成什麼」
        sizeText.text = panelSize == PanelSize.Collapsed ? "展開 ▲" : "收起 ▼";
        // 上一步／下一步：分頁列右邊
        float hx = 24f + TabNames.Length * 186f + 10f + 130f + 18f;
        if (undoBtn != null) ((RectTransform)undoBtn.transform).anchoredPosition = new Vector2(hx, tabsY);
        if (redoBtn != null) ((RectTransform)redoBtn.transform).anchoredPosition = new Vector2(hx + 74f, tabsY);
        tipBg.rectTransform.anchoredPosition = new Vector2(24f, tabsY + 98f);   // 讓出上一步／下一步的字
        dpadHome = new Vector2(-326f, tabsY);
        if (rebuild) BuildTiles();
    }

    /// <summary>格子排好之後：預設＝一排（太多就左右捲）；展開＝自動換行（太多就上下捲）。</summary>
    void Reflow()
    {
        if (viewport == null) return;
        float vw = viewport.rect.width, vh = viewport.rect.height;
        content.anchoredPosition = Vector2.zero;
        if (rowLayout && panelSize == PanelSize.Expanded)
        {
            float x = 14f, y = 14f, rowH = 0f;
            for (int i = 0; i < content.childCount; i++)
            {
                var c = (RectTransform)content.GetChild(i);
                Vector2 sz = c.sizeDelta;
                if (x + sz.x > vw - 14f && x > 14f) { x = 14f; y += rowH + 12f; rowH = 0f; }
                c.anchorMin = c.anchorMax = new Vector2(0f, 1f);
                c.pivot = new Vector2(0f, 1f);
                c.anchoredPosition = new Vector2(x, -y);
                x += sz.x + 10f;
                rowH = Mathf.Max(rowH, sz.y);
            }
            content.sizeDelta = new Vector2(vw, Mathf.Max(vh, y + rowH + 14f));
        }
        else
        {
            content.sizeDelta = new Vector2(vw, vh);
            float right = 0f, bottom = 0f;
            for (int i = 0; i < content.childCount; i++)
            {
                var b = RectTransformUtility.CalculateRelativeRectTransformBounds(content, content.GetChild(i));
                right = Mathf.Max(right, b.max.x);
                bottom = Mathf.Max(bottom, -b.min.y);
            }
            content.sizeDelta = new Vector2(Mathf.Max(vw, right + 14f), Mathf.Max(vh, bottom + 12f));
        }
        scroll.horizontal = content.sizeDelta.x > vw + 1f;
        scroll.vertical = content.sizeDelta.y > vh + 1f;
    }

    /// <summary>手把選到的格子如果捲到外面，捲回來看得到。</summary>
    void EnsureVisible(RectTransform item)
    {
        if (item == null || viewport == null || !item.IsChildOf(content)) return;
        var b = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, item);
        Rect v = viewport.rect;
        Vector2 d = Vector2.zero;
        if (b.min.x < v.xMin + 8f) d.x = v.xMin + 8f - b.min.x;
        else if (b.max.x > v.xMax - 8f) d.x = v.xMax - 8f - b.max.x;
        if (b.max.y > v.yMax - 8f) d.y = v.yMax - 8f - b.max.y;
        else if (b.min.y < v.yMin + 8f) d.y = v.yMin + 8f - b.min.y;
        if (d == Vector2.zero) return;
        var p = content.anchoredPosition + d;
        p.x = Mathf.Clamp(p.x, -Mathf.Max(0f, content.sizeDelta.x - v.width), 0f);
        p.y = Mathf.Clamp(p.y, 0f, Mathf.Max(0f, content.sizeDelta.y - v.height));
        content.anchoredPosition = p;
    }

    void BuildGo(Transform parent)
    {
        var d = UiKit.Button(parent, "Drive", "", 22, new Color(0.25f, 0.25f, 0.28f, 0.95f));
        UiKit.Anchor((RectTransform)d.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-24f, 190f), new Vector2(252f, 56f));
        driveText = d.GetComponentInChildren<Text>();
        d.onClick.AddListener(() => menu.ToggleDriveFromUI());
        d.gameObject.SetActive(false);   // 拿掉玩家／NPC 切換（12-20）

        var go = UiKit.Button(parent, "Go", "", 30, Go);
        UiKit.Anchor((RectTransform)go.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-24f, 24f), new Vector2(252f, 154f));
        var t = go.GetComponentInChildren<Text>();
        t.supportRichText = true;
        t.text = "<size=72>GO</size>\n<size=22>出發實測</size>";
        t.lineSpacing = 0.9f;
        go.onClick.AddListener(() => menu.DepartFromUI());
        PadGlyph.Badges(go, PadBtn.Start, "G", 44f);
    }

    // ───────── 零件分類 ─────────

    /// <summary>零件在哪個分頁、哪個種類（數字鍵換零件時跳過去用）。</summary>
    static Kind KindOfPart(PartType t)
    {
        switch (t)
        {
            case PartType.Body: case PartType.BodyHalf: case PartType.BodyBeam: case PartType.BodySmall: return Kind.BodyBlocks;
            case PartType.Interior: return Kind.Seat;
            case PartType.CargoBox: return Kind.Cargo;
            default: return Kind.Engine;
        }
    }
    static Tab TabOfKind(Kind k) { return k <= Kind.Look || k == Kind.Material ? Tab.Body : k <= Kind.Susp || k == Kind.Seat ? Tab.Parts : Tab.Equip; }

    void SetTab(Tab t)
    {
        tab = t;
        kind = null;   // 換分頁：先看種類
        for (int i = 0; i < tabBtns.Length; i++)
            UiKit.SetButtonColor(tabBtns[i], i == (int)t ? TabOn : TabOff);
        BuildTiles();
    }

    void BuildTiles()
    {
        BuildTilesInner();
        Reflow();
        padItems.Clear();
        padFocus = -1;
        foreach (var tv in tiles)
            if (tv.btn != null) padItems.Add(new PadItem { rect = (RectTransform)tv.btn.transform, tv = tv });
        // 卡牌手感：一張一張發出來、指到會浮起來（CardHover）
        int n = 0;
        foreach (var tv in tiles)
        {
            if (tv.btn == null || !tv.btn.transform.IsChildOf(content)) continue;
            var card = tv.btn.GetComponent<CardHover>();
            if (card == null) card = tv.btn.gameObject.AddComponent<CardHover>();
            card.dealDelay = Mathf.Min(n++ * 0.035f, 0.4f);
        }
    }

    /// <summary>打開一個種類（看零件）；null = 回到種類清單。</summary>
    // ───────── 刷子：材質、車漆、貼紙（選了以後點車上的方塊才塗上去）─────────
    int matPick = -1, paintPick = -1, stickerPick = -1;   // -1 = 還沒選
    bool lookSticker;   // 外觀：現在拿的是貼紙（false = 車漆）

    void UpdateBrush()
    {
        var b = GridBuilder.Brush.None; int v = -1;
        if (kind == Kind.Material) { b = GridBuilder.Brush.Material; v = matPick; }
        else if (kind == Kind.Look) { b = lookSticker ? GridBuilder.Brush.Sticker : GridBuilder.Brush.Paint; v = lookSticker ? stickerPick : paintPick; }
        builder.brush = b;
        builder.brushValue = v;
    }

    void OpenKind(Kind? k)
    {
        Kind? from = kind;
        kind = k;
        BuildTiles();
        // 回到種類清單：選回剛剛那個種類
        if (k == null && from != null)
            for (int i = 0; i < padItems.Count; i++)
                if (padItems[i].tv.kind == (int)from.Value) { padFocus = i; OnPadFocus(); break; }
    }

    void BuildTilesInner()
    {
        builtTab = tab;
        for (int i = content.childCount - 1; i >= 0; i--) DestroyImmediate(content.GetChild(i).gameObject);
        area = content;
        tiles.Clear();
        hoverTip = null;
        rowLayout = true;

        var kinds = KindsOf[(int)tab];
        if (kind == null) { BuildKinds(kinds); RefreshTiles(); return; }

        // 零件（回到種類：手把 B，滑鼠點左上「‹ 返回」）
        float x = 14f;
        switch (kind.Value)
        {
            case Kind.Base: BuildChassis(x); break;
            case Kind.Look: rowLayout = false; BuildLook(); break;
            case Kind.Tires: BuildTires(x); break;
            case Kind.Steer:
                BuildChoiceRow(x, EquipmentCatalog.WheelNames, EquipmentCatalog.WheelIntro, EquipmentCatalog.WheelUse, EquipmentCatalog.WheelLoad,
                               e => e.wheel, (e, v) => e.wheel = v,
                               new[] { "EquipIcons/Steer_0", "EquipIcons/Steer_1", "EquipIcons/Steer_2", "EquipIcons/Steer_3", "EquipIcons/Steer_4" },
                               () => builder.Count(PartType.Interior) == 0 ? "沒有座椅不能裝方向盤：先在「配件 》座椅」放一張椅子" : null);
                break;
            case Kind.Wing:
                BuildChoiceRow(x, EquipmentCatalog.WingNames, EquipmentCatalog.WingIntro, EquipmentCatalog.WingUse, EquipmentCatalog.WingLoad,
                               e => e.wing, (e, v) => { e.wing = v; e.spoiler = v > 0; },
                               new[] { null, "EquipIcons/Wing_1", "EquipIcons/Wing_2", "EquipIcons/Wing_3", "EquipIcons/Wing_4" });
                break;
            case Kind.Guard:
                BuildChoiceRow(x, EquipmentCatalog.GuardNames, EquipmentCatalog.GuardIntro, EquipmentCatalog.GuardUse, EquipmentCatalog.GuardLoad,
                               e => e.guard, (e, v) => { e.guard = v; e.bumper = v > 0; },
                               new[] { null, "EquipIcons/Guard_1", "EquipIcons/Guard_2", "EquipIcons/Guard_3", "EquipIcons/Guard_4", "EquipIcons/Guard_5" });
                break;
            case Kind.Material:
                BuildChoiceRow(x, EquipmentCatalog.MatNames, EquipmentCatalog.MatIntro, EquipmentCatalog.MatUse, EquipmentCatalog.MatLoad,
                               e => matPick, (e, v) => { },
                               new[] { "EquipIcons/Mat_0", "EquipIcons/Mat_1", "EquipIcons/Mat_2", "EquipIcons/Mat_3", "EquipIcons/Mat_4", "EquipIcons/Mat_5" },
                               null, k => { matPick = k; Flash("點車上的主體、薄板換成「" + EquipmentCatalog.MatNames[k] + "」（按住拖曳連續換，右鍵換回鋼板）"); });
                break;
            case Kind.Susp:
                BuildChoiceRow(x, EquipmentCatalog.SuspNames, EquipmentCatalog.SuspIntro, EquipmentCatalog.SuspUse, EquipmentCatalog.SuspLoad,
                               e => e.suspType, (e, v) => e.suspType = v,
                               new[] { "EquipIcons/Susp_0", "EquipIcons/Susp_1", "EquipIcons/Susp_2", "EquipIcons/Susp_3", "EquipIcons/Susp_4" });
                break;
            case Kind.Cargo:
            {
                // 載物籃＋固定（不固定／綁帶／貨物網）
                foreach (int i in PartsOfKind(Kind.Cargo))
                {
                    tiles.Add(PartTile(i, PartCatalog.All[i], new Vector2(x, 14f), new Vector2(150f, 174f)));
                    x += 150f + 14f;
                }
                BuildPerfRow(2, x);
                break;
            }
            default:
            {
                const float w = 150f, h = 174f, gap = 14f;
                foreach (int i in PartsOfKind(kind.Value))
                {
                    tiles.Add(PartTile(i, PartCatalog.All[i], new Vector2(x, 14f), new Vector2(w, h)));
                    x += w + gap;
                }
                break;
            }
        }
        RefreshTiles();
    }

    static List<int> PartsOfKind(Kind k)
    {
        var list = new List<int>();
        for (int i = 0; i < PartCatalog.All.Length; i++)
        {
            var t = PartCatalog.All[i].type;
            if (t == PartType.Wheel || t == PartType.BigWheel || t == PartType.Chassis) continue;   // 輪胎、底盤有自己的種類
            if (KindOfPart(t) == k) list.Add(i);
        }
        return list;
    }

    /// <summary>種類清單：大格子，寫名字和一句話。</summary>
    void BuildKinds(Kind[] kinds)
    {
        const float w = 200f, h = 174f, gap = 14f;
        float x = 14f;
        foreach (var k in kinds)
        {
            var kk = k;
            var tv = new TileView { kind = (int)k };
            var b = UiKit.Button(area, "Kind_" + k, "", 18, TileCol);
            var r = (RectTransform)b.transform;
            UiKit.Anchor(r, Vector2.zero, Vector2.zero, new Vector2(x, 14f), new Vector2(w, h));
            // 圖片＋主文字（介紹放在滑過／選到時的說明框）
            TileIcon(r, KindIcon(k), new Vector2(w, h));
            TileName(r, KindNames[(int)k], w, 28);
            b.onClick.AddListener(() => OpenKind(kk));
            Hover(b.gameObject, Tip(KindNames[(int)k], KindIntro[(int)k], KindUse[(int)k]));
            tv.btn = b;
            tv.frame = b.GetComponent<Image>();
            tiles.Add(tv);
            x += w + gap;
        }
    }


    /// <summary>種類格子的圖（Blender 算的縮圖，跟零件格子同一種風格）。</summary>
    /// <summary>車上第一個這一類的零件（沒有回傳 null）。</summary>
    PartDef OnCar(PartType t)
    {
        if (builder == null) return null;
        foreach (var kv in builder.Blocks)
        {
            var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (bi != null && bi.def != null && bi.def.type == t) return bi.def;
        }
        return null;
    }

    Texture KindIcon(Kind k)
    {
        Sprite sp = null;
        var eq = builder != null ? builder.equip : null;
        switch (k)
        {
            // 種類格子的圖：車上現在用的是哪一種就顯示哪一種（還沒裝就顯示預設的）
            case Kind.Base: { var d = OnCar(PartType.Chassis); sp = Resources.Load<Sprite>("ChassisIcons/" + (d != null ? d.chassisId : "Sedan")); break; }
            case Kind.BodyBlocks: return PartIconSet.Get(PartType.Body);
            case Kind.Look: sp = Resources.Load<Sprite>("EquipIcons/Kind_Look"); break;
            case Kind.Material: sp = Resources.Load<Sprite>("EquipIcons/Mat_" + Mathf.Max(0, matPick)); break;
            case Kind.Engine: { var d = OnCar(PartType.Engine); sp = Resources.Load<Sprite>("EngineIcons/" + (d != null && d.engineId != null ? d.engineId : "Gasoline")); break; }
            case Kind.Tires:
            {
                PartDef d = null;
                foreach (var kv in builder.Blocks) { var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null; if (bi != null && bi.def != null && bi.def.tireId != null) { d = bi.def; break; } }
                sp = Resources.Load<Sprite>("TireIcons/" + (d != null ? d.tireId : "AllSeason"));
                break;
            }
            // 方向盤、懸吊、尾翼、保險桿：顯示車上現在裝的那一個
            case Kind.Steer: sp = Resources.Load<Sprite>("EquipIcons/Steer_" + (eq != null ? Mathf.Clamp(eq.wheel, 0, 4) : 0)); break;
            case Kind.Susp: sp = Resources.Load<Sprite>("EquipIcons/Susp_" + (eq != null ? Mathf.Clamp(eq.suspType, 0, 4) : 0)); break;
            case Kind.Seat: { var d = OnCar(PartType.Interior); sp = d != null ? Resources.Load<Sprite>("EquipIcons/" + d.PartKey) : null; if (sp == null) return PartIconSet.Get(PartType.Interior); break; }
            case Kind.Cargo: { var d = OnCar(PartType.CargoBox); sp = Resources.Load<Sprite>("EquipIcons/" + (d != null ? d.PartKey : "CargoBox")); break; }
            case Kind.Wing: sp = Resources.Load<Sprite>("EquipIcons/Wing_" + (eq != null && eq.wing > 0 ? eq.wing : 2)); break;
            case Kind.Guard: sp = Resources.Load<Sprite>("EquipIcons/Guard_" + (eq != null && eq.guard > 0 ? eq.guard : 2)); break;
        }
        if (sp == null && k == Kind.Base) sp = Resources.Load<Sprite>("ChassisIcons/Sedan");
        if (sp == null && k == Kind.Engine) sp = Resources.Load<Sprite>("EngineIcons/Gasoline");
        if (sp == null && k == Kind.Tires) sp = Resources.Load<Sprite>("TireIcons/AllSeason");
        if (sp == null && k == Kind.Wing) sp = Resources.Load<Sprite>("EquipIcons/Wing_2");    // 還沒算縮圖的：用大尾翼
        if (sp == null && k == Kind.Guard) sp = Resources.Load<Sprite>("EquipIcons/Guard_2");
        return sp != null ? sp.texture : null;
    }

    /// <summary>格子上方放一張圖（照比例塞進去）。</summary>
    static void TileIcon(RectTransform r, Texture tex, Vector2 size)
    {
        if (tex == null) return;
        float s = Mathf.Min(size.x - 30f, size.y - 58f);
        var box = UiKit.NewUI("IconBox", r);
        UiKit.Anchor(box, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(s, s));
        var ri = UiKit.NewUI("Icon", box).gameObject.AddComponent<RawImage>();
        ri.texture = tex;
        ri.raycastTarget = false;
        UiKit.Stretch(ri.rectTransform);
        var f = ri.gameObject.AddComponent<AspectRatioFitter>();
        f.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        f.aspectRatio = tex.width / (float)Mathf.Max(1, tex.height);
    }

    /// <summary>格子下方的主文字。</summary>
    static void TileName(RectTransform r, string text, float w, int fontSize)
    {
        var name = UiKit.Label(r, "Name", text, fontSize, FontStyle.Bold, Color.white);
        UiKit.Anchor(name.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(w, fontSize + 12f));
    }

    /// <summary>右上角的負荷數字。</summary>
    static void LoadBadge(RectTransform r, float load)
    {
        if (load <= 0f) return;
        var bd = UiKit.Panel(r, "Badge", new Color(0f, 0f, 0f, 0.55f));
        bd.raycastTarget = false;
        UiKit.Anchor(bd.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-4f, -4f), new Vector2(46f, 30f));
        var n = UiKit.Label(bd.rectTransform, "N", load.ToString("0.#"), 20, FontStyle.Bold, Color.white);
        UiKit.Stretch(n.rectTransform);
    }

    TileView PartTile(int index, PartDef d, Vector2 pos, Vector2 size)
    {
        var tv = new TileView { part = index };
        var b = UiKit.Button(area, "Part_" + d.type, "", 18, TileCol);
        var r = (RectTransform)b.transform;
        UiKit.Anchor(r, Vector2.zero, Vector2.zero, pos, size);
        tv.btn = b;
        tv.frame = b.GetComponent<Image>();
        b.onClick.AddListener(() => { builder.SelectPart(index); lastSelected = index; RefreshTiles(); });
        Hover(b.gameObject, PartTip(d));

        // 圖示（美術的零件圖；引擎用 Blender 算的縮圖；沒有就用零件顏色的方塊）
        Texture tex = PartIconSet.Get(d.type);
        var eng = EngineCatalog.Of(d);
        if (eng != null && eng.Icon != null) tex = eng.Icon.texture;
        var own = Resources.Load<Sprite>("EquipIcons/" + d.PartKey);   // 座椅、載物欄：Blender 算的縮圖
        if (own != null) tex = own.texture;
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

    static GameObject SelFrame(RectTransform parent) { return EdgeFrame(parent, SelEdge, 4f); }

    /// <summary>格子外圍一圈邊框（選中：細綠邊；手把選到：粗亮綠邊）。預設藏起來。</summary>
    static GameObject EdgeFrame(RectTransform parent, Color col, float t)
    {
        var f = UiKit.NewUI("Selected", parent);
        UiKit.Stretch(f);
        void E(Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var i = UiKit.Panel(f, "E", col);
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
            b.onClick.AddListener(() => { paintPick = k; lookSticker = false; RefreshTiles(); Flash("點車上的方塊塗成「" + CarDecor.PaintNames[k] + "」（按住拖曳連續塗，右鍵還原）"); });
            Hover(b.gameObject, Tip("車漆・" + CarDecor.PaintNames[i], "選好以後點車上的主體、薄板，一塊一塊塗。", "純外觀，不影響性能。"));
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
            b.onClick.AddListener(() => { stickerPick = k; lookSticker = true; RefreshTiles(); Flash(k == 0 ? "點方塊的某一面，把那一面的貼紙撕掉" : "點方塊的哪一面，就把「" + CarDecor.StickerNames[k] + "」貼在哪一面（右鍵撕掉）"); });
            Hover(b.gameObject, Tip("貼紙・" + CarDecor.StickerNames[i], i == 0 ? "選這個再點方塊的某一面：把那一面的貼紙撕掉。" : "選好以後點方塊的哪一面，就貼在哪一面。", "純外觀，不影響性能。"));
            tv.btn = b;
            tv.frame = b.GetComponent<Image>();
            tv.sel = SelFrame((RectTransform)b.transform);
            tiles.Add(tv);
        }
    }

    // ───────── 配備（固定配件）─────────
    // 左邊：操縱、懸吊、固定（－／＋ 調等級）；右邊：小配件（點一下裝上／拿掉）。每一級、每一個都佔負荷。

    void BuildEquip(float x0)
    {
        const float w = 200f, h = 174f, gap = 14f;   // 跟種類格子一樣大，一排（太多就捲）
        int n = 0;
        for (int i = 0; i < EquipmentCatalog.SmallNames.Length; i++)
        {
            if (i == 0 || i == 1 || i == 3 || i == 6) continue;   // 大燈、雨刷、涉水管、安全氣囊：不用了
            int k = i;
            int col = n;
            n++;
            var tv = new TileView { eqSmall = i };
            var b = UiKit.Button(area, "EqSmall" + i, EquipmentCatalog.SmallNames[i], 22, TileCol);
            var r = (RectTransform)b.transform;
            UiKit.Anchor(r, Vector2.zero, Vector2.zero, new Vector2(x0 + col * (w + gap), 14f), new Vector2(w, h));
            b.GetComponentInChildren<Text>().fontSize = 34;
            b.onClick.AddListener(() => ToggleSmall(k));
            Hover(b.gameObject, Tip(EquipmentCatalog.SmallNames[i], SmallIntro[i], EquipmentCatalog.SmallDesc[i] + DimText("（負荷 " + EquipmentCatalog.SmallLoad[i].ToString("0.#") + "）")));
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

    // ───────── 性能：操縱、懸吊、固定。跟輪胎一樣「挑零件」，每個零件就是一個等級 ─────────

    static readonly string[][] PerfParts =
    {
        new[] { "原廠方向機", "快速方向機", "運動方向機", "賽車方向機" },
        new[] { "原廠避震", "舒適避震", "加強避震", "空氣懸吊" },
        new[] { "不固定", "綁帶", "貨物網＋固定架" },
    };
    static readonly string[][] PerfIntro =
    {
        new[] { "車子原本的方向盤。", "方向盤轉一點，車頭就轉很多。", "更靈敏的轉向，過彎更穩。", "比賽用的轉向機構，反應最快。" },
        new[] { "車子原本的避震器。", "軟一點的避震，坐起來比較舒服。", "硬一點的避震，壓彎更穩。", "可以調高低的氣壓避震，又穩又舒服。" },
        new[] { "貨物就直接放著。", "用綁帶把貨物綁好。", "整片貨物網加鐵架，綁得死死的。" },
    };

    static string PerfUse(int row, int lv)
    {
        if (lv == 0) return "沒有加成，也不佔負荷。";
        string l = DimText("（負荷 " + (lv * EquipmentCatalog.BigLoad[row]).ToString("0.#") + "）");
        switch (row)
        {
            case 0: return "靈活 +" + lv + "、穩定 +" + lv + "，方向盤轉得比較多。" + l;
            case 1: return "穩定 +" + lv + "、舒適 +" + lv + "，坑洞的顛簸傳進車內比較少。" + l;
            default: return (lv == 1 ? "急煞時貨物不會飛出去。" : "急煞不會飛出去，貨物也比較不怕震。") + l;
        }
    }

    /// <summary>操縱／懸吊／固定其中一種：一排零件，每個零件就是一個等級。</summary>
    void BuildPerfRow(int row, float x)
    {
        const float w = 170f, h = 174f, gap = 12f;
        for (int lv = 0; lv <= EquipmentCatalog.BigMax[row] && lv < PerfParts[row].Length; lv++)
        {
            int r = row, k = lv;
            var tv = new TileView { eqBig = row, perfLevel = lv };
            var b = UiKit.Button(area, "Perf" + row + "_" + lv, "", 20, TileCol);
            UiKit.Anchor((RectTransform)b.transform, Vector2.zero, Vector2.zero, new Vector2(x, 14f), new Vector2(w, h));
            var t = b.GetComponentInChildren<Text>();
            t.supportRichText = true;
            t.text = "<size=24>" + PerfParts[row][lv] + "</size>\n<size=18><color=#cfd8e0>" + (lv == 0 ? "原廠" : "Lv " + lv) + "</color></size>";
            t.rectTransform.offsetMin = new Vector2(10f, 10f); t.rectTransform.offsetMax = new Vector2(-10f, -10f);
            b.onClick.AddListener(() => SetPerf(r, k));
            Hover(b.gameObject, Tip(PerfParts[row][lv], PerfIntro[row][lv], PerfUse(row, lv)));
            tv.btn = b;
            tv.frame = b.GetComponent<Image>();
            tiles.Add(tv);
            x += w + gap;
        }
    }

    /// <summary>一排「挑一個」的零件（方向盤、尾翼、保險桿）：存在配備裡，一台車一個。</summary>
    void BuildChoiceRow(float x, string[] names, string[] intros, string[] uses, float[] loads,
                        System.Func<Equipment, int> get, System.Action<Equipment, int> set, string[] icons = null, System.Func<string> blocked = null,
                        System.Action<int> pick = null)
    {
        const float w = 170f, h = 174f, gap = 12f;
        for (int i = 0; i < names.Length; i++)
        {
            int k = i;
            var tv = new TileView { choice = i, choiceGet = get };
            var b = UiKit.Button(area, "Choice" + i, "", 20, TileCol);
            UiKit.Anchor((RectTransform)b.transform, Vector2.zero, Vector2.zero, new Vector2(x, 14f), new Vector2(w, h));
            var r = (RectTransform)b.transform;
            var tex = icons != null && i < icons.Length && icons[i] != null ? Resources.Load<Sprite>(icons[i]) : null;
            if (tex != null) TileIcon(r, tex.texture, new Vector2(w, h));
            else if (icons != null && i < icons.Length && icons[i] != null)
            {
                // 還沒算縮圖：先放名字的第一個字
                var ph = UiKit.Label(r, "Placeholder", names[i].Substring(0, 1), 64, FontStyle.Bold, new Color(1f, 1f, 1f, 0.5f));
                UiKit.Anchor(ph.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(w, 100f));
            }
            else
            {
                // 「不裝」：沒有圖，畫一個大大的 ×
                var none = UiKit.Label(r, "None", "×", 80, FontStyle.Bold, new Color(1f, 1f, 1f, 0.35f));
                UiKit.Anchor(none.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(w, 100f));
            }
            TileName(r, names[i], w, 22);
            LoadBadge(r, loads[i]);
            b.onClick.AddListener(() =>
            {
                if (pick != null) { pick(k); RefreshTiles(); return; }   // 刷子（材質）：只是選，點車上的方塊才換
                // 還沒有底座不能開始組裝；方向盤要先有座椅
                if (builder.CurrentChassis == null) { Flash(GridBuilder.NoBaseMessage); return; }
                string why = blocked != null ? blocked() : null;
                if (why != null) { Flash(why); return; }
                var next = builder.equip.Clone();
                next.Upgrade();
                set(next, k);
                if (!EquipFits(next)) return;
                builder.SetEquip(next);
                RefreshTiles();
                RefreshLoad();
            });
            Hover(b.gameObject, Tip(names[i], intros[i], uses[i] + (loads[i] > 0f ? DimText("（負荷 " + loads[i].ToString("0.#") + "）") : "")));
            tv.btn = b;
            tv.frame = b.GetComponent<Image>();
            tiles.Add(tv);
            x += w + gap;
        }
    }

    void SetPerf(int row, int lv)
    {
        int cur = EquipmentCatalog.GetBig(builder.equip, row);
        if (cur != lv) ChangeBig(row, lv - cur);
        RefreshTiles();
    }

    // ───────── 基底（底盤清單）─────────
    // 四輪：轎車、掀背車、旅行車、雙門跑車、敞篷車、皮卡車、麵包車、多功能越野車、高爾夫球車

    void BuildChassis(float x)
    {
        const float h = 174f, gap = 10f, w = 132f;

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

    void BuildTires(float x)
    {
        const float h = 174f, gap = 10f, w = 132f;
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
            if (!builder.SetTires(t)) Flash("車上還沒有輪子：先在「車體 → 基底」選一個底盤");
            RefreshTiles(); RefreshLoad();
        });
        string grip = "抓地 乾 " + t.grip.ToString("0.0#") + "／雨 " + t.wetGrip.ToString("0.0#");
        string spd = t.speedMul != 1f ? "　極速 ×" + t.speedMul.ToString("0.0#") : "";
        string str = t.strafe ? "　方向鍵＝橫移" : (t.steerMul != 1f ? "　轉向 ×" + t.steerMul.ToString("0.0#") : "");
        Hover(b.gameObject, Tip(t.name, t.description + "。", t.effect + "\n" + DimText(grip + spd + str + "　負荷 " + (t.load * 4f).ToString("0.#") + "（四顆）")));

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
        Hover(b.gameObject, Tip(c.name, c.description + "。" + DimText("（" + c.drive + "，" + c.TotalWidth + "×" + c.length + " 格）"),
              "速度 " + c.speed.ToString("0.#") + "　靈活 " + c.agility.ToString("0.#") + "　穩定 " + c.stability.ToString("0.#") +
              "　舒適 " + c.comfort.ToString("0.#") + "　負荷上限 +" + c.loadCapacity.ToString("0.#")));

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
            Flash(builder.LoadShortMessage());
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

    // ───────── 說明文案：名字＋一句介紹，下一行「用處」 ─────────

    static string Tip(string title, string intro, string use)
    {
        return "<color=#ffd27a><size=25>" + title + "</size></color>　" + intro +
               (string.IsNullOrEmpty(use) ? "" : "\n<color=#8fe39b>用處</color>　" + use);
    }
    static string DimText(string s) { return "<color=#b8c4d0>" + s + "</color>"; }

    static readonly string[] BigIntro = { "方向盤和轉向機構的升級。", "避震器的升級。", "綁貨物用的固定架和網子。" };
    static readonly string[] SmallIntro = { "車頭的大燈。", "擋風玻璃的雨刷。", "車尾的擾流板。", "把進氣口拉到車頂的管子。", "車頭車尾的鐵保險桿。", "一個很大聲的喇叭。", "方向盤和座位前的氣囊。" };

    /// <summary>零件的說明（介紹＋用處，用處後面附負荷）。</summary>
    static string PartTip(PartDef d)
    {
        string intro, use;
        switch (d.type)
        {
            case PartType.Body:     intro = "車身的基本方塊（2×2×2）。"; use = "每塊 +1 負荷上限；蓋在座位上方能遮雨。疊太高重心會變高。"; break;
            case PartType.BodyHalf: intro = "半塊厚的車身板（2×2×1），可以轉方向。"; use = "當地板、車門、車頂；比主體輕，+0.5 負荷上限。"; break;
            case PartType.Engine:
            {
                var e = EngineCatalog.Of(d);
                intro = e != null ? e.intro + DimText("（" + e.size.x + "×" + e.size.y + "×" + e.size.z + "，一台車一顆）") : d.description;
                use = e != null ? e.use : null;
                break;
            }
            case PartType.Interior:
            case PartType.CargoBox:
                SeatCargoText(d.PartKey, out intro, out use); break;
            case PartType.Wheel:    intro = "一般輪胎。"; use = "讓車子跑得動；跨不過高台階。"; break;
            case PartType.BigWheel: intro = "半徑 1.6 倍的大輪子。"; use = "跨得過台階和坑洞；但車身變高，比較容易翻。"; break;
            default:                intro = d.description; use = null; break;
        }
        if (d.load > 0f) use = (use ?? "") + DimText("（負荷 " + d.load.ToString("0.#") + "）");
        return Tip(d.displayName, intro, use);
    }

    /// <summary>座椅、載物欄的介紹＋用處。</summary>
    static void SeatCargoText(string key, out string intro, out string use)
    {
        switch (key)
        {
            case "Seat_Sofa":       intro = "客廳的沙發直接搬上車（2×2×1）。"; use = "一張坐兩個人、舒適 +3；很重又佔位子。上面沒東西遮會淋雨。"; break;
            case "Seat_Plastic":    intro = "大病區經典款（1×2×1）。"; use = "很輕很便宜；但乘客坐不穩，比較容易被甩出車外。（舒適 −0.5）"; break;
            case "Seat_Eject":      intro = "戰鬥機拆下來的彈射座椅（1×2×1）。"; use = "平常跟一般座椅一樣；只要任務失敗，就把乘客彈射上天。"; break;
            case "Cargo_Safe":      intro = "又厚又重的保險箱（1×1×1）。"; use = "貨物鎖在裡面：不會掉、不會壞、不怕雨；但很重，車子被壓低。"; break;
            case "Cargo_Dimension": intro = "連到異次元的箱子（1×1×1）。"; use = "一個就裝得下全部貨物，而且沒有重量；但貨物會隨時間慢慢壞掉，開越久壞越多。"; break;
            case "Cargo_Piggy":     intro = "粉紅色的小豬撲滿（1×1×1）。"; use = "貨物平安送到，每隻多給 15 點；撞太大力會破掉，貨物跟著飛出去。"; break;
            case "CargoBox":        intro = "木板釘的籃子，放一件貨物（1×1×1）。"; use = "一般的載物欄；沒裝「固定」配備，急煞時貨物會飛出去。"; break;
            default:                intro = "一般的汽車座椅，坐一位乘客（1×2×1）。"; use = "座位 +1、舒適 +1；上面沒東西遮就會淋雨。"; break;
        }
    }


    void Hover(GameObject go, string text)
    {
        var h = go.AddComponent<HoverTip>();
        h.text = text;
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

        // 「全部拆除？」確認框開著：只處理確認框（選單模式，按鈕用十字鍵選）
        // 存檔視窗開著：只處理它（返回鍵關掉）
        if (saveRoot != null && saveRoot.activeSelf)
        {
            if (GameInput.MenuBackPressed) CloseSaves();
            return;
        }

        if (confirmRoot != null && confirmRoot.activeSelf)
        {
            if (GameInput.MenuBackPressed) CloseConfirm(false);
            return;
        }

        // 正在看新手教學的說明：只更新畫面，不處理操作
        if (TutorialGuide.Modal)
        {
            if (builtTab != tab) SetTab(tab);
            GamepadNav.BuildFocus = null;
            if (Time.unscaledTime >= nextRefresh) { nextRefresh = Time.unscaledTime + 0.2f; RefreshLoad(); RefreshCard(); RefreshTiles(); }
            return;
        }

        // ── 上一步／下一步（Ctrl+Z／Ctrl+Y）、E 重置車庫 ──
        history.Track(builder);
        if (GameInput.UndoPressed) DoUndo();
        else if (GameInput.RedoPressed) DoRedo();
        RefreshHistoryBtns();
        if (GameInput.ResetGaragePressed) { OpenResetConfirm(); return; }

        // ── 手把：LB／RB 換分頁、十字鍵選格子、右手按鍵做事 ──
        GamepadNav.MarkBuildMode();
        if (Shortcuts()) return;
        if (GamepadNav.CursorMode) PadUpdate();
        else
        {
            builder.padCanPlace = builder.padCanRemove = true;
            GamepadNav.BuildFocus = null;
        }
        RemoveAllInput();

        if (builtTab != tab) SetTab(tab);
        UpdateBrush();

        // 第一次的箭頭提示：上下跳
        if (guideHint != null && guideHint.activeSelf)
            guideHintRect.anchoredPosition = guideHintPos + Vector2.down * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f)) * 10f;

        // 用數字鍵換零件時，分頁跟著跳過去
        int sel = builder.SelectedIndex;
        if (sel != lastSelected)
        {
            if (lastSelected >= 0)
            {
                var k = KindOfPart(PartCatalog.All[sel].type);
                if (tab != TabOfKind(k)) SetTab(TabOfKind(k));
                if (kind != k) OpenKind(k);
            }
            lastSelected = sel;
            RefreshTiles();
        }

        // GridBuilder 的提示（放不下、解鎖……）
        string h = builder.Hint;
        if (!string.IsNullOrEmpty(h) && h != lastHint) Flash(h);
        lastHint = h;
        if (flashBox.activeSelf && Time.unscaledTime > flashUntil) { flashBox.SetActive(false); builder.Hint = ""; lastHint = ""; }

        string tip = hoverTip ?? "";
        if (tipText.text != tip)
        {
            tipText.text = tip;
            tipBg.gameObject.SetActive(tip.Length > 0);
            if (tip.Length > 0) tipBg.rectTransform.sizeDelta = new Vector2(760f, tipText.preferredHeight + 22f);
        }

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

    // ───────── 給新手教學（TutorialGuide）用 ─────────

    /// <summary>存檔視窗、確認框開著（教學先藏起來）。</summary>
    public bool Busy => (saveRoot != null && saveRoot.activeSelf) || (confirmRoot != null && confirmRoot.activeSelf);
    public RectTransform CardRect => cardRect;
    public RectTransform GoRect => (RectTransform)root.transform.Find("Go");

    public OrderCheck CheckOrder()
    {
        var parts = new List<PartDef>();
        foreach (var kv in builder.Blocks)
        {
            var info = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (info != null) parts.Add(info.def);
        }
        parts.AddRange(EquipmentCatalog.Defs(builder.equip));
        parts.AddRange(EquipmentCatalog.MatDefs(builder.Blocks));
        return OrderCheck.Evaluate(OrderBook.Current, parts);
    }

    public enum GuideStage { Panel, Tab, Back, Kind, Tile, Place }

    /// <summary>要拿到這一類零件，現在該按哪裡：打開面板 → 分頁 → 種類 → 零件 → 放到車上（Place 沒有按鈕，回傳 null）。</summary>
    public RectTransform GuideTarget(PartType want, out GuideStage stage, out string name)
    {
        Kind k = want == PartType.Chassis ? Kind.Base : KindOfPart(want);
        Tab t = TabOfKind(k);
        name = "";
        if (panelSize == PanelSize.Collapsed) { stage = GuideStage.Panel; return (RectTransform)sizeBtn.transform; }
        if (tab != t) { stage = GuideStage.Tab; name = TabNames[(int)t]; return (RectTransform)tabBtns[(int)t].transform; }
        if (kind == null)
        {
            stage = GuideStage.Kind; name = KindNames[(int)k];
            foreach (var tv in tiles) if (tv.kind == (int)k && tv.btn != null) return (RectTransform)tv.btn.transform;
            return null;
        }
        if (kind.Value != k) { stage = GuideStage.Back; return (RectTransform)root.transform.Find("Orders"); }

        var sel = builder.SelectedIndex >= 0 ? PartCatalog.All[builder.SelectedIndex] : null;
        if (want != PartType.Chassis && sel != null && sel.type == want && PlayerProgress.IsUnlocked(sel)) { stage = GuideStage.Place; return null; }
        stage = GuideStage.Tile;
        foreach (var tv in tiles)
        {
            if (tv.btn == null) continue;
            if (want == PartType.Chassis ? tv.chassis != null : tv.part >= 0 && PartCatalog.All[tv.part].type == want && PlayerProgress.IsUnlocked(PartCatalog.All[tv.part]))
            {
                name = want == PartType.Chassis ? ChassisCatalog.Find(tv.chassis).name : PartCatalog.All[tv.part].displayName;
                return (RectTransform)tv.btn.transform;
            }
        }
        return null;
    }

    // ───────── 手把 ─────────

    /// <summary>手把、鍵盤、滑鼠都能用的快捷鍵：換分頁、返回、出發、駕駛模式、面板大小。回傳 true = 這格已經離開組裝。</summary>
    bool Shortcuts()
    {
        // LB／RB（1／3）：換分頁（頭尾相接）
        int tabDir = GameInput.PadTabPressed;
        if (tabDir != 0) SetTab((Tab)(((int)tab + tabDir + TabNames.Length) % TabNames.Length));
        // L3（Tab）：面板 收起／預設／展開
        if (GameInput.PadPanelSizePressed) CyclePanelSize();
        // B（Esc）：零件 → 種類 → 離開組裝（回到原本的按鈕：顧客訂單／自由組裝）
        if (GameInput.MenuBackPressed)
        {
            Sfx.Ui("ui_back");
            if (kind != null) OpenKind(null);
            else { menu.BackFromAssembly(); return true; }
        }
        // Start（G）出發、R3（R）換駕駛、View（T）存檔／工具視窗
        if (GameInput.PadStartPressed) { menu.DepartFromUI(); return true; }
        if (GameInput.TestDrivePressed) { OpenSaves(); return true; }
        return false;
    }

    void PadUpdate()
    {
        if (padFocus < 0 || padFocus >= padItems.Count) { padFocus = DefaultFocus(); OnPadFocus(); }
        var cur = padFocus >= 0 && padFocus < padItems.Count ? padItems[padFocus] : null;

        // 十字鍵／方向鍵：←→ 照順序選上一個、下一個（頭尾相接）；↑↓ 拉近拉遠視角
        var nav = GameInput.PadNav;
        if (nav.x != 0 && padItems.Count > 0)
        {
            padFocus = ((padFocus < 0 ? 0 : padFocus) + nav.x + padItems.Count) % padItems.Count;
            OnPadFocus();
            Sfx.Play("ui_tick", 0.3f, 1f, 0.02f, 0.05f);   // 左右換選項：嗶
            cur = padItems[padFocus];
        }
        ZoomView();

        var tv = cur != null ? cur.tv : null;
        GamepadNav.BuildFocus = cur != null ? cur.rect : null;

        bool isPart = tv != null && tv.part >= 0;
        bool unlocked = isPart && PlayerProgress.IsUnlocked(PartCatalog.All[tv.part]);
        // 放零件、拿零件交給 GridBuilder（格子游標）；其他項目的 A／X 在這裡處理
        builder.padCanPlace = unlocked && builder.SelectedIndex == tv.part;
        // 刷子：選到「目前拿著的那一格」時，確定鍵交給格子游標去塗（第一次按是選這一格）
        if (tv != null && builder.brush != GridBuilder.Brush.None && builder.brushValue >= 0)
        {
            bool held = builder.brush == GridBuilder.Brush.Material ? tv.choice == matPick && tv.choice >= 0
                      : builder.brush == GridBuilder.Brush.Paint ? tv.paint >= 0 && tv.paint == paintPick
                      : tv.sticker >= 0 && tv.sticker == stickerPick;
            builder.padCanPlace = held;
        }
        builder.padCanRemove = true;
        if (GameInput.PadPlacePressed && !builder.padCanPlace)
        {
            // 面板收起時按確定：先回到預設大小
            if (panelSize == PanelSize.Collapsed) { panelSize = PanelSize.Normal; ApplyPanelLayout(true); return; }
            if (tv != null) PadUse(tv);
        }

        UpdatePrompts(cur, isPart, unlocked);
    }

    OrbitCamera orbitCam;

    // ───────── 長按拆除鍵：拆掉車上全部這一類的零件（先跳確認框，預設選「取消」）─────────
    const float LongPress = 0.7f;
    float removeDownAt = -1f;
    bool removeLongDone;
    GameObject confirmRoot;
    Text confirmText;
    Button confirmOk, confirmCancel;
    Kind confirmKind;

    // 可以裝很多個的零件：主體、引擎、座椅、載物籃
    static bool CanRemoveAll(Kind k) { return k == Kind.BodyBlocks || k == Kind.Engine || k == Kind.Seat || k == Kind.Cargo; }

    void RemoveAllInput()
    {
        if (kind == null || !CanRemoveAll(kind.Value)) { removeDownAt = -1f; return; }
        // 空按就算：不用對準任何東西（游標、滑鼠指哪裡都一樣）
        // 拆除鍵短按改成「放開時」才拆游標／滑鼠指著的那一塊，長按就不會先拆掉一塊
        builder.padCanRemove = false;

        bool held = GameInput.PadRemoveHeld;
        if (held)
        {
            if (removeDownAt < 0f) { removeDownAt = Time.unscaledTime; removeLongDone = false; }
            else if (!removeLongDone && Time.unscaledTime - removeDownAt >= LongPress) { removeLongDone = true; OpenConfirm(kind.Value); }
        }
        else if (removeDownAt >= 0f)
        {
            if (!removeLongDone) builder.padRemoveRequest = true;   // 短按：拆游標（滑鼠）指著的那一塊
            removeDownAt = -1f;
        }
    }

    bool confirmReset;   // 確認框是「重置車庫」（E），不是手把長按的全拆某一類

    void OpenResetConfirm()
    {
        if (confirmRoot == null) BuildConfirm();
        confirmReset = true;
        confirmAction = null;
        confirmText.text = "是否確定重置車庫？";
        confirmRoot.SetActive(true);
        confirmRoot.transform.SetAsLastSibling();
        builder.enabled = false;
        GamepadNav.Focus(confirmCancel.gameObject);   // 預設選「取消」
    }

    Button basicBtn;   // 左上「存檔」

    // ───────── 存檔：每張委託、自由組裝各自 3 格（PlayerPrefs，失敗、重來都不會清掉）─────────
    const int SaveSlotCount = 3;
    GameObject saveRoot;
    Text saveTitle;
    readonly Text[] slotInfo = new Text[SaveSlotCount];
    readonly Button[] slotSave = new Button[SaveSlotCount], slotLoad = new Button[SaveSlotCount];
    Button saveClose;
    Button toolUndo, toolRedo, toolReset;   // 存檔視窗下面一排：上一步／下一步／重置車庫（手把沒有空的按鍵，放這裡）

    /// <summary>目前在哪一個存檔區：委託 c{id}，自由組裝 free。</summary>
    static string SaveContext()
    {
        var c = TestDriveSession.CurrentCommission;
        return OrderBook.Free || c == null ? "free" : "c" + c.id;
    }

    static string SaveKey(string ctx, int i) { return "SAC_carsave_" + ctx + "_" + i; }

    static CarBlueprint ReadSlot(string ctx, int i)
    {
        string json = PlayerPrefs.GetString(SaveKey(ctx, i), "");
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonUtility.FromJson<CarBlueprint>(json); } catch { return null; }
    }

    void OpenSaves()
    {
        if (builder == null) return;
        if (saveRoot == null) BuildSaves();
        RefreshSaves();
        saveRoot.SetActive(true);
        saveRoot.transform.SetAsLastSibling();
        builder.enabled = false;
        GamepadNav.Focus(slotSave[0].gameObject);
    }

    void CloseSaves()
    {
        if (saveRoot == null) return;
        saveRoot.SetActive(false);
        builder.enabled = true;
        var es = UnityEngine.EventSystems.EventSystem.current;
        if (es != null) es.SetSelectedGameObject(null);
    }

    void SaveTo(int i)
    {
        var bp = builder.Snapshot();
        bp.name = "存檔 " + (i + 1);
        string ctx = SaveContext();
        PlayerPrefs.SetString(SaveKey(ctx, i), JsonUtility.ToJson(bp));
        PlayerPrefs.SetString(SaveKey(ctx, i) + "_time", DateTime.Now.ToString("MM/dd HH:mm"));
        PlayerPrefs.Save();
        RefreshSaves();
        Flash("存到「存檔 " + (i + 1) + "」了");
    }

    void LoadFrom(int i)
    {
        var bp = ReadSlot(SaveContext(), i);
        if (bp == null) { Flash("「存檔 " + (i + 1) + "」是空的"); return; }
        builder.LoadBlueprint(bp);
        CloseSaves();
        RefreshTiles();
        RefreshLoad();
        Flash("讀取「存檔 " + (i + 1) + "」（Ctrl+Z 可以回到剛剛的車）");
    }

    void RefreshSaves()
    {
        string ctx = SaveContext();
        var c = TestDriveSession.CurrentCommission;
        saveTitle.text = ctx == "free" ? "存檔・工具（自由組裝）" : "存檔・工具（" + c.client + " 的委託）";
        for (int i = 0; i < SaveSlotCount; i++)
        {
            var bp = ReadSlot(ctx, i);
            string head = "<b>存檔 " + (i + 1) + "</b>　";
            if (bp == null) { slotInfo[i].text = head + "<color=#9aa3ad>（空）</color>"; }
            else
            {
                string chassis = "沒有底座";
                foreach (var b in bp.blocks)
                {
                    var d = CarLibrary.FindPart(b.part);
                    if (d != null && d.chassisId != null) { chassis = d.displayName; break; }
                }
                slotInfo[i].text = head + chassis + "・" + bp.blocks.Count + " 個零件\n<size=16><color=#9aa3ad>" + PlayerPrefs.GetString(SaveKey(ctx, i) + "_time", "") + "</color></size>";
            }
            slotSave[i].GetComponentInChildren<Text>().text = "存";   // 有沒有存過都寫「存」（存了就蓋掉舊的）
            var lt = slotLoad[i].GetComponentInChildren<Text>();
            lt.color = bp == null ? new Color(1f, 1f, 1f, 0.35f) : Color.white;
        }
    }

    void BuildSaves()
    {
        var box = UiKit.Panel(root.transform, "SaveSlots", new Color(0.08f, 0.12f, 0.18f, 0.88f));
        UiKit.Anchor(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(560f, 480f));
        saveRoot = box.gameObject;
        saveTitle = UiKit.Label(box.rectTransform, "Title", "存檔", 28, FontStyle.Bold, Color.white);
        UiKit.Anchor(saveTitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(520f, 44f));
        for (int i = 0; i < SaveSlotCount; i++)
        {
            int k = i;
            float y = -72f - i * 92f;
            var row = UiKit.Panel(box.rectTransform, "Slot" + i, new Color(1f, 1f, 1f, 0.06f));
            UiKit.Anchor(row.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(520f, 80f));
            slotInfo[i] = UiKit.Label(row.rectTransform, "Info", "", 20, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            slotInfo[i].supportRichText = true;
            UiKit.Anchor(slotInfo[i].rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(290f, 72f));
            slotSave[i] = UiKit.Button(row.rectTransform, "Save", "存", 22, new Color(0.13f, 0.45f, 0.26f, 0.95f));
            UiKit.Anchor((RectTransform)slotSave[i].transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-118f, 0f), new Vector2(96f, 56f));
            slotSave[i].onClick.AddListener(() => SaveTo(k));
            slotLoad[i] = UiKit.Button(row.rectTransform, "Load", "讀取", 22, new Color(0.20f, 0.35f, 0.60f, 0.95f));
            UiKit.Anchor((RectTransform)slotLoad[i].transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(96f, 56f));
            slotLoad[i].onClick.AddListener(() => LoadFrom(k));
        }
        saveClose = UiKit.Button(box.rectTransform, "Close", "關閉", 22, new Color(0.35f, 0.36f, 0.40f, 0.95f));
        UiKit.Anchor((RectTransform)saveClose.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(160f, 50f));
        saveClose.onClick.AddListener(CloseSaves);

        // 工具：上一步／下一步（視窗不關，可以連按）、重置車庫（關掉視窗、跳確認框）
        toolUndo = ToolBtn(box.rectTransform, "Undo", "上一步", -176f, new Color(0.55f, 0.42f, 0.16f, 0.95f));
        toolUndo.onClick.AddListener(() => { DoUndo(); RefreshSaves(); });
        toolRedo = ToolBtn(box.rectTransform, "Redo", "下一步", 0f, new Color(0.55f, 0.42f, 0.16f, 0.95f));
        toolRedo.onClick.AddListener(() => { DoRedo(); RefreshSaves(); });
        toolReset = ToolBtn(box.rectTransform, "Reset", "重置車庫", 176f, new Color(0.62f, 0.20f, 0.18f, 0.95f));
        toolReset.onClick.AddListener(() => { CloseSaves(); OpenResetConfirm(); });

        // 十字鍵：上下換格、左右在「存／讀取」之間
        for (int i = 0; i < SaveSlotCount; i++)
        {
            Selectable up = i > 0 ? slotSave[i - 1] : null, upL = i > 0 ? slotLoad[i - 1] : null;
            Selectable dn = i < SaveSlotCount - 1 ? slotSave[i + 1] : (Selectable)toolUndo, dnL = i < SaveSlotCount - 1 ? slotLoad[i + 1] : (Selectable)toolRedo;
            slotSave[i].navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = slotLoad[i], selectOnUp = up, selectOnDown = dn };
            slotLoad[i].navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = slotSave[i], selectOnUp = upL, selectOnDown = dnL };
        }
        Selectable lastRow = slotSave[SaveSlotCount - 1], lastRowL = slotLoad[SaveSlotCount - 1];
        toolUndo.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = toolRedo, selectOnLeft = toolReset, selectOnUp = lastRow, selectOnDown = saveClose };
        toolRedo.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = toolReset, selectOnLeft = toolUndo, selectOnUp = lastRowL, selectOnDown = saveClose };
        toolReset.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = toolUndo, selectOnLeft = toolRedo, selectOnUp = lastRowL, selectOnDown = saveClose };
        saveClose.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = toolRedo };
        saveRoot.SetActive(false);
    }

    Button ToolBtn(RectTransform parent, string name, string label, float x, Color col)
    {
        var b = UiKit.Button(parent, name, label, 22, col);
        UiKit.Anchor((RectTransform)b.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(x, 82f), new Vector2(160f, 54f));
        return b;
    }
    System.Action confirmAction;   // 不是 null：確認框是別的用途（基礎款），按確定就跑這個

    void OpenBasicConfirm()
    {
        var c = TestDriveSession.CurrentCommission;
        if (OrderBook.Free || c == null) { Flash("自由組裝沒有基礎款"); return; }
        if (confirmRoot == null) BuildConfirm();
        confirmReset = false;
        confirmAction = () =>
        {
            Flash(builder.BuildBasic(c));
            RefreshTiles();
            RefreshLoad();
        };
        confirmText.text = "換成「" + c.client + "」的基礎款？\n目前的車會被蓋掉";
        confirmRoot.SetActive(true);
        confirmRoot.transform.SetAsLastSibling();
        builder.enabled = false;
        GamepadNav.Focus(confirmCancel.gameObject);
    }

    void OpenConfirm(Kind k)
    {
        if (confirmRoot == null) BuildConfirm();
        confirmAction = null;
        confirmReset = false;
        confirmKind = k;
        confirmText.text = k == Kind.BodyBlocks ? "是否清空車輛"
                                                : "要拆掉車上全部的「" + KindNames[(int)k] + "」嗎？";
        confirmRoot.SetActive(true);
        confirmRoot.transform.SetAsLastSibling();
        builder.enabled = false;   // 確認框開著：不能拼裝
        GamepadNav.Focus(confirmCancel.gameObject);   // 預設選「取消」
    }

    void CloseConfirm(bool ok)
    {
        if (confirmRoot == null) return;
        confirmRoot.SetActive(false);
        builder.enabled = true;
        removeDownAt = -1f;
        var es = UnityEngine.EventSystems.EventSystem.current;
        if (es != null) es.SetSelectedGameObject(null);
        if (confirmReset)
        {
            confirmReset = false;
            if (!ok) return;
            builder.ClearCar();
            Flash("車庫已重置（Ctrl+Z 可以還原）");
            RefreshTiles();
            RefreshLoad();
            return;
        }
        if (!ok) return;
        if (confirmAction != null) { var a = confirmAction; confirmAction = null; a(); return; }
        int n = 0;
        switch (confirmKind)
        {
            case Kind.BodyBlocks:   // 主體長按：清空車輛，只留底盤
                n = builder.ClearToChassis();
                Flash(n > 0 ? "車子清空了，只留底盤" : "車上只有底盤了");
                RefreshTiles();
                RefreshLoad();
                return;
            case Kind.Engine: n = builder.RemoveAllOfType(PartType.Engine); break;
            case Kind.Seat: n = builder.RemoveAllOfType(PartType.Interior); break;
            case Kind.Cargo: n = builder.RemoveAllOfType(PartType.CargoBox); break;
            case Kind.Wing:
            case Kind.Guard:
            {
                var next = builder.equip.Clone();
                next.Upgrade();
                if (confirmKind == Kind.Wing) { n = next.wing > 0 ? 1 : 0; next.wing = 0; next.spoiler = false; }
                else { n = next.guard > 0 ? 1 : 0; next.guard = 0; next.bumper = false; }
                builder.SetEquip(next);
                break;
            }
        }
        Flash(n > 0 ? "拆掉了全部的「" + KindNames[(int)confirmKind] + "」" : "車上沒有「" + KindNames[(int)confirmKind] + "」");
        RefreshTiles();
        RefreshLoad();
    }

    void BuildConfirm()
    {
        // 小小的半透明框，後面的車還看得到（不蓋整個畫面）
        var box = UiKit.Panel(root.transform, "ConfirmRemoveAll", new Color(0.08f, 0.12f, 0.18f, 0.72f));
        UiKit.Anchor(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(420f, 150f));
        confirmRoot = box.gameObject;
        confirmText = UiKit.Label(box.rectTransform, "Text", "", 24, FontStyle.Bold, Color.white);
        UiKit.Anchor(confirmText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(400f, 56f));
        confirmOk = UiKit.Button(box.rectTransform, "Ok", "確定", 24, new Color(0.62f, 0.20f, 0.18f, 0.9f));
        UiKit.Anchor((RectTransform)confirmOk.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-85f, 16f), new Vector2(150f, 54f));
        confirmCancel = UiKit.Button(box.rectTransform, "Cancel", "取消", 24, new Color(0.35f, 0.36f, 0.40f, 0.9f));
        UiKit.Anchor((RectTransform)confirmCancel.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(85f, 16f), new Vector2(150f, 54f));
        confirmOk.onClick.AddListener(() => CloseConfirm(true));
        confirmCancel.onClick.AddListener(() => CloseConfirm(false));
        // 十字鍵只在這兩顆之間左右切換
        confirmOk.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = confirmCancel, selectOnLeft = confirmCancel };
        confirmCancel.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = confirmOk, selectOnRight = confirmOk };
        confirmRoot.SetActive(false);
    }

    // ↑↓（十字鍵或方向鍵）按住：視角拉近拉遠
    void ZoomView()
    {
        float dy = GameInput.ZoomHeld;
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (dy == 0f && kb != null) dy = (kb.upArrowKey.isPressed ? 1f : 0f) - (kb.downArrowKey.isPressed ? 1f : 0f);
        if (dy == 0f) return;
        if (orbitCam == null && Camera.main != null) orbitCam = Camera.main.GetComponent<OrbitCamera>();
        if (orbitCam == null) return;
        orbitCam.distance = Mathf.Clamp(orbitCam.distance - dy * orbitCam.padZoomSpeed * Time.unscaledDeltaTime, orbitCam.minDistance, orbitCam.maxDistance);
    }

    /// <summary>預設選第一個能按的：車體分頁是目前的小分類，其他分頁是第一格。</summary>
    int DefaultFocus()
    {
        if (padItems.Count == 0) return -1;
        // 零件：跳過最前面的「‹ 種類」
        return 0;
    }

    /// <summary>從 from 往 dir 方向（畫面上）最近的項目；沒有回傳 -1。</summary>
    int Spatial(int from, Vector2Int dir)
    {
        if (from < 0 || from >= padItems.Count) return padItems.Count > 0 ? 0 : -1;
        Vector2 a = GamepadNav.ScreenRect(padItems[from].rect).center;
        int best = -1; float bestScore = float.MaxValue;
        for (int i = 0; i < padItems.Count; i++)
        {
            if (i == from || padItems[i].rect == null || !padItems[i].rect.gameObject.activeInHierarchy) continue;
            Vector2 d = GamepadNav.ScreenRect(padItems[i].rect).center - a;
            float along = dir.x != 0 ? d.x * dir.x : d.y * dir.y;
            if (along <= 4f) continue;
            float perp = dir.x != 0 ? Mathf.Abs(d.y) : Mathf.Abs(d.x);
            float score = along + perp * 2.5f;
            if (score < bestScore) { bestScore = score; best = i; }
        }
        return best;
    }

    void OnPadFocus()
    {
        if (padFocus < 0 || padFocus >= padItems.Count) { hoverTip = null; return; }
        var it = padItems[padFocus];
        var tv = it.tv;
        // 零件：選到就換成這個（還沒解鎖的不換，免得一路按過去就花掉點數；按 A 才解鎖）
        if (tv.part >= 0 && PlayerProgress.IsUnlocked(PartCatalog.All[tv.part]) && builder.SelectedIndex != tv.part)
        {
            builder.SelectPart(tv.part);
            lastSelected = tv.part;   // 不要觸發「換零件就跳分頁」
            RefreshTiles();
        }
        hoverTip = TipOf(it.rect);
        EnsureVisible(it.rect);
        RefreshTiles();
    }

    /// <summary>手把選到的格子（沒有就 null；鍵鼠模式也是 null）。</summary>
    TileView PadFocusTile => GamepadNav.CursorMode && padFocus >= 0 && padFocus < padItems.Count ? padItems[padFocus].tv : null;

    static string TipOf(RectTransform r)
    {
        var h = r != null ? r.GetComponent<HoverTip>() : null;
        return h != null ? h.text : null;
    }

    /// <summary>A 按在「不是放零件」的項目上：解鎖、換底盤、換輪胎、塗裝、配備。</summary>
    void PadUse(TileView tv)
    {
        if (tv.part >= 0)
        {
            builder.SelectPart(tv.part);   // 還沒解鎖：用點數解鎖
            lastSelected = tv.part; RefreshTiles(); return;
        }
        if (tv.kind >= 0) { OpenKind((Kind)tv.kind); return; }
        if (tv.btn != null) tv.btn.onClick.Invoke();
    }

    // 右下操作指南：文字固定（不跟著選到的東西變）。直排，第一項在最下面
    void UpdatePrompts(PadItem it, bool isPart, bool unlocked)
    {
        if (prompts == null) return;
        prompts.Set(new List<PadPrompts.Item>
        {
            new PadPrompts.Item("確定", PadBtn.A),
            new PadPrompts.Item("返回", PadBtn.B),
            new PadPrompts.Item("拆除（長按全拆）", PadBtn.X),
            new PadPrompts.Item("轉向", PadBtn.Y),
            new PadPrompts.Item("選擇", PadBtn.DpadH),
            new PadPrompts.Item("視角遠近", PadBtn.DpadV),
            new PadPrompts.Item("上下層", PadBtn.LT, PadBtn.RT),
        });
    }

    // 黃色十字鍵已經移到右邊的操作指南裡，格子旁邊不再顯示
    // 十字鍵圖示跟著黃框走（黃框右上角）；沒有黃框就回到格子面板右上角
    void LateUpdate()
    {
        if (dpadGlyph == null) return;
        bool showDpad = false;
        if (dpadGlyph.gameObject.activeSelf != showDpad) dpadGlyph.gameObject.SetActive(showDpad);
        if (!showDpad) return;
        var f = GamepadNav.BuildFocus;
        if (GamepadNav.PadMode && GamepadNav.BuildMode && f != null && f.gameObject.activeInHierarchy && root.activeSelf)
        {
            var r = GamepadNav.ScreenRect(f);
            float sf = canvas != null ? canvas.scaleFactor : 1f;
            dpadGlyph.position = new Vector3(r.xMax + 6f * sf, r.yMax + 6f * sf, 0f);
            dpadGlyph.SetAsLastSibling();   // 蓋在所有東西上面
        }
        else dpadGlyph.anchoredPosition = dpadHome;
    }

    public void ToggleGuide()
    {
        return;   // 操作說明已經拿掉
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
        var focusTv = PadFocusTile;
        foreach (var tv in tiles)
        {
            if (tv.btn == null) continue;
            bool sel;
            bool foc = tv == focusTv;
            if (tv.part >= 0)
            {
                var d = PartCatalog.All[tv.part];
                bool unlocked = PlayerProgress.IsUnlocked(d);
                if (tv.lockObj.activeSelf == unlocked) tv.lockObj.SetActive(!unlocked);
                sel = builder.SelectedIndex == tv.part;
                UiKit.SetButtonColor(tv.btn, foc ? FocusCol : sel ? TileSel : TileCol);
            }
            else if (tv.tire != null)
            {
                var cur = builder.ShownTire;
                sel = cur != null && cur.id == tv.tire;
                UiKit.SetButtonColor(tv.btn, foc ? FocusCol : sel ? TileSel : TileCol);
            }
            else if (tv.chassis != null)
            {
                var cur = builder.CurrentChassis;
                sel = cur != null && cur.id == tv.chassis;
                UiKit.SetButtonColor(tv.btn, foc ? FocusCol : sel ? TileSel : TileCol);
            }
            else if (tv.eqBig >= 0)
            {
                sel = EquipmentCatalog.GetBig(builder.equip, tv.eqBig) == tv.perfLevel;
                UiKit.SetButtonColor(tv.btn, foc ? FocusCol : sel ? TileSel : TileCol);
            }
            else if (tv.choice >= 0)
            {
                builder.equip.Upgrade();
                sel = tv.choiceGet(builder.equip) == tv.choice;
                UiKit.SetButtonColor(tv.btn, foc ? FocusCol : sel ? TileSel : TileCol);
            }
            else if (tv.eqSmall >= 0)
            {
                sel = EquipmentCatalog.GetSmall(builder.equip, tv.eqSmall);
                UiKit.SetButtonColor(tv.btn, foc ? FocusCol : sel ? TileSel : TileCol);
            }
            else if (tv.kind >= 0)
            {
                sel = false;
                UiKit.SetButtonColor(tv.btn, foc ? FocusCol : TileCol);
            }
            else
            {
                sel = tv.paint >= 0 ? !lookSticker && paintPick == tv.paint : lookSticker && stickerPick == tv.sticker;
            }
            // 選中的格子加綠框；外觀（底色是車漆顏色）用粗綠邊表示手把選到
            if (tv.sel != null && tv.sel.activeSelf != sel) tv.sel.SetActive(sel);
            if (tv.paint >= 0 || tv.sticker >= 0)
            {
                if (foc && tv.focusEdge == null) tv.focusEdge = EdgeFrame((RectTransform)tv.btn.transform, PadGlyph.Yellow, 8f);
                if (tv.focusEdge != null && tv.focusEdge.activeSelf != foc) tv.focusEdge.SetActive(foc);
            }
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

        var art = UiPics.Portrait(c.client);
        if (art == null) art = Resources.Load<Sprite>("Portraits/c" + c.id);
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
            var hp = UiPics.Hazard(k);
            if (hp != null) UiPics.Add(weatherRow, hp, Color.Lerp(IconKit.HazardColor(k), Color.black, 0.35f), new Vector2(0f, 1f), new Vector2(cx, -26f), 64f);
            else IconKit.Add(weatherRow, IconKit.ForHazard(k), IconKit.HazardColor(k), new Vector2(0f, 1f), new Vector2(cx, -26f), 50f);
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
            parts.AddRange(EquipmentCatalog.MatDefs(builder.Blocks));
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
public class HoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
{
    public Action onEnter, onExit;
    public string text;   // 說明文字（手把選到格子時拿來顯示）
    public void OnPointerEnter(PointerEventData e) { onEnter?.Invoke(); }
    public void OnPointerExit(PointerEventData e) { onExit?.Invoke(); }
    // 手把選到這顆按鈕時也顯示說明
    public void OnSelect(BaseEventData e) { onEnter?.Invoke(); }
    public void OnDeselect(BaseEventData e) { onExit?.Invoke(); }
}
