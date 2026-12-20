using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 物理痛點診斷書：把這一趟的數據翻成「為什麼失敗、下次怎麼改」。
///   Cards()：結算畫面用的最多 3 張問題卡（圖示＋一句原因＋一句建議）
///   Build()：完整數據清單（結算畫面按「詳細數據」才看得到）
/// </summary>
public static class Diagnosis
{
    public struct Card
    {
        public UiIcon icon;
        public string pic;   // 有填就用 UiPics 的圖（取代 icon）
        public Color color;
        public string title;
        public string detail;
        public string fix;
    }

    static readonly Color Bad = new Color(0.85f, 0.30f, 0.25f);
    static readonly Color Warn = new Color(0.90f, 0.60f, 0.15f);
    static readonly Color Good = new Color(0.25f, 0.65f, 0.35f);

    // ───────── 問題卡 ─────────

    public static List<Card> Cards(LevelRunner lv)
    {
        var list = new List<Card>();
        var m = lv.Monitor;
        var spec = lv.Spec;
        if (!lv.Success) list.Add(FailCard(lv));

        // 還有誰不舒服（失敗卡已經講過的那位不重複）
        foreach (var r in m.riders)
        {
            if (list.Count >= 3) break;
            if (r.comfort >= 60f) continue;
            if (!lv.Success && lv.FailReason == FailKind.PassengerComfort && r.comfort <= 0f) continue;
            string why = Worst(r.lossBump, r.lossBrake, r.lossRain);
            list.Add(new Card
            {
                icon = IconKit.Face(r.comfort), color = Warn,
                title = r.spec.name + " 不太舒服",
                detail = "舒適度 " + r.comfort.ToString("0") + "%" + (why != null ? "，主要是" + why : ""),
                fix = RiderFix(why)
            });
        }
        foreach (var l in m.loads)
        {
            if (list.Count >= 3) break;
            if (l.integrity >= 60f) continue;
            if (!lv.Success && l.integrity <= 0f &&
                (lv.FailReason == FailKind.CargoBroken || lv.FailReason == FailKind.CargoWet)) continue;
            string why = Worst(l.lossBump, l.lossBrake, l.lossRain);
            list.Add(new Card
            {
                icon = why == "淋雨" ? UiIcon.Rain : UiIcon.Cargo, color = Warn,
                title = l.spec.name + " 受損",
                detail = "完整度 " + l.integrity.ToString("0") + "%" + (why != null ? "，主要是" + why : ""),
                fix = CargoFix(why, l.secured)
            });
        }

        if (!spec.allMustOk && list.Count < 3)
        {
            var o = lv.commission.Order;
            var miss = new List<string>();
            if (o.musts != null)
                for (int i = 0; i < o.musts.Length; i++)
                    if (!spec.mustOk[i]) miss.Add(OrderText.Name(o.musts[i].stat) + " " + spec.stats[o.musts[i].stat].ToString("0.#") + "/" + o.musts[i].value.ToString("0.#"));
            list.Add(new Card { icon = UiIcon.Car, pic = UiPics.OrderList, color = Bad, title = "必須條件沒達到", detail = string.Join("、", miss) + "（算差評）", fix = "回車廠照「必須」換零件" });
        }

        if (lv.Success)
        {
            if (spec.matchPercent < 70f && list.Count < 3)
                list.Add(new Card { icon = UiIcon.Car, pic = UiPics.OrderList, color = Warn, title = "需求符合度 " + Mathf.RoundToInt(spec.matchPercent) + "%",
                                    detail = "低於 70%，少一顆星", fix = "照委託的「希望」性能換零件" });
            if (lv.Elapsed > lv.TargetTime && list.Count < 3)
                list.Add(new Card { icon = UiIcon.Clock, color = Warn, title = "超時",
                                    detail = Clock(lv.Elapsed) + " / 目標 " + Clock(lv.TargetTime), fix = "路熟了可以開快一點（準時 +5 點）" });
            if (list.Count == 0)
                list.Add(new Card { icon = UiIcon.FaceHappy, color = Good, title = "完美送達",
                                    detail = "乘客舒服、貨物完好", fix = "接下一位委託吧" });
        }
        if (list.Count > 3) list.RemoveRange(3, list.Count - 3);
        return list;
    }

