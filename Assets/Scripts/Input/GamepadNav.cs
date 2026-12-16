using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 手把操作選單：十字鍵／左搖桿在按鈕之間跳、A 確定、B 返回（uGUI 內建的 Navigation／Submit／Cancel），
/// 這裡負責：
/// - 判斷現在是手把還是鍵鼠在玩（一動滑鼠或鍵盤就換回鍵鼠，選取框消失、系統游標出現）。
/// - 手把模式下一定有一顆按鈕被選到（畫面換了、按鈕被藏起來就自動選新的一顆），並畫亮黃色選取框。
/// - 開車中、車廠拼裝（格子游標）時不選任何按鈕，免得 A／搖桿同時按到選單。
/// 遊戲一開始自動建立，跨場景保留，不用放進場景。
/// </summary>
public class GamepadNav : MonoBehaviour
{
    public static GamepadNav Instance { get; private set; }

    /// <summary>最後一次操作是不是手把（畫面上顯示手把按鍵圖示）。</summary>
    public static bool PadMode { get; private set; }
    /// <summary>最後一次操作是不是「用鍵盤操作游標／選單」（WASD、方向鍵、Z、C、Enter）。</summary>
    public static bool KeyMode { get; private set; }
    /// <summary>手把或鍵盤在操作：車廠用格子游標、選單用選取（不是滑鼠）。</summary>
    public static bool CursorMode => PadMode || KeyMode;

    /// <summary>車廠拼裝中（格子游標）：AssemblyHud 每格呼叫 MarkBuildMode()。</summary>
    public static bool BuildMode => Time.frameCount - buildFrame <= 1;
    static int buildFrame = -10;
    public static void MarkBuildMode() { buildFrame = Time.frameCount; }

    /// <summary>車廠拼裝時十字鍵選到的格子（畫選取框用；AssemblyHud 設定）。</summary>
    public static RectTransform BuildFocus;

    /// <summary>現在是選單畫面（不是在開車、也不是車廠拼裝）。</summary>
    public static bool MenuContext => !BuildMode && PlayerVehicleInput.ActiveCount == 0;

    /// <summary>手把現在在操作選單（選到的按鈕是亮綠底）。</summary>
    public static bool UiActive => CursorMode && MenuContext;

    /// <summary>指定下一個要選的按鈕（例如打開車廠選單時，先選目前的零件格子）。</summary>
    public static void Focus(GameObject go)
    {
        if (go == null) return;
        pending = go;
    }
    static GameObject pending;

