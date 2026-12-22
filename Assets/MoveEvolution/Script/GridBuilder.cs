using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// 車庫組裝：格線上放零件。左邊面板 = 零件清單（鎖住的零件點一下用點數解鎖）、
/// 車輛物理參數（重心、受風、避震、遮雨、固定網）、目前委託的需求檢查。
/// </summary>
public class GridBuilder : MonoBehaviour
{
    public float cellSize = 1f;
    public Transform vehicleRoot;
    public string carName = "BasicCar";

    // blocks：每個零件「最小角那一格」→ 零件；occ：零件佔的每一格 → 零件（主體、輪胎佔 2×2×2）
    readonly Dictionary<Vector3Int, GameObject> blocks = new Dictionary<Vector3Int, GameObject>();
    readonly Dictionary<Vector3Int, GameObject> occ = new Dictionary<Vector3Int, GameObject>();
    readonly Dictionary<GameObject, Vector3Int> cells = new Dictionary<GameObject, Vector3Int>();
    readonly List<KeyValuePair<Vector3Int, PartDef>> savedLayout = new List<KeyValuePair<Vector3Int, PartDef>>();
    readonly Dictionary<Vector3Int, Quaternion> savedRot = new Dictionary<Vector3Int, Quaternion>();
    // 薄板：slabAxis = 薄的那一軸（0 = 左右立、1 = 平放、2 = 前後立），Q／E 切換
    int slabAxis = 1;
    Vector3Int ghostSize = Vector3Int.one;

    /// <summary>現在選的零件放下去時的方向（不能轉的零件永遠是正的）。</summary>
    Quaternion CurrentRot() { return PartCatalog.All[selected].rotatable ? PartDef.SlabRotation(slabAxis) : Quaternion.identity; }

    /// <summary>預覽零件現在的位置（最小角那一格）和大小，給紅框檢查用。</summary>
    public Vector3Int GhostAnchor { get; private set; }
    public Vector3Int GhostSize => ghostSize;
    /// <summary>格子上這一格被哪個零件佔住（沒有回傳 null）。</summary>
    public GameObject At(Vector3Int c) { GameObject g; return occ.TryGetValue(c, out g) ? g : null; }
    GameObject ghost;
    Camera cam;
    OrbitCamera orbit;
    VehicleDriver driver;
    PlayerVehicleInput playerInput;
    bool testDriving;
    string hint = "";
    int selected = 0;
    Rect panelRect;
    float panelHeight = 900f;   // 上一格畫出來的面板高度；螢幕不夠高就整個縮小

    const float BtnH = 28f, Gap = 3f, PanelW = 240f;

    // 給車廠的尺寸紅框、訂單檢查表用（SizeLimitFrame、FactoryMenu）
    public IEnumerable<KeyValuePair<Vector3Int, GameObject>> Blocks => blocks;
    public GameObject Ghost => ghost;
    public bool IsTestDriving => testDriving;
    /// <summary>放零件前的檢查（尺寸紅框、主體上限、負荷上限）：回傳 null 表示可以放，否則回傳原因。</summary>
    public System.Func<Vector3Int, PartDef, string> placeCheck;
    /// <summary>主體最多幾格（訂單給的上限）；0 或沒設定 = 不限。用來給超載時正確的提示。</summary>
    public System.Func<int> bodyLimit;

    // ───── 給車廠組裝畫面（AssemblyHud）用 ─────
    /// <summary>false = 不畫左邊的舊零件面板（車廠用 AssemblyHud 的新介面）。</summary>
    public bool drawPanel = true;
    /// <summary>刷子（車體 》材質、外觀）：選了以後點車上的方塊就塗上去，不放零件。</summary>
    public enum Brush { None, Material, Paint, Sticker }
    [System.NonSerialized] public Brush brush;
    /// <summary>刷子的值（材質／車漆／貼紙的編號）；-1 = 還沒選，點了沒反應。</summary>
    [System.NonSerialized] public int brushValue = -1;
    /// <summary>固定配件（配備分頁）。改了要呼叫 SetEquip 才會更新外觀。</summary>
    public Equipment equip = new Equipment();
    public void SetEquip(Equipment e) { equip = e != null ? e.Clone() : new Equipment(); RefreshDecor(); }
    public int SelectedIndex => selected;
    public string Hint { get { return hint; } set { hint = value; } }
    public void SelectPart(int index) { Select(index); }
    public void ToggleTestDriveFromUI() { ToggleTestDrive(); }
    public VehicleStats Stats => CurrentStats();
    public VehicleProfile Profile => CurrentProfile();
    public int Count(PartType t) { return CountOf(t); }
    /// <summary>車子有任何改動（放、拆、換外觀、換配備、清空）就 +1；AssemblyHud 的上一步／下一步用來偵測改動。</summary>
    public int ChangeVersion { get; private set; }
    /// <summary>ResetCar（接新委託）時 +1：上一步／下一步的紀錄要清掉。</summary>
    public int ResetEpoch { get; private set; }
    void RefreshDecor() { ChangeVersion++; if (!testDriving) CarDecor.Apply(blocks, cellSize, equip); }

    void Awake()
    {
        cellSize = VehicleProfile.FactoryCellSize;   // 半格網格：車廠 1 格 = 0.5 m（主體 2×2×2 = 1 m）
    }

    void Start()
    {
        cam = Camera.main;
        if (cam != null) orbit = cam.GetComponent<OrbitCamera>();
        if (vehicleRoot == null)
            vehicleRoot = new GameObject("Vehicle").transform;
        if (!PlayerProgress.IsUnlocked(PartCatalog.All[selected])) selected = 0;
        RebuildGhost();

        // 從城市實測回來：把剛剛開出去的車擺回格子上
        if (TestDriveSession.ReturningToFactory && TestDriveSession.Blueprint != null)
        {
            LoadBlueprint(TestDriveSession.Blueprint);
            carName = TestDriveSession.Blueprint.name;
            TestDriveSession.ReturningToFactory = false;
        }
    }

    // ───────────────────────── 給車廠選單用（出發實測） ─────────────────────────

    /// <summary>把目前格子上的車做成藍圖；不能開的車回傳 false 並給原因。</summary>
    public bool TryMakeBlueprint(out CarBlueprint bp, out string error)
    {
        bp = null; error = null;
        if (testDriving) ToggleTestDrive();   // 先結束車廠裡的試駕，方塊擺回格子
        if (blocks.Count == 0) { error = "先放一些方塊"; return false; }
        VehicleStats st = CurrentStats();
        if (st.Overloaded) { error = OverloadMessage(st); return false; }
        var prof = CurrentProfile();
        if (prof.engines == 0) { error = "車子沒有引擎"; return false; }
        if (prof.wheels == 0) { error = "車子沒有輪胎"; return false; }

        var c = TestDriveSession.CurrentCommission;
        if (c != null)
        {
            if (prof.seats < c.passengers.Count) { error = c.client + " 這趟有 " + c.passengers.Count + " 位乘客，車上只有 " + prof.seats + " 個座椅"; return false; }
            if (prof.cargoSlots < c.cargo.Count) { error = "這趟有 " + c.cargo.Count + " 件貨物，車上只有 " + prof.cargoSlots + " 個載物籃"; return false; }
        }

        bp = new CarBlueprint { name = string.IsNullOrWhiteSpace(carName) ? "MyCar" : carName, equip = equip.Clone() };
        foreach (var kv in blocks)
        {
            PartDef d = kv.Value.GetComponent<BlockInfo>().def;
            bp.blocks.Add(BlueprintBlock.From(kv.Key, kv.Value.GetComponent<BlockInfo>()));
        }
        return true;
    }

    /// <summary>超載的說明：主體已到訂單上限時，只能拿掉零件（不會再叫玩家加主體）。</summary>
    string OverloadMessage(VehicleStats st)
    {
        string s = "超載：零件用掉負荷 " + st.load.ToString("0.#") + "，主體只撐得住 " + st.loadCapacity.ToString("0.#");
        int lim = bodyLimit != null ? bodyLimit() : 0;
        if (lim > 0 && CountOf(PartType.Body) >= lim)
            return s + "（主體已到訂單上限 " + lim + " 格），請拿掉一些零件";
        return s + "，請加主體或拿掉零件";
    }

