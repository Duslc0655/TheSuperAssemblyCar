using System.Collections.Generic;
using UnityEngine;

// 委託資料：委託人是誰、身體條件、載什麼、要去哪、路上會遇到什麼。
// 世界觀：怪天鎮——山頂的天氣調節塔三年前被雷劈壞，每一區的天氣各自亂來：
//   港口區（西北）狂風、商業區（西）每天午後雷陣雨、住宅區（東）淹水後坑坑洞洞、山區（東南）又風又雨。
//   鎮民出門前都要來車廠，照「怪天氣預報」把車改到撐得過去。
// 先手做幾位當測試；之後的隨機 NPC 產生器只要產生同樣格式的 Commission 就能直接用。

public enum HazardKind
{
    Bumps,           // 淹水後的坑洞路：考避震
    KidCrossing,     // 躲雨衝出來的小孩：考急煞（固定網、乘客耐受）
    Rain,            // 午後雷陣雨：考遮雨
    SideWind,        // 陣風帶：考受風面積、重心
    FallingBarrels,  // 被風吹跑的瓦斯桶：考閃避、急煞
    SuddenStop       // 看到烏雲就急煞的車潮：考跟車距離、急煞
}

[System.Serializable]
public class PassengerSpec
{
    public string name;
    public float comfortG;   // 超過這個 G 力，舒適度開始往下掉（12-20 全部 ×0.75 變難）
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
    public bool exactDestination;  // true：終點就是 destination 這個點（例如某棟房子門口的路上），不吸到路口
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

