using System.Collections.Generic;
using UnityEngine;

// 委託資料：委託人是誰、身體條件、載什麼、要去哪、路上會遇到什麼。
// 先手做三位當測試；之後的隨機 NPC 產生器只要產生同樣格式的 Commission 就能直接用。

public enum HazardKind
{
    Bumps,           // 施工／坑洞顛簸路：考避震
    KidCrossing,     // 小孩從路口衝出來：考急煞（固定網、乘客耐受）
    Rain,            // 陣雨區：考遮雨
    SideWind,        // 強側風：考受風面積、重心
    FallingBarrels,  // 前方卡車掉瓦斯桶滾過來：考閃避、急煞
    SuddenStop       // 前車急煞（上班堵車）：考跟車距離、急煞
}

[System.Serializable]
public class PassengerSpec
{
    public string name;
    public float comfortG;   // 超過這個 G 力，舒適度開始往下掉
    public float ejectG;     // 瞬間超過這個 G 力，乘客會被震飛（直接失敗）
    public Color color = new Color(0.9f, 0.8f, 0.7f);
    public float height = 1f;   // 外觀用
}

[System.Serializable]
public class CargoSpec
{
    public string name;
    public float fragileG;      // 超過這個 G 力，貨物開始損壞
    public float slideG;        // 沒有固定網時，水平 G 力超過這個值貨物就飛出去
    public bool fearsWater;     // 怕水：淋雨會受潮
    public float mass;          // 實際加在車上的重量（重的貨物會拉高重心）
    public Vector3 size = new Vector3(0.7f, 0.4f, 0.7f);   // 外觀；高的貨物也會多吃風
    public Color color = new Color(0.9f, 0.85f, 0.6f);
}

[System.Serializable]
public class HazardSpec
{
    public HazardKind kind;
    public float at;        // 在路線全長的哪個位置（0~1）
    public float length;    // 影響範圍長度（公尺）
    public float strength = 1f;
}

[System.Serializable]
public class Commission
{
    public int id;
    public string client;          // 委託人
    public string identity;        // 身分（訪談表的欄位）
    public string purpose;         // 出門目的
    public string quote;           // 委託時說的話
    public string bodyNote;        // 身體條件與脆弱指標
    public string destinationName;
    public Vector3 destination;    // 終點附近的位置（會找最近的路口）
    public int requiredReputation; // 口碑達到才會接到這個委託（客源）
    public List<PassengerSpec> passengers = new List<PassengerSpec>();
    public List<CargoSpec> cargo = new List<CargoSpec>();
    public List<HazardSpec> hazards = new List<HazardSpec>();

    // ── 組裝規格（隊友的訂單系統）：車型尺寸紅框、主體上限、必須／希望性能 ──
    public VehicleClass vehicleClass = VehicleClass.Car;
    public int maxBody;
    public StatReq[] musts;
    public StatReq[] targets;

    CustomerOrder order;
    /// <summary>給尺寸紅框、訂單檢查表用的規格（OrderBook.Current 會設成這個）。</summary>
    public CustomerOrder Order
    {
        get
        {
            if (order == null)
                order = new CustomerOrder { customer = client, request = purpose, vehicleClass = vehicleClass,
                                            maxBody = maxBody, musts = musts, targets = targets };
            return order;
        }
    }

