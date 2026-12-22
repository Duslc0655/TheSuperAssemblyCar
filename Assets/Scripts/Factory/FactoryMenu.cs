using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;

// 車廠內部右側選單（暫定）：顧客訂單、駕駛模式、出發實測。（「組裝」鍵先隱藏）
// 顧客訂單：一格一格的 NPC，點開看訂單詳情（圖示卡：怪天氣預報、要載什麼、規格），按「開始組裝」接單並打開隊友的 GridBuilder。
// 組裝時依目前訂單的車型顯示尺寸紅框（SizeLimitFrame）；紅框外不能放零件，超出也不能出發實測。
// 組裝時右側選單下方顯示訂單檢查表（主體上限、必須條件、性能目標、需求符合度）；主體到上限就不能再放。
// 負荷：零件「用掉」負荷、主體「提供」負荷上限（每格 +1），所以訂單的主體上限 = 這台車最多能撐的負荷；
// 放零件時如果會超過這個數字就直接擋下來，避免卡在「主體不能再放、又超載不能出發」。
// 操作說明預設只有一行按鍵提示，F1 展開完整說明。
// 組裝時的畫面改由 AssemblyHud 負責（上方負荷條、右上委託卡、下方零件分頁、右下 GO），右側選單收起來。
public class FactoryMenu : MonoBehaviour
{
    public float cameraMaxDistance = 14f;   // 讓攝影機不要拉出廠房外
    [Tooltip("左邊組車零件面板的右緣（螢幕像素），操作指南不會超過這裡")]
    public float leftPanelRightPx = 250f;
    public float guideMaxWidth = 900f;      // 操作指南最寬（畫布單位）
    [Tooltip("右側選單要不要顯示「組裝」鍵（目前從訂單的「開始組裝」進入）")]
    public bool showAssemblyButton = false;

    enum Mode { None, Orders, Assembly }

    readonly Color itemColor = new Color(0.16f, 0.17f, 0.19f, 0.95f);
    readonly Color activeColor = new Color(0.80f, 0.20f, 0.18f, 1f);

    const string Key = "<color=#ffd27a>";
    const string GuideShort =
        Key + "左鍵</color> 放　" + Key + "右鍵</color> 刪　" + Key + "1–0</color> 換零件　" + Key + "T</color> 試駕　" + Key + "F1</color> 說明";
    const string AssemblyGuide =
        "組裝｜左鍵放零件（紅框外不能放）　右鍵刪除　1–0 換零件　中鍵拖曳旋轉視角\n" +
        "試駕｜T 開始／結束　WASD 駕駛　Shift 煞車　Space 手煞車\n" +
        "手把｜LB/RB 換分頁　十字選　A 打開／放　B 返回　X 刪　Y 轉向　View 試駕　Start 出發\n" +
        "實測｜右邊選駕駛模式，按「出發實測」開到城市　（F1 收起）";

    GridBuilder builder;
    SizeLimitFrame sizeFrame;
    Button ordersBtn, assemblyBtn, driveBtn, departBtn;
    Button[] tileBtns;
    Image[] tilePortraits, tileLocks;
    GameObject gridView, detailView;
    Text detailTitle, detailBody;
    RectTransform summary;
    Text moreLabel;
    GameObject reqBox;
    Text reqText;
    Commission viewing;
    Text gridInfo;
    Button startBtn;
    float flashUntil;
    bool guideOpen;
    GameObject ordersPanel;
    Text hint;
    Image hintBg;
    Canvas canvas;
    RectTransform menuRect;
    Vector2 lastScreen;
    string lastText;
    Mode mode = Mode.None;
    AssemblyHud hud;

    // ───── 給 AssemblyHud 用 ─────
    public bool InAssembly => mode == Mode.Assembly;
    public void OpenOrders() { SetMode(Mode.Orders); }

    // ───── 給新手教學（TutorialGuide）用：現在在哪個畫面、箭頭要指哪裡 ─────
    public bool OrdersOpen => mode == Mode.Orders;
    public Commission Viewing => viewing;
    public Button OrdersButton => ordersBtn;
    public Button StartButton => startBtn;
    public RectTransform SummaryRect => summary;
    public Button TileOf(Commission c)
    {
        int i = CommissionBook.All.IndexOf(c);
        return tileBtns != null && i >= 0 && i < tileBtns.Length ? tileBtns[i] : null;
    }

    /// <summary>離開組裝：從哪裡進來就回到哪裡（自由組裝 → 「自由組裝」鍵；委託 → 訂單列表上那位顧客）。</summary>
    public void BackFromAssembly()
    {
        var cm = TestDriveSession.CurrentCommission;
        if (OrderBook.Free || cm == null)
        {
            SetMode(Mode.None);
            GamepadNav.Focus(assemblyBtn.gameObject);
            return;
        }
        SetMode(Mode.Orders);
        var all = CommissionBook.All;
        for (int i = 0; i < all.Count && i < tileBtns.Length; i++)
            if (all[i] == cm) { GamepadNav.Focus(tileBtns[i].gameObject); break; }
    }
    public void DepartFromUI() { Depart(); }
    public void ToggleDriveFromUI() { ToggleDrive(); }
    public static string DriveLabel => TestDriveSession.NpcDrive ? "駕駛：NPC 自動" : "駕駛：玩家親駕";

