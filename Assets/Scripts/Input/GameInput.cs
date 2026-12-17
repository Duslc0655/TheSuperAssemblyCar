using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 鍵鼠＋手把共用的按鍵查詢。所有「按了什麼」都從這裡問，新增手把對應只要改這一個檔案。
/// 配置原則（參考魔物獵人）：左手 = 選擇／切換（LB／RB 換分頁、十字鍵選項目、左搖桿移動），右手 = 動作（A／B／X／Y、RT）。
///
/// 手把（Xbox 名稱；PS：A=×、B=○、X=□、Y=△、LB/RB=L1/R1、LT/RT=L2/R2、View=Share/Create、Start=Options）
///   開車（城市實測、車廠試開）：RT 油門　LT 煞車／倒車（還在往前衝是煞車，停下來才倒車）　左搖桿 轉向
///             B 煞車　A 手煞車　右搖桿 視角　十字↑↓ 按住拉近拉遠　R3 鏡頭遠近（近／中／遠）
///   車廠拼裝：LB／RB 換分頁（車體／配件／配備）　十字←→ 選上一個／下一個　十字↑↓ 按住拉近拉遠
///             左搖桿 移動格子游標　LT／RT 游標下／上一層　右搖桿 視角
///             A 確定（放置／打開種類）　B 回上一層（零件 → 種類 → 離開組裝）
///             X 短按拆一塊、長按全拆這一類　Y 轉向（平放 → 前後立 → 左右立）
///             View 存檔・工具視窗（存檔 3 格、上一步、下一步、重置車庫）　Start 出發實測（GO）
///             R3 切換駕駛（玩家／NPC）　L3 面板 收起／預設／展開
///   選單（所有畫面）：十字鍵／左搖桿 移動、A 確定、B 返回（滑鼠：左鍵確定、右鍵返回）
///   城市：Y 重來　View 切換駕駛模式　Start 回車廠（出車廠過場時：跳過）　A 跳過失敗慢動作
/// </summary>
public static class GameInput
{
    public const float Deadzone = 0.18f;

    static Keyboard Kb => Keyboard.current;
    static Gamepad Pad => Gamepad.current;

    static bool K(Key k) { var kb = Kb; return kb != null && kb[k].isPressed; }
    static bool KDown(Key k) { var kb = Kb; return kb != null && kb[k].wasPressedThisFrame; }

    /// <summary>正在車名輸入框打字時，鍵盤快捷鍵都不算。</summary>
    static bool Typing => GUIUtility.keyboardControl != 0;

    /// <summary>Ctrl 按住中（Ctrl+Z／Ctrl+Y 時，Z、C 不算上下層）。</summary>
    public static bool CtrlHeld => K(Key.LeftCtrl) || K(Key.RightCtrl);

    public static float Dead(float v) => Mathf.Abs(v) < Deadzone ? 0f : Mathf.Sign(v) * (Mathf.Abs(v) - Deadzone) / (1f - Deadzone);
    public static Vector2 Dead(Vector2 v)
    {
        float m = v.magnitude;
        if (m < Deadzone) return Vector2.zero;
        return v / m * Mathf.Min(1f, (m - Deadzone) / (1f - Deadzone));
    }

    // ───────── 開車 ─────────

    public static float Throttle
    {
        get
        {
            float v = K(Key.W) || K(Key.UpArrow) ? 1f : 0f;
            var p = Pad; if (p != null) v = Mathf.Max(v, Dead(p.rightTrigger.ReadValue()));
            return v;
        }
    }

    /// <summary>倒車／減速（S、↓、LT）：還在往前衝時當煞車，停下來才倒車。</summary>
    public static float Reverse
    {
        get
        {
            float v = K(Key.S) || K(Key.DownArrow) ? 1f : 0f;
            var p = Pad; if (p != null) v = Mathf.Max(v, Dead(p.leftTrigger.ReadValue()));
            return v;
        }
    }

    public static float Steer
    {
        get
        {
            float v = (K(Key.D) || K(Key.RightArrow) ? 1f : 0f) - (K(Key.A) || K(Key.LeftArrow) ? 1f : 0f);
            var p = Pad;
            if (p != null)
            {
                float s = Dead(p.leftStick.x.ReadValue());
                if (Mathf.Abs(s) > Mathf.Abs(v)) v = s;
            }
            return v;
        }
    }

    public static float Brake
    {
        get
        {
            float v = K(Key.LeftShift) ? 1f : 0f;
            var p = Pad; if (p != null && p.buttonEast.isPressed) v = 1f;
            return v;
        }
    }

    public static bool Handbrake
    {
        get
        {
            var p = Pad;
            return K(Key.Space) || (p != null && p.buttonSouth.isPressed);
        }
    }

