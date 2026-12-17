using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 失敗大字卡：失敗運鏡播完後，畫面中間「啪」一聲蓋上一張歪歪的大字卡，寫出這次最好笑的數據。
///   例：「林阿嬤 飛了 4.2 公尺！」「雞蛋和青菜 泡湯了」「四輪朝天！」
///   被甩出去的人／貨物：距離是從甩出去那一刻量到現在，字卡出現後還會繼續往上數，直到落地。
/// 由 LevelHud 在失敗時加上：Begin() 記下甩出去的位置，Show() 在運鏡結束時出現，打開診斷時藏起來。
/// 台詞想改就改 Lines()，每種失敗原因可以放好幾句，會隨機挑一句。
/// </summary>
public class FailCaption : MonoBehaviour
{
    LevelRunner level;
    Canvas canvas;
    RectTransform card;
    Text title, sub, stat;
    CanvasGroup group;

    // 被甩出去的東西（量飛行距離）
    Transform flyer;
    string flyerName;
    Vector3 flyStart;
    float maxDist;

    float speedKmh, peakG;
    float shownAt = -1f;
    const float HoldTime = 3f;    // 字卡停留幾秒
    const float FadeTime = 0.5f;  // 然後幾秒淡出
    bool faded;                   // 淡出完了：之後收起診斷也不會再出現
    bool visible = true;

    /// <summary>失敗那一刻呼叫（運鏡開始前）：記下誰被甩出去、從哪裡飛出去。</summary>
    public void Begin(LevelRunner lv, Canvas c)
    {
        level = lv;
        canvas = c;
        var m = lv.Monitor;
        if (m != null)
        {
            speedKmh = Mathf.Abs(m.Speed) * 3.6f;
            peakG = Mathf.Max(m.PeakHorizontalG, m.PassengerG);
            // 被甩出去的乘客／貨物：外觀物件已經加了 Rigidbody、脫離車子
            if (lv.FailReason == FailKind.PassengerEjected || lv.FailReason == FailKind.Flipped)
                foreach (var r in m.riders)
                    if (r.visual != null && r.visual.GetComponent<Rigidbody>() != null) { SetFlyer(r.visual.transform, r.spec.name); break; }
            if (lv.FailReason == FailKind.CargoLost)
                foreach (var l in m.loads)
                    if (l.visual != null && l.visual.GetComponent<Rigidbody>() != null) { SetFlyer(l.visual.transform, l.spec.name); break; }
        }
    }

    void SetFlyer(Transform t, string name)
    {
        flyer = t;
        flyerName = name;
        flyStart = t.position;
    }

    /// <summary>運鏡結束時呼叫：字卡蓋上來。</summary>
    public void Show()
    {
        if (card != null) return;
        Build();
        shownAt = Time.unscaledTime;
    }

    /// <summary>打開診斷時藏起來，收起診斷再出現。</summary>
    public void SetVisible(bool v)
    {
        visible = v;
        if (card != null) card.gameObject.SetActive(v && !faded);
    }

    void Update()
    {
        if (flyer != null)
        {
            Vector3 d = flyer.position - flyStart; d.y = 0f;
            maxDist = Mathf.Max(maxDist, d.magnitude);
        }
        if (card == null || !visible) return;

        // 「啪」：從 1.8 倍縮回來，稍微彈一下
        float t = (Time.unscaledTime - shownAt) / 0.35f;
        float s = t >= 1f ? 1f : Mathf.LerpUnclamped(1.8f, 1f, BackOut(Mathf.Clamp01(t)));
        card.localScale = Vector3.one * s;
        // 出現 3 秒後，0.5 秒淡出，然後整張收起來
        float age = Time.unscaledTime - shownAt;
        float fadeOut = age <= HoldTime ? 1f : 1f - (age - HoldTime) / FadeTime;
        group.alpha = Mathf.Min(Mathf.Clamp01(t * 3f), Mathf.Clamp01(fadeOut));
        if (fadeOut <= 0f)
        {
            faded = true;
            card.gameObject.SetActive(false);
            return;
        }

        // 飛行距離：字卡出現後繼續往上數（前 4 秒）
        if (flyer != null && Time.unscaledTime - shownAt < 4f) RefreshTitle();
    }