    /// <summary>目前格子上的車（不檢查能不能開）：上一步／下一步存狀態用。</summary>
    public CarBlueprint Snapshot()
    {
        var bp = new CarBlueprint { name = "Undo", equip = equip.Clone() };
        foreach (var kv in blocks)
        {
            var info = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (info == null || info.def == null) continue;
            bp.blocks.Add(BlueprintBlock.From(kv.Key, info));
        }
        return bp;
    }

    public void LoadBlueprint(CarBlueprint bp)
    {
        if (bp == null) return;
        bp.Upgrade();
        if (testDriving) ToggleTestDrive();
        ClearAll();
        equip = bp.equip != null ? bp.equip.Clone() : new Equipment();
        foreach (var b in bp.blocks)
        {
            PartDef def = CarLibrary.FindPart(b.part);
            if (def != null) PlaceBlock(new Vector3Int(b.x, b.y, b.z), def, b.Rotation, b);
        }
        // 藍圖裡的輪胎跟底盤預設的不一樣 → 當成玩家選過的（換底盤時沿用）
        var ch = CurrentChassis; var tr = ShownTire;
        tirePicked = tr != null && (ch == null || tr.id != ch.defaultTire);
    }

    // 被關掉時（例如車廠選單切到別的功能）把預覽方塊藏起來
    void OnDisable()
    {
        if (ghost != null) ghost.SetActive(false);
        HidePadCursor();
    }

    void Update()
    {
        var mouse = Mouse.current;
        var kb = Keyboard.current;
        if (mouse == null || cam == null) return;
        if (TutorialGuide.Modal) { if (ghost != null) ghost.SetActive(false); HidePadCursor(); return; }   // 正在看教學說明：不能拼裝

        Vector2 mp = mouse.position.ReadValue();
        bool overPanel = !testDriving && panelRect.Contains(new Vector2(mp.x, Screen.height - mp.y));
        // 滑鼠在其他 uGUI 介面上（例如車廠右側選單）時，也不放零件
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) overPanel = true;

