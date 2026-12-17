using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

[Serializable]
public class BlueprintBlock
{
    public int x, y, z;
    public string part;     // PartType 的名字，例如 "Body"、"Wheel"
    public int rx, ry, rz;  // 旋轉角度（90 的倍數；只有車身零件會轉，舊藍圖沒有這欄 = 0）
    public int mat;         // 材質（EquipmentCatalog.MatNames，0 鋼板）：只有主體、薄板有
    public int paint;       // 車漆（CarDecor.Paints，0 原色）
    public int[] stk;       // 六個面的貼紙（BlockInfo.stickers；沒貼可以是 null）

    public Quaternion Rotation => Quaternion.Euler(rx, ry, rz);

    public void SetRotation(Quaternion q)
    {
        Vector3 e = q.eulerAngles;
        rx = Snap(e.x); ry = Snap(e.y); rz = Snap(e.z);
    }

    static int Snap(float a) { return ((Mathf.RoundToInt(a / 90f) % 4) + 4) % 4 * 90; }

    public static BlueprintBlock From(Vector3Int cell, PartDef def, Quaternion rot)
    {
        var b = new BlueprintBlock { x = cell.x, y = cell.y, z = cell.z, part = def.PartKey };
        if (def.rotatable) b.SetRotation(rot);
        return b;
    }

    public Vector3Int Anchor => new Vector3Int(x, y, z);

    /// <summary>連外觀、材質一起記下來。</summary>
    public static BlueprintBlock From(Vector3Int cell, BlockInfo info)
    {
        var b = From(cell, info.def, info.rot);
        b.mat = info.mat; b.paint = info.paint;
        bool any = false;
        if (info.stickers != null) foreach (var s in info.stickers) if (s > 0) any = true;
        if (any) b.stk = (int[])info.stickers.Clone();
        return b;
    }
}

[Serializable]
public class CarBlueprint
{
    public string name = "NewCar";
    public int version = CurrentVersion;
    // 版本 2：半格網格（主體、輪胎 2×2×2，薄板 2×2×1，其他配件 1×1×1）。讀到舊版會自動換算
    // 版本 3：材質、車漆、貼紙改成每一塊自己的（BlueprintBlock.mat / paint / stk）
    public const int CurrentVersion = 3;
    public int paint;       // （舊）整台車的車漆：版本 3 起搬到每一塊，這裡讀完就歸 0
    public int sticker;     // （舊）整台車的貼紙：版本 3 起改成貼在每一塊的面上，舊的自動貼紙不再使用
    public List<BlueprintBlock> blocks = new List<BlueprintBlock>();
    public Equipment equip = new Equipment();   // 固定配件（操縱、懸吊、固定的等級，大燈、雨刷……）

    /// <summary>舊版（1 格 = 1 m）的藍圖換成半格網格：座標 ×2；舊的薄板（貼在格子某一邊的半格）換成新的 2×2×1 薄板。</summary>
    public void Upgrade()
    {
        if (version >= CurrentVersion) return;
        if (version < 2) UpgradeGrid();
        if (version < 3) UpgradeLook();
        version = CurrentVersion;
    }

    /// <summary>版本 3：整台車的材質、車漆搬到每一塊主體／薄板上（舊的自動貼紙拿掉）。</summary>
    void UpgradeLook()
    {
        int m = equip != null ? equip.material : 0;
        foreach (var b in blocks)
        {
            var d = CarLibrary.FindPart(b.part);
            if (d == null || !d.IsBodyLike) continue;
            if (b.mat == 0) b.mat = m;
            if (b.paint == 0) b.paint = paint;
        }
        if (equip != null) equip.material = 0;
        paint = 0; sticker = 0;
    }

