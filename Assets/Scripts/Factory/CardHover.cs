using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// 車廠下方面板的格子（種類、零件、配備……）做成「卡牌」手感：
///   發牌：面板換頁時，卡牌從下面一張一張滑上來、淡入（dealDelay 錯開）
///   抽牌：滑鼠指到（或手把選到）→ 放大、往上浮起、往滑鼠那一側微微歪，彈一下（彈簧，會稍微超過再回來）；
///         浮起來的那張蓋在旁邊的卡上面
///   按下：壓扁一點點，放開彈回來
/// AssemblyHud.BuildTiles 會自動幫每一格加上，不用手動掛。
/// 位置是「疊加」在原本的位置上（每格先扣掉上次加的），所以面板重新排版也不會跑掉。
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class CardHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
{
    // ── 手感數字 ──
    public const float HoverScale = 0.12f;   // 指到時放大多少（0.12 = 112%）
    public const float HoverLift = 16f;      // 往上浮幾個像素
    public const float MaxTilt = 5f;         // 往滑鼠那一側最多歪幾度
    public const float PressScale = 0.05f;   // 按下去縮多少
    const float Stiff = 260f, Damp = 15f;    // 彈簧：越硬越快、阻尼越小彈越多下
    const float DealTime = 0.28f, DealDrop = 70f;   // 發牌：從下面幾像素滑上來、花幾秒

    /// <summary>發牌延遲（秒）：AssemblyHud 照順序設，一張一張出來。</summary>
    [System.NonSerialized] public float dealDelay;

    RectTransform rt;
    CanvasGroup group;
    Canvas rootCanvas;
    bool hover, down;
    float k, kv;          // 抽牌的彈簧（0 = 平放，1 = 浮起來）
    float press, tilt;
    float dealStart;
    Vector2 applied;      // 上一格加在 anchoredPosition 上的位移
    int origIndex = -1;

    void Awake()
    {
        rt = (RectTransform)transform;
        group = GetComponent<CanvasGroup>();
        if (group == null) group = gameObject.AddComponent<CanvasGroup>();
    }

    void OnEnable()
    {
        dealStart = Time.unscaledTime;
        Apply(0f);   // 第一格就先放在發牌的起點，不會閃一下
    }

    public void OnPointerEnter(PointerEventData e) { hover = true; kv += 3f; }   // 進來時踢一下，彈得比較有感
    public void OnPointerExit(PointerEventData e) { hover = false; down = false; }
    public void OnPointerDown(PointerEventData e) { down = true; }
    public void OnPointerUp(PointerEventData e) { down = false; }

    void LateUpdate()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        bool focused = hover || (GamepadNav.CursorMode && GamepadNav.BuildFocus == rt);

        // 抽牌彈簧
        float target = focused ? 1f : 0f;
        kv += ((target - k) * Stiff - kv * Damp) * dt;
        k += kv * dt;
        press = Mathf.MoveTowards(press, down && hover ? 1f : 0f, dt * 14f);

        // 往滑鼠那一側歪（手把選到就正正的）
        float want = 0f;
        if (hover && Mouse.current != null)
        {
            if (rootCanvas == null) { var c = GetComponentInParent<Canvas>(); rootCanvas = c != null ? c.rootCanvas : null; }
            Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? rootCanvas.worldCamera : null;
            Vector2 lp;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, Mouse.current.position.ReadValue(), cam, out lp))
            {
                var r = rt.rect;
                float nx = r.width > 1f ? (lp.x - r.center.x) / (r.width * 0.5f) : 0f;
                want = -Mathf.Clamp(nx, -1f, 1f) * MaxTilt;
            }
        }
        tilt = Mathf.Lerp(tilt, want, 1f - Mathf.Exp(-10f * dt));

        // 浮起來的那張蓋在旁邊的上面；放回去之後回到原本的順序
        if (focused && k > 0.02f && origIndex < 0) { origIndex = rt.GetSiblingIndex(); rt.SetAsLastSibling(); }
        else if (!focused && k < 0.05f && origIndex >= 0)
        {
            if (rt.parent != null) rt.SetSiblingIndex(Mathf.Min(origIndex, rt.parent.childCount - 1));
            origIndex = -1;
        }

        Apply(dt);
    }

    void Apply(float dt)
    {
        // 發牌：往上滑、淡入（easeOutBack，最後稍微超過一點點）
        float d = Mathf.Clamp01((Time.unscaledTime - dealStart - dealDelay) / DealTime);
        float e = EaseOutBack(d);
        if (group != null) group.alpha = Mathf.Clamp01(d * 2.5f);

        float kk = Mathf.Max(-0.3f, k);
        float s = (1f + HoverScale * kk - PressScale * press) * Mathf.Lerp(0.85f, 1f, e);
        float lift = HoverLift * kk - 4f * press - DealDrop * (1f - e);

        // 縮放以「卡片中心」為準（格子的支點可能在左上或左下）
        Vector2 size = rt.rect.size;
        Vector2 centerFix = -(s - 1f) * Vector2.Scale(new Vector2(0.5f, 0.5f) - rt.pivot, size);

        Vector2 basePos = rt.anchoredPosition - applied;   // 扣掉上一格加的 → 排版給的原位
        applied = new Vector2(0f, lift) + centerFix;
        rt.anchoredPosition = basePos + applied;
        rt.localScale = new Vector3(s, s, 1f);
        rt.localRotation = Quaternion.Euler(0f, 0f, tilt * Mathf.Clamp01(kk));
    }

    static float EaseOutBack(float x)
    {
        const float c1 = 1.4f, c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }

    void OnDisable()
    {
        // 關掉時回到原位，下次打開重新發牌
        if (rt == null) return;
        rt.anchoredPosition -= applied;
        applied = Vector2.zero;
        rt.localScale = Vector3.one;
        rt.localRotation = Quaternion.identity;
        k = kv = press = tilt = 0f;
        hover = down = false;
        origIndex = -1;
    }
}
