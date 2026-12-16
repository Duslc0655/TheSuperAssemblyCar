using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 齒輪（每張委託 3 次機會）的畫面：
///   Row         一排齒輪圖示（剩下的是金色會慢慢轉，用掉的變灰）
///   FailPage    任務失敗後、診斷表單前面的那一頁：齒輪 −1
///   Confirm     回車廠前的確認：「要消耗 1（或 0）個齒輪返回車廠嗎？」＋剩下的齒輪
/// 齒輪圖是程式畫的（不用圖檔）。
/// </summary>
public static class GearUi
{
    public static readonly Color Gold = new Color(0.98f, 0.76f, 0.18f, 1f);
    public static readonly Color Used = new Color(0.45f, 0.45f, 0.48f, 0.55f);
    public static readonly Color Spend = new Color(0.92f, 0.30f, 0.22f, 1f);

    static Sprite gear;

    /// <summary>齒輪形狀（白色，Image.color 染色）：8 個齒、中間一個洞。</summary>
    public static Sprite GearSprite()
    {
        if (gear != null) return gear;
        const int N = 128;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "Gear" };
        var px = new Color32[N * N];
        float aa = 2f / N;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v), a = Mathf.Atan2(v, u);
                float tooth = Mathf.Clamp01((Mathf.Cos(a * 8f) - 0.05f) * 4f);   // 方方的齒
                float outer = 0.72f + 0.22f * tooth;
                float d = Mathf.Max(r - outer, 0.30f - r);                      // 外圈到洞之間
                byte al = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - d / aa) * 255f);
                px[y * N + x] = new Color32(255, 255, 255, al);
            }
        tex.SetPixels32(px);
        tex.Apply();
        gear = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
        return gear;
    }

    /// <summary>一顆齒輪（黑色描邊＋顏色）。</summary>
    public static RectTransform Gear(Transform parent, float size, Color c, bool spin)
    {
        var root = UiKit.NewUI("Gear", parent);
        root.sizeDelta = new Vector2(size, size);
        var ink = new GameObject("Ink", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        ink.transform.SetParent(root, false);
        ink.sprite = GearSprite(); ink.color = UiKit.Ink; ink.raycastTarget = false;
        UiKit.Stretch(ink.rectTransform);
        ink.rectTransform.offsetMin = new Vector2(-4f, -4f); ink.rectTransform.offsetMax = new Vector2(4f, 4f);
        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        fill.transform.SetParent(root, false);
        fill.sprite = GearSprite(); fill.color = c; fill.raycastTarget = false;
        UiKit.Stretch(fill.rectTransform);
        if (spin) root.gameObject.AddComponent<GearSpin>();
        return root;
    }

    /// <summary>
    /// 一排齒輪：前 left 顆是金色（會轉），其餘灰色。
    /// spend：從第 left 顆往前數幾顆要被用掉（紅色、晃動）；broke：剛剛壞掉的那一顆（index）播碎掉動畫。
    /// </summary>
    public static RectTransform Row(Transform parent, int left, float size, int spend = 0, int broke = -1)
    {
        int total = PlayerProgress.MaxGears;
        var row = UiKit.NewUI("Gears", parent);
        float gap = size * 0.35f, w = total * size + (total - 1) * gap;
        row.sizeDelta = new Vector2(w, size);
        for (int i = 0; i < total; i++)
        {
            bool alive = i < left;
            bool willSpend = alive && i >= left - spend;
            var g = Gear(row, size, willSpend ? Spend : alive ? Gold : Used, alive);
            g.anchorMin = g.anchorMax = new Vector2(0f, 0.5f);
            g.anchoredPosition = new Vector2(size * 0.5f + i * (size + gap), 0f);
            if (willSpend) g.gameObject.AddComponent<GearShake>();
            if (i == broke) g.gameObject.AddComponent<GearBreak>();
        }
        return row;
    }

    static Text Label(Transform parent, string s, int size, Color c, Vector2 pos, Vector2 box)
    {
        var t = UiKit.Label(parent, "T", s, size, FontStyle.Bold, c);
        UiKit.Anchor(t.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), pos, box);
        return t;
    }

    static Button Btn(Transform parent, string label, Color c, Vector2 pos, Vector2 size, int font)
    {
        var b = UiKit.Button(parent, "Btn_" + label, label, font, c);
        UiKit.Anchor((RectTransform)b.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), pos, size);
        return b;
    }

    /// <summary>失敗後、診斷表單前的齒輪頁。齒輪用完時只有「回車廠」（齒輪補滿，車子和存檔留著）。</summary>
    public static GameObject FailPage(Transform canvas, int left, Action onContinue, Action onRestart)
    {
        var top = UiKit.NewCanvas("GearPageCanvas", 200);   // 自己一張最上層的畫布，不會被別的面板蓋住
        // 不掛在別的畫布底下（子畫布的排序會被忽略）；換場景時跟著消失
        var dim = UiKit.Panel(top.transform, "GearPage", new Color(0f, 0f, 0f, 0.45f));
        UiKit.Stretch(dim.rectTransform);
        var box = UiKit.Panel(dim.transform, "Box", new Color(0.08f, 0.12f, 0.18f, 0.92f));
        UiKit.Anchor(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640f, 420f));
        Label(box.transform, "任務失敗　齒輪 −1", 40, new Color(1f, 0.55f, 0.45f), new Vector2(0f, -26f), new Vector2(600f, 56f));
        var row = Row(box.transform, left, 110f, 0, left > 0 ? left : -1);   // 用完了：全部灰的就好
        row.anchorMin = row.anchorMax = new Vector2(0.5f, 0.5f);
        row.anchoredPosition = new Vector2(0f, 30f);
        Button main;
        if (left > 0)
        {
            Label(box.transform, "剩下 " + left + " 個齒輪。\n失敗送你一次「免費回車廠」，回去改車吧！", 24, Color.white, new Vector2(0f, -250f), new Vector2(600f, 70f));
            main = Btn(box.transform, "看診斷", new Color(0.75f, 0.2f, 0.16f, 1f), new Vector2(0f, 22f), new Vector2(240f, 64f), 28);
            main.onClick.AddListener(() => { UnityEngine.Object.Destroy(top.gameObject); onContinue?.Invoke(); });
        }
        else
        {
            Label(box.transform, "齒輪用完了！齒輪補滿、回車廠重新來過\n（車子和存檔都會留著）", 24, Color.white, new Vector2(0f, -250f), new Vector2(600f, 70f));
            main = Btn(box.transform, "回車廠", new Color(0.13f, 0.45f, 0.26f, 1f), new Vector2(0f, 22f), new Vector2(240f, 64f), 28);
            main.onClick.AddListener(() => onRestart?.Invoke());
        }
        main.navigation = new Navigation { mode = Navigation.Mode.None };
        GamepadNav.Focus(main.gameObject);
        return top.gameObject;
    }

    /// <summary>
    /// 回車廠確認（小小的半透明框，後面還看得到）。預設選「取消」；返回鍵＝取消。
    /// </summary>
    public static GameObject Confirm(Transform canvas, int left, int cost, Action onYes, Action onNo)
    {
        var top = UiKit.NewCanvas("GearConfirmCanvas", 200);   // 最上層，結算面板也蓋不住它
        // 不掛在別的畫布底下（子畫布的排序會被忽略）；換場景時跟著消失
        var box = UiKit.Panel(top.transform, "ConfirmReturn", new Color(0.08f, 0.12f, 0.18f, 0.80f));
        UiKit.Anchor(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(480f, 250f));
        string msg = cost > 0 ? "要消耗 1 個齒輪返回車廠嗎？" : "這次免費（失敗送的），要消耗 0 個齒輪返回車廠嗎？";
        Label(box.transform, msg, 22, Color.white, new Vector2(0f, -14f), new Vector2(460f, 56f));
        bool usedUp = left - cost <= 0;
        var row = usedUp ? Row(box.transform, 0, 52f) : Row(box.transform, left, 52f, cost);   // 這次會用完：全部灰的，不畫紅色
        row.anchorMin = row.anchorMax = new Vector2(0.5f, 1f);
        row.anchoredPosition = new Vector2(0f, -104f);
        string after = cost > 0 && left - cost <= 0 ? "（用完了：齒輪補滿、重新來過，車子和存檔留著）" : "剩 " + (left - cost) + " 個齒輪";
        Label(box.transform, after, 18, new Color(1f, 0.85f, 0.5f), new Vector2(0f, -140f), new Vector2(460f, 28f));
        var ok = Btn(box.transform, "確定", new Color(0.62f, 0.20f, 0.18f, 0.9f), new Vector2(-85f, 16f), new Vector2(150f, 54f), 24);
        var cancel = Btn(box.transform, "取消", new Color(0.35f, 0.36f, 0.40f, 0.9f), new Vector2(85f, 16f), new Vector2(150f, 54f), 24);
        ok.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = cancel, selectOnRight = cancel };
        cancel.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = ok, selectOnRight = ok };
        var go = top.gameObject;
        ok.onClick.AddListener(() => { UnityEngine.Object.Destroy(go); onYes?.Invoke(); });
        Action no = () => { if (go != null) UnityEngine.Object.Destroy(go); onNo?.Invoke(); };
        cancel.onClick.AddListener(() => no());
        go.AddComponent<GearConfirmBack>().onBack = no;
        GamepadNav.Focus(cancel.gameObject);   // 預設選「取消」
        return go;
    }
}

