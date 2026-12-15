using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 車廠組裝的「上一步／下一步」（Ctrl+Z／Ctrl+Y、左下角按鈕）。
/// 做法：GridBuilder 每次有改動（ChangeVersion 變了）就拍一張整台車的快照（CarBlueprint），
/// 跟上一張不一樣才記下來；上一步／下一步就是把那張快照讀回去（LoadBlueprint）。
/// 放零件、拆零件、換底盤、換輪胎、車漆貼紙、配備、按 E 重置車庫 都算一步。
/// 接新委託（GridBuilder.ResetCar）時紀錄清空。
/// </summary>
public class BuildHistory
{
    const int Max = 60;   // 最多記幾步

    readonly List<CarBlueprint> undo = new List<CarBlueprint>();
    readonly List<CarBlueprint> redo = new List<CarBlueprint>();
    CarBlueprint current;
    string currentKey;
    int seenVersion = int.MinValue, seenEpoch = int.MinValue;

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    /// <summary>每格呼叫（組裝畫面、沒在試駕時）：有改動就記一步。</summary>
    public void Track(GridBuilder b)
    {
        if (b == null || b.IsTestDriving) return;
        if (b.ResetEpoch != seenEpoch)
        {
            seenEpoch = b.ResetEpoch;
            undo.Clear(); redo.Clear();
            current = null; currentKey = null;
            seenVersion = int.MinValue;
        }
        if (b.ChangeVersion == seenVersion) return;
        seenVersion = b.ChangeVersion;

        var snap = b.Snapshot();
        string key = Key(snap);
        if (current == null) { current = snap; currentKey = key; return; }
        if (key == currentKey) return;   // 沒有真的變（例如試駕回來）

        undo.Add(current);
        if (undo.Count > Max) undo.RemoveAt(0);
        redo.Clear();
        current = snap; currentKey = key;
    }

    public bool Undo(GridBuilder b) { return Step(b, undo, redo); }
    public bool Redo(GridBuilder b) { return Step(b, redo, undo); }

    bool Step(GridBuilder b, List<CarBlueprint> from, List<CarBlueprint> to)
    {
        if (b == null || b.IsTestDriving || from.Count == 0) return false;
        Track(b);                       // 這一格剛改的先記起來
        if (from.Count == 0) return false;
        to.Add(current);
        current = from[from.Count - 1];
        from.RemoveAt(from.Count - 1);
        b.LoadBlueprint(current);
        currentKey = Key(current);
        seenVersion = b.ChangeVersion;  // 讀回去造成的改動不算新的一步
        return true;
    }

    /// <summary>快照的比對字串：零件排序後才比（字典順序不一樣也算同一台車）。</summary>
    static string Key(CarBlueprint bp)
    {
        var parts = new List<string>(bp.blocks.Count);
        foreach (var x in bp.blocks) parts.Add(JsonUtility.ToJson(x));
        parts.Sort(System.StringComparer.Ordinal);
        return bp.paint + "|" + bp.sticker + "|" + (bp.equip != null ? JsonUtility.ToJson(bp.equip) : "") + "|" + string.Join(";", parts);
    }
}