    // ───────── 鏡頭 ─────────

    /// <summary>右搖桿：轉視角（-1~1）。</summary>
    public static Vector2 Look
    {
        get { var p = Pad; return p == null ? Vector2.zero : Dead(p.rightStick.ReadValue()); }
    }

    /// <summary>開車時：十字鍵 ↑ 拉近（+1）、↓ 拉遠（-1），按住持續。（不在開車時十字鍵給選單／換零件用）</summary>
    public static float ZoomHeld
    {
        get
        {
            var p = Pad; if (p == null) return 0f;
            return (p.dpad.up.isPressed ? 1f : 0f) - (p.dpad.down.isPressed ? 1f : 0f);
        }
    }

    /// <summary>R3（右搖桿按下）：鏡頭遠近切換（近／中／遠）。</summary>
    public static bool ZoomCyclePressed => PadDown(p => p.rightStickButton);

    // ───────── 車廠 ─────────

    // 每個手把動作都有對應的鍵鼠按鍵（手把 ／ 鍵盤）：
    //   LB／RB = 1／3　LT／RT = Z／C　A = 空白鍵（滑鼠左鍵、Enter）　B = Esc　X = 滑鼠右鍵（E）　Y = Q
    //   十字鍵 = 方向鍵　左搖桿 = WASD　L3 = Tab　R3 = R　View = T　Start = G
    /// <summary>View／T：打開存檔・工具視窗（名稱沿用以前的「試駕」）。</summary>
    public static bool TestDrivePressed => (!Typing && KDown(Key.T)) || PadDown(p => p.selectButton);
    public static bool GuidePressed => false;   // 操作說明（?）已經拿掉
    /// <summary>L3／Tab：車廠下方面板 收起／預設／展開。</summary>
    public static bool PadPanelSizePressed => (!Typing && KDown(Key.Tab)) || PadDown(p => p.leftStickButton);

    // 車廠拼裝（手把＋鍵盤）
    public static bool PadStartPressed => (!Typing && KDown(Key.G)) || PadDown(p => p.startButton);
    public static bool PadCancelPressed => KDown(Key.Escape) || PadDown(p => p.buttonEast);
    /// <summary>「返回」：手把 B、Esc。（滑鼠右鍵是拆除，不是返回）</summary>
    public static bool MenuBackPressed => PadCancelPressed;
    /// <summary>確定：手把 A、空白鍵（Enter 也可以，但不寫在操作指南）。滑鼠左鍵由各自的地方處理。</summary>
    public static bool PadPlacePressed => (!Typing && (KDown(Key.Space) || KDown(Key.Enter) || KDown(Key.NumpadEnter))) || PadDown(p => p.buttonSouth);
    /// <summary>拆除：手把 X（□）。鍵鼠用滑鼠右鍵（GridBuilder 處理）；E 改成重置車庫。</summary>
    public static bool PadRemovePressed => PadDown(p => p.buttonWest);
    /// <summary>拆除鍵按住中（長按全部拆除那一類）：手把 X（□）。</summary>
    public static bool PadRemoveHeld => Pad != null && Pad.buttonWest.isPressed;
    /// <summary>E 單擊：重置車庫（全部移除，會先跳「是否確定重置車庫？」確認框）。</summary>
    public static bool ResetGaragePressed => !Typing && !CtrlHeld && KDown(Key.E);
    /// <summary>Ctrl+Z：上一步。</summary>
    public static bool UndoPressed => !Typing && CtrlHeld && !K(Key.LeftShift) && !K(Key.RightShift) && KDown(Key.Z);
    /// <summary>Ctrl+Y（或 Ctrl+Shift+Z）：下一步。</summary>
    public static bool RedoPressed => !Typing && CtrlHeld && (KDown(Key.Y) || ((K(Key.LeftShift) || K(Key.RightShift)) && KDown(Key.Z)));
    /// <summary>轉向：手把 Y、Q（一個鍵輪流換：平放 → 前後立 → 左右立）。</summary>
    public static bool PadRotatePressed => (!Typing && KDown(Key.Q)) || PadDown(p => p.buttonNorth);
    public static bool PadDriverTogglePressed => (!Typing && KDown(Key.R)) || PadDown(p => p.rightStickButton);
    /// <summary>換分頁：LB／1 = -1、RB／3 = +1。</summary>
    public static int PadTabPressed => ((!Typing && KDown(Key.Digit3)) || PadDown(p => p.rightShoulder) ? 1 : 0)
                                     - ((!Typing && KDown(Key.Digit1)) || PadDown(p => p.leftShoulder) ? 1 : 0);