/// <summary>剩下的齒輪：慢慢轉（不受慢動作／暫停影響）。</summary>
public class GearSpin : MonoBehaviour
{
    void Update() { transform.Rotate(0f, 0f, -40f * Time.unscaledDeltaTime); }
}

/// <summary>要被用掉的齒輪：左右晃。</summary>
public class GearShake : MonoBehaviour
{
    void Update() { transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(Time.unscaledTime * 18f) * 10f); }
}

/// <summary>剛剛壞掉的齒輪：先放大、抖一下，再縮小變灰。</summary>
public class GearBreak : MonoBehaviour
{
    float t;
    Image[] imgs;

    void Start() { imgs = GetComponentsInChildren<Image>(); }

    void Update()
    {
        t += Time.unscaledDeltaTime;
        float k = Mathf.Clamp01((t - 0.3f) / 0.6f);
        float pop = t < 0.3f ? 1f + 0.25f * Mathf.Sin(t / 0.3f * Mathf.PI) : Mathf.Lerp(1f, 0.85f, k);
        transform.localScale = Vector3.one * pop;
        transform.localRotation = Quaternion.Euler(0f, 0f, t < 0.9f ? Mathf.Sin(t * 40f) * 12f * (1f - k) : 0f);
        if (imgs != null && imgs.Length > 1) imgs[1].color = Color.Lerp(GearUi.Gold, GearUi.Used, k);
        if (t > 1f) enabled = false;
    }
}

/// <summary>確認框開著時：返回鍵（○／Esc）＝取消。</summary>
public class GearConfirmBack : MonoBehaviour
{
    public Action onBack;
    float openedAt;

    void Start() { openedAt = Time.unscaledTime; }

    void Update()
    {
        if (Time.unscaledTime - openedAt < 0.1f) return;   // 打開它的那一下不算
        if (GameInput.MenuBackPressed || GameInput.BackPressed) onBack?.Invoke();
    }
}
