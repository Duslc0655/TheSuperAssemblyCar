using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 固定配件（不佔格子，在車廠「配備」分頁選，存在藍圖裡）。
///   大的（分等級，影響基礎數值）：操縱 Lv0–3、懸吊 Lv0–3、固定 Lv0–2
///   小的（勾選，對付特定天氣或狀況）：大燈、雨刷、尾翼、涉水管、保險桿、喇叭、安全氣囊
/// 每一級、每一個都要佔負荷，所以不能全部裝滿，要看訂單挑。
/// 外觀由 CarShell 自動裝在該裝的地方；效果在 VehicleProfile、TripMonitor、CityWeather、VehicleDriver。
/// </summary>
[System.Serializable]
public class Equipment
{
    public int steer;     // （舊）操縱等級：已改成方向盤 wheel，不再使用
    public int wheel;     // 方向盤：0 汽車 1 卡車 2 賽車 3 水晶球 4 街機搖桿（WheelNames）
    public int wing;      // 尾翼：0 不裝 1 擾流板 2 大尾翼 3 流彩大尾翼 4 風箏（WingNames）
    public int guard;     // 保險桿：0 不裝 1 防刮桿 2 防撞鋼管 3 鏟雪板 4 雷射 5 橡皮鴨鴨（GuardNames）
    public int susp;      // （舊）懸吊等級：已改成 suspType，不再使用
    public int suspType;  // 懸吊：0 家用車 1 賽道 2 越野 3 力場 4 果凍（SuspNames）
    public int material;  // （舊）整台車的材質：藍圖版本 3 起改成每一塊主體／薄板自己的（BlueprintBlock.mat），讀舊藍圖時搬過去後歸 0
    public int secure;    // 固定 0–2：1 = 急煞時貨物不會飛出去；2 = 貨物也比較不怕震
    public bool lights, wiper, spoiler, snorkel, bumper, horn, airbag;

    public Equipment Clone() { return (Equipment)MemberwiseClone(); }

    /// <summary>舊存檔：勾選的尾翼／保險桿 → 大尾翼／防撞鋼管。</summary>
    public void Upgrade()
    {
        if (spoiler && wing == 0) wing = 2;
        if (bumper && guard == 0) guard = 2;
        spoiler = wing > 0;
        bumper = guard > 0;
        susp = 0;   // 舊的懸吊等級不再算（改用 suspType）
    }
}

public static class EquipmentCatalog
{
    // ── 大的（等級）──
    public static readonly string[] BigNames = { "操縱", "懸吊", "固定" };
    public static readonly int[] BigMax = { 3, 3, 2 };
    public static readonly float[] BigLoad = { 1f, 1f, 0.5f };   // 每一級佔的負荷
    public static readonly string[] BigDesc =
    {
        "每一級：靈活 +1、穩定 +1，方向盤轉得比較多",
        "每一級：穩定 +1、舒適 +1，坑洞的顛簸傳進車內比較少",
        "Lv1：急煞時貨物不會飛出去　Lv2：貨物也比較不怕震",
    };
    public static readonly UiIcon[] BigIcons = { UiIcon.Car, UiIcon.FaceHappy, UiIcon.Cargo };

