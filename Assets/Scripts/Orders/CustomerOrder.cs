using UnityEngine;

using System.Collections.Generic;

// 顧客訂單（初稿）：
//   車型（汽車／機車）→ 組裝時的尺寸紅框
//   主體上限 → 主體最多幾格（主體決定負荷上限，等於限制能裝多少零件）
//   必須條件 → 沒達到就是差評（評分系統之後做）
//   性能目標＋權重（合計 100%）→ 需求符合度 = Σ min(實際 ÷ 目標, 1) × 權重
// 之後再加：路線。數值都是初稿，之後用試算表調。

public enum VehicleClass { Car, Motorcycle }

[System.Serializable]
public struct SizeLimit
{
    public int width;    // 左右（x），格數
    public int height;   // 上下（y），格數，從地面算起
    public int length;   // 前後（z），格數
    public SizeLimit(int w, int h, int l) { width = w; height = h; length = l; }
}

public static class VehicleClasses
{
    // 尺寸上限（半格網格：1 格 = 0.5 m，主體 2×2×2）。要調數字改這裡就好。
    // 長度刻意放寬一點，讓玩家有空間加零件。
    public static SizeLimit Limit(VehicleClass c)
    {
        switch (c)
        {
            case VehicleClass.Motorcycle: return new SizeLimit(6, 8, 10);   // 寬 6、高 8（後貨架可以疊高）、長 10
            default:                      return new SizeLimit(10, 8, 16);  // 寬 10、高 8、長 16（乘客改真人大小：地面 1＋底盤 1＋座椅 4＋頭頂 1＋屋頂薄板 1；原本 6 蓋不了屋頂）
        }
    }

    public static string Name(VehicleClass c) { return c == VehicleClass.Motorcycle ? "機車" : "汽車"; }

    public static string Describe(VehicleClass c)
    {
        var l = Limit(c);
        return Name(c) + "：寬 ≤ " + l.width + "、高 ≤ " + l.height + "、長 ≤ " + l.length + " 格";
    }
}

/// <summary>一項性能條件。stat 是 VehicleStats 的索引：0 速度、1 靈活、2 穩定、3 容納、4 舒適。</summary>
[System.Serializable]
public struct StatReq
{
    public int stat;
    public float value;   // 必須條件：最低值；目標：目標值
    public int weight;    // 只有目標用（百分比）
    public StatReq(int stat, float value, int weight = 0) { this.stat = stat; this.value = value; this.weight = weight; }
}

[System.Serializable]
public class CustomerOrder
{
    public string customer;
    public string request;
    public VehicleClass vehicleClass;
    public int maxBody;            // 主體最多幾格
    public StatReq[] musts;        // 必須條件
    public StatReq[] targets;      // 性能目標（權重合計 100）
}

// 五項性能的索引，寫訂單比較好讀
public static class StatId
{
    public const int Speed = 0, Agility = 1, Stability = 2, Capacity = 3, Comfort = 4;
}

/// <summary>拿目前的車檢查訂單：主體數、必須條件、需求符合度。</summary>
public struct OrderCheck
{
    public int bodyCount;
    public VehicleStats stats;
    public bool bodyOk;
    public bool[] mustOk;
    public bool allMustOk;
    public float matchPercent;     // 0–100

    public static OrderCheck Evaluate(CustomerOrder o, IEnumerable<PartDef> parts)
    {
        var list = new List<PartDef>();
        int bodies = 0;
        foreach (var d in parts)
        {
            if (d == null) continue;
            list.Add(d);
            if (d.type == PartType.Body) bodies++;
        }
        var r = new OrderCheck { bodyCount = bodies, stats = VehicleStats.From(list) };
        r.bodyOk = o == null || o.maxBody <= 0 || bodies <= o.maxBody;
        int n = o != null && o.musts != null ? o.musts.Length : 0;
        r.mustOk = new bool[n];
        r.allMustOk = true;
        for (int i = 0; i < n; i++)
        {
            r.mustOk[i] = r.stats[o.musts[i].stat] + 0.001f >= o.musts[i].value;
            if (!r.mustOk[i]) r.allMustOk = false;
        }
        float score = 0f;
        if (o != null && o.targets != null)
            foreach (var t in o.targets)
                if (t.value > 0f) score += Mathf.Min(r.stats[t.stat] / t.value, 1f) * t.weight;
        r.matchPercent = score;
        return r;
    }

    public static OrderCheck Evaluate(CustomerOrder o, CarBlueprint bp)
    {
        var parts = new List<PartDef>();
        if (bp != null)
        {
            foreach (var b in bp.blocks) parts.Add(CarLibrary.FindPart(b.part));
            parts.AddRange(EquipmentCatalog.Defs(bp.equip));   // 固定配件也算性能
            parts.AddRange(EquipmentCatalog.MatDefs(bp));      // 每一塊的材質
        }
        return Evaluate(o, parts);
    }
}

public static class OrderText
{
    public static string Name(int stat) { return VehicleStats.Names[Mathf.Clamp(stat, 0, 4)]; }

    static string Num(float v) { return v.ToString("0.#"); }

