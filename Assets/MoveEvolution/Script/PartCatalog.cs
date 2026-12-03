using UnityEngine;

// 零件類別。存檔（JSON 藍圖）用的是這裡的英文名字，改名會讓舊藍圖讀不到該零件。
// 新零件一律加在最後面。
public enum PartType { Body, Interior, Wheel, Suspension, Steering, Engine, Special, CargoBox, RainCover, CargoNet, Ballast, BigWheel }

[System.Serializable]
public class PartDef
{
    public PartType type;
    public string displayName;
    public string description;
    public Color color;
    public float mass;
    public float strength;   // 一次撞擊能承受的衝量，超過就會被撞掉
    public PrimitiveType shape;
    public Vector3 scale;    // 相對一格的大小（只影響外觀，碰撞永遠是一整格）
    public Vector3 euler;    // 外觀的旋轉角度

    [Header("性能（每放一個就加一次，總和限制在 0–10）")]
    public float speed;      // 速度
    public float agility;    // 靈活
    public float stability;  // 穩定
    public float capacity;   // 容納
    public float comfort;    // 舒適

    [Header("負荷")]
    public float load;          // 這個零件佔用多少負荷值
    public float loadCapacity;  // 這個零件提供多少負荷上限（只有主體有）
    public int maxPerCar;       // 一台車最多幾個，0 = 不限

    [Header("物理取捨")]
    public float wheelRadius;   // 輪胎半徑倍率（0 = 1 倍）
    public float sail;          // 額外受風面積（m²），防雨棚像風帆
    public bool roof;           // 可以替下方的座位/載物籃遮雨
    public float suspension;    // 避震值，越高傳到乘客的顛簸越少
    public int seats;           // 可坐幾位乘客
    public int cargoSlots;      // 可放幾件貨物
    public bool cargoNet;       // 固定網：相鄰的載物籃，急煞時貨物不會飛出去
    public int unlockCost;      // 要花多少點數解鎖，0 = 一開始就有

    public bool IsWheel => type == PartType.Wheel || type == PartType.BigWheel;
    public float WheelRadiusMul => wheelRadius > 0f ? wheelRadius : 1f;
}

public static class PartCatalog
{
    public static readonly PartDef[] All =
    {
        new PartDef { type = PartType.Body, displayName = "主體", description = "車身骨架，每格提供 1 點負荷上限；放在座位上方可以遮雨，但會讓重心變高",
            color = new Color(0.75f, 0.75f, 0.80f), mass = 1.0f, strength = 60f,
            shape = PrimitiveType.Cube, scale = Vector3.one, euler = Vector3.zero,
            loadCapacity = 1f, roof = true },

        new PartDef { type = PartType.Engine, displayName = "動力", description = "速度、爬坡力；很重，引擎聲讓舒適略降",
            color = new Color(0.85f, 0.20f, 0.20f), mass = 3.0f, strength = 70f,
            shape = PrimitiveType.Cube, scale = Vector3.one, euler = Vector3.zero,
            speed = 2f, comfort = -0.5f, load = 3f, roof = true },

        new PartDef { type = PartType.Wheel, displayName = "輪胎", description = "一般輪胎，重心低；跨不過高台階",
            color = new Color(0.12f, 0.12f, 0.12f), mass = 1.5f, strength = 45f,
            shape = PrimitiveType.Cylinder, scale = new Vector3(1f, 0.25f, 1f), euler = new Vector3(0, 0, 90),
            agility = 0.5f, speed = 0.5f, load = 1f },

        new PartDef { type = PartType.Interior, displayName = "乘客座椅", description = "坐一位乘客。上方沒東西遮就會淋到雨",
            color = new Color(0.86f, 0.74f, 0.58f), mass = 1.0f, strength = 40f,
            shape = PrimitiveType.Cube, scale = new Vector3(0.9f, 0.6f, 0.9f), euler = Vector3.zero,
            capacity = 1f, comfort = 1f, load = 2f, seats = 1 },

        new PartDef { type = PartType.CargoBox, displayName = "載物籃", description = "放一件貨物。急煞時沒有固定網，貨物會飛出去",
            color = new Color(0.55f, 0.40f, 0.25f), mass = 0.8f, strength = 40f,
            shape = PrimitiveType.Cube, scale = new Vector3(0.9f, 0.45f, 0.9f), euler = Vector3.zero,
            capacity = 1f, load = 1f, cargoSlots = 1 },

        new PartDef { type = PartType.Suspension, displayName = "避震懸吊", description = "減少顛簸傳到乘客和貨物的 G 力；會增加重量",
            color = new Color(0.95f, 0.78f, 0.20f), mass = 1.2f, strength = 50f,
            shape = PrimitiveType.Cylinder, scale = new Vector3(0.45f, 0.45f, 0.45f), euler = Vector3.zero,
            stability = 1f, comfort = 1f, load = 1f, suspension = 1f },

        new PartDef { type = PartType.Steering, displayName = "操縱", description = "靈活、穩定",
            color = new Color(0.55f, 0.35f, 0.85f), mass = 0.8f, strength = 40f,
            shape = PrimitiveType.Cylinder, scale = new Vector3(0.8f, 0.08f, 0.8f), euler = new Vector3(70, 0, 0),
            agility = 1f, stability = 1f, load = 1f },

        new PartDef { type = PartType.RainCover, displayName = "防雨棚", description = "替下方的座位/貨物擋雨；但受風面積大增，強側風時像風帆",
            color = new Color(0.30f, 0.65f, 0.85f), mass = 0.4f, strength = 25f,
            shape = PrimitiveType.Cube, scale = new Vector3(1f, 0.1f, 1f), euler = Vector3.zero,
            comfort = 0.5f, load = 1f, roof = true, sail = 1.5f },

        new PartDef { type = PartType.CargoNet, displayName = "固定網", description = "裝在載物籃旁邊（上下左右前後相鄰），急煞時貨物不會飛出去",
            color = new Color(0.20f, 0.75f, 0.45f), mass = 0.3f, strength = 30f,
            shape = PrimitiveType.Cube, scale = new Vector3(0.95f, 0.15f, 0.95f), euler = Vector3.zero,
            load = 0.5f, cargoNet = true, unlockCost = 15 },

        new PartDef { type = PartType.Ballast, displayName = "配重塊", description = "很重。放在低處能壓低重心、抵抗側風；但加速和爬坡變慢",
            color = new Color(0.30f, 0.30f, 0.32f), mass = 4.0f, strength = 90f,
            shape = PrimitiveType.Cube, scale = new Vector3(0.85f, 0.55f, 0.85f), euler = Vector3.zero,
            stability = 1.5f, speed = -0.5f, load = 1f, unlockCost = 20 },

        new PartDef { type = PartType.BigWheel, displayName = "越野大輪", description = "半徑 1.6 倍，跨得過台階和坑洞；但整台車被墊高，重心變高容易翻",
            color = new Color(0.20f, 0.17f, 0.12f), mass = 2.5f, strength = 60f,
            shape = PrimitiveType.Cylinder, scale = new Vector3(1f, 0.35f, 1f), euler = new Vector3(0, 0, 90),
            agility = 0.3f, speed = 0.6f, comfort = 0.3f, load = 1.5f, wheelRadius = 1.6f, unlockCost = 35 },
    };

    public static PartDef Find(PartType t)
    {
        foreach (var d in All) if (d.type == t) return d;
        return null;
    }
}
