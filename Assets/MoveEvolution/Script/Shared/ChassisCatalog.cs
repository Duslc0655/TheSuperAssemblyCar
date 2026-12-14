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

    // ── 兩輪（機車）──
    public int wheelCount = 4;   // 2 = 機車：前後各一顆，在車身正下方
    public int seats;            // 底盤自帶幾個座位（機車：騎士＋後座）；座位位置看模型裡的 SeatMarker_0、SeatMarker_1
    /// <summary>載貨區（相對底盤 Anchor 的格子範圍）：機車只能在這些地方放零件。null = 到處都能放（四輪）。</summary>
    public BoundsInt[] cargoZones;
    public bool IsTwoWheel => wheelCount == 2;

    public int TotalWidth => IsTwoWheel ? width : width + 4;

    /// <summary>這一格（世界格子座標）在不在載貨區裡；沒有載貨區的底盤一律 true。</summary>
    public bool InCargoZone(Vector3Int cell)
    {
        if (cargoZones == null) return true;
        var a = Anchor;
        foreach (var z in cargoZones)
        {
            var c = cell - a;
            if (c.x >= z.xMin && c.x < z.xMax && c.y >= z.yMin && c.y < z.yMax && c.z >= z.zMin && c.z < z.zMax) return true;
        }
        return false;
    }

    /// <summary>載貨區的世界格子範圍（畫綠框用）。</summary>
    public IEnumerable<BoundsInt> CargoZonesWorld()
    {
        if (cargoZones == null) yield break;
        foreach (var z in cargoZones) yield return new BoundsInt(z.position + Anchor, z.size);
    }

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
                loadCapacity = loadCapacity, chassisEngine = true, seats = seats,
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
        if (IsTwoWheel)   // 機車：前後各一顆，在車身正下方（底盤在輪子上面那一層）
        {
            int xc = a.x + width / 2 - 1;
            return new List<Vector3Int> { new Vector3Int(xc, y, zFront), new Vector3Int(xc, y, zRear) };
        }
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
    public static readonly string[] Categories = { "四輪", "兩輪" };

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

        // ── 兩輪：機車本體是完整模型，玩家只能在載貨區（綠框：後貨架、前籃、兩側）疊東西 ──
        // 格子：底盤 2 寬 × 7 長，在第 2 層（輪子 0–1 層，在底盤正下方）。載貨區相對底盤 Anchor（底盤佔 x 0–1、y 0、z 0–6）
        new ChassisDef { id = "Scooter", name = "速克達", category = "兩輪", drive = "無段變速", wheelCount = 2, seats = 2,
            description = "台灣街頭最常見的「綿羊仔」：腳踏板可以放東西、後面可以綁一大疊",
            width = 2, length = 7, chassisY = 2, frontOverhang = 1, rearOverhang = 0,
            mass = 1.6f, loadCapacity = 5f, strength = 70f, speed = 1.5f, agility = 3f, stability = 0.5f, comfort = 1f,
            cargoZones = new[]
            {
                new BoundsInt(0, 1, -1, 2, 5, 2),   // 後貨架：後座後面往上疊（可以超出車尾 1 格）
                new BoundsInt(0, 1, 6, 2, 3, 2),    // 前籃：龍頭前面
                new BoundsInt(-2, 0, 0, 2, 4, 5),   // 左側（掛袋／邊車）
                new BoundsInt(2, 0, 0, 2, 4, 5),    // 右側
            } },
        new ChassisDef { id = "Naked", name = "街車", category = "兩輪", drive = "鏈條", wheelCount = 2, seats = 2,
            description = "引擎外露、手把又高又寬，騎起來挺直好操控；市區、短程都好用",
            width = 2, length = 8, chassisY = 2, frontOverhang = 1, rearOverhang = 0,
            mass = 2f, loadCapacity = 4f, strength = 75f, speed = 2.5f, agility = 2.5f, stability = 1f, comfort = 1f,
            cargoZones = new[]
            {
                new BoundsInt(0, 1, -1, 2, 4, 2),   // 後貨架
                new BoundsInt(-2, 0, 0, 2, 4, 6),   // 左側
                new BoundsInt(2, 0, 0, 2, 4, 6),    // 右側
            } },
        new ChassisDef { id = "Sport", name = "仿賽", category = "兩輪", drive = "鏈條", wheelCount = 2, seats = 2,
            description = "全包整流罩、低把手、趴著騎；超快超穩，但很難載東西，整流罩一撞就碎",
            width = 2, length = 8, chassisY = 2, frontOverhang = 1, rearOverhang = 0,
            mass = 2f, loadCapacity = 2.5f, strength = 60f, speed = 3.5f, agility = 2f, stability = 1.5f, comfort = 0f,
            cargoZones = new[]
            {
                new BoundsInt(0, 1, -1, 2, 2, 2),   // 後貨架
                new BoundsInt(-2, 0, 1, 2, 3, 5),   // 左側
                new BoundsInt(2, 0, 1, 2, 3, 5),    // 右側
            } },
        new ChassisDef { id = "Cruiser", name = "美式", category = "兩輪", drive = "皮帶", wheelCount = 2, seats = 2,
            description = "座墊低、軸距長、腳往前伸，騎起來很放鬆；轉彎笨重但很耐撞",
            width = 2, length = 9, chassisY = 2, frontOverhang = 1, rearOverhang = 0,
            mass = 2.6f, loadCapacity = 6f, strength = 90f, speed = 2f, agility = 0.5f, stability = 2f, comfort = 2.5f,
            cargoZones = new[]
            {
                new BoundsInt(0, 1, -1, 2, 4, 2),   // 後貨架
                new BoundsInt(-2, 0, 0, 2, 4, 6),   // 左側
                new BoundsInt(2, 0, 0, 2, 4, 6),    // 右側
            } },
        new ChassisDef { id = "ADV", name = "多功能", category = "兩輪", drive = "軸傳動", wheelCount = 2, seats = 2,
            description = "車身高、長行程避震、大油箱和鳥嘴土除；柏油、碎石路都能跑，貨架可以綁很多",
            width = 2, length = 9, chassisY = 2, frontOverhang = 1, rearOverhang = 0,
            mass = 2.5f, loadCapacity = 7f, strength = 95f, speed = 2f, agility = 1.5f, stability = 1.5f, comfort = 2f,
            cargoZones = new[]
            {
                new BoundsInt(0, 2, -1, 2, 4, 3),   // 後貨架
                new BoundsInt(-2, 0, 0, 2, 4, 5),   // 左側
                new BoundsInt(2, 0, 0, 2, 4, 5),    // 右側
            } },
        new ChassisDef { id = "Offroad", name = "越野", category = "兩輪", drive = "鏈條", wheelCount = 2, seats = 2, defaultTire = "MudTerrain",
            description = "車身超輕、大輪子、避震超長，坑洞爛路最強；但座墊又高又硬",
            width = 2, length = 8, chassisY = 2, frontOverhang = 1, rearOverhang = 0,
            mass = 1.3f, loadCapacity = 3f, strength = 80f, speed = 1.5f, agility = 3f, stability = 0.5f, comfort = 0.5f,
            cargoZones = new[]
            {
                new BoundsInt(0, 2, -1, 2, 3, 2),   // 後貨架
                new BoundsInt(-2, 0, 0, 2, 3, 5),   // 左側
                new BoundsInt(2, 0, 0, 2, 3, 5),    // 右側
            } },
        new ChassisDef { id = "Retro", name = "復古", category = "兩輪", drive = "鏈條", wheelCount = 2, seats = 2,
            description = "圓燈、雙圓錶、鋼絲框的咖啡騎士：好看又好騎，載貨普通",
            width = 2, length = 8, chassisY = 2, frontOverhang = 1, rearOverhang = 0,
            mass = 1.9f, loadCapacity = 4f, strength = 75f, speed = 1.5f, agility = 2f, stability = 1f, comfort = 1.5f,
            cargoZones = new[]
            {
                new BoundsInt(0, 1, -1, 2, 4, 2),   // 後貨架
                new BoundsInt(-2, 0, 0, 2, 4, 6),   // 左側
                new BoundsInt(2, 0, 0, 2, 4, 6),    // 右側
            } },
        new ChassisDef { id = "Cub", name = "國民車", category = "兩輪", drive = "循環檔", wheelCount = 2, seats = 2,
            description = "彎樑跨騎、超省油的金旺：前面掛菜籃、後面大貨架，最會載",
            width = 2, length = 7, chassisY = 2, frontOverhang = 1, rearOverhang = 0,
            mass = 1.3f, loadCapacity = 6f, strength = 70f, speed = 1f, agility = 2.5f, stability = 1f, comfort = 1.5f,
            cargoZones = new[]
            {
                new BoundsInt(0, 1, -1, 2, 5, 2),   // 後貨架
                new BoundsInt(0, 1, 6, 2, 3, 2),    // 前籃
                new BoundsInt(-2, 0, 0, 2, 4, 5),   // 左側
                new BoundsInt(2, 0, 0, 2, 4, 5),    // 右側
            } },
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
