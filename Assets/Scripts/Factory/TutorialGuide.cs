using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 新手教學：黃色箭頭＋閃爍框指著「現在要點哪裡」，左邊一個對話框用一兩句話說明。
///   車廠主畫面 → 顧客訂單 → 林阿嬤 → 看怪天氣、要載什麼 → 開始組裝 → 底盤 → 座椅 → 載物籃（負荷不夠先教主體）→ GO
/// 不是照順序播：每一刻都看「現在在哪個畫面、車上還缺什麼」決定下一步，所以玩家亂點、拆掉零件、返回都接得回來。
/// 兩種步驟：
///   說明（modal）：畫面變暗、只留目標亮著，按「下一步」才繼續；這時不能拼裝。
///   動手：不擋操作，玩家真的做了才會往下走。
/// 最後按「完成教學」、中途按「跳過教學」、或成功出發（GO）就結束，記在 PlayerPrefs；「重置進度」會清掉，下次進車廠重新出現。
/// </summary>
public class TutorialGuide : MonoBehaviour
{
    const string DoneKey = "ME_tutorial_done";

    public static bool Done => PlayerPrefs.GetInt(DoneKey, 0) == 1;
    public static void Complete()
    {
        if (!Done) { PlayerPrefs.SetInt(DoneKey, 1); PlayerPrefs.Save(); }
        seen.Clear();
    }
    /// <summary>重置進度時呼叫：教學重新出現。</summary>
    public static void ResetDone() { PlayerPrefs.DeleteKey(DoneKey); seen.Clear(); }

    /// <summary>正在看說明（要按「下一步」）：拼裝、返回鍵都先不處理。關掉後多擋一格，同一下按鍵才不會順便放零件。</summary>
    public static bool Modal => modalOpen || Time.frameCount <= modalClosedFrame + 1;
    static bool modalOpen;
    static int modalClosedFrame = -10;
    static readonly HashSet<string> seen = new HashSet<string>();   // 看過的說明

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { modalOpen = false; modalClosedFrame = -10; seen.Clear(); }

    class Step
    {
        public string id, text;
        public bool modal;
        public bool last;              // 最後一步：按鈕變成「完成教學」
        public RectTransform rect;     // 箭頭指的介面
        public Rect? part;             // 只框 rect 裡的一塊（左上角起算：x、y 往下、寬、高）
        public Vector3? world;         // 箭頭指的 3D 位置
        public bool below;             // 箭頭從下面往上指（分頁上方是說明框，不要擋到字）
        public GameObject focus;       // 選單畫面：手把順便選到這顆
    }

    FactoryMenu menu;
    AssemblyHud hud;
    GridBuilder builder;

    Canvas canvas;
    RectTransform root, box, arrow, frame, body;
    Text text, nextText;
    Button next, skip;
    GameObject blocker;
    readonly RectTransform[] dim = new RectTransform[4];
    Step step;
    string shownId;
    float nextThink;

    public void Init(FactoryMenu m, AssemblyHud h, GridBuilder b) { menu = m; hud = h; builder = b; Build(); }

    void OnDestroy() { if (modalOpen) { modalOpen = false; modalClosedFrame = Time.frameCount; } }

    // ───────── 判斷下一步 ─────────

    static string C(string s) { return "<color=#c8431c>" + s + "</color>"; }
    static string Click => GamepadNav.CursorMode ? "選" : "點";

    Step Think()
    {
        if (Done || menu == null || builder == null || menu.ResetOpen) return null;
        if (menu.InAssembly) return hud.Busy || builder.IsTestDriving ? null : ThinkAssembly();
        return menu.OrdersOpen ? ThinkOrders() : ThinkMain();
    }

    Step ThinkMain()
    {
        if (!seen.Contains("hello"))
            return new Step { id = "hello", modal = true, text = "歡迎來到" + C("奇車妙想") + "車廠！\n我帶你接第一張訂單，拼出第一台車。" };
        var b = menu.OrdersButton;
        return new Step { id = "orders", rect = (RectTransform)b.transform, focus = b.gameObject, text = "鎮上的人都在等車。\n" + Click + C("「顧客訂單」") + "看看誰要出門。" };
    }

