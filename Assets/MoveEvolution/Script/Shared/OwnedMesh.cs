using UnityEngine;

/// <summary>
/// 程式自己產生的網格（車殼、薄板、擋泥板、車窗……）：物件被刪掉時，網格一起刪掉。
/// Unity 不會自動回收程式 new 出來的 Mesh，不刪的話每放／刪一個方塊、整台車殼重畫一次，
/// 舊網格就留在記憶體裡，蓋越久越卡。
/// 用法：OwnedMesh.Assign(物件, 網格)（取代 AddComponent&lt;MeshFilter&gt;().sharedMesh = 網格）。
/// </summary>
public class OwnedMesh : MonoBehaviour
{
    public Mesh mesh;

    public static MeshFilter Assign(GameObject g, Mesh m)
    {
        var mf = g.GetComponent<MeshFilter>();
        if (mf == null) mf = g.AddComponent<MeshFilter>();
        mf.sharedMesh = m;
        var om = g.GetComponent<OwnedMesh>();
        if (om == null) om = g.AddComponent<OwnedMesh>();
        else if (om.mesh != null && om.mesh != m) Kill(om.mesh);
        om.mesh = m;
        return mf;
    }

    void OnDestroy()
    {
        if (mesh != null) Kill(mesh);
        mesh = null;
    }

    static void Kill(Object o)
    {
        if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
    }
}
