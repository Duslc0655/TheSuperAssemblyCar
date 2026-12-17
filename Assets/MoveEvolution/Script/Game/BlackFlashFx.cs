using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 黑閃的閃電特效（獨立元件）。先在 BlackFlashLab 場景調到滿意，再套進 KidCounter。
///
/// 長相：黑色核心＋紅色描邊＋淡淡的紅色光暈（三層 LineRenderer 疊同一條路徑），
///       從打擊點往外劈出幾條主幹，主幹會分岔（最多 maxDepth 層），拳頭周圍再纏幾條小電弧。
/// 路徑：中點位移（每層把線段中點往垂直方向推一點）→ 折角銳利的碎形鋸齒，不是隨機亂走的線。
/// 節奏：0 ~ growTime 從拳頭長出去 → 每 rerollEvery 秒整組重劈一次（劈啪感，偶爾有幾條這輪不亮）
///       → 最後 45% 的時間變細、變淡。全部用不受 timeScale 影響的真實秒數（演出時世界時間會停住）。
///
/// 用法：fx.Play(打擊點, 出拳方向)；同一個元件可以重複 Play。
/// </summary>
public class BlackFlashFx : MonoBehaviour
{
    [Header("整體節奏（真實秒數）")]
    public float life = 0.5f;
    [Tooltip("閃電從拳頭長出去要幾秒")] public float growTime = 0.05f;
    [Tooltip("多久整組重劈一次")] public float rerollEvery = 0.035f;
    [Tooltip("播放速度（1 = 正常，0.1 = 慢 10 倍）")] public float timeScale = 1f;

    [Header("主幹")]
    public int mainBolts = 13;
    public Vector2 length = new Vector2(1.4f, 3f);
    [Range(0f, 1f), Tooltip("0 = 四面八方，1 = 全往出拳方向")] public float forwardBias = 0.06f;
    [Range(0f, 0.6f), Tooltip("鋸齒程度")] public float jag = 0.3f;
    [Range(2, 6), Tooltip("細分幾層（越多折角越多）")] public int subdivide = 4;
    [Range(0f, 1f), Tooltip("每輪有幾成機率某條不亮（閃爍）")] public float flicker = 0.264f;

    [Header("分岔")]
    [Range(0f, 1f)] public float branchChance = 0.5f;
    [Range(0, 3)] public int maxDepth = 2;
    [Range(0.1f, 0.8f), Tooltip("分岔長度是母線的幾成")] public float branchLength = 0.4f;

    [Header("纏繞拳頭的小電弧")]
    public int fistArcs = 4;
    public float fistRadius = 0.35f;

    [Header("外觀")]
    public float coreWidth = 0.03f;
    [Tooltip("紅色描邊是核心的幾倍粗")] public float rimScale = 2.4f;
    [Tooltip("光暈是核心的幾倍粗")] public float haloScale = 6f;
    public Color coreColor = Color.black;
    public Color rimColor = new Color(1f, 0.05f, 0.08f, 1f);
    public Color haloColor = new Color(1f, 0.02f, 0.05f, 0.18f);

    [Header("燈光")]
    public Color lightColor = new Color(1f, 0.1f, 0.12f);
    public float lightIntensity = 16f;
    public float lightRange = 12f;

    public bool Playing => playing;

    Vector3 origin, dir = Vector3.forward;
    float age, timer;
    int seed;
    bool playing;

    class Stroke { public LineRenderer core, rim, halo; }
    readonly List<Stroke> pool = new List<Stroke>();
    int used;
    Light lt;
    AnimationCurve taper;
    static Material coreMat, rimMat, haloMat;

    public static BlackFlashFx Spawn(Vector3 origin, Vector3 dir, Transform parent = null)
    {
        var go = new GameObject("BlackFlashFx");
        if (parent != null) go.transform.SetParent(parent, false);
        var fx = go.AddComponent<BlackFlashFx>();
        fx.Play(origin, dir);
        return fx;
    }

