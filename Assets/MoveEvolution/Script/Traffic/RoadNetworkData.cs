using System.Collections.Generic;
using UnityEngine;

// 城市路網的存檔格式（由 RoadNetworkBaker 從道路模型自動產生，存在 Resources/RoadNetwork.json）
// 節點 = 路口或路的盡頭；邊 = 兩個節點之間的道路中心線。

[System.Serializable]
public class RoadNodeData
{
    public Vector3 p;       // 路口中心
    public float r;         // 路口半徑：車道在這個距離外結束，裡面用轉彎曲線接起來
}

[System.Serializable]
public class RoadEdgeData
{
    public int a, b;                                // 兩端節點
    public List<Vector3> pts = new List<Vector3>(); // 中心線，從 a 走到 b
    public List<float> hw = new List<float>();      // 每個點的半路寬（公尺）
    public float length;
}

[System.Serializable]
public class RoadNetworkData
{
    public int version = 1;
    public float cellSize = 1f;
    public List<RoadNodeData> nodes = new List<RoadNodeData>();
    public List<RoadEdgeData> edges = new List<RoadEdgeData>();
}
