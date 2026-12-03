using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 車子的「物理參數」：由零件擺放位置算出來，組車畫面即時顯示，實測時用來判定、寫診斷書。
///   重心高度：越高越容易翻（尤其急轉彎、強側風）
///   受風面積：側面的面積 + 防雨棚的風帆效果
///   避震值：顛簸時傳到乘客/貨物的 G 力會乘上 GScale
///   遮雨：座位和載物籃上方有沒有東西擋
///   固定網：載物籃旁邊有沒有固定網
/// 車廠裡一格 = 1 公尺；開到城市時車子會縮小（CityCellSize），長度、面積都照比例換算。
/// </summary>
public struct VehicleProfile
{
    // 城市裡一格多大（公尺）。隊友把城市裡的車縮小一半，避免 5 格寬的車佔兩條車道。
    public const float CityCellSize = 0.5f;

    public float mass;
    public float comHeight;        // 重心離地高度 (m)
    public float trackWidth;       // 左右輪距 (m)
    public float windArea;         // 受風面積 (m²)
    public float windCenterHeight; // 受風中心離地高度 (m)
    public float suspension;       // 避震值總和
    public int seats, cargoSlots;
    public int coveredSeats, coveredCargo;
    public int securedCargo;
    public int wheels, engines;
    public float clearance;        // 底盤離地高度 (m)

    // 顛簸傳到車內的比例：沒避震 1.0，1 個 0.67，2 個 0.5，3 個 0.4（最多算 4 個）
    public float GScale => 1f / (1f + 0.5f * Mathf.Min(suspension, 4f));
    // 側翻穩定度：半輪距 / 重心高度，越大越穩，低於 1 就很危險
    public float TipRatio => comHeight > 0.01f ? (trackWidth * 0.5f) / comHeight : 9f;
    public float SeatCoverage => seats > 0 ? coveredSeats / (float)seats : 1f;
    public float CargoCoverage => cargoSlots > 0 ? coveredCargo / (float)cargoSlots : 1f;

    public static VehicleProfile From(CarBlueprint bp, float cell = 1f)
    {
        var list = new List<KeyValuePair<Vector3Int, PartDef>>();
        if (bp != null)
            foreach (var b in bp.blocks)
            {
                var d = CarLibrary.FindPart(b.part);
                if (d != null) list.Add(new KeyValuePair<Vector3Int, PartDef>(new Vector3Int(b.x, b.y, b.z), d));
            }
        return From(list, cell);
    }

    public static VehicleProfile From(List<KeyValuePair<Vector3Int, PartDef>> parts, float cell = 1f)
    {
        var p = new VehicleProfile();
        if (parts.Count == 0) return p;
        const float wheelScale = 1.3f;   // 跟 VehicleDriver.wheelScale 一樣

        var map = new Dictionary<Vector3Int, PartDef>();
        foreach (var kv in parts) map[kv.Key] = kv.Value;

        // 地面 = 最低的輪胎底部（沒有輪胎就是最低方塊的底）
        float ground = float.MaxValue;
        int minWX = int.MaxValue, maxWX = int.MinValue;
        foreach (var kv in parts)
        {
            if (kv.Value.IsWheel)
            {
                float r = 0.5f * wheelScale * kv.Value.WheelRadiusMul;
                ground = Mathf.Min(ground, kv.Key.y + 0.5f - r);
                minWX = Mathf.Min(minWX, kv.Key.x); maxWX = Mathf.Max(maxWX, kv.Key.x);
                p.wheels++;
            }
        }
        if (ground == float.MaxValue)
        {
            ground = int.MaxValue;
            foreach (var kv in parts) ground = Mathf.Min(ground, kv.Key.y);
        }
        p.trackWidth = p.wheels > 0 ? (maxWX - minWX) : 0f;

        float lowestBody = float.MaxValue;
        float mSum = 0f, ySum = 0f;
        var silhouette = new HashSet<Vector2Int>();
        float sailArea = 0f, windMoment = 0f;
        foreach (var kv in parts)
        {
            var d = kv.Value; var c = kv.Key;
            float y = c.y + 0.5f - ground;    // 這一格中心離地
            mSum += d.mass; ySum += d.mass * y;
            if (d.type == PartType.Engine) p.engines++;
            p.suspension += d.suspension;
            if (!d.IsWheel)
            {
                lowestBody = Mathf.Min(lowestBody, c.y - ground);
                if (silhouette.Add(new Vector2Int(c.y, c.z))) windMoment += y;
            }
            if (d.sail > 0f) { sailArea += d.sail; windMoment += d.sail * (y + 0.5f); }

            if (d.seats > 0)
            {
                p.seats += d.seats;
                if (HasRoofAbove(map, c)) p.coveredSeats += d.seats;
            }
            if (d.cargoSlots > 0)
            {
                p.cargoSlots += d.cargoSlots;
                if (HasRoofAbove(map, c)) p.coveredCargo += d.cargoSlots;
                if (HasNetNear(map, c)) p.securedCargo += d.cargoSlots;
            }
        }
        // 輪胎側面也吃一點風
        float wheelArea = p.wheels * 0.25f;
        p.mass = mSum;
        p.comHeight = mSum > 0f ? ySum / mSum : 0f;
        p.windArea = silhouette.Count + sailArea + wheelArea;
        p.windCenterHeight = p.windArea > 0f ? (windMoment + wheelArea * 0.5f) / p.windArea : 0f;
        p.clearance = lowestBody == float.MaxValue ? 0f : Mathf.Max(0f, lowestBody);

        // 換算成實際尺寸（長度 × cell，面積 × cell²）；重量不變
        p.comHeight *= cell; p.trackWidth *= cell; p.windCenterHeight *= cell; p.clearance *= cell;
        p.windArea *= cell * cell;
        return p;
    }

    public static bool HasRoofAbove(Dictionary<Vector3Int, PartDef> map, Vector3Int c)
    {
        foreach (var kv in map)
            if (kv.Key.x == c.x && kv.Key.z == c.z && kv.Key.y > c.y && kv.Value.roof) return true;
        return false;
    }

    static readonly Vector3Int[] Dirs =
    {
        new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0), new Vector3Int(0, 1, 0),
        new Vector3Int(0, -1, 0), new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1)
    };

    public static bool HasNetNear(Dictionary<Vector3Int, PartDef> map, Vector3Int c)
    {
        foreach (var d in Dirs)
        {
            PartDef n;
            if (map.TryGetValue(c + d, out n) && n.cargoNet) return true;
        }
        return false;
    }
}