    // ── 方向盤（配件 》方向盤）：一台車一個 ──
    public static readonly string[] WheelNames = { "汽車方向盤", "卡車方向盤", "賽車方向盤", "水晶球方向盤", "街機搖桿" };
    public static readonly string[] WheelIntro =
    {
        "一般汽車的方向盤。", "又大又重的卡車方向盤。", "小小的賽車方向盤，轉一點就轉很多。",
        "一顆會發光的水晶球，看起來很厲害。", "遊樂場拆下來的街機搖桿。",
    };
    public static readonly string[] WheelUse =
    {
        "什麼都普通，初始就有。",
        "轉得慢、轉不多，但很穩。（靈活 −1、穩定 +2）",
        "轉向角大、反應快，高速也轉得動；容易甩尾。（靈活 +2、穩定 −1）",
        "左右顛倒：往左打變右轉、往右打變左轉。（靈活 +1、舒適 −1）\n但水晶球能讓車子變成靈魂：別的車、行人、三角錐、瓦斯桶這些會動的障礙物，可以直接穿過去 3 次！（牆壁、建築、地面照樣會撞）\n穿完 3 次水晶球就碎了，方向也恢復正常。",
        "開起來跟一般方向盤一樣；搓招 ↓↘→＋攻擊鍵 從車頭發射波動拳，把擋路的車轟飛！（鍵盤 S→D＋滑鼠左鍵；手把 ↓↘→＋□慢／×中／○快）兩個攻擊鍵一起按是 OD 波動拳：打兩下！",
    };
    public static readonly float[] WheelLoad = { 0f, 1f, 1f, 0.5f, 1.5f };
    static readonly float[] WheelAgility = { 0f, -1f, 2f, 1f, 0f };
    static readonly float[] WheelStability = { 0f, 2f, -1f, 0f, 0f };
    static readonly float[] WheelComfort = { 0f, 0f, 0f, -1f, 0f };

    // ── 材質（車體 》材質）：用刷子一塊一塊塗在主體、薄板上；形狀不變，只換樣子和數值 ──
    public static readonly string[] MatNames = { "鋼板", "木板", "防彈裝甲", "奈米癒合", "果凍", "玻璃" };
    public static readonly string[] MatIntro =
    {
        "一般的鋼板車身。", "木板釘成的車身。", "坦克等級的厚裝甲。", "會自己長回來的奈米金屬。", "整台車都是果凍做的。", "整台車都是玻璃做的。",
    };
    public static readonly string[] MatUse =
    {
        "什麼都普通，初始就有。",
        "很輕，跑得快一點；但很不耐撞，一撞就碎成木片。（速度 +0.5、穩定 −0.5）",
        "幾乎撞不壞，每塊主體多撐 50% 負荷；但超級重，跑不快。（速度 −1、穩定 +1）",
        "撞掉的主體、薄板過幾秒會自己飛回來黏好。",
        "撞到東西會彈開，車身一直 Q 彈晃動；每塊主體只撐一半負荷。（舒適 +1、穩定 −1）",
        "透明，看得到裡面的乘客和貨物；很脆，一撞就碎。",
    };
    public static readonly float[] MatLoad = { 0f, 0f, 0f, 0f, 0f, 0f };
    public static readonly float[] MatCapacityMul = { 1f, 1f, 1.5f, 1f, 0.5f, 1f };   // 每塊主體提供的負荷上限倍率
    public static readonly float[] MatMassMul = { 1f, 0.5f, 2.5f, 1f, 0.6f, 1f };
    public static readonly float[] MatStrengthMul = { 1f, 0.45f, 4f, 1f, 0.8f, 0.35f };
    static readonly float[] MatSpeed = { 0f, 0.5f, -1f, 0f, 0f, 0f };
    static readonly float[] MatStability = { 0f, -0.5f, 1f, 0f, -1f, 0f };
    static readonly float[] MatComfort = { 0f, 0f, 0f, 0f, 1f, 0f };
    public static int MatOf(Equipment e) { return e == null ? 0 : Mathf.Clamp(e.material, 0, MatNames.Length - 1); }
    public static int ClampMat(int m) { return Mathf.Clamp(m, 0, MatNames.Length - 1); }

    /// <summary>
    /// 材質的性能、負荷上限（當成看不見的零件加總）。每一塊主體、薄板照自己的材質算：
    /// 速度／穩定／舒適照「這種材質佔幾成」打折（整台都是木頭才是完整的 +0.5）；負荷上限每一塊照倍率加減。
    /// </summary>
    public static List<PartDef> MatDefs(IEnumerable<KeyValuePair<PartDef, int>> blocks)
    {
        var list = new List<PartDef>();
        if (blocks == null) return list;
        int total = 0;
        var count = new int[MatNames.Length];
        float capExtra = 0f;
        foreach (var kv in blocks)
        {
            if (kv.Key == null || !kv.Key.IsBodyLike) continue;
            int m = ClampMat(kv.Value);
            total++; count[m]++;
            capExtra += kv.Key.loadCapacity * (MatCapacityMul[m] - 1f);
        }
        if (total == 0) return list;
        for (int m = 1; m < MatNames.Length; m++)
        {
            if (count[m] == 0) continue;
            float f = (float)count[m] / total;
            list.Add(new PartDef { type = PartType.Special, displayName = MatNames[m], speed = MatSpeed[m] * f, stability = MatStability[m] * f, comfort = MatComfort[m] * f });
        }
        if (capExtra != 0f) list.Add(new PartDef { type = PartType.Special, displayName = "材質", loadCapacity = capExtra });
        return list;
    }