    static float BackOut(float x)
    {
        const float c1 = 1.70158f, c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }

    // ───────── 畫面 ─────────

    void Build()
    {
        card = UiKit.NewUI("FailCaption", canvas.transform);
        UiKit.Anchor(card, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(1100f, 300f));
        card.localRotation = Quaternion.Euler(0f, 0f, 4f);
        group = card.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.alpha = 0f;

        // 外框（像蓋章）＋底
        var border = UiKit.Panel(card, "Border", new Color(1f, 0.85f, 0.2f, 1f));
        UiKit.Stretch(border.rectTransform);
        var bg = UiKit.Panel(card, "Bg", new Color(0.13f, 0.11f, 0.11f, 1f));
        UiKit.Stretch(bg.rectTransform);
        bg.rectTransform.offsetMin = new Vector2(10f, 10f);
        bg.rectTransform.offsetMax = new Vector2(-10f, -10f);

        title = UiKit.Label(card, "Title", "", 84, FontStyle.Bold, new Color(1f, 0.85f, 0.2f));
        UiKit.Anchor(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -26f), new Vector2(1060f, 120f));
        title.resizeTextForBestFit = true;
        title.resizeTextMinSize = 40;
        title.resizeTextMaxSize = 84;
        title.verticalOverflow = VerticalWrapMode.Truncate;
        var o = title.gameObject.AddComponent<Outline>();
        o.effectColor = new Color(0f, 0f, 0f, 0.9f); o.effectDistance = new Vector2(3f, -3f);