    void Awake()
    {
        builder = FindFirstObjectByType<GridBuilder>();
        if (builder != null)
        {
            builder.enabled = false;
            builder.bodyLimit = () => OrderBook.Current != null ? OrderBook.Current.maxBody : 0;
            // 紅框外不能放零件；主體到訂單上限就不能再放；零件負荷超過訂單能撐的上限也不能放
            builder.placeCheck = (cell, def) =>
            {
                var o = OrderBook.Current;   // 自由組裝 = null：沒有紅框、主體上限
                if (o != null && !SizeLimitFrame.InBounds(cell, VehicleClasses.Limit(o.vehicleClass))) return "紅框外不能放零件";
                var ch = builder.CurrentChassis;
                if (def != null && def.type != PartType.Chassis && !def.IsWheel && ch != null && !ch.InCargoZone(cell))
                    return ch.name + "只能把東西放在綠框的載貨區（後貨架、前籃、兩側）";
                if (o == null) return null;
                if (def != null && def.type == PartType.Body && o.maxBody > 0 && CountBodies() >= o.maxBody)
                    return "主體已達訂單上限（" + o.maxBody + " 格）";
                if (def != null && def.load > 0f && o.maxBody > 0)
                {
                    float cap = o.maxBody * BodyCapacity();
                    float used = CurrentLoad();
                    if (used + def.load > cap + 0.001f)
                        return def.displayName + " 要用 " + def.load.ToString("0.#") + " 負荷，已用 " + used.ToString("0.#")
                             + "，這張訂單最多只撐得住 " + cap.ToString("0.#") + "（主體上限 " + o.maxBody + " 格）；先拿掉別的零件";
                }
                return null;
            };
        }
        sizeFrame = gameObject.AddComponent<SizeLimitFrame>();
        sizeFrame.builder = builder;

        var cam = Camera.main;
        var orbit = cam != null ? cam.GetComponent<OrbitCamera>() : null;
        if (orbit != null) orbit.maxDistance = Mathf.Min(orbit.maxDistance, cameraMaxDistance);

        UiKit.EnsureEventSystem();
        Build();
        if (builder != null) builder.drawPanel = false;   // 不畫舊的左邊面板
        hud = gameObject.AddComponent<AssemblyHud>();
        hud.Init(this, builder);
        // 從城市實測回來就直接回到組裝
        // 接著上次的委託（尺寸紅框、檢查表跟著它）
        var cm = TestDriveSession.CurrentCommission;
        if (cm != null) { OrderBook.Free = false; OrderBook.Current = cm.Order; }
        else if (!OrderBook.Free && CommissionBook.All.Count > 0) OrderBook.Current = CommissionBook.All[0].Order;
        SetMode(TestDriveSession.OpenOrders ? Mode.Orders : TestDriveSession.ReturningToFactory ? Mode.Assembly : Mode.None);
        TestDriveSession.OpenOrders = false;
        RefreshDrive();
        if (!TutorialGuide.Done) gameObject.AddComponent<TutorialGuide>().Init(this, hud, builder);   // 第一次玩（或重置進度後）：新手教學
    }

    void Build()
    {
        canvas = UiKit.NewCanvas("FactoryMenuCanvas", 50);
        canvas.transform.SetParent(transform, false);

        // 右側選單
        var panel = UiKit.Panel(canvas.transform, "Menu", new Color(0.07f, 0.07f, 0.08f, 0.82f));
        var pr = panel.rectTransform;
        pr.anchorMin = new Vector2(1f, 0f);
        pr.anchorMax = new Vector2(1f, 1f);
        pr.pivot = new Vector2(1f, 0.5f);
        pr.sizeDelta = new Vector2(340f, -60f);
        pr.anchoredPosition = new Vector2(-30f, 0f);
        menuRect = pr;

        var title = UiKit.Label(pr, "Title", "車廠", 56, FontStyle.Bold, Color.white);
        UiKit.Anchor(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(38, -30), new Vector2(300, 80));
        // 標題左邊的車子圖示（跟標題一樣加深色描邊）
        var carIc = UiPics.Add(pr, UiPics.CarOutline, Color.white, new Vector2(0.5f, 1f), new Vector2(-72f, -70f), 76f);
        var carOl = carIc.gameObject.AddComponent<Outline>();
        carOl.effectColor = new Color(UiKit.Ink.r, UiKit.Ink.g, UiKit.Ink.b, 0.9f);
        carOl.effectDistance = new Vector2(2.5f, -2.5f);
        var sub = UiKit.Label(pr, "Subtitle", "Super Assembly Car", 24, FontStyle.Normal, new Color(1f, 1f, 1f, 0.6f));
        UiKit.Anchor(sub.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -105), new Vector2(300, 36));

        ordersBtn = MenuButton(pr, "顧客訂單", -180f);
        ordersBtn.onClick.AddListener(() => SetMode(mode == Mode.Orders ? Mode.None : Mode.Orders));
        // 自由組裝：不接委託，沒有尺寸紅框、主體上限（沒有關卡限制）
        assemblyBtn = MenuButton(pr, "自由組裝", -290f);
        assemblyBtn.onClick.AddListener(FreeAssembly);
        UiPics.AddToButton(ordersBtn, UiPics.Clipboard, 46f);
        UiPics.AddToButton(assemblyBtn, UiPics.Wrench, 44f);
        float y0 = showAssemblyButton ? -420f : -310f;   // 組裝鍵隱藏時，下面的按鈕往上補