    Step ThinkOrders()
    {
        var c = menu.Viewing;
        if (c == null)
        {
            var who = TestDriveSession.CurrentCommission ?? CommissionBook.All[0];
            var t = menu.TileOf(who);
            if (t == null) return null;
            return new Step { id = "tile", rect = (RectTransform)t.transform, focus = t.gameObject, text = "第一位客人是" + C(who.client) + "。\n" + Click + "照片看她要什麼。" };
        }
        if (!PlayerProgress.IsAvailable(c)) return null;
        if (!seen.Contains("weather"))
            return new Step { id = "weather", modal = true, rect = menu.SummaryRect, part = new Rect(10f, 118f, 800f, 152f),
                              text = "這是" + C("怪天氣預報") + "：\n路上會照順序遇到這些麻煩。" };
        if (!seen.Contains("needs"))
            return new Step { id = "needs", modal = true, rect = menu.SummaryRect, part = new Rect(10f, 276f, 800f, 236f),
                              text = "這是乘客的要求：\n" + C("每個人要一張座椅、每件貨要一個載物籃") + "，下面是車子的規格。" };
        return new Step { id = "start", rect = (RectTransform)menu.StartButton.transform, focus = menu.StartButton.gameObject, text = "看懂了就" + Click + C("「開始組裝」") + "！" };
    }

    Step ThinkAssembly()
    {
        var c = TestDriveSession.CurrentCommission;
        if (OrderBook.Free || c == null) return null;   // 自由組裝不教
        if (!seen.Contains("card"))
            return new Step { id = "card", modal = true, rect = hud.CardRect, text = "右上角是" + C("需求清單") + "。\n紅點＝還沒做到，" + C("全部變綠") + "就能出發。" };

        var p = builder.Profile;
        if (builder.CurrentChassis == null || p.wheels == 0) return Get(PartType.Chassis, "先選一台" + C("底盤") + "，輪子會自動裝好。");
        if (builder.Stats.Overloaded) return Get(PartType.Body, Heavy);
        if (p.engines == 0) return Get(PartType.Engine, "車子需要" + C("引擎") + "才跑得動。");
        if (p.seats < c.passengers.Count)
            return Get(PartType.Interior, "放" + C("座椅") + "給乘客坐（" + p.seats + "／" + c.passengers.Count + "）。");
        if (p.cargoSlots < c.cargo.Count)
            return Get(PartType.CargoBox, "放" + C("載物籃") + "裝貨物（" + p.cargoSlots + "／" + c.cargo.Count + "）。");

        var chk = hud.CheckOrder();
        if (!chk.allMustOk)
        {
            for (int i = 0; i < c.musts.Length; i++)
                if (!chk.mustOk[i] && c.musts[i].stat == StatId.Capacity)
                    return Get(PartType.CargoBox, C("容納") + "還不夠，再放一個載物籃。");
            return new Step { id = "must", rect = hud.CardRect, text = "清單上還有" + C("紅點") + "。\n換換看懸吊、輪胎或底盤，把它變綠。" };
        }
        if (!seen.Contains("tips"))
            return new Step { id = "tips", modal = true, rect = hud.CardRect,
                              text = "做得好，基本的車拼好了！\n" + C("橘色三角") + "是路上容易出事的地方，像座位沒屋頂會淋雨。照著提示加強，比較不會失敗。" };
        // 最後一步：不逼玩家馬上出發，按「完成教學」就回到正常組裝，想改車或按 GO 都可以
        return new Step { id = "go", modal = true, last = true, rect = hud.GoRect,
                          text = "接下來換你發揮！\n先把車改得更穩，準備好再按 " + C("GO") + " 出發，開到" + C("綠圈") + "就送達了。\n"
                               + (GamepadNav.PadMode ? "開車：R2油門、L2煞車、左搖桿轉向" : "開車：W油門、S煞車、A／D轉向") };
    }

    const string Heavy = "<color=#c8431c>負荷</color>滿了！先加一塊<color=#c8431c>主體</color>，車子才撐得住更多東西。";

