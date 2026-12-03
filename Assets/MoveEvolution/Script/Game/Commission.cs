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

    static List<Commission> Build()
    {
        var list = new List<Commission>();

        list.Add(new Commission
        {
            id = 1,
            client = "林阿嬤",
            identity = "退休、每天買菜",
            purpose = "買菜順便接孫子放學",
            quote = "阿弟啊，等一下可能會下雨，幫我弄一台好坐、又不會把雞蛋震破的車！",
            bodyNote = "高齡，腰椎不好，顛簸很不舒服（耐受 0.30 G）。孫子比較耐震，但急煞會嚇到。",
            destinationName = "東邊住宅區（阿嬤家）",
            destination = new Vector3(59f, 5f, 13f),
            requiredReputation = 0,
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
            id = 2,
            client = "陳先生",
            identity = "上班族爸爸",
            purpose = "載小孩、順便把 DIY 衣櫃搬回家",
            quote = "衣櫃很高，路上車又多，拜託不要讓它倒下來壓到我兒子。",
            bodyNote = "大人還好（耐受 0.50 G）；小孩容易暈車（耐受 0.35 G）。衣櫃很重又很高，會拉高整台車的重心。",
            destinationName = "東南山坡住宅區",
            destination = new Vector3(157f, 10f, -92f),
            requiredReputation = 1,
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
            id = 3,
            client = "阿哲",
            identity = "大學生",
            purpose = "和朋友上山騎腳踏車",
            quote = "車子要載得下腳踏車！聽說山上會下雨又會起大風。",
            bodyNote = "年輕人很耐震（耐受 0.60 G）。腳踏車很高很佔風，背包裡有筆電怕水。",
            destinationName = "東南山區（登山口）",
            destination = new Vector3(182f, 9f, -175f),
            requiredReputation = 2,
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
        return list;
    }
}
