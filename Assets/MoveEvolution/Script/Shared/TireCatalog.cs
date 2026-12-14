using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 10 種輪胎。在車廠「輪胎」分頁選，四個輪子一起換；底盤有預設輪胎（一般車四季胎、皮卡／越野泥地胎）。
/// 模型：Blender 做的，Resources/TireModels/Tire_&lt;id&gt;.prefab（直徑 1、輪軸沿 X）；縮圖 Resources/TireIcons/&lt;id&gt;.png
/// 效果都在 VehicleDriver：
///   grip / wetGrip：輪胎摩擦力（下雨天用 wetGrip；1 = 一般輪胎）
///   speedMul：極速倍率　torqueMul：扭力倍率　steerMul：方向盤能轉幾成（0 = 不能轉向）
///   strafe：麥克納姆輪，方向鍵變成直接左右橫移
/// 數值（速度、靈活……）是「每顆輪胎」的，四顆加起來算進車子性能。
/// </summary>
public class TireDef
{
    public string id, name, description, effect;
    public float radius = 1f;          // 輪胎半徑倍率（泥地胎比較大）
    public float grip = 1f, wetGrip = 0.8f;
    public float speedMul = 1f, torqueMul = 1f, steerMul = 1f;
    public bool strafe;
    public float mass = 1.5f, strength = 45f, load = 1f;
    public float speed, agility, stability, comfort, suspension;

    PartDef part;
    public PartDef Part
    {
        get
        {
            if (part != null) return part;
            part = new PartDef
            {
                type = PartType.Wheel, displayName = name, description = description + "\n" + effect,
                color = new Color(0.12f, 0.12f, 0.12f), mass = mass, strength = strength,
                shape = PrimitiveType.Cylinder, scale = new Vector3(1f, 0.25f, 1f), euler = new Vector3(0, 0, 90),
                footprint = new Vector3Int(2, 2, 2), wheelRadius = radius,
                speed = speed, agility = agility, stability = stability, comfort = comfort, suspension = suspension, load = load,
                tireId = id, modelName = "TireModels/Tire_" + id,
            };
            return part;
        }
    }

    public Sprite Icon => Resources.Load<Sprite>("TireIcons/" + id);

    PhysicsMaterial dry, wet;
    /// <summary>輪胎的物理材質（摩擦力用相乘：地面 × 輪胎，一般輪胎乾地 1 = 跟以前一樣）。</summary>
    public PhysicsMaterial Material(bool isWet)
    {
        if (dry == null)
        {
            dry = Make("Tire_" + id, grip);
            wet = Make("Tire_" + id + "_Wet", wetGrip);
        }
        return isWet ? wet : dry;
    }

    static PhysicsMaterial Make(string n, float g)
    {
        return new PhysicsMaterial(n)
        {
            dynamicFriction = g, staticFriction = g * 1.1f, bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Multiply, bounceCombine = PhysicsMaterialCombine.Minimum,
        };
    }
}

public static class TireCatalog
{
    public const string Prefix = "Tire_";
    public const string Default = "AllSeason";

