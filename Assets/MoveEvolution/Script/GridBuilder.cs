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
    /// <summary>外觀：車漆、貼紙（CarDecor 的編號），只影響樣子。</summary>
    public int paint, sticker;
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
    public void SetLook(int newPaint, int newSticker) { paint = newPaint; sticker = newSticker; RefreshDecor(); }
    void RefreshDecor() { if (!testDriving) CarDecor.Apply(blocks, paint, sticker, cellSize, equip); }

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

        bp = new CarBlueprint { name = string.IsNullOrWhiteSpace(carName) ? "MyCar" : carName, paint = paint, sticker = sticker, equip = equip.Clone() };
        foreach (var kv in blocks)
        {
            PartDef d = kv.Value.GetComponent<BlockInfo>().def;
            bp.blocks.Add(BlueprintBlock.From(kv.Key, d, kv.Value.GetComponent<BlockInfo>().rot));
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

    public void LoadBlueprint(CarBlueprint bp)
    {
        if (bp == null) return;
        bp.Upgrade();
        if (testDriving) ToggleTestDrive();
        ClearAll();
        paint = bp.paint; sticker = bp.sticker;
        equip = bp.equip != null ? bp.equip.Clone() : new Equipment();
        foreach (var b in bp.blocks)
        {
            PartDef def = CarLibrary.FindPart(b.part);
            if (def != null) PlaceBlock(new Vector3Int(b.x, b.y, b.z), def, b.Rotation);
        }
        // 藍圖裡的輪胎跟底盤預設的不一樣 → 當成玩家選過的（換底盤時沿用）
        var ch = CurrentChassis; var tr = ShownTire;
        tirePicked = tr != null && (ch == null || tr.id != ch.defaultTire);
    }

    // 被關掉時（例如車廠選單切到別的功能）把預覽方塊藏起來
    void OnDisable()
    {
        if (ghost != null) ghost.SetActive(false);
    }

    void Update()
    {
        var mouse = Mouse.current;
        var kb = Keyboard.current;
        if (mouse == null || cam == null) return;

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

        if (!typing && kb != null && kb.tKey.wasPressedThisFrame) ToggleTestDrive();
        if (testDriving) { ghost.SetActive(false); return; }

        // 數字鍵 1~9、0 切換零件（前 10 個）
        if (!typing && kb != null)
            for (int i = 0; i < Mathf.Min(10, PartCatalog.All.Length); i++)
                if (kb[i < 9 ? Key.Digit1 + i : Key.Digit0].wasPressedThisFrame) Select(i);

        // Q 垂直轉、E 水平轉（只有車身零件：薄板、長條、小方塊）
        if (!typing && kb != null && PartCatalog.All[selected].rotatable)
        {
            int before = slabAxis;
            if (kb.qKey.wasPressedThisFrame) slabAxis = slabAxis == 1 ? 2 : slabAxis == 2 ? 1 : 1;   // 垂直轉：平放 ↔ 前後立
            if (kb.eKey.wasPressedThisFrame) slabAxis = slabAxis == 0 ? 2 : slabAxis == 2 ? 0 : 0;   // 水平轉：前後立 ↔ 左右立
            if (slabAxis != before) RebuildGhost();
        }

        bool altHeld = kb != null && kb.leftAltKey.isPressed;
        if (overPanel || altHeld || typing) { ghost.SetActive(false); return; }

        Ray ray = cam.ScreenPointToRay(mp);
        RaycastHit hit;
        if (!Physics.Raycast(ray, out hit, 200f))
        {
            ghost.SetActive(false);
            return;
        }

        // 右鍵：刪除
        Vector3Int target;
        if (mouse.rightButton.wasPressedThisFrame && cells.TryGetValue(hit.collider.gameObject, out target))
        {
            RemoveBlock(target);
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
        if (mouse.leftButton.wasPressedThisFrame)
        {
            PartDef def = PartCatalog.All[selected];
            string blocked = null;
            if (placeCheck != null)
                foreach (var c in PartDef.Cells(anchor, size)) { blocked = placeCheck(c, def); if (blocked != null) break; }
            if (blocked != null)
                hint = blocked;
            else if (!PlayerProgress.IsUnlocked(def))
                hint = def.displayName + " 還沒解鎖（" + def.unlockCost + " 點）";
            else if (def.maxPerCar > 0 && CountOf(def.type) >= def.maxPerCar)
                hint = def.displayName + " 一台車最多 " + def.maxPerCar + " 個";
            else
            {
                PlaceBlock(anchor, def, CurrentRot());
                hint = "";
            }
        }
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

        var bp = new CarBlueprint { name = carName, paint = paint, sticker = sticker, equip = equip.Clone() };
        foreach (var kv in blocks)
        {
            PartDef d = kv.Value.GetComponent<BlockInfo>().def;
            bp.blocks.Add(BlueprintBlock.From(kv.Key, d, kv.Value.GetComponent<BlockInfo>().rot));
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
        paint = bp.paint; sticker = bp.sticker;
        equip = bp.equip != null ? bp.equip.Clone() : new Equipment();
        int n = 0, skipped = 0;
        foreach (var b in bp.blocks)
        {
            PartDef def = CarLibrary.FindPart(b.part);
            if (def == null) { skipped++; continue; }
            PlaceBlock(new Vector3Int(b.x, b.y, b.z), def, b.Rotation);
            n++;
        }
        hint = "已載入：" + bp.name + "（" + n + " 個方塊" + (skipped > 0 ? "，" + skipped + " 個舊零件略過" : "") + "）";
    }

    /// <summary>整台車清空（零件、車漆、貼紙、配備都回到預設），接新委託時用。</summary>
    public void ResetCar()
    {
        if (testDriving) ToggleTestDrive();
        ClearAll();
        paint = 0; sticker = 0;
        equip = new Equipment();
        tirePicked = false;
        hint = "";
    }

    void ClearAll()
    {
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
        if (def.rotatable) hint = def.displayName + "：Q／E 換方向（平放、直立）";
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
        // 有美術模型：預覽保留模型本來的顏色（跟放下去一樣）；方塊才用淡一點的零件顏色
        var gpv = ghost.GetComponent<PartVisual>();
        if (gpv == null || !gpv.IsModel)
            foreach (var r in ghost.GetComponentsInChildren<Renderer>())
                PartVisual.SetColor(r, Color.Lerp(PartCatalog.All[selected].color, Color.white, 0.45f));
        if (gpv != null) gpv.Capture(gpv.IsModel);   // 記下預覽顏色，紅框染紅後才還原得回來
        ghost.SetActive(false);
    }

    void PlaceBlock(Vector3Int cell, PartDef def, Quaternion rot)
    {
        if (!def.rotatable) rot = Quaternion.identity;
        Vector3Int size = def.FootprintFor(rot);
        foreach (var c in PartDef.Cells(cell, size)) if (occ.ContainsKey(c)) return;   // 重疊就不放（讀到壞掉的藍圖時）
        GameObject b = PartFactory.Create(def, cellSize, size);
        b.transform.SetParent(vehicleRoot);
        b.transform.position = CenterOf(cell, size);
        b.transform.localRotation = Quaternion.identity;
        b.GetComponent<BlockInfo>().rot = rot;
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
