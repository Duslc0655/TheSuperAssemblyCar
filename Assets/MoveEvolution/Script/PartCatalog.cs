using System.Collections.Generic;
using UnityEngine;

// 零件類別。存檔（JSON 藍圖）用的是這裡的英文名字，改名會讓舊藍圖讀不到該零件。
// 新零件一律加在最後面。
// BodyBeam、BodySmall、Suspension、Steering、RainCover、CargoNet、Ballast 目前沒用（保留名字，舊藍圖讀到會略過；操縱、懸吊、固定改成「配備」）
public enum PartType { Body, Interior, Wheel, Suspension, Steering, Engine, Special, CargoBox, RainCover, CargoNet, Ballast, BigWheel, BodyHalf, BodyBeam, BodySmall, Chassis }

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

    [Header("佔幾格（半格網格：車廠 1 格 = 0.5 m）")]
    public Vector3Int footprint;   // 0 = 1×1×1。主體、輪胎 2×2×2；薄板 2×1×2（薄的那軸可以轉）
    public bool rotatable;         // Q／E 換方向（薄板：平放、前後立、左右立）

    [Header("底盤（ChassisCatalog 產生）")]
    public bool chassisEngine;     // 底盤自帶引擎和傳動：算一顆引擎
    public string chassisId;       // 底盤代號（Sedan、SUV……）
    public string tireId;          // 輪胎種類（TireCatalog：AllSeason、Slick……）
    public string engineId;        // 引擎種類（EngineCatalog：Gasoline、Jet……）
    public string modelName;       // 模型在 Resources 裡的路徑（沒填就用 PartModels/零件英文名）
    public float modelMul = 1f;     // 非正方體模型的放大倍率（座椅模型照 1×2×1 做，現在 2×4×2 → 2 倍）
    public int headroom;            // 座椅：正上方要空幾格給乘客的頭（放不下就不能蓋屋頂）
    public string variant;         // 同一種類的其他零件（座椅、載物欄）：Seat_Sofa、Cargo_Safe……（存檔名）

    /// <summary>存在藍圖裡的名字：一般零件是 PartType 名稱，底盤是 Chassis_代號。</summary>
    public string PartKey => chassisId != null ? ChassisCatalog.Prefix + chassisId
                           : tireId != null ? TireCatalog.Prefix + tireId
                           : engineId != null ? EngineCatalog.Prefix + engineId
                           : variant != null ? variant
                           : type.ToString();

    public bool IsWheel => type == PartType.Wheel || type == PartType.BigWheel;
    public bool IsBodyPiece => type == PartType.BodyHalf || type == PartType.BodyBeam || type == PartType.BodySmall;
    /// <summary>主體或車身零件（車漆會塗、提供負荷上限）。</summary>
    public bool IsBodyLike => type == PartType.Body || IsBodyPiece;
    public Vector3Int Footprint => footprint == Vector3Int.zero ? Vector3Int.one : footprint;
    /// <summary>複製一份（材質改主體的重量、耐撞時用，不動到零件表本身）。</summary>
    public PartDef Clone() { return (PartDef)MemberwiseClone(); }

    /// <summary>照方向算實際佔的格數（只有薄板會轉）。rot 是存在藍圖裡的方向。</summary>
    public Vector3Int FootprintFor(Quaternion rot)
    {
        Vector3Int f = Footprint;
        if (!rotatable) return f;
        Vector3 v = rot * new Vector3(f.x, f.y, f.z);
        return new Vector3Int(Mathf.Max(1, Mathf.Abs(Mathf.RoundToInt(v.x))), Mathf.Max(1, Mathf.Abs(Mathf.RoundToInt(v.y))), Mathf.Max(1, Mathf.Abs(Mathf.RoundToInt(v.z))));
    }

    /// <summary>薄板方向：thinAxis 0 = 左右立（薄的是 x）、1 = 平放、2 = 前後立。</summary>
    public static Quaternion SlabRotation(int thinAxis)
    {
        return thinAxis == 0 ? Quaternion.Euler(0f, 0f, 90f) : thinAxis == 2 ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.identity;
    }

    /// <summary>從 anchor（最小角）開始、size 大小的所有格子。</summary>
    public static IEnumerable<Vector3Int> Cells(Vector3Int anchor, Vector3Int size)
    {
        for (int x = 0; x < size.x; x++)
            for (int y = 0; y < size.y; y++)
                for (int z = 0; z < size.z; z++)
                    yield return anchor + new Vector3Int(x, y, z);
    }
    public float WheelRadiusMul => wheelRadius > 0f ? wheelRadius : 1f;
}

