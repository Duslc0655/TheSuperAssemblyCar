using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 車型分類與底盤。玩家在車廠點「主體」→ 先選一種底盤，遊戲自動放好底盤和輪子，玩家再往上蓋車身。
///   分類（Category）：目前只有「四輪」；之後可以加兩輪、履帶、多足……
///   底盤（ChassisDef）：大小、高度、前後懸、輪胎、動力配置、基本數值。底盤本身就有引擎和傳動（算一顆引擎）。
///   模型：Blender 做的，放在 Resources/ChassisModels/Chassis_&lt;id&gt;.prefab；選單縮圖在 Resources/ChassisIcons/&lt;id&gt;.png
///   輪子是獨立的零件：底盤有預設輪胎（defaultTire），玩家可以在「輪胎」分頁換（TireCatalog）。
/// 尺寸單位都是「格」（車廠 1 格 = 0.5 m）。底盤放在紅框正中間：x 置中、z 置中、y = chassisY。
/// </summary>
public class ChassisDef
{
    public string id;            // 英文代號（存檔、模型、縮圖都用這個）
    public string name;          // 顯示名稱
    public string category;      // 分類（四輪……）
    public string description;
    public int width = 6;        // 底盤寬（不含輪子；輪子各在外側 2 格）
    public int length = 16;      // 底盤長
    public int chassisY = 1;     // 底盤在第幾層：0 = 低趴（跑車）、1 = 一般（輪心高度）
    public int frontOverhang = 2, rearOverhang = 2;   // 輪子外緣到底盤前端／後端幾格
    public PartType wheelPart = PartType.Wheel;   // （舊欄位，已改用 defaultTire）
    public string defaultTire = TireCatalog.Default;   // 預設輪胎（玩家沒換過輪胎時用）
    public string drive = "後驅";   // 顯示用：前驅、後驅、四驅、電動
    public float mass = 4f, loadCapacity = 8f, strength = 80f;
    public float speed, agility, stability, comfort, capacity;

    public int TotalWidth => width + 4;

    PartDef part;
    /// <summary>這個底盤當成零件（放在格子上、存在藍圖裡）。</summary>
    public PartDef Part
    {
        get
        {
            if (part != null) return part;
            part = new PartDef
            {
                type = PartType.Chassis, displayName = name, description = description,
                color = new Color(0.25f, 0.26f, 0.28f), mass = mass, strength = strength,
                shape = PrimitiveType.Cube, scale = Vector3.one, euler = Vector3.zero,
                footprint = new Vector3Int(width, 1, length),
                speed = speed, agility = agility, stability = stability, comfort = comfort, capacity = capacity,
                loadCapacity = loadCapacity, chassisEngine = true,
                chassisId = id, modelName = "ChassisModels/Chassis_" + id,
            };
            return part;
        }
    }

    /// <summary>底盤放在哪（最小角那一格）：紅框正中間。</summary>
    public Vector3Int Anchor => new Vector3Int(-(width / 2), chassisY, -(length / 2));

    /// <summary>四個輪子的位置（最小角那一格）。輪子 2×2×2，在底盤左右外側，貼著底盤。</summary>
    public List<Vector3Int> WheelAnchors()
    {
        var a = Anchor;
        int zFront = a.z + length - frontOverhang - 2;
        int zRear = a.z + rearOverhang;
        int y = 0;   // 輪子一律站在地上（0–1 層）
        int xl = a.x - 2, xr = a.x + width;
        return new List<Vector3Int>
        {
            new Vector3Int(xl, y, zFront), new Vector3Int(xr, y, zFront),
            new Vector3Int(xl, y, zRear), new Vector3Int(xr, y, zRear),
        };
    }

    public Sprite Icon => Resources.Load<Sprite>("ChassisIcons/" + id);
}

public static class ChassisCatalog
{
    public const string Prefix = "Chassis_";
    public static readonly string[] Categories = { "四輪" };