    static Card FailCard(LevelRunner lv)
    {
        var m = lv.Monitor;
        var p = lv.Profile;
        var c = new Card { color = Bad, detail = lv.FailDetail };
        switch (lv.FailReason)
        {
            case FailKind.PassengerComfort:
            {
                TripMonitor.Rider worst = null;
                foreach (var r in m.riders) if (worst == null || r.comfort < worst.comfort) worst = r;
                string why = worst != null ? Worst(worst.lossBump, worst.lossBrake, worst.lossRain) : null;
                c.icon = UiIcon.FaceSad;
                c.title = (worst != null ? worst.spec.name : "乘客") + " 受不了了";
                c.detail = "舒適度歸零" + (why != null ? "，主要是" + why : "");
                c.fix = RiderFix(why);
                break;
            }
            case FailKind.PassengerEjected:
            {
                TripMonitor.Rider who = null;
                // 被甩出去的那位（外觀已經脫離車子、有 Rigidbody）；找不到才用 G 力最大的
                foreach (var r in m.riders) if (r.visual != null && r.visual.GetComponent<Rigidbody>() != null) { who = r; break; }
                if (who == null) foreach (var r in m.riders) if (who == null || r.peakG > who.peakG) who = r;
                c.icon = UiIcon.FaceDizzy;
                c.title = (who != null ? who.spec.name : "乘客") + " 飛出去了";
                c.fix = "減速，別撞到東西（撞得太猛，連安全帶都拉不住）";
                break;
            }
            case FailKind.PassengerInjured:
            {
                TripMonitor.Rider who = null;
                foreach (var r in m.riders) if (who == null || r.hurt > who.hurt) who = r;
                c.icon = UiIcon.FaceDizzy;
                c.title = (who != null ? who.spec.name : "乘客") + " 受傷了";
                c.detail = "急煞或撞擊太猛" + (who != null ? "（最大 " + who.peakG.ToString("0.0") + " G，耐受 " + who.spec.ejectG.ToString("0.0") + " G）" : "");
                c.fix = "提早減速、別撞東西；配備「安全氣囊」受傷減半";
                break;
            }
            case FailKind.CargoLost:
            {
                TripMonitor.Load which = null;
                foreach (var l in m.loads) if (!l.secured && (which == null || l.peakG > which.peakG)) which = l;
                c.icon = UiIcon.Cargo;
                c.title = (which != null ? which.spec.name : "貨物") + " 飛出車外";
                c.fix = "配備「固定」Lv1 以上";
                break;
            }
            case FailKind.CargoBroken:
            case FailKind.CargoWet:
            {
                TripMonitor.Load which = null;
                foreach (var l in m.loads) if (which == null || l.integrity < which.integrity) which = l;
                bool wet = lv.FailReason == FailKind.CargoWet;
                c.icon = wet ? UiIcon.Rain : UiIcon.Cargo;
                c.title = (which != null ? which.spec.name : "貨物") + (wet ? " 淋濕了" : " 被震壞了");
                c.fix = wet ? "載物籃上方加主體或薄板當車頂" : "升級「懸吊」或「固定」Lv2、坑洞路減速";
                break;
            }
            case FailKind.Flipped:
                c.icon = UiIcon.CarFlip;
                c.title = "翻車了";
                if (m.LastFlipContext == "wind")
                {
                    c.detail = "被陣風吹翻（受風 " + p.windArea.ToString("0.0") + " m²）";
                    c.fix = "裝尾翼、把車身做低、加寬輪距";
                }
                else
                {
                    c.detail = "重心太高（穩定比 " + p.TipRatio.ToString("0.0") + "，低於 1.5 容易翻）";
                    c.fix = "降低重心、引擎放低、加寬輪距";
                }
                break;
            case FailKind.HitPedestrian:
                c.icon = UiIcon.FaceSad;
                c.title = "撞到小孩";
                c.fix = "小孩路段減速到 20 km/h 以下";
                break;
            case FailKind.CarBroken:
                c.icon = UiIcon.Car;
                c.title = "車子撞壞了";
                c.fix = "用主體包住引擎和輪胎";
                break;
            case FailKind.Fell:
                c.icon = UiIcon.CarFlip;
                c.title = "掉出地圖";
                c.fix = "按 R 整趟重來";
                break;
            default:
                c.icon = UiIcon.Car;
                c.title = "任務失敗";
                c.fix = "";
                break;
        }
        return c;
    }

    static string RiderFix(string why)
    {
        switch (why)
        {
            case "顛簸": return "加避震懸吊、坑洞路減速";
            case "急煞／急轉": return "提早減速、平順地煞車";
            case "淋雨": return "座位上方加主體或薄板當車頂";
        }
        return "升級「懸吊」、開慢一點";
    }