        // 正在輸入車名時，按鍵不當成快捷鍵；點一下面板外面就結束輸入
        bool typing = GUIUtility.keyboardControl != 0;
        if (typing && !overPanel && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame))
        {
            GUI.FocusControl(null);
            GUIUtility.keyboardControl = 0;
            ghost.SetActive(false);
            return;
        }

        // T／手把 View 改成「基礎款」（AssemblyHud）；車廠內試駕拿掉了
        if (testDriving) { ghost.SetActive(false); HidePadCursor(); return; }

        // 轉向：Q／手把 Y，一個鍵輪流換：平放 → 前後立 → 左右立（只有車身零件：薄板）
        // （數字鍵 1／3 現在是換分頁，不再用數字鍵選零件）
        if (!typing && PartCatalog.All[selected].rotatable && padCanPlace)
        {
            int before = slabAxis;
            if (GameInput.PadRotatePressed) slabAxis = slabAxis == 1 ? 2 : slabAxis == 2 ? 0 : 1;
            if (slabAxis != before) RebuildGhost();
        }

        // 手把拼裝：3D 格子游標（滑鼠不動時）
        if (!typing && GamepadNav.CursorMode && GamepadNav.BuildMode) { PadBuild(); return; }   // 手把或鍵盤（WASD）
        HidePadCursor();
        // 滑鼠模式：E 短按（放開時）拆滑鼠指著的那一塊（長按是全部拆除，AssemblyHud 判斷）
        bool eRelease = padRemoveRequest;
        padRemoveRequest = false;

        bool altHeld = kb != null && kb.leftAltKey.isPressed;
        if (overPanel || altHeld || typing) { ghost.SetActive(false); return; }

        Ray ray = cam.ScreenPointToRay(mp);
        RaycastHit hit;
        if (!Physics.Raycast(ray, out hit, 200f))
        {
            ghost.SetActive(false);
            lastBrushGo = null;
            return;
        }

        // 刷子（材質、車漆、貼紙）：點方塊塗上去，不放、不拆零件
        if (brush != Brush.None) { BrushMouse(hit, mouse); return; }

        // 右鍵（或 E）：拆除滑鼠指著的零件
        Vector3Int target;
        if (!typing && (mouse.rightButton.wasPressedThisFrame || (GameInput.PadRemovePressed && padCanRemove) || eRelease) && cells.TryGetValue(hit.collider.gameObject, out target))
        {
            RemoveBlock(target);
            Sfx.Play("remove", 0.7f, 1f, 0.08f);
            return;
        }

        // 要放的那一格：點到零件 → 點到的位置往零件裡面一點點，那一格再往外推一格；點到地面 → 往上推半格
        Vector3 n = vehicleRoot.InverseTransformDirection(hit.normal);
        Vector3 a = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
        Vector3Int step = a.x >= a.y && a.x >= a.z ? new Vector3Int(n.x > 0 ? 1 : -1, 0, 0)
                        : a.y >= a.z ? new Vector3Int(0, n.y > 0 ? 1 : -1, 0)
                        : new Vector3Int(0, 0, n.z > 0 ? 1 : -1);
        Vector3Int cell;
        if (cells.ContainsKey(hit.collider.gameObject))
            cell = WorldToCell(hit.point - hit.normal * (cellSize * 0.05f)) + step;
        else
            cell = WorldToCell(hit.point + hit.normal * (cellSize * 0.5f));

        // 多格零件：往外長（點的那一面），另外兩個方向以滑鼠為中心對齊格線
        Vector3Int size = ghostSize;
        Vector3 hp = hit.point / cellSize;
        Vector3Int anchor = new Vector3Int(
            step.x != 0 ? (step.x > 0 ? cell.x : cell.x - size.x + 1) : Mathf.RoundToInt(hp.x - size.x * 0.5f),
            step.y != 0 ? (step.y > 0 ? cell.y : cell.y - size.y + 1) : Mathf.RoundToInt(hp.y - size.y * 0.5f),
            step.z != 0 ? (step.z > 0 ? cell.z : cell.z - size.z + 1) : Mathf.RoundToInt(hp.z - size.z * 0.5f));

        bool free = true;
        foreach (var c in PartDef.Cells(anchor, size))
            if (c.y < 0 || occ.ContainsKey(c)) { free = false; break; }
        ghost.SetActive(free);
        if (!free) return;
        GhostAnchor = anchor;
        ghost.transform.position = CenterOf(anchor, size);
        ghost.transform.rotation = vehicleRoot.rotation;

        // 左鍵：放置
        if (mouse.leftButton.wasPressedThisFrame) TryPlace(anchor, size);
    }

    /// <summary>照規則放現在選的零件（紅框、解鎖、數量上限）；不能放就把原因寫進 hint。</summary>
    void TryPlace(Vector3Int anchor, Vector3Int size)
    {
        PartDef def = PartCatalog.All[selected];
        string blocked = null;
        if (def.type != PartType.Chassis && CurrentChassis == null) { hint = NoBaseMessage; Sfx.Ui("ui_error", 0.4f); return; }   // 沒有底座不能開始組裝
        if (placeCheck != null)
            foreach (var c in PartDef.Cells(anchor, size)) { blocked = placeCheck(c, def); if (blocked != null) break; }
        if (blocked == null) blocked = JetRule(anchor, size, def);
        if (blocked == null) blocked = SupportRule(anchor, size, def);
        if (blocked == null) blocked = HeadroomRule(anchor, size, def);
        if (blocked == null) blocked = EngineKindRule(def);
        if (blocked != null || !PlayerProgress.IsUnlocked(def) || (def.maxPerCar > 0 && CountOf(def.type) >= def.maxPerCar) || !LoadFits(def.load - def.loadCapacity))
            Sfx.Ui("ui_error", 0.4f);   // 不能放：嗶
        if (blocked != null)
            hint = blocked;
        else if (!PlayerProgress.IsUnlocked(def))
            hint = def.displayName + " 還沒解鎖（" + def.unlockCost + " 點）";
        else if (def.maxPerCar > 0 && CountOf(def.type) >= def.maxPerCar)
            hint = def.displayName + " 一台車最多 " + def.maxPerCar + " 個";
        else if (!LoadFits(def.load - def.loadCapacity))
            hint = LoadShortMessage();
        else
        {
            Sfx.Play("place", 0.7f, 1f, 0.08f);   // 放上去：咚
            PlaceBlock(anchor, def, CurrentRot());
            GameObject nb;
            if (blocks.TryGetValue(anchor, out nb)) BuildPop.Play(nb, cellSize);   // 進場動畫：掉下來、變大、壓扁彈回、噴灰塵
            hint = "";
        }
    }

    // ───────────────────────── 基礎款（每張委託的提示車）─────────────────────────
    // 只求剛好符合「必須」條件：預設底座＋汽油引擎＋每位乘客一張車用椅＋每件貨物一個木板籃，
    // 不夠的地方才補（負荷不夠加主體、容納不夠加籃子、穩定不夠換賽道懸吊／大尾翼）。
    // 零件照擺放規則自動找位置（要放在底座或主體上、紅框內、負荷夠）。

    /// <summary>把這張委託的基礎款蓋到格子上（原本的車會清掉）。回傳說明（哪裡沒達成）。</summary>
    public string BuildBasic(Commission c)
    {
        if (c == null) return "自由組裝沒有基礎款";
        if (testDriving) ToggleTestDrive();
        ClearCar();   // 不清上一步紀錄：換成基礎款後還能 Ctrl+Z 回去
        bool bike = c.vehicleClass == VehicleClass.Motorcycle;
        var ch = ChassisCatalog.Find(bike ? "Scooter" : "Sedan");
        PlaceChassis(ch);

        var engine = EngineCatalog.FindPart("Engine_Gasoline");
        var seat = PartCatalog.Find(PartType.Interior);
        var basket = PartCatalog.Find(PartType.CargoBox);
        var body = PartCatalog.Find(PartType.Body);

        if (CurrentProfile().engines == 0) PlaceAuto(engine, body, true);
        for (int guard = 0; CurrentProfile().seats < c.passengers.Count && guard < 8; guard++) if (!PlaceAuto(seat, body, true)) break;
        for (int guard = 0; CurrentProfile().cargoSlots < c.cargo.Count && guard < 8; guard++) if (!PlaceAuto(basket, body, false)) break;

        // 必須條件：容納不夠加籃子，穩定不夠換懸吊、加尾翼
        var o = c.Order;
        for (int pass = 0; pass < 6; pass++)
        {
            var chk = OrderCheck.Evaluate(o, CurrentDefs());
            if (chk.allMustOk) break;
            bool changed = false;
            for (int i = 0; i < o.musts.Length; i++)
            {
                if (chk.mustOk[i]) continue;
                int st = o.musts[i].stat;
                if (st == StatId.Capacity) changed |= PlaceAuto(basket, body, false);
                else if (st == StatId.Stability)
                {
                    var e = equip.Clone(); e.Upgrade();
                    if (e.suspType == 0) e.suspType = 1;          // 賽道懸吊 穩定 +2
                    else if (e.wing == 0) e.wing = 2;             // 大尾翼 穩定 +1
                    else continue;
                    equip = e; changed = true;
                }
                else if (st == StatId.Comfort && equip.suspType == 0) { var e = equip.Clone(); e.Upgrade(); e.suspType = 2; equip = e; changed = true; }
            }
            if (!changed) break;
        }
        RefreshDecor();
        var final = OrderCheck.Evaluate(o, CurrentDefs());
        hint = final.allMustOk ? "已經換成「基礎款」：剛好符合必須條件，其他就靠你改裝了" : "基礎款蓋好了，但還有必須條件沒達到，自己補一下";
        return hint;
    }

    List<PartDef> CurrentDefs()
    {
        var list = new List<PartDef>();
        foreach (var b in blocks.Values) list.Add(b.GetComponent<BlockInfo>().def);
        list.AddRange(EquipmentCatalog.Defs(equip));
        list.AddRange(EquipmentCatalog.MatDefs(blocks));
        return list;
    }

    /// <summary>自動找一個能放的位置（照擺放規則）。負荷不夠就先加一塊主體再試。</summary>
    bool PlaceAuto(PartDef def, PartDef body, bool front)
    {
        if (def == null) return false;
        if (TryAutoSpot(def, front)) return true;
        // 放不下多半是負荷不夠：加主體（最多加到訂單上限）再試
        for (int i = 0; i < 4 && !LoadFits(def.load - def.loadCapacity); i++)
            if (body == null || !TryAutoSpot(body, !front)) break;
        return TryAutoSpot(def, front);
    }

    bool TryAutoSpot(PartDef def, bool front)
    {
        var ch = CurrentChassis;
        if (ch == null) return false;
        Vector3Int a0 = ch.Anchor, fp = ch.Part.Footprint, size = def.FootprintFor(Quaternion.identity);
        if (!LoadFits(def.load - def.loadCapacity)) return false;
        if (def.maxPerCar > 0 && CountOf(def.type) >= def.maxPerCar) return false;
        int x0 = a0.x - 3, x1 = a0.x + fp.x + 3, z0 = a0.z - 3, z1 = a0.z + fp.z + 3;
        for (int y = a0.y; y <= a0.y + 6; y++)
            for (int zi = 0; zi <= z1 - z0; zi++)
            {
                int z = front ? z1 - zi : z0 + zi;   // 引擎、座椅從前面排；籃子、主體從後面排
                for (int xi = 0; xi <= x1 - x0; xi++)
                {
                    // 從中間往兩邊找（車子比較平衡）
                    int half = (xi + 1) / 2;
                    int x = (a0.x + fp.x / 2) + ((xi % 2 == 0) ? -half : half) - size.x / 2;
                    if (x < x0 || x > x1) continue;
                    var anchor = new Vector3Int(x, y, z);
                    if (!SpotFree(anchor, size, def)) continue;
                    PlaceBlock(anchor, def, Quaternion.identity);
                    return true;
                }
            }
        return false;
    }

    bool SpotFree(Vector3Int anchor, Vector3Int size, PartDef def)
    {
        foreach (var c in PartDef.Cells(anchor, size))
        {
            if (occ.ContainsKey(c)) return false;
            if (placeCheck != null && placeCheck(c, def) != null) return false;
        }
        return JetRule(anchor, size, def) == null && SupportRule(anchor, size, def) == null && HeadroomRule(anchor, size, def) == null && EngineKindRule(def) == null;
    }

    public const string NoBaseMessage = "還沒有底座：先在「車體 》基底」選一個底座，才能開始組裝";

    /// <summary>多用 delta 負荷裝得下嗎（看現在主體撐得住多少）。</summary>
    public bool LoadFits(float delta)
    {
        if (delta <= 0.0001f) return true;
        var st = CurrentStats();
        return st.load + delta <= st.loadCapacity + 0.001f;
    }

    /// <summary>負荷不夠時的提示：叫玩家加主體（主體到訂單上限就叫他拿掉東西）。</summary>
    public string LoadShortMessage()
    {
        int lim = bodyLimit != null ? bodyLimit() : 0;
        if (lim > 0 && CountOf(PartType.Body) >= lim) return "負荷不夠！主體已到上限，先拆掉別的零件";
        return "負荷不夠！增加主體，提升負荷";
    }

    /// <summary>引擎、座椅、載物籃：可以放好幾個，但一台車只能用同一種（換別種要先拆掉）。</summary>
    string EngineKindRule(PartDef def)
    {
        if (def == null || !(def.type == PartType.Engine || def.type == PartType.Interior || def.type == PartType.CargoBox)) return null;
        string what = def.type == PartType.Engine ? "引擎" : def.type == PartType.Interior ? "座椅" : "載物籃";
        foreach (var g in blocks.Values)
        {
            var d = g.GetComponent<BlockInfo>().def;
            if (d.type == def.type && d.PartKey != def.PartKey)
                return "一台車只能用一種" + what + "（車上已經是" + d.displayName + "）：要換就先把它拆掉";
        }
        return null;
    }

    static bool IsSupport(GameObject g)
    {
        var d = g != null ? g.GetComponent<BlockInfo>().def : null;
        return d != null && (d.IsBodyLike || d.type == PartType.Chassis);
    }

    /// <summary>
    /// 擺放規則：主體（主體、薄板）要連著其他主體或底座；其他配件要整個放在主體、薄板或底座上面（不能懸空、不能疊在配件上）。
    /// 底座、輪子由「基底」自動放，不檢查。
    /// </summary>
    string SupportRule(Vector3Int anchor, Vector3Int size, PartDef def)
    {
        if (def == null || def.type == PartType.Chassis || def.IsWheel) return null;
        if (def.IsBodyLike)
        {
            bool any = false;
            foreach (var g in blocks.Values) if (IsSupport(g)) { any = true; break; }
            if (!any) return null;   // 車上還什麼都沒有：第一塊隨便放
            Vector3Int[] dirs = { Vector3Int.right, Vector3Int.left, Vector3Int.up, Vector3Int.down, new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1) };
            foreach (var c in PartDef.Cells(anchor, size))
                foreach (var d in dirs)
                {
                    GameObject n;
                    if (occ.TryGetValue(c + d, out n) && IsSupport(n)) return null;
                }
            return def.displayName + "要連著其他主體或底座";
        }
        var chs = CurrentChassis;
        if (chs != null && chs.IsTwoWheel) return null;   // 機車：照原本的載貨區（綠框）規則，側邊掛籃不用墊在底下
        for (int x = 0; x < size.x; x++)
            for (int z = 0; z < size.z; z++)
            {
                GameObject n;
                var below = new Vector3Int(anchor.x + x, anchor.y - 1, anchor.z + z);
                if (!occ.TryGetValue(below, out n) || !IsSupport(n))
                    return def.displayName + "要整個放在主體、薄板或底座上面";
            }
        return null;
    }

    /// <summary>噴射引擎：噴嘴朝後，正後方（同樣的左右、高低範圍，z 比較小）一定要留空。</summary>
    // 座椅頭頂空間：乘客是真人大小，椅子正上方 def.headroom 格不能放東西（不然頭會穿過屋頂）
    string HeadroomRule(Vector3Int anchor, Vector3Int size, PartDef def)
    {
        // 1) 放的是座椅：它自己的頭頂空間要是空的
        if (def.headroom > 0)
            foreach (var c in HeadCells(anchor, size, def.headroom))
                if (occ.ContainsKey(c)) return "高度不足：這張椅子上方要空 " + def.headroom + " 格給乘客的頭，上面已經有東西了";
        // 2) 放其他東西：不能佔到已經放好的座椅的頭頂空間
        var mine = new HashSet<Vector3Int>(PartDef.Cells(anchor, size));
        foreach (var kv in blocks)
        {
            var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
            if (bi == null || bi.def == null || bi.def.headroom <= 0) continue;
            foreach (var c in HeadCells(kv.Key, bi.size, bi.def.headroom))
                if (mine.Contains(c)) return "高度不足：這裡是" + bi.def.displayName + "上乘客的頭頂空間（要留 " + bi.def.headroom + " 格），屋頂要蓋高一點";
        }
        return null;
    }

    static IEnumerable<Vector3Int> HeadCells(Vector3Int anchor, Vector3Int size, int h)
    {
        for (int y = 0; y < h; y++)
            for (int x = 0; x < size.x; x++)
                for (int z = 0; z < size.z; z++)
                    yield return new Vector3Int(anchor.x + x, anchor.y + size.y + y, anchor.z + z);
    }

    string JetRule(Vector3Int anchor, Vector3Int size, PartDef def)
    {
        bool isJet = def != null && def.engineId == "Jet";
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            var bi = kv.Value.GetComponent<BlockInfo>();
            if (bi == null || bi.def == null) continue;
            if (isJet && SameColumns(bi.cell, bi.size, anchor, size) && bi.cell.z < anchor.z) return "噴射引擎的正後方要留空";
            if (bi.def.engineId == "Jet" && SameColumns(anchor, size, bi.cell, bi.size) && anchor.z < bi.cell.z) return "這裡在噴射引擎正後方，要留空";
        }
        return null;
    }

    static bool SameColumns(Vector3Int a, Vector3Int asz, Vector3Int b, Vector3Int bsz)
    {
        return a.x < b.x + bsz.x && b.x < a.x + asz.x && a.y < b.y + bsz.y && b.y < a.y + asz.y;
    }

    // ───────────────────────── 手把：3D 格子游標 ─────────────────────────
    // 左搖桿：前後左右移一格（跟著鏡頭方向）　RT／LT：上／下一層
    // A：放　X：拿掉游標所在格的零件　鏡頭中心慢慢跟著游標

    Vector3Int padCell;
    /// <summary>AssemblyHud 每格設定：手把 A 能不能放零件（選到的是零件）、X 能不能拿掉（配備分頁的 X 是降級）。</summary>
    public bool padCanPlace = true, padCanRemove = true;
    /// <summary>AssemblyHud 用：拆除鍵是短按（放開時才算），拆掉游標那一格。</summary>
    [System.NonSerialized] public bool padRemoveRequest;

    /// <summary>拆掉車上所有這一類的零件（長按拆除鍵）。回傳拆了幾個。</summary>
    /// <summary>清空車輛：只留底盤（底座＋輪子），其他零件全部拆掉，配件、配備換回預設。車漆保留。</summary>
    public int ClearToChassis()
    {
        if (testDriving) return 0;
        var list = new List<Vector3Int>();
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            var d = kv.Value.GetComponent<BlockInfo>().def;
            if (d.type != PartType.Chassis && !d.IsWheel) list.Add(kv.Key);
        }
        foreach (var a in list) RemoveBlock(a);
        if (list.Count > 0) Sfx.Play("crash_light", 0.6f);   // 清空：嘩啦
        equip = new Equipment();
        RefreshDecor();
        hint = "車子清空了，只留底盤";
        return list.Count;
    }

    public int RemoveAllOfType(PartType t)
    {
        if (testDriving) return 0;
        bool body = t == PartType.Body;   // 主體：薄板、橫樑、小塊這些車身零件一起算
        var list = new List<Vector3Int>();
        foreach (var kv in blocks)
        {
            if (kv.Value == null) continue;
            var d = kv.Value.GetComponent<BlockInfo>().def;
            if (body ? d.IsBodyLike : d.type == t) list.Add(kv.Key);
        }
        foreach (var a in list) RemoveBlock(a);
        if (list.Count > 0) Sfx.Play("crash_light", 0.6f);
        return list.Count;
    }
    bool padInit, moveHeld, liftHeld;
    float moveNext, liftNext;
    Transform padRoot;
    Transform[] padEdges;
    Transform padDrop;
    Material padMat;
    static readonly Color PadFree = new Color(1f, 0.85f, 0.2f), PadBlocked = new Color(1f, 0.3f, 0.22f);

    void PadBuild()
    {
        EnsurePadCursor();
        if (!padInit) { padCell = new Vector3Int(0, TopOf(0, 0), 0); padInit = true; }

        float now = Time.unscaledTime;
        Vector3Int step = Vector3Int.zero;
        Vector2 mv = GameInput.PadMove;
        if (mv.sqrMagnitude > 0.25f)
        {
            if (now >= moveNext)
            {
                Vector3 f = cam.transform.forward; f.y = 0f;
                Vector3 r = cam.transform.right; r.y = 0f;
                Vector3 w = vehicleRoot.InverseTransformDirection(r.normalized * mv.x + f.normalized * mv.y);
                step = Mathf.Abs(w.x) >= Mathf.Abs(w.z) ? new Vector3Int(w.x > 0f ? 1 : -1, 0, 0) : new Vector3Int(0, 0, w.z > 0f ? 1 : -1);
                moveNext = now + (moveHeld ? 0.09f : 0.28f);   // 按住：先停一下再連續移動
                moveHeld = true;
            }
        }
        else { moveHeld = false; moveNext = 0f; }

        float lift = GameInput.PadLift;
        if (Mathf.Abs(lift) > 0.4f)
        {
            if (now >= liftNext)
            {
                step.y = lift > 0f ? 1 : -1;
                liftNext = now + (liftHeld ? 0.12f : 0.3f);
                liftHeld = true;
            }
        }
        else { liftHeld = false; liftNext = 0f; }

        padCell += step;
        padCell.x = Mathf.Clamp(padCell.x, -24, 24);
        padCell.y = Mathf.Clamp(padCell.y, 0, 24);
        padCell.z = Mathf.Clamp(padCell.z, -24, 24);
        if (brush != Brush.None) { PadBrush(); return; }

        // 多格零件：以游標那一格為準，往 +x、+y、+z 長（2 格寬的零件剛好蓋住游標和右邊一格）
        Vector3Int size = ghostSize;
        Vector3Int anchor = padCell - new Vector3Int((size.x - 1) / 2, 0, (size.z - 1) / 2);
        bool free = true;
        foreach (var c in PartDef.Cells(anchor, size))
            if (c.y < 0 || occ.ContainsKey(c)) { free = false; break; }

        ghost.SetActive(free && padCanPlace);
        GhostAnchor = anchor;
        ghost.transform.position = CenterOf(anchor, size);
        ghost.transform.rotation = vehicleRoot.rotation;

        // 游標框：可以放 = 黃框框住預覽；擋住 = 紅框框住擋路的零件（X 拿掉）
        GameObject under;
        occ.TryGetValue(padCell, out under);
        Vector3Int boxA = anchor, boxS = size;
        if (under != null && (!free || !padCanPlace)) { var bi = under.GetComponent<BlockInfo>(); boxA = cells[under]; boxS = bi.size; }
        else if (!padCanPlace) { boxA = padCell; boxS = Vector3Int.one; }
        ShowPadBox(boxA, boxS, under != null && (!free || !padCanPlace) ? PadBlocked : PadFree);

        if (orbit != null && orbit.followTarget == null)
            orbit.center = Vector3.Lerp(orbit.center, CenterOf(anchor, size), 1f - Mathf.Exp(-5f * Time.unscaledDeltaTime));

        if (GameInput.PadPlacePressed && padCanPlace)
        {
            if (free) TryPlace(anchor, size);
            else hint = under != null ? "這裡有零件了（拆除鍵拿掉，或往上一層）" : "這裡放不下";
        }
        else if ((GameInput.PadRemovePressed && padCanRemove) || padRemoveRequest)
        {
            padRemoveRequest = false;
            if (under != null) { RemoveBlock(cells[under]); Sfx.Play("remove", 0.7f, 1f, 0.08f); }
            else hint = "游標這一格是空的";
        }
    }

    // ───────────────────────── 刷子：材質、車漆、貼紙一塊一塊塗 ─────────────────────────
    const string BrushOnlyBody = "只能塗在主體、薄板上";
    GameObject lastBrushGo;

    /// <summary>滑鼠：左鍵塗（材質、車漆可以按住拖曳連續塗；貼紙點一下貼在點到的那一面）；右鍵還原（鋼板／原色／撕掉那一面的貼紙）。</summary>
    void BrushMouse(RaycastHit hit, Mouse mouse)
    {
        ghost.SetActive(false);
        var go = hit.collider.gameObject;
        Vector3Int a;
        if (!cells.TryGetValue(go, out a)) { lastBrushGo = null; return; }
        var bi = go.GetComponent<BlockInfo>();
        bool ok = bi != null && bi.def != null && bi.def.IsBodyLike;
        EnsurePadCursor();
        ShowPadBox(a, bi != null ? bi.size : Vector3Int.one, ok && brushValue >= 0 ? PadFree : PadBlocked);
        bool press = mouse.leftButton.wasPressedThisFrame, erase = mouse.rightButton.wasPressedThisFrame;
        bool drag = brush != Brush.Sticker && mouse.leftButton.isPressed && go != lastBrushGo && lastBrushGo != null;
        if (!mouse.leftButton.isPressed) lastBrushGo = null;
        if (!(press || drag || erase)) return;
        lastBrushGo = mouse.leftButton.isPressed ? go : null;
        if (!ok) { if (press || erase) hint = BrushOnlyBody; return; }
        int face = BlockInfo.FaceOf(vehicleRoot.InverseTransformDirection(hit.normal));
        ApplyBrush(bi, face, erase);
    }

    /// <summary>手把／鍵盤格子游標：確定鍵塗在游標那一塊（貼紙貼在朝鏡頭的那一面）、拆除鍵還原。</summary>
    void PadBrush()
    {
        ghost.SetActive(false);
        GameObject under;
        occ.TryGetValue(padCell, out under);
        var bi = under != null ? under.GetComponent<BlockInfo>() : null;
        bool ok = bi != null && bi.def != null && bi.def.IsBodyLike;
        if (under != null) ShowPadBox(cells[under], bi.size, ok && brushValue >= 0 ? PadFree : PadBlocked);
        else ShowPadBox(padCell, Vector3Int.one, PadBlocked);
        if (orbit != null && orbit.followTarget == null)
            orbit.center = Vector3.Lerp(orbit.center, CenterOf(padCell, Vector3Int.one), 1f - Mathf.Exp(-5f * Time.unscaledDeltaTime));

        bool place = GameInput.PadPlacePressed && padCanPlace;
        bool erase = (GameInput.PadRemovePressed && padCanRemove) || padRemoveRequest;
        padRemoveRequest = false;
        if (!place && !erase) return;
        if (!ok) { hint = under == null ? "游標這一格是空的" : BrushOnlyBody; return; }
        // 貼紙：貼在最朝向鏡頭的那一面
        int face = 0; float best = float.MinValue;
        for (int f = 0; f < 6; f++)
        {
            Vector3Int d = BlockInfo.FaceDirs[f];
            float dot = Vector3.Dot(vehicleRoot.TransformDirection(new Vector3(d.x, d.y, d.z)), -cam.transform.forward);
            if (dot > best) { best = dot; face = f; }
        }
        ApplyBrush(bi, face, erase);
    }

    void ApplyBrush(BlockInfo bi, int face, bool erase)
    {
        if (erase || brushValue >= 0) Sfx.Play("paint", 0.45f, 1f, 0.1f, 0.08f);   // 刷子：刷一下
        if (!erase && brushValue < 0)
        {
            hint = brush == Brush.Material ? "先在下面選一種材質" : brush == Brush.Paint ? "先在下面選一個顏色" : "先在下面選一張貼紙";
            return;
        }
        int v = erase ? 0 : brushValue;
        switch (brush)
        {
            case Brush.Material:
            {
                v = EquipmentCatalog.ClampMat(v);
                if (bi.mat == v) return;
                int old = bi.mat;
                bool wasOver = CurrentStats().Overloaded;
                bi.mat = v;
                if (!wasOver && CurrentStats().Overloaded)   // 果凍：每塊負荷上限變一半
                {
                    bi.mat = old;
                    hint = "換成「" + EquipmentCatalog.MatNames[v] + "」會超載（這種材質每塊撐得比較少）";
                    return;
                }
                break;
            }
            case Brush.Paint:
                v = Mathf.Clamp(v, 0, CarDecor.Paints.Length - 1);
                if (bi.paint == v) return;
                bi.paint = v;
                break;
            case Brush.Sticker:
                v = Mathf.Clamp(v, 0, CarDecor.Stickers.Length - 1);
                if (bi.stickers == null || bi.stickers.Length < 6) bi.stickers = new int[6];
                if (bi.stickers[face] == v) return;
                bi.stickers[face] = v;
                break;
            default: return;
        }
        RefreshDecor();
    }

    /// <summary>這一欄（x, z）最上面那個零件的上一格；整欄空的回傳 0。</summary>
    int TopOf(int x, int z)
    {
        int top = 0;
        foreach (var c in occ.Keys) if (c.x == x && c.z == z && c.y + 1 > top) top = c.y + 1;
        return top;
    }

    void EnsurePadCursor()
    {
        if (padRoot != null) { if (!padRoot.gameObject.activeSelf) padRoot.gameObject.SetActive(true); return; }
        padRoot = new GameObject("PadCursor").transform;
        padMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        padEdges = new Transform[12];
        for (int i = 0; i < 13; i++)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(g.GetComponent<Collider>());   // 不能擋到滑鼠射線
            g.layer = 2;   // Ignore Raycast
            g.GetComponent<Renderer>().sharedMaterial = padMat;
            g.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            g.transform.SetParent(padRoot, false);
            if (i < 12) padEdges[i] = g.transform; else padDrop = g.transform;
        }
    }

    void HidePadCursor()
    {
        if (padRoot != null && padRoot.gameObject.activeSelf) padRoot.gameObject.SetActive(false);
    }

    void ShowPadBox(Vector3Int a, Vector3Int s, Color col)
    {
        // 閃一下比較好找
        float k = 0.75f + 0.25f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 6f));
        padMat.SetColor("_BaseColor", col * k);
        // 跟 CenterOf 一樣：格子座標直接 × 格子大小就是世界座標
        Vector3 mn = new Vector3(a.x, a.y, a.z) * cellSize;
        Vector3 mx = new Vector3(a.x + s.x, a.y + s.y, a.z + s.z) * cellSize;
        Vector3 c = (mn + mx) * 0.5f, d = mx - mn;
        float t = cellSize * 0.07f;
        int i = 0;
        foreach (float y in new[] { mn.y, mx.y }) foreach (float z in new[] { mn.z, mx.z }) Edge(i++, new Vector3(c.x, y, z), new Vector3(d.x + t, t, t));
        foreach (float x in new[] { mn.x, mx.x }) foreach (float z in new[] { mn.z, mx.z }) Edge(i++, new Vector3(x, c.y, z), new Vector3(t, d.y + t, t));
        foreach (float x in new[] { mn.x, mx.x }) foreach (float y in new[] { mn.y, mx.y }) Edge(i++, new Vector3(x, y, c.z), new Vector3(t, t, d.z + t));
        // 往下的細線：看得出游標離地多高
        float ground = 0f;
        float h = Mathf.Max(0f, mn.y - ground);
        padDrop.gameObject.SetActive(h > 0.01f);
        padDrop.position = new Vector3(c.x, ground + h * 0.5f, c.z);
        padDrop.localScale = new Vector3(t * 0.6f, h, t * 0.6f);
    }

    void Edge(int i, Vector3 pos, Vector3 scale)
    {
        padEdges[i].position = pos;
        padEdges[i].localScale = scale;
    }

    // ───────────────────────── 試駕 ─────────────────────────

    void ToggleTestDrive()
    {
        if (!testDriving)
        {
            if (blocks.Count == 0) { hint = "先放一些方塊"; return; }
            VehicleStats st = CurrentStats();
            if (st.Overloaded) { hint = OverloadMessage(st); return; }

            savedLayout.Clear();
            savedRot.Clear();
            foreach (var kv in blocks)
            {
                savedLayout.Add(new KeyValuePair<Vector3Int, PartDef>(kv.Key, kv.Value.GetComponent<BlockInfo>().def));
                savedRot[kv.Key] = kv.Value.GetComponent<BlockInfo>().rot;
            }

            driver = vehicleRoot.gameObject.AddComponent<VehicleDriver>();
            EquipmentCatalog.ApplyToDriver(driver, equip);
            if (!driver.Build(blocks))
            {
                hint = driver.Error;
                Destroy(driver);
                driver = null;
                return;
            }
            hint = "";
            playerInput = vehicleRoot.gameObject.AddComponent<PlayerVehicleInput>();
            if (orbit != null) orbit.followTarget = driver.CenterTransform;
            ghost.SetActive(false);
            testDriving = true;
        }
        else
        {
            if (driver != null) Destroy(driver);
            driver = null;
            if (playerInput != null) Destroy(playerInput);
            playerInput = null;
            if (orbit != null) orbit.followTarget = null;

            // 把車砍掉，照存好的配置重新擺回格子上
            ClearAll();
            foreach (var item in savedLayout)
            {
                Quaternion r;
                PlaceBlock(item.Key, item.Value, savedRot.TryGetValue(item.Key, out r) ? r : Quaternion.identity);
            }
            testDriving = false;
            RefreshDecor();
        }
    }

    // ───────────────────────── 存檔 / 讀檔 ─────────────────────────

    void SaveCar()
    {
        if (blocks.Count == 0) { hint = "沒有方塊可以存"; return; }

        var bp = new CarBlueprint { name = carName, equip = equip.Clone() };
        foreach (var kv in blocks)
        {
            PartDef d = kv.Value.GetComponent<BlockInfo>().def;
            bp.blocks.Add(BlueprintBlock.From(kv.Key, kv.Value.GetComponent<BlockInfo>()));
        }
        string path = CarLibrary.Save(bp);
        hint = "已存檔：" + bp.name;
        Debug.Log("車輛存檔位置：" + path);
    }

    void LoadCar()
    {
        CarBlueprint bp = CarLibrary.Load(carName);
        if (bp == null) { hint = "找不到：" + carName; return; }

        ClearAll();
        equip = bp.equip != null ? bp.equip.Clone() : new Equipment();
        int n = 0, skipped = 0;
        foreach (var b in bp.blocks)
        {
            PartDef def = CarLibrary.FindPart(b.part);
            if (def == null) { skipped++; continue; }
            PlaceBlock(new Vector3Int(b.x, b.y, b.z), def, b.Rotation, b);
            n++;
        }
        hint = "已載入：" + bp.name + "（" + n + " 個方塊" + (skipped > 0 ? "，" + skipped + " 個舊零件略過" : "") + "）";
    }

    /// <summary>整台車清空（零件、車漆、貼紙、配備都回到預設），接新委託時用。</summary>
    public void ResetCar()
    {
        ClearCar();
        ResetEpoch++;
    }

    /// <summary>整台車清空，但不清上一步紀錄（玩家按 E 重置車庫用，可以 Ctrl+Z 還原）。</summary>
    public void ClearCar()
    {
        if (testDriving) ToggleTestDrive();
        ClearAll();
        equip = new Equipment();
        tirePicked = false;
        hint = "";
    }

    void ClearAll()
    {
        ChangeVersion++;
        foreach (var b in new List<GameObject>(blocks.Values)) Destroy(b);
        blocks.Clear();
        cells.Clear();
        occ.Clear();
    }

    // ───────────────────────── 方塊 ─────────────────────────

    void Select(int index)
    {
        var def = PartCatalog.All[index];
        if (!PlayerProgress.IsUnlocked(def))
        {
            // 鎖住的零件：點數夠就直接解鎖
            if (PlayerProgress.TryUnlock(def)) hint = "已解鎖：" + def.displayName + "（剩 " + PlayerProgress.Points + " 點）";
            else { hint = def.displayName + " 需要 " + def.unlockCost + " 點，目前 " + PlayerProgress.Points + " 點"; return; }
        }
        selected = index;
        // 轉向的按鍵寫在右下的操作指南（Q／手把 Y）
        RebuildGhost();
    }

    void RebuildGhost()
    {
        if (ghost != null) Destroy(ghost);
        var gd = PartCatalog.All[selected];
        ghostSize = gd.FootprintFor(CurrentRot());
        ghost = PartFactory.Create(gd, cellSize, ghostSize);
        ghost.name = "Ghost";
        foreach (var c in ghost.GetComponentsInChildren<Collider>()) c.enabled = false;
        // 預覽：半透明（還沒放下去）。有美術模型：保留模型本來的顏色；方塊才用淡一點的零件顏色
        var gpv = ghost.GetComponent<PartVisual>();
        bool isModel = gpv != null && gpv.IsModel;
        foreach (var r in ghost.GetComponentsInChildren<Renderer>())
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var mats = r.sharedMaterials;
            var cols = new Color[mats.Length];
            for (int k = 0; k < mats.Length; k++) cols[k] = PartVisual.GetColor(r, k);
            for (int k = 0; k < mats.Length; k++) mats[k] = GhostMat(mats[k]);
            r.sharedMaterials = mats;
            for (int k = 0; k < mats.Length; k++)
            {
                Color c = isModel ? cols[k] : Color.Lerp(PartCatalog.All[selected].color, Color.white, 0.45f);
                c.a = GhostAlpha;
                PartVisual.SetColor(r, k, c);
            }
        }
        if (gpv != null) gpv.Capture(gpv.IsModel);   // 記下預覽顏色，紅框染紅後才還原得回來
        ghost.SetActive(false);
    }

    // ───── 預覽零件的半透明材質（每種原本的材質只複製一次）─────
    const float GhostAlpha = 0.45f;
    static readonly Dictionary<Material, Material> ghostMats = new Dictionary<Material, Material>();

    static Material GhostMat(Material src)
    {
        if (src == null) return null;
        Material m;
        if (ghostMats.TryGetValue(src, out m) && m != null) return m;
        m = new Material(src) { name = src.name + " (Ghost)" };
        // URP Lit／Unlit 改成半透明
        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
        if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.DisableKeyword("_ALPHATEST_ON");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        ghostMats[src] = m;
        return m;
    }

    void PlaceBlock(Vector3Int cell, PartDef def, Quaternion rot, BlueprintBlock look = null)
    {
        if (!def.rotatable) rot = Quaternion.identity;
        Vector3Int size = def.FootprintFor(rot);
        foreach (var c in PartDef.Cells(cell, size))
            if (occ.ContainsKey(c))
            {
                // 重疊就不放（讀到壞掉的藍圖；或舊存檔的座椅改成 2×4×2 後擠不下）
                Debug.LogWarning("[藍圖] " + def.displayName + " 在 " + cell + " 跟其他零件重疊，略過（舊車的座椅變大了，要重新擺）");
                return;
            }
        GameObject b = PartFactory.Create(def, cellSize, size);
        b.transform.SetParent(vehicleRoot);
        b.transform.position = CenterOf(cell, size);
        b.transform.localRotation = Quaternion.identity;
        b.GetComponent<BlockInfo>().rot = rot;
        if (look != null && def.IsBodyLike) b.GetComponent<BlockInfo>().SetLook(look);   // 讀藍圖：這一塊的材質、車漆、貼紙
        b.name = def.displayName + " " + cell.x + "," + cell.y + "," + cell.z;
        blocks[cell] = b;
        cells[b] = cell;
        foreach (var c in PartDef.Cells(cell, size)) occ[c] = b;
        RefreshDecor();
    }

    void RemoveBlock(Vector3Int cell)
    {
        GameObject b;
        if (!blocks.TryGetValue(cell, out b)) return;
        blocks.Remove(cell);
        cells.Remove(b);
        foreach (var c in PartDef.Cells(cell, b.GetComponent<BlockInfo>().size)) occ.Remove(c);
        Destroy(b);
        RefreshDecor();
    }

    /// <summary>現在格子上的底盤（沒有回傳 null）。</summary>
    public ChassisDef CurrentChassis
    {
        get
        {
            foreach (var kv in blocks)
            {
                var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
                if (bi != null && bi.def != null && bi.def.chassisId != null) return ChassisCatalog.Find(bi.def.chassisId);
            }
            return null;
        }
    }

    /// <summary>
    /// 換底盤：拿掉舊底盤和所有輪子、跟新底盤／輪子位置重疊的零件，再放新底盤和四個輪子。
    /// 車身（主體、薄板……）只要沒擋到就留著，換底盤不用整台重蓋。
    /// </summary>
    public void PlaceChassis(ChassisDef c)
    {
        if (c == null || testDriving) return;
        var old = new List<Vector3Int>();
        foreach (var kv in blocks)
        {
            var d = kv.Value.GetComponent<BlockInfo>().def;
            if (d.type == PartType.Chassis || d.IsWheel) old.Add(kv.Key);
        }
        var keepTire = CurrentTire;   // 換過輪胎就沿用，沒換過用底盤預設的
        foreach (var a in old) RemoveBlock(a);

        var spots = new List<KeyValuePair<Vector3Int, PartDef>> { new KeyValuePair<Vector3Int, PartDef>(c.Anchor, c.Part) };
        var tire = keepTire ?? TireCatalog.Find(c.defaultTire) ?? TireCatalog.Find(TireCatalog.Default);
        var wd = tire.Part;
        foreach (var w in c.WheelAnchors()) spots.Add(new KeyValuePair<Vector3Int, PartDef>(w, wd));
        foreach (var sp in spots)
            foreach (var cell in PartDef.Cells(sp.Key, sp.Value.Footprint))
            {
                GameObject g;
                if (occ.TryGetValue(cell, out g) && g != null) RemoveBlock(cells[g]);
            }
        foreach (var sp in spots) PlaceBlock(sp.Key, sp.Value, Quaternion.identity);
        hint = c.name + "底盤（" + c.drive + "）：從上面開始蓋車身";
    }

    bool tirePicked;   // 玩家自己選過輪胎（換底盤時沿用）

    /// <summary>現在車上的輪胎（玩家沒選過、或沒有輪子 → null）。</summary>
    public TireDef CurrentTire
    {
        get
        {
            if (!tirePicked) return null;
            foreach (var kv in blocks)
            {
                var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
                if (bi != null && bi.def != null && bi.def.IsWheel) return TireCatalog.Of(bi.def);
            }
            return null;
        }
    }

    /// <summary>車上第一顆輪子的輪胎種類（顯示用，沒輪子 → null）。</summary>
    public TireDef ShownTire
    {
        get
        {
            foreach (var kv in blocks)
            {
                var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
                if (bi != null && bi.def != null && bi.def.IsWheel) return TireCatalog.Of(bi.def);
            }
            return null;
        }
    }

    /// <summary>換輪胎：車上所有輪子一起換成這一種（位置不變）。</summary>
    public bool SetTires(TireDef t)
    {
        if (t == null || testDriving) return false;
        var wheels = new List<Vector3Int>();
        foreach (var kv in blocks)
            if (kv.Value.GetComponent<BlockInfo>().def.IsWheel) wheels.Add(kv.Key);
        if (wheels.Count == 0) { hint = "車上還沒有輪子：先在「車體 → 主體」選一個底盤"; return false; }
        float tdelta = 0f;
        foreach (var a in wheels) tdelta += t.Part.load - blocks[a].GetComponent<BlockInfo>().def.load;
        if (!LoadFits(tdelta)) { hint = LoadShortMessage(); return false; }
        foreach (var a in wheels) RemoveBlock(a);
        foreach (var a in wheels) PlaceBlock(a, t.Part, Quaternion.identity);
        tirePicked = true;
        hint = "換成" + t.name + "：" + t.effect;
        return true;
    }

    Vector3Int WorldToCell(Vector3 p) { return new Vector3Int(Mathf.FloorToInt(p.x / cellSize), Mathf.FloorToInt(p.y / cellSize), Mathf.FloorToInt(p.z / cellSize)); }
    Vector3 CenterOf(Vector3Int anchor, Vector3Int size) { return (new Vector3(anchor.x, anchor.y, anchor.z) + new Vector3(size.x, size.y, size.z) * 0.5f) * cellSize; }

    Vector3 CellToWorld(Vector3Int c) { return (new Vector3(c.x, c.y, c.z) + Vector3.one * 0.5f) * cellSize; }

    int CountOf(PartType t)
    {
        int n = 0;
        foreach (var b in blocks.Values) if (b.GetComponent<BlockInfo>().def.type == t) n++;
        return n;
    }

    VehicleStats CurrentStats()
    {
        var defs = new List<PartDef>();
        foreach (var b in blocks.Values) defs.Add(b.GetComponent<BlockInfo>().def);
        defs.AddRange(EquipmentCatalog.Defs(equip));   // 固定配件也算性能、負荷
        defs.AddRange(EquipmentCatalog.MatDefs(blocks));   // 材質：每一塊自己的（負荷上限倍率、速度／穩定／舒適照比例）
        return VehicleStats.From(defs);
    }

    VehicleProfile CurrentProfile()
    {
        var list = new List<VehicleProfile.Part>();
        foreach (var kv in blocks) { var bi = kv.Value.GetComponent<BlockInfo>(); list.Add(new VehicleProfile.Part(kv.Key, bi.def, bi.size)); }
        return VehicleProfile.From(list, VehicleProfile.CityCellSize, equip);   // 顯示開到城市後的實際尺寸
    }

    // ───────────────────────── 介面 ─────────────────────────

    // 零件清單：圖示格子（3 欄）。圖示在 Assets/CarGearImage，對照表是 Resources/PartIconSet。
    // 鎖住的零件：圖示變暗＋紅字「[鎖] N 點」；選中的：綠框。
    const int GridCols = 3;
    const float CellH = 86f;
    GUIStyle cellStyle, nameStyle, keyStyle, lockStyle;

    float DrawPartGrid(float x, float y, float w)
    {
        if (cellStyle == null)
        {
            cellStyle = new GUIStyle(GUI.skin.button);
            nameStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Overflow };
            nameStyle.normal.textColor = Color.white;
            keyStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.UpperLeft };
            keyStyle.normal.textColor = new Color(1f, 1f, 1f, 0.55f);
            lockStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Overflow };
            lockStyle.normal.textColor = new Color(0.92f, 0.32f, 0.30f);
        }

        float cw = (w - Gap * (GridCols - 1)) / GridCols;
        Color oldBg = GUI.backgroundColor, oldCol = GUI.color;
        int n = PartCatalog.All.Length;
        for (int i = 0; i < n; i++)
        {
            var d = PartCatalog.All[i];
            bool unlocked = PlayerProgress.IsUnlocked(d);
            int col = i % GridCols, row = i / GridCols;
            Rect cell = new Rect(x + col * (cw + Gap), y + row * (CellH + Gap), cw, CellH);

            // 底（也負責點擊和滑鼠提示）
            GUI.backgroundColor = i == selected ? new Color(0.45f, 1f, 0.5f) : unlocked ? new Color(0.85f, 0.85f, 0.9f) : new Color(0.45f, 0.45f, 0.5f);
            if (GUI.Button(cell, new GUIContent("", d.description), cellStyle)) Select(i);
            GUI.backgroundColor = oldBg;

            // 圖示
            Rect iconR = new Rect(cell.x + 6f, cell.y + 4f, cell.width - 12f, CellH - 26f);
            Texture2D tex = PartIconSet.Get(d.type);
            if (tex != null)
            {
                GUI.color = unlocked ? Color.white : new Color(0.38f, 0.38f, 0.42f, 0.9f);
                GUI.DrawTexture(iconR, tex, ScaleMode.ScaleToFit, true);
                GUI.color = oldCol;
            }

            // 快捷鍵、名稱
            string key = i < 9 ? (i + 1).ToString() : i == 9 ? "0" : "";
            if (key.Length > 0) GUI.Label(new Rect(cell.x + 4f, cell.y + 2f, 20f, 16f), key, keyStyle);
            GUI.Label(new Rect(cell.x, cell.yMax - 22f, cell.width, 20f), d.displayName, nameStyle);

            // 鎖住：紅字點數壓在圖示下半
            if (!unlocked)
                GUI.Label(new Rect(cell.x, iconR.center.y - 2f, cell.width, 20f), "[鎖] " + d.unlockCost + " 點", lockStyle);

            // 選中：綠色外框
            if (i == selected)
            {
                GUI.color = new Color(0.4f, 1f, 0.45f);
                float b = 2f;
                GUI.DrawTexture(new Rect(cell.x, cell.y, cell.width, b), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cell.x, cell.yMax - b, cell.width, b), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cell.x, cell.y, b, cell.height), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cell.xMax - b, cell.y, b, cell.height), Texture2D.whiteTexture);
                GUI.color = oldCol;
            }
        }
        int rows = (n + GridCols - 1) / GridCols;
        return y + rows * (CellH + Gap) + 2f;
    }

    void OnGUI()
    {
        if (!drawPanel) { panelRect = new Rect(); return; }   // 車廠：介面交給 AssemblyHud
        var btn = new GUIStyle(GUI.skin.button) { fontSize = 15, alignment = TextAnchor.MiddleLeft };
        var lbl = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = true };
        lbl.normal.textColor = Color.white;
        var head = new GUIStyle(lbl) { fontSize = 15, fontStyle = FontStyle.Bold };
        var field = new GUIStyle(GUI.skin.textField) { fontSize = 15 };
        var warn = new GUIStyle(lbl); warn.normal.textColor = new Color(1f, 0.55f, 0.45f);
        var good = new GUIStyle(lbl); good.normal.textColor = new Color(0.55f, 1f, 0.6f);

        float sc = Mathf.Clamp((Screen.height - 20f) / Mathf.Max(100f, panelHeight), 0.5f, 1f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1f));

        if (testDriving)
        {
            GUI.Box(new Rect(10, 10, PanelW, 60), "");
            if (GUI.Button(new Rect(20, 20, PanelW - 20, 32), "T  回到組裝", btn))
                ToggleTestDrive();
            return;
        }

        GUI.Box(new Rect(10, 10, PanelW, panelHeight - 10f), "");
        float x = 20f, w = PanelW - 20f, y = 18f;

        GUI.Label(new Rect(x, y, w, 22), "零件　　　點數 " + PlayerProgress.Points, head); y += 24f;
        y = DrawPartGrid(x, y, w);
        // 滑鼠停在零件上：顯示說明
        string tip = GUI.tooltip;
        GUI.Label(new Rect(x, y, w, 52), string.IsNullOrEmpty(tip) ? PartCatalog.All[selected].description : tip, lbl);
        y += 54f;

        // 重量、負荷（零件「用掉」負荷，只有主體「提供」負荷上限）
        VehicleStats st = CurrentStats();
        var prof = CurrentProfile();
        GUI.Label(new Rect(x, y, w, 20), "方塊 " + blocks.Count + "　重量 " + prof.mass.ToString("0.0"), lbl); y += 20f;
        GUI.Label(new Rect(x, y, w, 20), "負荷 已用 " + st.load.ToString("0.#") + " / 上限 " + st.loadCapacity.ToString("0.#") + (st.Overloaded ? "（超載）" : ""), st.Overloaded ? warn : lbl); y += 20f;
        int lim = bodyLimit != null ? bodyLimit() : 0;
        if (lim > 0)
        {
            int bodies = CountOf(PartType.Body);
            GUI.Label(new Rect(x, y, w, 20), "主體 " + bodies + " / " + lim + " 格（每格 +1 上限）", bodies >= lim ? warn : lbl); y += 20f;
        }
        y += 4f;

        // 物理參數（取捨）
        GUI.Label(new Rect(x, y, w, 20), "物理參數（城市裡的實際尺寸）", head); y += 22f;
        if (prof.wheels > 0)
        {
            var tipStyle = prof.TipRatio < 1.5f ? warn : lbl;
            GUI.Label(new Rect(x, y, w, 20), "重心 " + prof.comHeight.ToString("0.00") + " m　輪距 " + prof.trackWidth.ToString("0.0") + " m", lbl); y += 20f;
            GUI.Label(new Rect(x, y, w, 20), "側翻穩定比 " + prof.TipRatio.ToString("0.0") + (prof.TipRatio < 1.5f ? "（容易翻！）" : ""), tipStyle); y += 20f;
        }
        else { GUI.Label(new Rect(x, y, w, 20), "還沒有輪胎", warn); y += 20f; }
        GUI.Label(new Rect(x, y, w, 20), "受風面積 " + prof.windArea.ToString("0.0") + " m²（中心高 " + prof.windCenterHeight.ToString("0.0") + " m）", prof.windArea > 3f ? warn : lbl); y += 20f;
        GUI.Label(new Rect(x, y, w, 20), "避震 " + Mathf.RoundToInt(prof.suspension) + "　顛簸傳進車內 " + Mathf.RoundToInt(prof.GScale * 100f) + "%", lbl); y += 20f;
        GUI.Label(new Rect(x, y, w, 20), "遮雨：座位 " + prof.coveredSeats + "/" + prof.seats + "　貨物 " + prof.coveredCargo + "/" + prof.cargoSlots, lbl); y += 20f;
        GUI.Label(new Rect(x, y, w, 20), "固定網：貨物 " + prof.securedCargo + "/" + prof.cargoSlots, lbl); y += 24f;

        // 委託需求
        var c = TestDriveSession.CurrentCommission;
        if (c != null)
        {
            GUI.Label(new Rect(x, y, w, 20), "委託：" + c.client, head); y += 22f;
            bool seatsOk = prof.seats >= c.passengers.Count, cargoOk = prof.cargoSlots >= c.cargo.Count;
            GUI.Label(new Rect(x, y, w, 20), "座椅 " + prof.seats + " / 需要 " + c.passengers.Count, seatsOk ? good : warn); y += 20f;
            GUI.Label(new Rect(x, y, w, 20), "載物籃 " + prof.cargoSlots + " / 需要 " + c.cargo.Count, cargoOk ? good : warn); y += 20f;
            var hz = new List<string>();
            foreach (var h in c.hazards) hz.Add(Commission.HazardName(h.kind));
            GUI.Label(new Rect(x, y, w, 40), "路況：" + string.Join("、", hz), lbl); y += 42f;
        }
        else { GUI.Label(new Rect(x, y, w, 20), "（自由試駕，沒有接委託）", lbl); y += 24f; }

        if (GUI.Button(new Rect(x, y, w, 30), "T  車廠內試駕", btn)) { ToggleTestDrive(); return; }
        y += 34f;
        carName = GUI.TextField(new Rect(x, y, w, 26), carName, 24, field); y += 30f;
        float half = (w - 4) / 2f;
        if (GUI.Button(new Rect(x, y, half, 30), "存檔", btn)) SaveCar();
        if (GUI.Button(new Rect(x + half + 4, y, half, 30), "讀檔", btn)) LoadCar();
        y += 34f;
        GUI.Label(new Rect(x, y, w, 60), hint, lbl);
        y += 62f;

        panelHeight = y + 10f;
        panelRect = new Rect(10 * sc, 10 * sc, PanelW * sc, y * sc);   // 螢幕座標（滑鼠判斷用）
    }
}