    public void Play(Vector3 at, Vector3 punchDir)
    {
        origin = at;
        dir = punchDir.sqrMagnitude > 1e-6f ? punchDir.normalized : Vector3.forward;
        age = 0f; timer = rerollEvery;
        seed = Random.Range(int.MinValue, int.MaxValue);
        playing = true;
        if (lt == null)
        {
            var lg = new GameObject("BlackFlashLight");
            lg.transform.SetParent(transform, false);
            lt = lg.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.shadows = LightShadows.None;
        }
        lt.transform.position = origin;
        lt.color = lightColor;
        lt.range = lightRange;
        lt.enabled = true;
        Build(0f, 1f);
    }

    public void Stop()
    {
        playing = false;
        used = 0;
        HideUnused();
        if (lt != null) lt.enabled = false;
    }

    void LateUpdate()
    {
        if (!playing) return;
        float dt = Time.unscaledDeltaTime * timeScale;
        age += dt;
        if (age >= life) { Stop(); return; }

        timer -= dt;
        if (timer <= 0f)
        {
            timer += rerollEvery;
            if (timer <= 0f) timer = rerollEvery;
            seed = Random.Range(int.MinValue, int.MaxValue);   // 重劈：換一組形狀
        }
        float grow = growTime > 0f ? Mathf.Clamp01(age / growTime) : 1f;
        grow = 1f - (1f - grow) * (1f - grow);                     // 一開始衝最快
        float fadeStart = life * 0.55f;
        float fade = 1f - Smooth((age - fadeStart) / (life - fadeStart));
        Build(grow, fade);

        // 燈：剛打到最亮，跟著閃電一起閃
        var rng = new System.Random(seed ^ 0x5bd1e995);
        lt.intensity = lightIntensity * fade * (1.2f - 0.4f * grow) * (rng.NextDouble() < 0.2 ? 0.35f : 1f);
    }

    // ───────── 產生一整組閃電（同一個 seed 形狀固定，只有長度、粗細跟著 grow / fade 變）─────────
    void Build(float grow, float fade)
    {
        used = 0;
        var rng = new System.Random(seed);
        float g = Mathf.Max(grow, 0.05f);
        for (int i = 0; i < mainBolts; i++)
        {
            Vector3 dd = Vector3.Slerp(RandDir(rng), dir, forwardBias * R(rng, 0.5f, 1f)).normalized;
            float len = R(rng, length.x, length.y);
            Bolt(rng, origin, dd, len * g, coreWidth * R(rng, 0.75f, 1.15f), 0, fade);
        }
        for (int i = 0; i < fistArcs; i++)
        {
            Vector3 a = origin + RandDir(rng) * fistRadius * R(rng, 0.6f, 1f);
            Vector3 b = origin + RandDir(rng) * fistRadius * R(rng, 0.8f, 1.4f);
            var pts = Path(rng, a, b, jag * 1.3f, Mathf.Max(2, subdivide - 1));
            if (rng.NextDouble() >= flicker) Emit(pts, coreWidth * 0.45f * fade, fade);
        }
        HideUnused();
    }

    void Bolt(System.Random rng, Vector3 a, Vector3 dirn, float len, float w, int depth, float fade)
    {
        if (len < 0.04f || w < 0.004f) return;
        var pts = Path(rng, a, a + dirn * len, jag, subdivide);
        bool lit = rng.NextDouble() >= flicker;
        if (lit) Emit(pts, w * fade, fade);

        if (depth >= maxDepth || pts.Count < 6) return;
        int n = Mathf.FloorToInt(branchChance * 3f + (float)rng.NextDouble());
        for (int k = 0; k < n; k++)
        {
            int idx = rng.Next(2, pts.Count - 3);
            float along = idx / (float)(pts.Count - 1);
            Vector3 seg = (pts[idx + 1] - pts[idx]).normalized;
            Vector3 bd = Vector3.Slerp(seg, RandDir(rng), R(rng, 0.35f, 0.65f)).normalized;
            float bw = w * Mathf.Lerp(1f, 0.25f, along) * 0.6f;        // 從母線那個位置的粗細再細一點
            Bolt(rng, pts[idx], bd, len * (1f - along) * branchLength * R(rng, 0.7f, 1.3f) + len * 0.1f, bw, depth + 1, fade);
        }
    }

