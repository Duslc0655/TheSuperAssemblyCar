using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 尾翼、保險桿的特殊效果（配備 》尾翼／保險桿）：
///   LaserCut.Cut   雷射保險桿：把撞到的 NPC 車、油桶水平切成上下兩半（兩半各自飛開，原本的藏起來）
///   LaserCut.Quack 橡皮鴨鴨：「嘎」一聲（程式合成的聲音，不用音效檔）
///   RainbowTrail   流彩大尾翼：開快時拖出彩虹光尾
///   KiteSway       風箏：在空中左右飄
/// </summary>
public static class LaserCut
{
    static readonly HashSet<int> cut = new HashSet<int>();
    static Material edgeMat;

    /// <summary>沿著通過 target 中心、法線 normal 的平面切開。carVel = 撞過來的車速（兩半會順著飛）。</summary>
    public static void Cut(GameObject target, Vector3 normal, Vector3 carVel)
    {
        if (target == null || !cut.Add(target.GetInstanceID())) return;
        var rends = target.GetComponentsInChildren<MeshRenderer>();
        if (rends.Length == 0) return;
        Bounds wb = rends[0].bounds;
        foreach (var r in rends) wb.Encapsulate(r.bounds);
        Vector3 center = wb.center;
        normal = normal.normalized;
        var srcRb = target.GetComponentInParent<Rigidbody>();
        Vector3 baseVel = srcRb != null ? srcRb.linearVelocity : Vector3.zero;
        int made = 0;

        for (int side = 0; side < 2; side++)
        {
            float sign = side == 0 ? 1f : -1f;
            var half = new GameObject(target.name + (side == 0 ? "_CutA" : "_CutB"));
            half.transform.position = center;
            int pieces = 0;
            var hb = new Bounds(center, Vector3.zero);
            foreach (var r in rends)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (!r.enabled || mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                var m = Half(mf.sharedMesh, r.transform, center, normal * sign, half.transform);
                if (m == null) continue;
                var g = new GameObject(r.name);
                g.transform.SetParent(half.transform, false);
                g.AddComponent<MeshFilter>().sharedMesh = m;
                g.AddComponent<MeshRenderer>().sharedMaterials = r.sharedMaterials;
                var b = m.bounds; b.center = half.transform.TransformPoint(b.center);
                if (pieces == 0) hb = b; else hb.Encapsulate(b);
                pieces++;
            }
            if (pieces == 0) { Object.Destroy(half); continue; }
            made++;
            // 切面：一片發紅光的薄板
            var face = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(face.GetComponent<Collider>());
            face.name = "CutFace";
            face.transform.SetParent(half.transform, false);
            face.transform.rotation = Quaternion.LookRotation(normal);
            face.transform.position = center + normal * sign * 0.01f;
            face.transform.localScale = new Vector3(wb.size.magnitude * 0.5f, wb.size.magnitude * 0.5f, 0.02f);
            face.GetComponent<Renderer>().sharedMaterial = EdgeMat();
            Object.Destroy(face, 1.5f);

            var col = half.AddComponent<BoxCollider>();
            col.center = half.transform.InverseTransformPoint(hb.center);
            col.size = Vector3.Max(hb.size, Vector3.one * 0.05f);
            var rb = half.AddComponent<Rigidbody>();
            rb.mass = srcRb != null ? srcRb.mass * 0.5f : 50f;
            rb.linearVelocity = baseVel * 0.5f + carVel * 0.3f + normal * sign * 3f + Vector3.up * 2f;
            rb.angularVelocity = Vector3.Cross(Vector3.up, normal) * sign * 2f + Random.insideUnitSphere;
            Object.Destroy(half, 12f);
        }
        // 原本那台藏起來（車流之後照原本的規則回收）；模型讀不到網格就切不了，照一般撞擊處理
        if (made > 0) target.SetActive(false);
        else cut.Remove(target.GetInstanceID());
    }