public static class PartCatalog
{
    /// <summary>所有零件；引擎（7 種）由 EngineCatalog 插在原本「動力」的位置。</summary>
    public static PartDef[] All => all ?? (all = Build());
    static PartDef[] all;

    static PartDef[] Build()
    {
        var list = new List<PartDef>();
        foreach (var d in Base)
        {
            if (d.type == PartType.Engine) { foreach (var e in EngineCatalog.All) list.Add(e.Part); }
            else list.Add(d);
        }
        return list.ToArray();
    }

    static readonly PartDef[] Base =
    {
        new PartDef { type = PartType.Body, displayName = "主體", description = "車身骨架（2×2×2），每塊提供 1 點負荷上限；放在座位上方可以遮雨，但會讓重心變高",
            color = new Color(0.75f, 0.75f, 0.80f), mass = 1.0f, strength = 60f,
            shape = PrimitiveType.Cube, scale = Vector3.one, euler = Vector3.zero,
            footprint = new Vector3Int(2, 2, 2), loadCapacity = 1f, roof = true },

        // 薄板：主體的一半厚（2×1×2），Q／E 換方向（平放、前後立、左右立），當地板、車門、車頂
        new PartDef { type = PartType.BodyHalf, displayName = "薄板", description = "半塊厚的車身板（2×2×1）。Q／E 換方向（平放、直立），當地板、車門、車頂都可以",
            color = new Color(0.75f, 0.75f, 0.80f), mass = 0.5f, strength = 45f,
            shape = PrimitiveType.Cube, scale = Vector3.one, euler = Vector3.zero,
            footprint = new Vector3Int(2, 1, 2), rotatable = true,
            loadCapacity = 0.5f, roof = true },

        new PartDef { type = PartType.Engine, displayName = "動力", description = "引擎（2×1×2）：速度、爬坡力；很重，放前面或後面會影響重心，引擎聲讓舒適略降",
            color = new Color(0.85f, 0.20f, 0.20f), mass = 3.0f, strength = 70f,
            shape = PrimitiveType.Cube, scale = Vector3.one, euler = Vector3.zero,
            footprint = new Vector3Int(2, 1, 2), speed = 2f, comfort = -0.5f, load = 3f, roof = true },

        new PartDef { type = PartType.Wheel, displayName = "輪胎", description = "一般輪胎，重心低；跨不過高台階",
            color = new Color(0.12f, 0.12f, 0.12f), mass = 1.5f, strength = 45f,
            shape = PrimitiveType.Cylinder, scale = new Vector3(1f, 0.25f, 1f), euler = new Vector3(0, 0, 90),
            footprint = new Vector3Int(2, 2, 2), agility = 0.5f, speed = 0.5f, load = 1f },

        // ── 座椅（配備 》座椅）：可以放很多張，一個座位坐一位乘客 ──
        new PartDef { type = PartType.Interior, displayName = "車用椅", description = "坐一位乘客（2×4×2）。上方要留 1 格給頭；沒東西遮就會淋到雨",
            color = new Color(0.86f, 0.74f, 0.58f), mass = 1.0f, strength = 40f,
            shape = PrimitiveType.Cube, scale = new Vector3(0.9f, 0.6f, 0.9f), euler = Vector3.zero,
            footprint = new Vector3Int(2, 4, 2), modelMul = 2f, headroom = 1, capacity = 1f, comfort = 1f, load = 2f, seats = 1 },
        new PartDef { type = PartType.Interior, variant = "Seat_Sofa", displayName = "沙發", description = "一張坐兩個人（4×4×2），很舒服；很重、佔位子",
            color = new Color(0.55f, 0.30f, 0.25f), mass = 3.0f, strength = 50f, modelName = "SeatModels/Seat_Sofa",
            shape = PrimitiveType.Cube, scale = new Vector3(0.9f, 0.6f, 0.9f), euler = Vector3.zero,
            footprint = new Vector3Int(4, 4, 2), modelMul = 2f, headroom = 1, capacity = 2f, comfort = 3f, load = 3.5f, seats = 2, unlockCost = 20 },
        new PartDef { type = PartType.Interior, variant = "Seat_Plastic", displayName = "塑料椅", description = "大病區經典款（2×4×2）。很輕很便宜，乘客比較容易被甩出去",
            color = new Color(0.95f, 0.95f, 0.93f), mass = 0.3f, strength = 15f, modelName = "SeatModels/Seat_Plastic",
            shape = PrimitiveType.Cube, scale = new Vector3(0.9f, 0.6f, 0.9f), euler = Vector3.zero,
            footprint = new Vector3Int(2, 4, 2), modelMul = 2f, headroom = 1, capacity = 1f, comfort = -0.5f, load = 0.5f, seats = 1, unlockCost = 5 },
        new PartDef { type = PartType.Interior, variant = "Seat_Eject", displayName = "彈射椅", description = "任務失敗時把乘客彈射上天（2×4×2）；平常不會誤觸",
            color = new Color(0.25f, 0.27f, 0.30f), mass = 1.5f, strength = 50f, modelName = "SeatModels/Seat_Eject",
            shape = PrimitiveType.Cube, scale = new Vector3(0.9f, 0.6f, 0.9f), euler = Vector3.zero,
            footprint = new Vector3Int(2, 4, 2), modelMul = 2f, headroom = 1, capacity = 1f, load = 1.5f, seats = 1, unlockCost = 30 },

        // ── 載物欄（配備 》載物欄）：可以放很多個 ──
        new PartDef { type = PartType.CargoBox, displayName = "木板籃", description = "放一件貨物（1×1×1）。急煞時沒有「固定」配備，貨物會飛出去",
            color = new Color(0.62f, 0.45f, 0.27f), mass = 0.8f, strength = 40f, modelName = "CargoModels/Cargo_Wood",
            shape = PrimitiveType.Cube, scale = new Vector3(0.9f, 0.45f, 0.9f), euler = Vector3.zero,
            capacity = 1f, load = 1f, cargoSlots = 1 },
        new PartDef { type = PartType.CargoBox, variant = "Cargo_Safe", displayName = "保險箱", description = "放一件貨物（1×1×1）。鎖在裡面不會掉、不會壞、不怕雨；很重",
            color = new Color(0.35f, 0.38f, 0.40f), mass = 4.0f, strength = 150f, modelName = "CargoModels/Cargo_Safe",
            shape = PrimitiveType.Cube, scale = Vector3.one * 0.9f, euler = Vector3.zero,
            capacity = 1f, load = 3f, cargoSlots = 1, unlockCost = 25 },
        new PartDef { type = PartType.CargoBox, variant = "Cargo_Dimension", displayName = "次元箱", description = "一個箱子裝得下全部貨物（1×1×1），但貨物會隨時間慢慢壞掉",
            color = new Color(0.45f, 0.25f, 0.70f), mass = 1.0f, strength = 60f, modelName = "CargoModels/Cargo_Dimension",
            shape = PrimitiveType.Cube, scale = Vector3.one * 0.9f, euler = Vector3.zero,
            capacity = 3f, load = 2f, cargoSlots = 99, unlockCost = 45 },
        new PartDef { type = PartType.CargoBox, variant = "Cargo_Piggy", displayName = "小豬撲滿", description = "放一件貨物（1×1×1）。平安送到多給點數；撞太大力會破掉",
            color = new Color(0.98f, 0.65f, 0.72f), mass = 0.5f, strength = 20f, modelName = "CargoModels/Cargo_Piggy",
            shape = PrimitiveType.Cube, scale = Vector3.one * 0.9f, euler = Vector3.zero,
            capacity = 1f, load = 0.5f, cargoSlots = 1, unlockCost = 15 },

        new PartDef { type = PartType.BigWheel, displayName = "越野大輪", description = "半徑 1.6 倍，跨得過台階和坑洞；但整台車被墊高，重心變高容易翻",
            color = new Color(0.20f, 0.17f, 0.12f), mass = 2.5f, strength = 60f,
            shape = PrimitiveType.Cylinder, scale = new Vector3(1f, 0.35f, 1f), euler = new Vector3(0, 0, 90),
            footprint = new Vector3Int(2, 2, 2), agility = 0.3f, speed = 0.6f, comfort = 0.3f, load = 1.5f, wheelRadius = 1.6f, unlockCost = 30 },
    };

    /// <summary>照存檔名找（Seat_Sofa、Engine_Jet……）。</summary>
    public static PartDef Find(string key)
    {
        foreach (var d in All) if (d.PartKey == key) return d;
        return null;
    }

    public static PartDef Find(PartType t)
    {
        foreach (var d in All) if (d.type == t) return d;
        return null;
    }
}