    RectTransform frame;
    PadPrompts prompts, mousePrompts;
    bool anyButton;
    float nextScan;
    Image[] bars;
    Canvas canvas;
    bool hidCursor;
    GameObject lastSel;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Instance != null) return;
        var go = new GameObject("GamepadNav");
        DontDestroyOnLoad(go);
        go.AddComponent<GamepadNav>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        BuildFrame();
        // 右下：選單的按鍵提示（A 確定、B 返回）
        var pc = UiKit.NewCanvas("GamepadPromptCanvas", 30990);
        pc.transform.SetParent(transform, false);
        pc.GetComponent<GraphicRaycaster>().enabled = false;
        // 直的一排（右下角往上疊），才不會突出去蓋到訂單面板
        prompts = new PadPrompts(pc.transform, "MenuPrompts", 36f, 1f, true, true);
        prompts.root.anchorMin = prompts.root.anchorMax = new Vector2(1f, 0f);
        prompts.root.sizeDelta = Vector2.zero;
        prompts.root.anchoredPosition = new Vector2(-40f, 40f);
        prompts.Set(new List<PadPrompts.Item> {   // 直排：第一項在最下面
            new PadPrompts.Item("確定", PadBtn.A), new PadPrompts.Item("返回", PadBtn.B), new PadPrompts.Item("選擇", PadBtn.Dpad) });   // 直排：第一項在最下面
        // 同一個位置：鍵鼠模式顯示滑鼠的（左鍵確定、右鍵返回）
        mousePrompts = new PadPrompts(pc.transform, "MousePrompts", 36f, 1f, false, true);
        mousePrompts.root.anchorMin = mousePrompts.root.anchorMax = new Vector2(1f, 0f);
        mousePrompts.root.sizeDelta = Vector2.zero;
        mousePrompts.root.anchoredPosition = new Vector2(-40f, 40f);
        mousePrompts.Set(new List<PadPrompts.Item> {
            new PadPrompts.Item("確定", new[] { "Space" }), new PadPrompts.Item("返回", new[] { "Esc" }), new PadPrompts.Item("選擇", PadBtn.Arrows) });
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void Update()
    {
        DetectDevice();

        var es = EventSystem.current;
        bool ui = UiActive && es != null;

        // 右下的「確定／返回」提示：選單畫面、畫面上有按鈕時才出現
        if (Time.unscaledTime >= nextScan) { nextScan = Time.unscaledTime + 0.25f; anyButton = PickDefault() != null; }
        bool showPrompts = MenuContext && anyButton;
        if (prompts.root.gameObject.activeSelf != showPrompts) prompts.root.gameObject.SetActive(showPrompts);
        if (mousePrompts.root.gameObject.activeSelf) mousePrompts.root.gameObject.SetActive(false);   // 鍵鼠不顯示選單提示：只有用手把時才出現（prompts 是 padOnly，自己會跟著手把模式切換）
        ShowFrame(null);   // 不畫框了：選到的按鈕直接變亮綠底（UiKit.SetButtonColor 的 selectedColor）

        if (!ui)
        {
            // 手把在開車／拼裝、或是用滑鼠：不留選取（A、搖桿不會按到選單；滑鼠點過的按鈕也不會一直綠著）
            if (es != null && es.currentSelectedGameObject != null && !IsTextInput(es.currentSelectedGameObject))
                es.SetSelectedGameObject(null);
            return;
        }

        var sel = es.currentSelectedGameObject;
        if (pending != null && Usable(pending)) { es.SetSelectedGameObject(pending); sel = pending; }
        pending = null;
        if (!Usable(sel))
        {
            sel = PickDefault();
            es.SetSelectedGameObject(sel);
        }
        // 空白鍵＝確定（uGUI 內建的 Submit 只有 Enter／手把 A）
        var kbd = Keyboard.current;
        if (sel != null && kbd != null && kbd.spaceKey.wasPressedThisFrame && !BuildMode)
        {
            var btn = sel.GetComponent<Button>();
            if (btn != null && btn.IsInteractable()) btn.onClick.Invoke();
        }
    }

    // ───────── 手把／鍵鼠 切換 ─────────

    void DetectDevice()
    {
        var gp = Gamepad.current;
        var m = Mouse.current;
        var kb = Keyboard.current;
        bool mouseUsed = m != null && (m.delta.ReadValue().sqrMagnitude > 4f || m.leftButton.wasPressedThisFrame
                                     || m.rightButton.wasPressedThisFrame || m.scroll.ReadValue().sqrMagnitude > 0f);
        bool keyNav = GameInput.KeyNavTouched;                       // WASD、方向鍵、Z、C、Enter
        bool keyOther = kb != null && kb.anyKey.wasPressedThisFrame && !keyNav;

        if (gp != null && PadTouched(gp)) { PadMode = true; KeyMode = false; }
        else if (keyNav) { KeyMode = true; PadMode = false; }      // 用鍵盤操作游標／選單
        else if (mouseUsed) { KeyMode = false; PadMode = false; }  // 換回滑鼠
        else if (keyOther && PadMode) PadMode = false;              // 手把模式下按了別的鍵：提示換成鍵鼠的

        // 手把／鍵盤操作時藏系統游標
        // 每一格都設一次：別的東西（編輯器、切視窗）把游標叫出來時也會再藏回去
        bool hide = CursorMode;
        if (hide) { if (Cursor.visible) Cursor.visible = false; hidCursor = true; }
        else if (hidCursor) { Cursor.visible = true; hidCursor = false; }
    }

    static bool PadTouched(Gamepad gp)
    {
        if (GameInput.Dead(gp.leftStick.ReadValue()) != Vector2.zero) return true;
        if (GameInput.Dead(gp.rightStick.ReadValue()) != Vector2.zero) return true;
        if (gp.leftTrigger.ReadValue() > 0.3f || gp.rightTrigger.ReadValue() > 0.3f) return true;
        foreach (var c in gp.allControls)
        {
            var b = c as UnityEngine.InputSystem.Controls.ButtonControl;
            if (b != null && b.wasPressedThisFrame) return true;
        }
        return false;
    }

    // ───────── 選哪一顆 ─────────

    static bool IsTextInput(GameObject g)
    {
        if (g.GetComponent<InputField>() != null) return true;
        foreach (var c in g.GetComponents<Component>())
            if (c != null && c.GetType().Name == "TMP_InputField") return true;
        return false;
    }

    static bool Usable(GameObject g)
    {
        if (g == null || !g.activeInHierarchy) return false;
        var s = g.GetComponent<Selectable>();
        if (s == null || !s.IsInteractable() || !s.enabled) return false;
        var c = g.GetComponentInParent<Canvas>();
        if (c == null || !c.enabled || !c.rootCanvas.enabled) return false;
        // 被 CanvasGroup 藏起來（透明或不能點）
        foreach (var cg in g.GetComponentsInParent<CanvasGroup>())
        {
            if (!cg.interactable || cg.alpha <= 0.01f) return false;
            if (cg.ignoreParentGroups) break;
        }
        var r = ScreenRect((RectTransform)g.transform);
        return r.width > 2f && r.height > 2f && r.xMax > 0f && r.yMax > 0f && r.xMin < Screen.width && r.yMin < Screen.height;
    }

    /// <summary>沒有選到東西時：最上層畫布的「第一個」按鈕（最上面一排、最左邊那顆）。</summary>
    static GameObject PickDefault()
    {
        GameObject best = null;
        int bestOrder = int.MinValue; float bestY = float.MinValue, bestX = float.MaxValue;
        foreach (var s in Selectable.allSelectablesArray)
        {
            if (s == null || !Usable(s.gameObject)) continue;
            int order = s.GetComponentInParent<Canvas>().rootCanvas.sortingOrder;
            var r = ScreenRect((RectTransform)s.transform);
            float y = Mathf.Round(r.yMax / 24f);   // 差不多高的算同一排
            bool better = order > bestOrder
                || (order == bestOrder && (y > bestY || (y == bestY && r.xMin < bestX)));
            if (better) { best = s.gameObject; bestOrder = order; bestY = y; bestX = r.xMin; }
        }
        return best;
    }

    static readonly Vector3[] corners = new Vector3[4];
    public static Rect ScreenRect(RectTransform rt)
    {
        rt.GetWorldCorners(corners);
        var c = rt.GetComponentInParent<Canvas>();
        Camera cam = c != null && c.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? c.rootCanvas.worldCamera : null;
        Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
        Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }

    // ───────── 選取框：亮黃粗框＋黑墨線（漫畫風），會微微跳動 ─────────

    void BuildFrame()
    {
        var cgo = new GameObject("GamepadNavCanvas", typeof(Canvas));
        cgo.transform.SetParent(transform, false);
        canvas = cgo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 31000;

        frame = new GameObject("Frame", typeof(RectTransform)).GetComponent<RectTransform>();
        frame.SetParent(cgo.transform, false);
        frame.anchorMin = frame.anchorMax = Vector2.zero;
        frame.pivot = new Vector2(0.5f, 0.5f);
        var list = new List<Image>();
        // 外圈黑墨線、內圈亮黃（gap = 離按鈕多遠，thick = 粗細）
        AddBars(list, new Color(0.08f, 0.07f, 0.08f), 4f, 11f);
        AddBars(list, new Color(1f, 0.82f, 0.18f), 6f, 7f);
        bars = list.ToArray();
        frame.gameObject.SetActive(false);
    }

    void AddBars(List<Image> list, Color col, float gap, float thick)
    {
        float o = gap + thick;
        // 上、下、左、右
        Vector2[] aMin = { new Vector2(0, 1), new Vector2(0, 0), new Vector2(0, 0), new Vector2(1, 0) };
        Vector2[] aMax = { new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
        Vector2[] oMin = { new Vector2(-o, gap), new Vector2(-o, -o), new Vector2(-o, -o), new Vector2(gap, -o) };
        Vector2[] oMax = { new Vector2(o, o), new Vector2(o, -gap), new Vector2(-gap, o), new Vector2(o, o) };
        for (int i = 0; i < 4; i++)
        {
            var img = new GameObject("Bar", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            img.transform.SetParent(frame, false);
            img.color = col;
            img.raycastTarget = false;
            var r = img.rectTransform;
            r.anchorMin = aMin[i]; r.anchorMax = aMax[i];
            r.offsetMin = oMin[i]; r.offsetMax = oMax[i];
            list.Add(img);
        }
    }

    void ShowFrame(GameObject sel)
    {
        if (sel == null) { if (frame.gameObject.activeSelf) frame.gameObject.SetActive(false); lastSel = null; return; }
        if (!frame.gameObject.activeSelf) frame.gameObject.SetActive(true);
        var r = ScreenRect((RectTransform)sel.transform);
        float pulse = 1f + Mathf.Abs(Mathf.Sin(Time.unscaledTime * 5f)) * 0.03f;
        if (sel != lastSel) pulse = 1.08f;   // 換按鈕時彈一下
        lastSel = sel;
        frame.anchoredPosition = r.center;
        frame.sizeDelta = r.size * pulse;
        frame.SetAsLastSibling();
    }
}