    /// <summary>格子游標移動：左搖桿或 WASD。</summary>
    public static Vector2 PadMove
    {
        get
        {
            var p = Pad;
            Vector2 v = p == null ? Vector2.zero : Dead(p.leftStick.ReadValue());
            if (!Typing)
            {
                Vector2 k = new Vector2((K(Key.D) ? 1f : 0f) - (K(Key.A) ? 1f : 0f), (K(Key.W) ? 1f : 0f) - (K(Key.S) ? 1f : 0f));
                if (k.sqrMagnitude > v.sqrMagnitude) v = k;
            }
            return v;
        }
    }
    /// <summary>格子游標上下：RT − LT，或 C − Z。</summary>
    public static float PadLift
    {
        get
        {
            var p = Pad;
            float v = p == null ? 0f : p.rightTrigger.ReadValue() - p.leftTrigger.ReadValue();
            if (!Typing && !CtrlHeld) { float k = (K(Key.C) ? 1f : 0f) - (K(Key.Z) ? 1f : 0f); if (Mathf.Abs(k) > Mathf.Abs(v)) v = k; }
            return v;
        }
    }

    /// <summary>鍵盤上「用鍵盤操作游標」的鍵（按了就換成鍵盤操作：WASD、方向鍵、Z、C、Enter）。</summary>
    public static bool KeyNavTouched
    {
        get
        {
            var kb = Kb; if (kb == null || Typing || CtrlHeld) return false;
            return kb.wKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame
                || kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame
                || kb.zKey.wasPressedThisFrame || kb.cKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame;
        }
    }

    // 十字鍵：按一下動一格，按住先停一下再連續動（每格只能讀一次，給車廠拼裝用）
    static int navFrame = -1, navX, navY;
    static float holdX, holdY, nextX, nextY;
    /// <summary>十字鍵／方向鍵（含按住連發）：x ←-1 →+1、y ↑+1 ↓-1。同一格讀幾次都一樣。</summary>
    public static Vector2Int PadNav
    {
        get
        {
            if (navFrame != Time.frameCount)
            {
                navFrame = Time.frameCount;
                var p = Pad;
                int dx = 0, dy = 0;
                if (p != null)
                {
                    dx = (p.dpad.right.isPressed ? 1 : 0) - (p.dpad.left.isPressed ? 1 : 0);
                    dy = (p.dpad.up.isPressed ? 1 : 0) - (p.dpad.down.isPressed ? 1 : 0);
                }
                // 鍵盤方向鍵 = 十字鍵
                if (dx == 0 && !Typing) dx = (K(Key.RightArrow) ? 1 : 0) - (K(Key.LeftArrow) ? 1 : 0);
                if (dy == 0 && !Typing) dy = (K(Key.UpArrow) ? 1 : 0) - (K(Key.DownArrow) ? 1 : 0);
                navX = Repeat(dx, ref holdX, ref nextX);
                navY = Repeat(dy, ref holdY, ref nextY);
            }
            return new Vector2Int(navX, navY);
        }
    }

    static int Repeat(int dir, ref float held, ref float next)
    {
        float now = Time.unscaledTime;
        if (dir == 0) { held = 0f; return 0; }
        if (held == 0f) { held = now; next = now + 0.32f; return dir; }   // 剛按下
        if (now >= next) { next = now + 0.08f; return dir; }             // 按住連發
        return 0;
    }

    // ───────── 城市實測 ─────────

    public static bool BackPressed => KDown(Key.Escape) || PadDown(p => p.startButton);
    public static bool ResetPressed => KDown(Key.R) || PadDown(p => p.buttonNorth);
    public static bool ToggleDriverPressed => KDown(Key.N) || PadDown(p => p.selectButton);

    /// <summary>跳過慢動作（空白、Enter、左鍵、手把 A）。</summary>
    public static bool SkipPressed
    {
        get
        {
            var m = Mouse.current;
            return KDown(Key.Space) || KDown(Key.Enter)
                || (m != null && m.leftButton.wasPressedThisFrame)
                || PadDown(p => p.buttonSouth);
        }
    }

    /// <summary>手把上任何一個按鍵剛按下（開場「按任意鍵」用）。</summary>
    public static bool AnyPadButtonPressed
    {
        get
        {
            var p = Pad; if (p == null) return false;
            return p.buttonSouth.wasPressedThisFrame || p.buttonEast.wasPressedThisFrame
                || p.buttonWest.wasPressedThisFrame || p.buttonNorth.wasPressedThisFrame
                || p.startButton.wasPressedThisFrame || p.selectButton.wasPressedThisFrame
                || p.leftShoulder.wasPressedThisFrame || p.rightShoulder.wasPressedThisFrame;
        }
    }

    static bool PadDown(System.Func<Gamepad, UnityEngine.InputSystem.Controls.ButtonControl> b)
    {
        var p = Pad;
        return p != null && b(p).wasPressedThisFrame;
    }
}
