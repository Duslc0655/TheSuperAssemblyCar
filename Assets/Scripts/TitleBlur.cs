using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// 開始畫面的模糊背景：主攝影機先畫到一張 RenderTexture，
// 再一路縮小→放大（多層雙線性取樣）做出很糊的效果，鋪滿整個畫面。
// Clear() 之後模糊淡掉，結束時把攝影機還原成直接畫到螢幕。
public class TitleBlur : MonoBehaviour
{
    public Camera cam;
    [Tooltip("模糊層數：越多越糊（每多一層，模糊範圍約大一倍）")] public int levels = 4;
    [Tooltip("每層的取樣距離：越大越糊，太大（>2.5）會出現重影")] public float strength = 1.2f;
    [Tooltip("模糊畫面的顏色（可稍微調暗讓標題更清楚）")] public Color tint = Color.white;

    Canvas canvas;
    RawImage sharpImg, blurImg;
    RenderTexture sharp, blurred;
    RenderTexture[] chain;
    int w, h;
    Material mat;          // Dual Kawase 模糊
    Camera screenCam;      // 只負責清螢幕，讓 Unity 不跳「Display 1 No cameras rendering」
    bool active, clearing;

    public static TitleBlur Create(Camera cam, Transform parent, int sortingOrder, int levels, float strength, Color tint)
    {
        if (cam == null) return null;
        var go = new GameObject("TitleBlurCanvas", typeof(RectTransform), typeof(Canvas));
        go.transform.SetParent(parent, false);
        var b = go.AddComponent<TitleBlur>();
        b.cam = cam;
        b.levels = levels;
        b.strength = strength;
        var sh = Resources.Load<Shader>("Shaders/TitleBlurKawase");
        if (sh != null && sh.isSupported) b.mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
        else Debug.LogWarning("[TitleBlur] 找不到模糊 shader，改用簡易模糊。");
        // 攝影機改畫到貼圖後，螢幕上就沒有攝影機了；放一台什麼都不畫的小攝影機佔位
        var sc = new GameObject("TitleBlurScreenCam").AddComponent<Camera>();
        sc.transform.SetParent(go.transform, false);
        sc.cullingMask = 0;
        sc.clearFlags = CameraClearFlags.SolidColor;
        sc.backgroundColor = Color.black;
        sc.depth = -100f;
        sc.useOcclusionCulling = false;
        sc.allowHDR = false; sc.allowMSAA = false;
        b.screenCam = sc;
        b.tint = tint;
        b.canvas = go.GetComponent<Canvas>();
        b.canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        b.canvas.sortingOrder = sortingOrder;
        b.sharpImg = NewImage("Sharp", go.transform);
        b.blurImg = NewImage("Blurred", go.transform);
        b.Alloc();
        b.active = true;
        b.StartCoroutine(b.BlurLoop());
        return b;
    }

    static RawImage NewImage(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var r = (RectTransform)go.transform;
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
        var img = go.AddComponent<RawImage>();
        img.raycastTarget = false;
        return img;
    }

    static RenderTexture NewRT(int width, int height, int depth)
    {
        var rt = new RenderTexture(width, height, depth, RenderTextureFormat.Default, RenderTextureReadWrite.sRGB);
        rt.filterMode = FilterMode.Bilinear;
        rt.wrapMode = TextureWrapMode.Clamp;
        rt.Create();
        return rt;
    }

    void Alloc()
    {
        ReleaseRTs();
        w = Mathf.Max(1, Screen.width);
        h = Mathf.Max(1, Screen.height);
        sharp = NewRT(w, h, 24);
        int n = Mathf.Clamp(levels, 1, 8);
        chain = new RenderTexture[n];
        for (int i = 0; i < n; i++)
            chain[i] = NewRT(Mathf.Max(1, w >> (i + 1)), Mathf.Max(1, h >> (i + 1)), 0);
        blurred = NewRT(Mathf.Max(1, w / 2), Mathf.Max(1, h / 2), 0);
        cam.targetTexture = sharp;
        sharpImg.texture = sharp;
        blurImg.texture = blurred;
    }

    void Update()
    {
        if (!active) return;
        if (Screen.width != w || Screen.height != h) Alloc();
        if (clearing) return;
        blurImg.color = new Color(tint.r, tint.g, tint.b, 1f);
        sharpImg.color = new Color(tint.r, tint.g, tint.b, 1f);
    }

    IEnumerator BlurLoop()
    {
        var eof = new WaitForEndOfFrame();
        while (active)
        {
            yield return eof;
            if (!active || sharp == null) break;
            // 一路縮小
            RenderTexture src = sharp;
            if (mat != null) mat.SetFloat("_Offset", strength);
            for (int i = 0; i < chain.Length; i++) { Pass(src, chain[i], 0); src = chain[i]; }
            // 再一路放大回來
            for (int i = chain.Length - 2; i >= 0; i--) { Pass(src, chain[i], 1); src = chain[i]; }
            Pass(src, blurred, 1);
        }
    }

    void Pass(RenderTexture src, RenderTexture dst, int pass)
    {
        if (mat != null) Graphics.Blit(src, dst, mat, pass);
        else Graphics.Blit(src, dst);
    }

    /// <summary>模糊在 seconds 秒內淡掉，之後還原攝影機並移除自己。</summary>
    public void Clear(float seconds)
    {
        if (!active || clearing) return;
        clearing = true;
        StartCoroutine(ClearRoutine(Mathf.Max(0.01f, seconds)));
    }

    IEnumerator ClearRoutine(float seconds)
    {
        float t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / seconds));
            Color dim = new Color(tint.r, tint.g, tint.b, 1f);
            blurImg.color = new Color(tint.r, tint.g, tint.b, 1f - k);
            sharpImg.color = Color.Lerp(dim, Color.white, k);   // 調暗的部分也一起恢復
            yield return null;
        }
        Restore();
        Destroy(gameObject);
    }

    void Restore()
    {
        active = false;
        if (cam != null && cam.targetTexture == sharp) cam.targetTexture = null;
        ReleaseRTs();
        if (screenCam != null) { Destroy(screenCam.gameObject); screenCam = null; }
        if (mat != null) { Destroy(mat); mat = null; }
    }

    void ReleaseRTs()
    {
        if (cam != null && sharp != null && cam.targetTexture == sharp) cam.targetTexture = null;
        if (sharp != null) { sharp.Release(); Destroy(sharp); sharp = null; }
        if (blurred != null) { blurred.Release(); Destroy(blurred); blurred = null; }
        if (chain != null)
            foreach (var rt in chain) if (rt != null) { rt.Release(); Destroy(rt); }
        chain = null;
    }

    void OnDestroy() { Restore(); }
}