    void UpgradeGrid()
    {
        foreach (var b in blocks)
        {
            Vector3Int a = new Vector3Int(b.x, b.y, b.z) * 2;
            if (b.part == "BodyHalf")
            {
                // 舊薄板：沒轉時在格子下半部；轉過的話照方向看貼在哪一邊
                Vector3 d = b.Rotation * Vector3.down;
                Vector3Int side = new Vector3Int(Mathf.RoundToInt(d.x), Mathf.RoundToInt(d.y), Mathf.RoundToInt(d.z));
                int axis = side.x != 0 ? 0 : side.y != 0 ? 1 : 2;
                if (side.x > 0) a.x += 1;
                if (side.y > 0) a.y += 1;
                if (side.z > 0) a.z += 1;
                b.SetRotation(PartDef.SlabRotation(axis));
            }
            b.x = a.x; b.y = a.y; b.z = a.z;
        }

        // 比 2×2×2 小的零件（座椅、引擎、載物籃）：在原本那一大格裡，挑一個最能貼住旁邊零件的位置，免得變成碎片掉下去
        var occ = new HashSet<Vector3Int>();
        var small = new List<BlueprintBlock>();
        var sizes = new Dictionary<BlueprintBlock, Vector3Int>();
        foreach (var b in blocks)
        {
            var d = CarLibrary.FindPart(b.part);
            if (d == null) continue;
            var size = d.FootprintFor(b.Rotation);
            sizes[b] = size;
            bool fits = size.x <= 2 && size.y <= 2 && size.z <= 2 && size != new Vector3Int(2, 2, 2);
            if (fits && b.part != "BodyHalf") { small.Add(b); continue; }
            foreach (var c in PartDef.Cells(b.Anchor, size)) occ.Add(c);
        }
        Vector3Int[] dirs = { Vector3Int.right, Vector3Int.left, Vector3Int.up, Vector3Int.down, new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1) };
        var region = new Dictionary<BlueprintBlock, Vector3Int>();
        foreach (var b in small) { region[b] = b.Anchor; foreach (var c in PartDef.Cells(b.Anchor, sizes[b])) occ.Add(c); }
        for (int pass = 0; pass < 3; pass++)   // 小零件之間也會互相貼，多排幾次
            foreach (var b in small)
            {
                var sz = sizes[b];
                foreach (var c in PartDef.Cells(b.Anchor, sz)) occ.Remove(c);
                Vector3Int baseA = region[b], best = b.Anchor;
                int bestScore = int.MinValue;
                foreach (var off in PartDef.Cells(Vector3Int.zero, new Vector3Int(3 - sz.x, 3 - sz.y, 3 - sz.z)))
                {
                    var a = baseA + off;
                    bool clash = false;
                    foreach (var c in PartDef.Cells(a, sz)) if (occ.Contains(c)) { clash = true; break; }
                    if (clash) continue;
                    int score = 0;
                    foreach (var c in PartDef.Cells(a, sz))
                        foreach (var d in dirs) if (occ.Contains(c + d)) score++;
                    score = score * 10 - off.y;   // 一樣好就選低的
                    if (score > bestScore) { bestScore = score; best = a; }
                }
                b.x = best.x; b.y = best.y; b.z = best.z;
                foreach (var c in PartDef.Cells(best, sz)) occ.Add(c);
            }
    }
}

public static class CarLibrary
{
    const string Folder = "Cars";

    static string SaveDir { get { return Path.Combine(Application.persistentDataPath, Folder); } }

    public static string SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "NewCar";
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }

    // 玩家存檔：寫到電腦的使用者資料夾，不會進 Git
    public static string Save(CarBlueprint bp)
    {
        bp.name = SafeName(bp.name);
        Directory.CreateDirectory(SaveDir);
        string path = Path.Combine(SaveDir, bp.name + ".json");
        File.WriteAllText(path, JsonUtility.ToJson(bp, true));
        return path;
    }

    // 先找玩家存檔，找不到再找專案內建的範例車（Assets/Resources/Cars）
    public static CarBlueprint Load(string name)
    {
        name = SafeName(name);
        string path = Path.Combine(SaveDir, name + ".json");
        CarBlueprint bp = null;
        if (File.Exists(path))
            bp = JsonUtility.FromJson<CarBlueprint>(File.ReadAllText(path));
        else
        {
            TextAsset ta = Resources.Load<TextAsset>(Folder + "/" + name);
            if (ta != null) bp = JsonUtility.FromJson<CarBlueprint>(ta.text);
        }
        if (bp != null) bp.Upgrade();
        return bp;
    }

    public static PartDef FindPart(string typeName)
    {
        var ch = ChassisCatalog.FindPart(typeName);   // 底盤：Chassis_Sedan……
        if (ch != null) return ch;
        var tr = TireCatalog.FindPart(typeName);      // 輪胎：Tire_Slick……
        if (tr != null) return tr;
        var en = EngineCatalog.FindPart(typeName);    // 引擎：Engine_Jet……（舊的「Engine」＝下面找到的汽油引擎）
        if (en != null) return en;
        foreach (var d in PartCatalog.All)
            if (d.PartKey == typeName) return d;   // 座椅、載物欄的變化款：Seat_Sofa、Cargo_Safe……
        foreach (var d in PartCatalog.All)
            if (d.type.ToString() == typeName) return d;
        return null;
    }
}