using System.Collections.Generic;
using UnityEngine;

public class BlockInfo : MonoBehaviour
{
    public PartDef def;

    public float cellSize = 1f;          // 一格多大（公尺）
    public Vector3Int size = Vector3Int.one;   // 佔幾格（主體、輪胎 2×2×2，薄板照方向，其他 1×1×1）
    public Quaternion rot = Quaternion.identity;   // 藍圖裡記的方向（只有薄板會轉；物件本身不轉）

    /// <summary>佔的每一格（cell 是最小角那一格）。</summary>
    public IEnumerable<Vector3Int> Cells() { return PartDef.Cells(cell, size); }

    [System.NonSerialized] public Vector3Int cell;
    [System.NonSerialized] public bool broken;
    [System.NonSerialized] public VehicleChunk chunk;
}