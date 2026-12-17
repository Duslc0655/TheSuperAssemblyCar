using System.Collections.Generic;
using UnityEngine;

public class BlockInfo : MonoBehaviour
{
    public PartDef def;

    public float cellSize = 1f;          // 一格多大（公尺）
    public Vector3Int size = Vector3Int.one;   // 佔幾格（主體、輪胎 2×2×2，薄板照方向，其他 1×1×1）
    public Quaternion rot = Quaternion.identity;   // 藍圖裡記的方向（只有薄板會轉；物件本身不轉）

    // 外觀、材質（只有主體、薄板用得到；車廠用刷子一塊一塊塗）
    public int mat;     // 材質：EquipmentCatalog.MatNames 的編號（0 鋼板）
    public int paint;   // 車漆：CarDecor.Paints 的編號（0 原色）
    public int[] stickers = new int[6];   // 每一面的貼紙（CarDecor.Stickers 的編號，0 = 沒貼）：0 右 1 左 2 上 3 下 4 前 5 後

    /// <summary>六個面的方向（跟 stickers 的編號一樣）。</summary>
    public static readonly Vector3Int[] FaceDirs = { Vector3Int.right, Vector3Int.left, Vector3Int.up, Vector3Int.down, new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1) };
    /// <summary>法線（車子座標）→ 最接近的面編號。</summary>
    public static int FaceOf(Vector3 n)
    {
        Vector3 a = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
        if (a.x >= a.y && a.x >= a.z) return n.x > 0f ? 0 : 1;
        if (a.y >= a.z) return n.y > 0f ? 2 : 3;
        return n.z > 0f ? 4 : 5;
    }

    /// <summary>從藍圖讀外觀、材質。</summary>
    public void SetLook(BlueprintBlock b)
    {
        if (b == null) return;
        mat = b.mat; paint = b.paint;
        stickers = new int[6];
        if (b.stk != null) for (int i = 0; i < 6 && i < b.stk.Length; i++) stickers[i] = b.stk[i];
    }

    /// <summary>佔的每一格（cell 是最小角那一格）。</summary>
    public IEnumerable<Vector3Int> Cells() { return PartDef.Cells(cell, size); }

    [System.NonSerialized] public Vector3Int cell;
    [System.NonSerialized] public bool broken;
    [System.NonSerialized] public VehicleChunk chunk;
}