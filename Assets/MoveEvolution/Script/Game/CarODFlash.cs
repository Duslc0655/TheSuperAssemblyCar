using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// OD 技能的車身閃光（致敬 Street Fighter 6 放 OD 技時角色整個亮黃一下）：
///   發 OD 波動拳的瞬間，整台車「亮黃 → 不見 → 亮黃 → 不見」閃兩下，然後恢復正常。
/// 做法：在車上每個 MeshRenderer / SkinnedMeshRenderer 的材質後面暫時多疊一層半透明黃色（沒有光照、直接蓋在車身上），
///   用程式控制這層的透明度做兩次脈衝；同時車上掛一顆黃色點光源，照亮旁邊的路面。閃完把原本的材質還回去。
/// 用法：CarODFlash.Play(車子的任一元件)。在 Hadouken.Fire 發 OD 的時候自動呼叫。
/// 時間軸（秒）：第 1 下 0 ~ 0.10、空檔 0.10 ~ 0.17（完全沒顏色）、第 2 下 0.17 ~ 0.27，總長約 0.27 秒。
///   每一下：0.015 秒衝到最亮 → 撐 0.035 秒 → 0.05 秒淡掉。
/// </summary>
public class CarODFlash : MonoBehaviour
{
    static readonly float[] PulseStart = { 0f, 0.17f };
    const float Attack = 0.015f, Hold = 0.035f, Decay = 0.05f;
    const float PeakAlpha = 0.8f;          // 最亮時黃色蓋住車身的程度（1 = 完全變成純黃）
    const float LightIntensity = 6f;
    const float LightRange = 9f;
    static readonly Color Yellow = new Color(1f, 0.86f, 0.15f, 1f);
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    Material mat;
    readonly List<Renderer> rends = new List<Renderer>();
    readonly List<Material[]> originals = new List<Material[]>();
    Light lamp;
    float t;
    bool active;

    static float TotalTime => PulseStart[PulseStart.Length - 1] + Attack + Hold + Decay;

    public static void Play(Component car)
    {
        if (car == null) return;
        var f = car.GetComponent<CarODFlash>();
        if (f == null) f = car.gameObject.AddComponent<CarODFlash>();
        f.Begin();
    }

    void Begin()
    {
        Restore();   // 上一次還沒閃完又發一次：先還原再重來
        if (mat == null) mat = MakeMat();

        Bounds b = new Bounds(transform.position, Vector3.zero);
        bool first = true;
        foreach (var r in GetComponentsInChildren<Renderer>())
        {
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;   // 粒子、拖尾、線條不閃
            if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
            var src = r.sharedMaterials;
            if (src == null || src.Length == 0) continue;
            var arr = new Material[src.Length + 1];
            src.CopyTo(arr, 0);
            arr[src.Length] = mat;   // 多一個材質 = 最後一個 submesh 再用黃色畫一次蓋上去
            rends.Add(r);
            originals.Add(src);
            r.sharedMaterials = arr;
            if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
        }

        var lg = new GameObject("ODFlashLight");
        lg.transform.SetParent(transform, false);
        lg.transform.position = b.center + Vector3.up * 0.5f;
        lamp = lg.AddComponent<Light>();
        lamp.type = LightType.Point;
        lamp.color = Yellow;
        lamp.range = LightRange;
        lamp.shadows = LightShadows.None;

        t = 0f;
        active = true;
        Apply(Envelope(0f));
    }

    void Update()
    {
        if (!active) return;
        t += Time.deltaTime;
        if (t >= TotalTime) { Restore(); return; }
        Apply(Envelope(t));
    }

    // 兩下脈衝，中間是 0
    static float Envelope(float time)
    {
        float v = 0f;
        foreach (float s in PulseStart)
        {
            float x = time - s;
            if (x < 0f) continue;
            float k;
            if (x < Attack) k = x / Attack;
            else if (x < Attack + Hold) k = 1f;
            else if (x < Attack + Hold + Decay) k = 1f - (x - Attack - Hold) / Decay;
            else k = 0f;
            v = Mathf.Max(v, k);
        }
        return v;
    }

    void Apply(float k)
    {
        if (mat != null)
        {
            var c = new Color(Yellow.r, Yellow.g, Yellow.b, PeakAlpha * k);
            if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, c);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, c);
        }
        if (lamp != null) lamp.intensity = LightIntensity * k;
    }

    void Restore()
    {
        for (int i = 0; i < rends.Count; i++)
        {
            var r = rends[i];
            if (r == null) continue;
            var cur = r.sharedMaterials;
            // 閃的途中別的系統（例如換材質）改過材質就不要蓋回去，只把黃色那層拿掉
            if (cur.Length > 0 && cur[cur.Length - 1] == mat)
            {
                if (cur.Length == originals[i].Length + 1) r.sharedMaterials = originals[i];
                else { var arr = new Material[cur.Length - 1]; System.Array.Copy(cur, arr, arr.Length); r.sharedMaterials = arr; }
            }
        }
        rends.Clear();
        originals.Clear();
        if (lamp != null) Destroy(lamp.gameObject);
        lamp = null;
        active = false;
    }

    void OnDisable() => Restore();

    void OnDestroy()
    {
        Restore();
        if (mat != null) Destroy(mat);
    }

    static Material MakeMat()
    {
        var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        Material m;
        if (sh != null)
        {
            m = new Material(sh) { name = "ODFlashOverlay" };
            m.SetTexture("_BaseMap", Texture2D.whiteTexture);
            m.SetFloat("_Surface", 1f);   // 半透明
            m.SetFloat("_Blend", 0f);     // Alpha 混合（不用加亮，不然白色車身看不出變黃）
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent + 10;
        }
        else
        {
            m = new Material(Shader.Find("Sprites/Default")) { name = "ODFlashOverlay" };
        }
        return m;
    }
}