    /// <summary>帶玩家拿到某一類零件：分頁 → 種類 → 零件 → 放到車上。負荷裝不下就先教放主體。</summary>
    Step Get(PartType want, string why)
    {
        if (want != PartType.Chassis && want != PartType.Body)
        {
            var d = PartCatalog.Find(want);
            if (d != null && !builder.LoadFits(d.load - d.loadCapacity)) { want = PartType.Body; why = Heavy; }
        }
        string name;
        AssemblyHud.GuideStage stage;
        var r = hud.GuideTarget(want, out stage, out name);
        bool pad = GamepadNav.PadMode, key = !pad && GamepadNav.KeyMode;
        string how;
        switch (stage)
        {
            case AssemblyHud.GuideStage.Panel: how = (pad ? "按 L3" : key ? "按 Tab" : "點這裡") + "打開零件面板"; break;
            case AssemblyHud.GuideStage.Tab: how = (pad ? "按 L1／R1 換到" : key ? "按 1／3 換到" : "點") + C("「" + name + "」") + "分頁"; break;
            case AssemblyHud.GuideStage.Back: how = (pad ? "按 ○ " : key ? "按 Esc " : "點這裡") + "回到上一頁"; break;
            case AssemblyHud.GuideStage.Kind:
            case AssemblyHud.GuideStage.Tile: how = (pad ? "十字鍵 ←→ 選" : key ? "← → 選" : "點") + C("「" + name + "」") + (pad ? "，按 ×" : key ? "，按 Space" : ""); break;
            default:
                how = pad ? "左搖桿移動、L2／R2 上下，按 × 放到車上（□ 拆掉）"
                    : key ? "WASD 移動、Z／C 上下，按 Space 放到車上"
                          : "移到車上，" + C("左鍵") + "放（右鍵拆掉、中鍵拖曳轉視角）";
                break;
        }
        var s = new Step { id = want + "_" + stage, text = why + "\n→ " + how, rect = r, below = stage == AssemblyHud.GuideStage.Tab || stage == AssemblyHud.GuideStage.Panel };
        if (stage == AssemblyHud.GuideStage.Place) s.world = CarTop();
        return s;
    }

    Vector3? CarTop()
    {
        foreach (var kv in builder.Blocks)
        {
            var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (bi == null || bi.def == null || bi.def.type != PartType.Chassis) continue;
            var rend = kv.Value.GetComponentInChildren<Renderer>();
            var b = rend != null ? rend.bounds : new Bounds(kv.Value.transform.position, Vector3.one);
            return new Vector3(b.center.x, b.max.y + 2.2f, b.center.z);   // 懸在車子上方，不擋到要放零件的地方
        }
        return null;
    }

    // ───────── 每格 ─────────