    public static readonly List<ChassisDef> All = new List<ChassisDef>
    {
        new ChassisDef { id = "Sedan", name = "轎車", category = "四輪", drive = "後驅",
            description = "最標準的車：前置引擎後驅，四平八穩",
            width = 6, length = 16, chassisY = 1, frontOverhang = 2, rearOverhang = 2,
            mass = 4f, loadCapacity = 8f, speed = 1f, agility = 1f, stability = 2f, comfort = 2f },
        new ChassisDef { id = "Hatchback", name = "掀背車", category = "四輪", drive = "前驅",
            description = "短短的、好停車、轉彎靈活；橫置引擎前驅",
            width = 6, length = 13, chassisY = 1, frontOverhang = 2, rearOverhang = 1,
            mass = 3.4f, loadCapacity = 7f, speed = 1f, agility = 2f, stability = 1.5f, comfort = 1.5f },
        new ChassisDef { id = "Wagon", name = "旅行車", category = "四輪", drive = "前驅",
            description = "跟轎車一樣長，後面多一大截可以放東西",
            width = 6, length = 16, chassisY = 1, frontOverhang = 2, rearOverhang = 3,
            mass = 4.2f, loadCapacity = 10f, speed = 1f, agility = 1f, stability = 2f, comfort = 2f, capacity = 1f },
        new ChassisDef { id = "Coupe", name = "雙門跑車", category = "四輪", drive = "後驅",
            description = "低趴、快、轉彎穩；但坐起來比較硬",
            width = 6, length = 14, chassisY = 0, frontOverhang = 2, rearOverhang = 2,
            mass = 3.2f, loadCapacity = 6f, speed = 3f, agility = 2.5f, stability = 2.5f, comfort = 1f },
        new ChassisDef { id = "Convertible", name = "敞篷車", category = "四輪", drive = "後驅",
            description = "低趴跑車底盤＋防滾架。不蓋車頂很爽，但會淋雨",
            width = 6, length = 14, chassisY = 0, frontOverhang = 2, rearOverhang = 2,
            mass = 3.3f, loadCapacity = 6f, speed = 2.5f, agility = 2f, stability = 2f, comfort = 1.5f },
        new ChassisDef { id = "Pickup", name = "皮卡車", category = "四輪", drive = "四驅", wheelPart = PartType.BigWheel, defaultTire = "MudTerrain",
            description = "梯形大樑、四驅、大輪子，很能載；但笨重",
            width = 6, length = 16, chassisY = 1, frontOverhang = 2, rearOverhang = 3,
            mass = 5f, loadCapacity = 12f, strength = 110f, speed = 1f, agility = 0.5f, stability = 1.5f, comfort = 1f, capacity = 1f },
        new ChassisDef { id = "Van", name = "麵包車", category = "四輪", drive = "後驅",
            description = "引擎在座位下面，車頭很短，裡面空間最大",
            width = 6, length = 15, chassisY = 1, frontOverhang = 1, rearOverhang = 2,
            mass = 4.8f, loadCapacity = 12f, speed = 0.5f, agility = 0.5f, stability = 1f, comfort = 2.5f, capacity = 2f },
        new ChassisDef { id = "SUV", name = "多功能越野車", category = "四輪", drive = "四驅", wheelPart = PartType.BigWheel, defaultTire = "MudTerrain",
            description = "四驅、大輪子、底盤高，坑洞路不怕",
            width = 6, length = 15, chassisY = 1, frontOverhang = 2, rearOverhang = 2,
            mass = 5f, loadCapacity = 10f, strength = 100f, speed = 1f, agility = 1f, stability = 1.5f, comfort = 2f },
        new ChassisDef { id = "GolfCart", name = "高爾夫球車", category = "四輪", drive = "電動",
            description = "小小台、電動、很慢，但轉彎超靈活",
            width = 4, length = 8, chassisY = 1, frontOverhang = 1, rearOverhang = 1,
            mass = 1.5f, loadCapacity = 4f, strength = 50f, speed = 0f, agility = 2f, stability = 1f, comfort = 1.5f },
    };

    public static ChassisDef Find(string id)
    {
        foreach (var c in All) if (c.id == id) return c;
        return null;
    }

    /// <summary>藍圖裡的零件名稱（"Chassis_Sedan"）→ 底盤零件。</summary>
    public static PartDef FindPart(string partName)
    {
        if (string.IsNullOrEmpty(partName) || !partName.StartsWith(Prefix)) return null;
        var c = Find(partName.Substring(Prefix.Length));
        return c != null ? c.Part : null;
    }

    public static List<ChassisDef> InCategory(string cat)
    {
        var l = new List<ChassisDef>();
        foreach (var c in All) if (c.category == cat) l.Add(c);
        return l;
    }
}
