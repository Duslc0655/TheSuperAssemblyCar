using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 組員給的圖示（Assets/Resources/UiPics/*.png，白色圖形＋透明底，用 Image.color 上色）。
/// 深色按鈕上用白色（OnDark），米白面板上用深灰（OnLight）；定位針保留原本的紅色。
/// 頭像：UiPics/Portraits/&lt;委託人名字&gt;.png（證件照）。
/// </summary>
public static class UiPics
{
    public const string Save = "save", OrderList = "order_list", Clipboard = "clipboard", Wrench = "wrench", WrenchBig = "wrench_big",
        CarOutline = "car_outline", CarBump = "car_bump", Runner = "runner", Warning = "warning", Car = "car", Back = "back",
        Pin = "pin", Eggs = "eggs", Lettuce = "lettuce", Retry = "retry", Person = "person", Unlock = "unlock", Lock = "lock";

    public static readonly Color OnDark = new Color(1f, 1f, 1f, 0.95f);
    public static readonly Color OnLight = new Color(0.20f, 0.20f, 0.22f, 1f);

    static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

    public static Sprite Get(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        Sprite s;
        if (!cache.TryGetValue(name, out s) || s == null)
        {
            s = Resources.Load<Sprite>("UiPics/" + name);
            cache[name] = s;
        }
        return s;
    }

    public static Sprite Portrait(string client) { return string.IsNullOrEmpty(client) ? null : Get("Portraits/" + client); }

    /// <summary>放一張圖示（pos 是圖示中心，相對 anchor）。名字用 Icon_ 開頭，UiKit 不會幫它加漫畫框。</summary>
    public static Image Add(Transform parent, string name, Color tint, Vector2 anchor, Vector2 pos, float size)
    {
        var r = UiKit.NewUI("Icon_" + name, parent);
        var img = r.gameObject.AddComponent<Image>();
        img.sprite = Get(name);
        img.color = tint;
        img.preserveAspect = true;
        img.raycastTarget = false;
        UiKit.Anchor(r, anchor, new Vector2(0.5f, 0.5f), pos, new Vector2(size, size));
        return img;
    }

    /// <summary>
    /// 在按鈕的字旁邊加圖示：圖示＋文字整組置中，文字之後改了也會自動重排。
    /// size &lt;= 0 → 按鈕高度的 55%。
    /// </summary>
    public static Image AddToButton(Button b, string name, float size = -1f, Color? tint = null)
    {
        if (b == null) return null;
        var label = b.GetComponentInChildren<Text>();
        var r = (RectTransform)b.transform;
        if (size <= 0f) size = Mathf.Clamp(r.sizeDelta.y * 0.55f, 20f, 60f);
        var img = Add(r, name, tint ?? OnDark, new Vector2(0f, 0.5f), Vector2.zero, size);
        img.transform.SetSiblingIndex(label != null ? label.transform.GetSiblingIndex() : 0);
        var lay = b.gameObject.AddComponent<IconLabelLayout>();
        lay.label = label;
        lay.icon = (RectTransform)img.transform;
        lay.size = size;
        lay.gap = Mathf.Round(size * 0.3f);
        lay.Relayout();
        return img;
    }

    // ───────── 對應表 ─────────

    /// <summary>怪天氣的圖示（沒有對應的回傳 null，照舊用 IconKit 的程式圖示）。</summary>
    public static string Hazard(HazardKind k)
    {
        switch (k)
        {
            case HazardKind.Bumps: return CarBump;
            case HazardKind.KidCrossing: return Runner;
        }
        return null;
    }

    /// <summary>貨物名字 → 圖示（「雞蛋和青菜」→ 雞蛋＋青菜）。沒有對應的回傳空陣列（用箱子）。</summary>
    public static string[] Cargo(string cargoName)
    {
        var list = new List<string>();
        if (!string.IsNullOrEmpty(cargoName))
        {
            if (cargoName.Contains("蛋")) list.Add(Eggs);
            if (cargoName.Contains("菜")) list.Add(Lettuce);
        }
        return list.ToArray();
    }

    /// <summary>車型 → 圖示（目前只有汽車有圖）。</summary>
    public static string Vehicle(string vehicleName) { return vehicleName == "汽車" ? Car : null; }
}

/// <summary>按鈕：左邊圖示、右邊文字，整組置中（文字改變時重排）。</summary>
public class IconLabelLayout : MonoBehaviour
{
    public Text label;
    public RectTransform icon;
    public float size, gap;
    string last;
    float lastW;

    void LateUpdate()
    {
        if (label == null || icon == null) return;
        var w = ((RectTransform)transform).rect.width;
        if (label.text == last && Mathf.Approximately(w, lastW)) return;
        Relayout();
    }

    public void Relayout()
    {
        if (label == null || icon == null) return;
        var r = (RectTransform)transform;
        float w = r.rect.width > 1f ? r.rect.width : r.sizeDelta.x;
        last = label.text;
        lastW = w;
        bool hasText = !string.IsNullOrEmpty(label.text);
        float tw = hasText ? Mathf.Min(label.preferredWidth, w - size - gap - 16f) : 0f;
        float group = size + (hasText ? gap + tw : 0f);
        float start = Mathf.Max(8f, (w - group) * 0.5f);
        icon.anchoredPosition = new Vector2(start + size * 0.5f, 0f);
        var lr = label.rectTransform;
        lr.anchorMin = Vector2.zero;
        lr.anchorMax = Vector2.one;
        lr.offsetMin = new Vector2(start + size + gap, lr.offsetMin.y);
        lr.offsetMax = new Vector2(-4f, lr.offsetMax.y);
        label.alignment = TextAnchor.MiddleLeft;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
    }
}
