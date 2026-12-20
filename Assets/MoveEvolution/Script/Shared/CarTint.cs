using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 暫時把整台車染色：不換材質、不多疊一層，只用 PropertyBlock（PartVisual.SetColor）改每個材質槽的顏色，結束時改回原本的顏色。
/// 給 OD 金光、水晶球靈魂狀態用。
/// 比「每個零件多疊一層半透明材質」省很多：不會多一倍 draw call、不會有一大片半透明重疊、也不用臨時編譯新的 shader（第一次閃光卡一下的主因）。
/// </summary>
public class CarTint
{
    readonly List<Renderer> rends = new List<Renderer>();
    readonly List<Color[]> cols = new List<Color[]>();

    public bool Active => rends.Count > 0;

    /// <summary>記下車上每個零件現在的顏色。</summary>
    public void Begin(Transform root)
    {
        End();
        if (root == null) return;
        foreach (var r in root.GetComponentsInChildren<Renderer>())
        {
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;   // 粒子、拖尾、線條、貼紙不染
            if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
            int n = r.sharedMaterials.Length;
            if (n == 0) continue;
            var c = new Color[n];
            for (int i = 0; i < n; i++) c[i] = PartVisual.GetColor(r, i);
            rends.Add(r);
            cols.Add(c);
        }
    }

    /// <summary>每個零件的顏色往 target 混 k（0 = 原色，1 = 全部變 target）。</summary>
    public void Set(Color target, float k)
    {
        for (int j = 0; j < rends.Count; j++)
        {
            var r = rends[j];
            if (r == null) continue;
            var c = cols[j];
            for (int i = 0; i < c.Length; i++)
            {
                var t = Color.Lerp(c[i], target, k);
                t.a = c[i].a;
                PartVisual.SetColor(r, i, t);
            }
        }
    }

    /// <summary>改回原本的顏色。</summary>
    public void End()
    {
        if (rends.Count == 0) return;
        Set(Color.white, 0f);
        rends.Clear();
        cols.Clear();
    }
}
