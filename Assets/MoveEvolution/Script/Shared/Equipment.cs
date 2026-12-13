using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 固定配件（不佔格子，在車廠「配備」分頁選，存在藍圖裡）。
///   大的（分等級，影響基礎數值）：操縱 Lv0–3、懸吊 Lv0–3、固定 Lv0–2
///   小的（勾選，對付特定天氣或狀況）：大燈、雨刷、尾翼、涉水管、保險桿、喇叭、安全氣囊
/// 每一級、每一個都要佔負荷，所以不能全部裝滿，要看訂單挑。
/// 外觀由 CarShell 自動裝在該裝的地方；效果在 VehicleProfile、TripMonitor、CityWeather、VehicleDriver。
/// </summary>
[System.Serializable]
public class Equipment
{
    public int steer;     // 操縱 0–3：靈活、穩定、方向盤轉得比較多
    public int susp;      // 懸吊 0–3：舒適、顛簸傳進車內比較少
    public int secure;    // 固定 0–2：1 = 急煞時貨物不會飛出去；2 = 貨物也比較不怕震
    public bool lights, wiper, spoiler, snorkel, bumper, horn, airbag;

    public Equipment Clone() { return (Equipment)MemberwiseClone(); }
}

public static class EquipmentCatalog
{
    // ── 大的（等級）──
    public static readonly string[] BigNames = { "操縱", "懸吊", "固定" };
    public static readonly int[] BigMax = { 3, 3, 2 };
    public static readonly float[] BigLoad = { 1f, 1f, 0.5f };   // 每一級佔的負荷
    public static readonly string[] BigDesc =
    {
        "每一級：靈活 +1、穩定 +1，方向盤轉得比較多",
        "每一級：穩定 +1、舒適 +1，坑洞的顛簸傳進車內比較少",
        "Lv1：急煞時貨物不會飛出去　Lv2：貨物也比較不怕震",
    };
    public static readonly UiIcon[] BigIcons = { UiIcon.Car, UiIcon.FaceHappy, UiIcon.Cargo };

    // ── 小的（勾選）──
    public static readonly string[] SmallNames = { "大燈", "雨刷", "尾翼", "涉水管", "保險桿", "喇叭", "安全氣囊" };
    public static readonly float[] SmallLoad = { 0.5f, 0.5f, 1f, 0.5f, 1f, 0.5f, 1f };
    public static readonly string[] SmallDesc =
    {
        "雷雨、起霧時看得比較遠",
        "大雨時擋風玻璃比較看得清楚",
        "強風比較不會被吹翻（受風面積 -25%、穩定 +1）",
        "淹水路段引擎比較不會進水（先裝起來帥）",
        "撞到東西比較不會壞（耐撞 +25%）",
        "叭——！（搞笑擔當）",
        "撞擊、急煞時乘客受的傷減半",
    };

    public static int GetBig(Equipment e, int i) { return i == 0 ? e.steer : i == 1 ? e.susp : e.secure; }
    public static void SetBig(Equipment e, int i, int v)
    {
        v = Mathf.Clamp(v, 0, BigMax[i]);
        if (i == 0) e.steer = v; else if (i == 1) e.susp = v; else e.secure = v;
    }

    public static bool GetSmall(Equipment e, int i)
    {
        switch (i)
        {
            case 0: return e.lights;
            case 1: return e.wiper;
            case 2: return e.spoiler;
            case 3: return e.snorkel;
            case 4: return e.bumper;
            case 5: return e.horn;
            default: return e.airbag;
        }
    }

    public static void SetSmall(Equipment e, int i, bool v)
    {
        switch (i)
        {
            case 0: e.lights = v; break;
            case 1: e.wiper = v; break;
            case 2: e.spoiler = v; break;
            case 3: e.snorkel = v; break;
            case 4: e.bumper = v; break;
            case 5: e.horn = v; break;
            default: e.airbag = v; break;
        }
    }

    /// <summary>配備一共佔多少負荷。</summary>
    public static float Load(Equipment e)
    {
        if (e == null) return 0f;
        float s = 0f;
        for (int i = 0; i < BigNames.Length; i++) s += GetBig(e, i) * BigLoad[i];
        for (int i = 0; i < SmallNames.Length; i++) if (GetSmall(e, i)) s += SmallLoad[i];
        return s;
    }

    /// <summary>
    /// 把配備當成「看不見的零件」：性能和負荷照零件一樣加總（VehicleStats、訂單檢查直接沿用）。
    /// </summary>
    public static List<PartDef> Defs(Equipment e)
    {
        var list = new List<PartDef>();
        if (e == null) return list;
        if (e.steer > 0) list.Add(new PartDef { type = PartType.Special, displayName = "操縱 Lv" + e.steer, agility = e.steer, stability = e.steer, load = e.steer * BigLoad[0] });
        if (e.susp > 0) list.Add(new PartDef { type = PartType.Special, displayName = "懸吊 Lv" + e.susp, stability = e.susp, comfort = e.susp, load = e.susp * BigLoad[1], suspension = e.susp });
        if (e.secure > 0) list.Add(new PartDef { type = PartType.Special, displayName = "固定 Lv" + e.secure, load = e.secure * BigLoad[2] });
        for (int i = 0; i < SmallNames.Length; i++)
        {
            if (!GetSmall(e, i)) continue;
            var d = new PartDef { type = PartType.Special, displayName = SmallNames[i], load = SmallLoad[i] };
            if (i == 2) d.stability = 1f;   // 尾翼
            list.Add(d);
        }
        return list;
    }

    /// <summary>開車手感：操縱等級決定方向盤最多轉幾度；保險桿讓車子比較耐撞。</summary>
    public static void ApplyToDriver(VehicleDriver d, Equipment e)
    {
        if (d == null || e == null) return;
        d.maxSteerAngle = 24f + 4f * e.steer;   // Lv0 24°、Lv1 28°、Lv2 32°、Lv3 36°
        if (e.bumper) d.strengthMultiplier *= 1.25f;
    }
}
