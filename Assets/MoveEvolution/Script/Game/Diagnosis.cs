using System.Collections.Generic;
using UnityEngine;

/// <summary>物理痛點診斷書：把這一趟的數據翻成「為什麼失敗、下次怎麼改」。</summary>
public static class Diagnosis
{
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
                              (h.PeakVerticalG * p.GScale).ToString("0.00") + " G（避震 " + susp + " 個，剩 " + gsText + "）");
                    break;
                case HazardKind.KidCrossing:
                case HazardKind.SuddenStop:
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
            lines.Add("・" + l.spec.name + "：完整度 " + l.integrity.ToString("0") + "%" + (l.secured ? "（有固定網）" : "（沒有固定網）") +
                      (worst != null ? "，主要損壞：" + worst : ""));
        }

        lines.Add("・車輛：重心 " + p.comHeight.ToString("0.00") + " m、輪距 " + p.trackWidth.ToString("0.0") + " m（穩定比 " + p.TipRatio.ToString("0.0") +
                  "）、受風 " + p.windArea.ToString("0.0") + " m²、避震 " + susp + " 個");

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
                if (rain >= bump && rain >= brake) return "座位上方沒有遮蔽，淋雨很不舒服。在座位正上方加防雨棚或主體當車頂（注意受風面積會變大）。";
                if (bump >= brake) return "顛簸傳到乘客太多。加裝避震懸吊（目前 " + Mathf.RoundToInt(p.suspension) + " 個，顛簸剩 " + Mathf.RoundToInt(p.GScale * 100f) + "%），或在施工路段減速。";
                return "急煞、急轉太多。提早減速、平順地煞車；車子太重也會煞不住。";
            }
            case FailKind.PassengerEjected:
                return "瞬間的 G 力太大，多半是撞到東西或高速衝過顛簸。加避震、降低速度、避開障礙物。";
            case FailKind.CargoLost:
                return "在載物籃旁邊（上下左右前後相鄰）加裝固定網。" + (PlayerProgress.IsUnlocked(PartCatalog.Find(PartType.CargoNet)) ? "" : "固定網要 15 點解鎖。");
            case FailKind.CargoBroken:
                return "貨物怕震。加裝避震懸吊，或在顛簸路段、急煞前先減速。";
            case FailKind.CargoWet:
                return "貨物怕水，載物籃正上方要有防雨棚或主體遮著。";
            case FailKind.Flipped:
                if (m.LastFlipContext == "wind")
                    return "在側風區被吹翻：受風面積 " + p.windArea.ToString("0.0") + " m²、受風中心高 " + p.windCenterHeight.ToString("0.0") +
                           " m。拿掉多餘的防雨棚、把東西放低、在底部加配重塊，或加寬輪距。";
                return "重心太高（" + p.comHeight.ToString("0.00") + " m，穩定比 " + p.TipRatio.ToString("0.0") + "，低於 1.5 很容易翻）。降低車身、加配重塊、加寬輪距，過彎前減速。";
            case FailKind.HitPedestrian:
                return "學區要減速到 20 km/h 以下，小孩衝出來時才煞得住。";
            case FailKind.CarBroken:
                return "撞擊把關鍵零件撞掉了。避開障礙物，或用主體包住引擎和輪胎附近。";
            case FailKind.Fell:
                return "車子離開道路掉下去了。";
        }
        return "";
    }
}