    public static List<PartDef> MatDefs(CarBlueprint bp)
    {
        var l = new List<KeyValuePair<PartDef, int>>();
        if (bp != null) foreach (var b in bp.blocks) l.Add(new KeyValuePair<PartDef, int>(CarLibrary.FindPart(b.part), b.mat));
        return MatDefs(l);
    }

    public static List<PartDef> MatDefs(IEnumerable<KeyValuePair<Vector3Int, GameObject>> blocks)
    {
        var l = new List<KeyValuePair<PartDef, int>>();
        if (blocks != null)
            foreach (var kv in blocks)
            {
                var bi = kv.Value != null ? kv.Value.GetComponent<BlockInfo>() : null;
                if (bi != null && bi.def != null) l.Add(new KeyValuePair<PartDef, int>(bi.def, bi.mat));
            }
        return MatDefs(l);
    }

    // ── 懸吊（配件 》懸吊）：一台車一組 ──
    public static readonly string[] SuspNames = { "家用車懸吊", "賽道懸吊", "越野懸吊", "力場懸吊", "果凍懸吊" };
    public static readonly string[] SuspIntro =
    {
        "一般家用車的彈簧避震。", "又硬又短的賽道避震，車身壓得很低。", "長行程的越野避震，車身墊得很高。",
        "用力場托住車身的未來科技。", "整台車變得像果凍一樣 Q 彈。",
    };
    public static readonly string[] SuspUse =
    {
        "什麼都普通，初始就有。",
        "重心低、過彎很穩；但坑洞的顛簸全部傳進車內。（穩定 +2、舒適 −1）",
        "坑洞、台階都吃得掉；重心變高比較容易翻。（穩定 −1、舒適 +1）",
        "從高處掉下來不會摔壞，乘客也不會受傷。（穩定 +1、舒適 +1，很重）",
        "落地、撞到東西會一直彈，車身晃來晃去。（穩定 −2、舒適 +2）",
    };
    public static readonly float[] SuspLoad = { 0f, 1f, 1.5f, 2f, 1f };
    static readonly float[] SuspStability = { 0f, 2f, -1f, 1f, -2f };
    static readonly float[] SuspComfort = { 0f, -1f, 1f, 1f, 2f };
    static readonly float[] SuspValue = { 0f, -0.5f, 1.5f, 1f, 2f };   // 避震值：越高顛簸傳進車內越少
    public static float SuspensionOf(Equipment e) { return e == null ? 0f : SuspValue[Mathf.Clamp(e.suspType, 0, SuspValue.Length - 1)]; }