    static string CargoFix(string why, bool secured)
    {
        switch (why)
        {
            case "顛簸": return "升級「懸吊」、坑洞路減速";
            case "急煞／急轉": return secured ? "提早減速、平順地煞車" : "配備「固定」Lv1 以上";
            case "淋雨": return "載物籃上方加主體或薄板當車頂";
        }
        return "升級「懸吊」、開慢一點";
    }

    // ───────── 完整數據 ─────────

    public static List<string> Build(LevelRunner lv)
    {
        var lines = new List<string>();
        var m = lv.Monitor;
        var p = lv.Profile;
        int susp = Mathf.RoundToInt(p.suspension);
        string gsText = Mathf.RoundToInt(p.GScale * 100f) + "%";

        // 組裝規格（需求符合度、必須條件）
        var spec = lv.Spec;
        var o = lv.commission.Order;
        var mustText = new List<string>();
        if (o.musts != null)
            for (int i = 0; i < o.musts.Length; i++)
                mustText.Add(OrderText.Name(o.musts[i].stat) + " " + spec.stats[o.musts[i].stat].ToString("0.#") + "/≥" + o.musts[i].value.ToString("0.#") + (spec.mustOk[i] ? " ○" : " ×"));
        lines.Add("【組裝規格】需求符合度 " + Mathf.RoundToInt(spec.matchPercent) + "%" + (mustText.Count > 0 ? "；必須：" + string.Join("、", mustText) : "") +
                  (spec.allMustOk ? "" : "　→ 必須條件沒達到，算差評"));

        if (!lv.Success)
        {
            lines.Add("【失敗原因】" + lv.FailDetail);
            lines.Add("【建議】" + Advice(lv));
        }

        // 每個路段發生了什麼
        foreach (var h in lv.hazards)
        {
            if (!h.Entered) { lines.Add("・" + h.Title + "：還沒開到"); continue; }
            switch (h.spec.kind)
            {
                case HazardKind.Bumps:
                    lines.Add("・" + h.Title + "：最大顛簸 " + h.PeakVerticalG.ToString("0.00") + " G，避震後傳進車內剩 " +
                              (h.PeakVerticalG * p.GScale).ToString("0.00") + " G（懸吊 Lv" + susp + "，剩 " + gsText + "）");
                    break;
                case HazardKind.KidCrossing:
                case HazardKind.SuddenStop:
                    var ss = h as SuddenStopHazard;
                    if (ss != null && ss.Blasted) { lines.Add("・" + h.Title + "：前車被波動拳轟飛了，急煞沒發生"); break; }
                    lines.Add("・" + h.Title + "：最大煞車／轉向 " + h.PeakHorizontalG.ToString("0.00") + " G");
                    break;
                case HazardKind.Rain:
                    lines.Add("・" + h.Title + "：在雨中 " + h.SecondsInside.ToString("0") + " 秒；座位有遮 " + p.coveredSeats + "/" + p.seats +
                              "，載物籃有遮 " + p.coveredCargo + "/" + p.cargoSlots);
                    break;
                case HazardKind.SideWind:
                    var w = h as WindHazard;
                    lines.Add("・" + h.Title + "：受風面積 " + p.windArea.ToString("0.0") + " m²，最大側推 " + (w != null ? w.PeakForce.ToString("0") : "?") +
                              " N，車身最大傾斜 " + (w != null ? w.PeakRoll.ToString("0") : "?") + "°");
                    break;
                case HazardKind.FallingBarrels:
                    lines.Add("・" + h.Title + "：最大衝擊 " + Mathf.Max(h.PeakVerticalG, h.PeakHorizontalG).ToString("0.00") + " G");
                    break;
            }
        }

        // 乘客與貨物
        foreach (var r in m.riders)
        {
            string worst = Worst(r.lossBump, r.lossBrake, r.lossRain);
            lines.Add("・" + r.spec.name + "：舒適度 " + r.comfort.ToString("0") + "%（耐受 " + r.spec.comfortG.ToString("0.00") + " G，最高承受 " +
                      r.peakG.ToString("0.00") + " G" + (worst != null ? "，主要扣分：" + worst : "") + (r.wetSeconds > 0.5f ? "，淋雨 " + r.wetSeconds.ToString("0") + " 秒" : "") + "）");
        }
        foreach (var l in m.loads)
        {
            string worst = Worst(l.lossBump, l.lossBrake, l.lossRain);
            lines.Add("・" + l.spec.name + "：完整度 " + l.integrity.ToString("0") + "%" + (l.secured ? "（有固定）" : "（沒有固定）") +
                      (worst != null ? "，主要損壞：" + worst : ""));
        }

        lines.Add("・車輛：重心 " + p.comHeight.ToString("0.00") + " m、輪距 " + p.trackWidth.ToString("0.0") + " m（穩定比 " + p.TipRatio.ToString("0.0") +
                  "）、受風 " + p.windArea.ToString("0.0") + " m²、懸吊 Lv" + susp);

        if (lv.Success)
        {
            lines.Add("・用時 " + Clock(lv.Elapsed) + "（目標 " + Clock(lv.TargetTime) + "）" + (lv.Elapsed <= lv.TargetTime ? "　準時 bonus +5" : "　超時"));
            if (spec.matchPercent < 70f) lines.Add("・需求符合度低於 70%，少一顆星：照委託的「希望」性能調整零件。");
            if (m.MinComfort < 60f || m.MinIntegrity < 60f) lines.Add("・舒適度或貨物低於 60%，少一顆星。" + Advice(lv));
        }
        return lines;
    }