    // 中點位移：每一層把每段的中點往垂直方向推 ±(段長 × j)
    static List<Vector3> Path(System.Random rng, Vector3 a, Vector3 b, float j, int levels)
    {
        var pts = new List<Vector3>(1 + (1 << levels)) { a, b };
        for (int l = 0; l < levels; l++)
        {
            var next = new List<Vector3>(pts.Count * 2);
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vector3 p = pts[i], q = pts[i + 1], s = q - p;
                float sl = s.magnitude;
                Vector3 perp = Vector3.Cross(s / Mathf.Max(sl, 1e-5f), RandDir(rng));
                if (perp.sqrMagnitude < 1e-4f) perp = Vector3.Cross(s, Vector3.up);
                next.Add(p);
                next.Add((p + q) * 0.5f + perp.normalized * sl * j * R(rng, -1f, 1f));
            }
            next.Add(pts[pts.Count - 1]);
            pts = next;
        }
        return pts;
    }

    void Emit(List<Vector3> pts, float w, float fade)
    {
        if (used >= pool.Count) pool.Add(NewStroke());
        var s = pool[used++];
        var arr = pts.ToArray();
        Set(s.halo, arr, w * haloScale, Fade(haloColor, fade));
        Set(s.rim, arr, w * rimScale, Fade(rimColor, fade));
        Set(s.core, arr, w, coreColor);
    }

    static Color Fade(Color c, float f) { c.a *= Mathf.Lerp(0.3f, 1f, f); return c; }

    static void Set(LineRenderer lr, Vector3[] arr, float w, Color c)
    {
        lr.positionCount = arr.Length;
        lr.SetPositions(arr);
        lr.widthMultiplier = w;
        lr.startColor = c;
        c.a *= 0.7f;
        lr.endColor = c;
        lr.enabled = w > 0.0005f;
    }

    void HideUnused()
    {
        for (int i = used; i < pool.Count; i++)
        {
            pool[i].core.enabled = false; pool[i].rim.enabled = false; pool[i].halo.enabled = false;
        }
    }

    Stroke NewStroke()
    {
        if (taper == null)
            taper = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.6f, 0.6f), new Keyframe(1f, 0.08f));
        EnsureMats();
        return new Stroke
        {
            halo = NewLine("Halo", haloMat),
            rim = NewLine("Rim", rimMat),
            core = NewLine("Core", coreMat),
        };
    }

    LineRenderer NewLine(string n, Material m)
    {
        var go = new GameObject(n);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.sharedMaterial = m;
        lr.widthCurve = taper;
        lr.numCornerVertices = 0;   // 折角保持銳利
        lr.numCapVertices = 0;
        lr.alignment = LineAlignment.View;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.allowOcclusionWhenDynamic = false;
        lr.enabled = false;
        return lr;
    }

    static void EnsureMats()
    {
        if (coreMat != null) return;
        var sh = Shader.Find("Sprites/Default");
        haloMat = new Material(sh) { name = "BlackFlashHalo", renderQueue = 3098 };
        rimMat = new Material(sh) { name = "BlackFlashRim", renderQueue = 3099 };
        coreMat = new Material(sh) { name = "BlackFlashCore", renderQueue = 3100 };   // 畫在雨、粒子上面
    }

    static float R(System.Random rng, float a, float b) => a + (b - a) * (float)rng.NextDouble();
    static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
    static Vector3 RandDir(System.Random rng)
    {
        float z = R(rng, -1f, 1f), a = R(rng, 0f, Mathf.PI * 2f), s = Mathf.Sqrt(1f - z * z);
        return new Vector3(s * Mathf.Cos(a), z, s * Mathf.Sin(a));
    }
}