    // ── 尾翼、保險桿（配備）：一台車一個，0 = 不裝 ──
    public static readonly string[] WingNames = { "不裝尾翼", "擾流板", "大尾翼", "流彩大尾翼", "風箏" };
    public static readonly string[] WingIntro = { "車尾什麼都不裝。", "車尾一片小小的擾流板。", "車尾架高的大尾翼。", "會發光的大尾翼。", "車尾綁一個大風箏。" };
    public static readonly string[] WingUse =
    {
        "不佔負荷。", "受風面積 −10%、穩定 +0.5。", "受風面積 −25%、穩定 +1，強風比較不會被吹翻。",
        "跟大尾翼一樣；開快的時候車尾拖出一道彩虹光尾。",
        "開越快風箏拉越大力，車尾會被拉起來，開太快整台車可能飄起來。（穩定 −1，受風面積 +30%）",
    };
    public static readonly float[] WingLoad = { 0f, 0.5f, 1f, 1f, 0.5f };
    static readonly float[] WingStability = { 0f, 0.5f, 1f, 1f, -1f };
    public static readonly string[] GuardNames = { "不裝保險桿", "防刮桿", "防撞鋼管", "鏟雪板", "雷射", "橡皮鴨鴨" };
    public static readonly string[] GuardIntro =
    {
        "車頭車尾什麼都不裝。", "薄薄一條橡膠防刮條。", "又粗又重的鍍鉻鋼管保險桿。",
        "車頭裝一片黃色的大鏟子。", "車頭一道紅色雷射光。", "車頭排一排黃色橡皮小鴨。",
    };
    public static readonly string[] GuardUse =
    {
        "不佔負荷。", "很輕，耐撞 +10%。", "耐撞 +25%。",
        "很重；正前方撞到的車子、油桶會被鏟開推走，車頭不會撞壞。",
        "正前方碰到的車子、油桶會被切成兩半（機車只會被撞倒）。",
        "正前方撞到東西會「嘎」一聲彈開，車頭不會撞壞。",
    };
    public static readonly float[] GuardLoad = { 0f, 0.5f, 1f, 2.5f, 2f, 0.5f };

    // ── 小的（勾選）──
    public static readonly string[] SmallNames = { "大燈", "雨刷", "尾翼", "涉水管", "保險桿", "喇叭", "安全氣囊" };
    public static readonly float[] SmallLoad = { 0.5f, 0.5f, 1f, 0.5f, 1f, 0.5f, 1f };
    public static readonly string[] SmallDesc =
    {
        "雷雨、起霧時看得比較遠",
        "大雨時擋風玻璃比較看得清楚",
        "強風比較不會被吹翻（受風面積 -25%、穩定 +1）",
        "淹水路段引擎比較不會進水（先裝起來帥）",
        "撞到東西比較不會壞（耐撞 +25%）",
        "叭——！（搞笑擔當）",
        "撞擊、急煞時乘客受的傷減半",
    };

    public static int GetBig(Equipment e, int i) { return i == 0 ? e.steer : i == 1 ? e.susp : e.secure; }
    public static void SetBig(Equipment e, int i, int v)
    {
        v = Mathf.Clamp(v, 0, BigMax[i]);
        if (i == 0) e.steer = v; else if (i == 1) e.susp = v; else e.secure = v;
    }

    public static bool GetSmall(Equipment e, int i)
    {
        switch (i)
        {
            case 0: return e.lights;
            case 1: return e.wiper;
            case 2: return e.spoiler;
            case 3: return e.snorkel;
            case 4: return e.bumper;
            case 5: return e.horn;
            default: return e.airbag;
        }
    }

    public static void SetSmall(Equipment e, int i, bool v)
    {
        switch (i)
        {
            case 0: e.lights = v; break;
            case 1: e.wiper = v; break;
            case 2: e.spoiler = v; break;
            case 3: e.snorkel = v; break;
            case 4: e.bumper = v; break;
            case 5: e.horn = v; break;
            default: e.airbag = v; break;
        }
    }

    /// <summary>配備一共佔多少負荷。</summary>
    public static float Load(Equipment e)
    {
        if (e == null) return 0f;
        float s = 0f;
        s += GetBig(e, 2) * BigLoad[2];   // 固定（操縱改成方向盤、懸吊改成 suspType）
        s += SuspLoad[Mathf.Clamp(e.suspType, 0, SuspLoad.Length - 1)];
        for (int i = 0; i < SmallNames.Length; i++) if (i != 2 && i != 4 && GetSmall(e, i)) s += SmallLoad[i];   // 尾翼、保險桿另外算
        s += WheelLoad[Mathf.Clamp(e.wheel, 0, WheelLoad.Length - 1)];
        s += WingLoad[Mathf.Clamp(e.wing, 0, WingLoad.Length - 1)];
        s += GuardLoad[Mathf.Clamp(e.guard, 0, GuardLoad.Length - 1)];
        return s;
    }