    void LateUpdate()
    {
        if (canvas == null) return;
        if (Time.unscaledTime >= nextThink || (step != null && step.rect != null && !step.rect.gameObject.activeInHierarchy) || (step != null && step.rect == null && step.world == null && !step.modal))
        {
            nextThink = Time.unscaledTime + 0.1f;
            Apply(Think());
        }
        if (step != null) Place();
        // 手把／鍵盤：說明開著時一定要選在「下一步／跳過」上（剛進場景、剛換成手把時可能選到後面的按鈕）
        if (modalOpen && GamepadNav.CursorMode)
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            var sel = es != null ? es.currentSelectedGameObject : null;
            if (sel != next.gameObject && sel != skip.gameObject) GamepadNav.Focus(next.gameObject);
        }
    }

    void Apply(Step s)
    {
        step = s;
        bool on = s != null;
        if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
        bool m = on && s.modal;
        if (modalOpen && !m) modalClosedFrame = Time.frameCount;
        modalOpen = m;
        if (!on) { shownId = null; return; }

        if (text.text != s.text) text.text = s.text;
        if (blocker.activeSelf != m) blocker.SetActive(m);
        if (next.gameObject.activeSelf != m) next.gameObject.SetActive(m);
        // 動手的步驟用手把／鍵盤時藏起「跳過」：不然選單會自動選到它
        bool canSkip = !s.last && (m || !GamepadNav.CursorMode);
        string nt = s.last ? "完成教學" : "下一步";
        if (nextText.text != nt) nextText.text = nt;
        if (skip.gameObject.activeSelf != canSkip) skip.gameObject.SetActive(canSkip);

        float h = 74f + text.preferredHeight + (m || canSkip ? 84f : 24f);
        box.sizeDelta = new Vector2(box.sizeDelta.x, h);

        if (s.id != shownId)
        {
            shownId = s.id;
            popAt = Time.unscaledTime;
            if (m) GamepadNav.Focus(next.gameObject);
            else if (s.focus != null) GamepadNav.Focus(s.focus);
        }
    }

    float popAt;

    void Place()
    {
        float sf = Mathf.Max(0.01f, canvas.scaleFactor);
        float W = Screen.width / sf, H = Screen.height / sf;
        float pop = Mathf.Clamp01((Time.unscaledTime - popAt) / 0.18f);
        box.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, pop);

        bool has = false, ui = false;
        Rect r = default;
        if (step.world != null)
        {
            var cam = Camera.main;
            if (cam != null)
            {
                Vector3 sp = cam.WorldToScreenPoint(step.world.Value);
                if (sp.z > 0f) { has = true; r = new Rect(sp.x / sf, sp.y / sf, 0f, 0f); }
            }
        }
        else if (step.rect != null && step.rect.gameObject.activeInHierarchy)
        {
            has = ui = true;
            var s = GamepadNav.ScreenRect(step.rect);
            r = new Rect(s.x / sf, s.y / sf, s.width / sf, s.height / sf);
            if (step.part != null)
            {
                var q = step.part.Value;
                r = new Rect(r.xMin + q.x, r.yMax - q.y - q.height, q.width, q.height);
            }
        }

        if (arrow.gameObject.activeSelf != has) arrow.gameObject.SetActive(has);
        if (frame.gameObject.activeSelf != ui) frame.gameObject.SetActive(ui);
        if (ui)
        {
            float g = 9f + Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f)) * 6f;
            frame.anchoredPosition = r.center;
            frame.sizeDelta = r.size + Vector2.one * g * 2f;
        }
        if (has)
        {
            float bob = 14f + Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f)) * 16f;
            bool low = ui && menu.InAssembly && r.xMax < W - 300f && r.center.y < H * 0.45f;   // 下方零件格子：箭頭小一點，不蓋到說明框
            arrow.localScale = Vector3.one * (low ? 0.72f : 1f);
            if (low) bob *= 0.5f;
            if (step.below) Point(new Vector2(r.center.x, r.yMin - bob), 180f);
            else if (!ui || r.center.y < H * 0.45f) Point(new Vector2(r.center.x, r.yMax + bob), 0f);            // 從上面往下指
            else if (r.center.x > W * 0.6f) Point(new Vector2(r.xMin - bob, r.center.y), 90f);               // 從左邊往右指
            else Point(new Vector2(r.center.x, r.yMin - bob), 180f);                                         // 從下面往上指
        }

        if (step.modal)
        {
            // 四塊暗幕圍出一個洞，目標是亮的；沒有目標就整個暗
            Rect o = has ? new Rect(r.x - 12f, r.y - 12f, r.width + 24f, r.height + 24f) : new Rect(0f, 0f, 0f, 0f);
            float x0 = Mathf.Clamp(o.xMin, 0f, W), x1 = Mathf.Clamp(o.xMax, 0f, W), y0 = Mathf.Clamp(o.yMin, 0f, H), y1 = Mathf.Clamp(o.yMax, 0f, H);
            SetDim(0, 0f, y1, W, H - y1);
            SetDim(1, 0f, 0f, W, y0);
            SetDim(2, 0f, y0, x0, y1 - y0);
            SetDim(3, x1, y0, W - x1, y1 - y0);
        }
    }

    void Point(Vector2 tip, float deg)
    {
        arrow.anchoredPosition = tip;
        arrow.localRotation = Quaternion.Euler(0f, 0f, deg);
    }

    void SetDim(int i, float x, float y, float w, float h)
    {
        dim[i].anchoredPosition = new Vector2(x, y);
        dim[i].sizeDelta = new Vector2(Mathf.Max(0f, w), Mathf.Max(0f, h));
    }

    void Next()
    {
        if (step == null || !step.modal) return;
        if (step.last) { Skip(); return; }   // 完成教學
        seen.Add(step.id);
        nextThink = 0f;
    }

    void Skip()
    {
        Complete();
        Apply(null);
    }

    // ───────── 建立 ─────────

    void Build()
    {
        canvas = UiKit.NewCanvas("TutorialCanvas", 60);   // 在車廠選單（50）、組裝畫面（55）上面
        canvas.transform.SetParent(transform, false);
        root = UiKit.NewUI("Root", canvas.transform);
        UiKit.Stretch(root);

        // 說明時：擋住底下的按鈕＋暗幕
        var bk = UiKit.NewUI("Blocker", root);
        UiKit.Stretch(bk);
        bk.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0f);
        blocker = bk.gameObject;
        for (int i = 0; i < 4; i++)
        {
            var d = UiKit.Panel(bk, "Dim", new Color(0f, 0f, 0f, 0.55f));
            d.raycastTarget = false;
            dim[i] = UiKit.Anchor(d.rectTransform, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        }

        // 閃爍框
        var fi = UiKit.NewUI("Frame", root).gameObject.AddComponent<Image>();
        fi.sprite = RingSprite(); fi.type = Image.Type.Sliced; fi.fillCenter = false; fi.raycastTarget = false;
        frame = UiKit.Anchor(fi.rectTransform, Vector2.zero, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

        // 對話框：固定在左邊（訂單面板、車子、下方零件都不會被擋到）
        var bx = UiKit.Panel(root, "TutorialBox", new Color(1f, 0.97f, 0.88f, 0.98f));
        box = UiKit.Anchor(bx.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(40f, -170f), new Vector2(540f, 240f));
        var tag = UiKit.Panel(box, "TutorialTag", new Color(0.95f, 0.45f, 0.15f, 1f));
        tag.raycastTarget = false;
        UiKit.Anchor(tag.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, 20f), new Vector2(210f, 56f));
        UiPics.Add(tag.rectTransform, UiPics.Wrench, Color.white, new Vector2(0f, 0.5f), new Vector2(34f, 0f), 34f);
        var tt = UiKit.Label(tag.rectTransform, "Text", "新手教學", 28, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
        UiKit.Stretch(tt.rectTransform);
        tt.rectTransform.offsetMin = new Vector2(62f, 0f);

        text = UiKit.Label(box, "Text", "", 27, FontStyle.Normal, new Color(0.15f, 0.13f, 0.13f), TextAnchor.UpperLeft);
        text.supportRichText = true;
        UiKit.Anchor(text.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -52f), new Vector2(484f, 100f));

        next = UiKit.Button(box, "Next", "下一步", 26, new Color(0.13f, 0.45f, 0.26f, 1f));
        UiKit.Anchor((RectTransform)next.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-22f, 18f), new Vector2(170f, 56f));
        next.onClick.AddListener(Next);
        nextText = next.GetComponentInChildren<Text>();
        skip = UiKit.Button(box, "Skip", "跳過教學", 20, new Color(0.50f, 0.49f, 0.47f, 1f));
        UiKit.Anchor((RectTransform)skip.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(22f, 18f), new Vector2(140f, 48f));
        skip.onClick.AddListener(Skip);
        next.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = skip, selectOnRight = skip };
        skip.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = next, selectOnRight = next };

        // 箭頭（尖端 = pivot，預設往下指）
        var ai = UiKit.NewUI("Arrow", root).gameObject.AddComponent<Image>();
        ai.sprite = ArrowSprite(); ai.raycastTarget = false;
        arrow = UiKit.Anchor(ai.rectTransform, Vector2.zero, new Vector2(0.5f, 0.04f), Vector2.zero, new Vector2(92f, 104f));

        root.gameObject.SetActive(false);
    }

    static readonly Color Yellow = new Color(1f, 0.80f, 0.12f, 1f);
    static Sprite arrowSprite, ringSprite;

    /// <summary>黃底粗墨線的箭頭（往下指）。</summary>
    static Sprite ArrowSprite()
    {
        if (arrowSprite != null) return arrowSprite;
        const int N = 128;
        Vector2[] v = { new Vector2(64, 10), new Vector2(114, 62), new Vector2(84, 62), new Vector2(84, 116), new Vector2(44, 116), new Vector2(44, 62), new Vector2(14, 62) };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float d = float.MaxValue; bool inside = false;
                for (int i = 0, j = v.Length - 1; i < v.Length; j = i++)
                {
                    Vector2 e = v[j] - v[i], w = p - v[i];
                    d = Mathf.Min(d, (w - e * Mathf.Clamp01(Vector2.Dot(w, e) / e.sqrMagnitude)).magnitude);
                    if ((v[i].y > p.y) != (v[j].y > p.y) && p.x < (v[j].x - v[i].x) * (p.y - v[i].y) / (v[j].y - v[i].y) + v[i].x) inside = !inside;
                }
                if (inside) d = -d;
                var c = Color.Lerp(Yellow, UiKit.Ink, Mathf.Clamp01(d + 3f));   // 邊緣往內 2.5 px 開始是墨線
                c.a = Mathf.Clamp01(6f - d);
                px[y * N + x] = c;
            }
        return arrowSprite = Make(px, N, Vector4.zero, "TutorialArrow");
    }

    /// <summary>圓角黃框（中間透明，9 宮格）。</summary>
    static Sprite RingSprite()
    {
        if (ringSprite != null) return ringSprite;
        const int N = 64; const float R = 18f;
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                var q = new Vector2(Mathf.Clamp(p.x, R, N - R), Mathf.Clamp(p.y, R, N - R));
                float d = R - 0.5f - Vector2.Distance(p, q);   // 離外緣多深
                bool ink = d < 2.5f || d > 8.5f;
                var c = ink ? UiKit.Ink : Yellow;
                c.a = Mathf.Clamp01(d + 0.5f) * Mathf.Clamp01(11f - d);
                px[y * N + x] = c;
            }
        return ringSprite = Make(px, N, Vector4.one * 20f, "TutorialRing");
    }

    static Sprite Make(Color[] px, int n, Vector4 border, string name)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = name };
        tex.SetPixels(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
    }
}
