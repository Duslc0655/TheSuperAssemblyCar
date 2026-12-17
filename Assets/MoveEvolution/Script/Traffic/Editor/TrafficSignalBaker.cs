using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 把城市模型裡合併在一起的號誌燈網格（Prop_TrafficLights_Lamps_sig_red/yel/grn_Cxx）拆成一顆一顆，
/// 記下每顆燈的位置、朝向、大小、顏色，存成 Resources/TrafficSignalLamps.json 給執行時的 TrafficSignals 用。
/// 城市模型換過（號誌燈位置變了）要重跑一次。
/// </summary>
public static class TrafficSignalBaker
{
    const string OutPath = "Assets/MoveEvolution/Resources/TrafficSignalLamps.json";

    [MenuItem("移動演化/產生紅綠燈資料")]
    public static void BakeMenu()
    {
        int n = Bake();
        EditorUtility.DisplayDialog("紅綠燈資料", n > 0 ? "完成，共 " + n + " 顆燈。" : "場景裡找不到 Prop_TrafficLights_Lamps_* 號誌燈。", "OK");
    }

    public static int Bake()
    {
        var data = new SignalLampData();
        foreach (var mf in Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!mf.name.StartsWith(TrafficSignals.LampPrefix) || mf.sharedMesh == null) continue;
            int color = mf.name.Contains("sig_red") ? 0 : mf.name.Contains("sig_yel") ? 1 : mf.name.Contains("sig_grn") ? 2 : -1;
            if (color < 0) continue;
            foreach (var island in Islands(mf.sharedMesh))
            {
                var pts = new List<Vector3>(island.Count);
                foreach (var v in island) pts.Add(mf.transform.TransformPoint(v));
                data.lamps.Add(Fit(pts, color));
            }
        }
        if (data.lamps.Count == 0) return 0;
        File.WriteAllText(OutPath, JsonUtility.ToJson(data));
        AssetDatabase.ImportAsset(OutPath);
        Debug.Log("[TrafficSignalBaker] 寫入 " + OutPath + "：" + data.lamps.Count + " 顆燈");
        return data.lamps.Count;
    }

    // 連在一起（共用三角形或同一位置）的頂點算同一顆燈
    static List<List<Vector3>> Islands(Mesh m)
    {
        var v = m.vertices;
        var tri = m.triangles;
        int n = v.Length;
        var p = new int[n];
        for (int i = 0; i < n; i++) p[i] = i;
        System.Func<int, int> F = null;
        F = x => { while (p[x] != x) { p[x] = p[p[x]]; x = p[x]; } return x; };
        for (int t = 0; t < tri.Length; t += 3) { p[F(tri[t])] = F(tri[t + 1]); p[F(tri[t + 1])] = F(tri[t + 2]); }
        var weld = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < n; i++)
        {
            var k = new Vector3Int(Mathf.RoundToInt(v[i].x * 100f), Mathf.RoundToInt(v[i].y * 100f), Mathf.RoundToInt(v[i].z * 100f));
            int o;
            if (weld.TryGetValue(k, out o)) p[F(i)] = F(o); else weld[k] = i;
        }
        var groups = new Dictionary<int, List<Vector3>>();
        for (int i = 0; i < n; i++)
        {
            int r = F(i);
            List<Vector3> g;
            if (!groups.TryGetValue(r, out g)) groups[r] = g = new List<Vector3>();
            g.Add(v[i]);
        }
        return new List<List<Vector3>>(groups.Values);
    }

    // 找水平面上最薄的方向當燈面朝向，算出中心與尺寸
    static SignalLamp Fit(List<Vector3> pts, int color)
    {
        float bestW = float.MaxValue; Vector3 bestN = Vector3.forward;
        for (int a = 0; a < 180; a += 2)
        {
            Vector3 d = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
            float mn = float.MaxValue, mx = float.MinValue;
            foreach (var q in pts) { float s = Vector3.Dot(q, d); mn = Mathf.Min(mn, s); mx = Mathf.Max(mx, s); }
            if (mx - mn < bestW) { bestW = mx - mn; bestN = d; }
        }
        Vector3 side = Vector3.Cross(Vector3.up, bestN);
        float n0 = float.MaxValue, n1 = float.MinValue, s0 = float.MaxValue, s1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
        foreach (var q in pts)
        {
            float a = Vector3.Dot(q, bestN), b = Vector3.Dot(q, side);
            n0 = Mathf.Min(n0, a); n1 = Mathf.Max(n1, a);
            s0 = Mathf.Min(s0, b); s1 = Mathf.Max(s1, b);
            y0 = Mathf.Min(y0, q.y); y1 = Mathf.Max(y1, q.y);
        }
        Vector3 c = bestN * ((n0 + n1) * 0.5f) + side * ((s0 + s1) * 0.5f);
        c.y = (y0 + y1) * 0.5f;
        return new SignalLamp
        {
            p = c,
            n = bestN,
            size = new Vector3(Mathf.Max(0.02f, s1 - s0), Mathf.Max(0.02f, y1 - y0), Mathf.Max(0.02f, n1 - n0)),
            color = color
        };
    }
}