    /// <summary>委託看板的詳細說明：規格＋身體條件＋載物＋環境預報。</summary>
    public string Briefing()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(identity + "｜" + purpose);
        sb.AppendLine("<i>「" + quote + "」</i>");
        var l = VehicleClasses.Limit(vehicleClass);
        sb.AppendLine("<b>車型</b>　" + VehicleClasses.Name(vehicleClass) + "　寬 " + l.width + "、高 " + l.height + "、長 " + l.length + " 格");
        sb.AppendLine(OrderText.Requirements(Order));
        sb.AppendLine("<b>身體條件</b>　" + bodyNote);
        foreach (var p in passengers)
            sb.AppendLine("　・" + p.name + "：耐受 " + p.comfortG.ToString("0.00") + " G，瞬間 " + p.ejectG.ToString("0.0") + " G 會被甩出");
        sb.Append("<b>載物</b>　");
        for (int i = 0; i < cargo.Count; i++)
        {
            var g = cargo[i];
            var tags = new List<string>();
            if (g.fragileG < 0.7f) tags.Add("易碎");
            if (g.fearsWater) tags.Add("怕水");
            if (g.size.y >= 1f) tags.Add("高、佔風");
            if (g.mass >= 1.5f) tags.Add("很重");
            sb.Append((i > 0 ? "、" : "") + g.name + (tags.Count > 0 ? "（" + string.Join("、", tags) + "）" : ""));
        }
        sb.AppendLine();
        sb.Append("<b>環境預報</b>　");
        var cats = new List<string>();
        foreach (var cat in new[] { "天氣", "地形", "突發" })
        {
            var names = new List<string>();
            foreach (var h in hazards) if (HazardCategory(h.kind) == cat) names.Add(HazardName(h.kind));
            if (names.Count > 0) cats.Add(cat + "：" + string.Join("、", names));
        }
        sb.AppendLine(string.Join("；", cats));
        sb.AppendLine("<b>目的地</b>　" + destinationName);
        sb.Append("<b>需要</b>　座椅 " + passengers.Count + " 個、載物籃 " + cargo.Count + " 個");
        return sb.ToString();
    }

    public static string HazardName(HazardKind k)
    {
        switch (k)
        {
            case HazardKind.Bumps: return "施工顛簸路面";
            case HazardKind.KidCrossing: return "學區：小孩可能從路口衝出";
            case HazardKind.Rain: return "午後雷陣雨";
            case HazardKind.SideWind: return "強側風";
            case HazardKind.FallingBarrels: return "前方卡車載瓦斯桶";
            case HazardKind.SuddenStop: return "上班車潮，前車走走停停";
        }
        return k.ToString();
    }

    public static string HazardCategory(HazardKind k)
    {
        switch (k)
        {
            case HazardKind.Bumps: return "地形";
            case HazardKind.Rain:
            case HazardKind.SideWind: return "天氣";
            default: return "突發";
        }
    }
}

public static class CommissionBook
{
    static List<Commission> all;

    public static List<Commission> All
    {
        get
        {
            if (all == null) all = Build();
            return all;
        }
    }

    public static Commission Get(int id)
    {
        foreach (var c in All) if (c.id == id) return c;
        return null;
    }