    /// <summary>
    /// 把配備當成「看不見的零件」：性能和負荷照零件一樣加總（VehicleStats、訂單檢查直接沿用）。
    /// </summary>
    public static List<PartDef> Defs(Equipment e)
    {
        var list = new List<PartDef>();
        if (e == null) return list;
        int wh = Mathf.Clamp(e.wheel, 0, WheelNames.Length - 1);
        if (wh > 0) list.Add(new PartDef { type = PartType.Special, displayName = WheelNames[wh], agility = WheelAgility[wh], stability = WheelStability[wh], comfort = WheelComfort[wh], load = WheelLoad[wh] });
        int wg = Mathf.Clamp(e.wing, 0, WingNames.Length - 1);
        if (wg > 0) list.Add(new PartDef { type = PartType.Special, displayName = WingNames[wg], stability = WingStability[wg], load = WingLoad[wg] });
        int gd = Mathf.Clamp(e.guard, 0, GuardNames.Length - 1);
        if (gd > 0) list.Add(new PartDef { type = PartType.Special, displayName = GuardNames[gd], load = GuardLoad[gd] });
        int sp = Mathf.Clamp(e.suspType, 0, SuspNames.Length - 1);
        if (sp > 0) list.Add(new PartDef { type = PartType.Special, displayName = SuspNames[sp], stability = SuspStability[sp], comfort = SuspComfort[sp], load = SuspLoad[sp] });
        // 材質改成每一塊自己的：性能在 MatDefs 算（呼叫的地方另外加）
        if (e.secure > 0) list.Add(new PartDef { type = PartType.Special, displayName = "固定 Lv" + e.secure, load = e.secure * BigLoad[2] });
        for (int i = 0; i < SmallNames.Length; i++)
        {
            if (i == 2 || i == 4 || !GetSmall(e, i)) continue;   // 尾翼、保險桿在上面
            list.Add(new PartDef { type = PartType.Special, displayName = SmallNames[i], load = SmallLoad[i] });
        }
        return list;
    }

    /// <summary>開車手感：方向盤決定轉角、反應、左右顛倒；街機搖桿能發波動拳；保險桿讓車子比較耐撞。</summary>
    public static void ApplyToDriver(VehicleDriver d, Equipment e)
    {
        if (d == null || e == null) return;
        e.Upgrade();
        switch (Mathf.Clamp(e.wheel, 0, WheelNames.Length - 1))
        {
            case 1: d.maxSteerAngle = 20f; d.highSpeedSteerFactor = 0.5f; d.steerSpring = 90f; break;    // 卡車：轉得慢、轉不多
            case 2: d.maxSteerAngle = 36f; d.highSpeedSteerFactor = 0.55f; d.steerSpring = 320f; break;  // 賽車：轉得多、反應快
            case 3: d.maxSteerAngle = 30f; d.invertSteer = true; d.ghostThrough = true; d.ghostCharges = 3; break;   // 水晶球：左右顛倒，能穿過會動的障礙物 3 次，用完碎掉、方向恢復
            case 4: d.maxSteerAngle = 28f; d.hadouken = true; break;                                      // 街機搖桿：波動拳
            default: d.maxSteerAngle = 28f; break;                                                         // 汽車
        }
        switch (Mathf.Clamp(e.suspType, 0, SuspNames.Length - 1))
        {
            case 1: d.wheelScale *= 0.88f; break;   // 賽道：車身壓低
            case 2: d.wheelScale *= 1.2f; break;    // 越野：車身墊高、輪子大
            case 3: d.fallImmune = true; break;     // 力場：落地不壞
            case 4: d.jelly = true; break;          // 果凍：Q 彈
        }
        if (e.guard == 1) d.strengthMultiplier *= 1.1f;
        else if (e.guard == 2) d.strengthMultiplier *= 1.25f;
        d.guardKind = e.guard;     // 鏟雪板、雷射、橡皮鴨鴨：撞到前面的東西有特殊效果
        d.kite = e.wing == 4;      // 風箏：開越快拉越大力
        // 材質：每一塊主體、薄板自己的（VehicleDriver.Build 照 BlockInfo.mat 算）
    }
}