    /// <summary>訂單詳情用的條件說明。</summary>
    public static string Requirements(CustomerOrder o)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("<b>主體上限</b>　").Append(o.maxBody).Append(" 格\n");
        sb.Append("<b>必須</b>　");
        if (o.musts == null || o.musts.Length == 0) sb.Append("無");
        else for (int i = 0; i < o.musts.Length; i++)
            sb.Append(i > 0 ? "、" : "").Append(Name(o.musts[i].stat)).Append(" ≥ ").Append(Num(o.musts[i].value));
        sb.Append("\n<b>希望</b>　");
        if (o.targets != null)
            for (int i = 0; i < o.targets.Length; i++)
                sb.Append(i > 0 ? "、" : "").Append(Name(o.targets[i].stat)).Append(" ").Append(Num(o.targets[i].value))
                  .Append("（").Append(o.targets[i].weight).Append("%）");
        return sb.ToString();
    }

    /// <summary>組裝時的即時檢查表。</summary>
    public static string Checklist(CustomerOrder o, OrderCheck c)
    {
        const string ok = "#7be08a", bad = "#ff7a6e";
        var sb = new System.Text.StringBuilder();
        sb.Append("<b>").Append(o.customer).Append("｜").Append(VehicleClasses.Name(o.vehicleClass)).Append("</b>\n");
        sb.Append("<color=").Append(c.bodyOk ? ok : bad).Append(">主體 ").Append(c.bodyCount).Append(" / ").Append(o.maxBody).Append("</color>\n");
        if (o.musts != null && o.musts.Length > 0)
        {
            sb.Append("必須\n");
            for (int i = 0; i < o.musts.Length; i++)
            {
                var m = o.musts[i];
                sb.Append("<color=").Append(c.mustOk[i] ? ok : bad).Append(">　").Append(c.mustOk[i] ? "○ " : "× ")
                  .Append(Name(m.stat)).Append(" ").Append(Num(c.stats[m.stat])).Append(" / ≥ ").Append(Num(m.value)).Append("</color>\n");
            }
        }
        if (o.targets != null && o.targets.Length > 0)
        {
            sb.Append("希望（權重）\n");
            foreach (var t in o.targets)
            {
                bool met = c.stats[t.stat] + 0.001f >= t.value;
                sb.Append(met ? "<color=" + ok + ">" : "").Append("　").Append(Name(t.stat)).Append(" ")
                  .Append(Num(c.stats[t.stat])).Append(" / ").Append(Num(t.value)).Append("（").Append(t.weight).Append("%）")
                  .Append(met ? "</color>" : "").Append("\n");
            }
        }
        sb.Append("<b>需求符合度 ").Append(Mathf.RoundToInt(c.matchPercent)).Append("%</b>");
        return sb.ToString();
    }
}

public static class OrderBook
{
    public static readonly CustomerOrder[] Orders =
    {
        // 主體上限 ≈「剛好達到必須條件」再多 6–9 格負荷；要拿滿分則需要比上限多一點，得取捨。
        new CustomerOrder {
            customer = "林太太", request = "每天接兩個小孩放學，最在乎舒適與穩定", vehicleClass = VehicleClass.Car,
            maxBody = 19,
            musts   = new[] { new StatReq(StatId.Capacity, 3) },
            targets = new[] { new StatReq(StatId.Comfort, 7, 35), new StatReq(StatId.Stability, 5, 30), new StatReq(StatId.Capacity, 4, 20),
                              new StatReq(StatId.Speed, 3, 10), new StatReq(StatId.Agility, 2, 5) } },
        new CustomerOrder {
            customer = "外送員阿傑", request = "在商業區的小巷裡穿梭送餐，要夠靈活", vehicleClass = VehicleClass.Motorcycle,
            maxBody = 12,
            musts   = new[] { new StatReq(StatId.Speed, 3) },
            targets = new[] { new StatReq(StatId.Speed, 6, 40), new StatReq(StatId.Agility, 5, 40), new StatReq(StatId.Stability, 3, 20) } },
        new CustomerOrder {
            customer = "陳老師", request = "週末載社團學生和器材去休閒區露營", vehicleClass = VehicleClass.Car,
            maxBody = 24,
            musts   = new[] { new StatReq(StatId.Capacity, 4) },
            targets = new[] { new StatReq(StatId.Capacity, 7, 35), new StatReq(StatId.Stability, 4, 25), new StatReq(StatId.Comfort, 5, 20),
                              new StatReq(StatId.Speed, 4, 20) } },
        new CustomerOrder {
            customer = "王阿嬤", request = "每天早上騎去市場買菜，坐起來要舒服", vehicleClass = VehicleClass.Motorcycle,
            maxBody = 13,
            musts   = new[] { new StatReq(StatId.Comfort, 2) },
            targets = new[] { new StatReq(StatId.Comfort, 8, 50), new StatReq(StatId.Stability, 4, 30), new StatReq(StatId.Speed, 2, 20) } },
        new CustomerOrder {
            customer = "港口阿明", request = "在港口和工業區之間載貨，越能裝越好", vehicleClass = VehicleClass.Car,
            maxBody = 28,
            musts   = new[] { new StatReq(StatId.Capacity, 5), new StatReq(StatId.Stability, 2) },
            targets = new[] { new StatReq(StatId.Capacity, 9, 40), new StatReq(StatId.Stability, 5, 30), new StatReq(StatId.Speed, 4, 20),
                              new StatReq(StatId.Comfort, 3, 10) } },
    };

    static CustomerOrder current;

    /// <summary>自由組裝：沒有訂單（Current 回傳 null → 沒有尺寸紅框、主體上限、需求檢查）。</summary>
    public static bool Free;

    // 還沒接單時預設第一張，組裝時一定有紅框可以參考（自由組裝除外）
    public static CustomerOrder Current
    {
        get { if (Free) return null; if (current == null) current = Orders[0]; return current; }
        set { current = value; }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset() { current = null; Free = false; }
}
