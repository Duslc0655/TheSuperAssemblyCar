using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 7 種引擎（車廠：配件 》引擎）。可以放好幾顆，但一台車只能用同一種（GridBuilder.EngineKindRule）。
/// 模型：ArtSource/Engines.blend → Art/Engines/Engine_&lt;id&gt;.fbx → Resources/EngineModels/Engine_&lt;id&gt;.prefab；圖示 Resources/EngineIcons/&lt;id&gt;.png
/// 大小不一樣（半格網格）。效果都在 VehicleDriver：
///   speedMul：極速倍率　torqueMul：扭力倍率
///   Turbo：油門踩越久扭力越大（渦輪增壓）　WindUp：發條，越跑越沒力，停下來重新上緊
///   Jet：往前直推的推力（很容易翻車）　Hover：反重力，整台車浮起來（不靠輪子）
/// 存檔名字：Engine_&lt;id&gt;；舊藍圖的「Engine」＝汽油引擎。
/// </summary>
public enum EngineKind { Normal, Turbo, WindUp, Jet, Hover }

public class EngineDef
{
    public string id, name, intro, use;
    public Vector3Int size = new Vector3Int(2, 1, 2);
    public float mass = 3f, strength = 70f, load = 3f;
    public float speed = 2f, comfort = -0.5f, stability, agility;
    public float speedMul = 1f, torqueMul = 1f;
    public EngineKind kind;
    public int unlockCost;
    public bool roof = true;   // 上面可以替座位遮雨

    PartDef part;
    public PartDef Part
    {
        get
        {
            if (part != null) return part;
            part = new PartDef
            {
                type = PartType.Engine, displayName = name, description = intro + "\n" + use,
                color = new Color(0.85f, 0.20f, 0.20f), mass = mass, strength = strength,
                shape = PrimitiveType.Cube, scale = Vector3.one, euler = Vector3.zero,
                footprint = size, speed = speed, comfort = comfort, stability = stability, agility = agility,
                load = load, roof = roof, unlockCost = unlockCost,
                engineId = id, modelName = "EngineModels/Engine_" + id,
            };
            return part;
        }
    }

    public Sprite Icon => Resources.Load<Sprite>("EngineIcons/" + id);
}

public static class EngineCatalog
{
    public const string Prefix = "Engine_";
    public const string Default = "Gasoline";

    public static readonly List<EngineDef> All = new List<EngineDef>
    {
        new EngineDef { id = "Gasoline", name = "汽油引擎",
            intro = "最常見的引擎，什麼都普普通通。",
            use = "速度 +2；很平均，初始就有。引擎聲讓舒適 −0.5。" },
        new EngineDef { id = "Diesel", name = "柴油引擎", size = new Vector3Int(2, 2, 2),
            intro = "又大又重的柴油引擎，一直冒黑煙。",
            use = "扭力超大，載重、爬坡最強；但極速比較低、比較吵。",
            mass = 4.5f, strength = 90f, load = 3.5f, speed = 1.5f, comfort = -1f, speedMul = 0.85f, torqueMul = 1.6f, unlockCost = 20 },
        new EngineDef { id = "Turbo", name = "渦輪引擎", size = new Vector3Int(2, 1, 3),
            intro = "後面多掛一顆渦輪增壓器，會「咻——」。",
            use = "起步慢，油門踩越久越有力，後段爆發；極速最高之一。",
            mass = 3.5f, load = 3.5f, speed = 3f, comfort = -1f, speedMul = 1.25f, torqueMul = 1f, kind = EngineKind.Turbo, unlockCost = 30 },
        new EngineDef { id = "Electric", name = "電動引擎", size = new Vector3Int(1, 1, 2),
            intro = "一顆大電池加馬達，安靜到乘客會睡著。",
            use = "起步最快、很輕、不扣舒適；極速普通。",
            mass = 2f, load = 2f, speed = 1.5f, comfort = 0f, speedMul = 0.95f, torqueMul = 1.6f, unlockCost = 25 },
        new EngineDef { id = "AntiGravity", name = "反重力引擎",
            intro = "外星科技的圓盤，整台車會飄在空中。",
            use = "不靠輪子：坑洞、淹水都不怕，舒適 +1；但轉彎會一直滑。",
            mass = 1.5f, load = 4f, speed = 2f, comfort = 1f, kind = EngineKind.Hover, unlockCost = 60 },
        new EngineDef { id = "WindUp", name = "發條引擎", size = new Vector3Int(1, 1, 1),
            intro = "玩具車用的發條，旁邊有一支大鑰匙。",
            use = "超輕、起步爆衝，但越跑越沒力；停下來會自己重新上緊。",
            mass = 0.8f, strength = 40f, load = 0.5f, speed = 1f, comfort = 0f, kind = EngineKind.WindUp, unlockCost = 15, roof = false },
        new EngineDef { id = "Jet", name = "噴射引擎", size = new Vector3Int(2, 2, 3),
            intro = "飛機拆下來的噴射引擎，正後方一定要留空。",
            use = "一催油門就往前飛，最快！但很難控制、容易翻車，乘客很容易受傷。",
            mass = 4f, strength = 80f, load = 5f, speed = 5f, comfort = -3f, stability = -1f, speedMul = 1.6f, kind = EngineKind.Jet, unlockCost = 60 },
    };

    public static EngineDef Find(string id)
    {
        foreach (var e in All) if (e.id == id) return e;
        return null;
    }

    /// <summary>藍圖裡的零件名稱（"Engine_Jet"）→ 引擎零件。</summary>
    public static PartDef FindPart(string partName)
    {
        if (string.IsNullOrEmpty(partName) || !partName.StartsWith(Prefix)) return null;
        var e = Find(partName.Substring(Prefix.Length));
        return e != null ? e.Part : null;
    }

    /// <summary>這個零件是哪一種引擎（舊的 Engine 當成汽油引擎）。不是引擎回傳 null。</summary>
    public static EngineDef Of(PartDef d)
    {
        if (d == null || d.type != PartType.Engine) return null;
        return Find(d.engineId ?? Default);
    }
}