    // 合併後的委託人：組裝規格（車型、主體上限、必須／希望性能）沿用隊友的訂單，
    // 實測內容（乘客、貨物、路況、目的地）沿用委託實測。數值都是初稿。
    static List<Commission> Build()
    {
        var list = new List<Commission>();

        list.Add(new Commission
        {
            id = 1, client = "林阿嬤", identity = "退休、每天買菜", purpose = "買菜順便接孫子放學",
            quote = "阿弟啊，等一下可能會下雨，幫我弄一台好坐、又不會把雞蛋震破的車！",
            bodyNote = "高齡，腰椎不好，顛簸很不舒服；孫子比較耐震，但急煞會嚇到。",
            destinationName = "東邊住宅區（阿嬤家）", destination = new Vector3(59f, 5f, 13f),
            requiredReputation = 0,
            vehicleClass = VehicleClass.Car, maxBody = 19,
            musts = new[] { new StatReq(StatId.Capacity, 3) },
            targets = new[] { new StatReq(StatId.Comfort, 5, 40), new StatReq(StatId.Stability, 4, 30),
                              new StatReq(StatId.Capacity, 3, 20), new StatReq(StatId.Speed, 3, 10) },
            passengers =
            {
                new PassengerSpec { name = "林阿嬤", comfortG = 0.30f, ejectG = 1.2f, color = new Color(0.85f, 0.55f, 0.65f), height = 0.9f },
                new PassengerSpec { name = "孫子", comfortG = 0.45f, ejectG = 1.4f, color = new Color(0.40f, 0.65f, 0.95f), height = 0.7f },
            },
            cargo =
            {
                new CargoSpec { name = "雞蛋和青菜", fragileG = 0.55f, slideG = 0.40f, fearsWater = true, mass = 0.5f,
                                size = new Vector3(0.7f, 0.35f, 0.6f), color = new Color(0.95f, 0.9f, 0.6f) },
            },
            hazards =
            {
                new HazardSpec { kind = HazardKind.Bumps, at = 0.28f, length = 24f },
                new HazardSpec { kind = HazardKind.KidCrossing, at = 0.55f, length = 30f },
                new HazardSpec { kind = HazardKind.Rain, at = 0.80f, length = 60f },
            }
        });

        list.Add(new Commission
        {
            id = 2, client = "外送員阿傑", identity = "外送員", purpose = "在商業區的小巷裡穿梭送熱湯",
            quote = "湯灑出來客人會給負評啦！巷子裡常有小孩衝出來，車子要夠靈活。",
            bodyNote = "年輕騎士很耐震；但整碗熱湯很怕晃、怕雨。",
            destinationName = "西邊商業區（客人家）", destination = new Vector3(-229f, 5f, -129f),
            requiredReputation = 0,
            vehicleClass = VehicleClass.Motorcycle, maxBody = 12,
            musts = new[] { new StatReq(StatId.Speed, 3), new StatReq(StatId.Capacity, 2) },
            targets = new[] { new StatReq(StatId.Speed, 6, 40), new StatReq(StatId.Agility, 5, 40), new StatReq(StatId.Stability, 3, 20) },
            passengers =
            {
                new PassengerSpec { name = "阿傑", comfortG = 0.70f, ejectG = 2.0f, color = new Color(0.2f, 0.7f, 0.4f), height = 1f },
            },
            cargo =
            {
                new CargoSpec { name = "熱湯外送", fragileG = 0.50f, slideG = 0.35f, fearsWater = true, mass = 0.4f,
                                size = new Vector3(0.5f, 0.4f, 0.5f), color = new Color(0.95f, 0.5f, 0.2f) },
            },
            hazards =
            {
                new HazardSpec { kind = HazardKind.SuddenStop, at = 0.30f, length = 35f },
                new HazardSpec { kind = HazardKind.KidCrossing, at = 0.60f, length = 25f },
                new HazardSpec { kind = HazardKind.Rain, at = 0.85f, length = 40f },
            }
        });

        list.Add(new Commission
        {
            id = 3, client = "陳先生", identity = "上班族爸爸", purpose = "接兩個小孩放學，順便把 DIY 衣櫃搬回家",
            quote = "衣櫃很高，路上車又多，拜託不要讓它倒下來壓到小孩。",
            bodyNote = "大人還好；小孩容易暈車。衣櫃又高又重，會拉高整台車的重心。",
            destinationName = "東南山坡住宅區", destination = new Vector3(157f, 10f, -92f),
            requiredReputation = 1,
            vehicleClass = VehicleClass.Car, maxBody = 22,
            musts = new[] { new StatReq(StatId.Capacity, 3), new StatReq(StatId.Stability, 2) },
            targets = new[] { new StatReq(StatId.Stability, 5, 35), new StatReq(StatId.Comfort, 5, 30),
                              new StatReq(StatId.Capacity, 4, 20), new StatReq(StatId.Speed, 3, 15) },
            passengers =
            {
                new PassengerSpec { name = "陳先生", comfortG = 0.50f, ejectG = 1.6f, color = new Color(0.35f, 0.45f, 0.6f), height = 1f },
                new PassengerSpec { name = "兒子", comfortG = 0.35f, ejectG = 1.2f, color = new Color(0.95f, 0.75f, 0.3f), height = 0.65f },
            },
            cargo =
            {
                new CargoSpec { name = "DIY 衣櫃（高、重）", fragileG = 0.9f, slideG = 0.35f, fearsWater = false, mass = 3f,
                                size = new Vector3(0.8f, 1.6f, 0.5f), color = new Color(0.75f, 0.6f, 0.4f) },
            },
            hazards =
            {
                new HazardSpec { kind = HazardKind.SuddenStop, at = 0.30f, length = 40f },
                new HazardSpec { kind = HazardKind.Bumps, at = 0.55f, length = 20f, strength = 1.2f },
                new HazardSpec { kind = HazardKind.SideWind, at = 0.80f, length = 45f, strength = 1f },
            }
        });

        list.Add(new Commission
        {
            id = 4, client = "阿哲", identity = "大學生", purpose = "週末載朋友和腳踏車上山",
            quote = "車子要載得下腳踏車！聽說山上會下雨又會起大風。",
            bodyNote = "年輕人很耐震。腳踏車很高很佔風，背包裡有筆電怕水。",
            destinationName = "東南山區（登山口）", destination = new Vector3(182f, 9f, -175f),
            requiredReputation = 2,
            vehicleClass = VehicleClass.Car, maxBody = 24,
            musts = new[] { new StatReq(StatId.Capacity, 4) },
            targets = new[] { new StatReq(StatId.Capacity, 5, 30), new StatReq(StatId.Stability, 4, 25),
                              new StatReq(StatId.Speed, 4, 25), new StatReq(StatId.Comfort, 4, 20) },
            passengers =
            {
                new PassengerSpec { name = "阿哲", comfortG = 0.60f, ejectG = 1.8f, color = new Color(0.3f, 0.75f, 0.5f), height = 1f },
                new PassengerSpec { name = "朋友", comfortG = 0.60f, ejectG = 1.8f, color = new Color(0.8f, 0.4f, 0.3f), height = 1f },
            },
            cargo =
            {
                new CargoSpec { name = "腳踏車", fragileG = 1.2f, slideG = 0.40f, fearsWater = false, mass = 1.5f,
                                size = new Vector3(0.3f, 1.2f, 0.9f), color = new Color(0.2f, 0.6f, 0.3f) },
                new CargoSpec { name = "背包（筆電）", fragileG = 0.8f, slideG = 0.45f, fearsWater = true, mass = 0.4f,
                                size = new Vector3(0.5f, 0.5f, 0.35f), color = new Color(0.25f, 0.25f, 0.5f) },
            },
            hazards =
            {
                new HazardSpec { kind = HazardKind.SideWind, at = 0.28f, length = 50f, strength = 1.15f },
                new HazardSpec { kind = HazardKind.Rain, at = 0.52f, length = 70f },
                new HazardSpec { kind = HazardKind.FallingBarrels, at = 0.76f, length = 30f },
            }
        });

        list.Add(new Commission
        {
            id = 5, client = "港口阿明", identity = "港口貨運", purpose = "把貨從工業區載到港口倉庫",
            quote = "貨很重，港邊風又大，路也不平，越能裝越好！",
            bodyNote = "阿明很耐震；兩箱貨很重，沒固定的話急煞會滑出去。",
            destinationName = "港口倉庫", destination = new Vector3(-218f, 4f, 132f),
            requiredReputation = 3,
            vehicleClass = VehicleClass.Car, maxBody = 28,
            musts = new[] { new StatReq(StatId.Capacity, 5), new StatReq(StatId.Stability, 2) },
            targets = new[] { new StatReq(StatId.Capacity, 7, 40), new StatReq(StatId.Stability, 5, 30),
                              new StatReq(StatId.Speed, 4, 20), new StatReq(StatId.Comfort, 3, 10) },
            passengers =
            {
                new PassengerSpec { name = "阿明", comfortG = 0.70f, ejectG = 2.0f, color = new Color(0.3f, 0.3f, 0.6f), height = 1f },
            },
            cargo =
            {
                new CargoSpec { name = "五金貨箱", fragileG = 1.0f, slideG = 0.35f, fearsWater = false, mass = 2.5f,
                                size = new Vector3(0.9f, 0.9f, 0.9f), color = new Color(0.55f, 0.45f, 0.3f) },
                new CargoSpec { name = "冷凍海鮮", fragileG = 0.8f, slideG = 0.35f, fearsWater = true, mass = 1.5f,
                                size = new Vector3(0.8f, 0.6f, 0.8f), color = new Color(0.7f, 0.85f, 0.95f) },
            },
            hazards =
            {
                new HazardSpec { kind = HazardKind.Bumps, at = 0.30f, length = 26f, strength = 1.3f },
                new HazardSpec { kind = HazardKind.FallingBarrels, at = 0.55f, length = 30f },
                new HazardSpec { kind = HazardKind.SideWind, at = 0.80f, length = 40f, strength = 1.2f },
            }
        });
        return list;
    }
}