    static string Worst(float bump, float brake, float rain)
    {
        float max = Mathf.Max(bump, Mathf.Max(brake, rain));
        if (max < 1f) return null;
        if (max == bump) return "顛簸";
        if (max == brake) return "急煞／急轉";
        return "淋雨";
    }

    public static string Clock(float s)
    {
        int t = Mathf.Max(0, Mathf.RoundToInt(s));
        return (t / 60) + ":" + (t % 60).ToString("00");
    }

    static string Advice(LevelRunner lv)
    {
        var p = lv.Profile;
        var m = lv.Monitor;
        switch (lv.FailReason)
        {
            case FailKind.PassengerComfort:
            {
                float bump = 0, brake = 0, rain = 0;
                foreach (var r in m.riders) { bump += r.lossBump; brake += r.lossBrake; rain += r.lossRain; }
                if (rain >= bump && rain >= brake) return "座位上方沒有遮蔽，淋雨很不舒服。在座位正上方加主體或薄板當車頂（注意受風面積會變大）。";
                if (bump >= brake) return "顛簸傳到乘客太多。升級「懸吊」配備（目前 Lv" + Mathf.RoundToInt(p.suspension) + "，顛簸剩 " + Mathf.RoundToInt(p.GScale * 100f) + "%），或在坑洞路段減速。";
                return "急煞、急轉太多。提早減速、平順地煞車；車子太重也會煞不住。";
            }
            case FailKind.PassengerEjected:
                return "撞得非常猛（超過乘客耐受的 2 倍多），連安全帶都拉不住。降低速度、避開障礙物。";
            case FailKind.PassengerInjured:
                return "急煞或撞擊的 G 力超過乘客耐受，乘客撞到受傷。提早減速、平順地煞車、避開障礙物；配備「安全氣囊」可以讓受傷減半。";
            case FailKind.CargoLost:
                return "急煞時貨物沒固定就會飛出去。在「配備」分頁把「固定」升到 Lv1 以上。";
            case FailKind.CargoBroken:
                return "貨物怕震。升級「懸吊」，或「固定」升到 Lv2，或在顛簸路段、急煞前先減速。";
            case FailKind.CargoWet:
                return "貨物怕水，載物籃正上方要有主體或薄板遮著。";
            case FailKind.Flipped:
                if (m.LastFlipContext == "wind")
                    return "在陣風帶被吹翻：受風面積 " + p.windArea.ToString("0.0") + " m²、受風中心高 " + p.windCenterHeight.ToString("0.0") +
                           " m。裝「尾翼」、把東西放低、加寬輪距。";
                return "重心太高（" + p.comHeight.ToString("0.00") + " m，穩定比 " + p.TipRatio.ToString("0.0") + "，低於 1.5 很容易翻）。降低車身、引擎放低、加寬輪距，過彎前減速。";
            case FailKind.HitPedestrian:
                return "小孩路段要減速到 20 km/h 以下，小孩衝出來時才煞得住。";
            case FailKind.CarBroken:
                return "撞擊把關鍵零件撞掉了。避開障礙物，或用主體包住引擎和輪胎附近。";
            case FailKind.Fell:
                return "車子離開道路掉下去了。";
        }
        return "";
    }
}
