using UnityEngine;
using UnityEngine.UI;

// 車廠內部右側選單（暫定）：顧客訂單、駕駛模式、出發實測。（「組裝」鍵先隱藏）
// 顧客訂單：一格一格的 NPC，點開看訂單詳情，按「開始組裝」接單並打開隊友的 GridBuilder。
// 組裝時依目前訂單的車型顯示尺寸紅框（SizeLimitFrame）；紅框外不能放零件，超出也不能出發實測。
// 組裝時右側選單下方顯示訂單檢查表（主體上限、必須條件、性能目標、需求符合度）；主體到上限就不能再放。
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

    const string AssemblyGuide =
        "組裝｜左鍵放零件（紅框外不能放）　右鍵刪除　1–7 換零件　中鍵拖曳旋轉視角\n" +
        "試駕｜T 開始／結束　WASD 駕駛　Shift 煞車　Space 手煞車\n" +
        "實測｜右邊選駕駛模式，按「出發實測」開到城市";

    GridBuilder builder;
    SizeLimitFrame sizeFrame;
    Button ordersBtn, assemblyBtn, driveBtn, departBtn;
    Button[] tileBtns;
    GameObject gridView, detailView;
    Text detailTitle, detailBody;
    GameObject reqBox;
    Text reqText;
    CustomerOrder viewing;
    float flashUntil;
    GameObject ordersPanel;
    Text hint;
    Image hintBg;
    Canvas canvas;
    RectTransform menuRect;
    Vector2 lastScreen;
    string lastText;
    Mode mode = Mode.None;

    void Awake()
    {
        builder = FindFirstObjectByType<GridBuilder>();
        if (builder != null)
        {
            builder.enabled = false;
            // 紅框外不能放零件；主體到訂單上限就不能再放
            builder.placeCheck = (cell, def) =>
            {
                var o = OrderBook.Current;
                if (!SizeLimitFrame.InBounds(cell, VehicleClasses.Limit(o.vehicleClass))) return "紅框外不能放零件";
                if (def != null && def.type == PartType.Body && o.maxBody > 0 && CountBodies() >= o.maxBody)
                    return "主體已達訂單上限（" + o.maxBody + " 格）";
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
        // 從城市實測回來就直接回到組裝
        SetMode(TestDriveSession.ReturningToFactory ? Mode.Assembly : Mode.None);
        RefreshDrive();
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
        UiKit.Anchor(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -30), new Vector2(300, 80));
        var sub = UiKit.Label(pr, "Subtitle", "Super Assembly Car", 24, FontStyle.Normal, new Color(1f, 1f, 1f, 0.6f));
        UiKit.Anchor(sub.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -105), new Vector2(300, 36));

        ordersBtn = MenuButton(pr, "顧客訂單", -180f);
        ordersBtn.onClick.AddListener(() => SetMode(mode == Mode.Orders ? Mode.None : Mode.Orders));
        assemblyBtn = MenuButton(pr, "組裝", -290f);
        assemblyBtn.onClick.AddListener(() => SetMode(mode == Mode.Assembly ? Mode.None : Mode.Assembly));
        assemblyBtn.gameObject.SetActive(showAssemblyButton);
        float y0 = showAssemblyButton ? -420f : -310f;   // 組裝鍵隱藏時，下面的按鈕往上補

        // 出發實測：選好駕駛模式，把組好的車開到城市
        driveBtn = MenuButton(pr, "駕駛：玩家親駕", y0);
        driveBtn.onClick.AddListener(ToggleDrive);
        departBtn = MenuButton(pr, "出發實測", y0 - 110f);
        UiKit.SetButtonColor(departBtn, new Color(0.13f, 0.45f, 0.26f, 1f));
        departBtn.onClick.AddListener(Depart);
        var dnote = UiKit.Label(pr, "DriveNote", "出發前選駕駛模式\n到城市後按 N 也能切換", 20, FontStyle.Normal, new Color(1f, 1f, 1f, 0.5f));
        UiKit.Anchor(dnote.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, y0 - 205f), new Vector2(300, 60));

        // 組裝時的訂單檢查表
        var rb = UiKit.Panel(pr, "OrderCheck", new Color(1f, 1f, 1f, 0.06f));
        UiKit.Anchor(rb.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, y0 - 275f), new Vector2(300f, 400f));
        reqText = UiKit.Label(rb.rectTransform, "Text", "", 20, FontStyle.Normal, Color.white, TextAnchor.UpperLeft);
        reqText.rectTransform.anchorMin = Vector2.zero;
        reqText.rectTransform.anchorMax = Vector2.one;
        reqText.rectTransform.offsetMin = new Vector2(14f, 10f);
        reqText.rectTransform.offsetMax = new Vector2(-14f, -10f);
        reqBox = rb.gameObject;
        reqBox.SetActive(false);

        // 顧客訂單面板：格子（NPC 名字）→ 點開是訂單詳情
        var op = UiKit.Panel(canvas.transform, "OrdersPanel", new Color(0.95f, 0.94f, 0.90f, 0.97f));
        UiKit.Anchor(op.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-400f, 0f), new Vector2(620f, 640f));
        ordersPanel = op.gameObject;
        BuildOrderGrid(op.rectTransform);
        BuildOrderDetail(op.rectTransform);
        ShowGrid();

        // 操作指南：放在畫面上方（下方留給試駕的時速）
        hintBg = UiKit.Panel(canvas.transform, "HintBg", new Color(0f, 0f, 0f, 0.55f));
        UiKit.Anchor(hintBg.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(guideMaxWidth, 90f));
        hint = UiKit.Label(hintBg.rectTransform, "Hint", "", 24, FontStyle.Normal, Color.white);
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
        if (t != null) t.text = TestDriveSession.NpcDrive ? "駕駛：NPC 自動" : "駕駛：玩家親駕";
    }

    void ToggleDrive()
    {
        TestDriveSession.NpcDrive = !TestDriveSession.NpcDrive;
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
        TestDriveSession.GoToCity(bp, TestDriveSession.NpcDrive);
    }

    void Flash(string msg)
    {
        hint.text = msg;
        hintBg.gameObject.SetActive(true);
        lastText = null;
        flashUntil = Time.unscaledTime + 3f;
    }

    // ───────── 顧客訂單 ─────────

    void BuildOrderGrid(RectTransform parent)
    {
        var dark = new Color(0.15f, 0.15f, 0.15f);
        gridView = UiKit.NewUI("Grid", parent).gameObject;
        UiKit.Stretch((RectTransform)gridView.transform);

        var header = UiKit.Label(gridView.transform, "Header", "顧客訂單", 44, FontStyle.Bold, dark);
        UiKit.Anchor(header.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -28f), new Vector2(560f, 64f));

        const int cols = 3;
        const float w = 170f, h = 150f, gap = 20f;
        float left = -(cols * w + (cols - 1) * gap) * 0.5f;
        int n = OrderBook.Orders.Length;
        tileBtns = new Button[n];
        for (int i = 0; i < n; i++)
        {
            var o = OrderBook.Orders[i];
            int r = i / cols, c = i % cols;
            var b = UiKit.Button(gridView.transform, "Npc" + i,
                "<size=34>" + o.customer + "</size>\n<size=22>" + VehicleClasses.Name(o.vehicleClass) + "</size>", 30, itemColor);
            UiKit.Anchor((RectTransform)b.transform, new Vector2(0.5f, 1f), new Vector2(0f, 1f),
                new Vector2(left + c * (w + gap), -115f - r * (h + gap)), new Vector2(w, h));
            var order = o;
            b.onClick.AddListener(() => ShowDetail(order));
            tileBtns[i] = b;
        }

        var note = UiKit.Label(gridView.transform, "Note", "點顧客看訂單詳情", 22, FontStyle.Normal, new Color(0.4f, 0.4f, 0.4f));
        UiKit.Anchor(note.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 26f), new Vector2(560f, 40f));
    }

    void BuildOrderDetail(RectTransform parent)
    {
        var dark = new Color(0.15f, 0.15f, 0.15f);
        detailView = UiKit.NewUI("Detail", parent).gameObject;
        UiKit.Stretch((RectTransform)detailView.transform);

        detailTitle = UiKit.Label(detailView.transform, "Title", "", 44, FontStyle.Bold, dark);
        UiKit.Anchor(detailTitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -28f), new Vector2(560f, 64f));

        var card = UiKit.Panel(detailView.transform, "Card", new Color(1f, 1f, 1f, 0.9f));
        UiKit.Anchor(card.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -100f), new Vector2(560f, 415f));
        detailBody = UiKit.Label(card.rectTransform, "Body", "", 22, FontStyle.Normal, new Color(0.2f, 0.2f, 0.2f), TextAnchor.UpperLeft);
        detailBody.rectTransform.anchorMin = Vector2.zero;
        detailBody.rectTransform.anchorMax = Vector2.one;
        detailBody.rectTransform.offsetMin = new Vector2(24f, 16f);
        detailBody.rectTransform.offsetMax = new Vector2(-24f, -18f);

        var back = UiKit.Button(detailView.transform, "Back", "返回", 30, new Color(0.45f, 0.45f, 0.47f, 1f));
        UiKit.Anchor((RectTransform)back.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(30f, 30f), new Vector2(200f, 80f));
        back.onClick.AddListener(ShowGrid);

        var start = UiKit.Button(detailView.transform, "Start", "開始組裝", 32, new Color(0.13f, 0.45f, 0.26f, 1f));
        UiKit.Anchor((RectTransform)start.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-30f, 30f), new Vector2(330f, 80f));
        start.onClick.AddListener(StartAssembly);
    }

    void ShowGrid()
    {
        viewing = null;
        gridView.SetActive(true);
        detailView.SetActive(false);
    }

    void ShowDetail(CustomerOrder o)
    {
        viewing = o;
        gridView.SetActive(false);
        detailView.SetActive(true);
        detailTitle.text = o.customer;
        var l = VehicleClasses.Limit(o.vehicleClass);
        detailBody.text =
            o.request + "\n\n" +
            "<b>車型</b>　" + VehicleClasses.Name(o.vehicleClass) +
            "　寬 " + l.width + "、高 " + l.height + "、長 " + l.length + " 格\n" +
            OrderText.Requirements(o) + "\n\n" +
            "<color=#888888>沒達到「必須」會是差評；「希望」照權重算需求符合度。路線之後加入。</color>";
    }

    void StartAssembly()
    {
        if (viewing != null) OrderBook.Current = viewing;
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

    static bool CheckBody(CarBlueprint bp, out string err)
    {
        err = null;
        var o = OrderBook.Current;
        var c = OrderCheck.Evaluate(o, bp);
        if (c.bodyOk) return true;
        err = "主體 " + c.bodyCount + " 格，超過訂單上限 " + o.maxBody + " 格";
        return false;
    }

    void RefreshChecklist()
    {
        if (reqText == null || builder == null) return;
        var parts = new System.Collections.Generic.List<PartDef>();
        foreach (var kv in builder.Blocks)
        {
            var info = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (info != null) parts.Add(info.def);
        }
        var o = OrderBook.Current;
        string t = OrderText.Checklist(o, OrderCheck.Evaluate(o, parts));
        if (reqText.text != t) reqText.text = t;
    }

    // 組裝時，操作指南下面接著顯示訂單車型和紅框狀態
    void Update()
    {
        if (reqBox != null && reqBox.activeSelf != (mode == Mode.Assembly)) reqBox.SetActive(mode == Mode.Assembly);
        if (mode == Mode.Assembly) RefreshChecklist();
        if (mode != Mode.Assembly || Time.unscaledTime < flashUntil) return;
        string s = AssemblyGuide;
        if (sizeFrame != null && sizeFrame.Status.Length > 0) s += "\n" + sizeFrame.Status;
        if (hint.text != s) hint.text = s;
    }

    void SetMode(Mode m)
    {
        mode = m;
        UiKit.SetButtonColor(ordersBtn, m == Mode.Orders ? activeColor : itemColor);
        UiKit.SetButtonColor(assemblyBtn, m == Mode.Assembly ? activeColor : itemColor);
        ordersPanel.SetActive(m == Mode.Orders);
        if (m == Mode.Orders) ShowGrid();
        if (builder != null) builder.enabled = m == Mode.Assembly;

        switch (m)
        {
            case Mode.Assembly:
                hint.text = AssemblyGuide;
                flashUntil = 0f;
                break;
            case Mode.Orders:
                hint.text = "";
                break;
            default:
                hint.text = "從右邊選單選擇要做的事";
                break;
        }
        hintBg.gameObject.SetActive(hint.text.Length > 0);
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