        sub = UiKit.Label(card, "Sub", "", 34, FontStyle.Bold, Color.white);
        UiKit.Anchor(sub.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -150f), new Vector2(1040f, 54f));

        stat = UiKit.Label(card, "Stat", "", 24, FontStyle.Normal, new Color(1f, 1f, 1f, 0.6f));
        UiKit.Anchor(stat.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -214f), new Vector2(1040f, 40f));

        var lines = Lines();
        sub.text = lines[Random.Range(0, lines.Count)];
        RefreshTitle();
    }

    void RefreshTitle()
    {
        title.text = Title();
        string s = "出事時速 " + Mathf.RoundToInt(speedKmh) + " km/h　·　最大 G 力 " + peakG.ToString("0.00") + " G";
        if (flyer != null) s = "飛了 " + Dist + " 公尺　·　" + s;   // 被甩出去的距離（落地前會一直往上數）
        stat.text = s;
    }

    // ───────── 台詞（想改就改這裡） ─────────

    string Client => level.commission.client;
    string FirstCargo => level.commission.cargo.Count > 0 ? level.commission.cargo[0].name : "貨物";
    string Dist => maxDist.ToString("0.0");

    string Title()
    {
        switch (level.FailReason)
        {
            // 大標：直接講發生什麼事（好笑的交給下面那句吐槽）
            case FailKind.PassengerEjected: return (flyerName ?? "乘客") + " 被甩出車外";
            case FailKind.PassengerInjured: return WhoHurt() + " 受傷了";
            case FailKind.CargoLost: return (flyerName ?? FirstCargo) + " 飛出車外";
            case FailKind.PassengerComfort: return WhoFailed() + " 舒適度歸零";
            case FailKind.CargoBroken: return FirstCargoFailed() + " 被震壞了";
            case FailKind.CargoWet: return FirstCargoFailed() + " 淋濕損壞";
            case FailKind.Flipped: return "翻車";
            case FailKind.HitPedestrian: return level.KidCounter ? "車子被小孩打爛了" : "撞到行人";
            case FailKind.CarBroken: return "車子解體";
            case FailKind.Fell: return "掉出地圖";
        }
        return "任務失敗";
    }

    List<string> Lines()
    {
        var l = new List<string>();
        switch (level.FailReason)
        {
            case FailKind.PassengerEjected:
                l.Add("怪天鎮跳遠紀錄更新！");
                l.Add((flyerName ?? "乘客") + "：「我只是想坐車，不是想飛。」");
                l.Add("這台車附贈免費彈射座椅");
                break;
            case FailKind.PassengerInjured:
                l.Add("急煞的時候，臉比車子先停下來");
                l.Add(WhoHurt() + "：「下次我自己帶安全帽。」");
                l.Add("怪天鎮急診室：「又是你們？」");
                if (TestDriveSession.Blueprint == null || TestDriveSession.Blueprint.equip == null || !TestDriveSession.Blueprint.equip.airbag)
                    l.Add("安全氣囊：「我很便宜的。」");
                break;
            case FailKind.CargoLost:
                l.Add("比車子還早到目的地");
                l.Add("「固定」配備：「早就叫你裝我了。」");
                l.Add("貨物決定自己走");
                break;
            case FailKind.PassengerComfort:
                l.Add("坐起來像在洗衣機裡");
                l.Add(WhoFailed() + "：「下次我自己走路。」");
                l.Add("這趟比雲霄飛車還刺激");
                break;
            case FailKind.CargoBroken:
                l.Add(FirstCargoFailed().Contains("蛋") ? "今天晚餐改吃炒蛋" : "震到連形狀都認不出來");
                l.Add("坑洞路一個也沒放過");
                l.Add("懸吊：「我在配備欄裡等你。」");
                break;
            case FailKind.CargoWet:
                l.Add("怪天鎮的雨從來不遲到");
                l.Add("車頂：「我就在零件欄，你沒選我。」");
                l.Add("現在可以直接拿來泡茶");
                break;
            case FailKind.Flipped:
                bool wind = level.Monitor != null && level.Monitor.LastFlipContext == "wind";
                l.Add(wind ? "陣風一吹，像紙箱一樣倒了" : "轉彎太急，甩成陀螺");
                l.Add(Client + "：「我是叫你轉彎，不是翻身。」");
                l.Add("重心：「我太高了，我知道。」");
                if (level.commission != null && level.commission.vehicleClass == VehicleClass.Motorcycle)
                    l.Add("咦，好像會外拋耶");   // 機車翻車限定
                break;
            case FailKind.HitPedestrian:
                if (level.KidCounter)   // 1/3 彩蛋：小孩反擊，只出這一句
                {
                    l.Add("小孩：「對不起，我爸爸暑假帶我去學跆拳道。」");
                    break;
                }
                l.Add("小孩沒事，但你的評價有事");
                l.Add("躲雨的小孩跑得比你煞車快");
                break;
            case FailKind.CarBroken:
                l.Add("零件撒了一路，像在下零件雨");
                l.Add("這台車決定提早退休");
                break;
            case FailKind.Fell:
                l.Add("連怪天鎮的天氣都管不到那裡");
                break;
        }
        if (l.Count == 0) l.Add(Client + " 看著你，說不出話");
        return l;
    }

    // 舒適度最低的那一位
    string WhoHurt()
    {
        var m = level.Monitor;
        if (m == null || m.riders.Count == 0) return Client;
        var w = m.riders[0];
        foreach (var r in m.riders) if (r.hurt > w.hurt) w = r;
        return w.spec.name;
    }

    string WhoFailed()
    {
        var m = level.Monitor;
        if (m == null || m.riders.Count == 0) return Client;
        var w = m.riders[0];
        foreach (var r in m.riders) if (r.comfort < w.comfort) w = r;
        return w.spec.name;
    }

    // 完整度最低的那件貨
    string FirstCargoFailed()
    {
        var m = level.Monitor;
        if (m == null || m.loads.Count == 0) return FirstCargo;
        var w = m.loads[0];
        foreach (var l in m.loads) if (l.integrity < w.integrity) w = l;
        return w.spec.name;
    }
}