        // 出發實測：選好駕駛模式，把組好的車開到城市
        driveBtn = MenuButton(pr, "駕駛：玩家親駕", y0);
        driveBtn.onClick.AddListener(ToggleDrive);
        departBtn = MenuButton(pr, "出發實測", y0 - 110f);
        UiKit.SetButtonColor(departBtn, new Color(0.13f, 0.45f, 0.26f, 1f));
        departBtn.onClick.AddListener(Depart);
        // 右邊只留「顧客訂單」「自由組裝」：駕駛模式、出發實測在組裝畫面裡（AssemblyHud）
        driveBtn.gameObject.SetActive(false);
        departBtn.gameObject.SetActive(false);

        // 組裝時的訂單檢查表
        var rb = UiKit.Panel(pr, "OrderCheck", new Color(1f, 1f, 1f, 0.06f));
        UiKit.Anchor(rb.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, y0 - 255f), new Vector2(300f, 400f));
        reqText = UiKit.Label(rb.rectTransform, "Text", "", 20, FontStyle.Normal, Color.white, TextAnchor.UpperLeft);
        reqText.rectTransform.anchorMin = Vector2.zero;
        reqText.rectTransform.anchorMax = Vector2.one;
        reqText.rectTransform.offsetMin = new Vector2(14f, 10f);
        reqText.rectTransform.offsetMax = new Vector2(-14f, -10f);
        reqBox = rb.gameObject;
        reqBox.SetActive(false);

        // 顧客訂單面板：格子（NPC 名字）→ 點開是訂單詳情
        var op = UiKit.Panel(canvas.transform, "OrdersPanel", new Color(0.95f, 0.94f, 0.90f, 0.97f));
        UiKit.Anchor(op.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-400f, 0f), new Vector2(880f, 720f));
        ordersPanel = op.gameObject;
        BuildOrderGrid(op.rectTransform);
        BuildOrderDetail(op.rectTransform);
        ShowGrid();
        SetupOrderNav();

        // 操作指南：放在畫面上方（下方留給試駕的時速）
        hintBg = UiKit.Panel(canvas.transform, "HintBg", new Color(0f, 0f, 0f, 0.55f));
        UiKit.Anchor(hintBg.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(guideMaxWidth, 90f));
        hint = UiKit.Label(hintBg.rectTransform, "Hint", "", 24, FontStyle.Normal, Color.white);
        hint.supportRichText = true;
        hint.rectTransform.anchorMin = Vector2.zero;
        hint.rectTransform.anchorMax = Vector2.one;
        hint.rectTransform.offsetMin = new Vector2(18f, 10f);
        hint.rectTransform.offsetMax = new Vector2(-18f, -10f);
    }

    Button MenuButton(RectTransform parent, string label, float y)
    {
        var b = UiKit.Button(parent, "Btn_" + label, label, 36, itemColor);
        UiKit.Anchor((RectTransform)b.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, y), new Vector2(290f, 90f));
        return b;
    }

    void RefreshDrive()
    {
        var t = driveBtn.GetComponentInChildren<Text>();
        if (t != null) t.text = DriveLabel;
    }

    void ToggleDrive()
    {
        TestDriveSession.NpcDrive = false;   // 拿掉 NPC 自動駕駛
        RefreshDrive();
    }

    void Depart()
    {
        if (builder == null) { Flash("找不到組車系統（GridBuilder）"); return; }
        CarBlueprint bp;
        string err;
        if (!builder.TryMakeBlueprint(out bp, out err) || !SizeLimitFrame.Check(bp, OrderBook.Current, out err)
            || !CheckBody(bp, out err))
        {
            if (mode != Mode.Assembly) SetMode(Mode.Assembly);
            Flash("還不能出發：" + err);
            return;
        }
        TutorialGuide.Complete();   // 成功出發＝教學結束
        TestDriveSession.GoToCity(bp, false);
    }

    void Flash(string msg)
    {
        if (mode == Mode.Assembly && hud != null) { hud.Flash(msg); return; }
        hint.text = msg;
        hintBg.gameObject.SetActive(true);
        lastText = null;
        flashUntil = Time.unscaledTime + 3f;
    }

    // ───────── 顧客訂單（委託） ─────────
    // 格子 = 委託人（口碑不夠的還接不到）→ 點開看詳情卡：怪天氣預報、要載什麼、規格（完整文字收在「詳細」裡）
    // →「開始組裝」接下委託。

    void BuildOrderGrid(RectTransform parent)
    {
        var dark = new Color(0.15f, 0.15f, 0.15f);
        gridView = UiKit.NewUI("Grid", parent).gameObject;
        UiKit.Stretch((RectTransform)gridView.transform);

        var header = UiKit.Label(gridView.transform, "Header", "顧客訂單", 44, FontStyle.Bold, dark);
        UiKit.Anchor(header.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(800f, 60f));
        gridInfo = UiKit.Label(gridView.transform, "Info", "", 22, FontStyle.Normal, new Color(0.35f, 0.35f, 0.35f));
        UiKit.Anchor(gridInfo.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -84f), new Vector2(800f, 30f));

        // 一位委託人一張卡：上面證件照、下面名字＋星數（或車型）；還沒開放的照片變灰、蓋一個鎖頭
        // 一排 3 張，最後一排不滿就置中
        const int cols = 3;
        const float w = 230f, h = 248f, gap = 16f;
        var list = CommissionBook.All;
        tileBtns = new Button[list.Count];
        tilePortraits = new Image[list.Count];
        tileLocks = new Image[list.Count];
        for (int i = 0; i < list.Count; i++)
        {
            int r = i / cols, c = i % cols;
            int inRow = Mathf.Min(cols, list.Count - r * cols);
            float left = -(inRow * w + (inRow - 1) * gap) * 0.5f;
            var b = UiKit.Button(gridView.transform, "Npc" + i, "", 26, itemColor);
            var br = (RectTransform)b.transform;
            UiKit.Anchor(br, new Vector2(0.5f, 1f), new Vector2(0f, 1f),
                new Vector2(left + c * (w + gap), -120f - r * (h + gap)), new Vector2(w, h));
            var lb = b.GetComponentInChildren<Text>();
            lb.supportRichText = true;
            lb.rectTransform.anchorMin = Vector2.zero;
            lb.rectTransform.anchorMax = new Vector2(1f, 0f);
            lb.rectTransform.offsetMin = new Vector2(4f, 8f);
            lb.rectTransform.offsetMax = new Vector2(-4f, 70f);
            var cm = list[i];
            var frame = UiKit.Panel(br, "PortraitFrame", Color.white);
            UiKit.Anchor(frame.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(126f, 162f));
            frame.raycastTarget = false;
            var pic = UiKit.Panel(frame.rectTransform, "Portrait", Color.white);
            pic.rectTransform.anchorMin = Vector2.zero; pic.rectTransform.anchorMax = Vector2.one;
            pic.rectTransform.offsetMin = new Vector2(4f, 4f); pic.rectTransform.offsetMax = new Vector2(-4f, -4f);
            pic.raycastTarget = false;
            pic.preserveAspect = true;
            pic.sprite = UiPics.Portrait(cm.client);
            if (pic.sprite == null) pic.sprite = IconKit.Get(UiIcon.FaceHappy);   // 還沒有證件照的委託人
            tilePortraits[i] = pic;
            var lk = UiPics.Add(frame.rectTransform, UiPics.Lock, Color.white, new Vector2(0.5f, 0.5f), Vector2.zero, 70f);
            var lks = lk.gameObject.AddComponent<Shadow>(); lks.effectColor = new Color(0f, 0f, 0f, 0.7f); lks.effectDistance = new Vector2(3f, -3f);
            tileLocks[i] = lk;
            b.onClick.AddListener(() => ShowDetail(cm));
            tileBtns[i] = b;
        }

        // 「測試：開放全部委託」按鈕拿掉了（12-20）；之前按過的也一起關掉
        PlayerProgress.UnlockAllCommissions = false;
        var reset = UiKit.Button(gridView.transform, "Reset", "重置進度", 18, new Color(0.55f, 0.3f, 0.3f, 1f));
        UiKit.Anchor((RectTransform)reset.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(30f, 26f), new Vector2(150f, 46f));
        reset.onClick.AddListener(OpenReset);

        var note = UiKit.Label(gridView.transform, "Note", "點顧客看訂單詳情", 22, FontStyle.Normal, new Color(0.4f, 0.4f, 0.4f));
        UiKit.Anchor(note.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-30f, 30f), new Vector2(300f, 40f));
    }

    // ───── 重置進度：先跳確認框，按確定才清掉，然後淡出回到封面標題 ─────
    GameObject resetRoot;
    Button resetCancel;
    bool resetting;
    public bool ResetOpen => resetting || (resetRoot != null && resetRoot.activeSelf);

    void OpenReset()
    {
        if (resetting) return;
        if (resetRoot == null) BuildReset();
        resetRoot.SetActive(true);
        GamepadNav.Focus(resetCancel.gameObject);   // 預設選「取消」
    }

    void CloseReset()
    {
        if (resetting) return;
        resetRoot.SetActive(false);
        if (tileBtns != null && tileBtns.Length > 0) GamepadNav.Focus(tileBtns[0].gameObject);
    }

    void BuildReset()
    {
        var cv = UiKit.NewCanvas("ResetCanvas", 70);   // 蓋在新手教學（60）上面
        cv.transform.SetParent(transform, false);
        resetRoot = cv.gameObject;
        var dim = UiKit.Panel(cv.transform, "Dim", new Color(0f, 0f, 0f, 0.6f));   // 也擋住後面的按鈕
        UiKit.Stretch(dim.rectTransform);
        var box = UiKit.Panel(cv.transform, "ResetBox", new Color(0.97f, 0.95f, 0.90f, 1f));
        UiKit.Anchor(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640f, 300f));
        var t = UiKit.Label(box.rectTransform, "Title", "確定要重置進度嗎？", 40, FontStyle.Bold, new Color(0.15f, 0.15f, 0.15f));
        UiKit.Anchor(t.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -34f), new Vector2(600f, 56f));
        var s = UiKit.Label(box.rectTransform, "Sub", "點數、口碑、星數、解鎖的零件都會清掉，\n並回到主標題。", 24, FontStyle.Normal, new Color(0.38f, 0.38f, 0.38f));
        UiKit.Anchor(s.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -100f), new Vector2(600f, 76f));
        var ok = UiKit.Button(box.rectTransform, "Ok", "確定重置", 28, new Color(0.62f, 0.20f, 0.18f, 1f));
        UiKit.Anchor((RectTransform)ok.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-135f, 28f), new Vector2(240f, 70f));
        resetCancel = UiKit.Button(box.rectTransform, "Cancel", "取消", 28, new Color(0.35f, 0.36f, 0.40f, 1f));
        UiKit.Anchor((RectTransform)resetCancel.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(135f, 28f), new Vector2(240f, 70f));
        ok.onClick.AddListener(() => { if (!resetting) StartCoroutine(ResetAndGoTitle(cv.transform)); });
        resetCancel.onClick.AddListener(CloseReset);
        ok.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = resetCancel, selectOnLeft = resetCancel };
        resetCancel.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = ok, selectOnRight = ok };
    }

    System.Collections.IEnumerator ResetAndGoTitle(Transform cv)
    {
        resetting = true;
        PlayerProgress.ResetAll();   // 新手教學的紀錄也會一起清掉
        var fade = UiKit.Panel(cv, "Fade", new Color(0f, 0f, 0f, 0f));
        UiKit.Stretch(fade.rectTransform);
        for (float t = 0f; t < 0.5f; t += Time.unscaledDeltaTime)
        {
            fade.color = new Color(0f, 0f, 0f, Mathf.Clamp01(t / 0.5f));
            yield return null;
        }
        fade.color = Color.black;
        TestDriveSession.BackToTitle();
    }

    void RefreshTiles()
    {
        if (tileBtns == null) return;
        gridInfo.text = "點數 " + PlayerProgress.Points + "　口碑 " + PlayerProgress.Reputation + "（好評越多，客源越多）";
        var list = CommissionBook.All;
        for (int i = 0; i < tileBtns.Length; i++)
        {
            var c = list[i];
            bool ok = PlayerProgress.IsAvailable(c);
            int stars = PlayerProgress.BestStars(c.id);
            string sub = !ok ? "口碑 " + c.requiredReputation + " 解鎖"
                       : stars > 0 ? new string('★', stars) + new string('☆', 3 - stars)
                       : VehicleClasses.Name(c.vehicleClass);
            tileBtns[i].GetComponentInChildren<Text>().text = "<size=28>" + c.client + "</size>\n<size=20>" + sub + "</size>";
            if (tilePortraits != null)
            {
                bool hasArt = UiPics.Portrait(c.client) != null;
                tilePortraits[i].color = ok ? (hasArt ? Color.white : new Color(0.8f, 0.8f, 0.82f)) : new Color(0.45f, 0.45f, 0.48f, 1f);
                tileLocks[i].gameObject.SetActive(!ok);
            }
            bool current = TestDriveSession.CommissionId == c.id;
            UiKit.SetButtonColor(tileBtns[i], current ? activeColor : ok ? itemColor : new Color(0.5f, 0.5f, 0.52f, 1f));
        }
    }

    void BuildOrderDetail(RectTransform parent)
    {
        var dark = new Color(0.15f, 0.15f, 0.15f);
        detailView = UiKit.NewUI("Detail", parent).gameObject;
        UiKit.Stretch((RectTransform)detailView.transform);

        detailTitle = UiKit.Label(detailView.transform, "Title", "", 40, FontStyle.Bold, dark);
        UiKit.Anchor(detailTitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -22f), new Vector2(800f, 56f));

        var card = UiKit.Panel(detailView.transform, "Card", new Color(1f, 1f, 1f, 0.9f));
        UiKit.Anchor(card.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -86f), new Vector2(820f, 540f));

        // 圖示卡（預設）
        summary = UiKit.NewUI("Summary", card.rectTransform);
        UiKit.Stretch(summary);

        // 完整文字（按「詳細」才看）
        detailBody = UiKit.Label(card.rectTransform, "Body", "", 19, FontStyle.Normal, new Color(0.2f, 0.2f, 0.2f), TextAnchor.UpperLeft);
        detailBody.supportRichText = true;
        detailBody.rectTransform.anchorMin = Vector2.zero;
        detailBody.rectTransform.anchorMax = Vector2.one;
        detailBody.rectTransform.offsetMin = new Vector2(22f, 14f);
        detailBody.rectTransform.offsetMax = new Vector2(-22f, -14f);
        detailBody.gameObject.SetActive(false);

        var back = UiKit.Button(detailView.transform, "Back", "返回", 30, new Color(0.45f, 0.45f, 0.47f, 1f));
        UiKit.Anchor((RectTransform)back.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(30f, 26f), new Vector2(200f, 76f));
        back.onClick.AddListener(ShowGrid);
        UiPics.AddToButton(back, UiPics.Back, 40f);

        var more = UiKit.Button(detailView.transform, "More", "詳細", 26, new Color(0.55f, 0.55f, 0.58f, 1f));
        UiKit.Anchor((RectTransform)more.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(250f, 26f), new Vector2(160f, 76f));
        moreLabel = more.GetComponentInChildren<Text>();
        more.onClick.AddListener(() =>
        {
            bool raw = !detailBody.gameObject.activeSelf;
            detailBody.gameObject.SetActive(raw);
            summary.gameObject.SetActive(!raw);
            moreLabel.text = raw ? "圖示" : "詳細";
        });

        startBtn = UiKit.Button(detailView.transform, "Start", "開始組裝", 32, new Color(0.13f, 0.45f, 0.26f, 1f));
        UiKit.Anchor((RectTransform)startBtn.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-30f, 26f), new Vector2(360f, 76f));
        startBtn.onClick.AddListener(StartAssembly);
        UiPics.AddToButton(startBtn, UiPics.Wrench, 40f);
    }

    void ShowGrid()
    {
        // 手把：從詳細回來選回剛剛那一位，第一次打開選第一位（林阿嬤）
        int back = 0;
        if (viewing != null) { var all = CommissionBook.All; for (int i = 0; i < all.Count; i++) if (all[i] == viewing) back = i; }
        viewing = null;
        gridView.SetActive(true);
        detailView.SetActive(false);
        RefreshTiles();
        if (tileBtns != null && tileBtns.Length > 0) GamepadNav.Focus(tileBtns[Mathf.Clamp(back, 0, tileBtns.Length - 1)].gameObject);
        if (ordersBtn != null) RefreshMenuNav();
    }

    void ShowDetail(Commission c)
    {
        viewing = c;
        gridView.SetActive(false);
        detailView.SetActive(true);
        detailTitle.text = c.client;
        detailBody.text = c.Briefing() +
            "\n<color=#888888>沒達到「必須」是差評；「希望」算需求符合度。星數＝抵達＋符合度 ≥ 70%＋舒適與貨物 ≥ 60%。</color>";
        detailBody.gameObject.SetActive(false);
        summary.gameObject.SetActive(true);
        moreLabel.text = "詳細";
        BuildSummary(c);
        bool ok = PlayerProgress.IsAvailable(c);
        startBtn.interactable = ok;
        GamepadNav.Focus(ok ? startBtn.gameObject : detailView.transform.Find("Back").gameObject);
        startBtn.GetComponentInChildren<Text>().text = !ok ? "口碑不夠（需要 " + c.requiredReputation + "）"
            : TestDriveSession.CommissionId == c.id ? "繼續組裝" : "開始組裝";
    }

    // 圖示卡：一句台詞 → 怪天氣預報（路上依序遇到的天氣）→ 這趟要載什麼 → 規格一行
    void BuildSummary(Commission c)
    {
        for (int i = summary.childCount - 1; i >= 0; i--) Destroy(summary.GetChild(i).gameObject);
        Color ink = new Color(0.15f, 0.15f, 0.15f), gray = new Color(0.45f, 0.45f, 0.45f), tag = new Color(0.85f, 0.45f, 0.10f);

        Txt(c.identity + "｜" + c.purpose, 20, FontStyle.Normal, gray, 22f, -14f, 776f, 28f, TextAnchor.MiddleLeft);
        Txt("「" + c.quote + "」", 24, FontStyle.Italic, ink, 22f, -46f, 776f, 70f, TextAnchor.UpperLeft);

        // 怪天氣預報
        Txt("怪天氣預報", 20, FontStyle.Bold, gray, 22f, -128f, 300f, 26f, TextAnchor.MiddleLeft);
        const float hw = 150f;
        for (int i = 0; i < c.hazards.Count; i++)
        {
            var k = c.hazards[i].kind;
            float cx = 22f + i * hw + hw * 0.5f;
            var hp = UiPics.Hazard(k);
            if (hp != null) UiPics.Add(summary, hp, Color.Lerp(IconKit.HazardColor(k), Color.black, 0.35f), new Vector2(0f, 1f), new Vector2(cx, -196f), 92f);   // 組員的圖線條比較細，顏色壓深一點
            else IconKit.Add(summary, IconKit.ForHazard(k), IconKit.HazardColor(k), new Vector2(0f, 1f), new Vector2(cx, -196f), 72f);
            Txt(ShortHazard(k), 20, FontStyle.Bold, ink, cx - hw * 0.5f, -238f, hw, 26f, TextAnchor.MiddleCenter);
            if (i < c.hazards.Count - 1)
                Txt("›", 40, FontStyle.Bold, gray, cx + hw * 0.5f - 14f, -172f, 28f, 48f, TextAnchor.MiddleCenter);
        }
        float destX = 22f + c.hazards.Count * hw + 10f;
        UiPics.Add(summary, UiPics.Pin, Color.white, new Vector2(0f, 1f), new Vector2(destX + 26f, -196f), 64f);
        Txt(c.destinationName, 20, FontStyle.Bold, new Color(0.15f, 0.5f, 0.3f), destX + 60f, -170f, 798f - destX - 60f, 60f, TextAnchor.MiddleLeft);

        // 這趟要載
        Txt("這趟要載", 20, FontStyle.Bold, gray, 22f, -284f, 300f, 26f, TextAnchor.MiddleLeft);
        int n = 0;
        foreach (var p in c.passengers)
        {
            float cx = 22f + (n++) * hw + hw * 0.5f;
            IconKit.Add(summary, UiIcon.FaceHappy, Darker(p.color), new Vector2(0f, 1f), new Vector2(cx, -346f), 64f);
            Txt(p.name, 20, FontStyle.Bold, ink, cx - hw * 0.5f, -384f, hw, 26f, TextAnchor.MiddleCenter);
            string t = p.comfortG < 0.8f ? "怕晃" : p.comfortG >= 1.3f ? "耐震" : "";
            if (t.Length > 0) WarnTag(t, tag, cx, hw);
        }
        foreach (var g in c.cargo)
        {
            float cx = 22f + (n++) * hw + hw * 0.5f;
            var cp = UiPics.Cargo(g.name);
            if (cp.Length == 0) IconKit.Add(summary, UiIcon.Cargo, Darker(g.color), new Vector2(0f, 1f), new Vector2(cx, -346f), 64f);
            else for (int j = 0; j < cp.Length; j++)
                UiPics.Add(summary, cp[j], Color.Lerp(g.color, Color.black, 0.6f), new Vector2(0f, 1f), new Vector2(cx + (j - (cp.Length - 1) * 0.5f) * 58f, -346f), cp.Length > 1 ? 56f : 64f);
            Txt(g.name, 20, FontStyle.Bold, ink, cx - hw * 0.5f, -384f, hw, 26f, TextAnchor.MiddleCenter);
            var tags = new List<string>();
            if (g.fragileG < 0.7f) tags.Add("易碎");
            if (g.fearsWater) tags.Add("怕水");
            if (g.size.y >= 1f) tags.Add("吃風");
            if (g.mass >= 1.5f) tags.Add("很重");
            if (tags.Count > 0) WarnTag(string.Join("·", tags), tag, cx, hw);
        }

        // 規格
        var musts = new List<string>();
        if (c.musts != null) foreach (var m in c.musts) musts.Add(OrderText.Name(m.stat) + " ≥ " + m.value.ToString("0.#"));
        var wants = new List<string>();
        if (c.targets != null) foreach (var t in c.targets) wants.Add(OrderText.Name(t.stat) + " " + t.value.ToString("0.#"));
        string vn = VehicleClasses.Name(c.vehicleClass);
        var vp = UiPics.Vehicle(vn);
        float sx = 22f;
        if (vp != null) { UiPics.Add(summary, vp, ink, new Vector2(0f, 1f), new Vector2(46f, -470f), 48f); sx = 80f; vn = ""; }
        Txt((vn.Length > 0 ? vn + "　" : "") + "主體 ≤ " + c.maxBody + " 格" + (musts.Count > 0 ? "　必須：" + string.Join("、", musts) : ""),
            20, FontStyle.Bold, ink, sx, -456f, 798f - sx, 28f, TextAnchor.MiddleLeft);
        if (wants.Count > 0)
            Txt("希望：" + string.Join("、", wants), 18, FontStyle.Normal, gray, 22f, -488f, 776f, 26f, TextAnchor.MiddleLeft);
    }

    Text Txt(string s, int size, FontStyle style, Color c, float x, float y, float w, float h, TextAnchor align)
    {
        var t = UiKit.Label(summary, "T", s, size, style, c, align);
        UiKit.Anchor(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(w, h));
        return t;
    }

    /// <summary>怕晃／易碎·怕水 這類提醒：文字置中，左邊加一個警告圖示。</summary>
    void WarnTag(string s, Color c, float cx, float hw)
    {
        var tt = Txt(s, 18, FontStyle.Bold, c, cx - hw * 0.5f, -410f, hw, 24f, TextAnchor.MiddleCenter);
        float tw = Mathf.Min(tt.preferredWidth, hw - 30f);
        UiPics.Add(summary, UiPics.Warning, c, new Vector2(0f, 1f), new Vector2(cx - tw * 0.5f - 14f, -422f), 22f);
    }

    static Color Darker(Color c) { return Color.Lerp(c, Color.black, 0.3f); }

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

    /// <summary>自由組裝：不接委託、沒有尺寸紅框和主體上限。從委託切過來時車子清空重蓋。</summary>
    void FreeAssembly()
    {
        if (!OrderBook.Free && builder != null) builder.ResetCar();
        TestDriveSession.CommissionId = 0;
        OrderBook.Free = true;
        SetMode(Mode.Assembly);
    }

    // ───────── 手把：訂單格子的方向鍵 ─────────
    // 格子之間照 3 欄跳；要按 A（確定）才進得去、按 B（返回）才出得來，方向鍵不會跑出格子

    void SetupOrderNav()
    {
        if (tileBtns == null) return;
        const int cols = 3;
        int n = tileBtns.Length;
        for (int i = 0; i < n; i++)
        {
            int c = i % cols;
            var nv = new Navigation { mode = Navigation.Mode.Explicit };
            nv.selectOnLeft = c > 0 ? tileBtns[i - 1] : null;
            nv.selectOnRight = c < cols - 1 && i + 1 < n ? tileBtns[i + 1] : null;   // 不會用方向鍵跑出去（B 才出去）
            nv.selectOnUp = i - cols >= 0 ? tileBtns[i - cols] : null;
            nv.selectOnDown = i + cols < n ? tileBtns[i + cols] : null;
            tileBtns[i].navigation = nv;
        }
        RefreshMenuNav();
    }

    /// <summary>右邊兩顆：只能上下互跳。</summary>
    void RefreshMenuNav()
    {
        ordersBtn.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnDown = assemblyBtn, selectOnUp = assemblyBtn };
        assemblyBtn.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = ordersBtn, selectOnDown = ordersBtn };
    }

    void StartAssembly()
    {
        if (viewing == null || !PlayerProgress.IsAvailable(viewing)) return;
        // 接新的委託：格子清空重蓋（「繼續組裝」同一張委託才保留原本的車）
        if (TestDriveSession.CommissionId != viewing.id && builder != null) builder.ResetCar();
        TestDriveSession.CommissionId = viewing.id;
        OrderBook.Free = false;
        OrderBook.Current = viewing.Order;
        SetMode(Mode.Assembly);
    }

    int CountBodies()
    {
        int n = 0;
        if (builder == null) return 0;
        foreach (var kv in builder.Blocks)
        {
            var info = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (info != null && info.def != null && info.def.type == PartType.Body) n++;
        }
        return n;
    }

    /// <summary>目前車上零件一共用掉多少負荷。</summary>
    float CurrentLoad()
    {
        float s = 0f;
        if (builder == null) return 0f;
        foreach (var kv in builder.Blocks)
        {
            var info = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (info != null && info.def != null) s += info.def.load;
        }
        return s + EquipmentCatalog.Load(builder.equip);   // 配備也佔負荷
    }

    /// <summary>每格主體提供多少負荷上限（照零件表，現在是 1）。</summary>
    static float BodyCapacity()
    {
        var b = PartCatalog.Find(PartType.Body);
        return b != null ? b.loadCapacity : 1f;
    }

    static bool CheckBody(CarBlueprint bp, out string err)
    {
        err = null;
        var o = OrderBook.Current;
        var c = OrderCheck.Evaluate(o, bp);
        if (c.bodyOk) return true;
        err = "主體 " + c.bodyCount + " 格，超過訂單上限 " + (o != null ? o.maxBody : 0) + " 格";
        return false;
    }

    void RefreshChecklist()
    {
        if (reqText == null || builder == null) return;
        var parts = new List<PartDef>();
        foreach (var kv in builder.Blocks)
        {
            var info = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (info != null) parts.Add(info.def);
        }
        parts.AddRange(EquipmentCatalog.Defs(builder.equip));
        parts.AddRange(EquipmentCatalog.MatDefs(builder.Blocks));
        var o = OrderBook.Current;
        string t = OrderText.Checklist(o, OrderCheck.Evaluate(o, parts));
        if (reqText.text != t) reqText.text = t;
    }

    // 組裝時，畫面上方：預設一行按鍵提示（F1 展開完整說明＋紅框狀態）；有方塊超出紅框時一定會提醒
    void Update()
    {
        if (resetRoot != null && resetRoot.activeSelf)   // 重置確認框開著：返回＝取消
        {
            if (GameInput.MenuBackPressed) CloseReset();
            return;
        }
        if (TutorialGuide.Modal) return;   // 正在看教學說明

        // 返回（手把 B／Esc）：訂單詳細 → 訂單列表 → 收起
        if (GamepadNav.MenuContext && GameInput.MenuBackPressed && mode == Mode.Orders)
        {
            if (detailView != null && detailView.activeSelf) ShowGrid();
            else { SetMode(Mode.None); GamepadNav.Focus(ordersBtn.gameObject); }
        }

        var kb = Keyboard.current;
        if (mode == Mode.Assembly)
        {
            // 組裝畫面交給 AssemblyHud（F1 開關說明）
            if (GameInput.GuidePressed && hud != null) hud.ToggleGuide();   // F1／手把 L3
            return;
        }

        if (mode != Mode.Assembly || Time.unscaledTime < flashUntil) return;
        string s;
        if (guideOpen)
        {
            s = AssemblyGuide;
            if (sizeFrame != null && sizeFrame.Status.Length > 0) s += "\n" + sizeFrame.Status;
        }
        else
        {
            s = GuideShort;
            if (sizeFrame != null && sizeFrame.OutsideCount > 0)
                s += "\n<color=#ff7a6e>有 " + sizeFrame.OutsideCount + " 個方塊超出紅框，不能出發</color>";
        }
        if (hint.text != s) hint.text = s;
    }

    void SetMode(Mode m)
    {
        mode = m;
        UiKit.SetButtonColor(ordersBtn, m == Mode.Orders ? activeColor : itemColor);
        UiKit.SetButtonColor(assemblyBtn, m == Mode.Assembly ? activeColor : itemColor);
        ordersPanel.SetActive(m == Mode.Orders);
        menuRect.gameObject.SetActive(m != Mode.Assembly);   // 組裝時右側選單收起來（AssemblyHud 有「訂單」和 GO）
        if (m == Mode.Orders) ShowGrid();
        RefreshMenuNav();
        if (builder != null) builder.enabled = m == Mode.Assembly;

        switch (m)
        {
            case Mode.Assembly:
                hint.text = guideOpen ? AssemblyGuide : GuideShort;
                flashUntil = 0f;
                break;
            case Mode.Orders:
                hint.text = "";
                break;
            default:
                hint.text = "從右邊選單選擇要做的事";
                break;
        }
        hintBg.gameObject.SetActive(m != Mode.Assembly && hint.text.Length > 0);
        lastText = null;   // 讓 LateUpdate 重新排版
    }

    // 把操作指南放在「左邊零件面板」和「右邊選單」中間的空隙，不蓋到兩邊
    void LateUpdate()
    {
        if (hintBg == null || !hintBg.gameObject.activeSelf) return;
        var screen = new Vector2(Screen.width, Screen.height);
        if (screen == lastScreen && hint.text == lastText) return;
        lastScreen = screen;
        lastText = hint.text;

        float s = canvas.scaleFactor;
        Vector3[] c = new Vector3[4];
        menuRect.GetWorldCorners(c);                 // 螢幕座標（Screen Space Overlay）
        float rightPx = c[0].x - 16f;                // 右邊選單左緣，留一點空隙
        float leftPx = leftPanelRightPx + 16f;       // 左邊零件面板右緣
        if (rightPx - leftPx < 200f) { leftPx = 16f; }   // 太窄就只避開右邊選單

        float widthUnits = Mathf.Min(guideMaxWidth, (rightPx - leftPx) / s);
        float centerPx = (leftPx + rightPx) * 0.5f;
        var r = hintBg.rectTransform;
        r.sizeDelta = new Vector2(widthUnits, r.sizeDelta.y);
        r.anchoredPosition = new Vector2((centerPx - Screen.width * 0.5f) / s, -20f);

        Canvas.ForceUpdateCanvases();
        float textH = LayoutUtility.GetPreferredHeight(hint.rectTransform);
        r.sizeDelta = new Vector2(widthUnits, textH + 20f);
    }
}