    // 只留平面正面那一側的三角形（看三角形中心），頂點換到 parent 的座標
    static Mesh Half(Mesh src, Transform from, Vector3 p0, Vector3 n, Transform parent)
    {
        var v = src.vertices; var nr = src.normals; var uv = src.uv;
        var outV = new List<Vector3>(); var outN = new List<Vector3>(); var outUv = new List<Vector2>();
        var map = new Dictionary<int, int>();
        var m = new Mesh { name = src.name + "_half" };
        m.indexFormat = v.Length > 60000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        var subs = new List<List<int>>();
        Vector3[] w = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i++) w[i] = from.TransformPoint(v[i]);
        for (int s = 0; s < src.subMeshCount; s++)
        {
            var tri = src.GetTriangles(s); var keep = new List<int>();
            for (int i = 0; i + 2 < tri.Length; i += 3)
            {
                Vector3 c = (w[tri[i]] + w[tri[i + 1]] + w[tri[i + 2]]) / 3f;
                if (Vector3.Dot(c - p0, n) < 0f) continue;
                for (int k = 0; k < 3; k++)
                {
                    int id = tri[i + k], o;
                    if (!map.TryGetValue(id, out o))
                    {
                        o = outV.Count; map[id] = o;
                        outV.Add(parent.InverseTransformPoint(w[id]));
                        outN.Add(nr.Length == v.Length ? parent.InverseTransformDirection(from.TransformDirection(nr[id])) : Vector3.up);
                        outUv.Add(uv.Length == v.Length ? uv[id] : Vector2.zero);
                    }
                    keep.Add(o);
                }
            }
            subs.Add(keep);
        }
        if (outV.Count == 0) return null;
        m.SetVertices(outV); m.SetNormals(outN); m.SetUVs(0, outUv);
        m.subMeshCount = subs.Count;
        for (int s = 0; s < subs.Count; s++) m.SetTriangles(subs[s], s);
        m.RecalculateBounds();
        return m;
    }

    static Material EdgeMat()
    {
        if (edgeMat != null) return edgeMat;
        var sh = Shader.Find("Universal Render Pipeline/Unlit");
        edgeMat = new Material(sh != null ? sh : Shader.Find("Sprites/Default")) { name = "MAT_LaserEdge" };
        edgeMat.color = new Color(1f, 0.25f, 0.15f);
        if (edgeMat.HasProperty("_BaseColor")) edgeMat.SetColor("_BaseColor", new Color(1f, 0.25f, 0.15f));
        return edgeMat;
    }

    // ───── 橡皮鴨：嘎 ─────
    static AudioClip quack;

    public static void Quack(Vector3 at)
    {
        if (quack == null) quack = MakeQuack();
        AudioSource.PlayClipAtPoint(quack, at, 1f);
    }

    // 鴨子叫：音高往下滑的鋸齒波＋鼻音（兩個共振峰），前面快速起音、後面淡出
    static AudioClip MakeQuack()
    {
        const int rate = 22050;
        float len = 0.28f;
        int n = Mathf.RoundToInt(rate * len);
        var data = new float[n];
        float ph = 0f, lp1 = 0f, lp2 = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate, u = t / len;
            float f = Mathf.Lerp(520f, 330f, u) * (1f + 0.04f * Mathf.Sin(t * 70f));
            ph += f / rate; if (ph > 1f) ph -= 1f;
            float saw = ph * 2f - 1f;
            lp1 += (saw - lp1) * 0.35f;          // 粗粗的鼻音
            lp2 += (lp1 - lp2) * 0.6f;
            float env = Mathf.Min(1f, t / 0.015f) * Mathf.Pow(1f - u, 1.5f);
            data[i] = Mathf.Clamp((lp2 * 1.6f + saw * 0.25f) * env * 0.7f, -1f, 1f);
        }
        var clip = AudioClip.Create("Quack", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}

/// <summary>流彩大尾翼：車子開快（超過 minSpeed m/s）時拖出光尾，顏色跟著車漆（從車漆色漸變到亮一點的同色系）；車廠裡沒有速度就不會出現。</summary>
public class RainbowTrail : MonoBehaviour
{
    public float minSpeed = 7f;
    public float width = 0.15f;
    public Material colorSource;   // （舊）車漆材質
    public Color? paintColor;      // 車漆顏色（CarDecor 塗車漆時設定）：光尾照這個顏色
    Color lastColor = new Color(-1f, 0f, 0f);
    TrailRenderer tr;
    Rigidbody rb;
    static Material mat;

    void Start()
    {
        tr = gameObject.AddComponent<TrailRenderer>();
        tr.time = 0.8f;
        tr.minVertexDistance = 0.05f;
        tr.widthMultiplier = width;
        tr.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        if (mat == null)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            mat = new Material(sh) { name = "MAT_RainbowTrail" };
        }
        tr.sharedMaterial = mat;
        ApplyColor();
        tr.emitting = false;
        rb = GetComponentInParent<Rigidbody>();
    }

    Color PaintColor()
    {
        if (paintColor.HasValue) return paintColor.Value;
        if (colorSource == null) return new Color(1f, 0.3f, 0.3f);
        return colorSource.HasProperty("_BaseColor") ? colorSource.GetColor("_BaseColor") : colorSource.color;
    }

    // 車漆色 → 同色相、更亮更飽和 → 淡出
    void ApplyColor()
    {
        Color c = PaintColor();
        lastColor = c;
        float h, s, v;
        Color.RGBToHSV(c, out h, out s, out v);
        Color bright = Color.HSVToRGB(h, Mathf.Clamp01(s * 1.2f + 0.1f), Mathf.Clamp01(v * 0.4f + 0.7f));
        Color glow = Color.HSVToRGB((h + 0.08f) % 1f, Mathf.Clamp01(s * 0.8f), 1f);
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(bright, 0f), new GradientColorKey(glow, 0.5f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
        tr.colorGradient = g;
    }

    void Update()
    {
        if (tr == null) return;
        if (PaintColor() != lastColor) ApplyColor();   // 換車漆時跟著換
        if (rb == null) rb = GetComponentInParent<Rigidbody>();
        tr.emitting = rb != null && rb.linearVelocity.magnitude > minSpeed;
    }
}

/// <summary>風箏：在空中左右飄（只動外觀）。</summary>
public class KiteSway : MonoBehaviour
{
    Quaternion baseRot;
    Vector3 basePos;
    float seed;

    void Start() { baseRot = transform.localRotation; basePos = transform.localPosition; seed = Random.value * 10f; }

    void Update()
    {
        float t = Time.time + seed;
        transform.localRotation = baseRot * Quaternion.Euler(Mathf.Sin(t * 1.3f) * 8f, 0f, Mathf.Sin(t * 0.9f) * 18f);
        transform.localPosition = basePos + new Vector3(Mathf.Sin(t * 0.7f) * 0.6f, Mathf.Sin(t * 1.1f) * 0.25f, 0f);
    }
}