    public static readonly List<TireDef> All = new List<TireDef>
    {
        new TireDef { id = "AllSeason", name = "標準四季胎",
            description = "中等深度的排水溝槽，橡膠軟硬適中",
            effect = "均衡穩定：乾地、濕地都還可以，噪音低",
            grip = 1f, wetGrip = 0.8f, speed = 0.25f, agility = 0.25f, stability = 0.25f, comfort = 0.25f },
        new TireDef { id = "Slick", name = "光頭胎",
            description = "胎面完全平滑，軟質高黏性橡膠",
            effect = "乾地抓地力超強、加速快；下雨就像在溜冰",
            grip = 1.35f, wetGrip = 0.25f, speedMul = 1.15f, torqueMul = 1.1f, steerMul = 1.1f, mass = 1.3f,
            speed = 0.5f, agility = 0.5f, stability = 0.25f },
        new TireDef { id = "MudTerrain", name = "泥地越野胎",
            description = "胎塊大、間距寬，胎壁有側面咬花",
            effect = "坑洞、爛路不怕，下雨也抓得住；但比較慢、比較吵",
            radius = 1.3f, grip = 0.95f, wetGrip = 0.9f, speedMul = 0.85f, torqueMul = 1.2f, steerMul = 0.9f,
            mass = 2.5f, strength = 60f, load = 1.5f, stability = 0.25f, comfort = -0.25f, suspension = 0.25f },
        new TireDef { id = "Studded", name = "雪地釘胎",
            description = "軟質低溫橡膠嵌了一圈圈金屬釘",
            effect = "濕滑路面抓地最強；乾的柏油路反而有點滑",
            grip = 0.8f, wetGrip = 1.1f, speedMul = 0.95f, mass = 1.8f, load = 1.2f, stability = 0.25f },
        new TireDef { id = "Paddle", name = "槳葉沙地胎",
            description = "胎面是一排排橫向的橡膠槳葉",
            effect = "像船槳一樣撥地往前衝……但在柏油路上幾乎開不動（淹水路段倒是可以划）",
            grip = 0.55f, wetGrip = 0.75f, speedMul = 0.45f, torqueMul = 1.3f, load = 1.2f, comfort = -0.5f },
        new TireDef { id = "Mecanum", name = "麥克納姆輪",
            description = "輪框外一圈 45 度斜放的小滾筒",
            effect = "方向鍵不是轉彎，是直接左右橫移！但比較慢、載不重",
            grip = 0.7f, wetGrip = 0.55f, speedMul = 0.7f, steerMul = 0f, strafe = true, strength = 40f, load = 1.5f, agility = 1f },
        new TireDef { id = "Omni", name = "全向輪",
            description = "輪框外一圈跟輪軸垂直的小滾輪",
            effect = "側向幾乎沒摩擦力：超會甩尾，也超容易打滑",
            grip = 0.35f, wetGrip = 0.25f, speedMul = 0.9f, steerMul = 1.2f, agility = 0.75f, stability = -0.25f },
        new TireDef { id = "Airless", name = "無氣蜂巢胎",
            description = "沒有內胎，用蜂巢狀彈性輻條撐住胎面",
            effect = "不怕爆胎，輻條自帶避震（舒適＋）；高速會有點抖",
            grip = 0.9f, wetGrip = 0.7f, speedMul = 0.9f, mass = 1.7f, strength = 80f, load = 1.3f, comfort = 0.5f, suspension = 0.5f },
        new TireDef { id = "Track", name = "三角履帶輪",
            description = "把圓輪換成三角形框架的小履帶",
            effect = "接地面積超大、很穩、什麼路都抓得住；但很慢、轉彎半徑大",
            grip = 1.25f, wetGrip = 1.15f, speedMul = 0.55f, torqueMul = 1.5f, steerMul = 0.6f,
            mass = 3f, strength = 90f, load = 2f, stability = 0.75f, comfort = 0.25f, suspension = 0.25f },
        new TireDef { id = "RunFlat", name = "失壓續跑胎",
            description = "胎壁加厚，裡面有支撐橡膠層",
            effect = "超耐撞，被刺破也能繼續跑；但比較硬、舒適降低",
            grip = 1f, wetGrip = 0.8f, mass = 1.8f, strength = 120f, load = 1.2f, stability = 0.25f, comfort = -0.25f },
    };

    public static TireDef Find(string id)
    {
        foreach (var t in All) if (t.id == id) return t;
        return null;
    }

    /// <summary>藍圖裡的零件名稱（"Tire_Slick"）→ 輪胎零件。</summary>
    public static PartDef FindPart(string partName)
    {
        if (string.IsNullOrEmpty(partName) || !partName.StartsWith(Prefix)) return null;
        var t = Find(partName.Substring(Prefix.Length));
        return t != null ? t.Part : null;
    }

    /// <summary>這個輪子是哪一種輪胎（舊的 Wheel／BigWheel 當成四季胎／泥地胎）。</summary>
    public static TireDef Of(PartDef d)
    {
        if (d == null || !d.IsWheel) return null;
        if (d.tireId != null) return Find(d.tireId);
        return Find(d.type == PartType.BigWheel ? "MudTerrain" : Default);
    }
}