    /// <summary>委託看板的詳細說明：規格＋身體條件＋載物＋怪天氣預報。</summary>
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
            sb.AppendLine("　・" + p.name + "：耐受 " + p.comfortG.ToString("0.00") + " G，瞬間 " + p.ejectG.ToString("0.0") + " G 會受傷");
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
        sb.Append("<b>怪天氣預報</b>　");
        var names = new List<string>();
        foreach (var h in hazards) names.Add(HazardName(h.kind));
        sb.AppendLine(string.Join(" → ", names));
        sb.AppendLine("<b>目的地</b>　" + destinationName);
        sb.Append("<b>需要</b>　座椅 " + passengers.Count + " 個、載物籃 " + cargo.Count + " 個");
        return sb.ToString();
    }

    public static string HazardName(HazardKind k)
    {
        switch (k)
        {
            case HazardKind.Bumps: return "淹水後的坑洞路";
            case HazardKind.KidCrossing: return "躲雨衝出來的小孩";
            case HazardKind.Rain: return "午後雷陣雨";
            case HazardKind.SideWind: return "陣風帶";
            case HazardKind.FallingBarrels: return "被風吹跑的瓦斯桶";
            case HazardKind.SuddenStop: return "看到烏雲就急煞的車潮";
        }
        return k.ToString();
    }

    /// <summary>這個災害是怪天鎮哪一種天氣搞出來的（之後做天氣圖示用）。</summary>
    public static string HazardCategory(HazardKind k)
    {
        switch (k)
        {
            case HazardKind.Rain:
            case HazardKind.KidCrossing:
            case HazardKind.SuddenStop: return "雨";
            case HazardKind.SideWind:
            case HazardKind.FallingBarrels: return "風";
            default: return "淹水";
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
    // 實測內容（乘客、貨物、路況、目的地）沿用委託實測。數值都是初稿；台詞照怪天鎮世界觀。
    static List<Commission> Build()
    {
        var list = new List<Commission>();

        list.Add(new Commission
        {
            id = 1, client = "林阿嬤", identity = "住宅區的老鎮民，每天買菜", purpose = "買菜順便接孫子放學",
            quote = "今天預報說兩點半下雨，三點路面會淹。阿弟啊，車子要好坐，雞蛋不能破，孫子不能濕。",
            bodyNote = "高齡，腰椎不好，坑洞路很不舒服；孫子比較耐震，但急煞會嚇到。",
            destinationName = "住宅區（東）阿嬤家", destination = new Vector3(62.0f, 5.47f, 43.1f), exactDestination = true,   // 路口往北約 31 m、東側那棟房子（Bldg_House_hs2）門前的路上
            requiredReputation = 0,
            vehicleClass = VehicleClass.Car, maxBody = 19,
            musts = new[] { new StatReq(StatId.Capacity, 3) },
            targets = new[] { new StatReq(StatId.Comfort, 5, 40), new StatReq(StatId.Stability, 4, 30),
                              new StatReq(StatId.Capacity, 3, 20), new StatReq(StatId.Speed, 3, 10) },
            passengers =
            {
                new PassengerSpec { name = "林阿嬤", comfortG = 0.45f, ejectG = 2.4f, color = new Color(0.85f, 0.55f, 0.65f), height = 0.9f },
                new PassengerSpec { name = "孫子", comfortG = 0.675f, ejectG = 2.8f, color = new Color(0.40f, 0.65f, 0.95f), height = 0.7f },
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
            id = 2, client = "外送員阿傑", identity = "商業區外送員", purpose = "趕在雷陣雨前把熱湯送到",
            quote = "商業區每天下午準時打雷，我都拿它對時。湯要是灑了或淋濕，客人一定給一星。",
            bodyNote = "年輕騎士很耐震；但整碗熱湯很怕晃、怕雨。",
            destinationName = "商業區（西）客人家", destination = new Vector3(-229f, 5f, -129f),
            requiredReputation = 0,
            vehicleClass = VehicleClass.Motorcycle, maxBody = 12,
            musts = new[] { new StatReq(StatId.Speed, 3), new StatReq(StatId.Capacity, 2) },
            targets = new[] { new StatReq(StatId.Speed, 6, 40), new StatReq(StatId.Agility, 5, 40), new StatReq(StatId.Stability, 3, 20) },
            passengers =
            {
                new PassengerSpec { name = "阿傑", comfortG = 1.05f, ejectG = 4.0f, color = new Color(0.2f, 0.7f, 0.4f), height = 1f },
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
            id = 3, client = "陳先生", identity = "上班族爸爸", purpose = "接兒子放學，順便把 DIY 衣櫃搬回山坡上的家",
            quote = "山坡那邊今天陣風很強，上次鄰居的冰箱被吹到隔壁鎮。衣櫃很高，拜託別讓它變成帆。",
            bodyNote = "大人還好；小孩容易暈車。衣櫃又高又重，會拉高整台車的重心，也很吃風。",
            destinationName = "山坡住宅區（東南）", destination = new Vector3(157f, 10f, -92f),
            requiredReputation = 1,
            vehicleClass = VehicleClass.Car, maxBody = 22,
            musts = new[] { new StatReq(StatId.Capacity, 3), new StatReq(StatId.Stability, 2) },
            targets = new[] { new StatReq(StatId.Stability, 5, 35), new StatReq(StatId.Comfort, 5, 30),
                              new StatReq(StatId.Capacity, 4, 20), new StatReq(StatId.Speed, 3, 15) },
            passengers =
            {
                new PassengerSpec { name = "陳先生", comfortG = 0.75f, ejectG = 3.2f, color = new Color(0.35f, 0.45f, 0.6f), height = 1f },
                new PassengerSpec { name = "兒子", comfortG = 0.525f, ejectG = 2.4f, color = new Color(0.95f, 0.75f, 0.3f), height = 0.65f },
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
            quote = "氣象塔說山上『有點風、有點雨』，上次這樣講的時候，有人連人帶車被吹下來。",
            bodyNote = "年輕人很耐震。腳踏車很高很佔風，背包裡有筆電怕水。",
            destinationName = "山區（東南）登山口", destination = new Vector3(182f, 9f, -175f),
            requiredReputation = 2,
            vehicleClass = VehicleClass.Car, maxBody = 24,
            musts = new[] { new StatReq(StatId.Capacity, 4) },
            targets = new[] { new StatReq(StatId.Capacity, 5, 30), new StatReq(StatId.Stability, 4, 25),
                              new StatReq(StatId.Speed, 4, 25), new StatReq(StatId.Comfort, 4, 20) },
            passengers =
            {
                new PassengerSpec { name = "阿哲", comfortG = 0.9f, ejectG = 3.6f, color = new Color(0.3f, 0.75f, 0.5f), height = 1f },
                new PassengerSpec { name = "朋友", comfortG = 0.9f, ejectG = 3.6f, color = new Color(0.8f, 0.4f, 0.3f), height = 1f },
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
            quote = "港口的風從來沒停過，瓦斯桶在路上滾跟滾地球一樣正常。貨很重，越能裝越好！",
            bodyNote = "阿明很耐震；兩箱貨很重，沒固定的話急煞會滑出去。",
            destinationName = "港口區（西北）倉庫", destination = new Vector3(-218f, 4f, 132f),
            requiredReputation = 3,
            vehicleClass = VehicleClass.Car, maxBody = 28,
            musts = new[] { new StatReq(StatId.Capacity, 5), new StatReq(StatId.Stability, 2) },
            targets = new[] { new StatReq(StatId.Capacity, 7, 40), new StatReq(StatId.Stability, 5, 30),
                              new StatReq(StatId.Speed, 4, 20), new StatReq(StatId.Comfort, 3, 10) },
            passengers =
            {
                new PassengerSpec { name = "阿明", comfortG = 1.05f, ejectG = 4.0f, color = new Color(0.3f, 0.3f, 0.6f), height = 1f },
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
