using UnityEngine;

/// <summary>
/// 黑閃的噴濺粒子：黑色圓點＋紅色描邊＋淡紅光暈，從打擊點噴開 → 拖曳減速 → 受重力落地、彈一下 → 縮小淡掉。
/// 每顆粒子用 Emit 自己給速度（跟閃電一樣有 forwardBias），所以方向分佈跟閃電一致。
/// 全部用真實秒數（useUnscaledTime），演出時世界時間停住也照樣噴。
/// Inspector 改的數值在下一次 Play(...) 時生效（貼圖、重力、彈跳都會重新套）。
/// </summary>
public class BlackFlashSparks : MonoBehaviour
{
    [Header("噴發")]
    public int count = 45;
    [Tooltip("初速（公尺/秒）")] public Vector2 speed = new Vector2(3f, 11f);
    [Range(0f, 1f), Tooltip("0 = 四面八方，1 = 全往出拳方向")] public float forwardBias = 0.3f;
    [Range(0f, 1f), Tooltip("往上噴的偏好（0 = 不偏）")] public float upBias = 0.15f;
    [Tooltip("噴出去後減速多快（越大越快停住）")] public float drag = 3f;
    public float gravity = 1.2f;

    [Header("壽命與大小")]
    public Vector2 lifetime = new Vector2(0.5f, 1.3f);
    public Vector2 size = new Vector2(0.04f, 0.13f);
    [Range(0f, 1f), Tooltip("壽命走到幾成開始淡掉、縮小")] public float fadeStart = 0.5f;

    [Header("落地濺彈")]
    public bool bounceOnGround = true;
    [Range(0f, 1f)] public float bounce = 0.45f;
    [Range(0f, 1f), Tooltip("彈起來時速度損失多少")] public float bounceDamp = 0.3f;

    [Header("外觀")]
    [Range(0.1f, 0.9f), Tooltip("黑色核心佔半徑的幾成")] public float coreRatio = 0.5f;
    [Range(0.05f, 0.6f), Tooltip("紅邊多寬（佔剩下半徑的幾成）")] public float rimWidth = 0.25f;
    [Range(0f, 1f), Tooltip("紅邊外面的光暈有多亮")] public float glow = 0.5f;
    public Color coreColor = Color.black;
    public Color rimColor = new Color(1f, 0.05f, 0.08f, 1f);
    [Tooltip("0 = 圓點；越大越像沿速度拉長的火花")] public float stretch = 0f;

    [Tooltip("播放速度（1 = 正常）")] public float timeScale = 1f;

    ParticleSystem ps;
    ParticleSystemRenderer psr;
    Material mat;
    Texture2D tex;
    int texKey;

    public void Play(Vector3 at, Vector3 dir)
    {
        Ensure();
        Apply();
        dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
        var ep = new ParticleSystem.EmitParams();
        for (int i = 0; i < count; i++)
        {
            Vector3 rd = Random.onUnitSphere;
            rd.y = Mathf.Lerp(rd.y, Mathf.Abs(rd.y), upBias * 2f) + upBias;   // 少往地底噴
            Vector3 v = Vector3.Slerp(rd.normalized, dir, forwardBias * Random.Range(0.5f, 1f)).normalized;
            ep.position = at + Random.insideUnitSphere * 0.08f;
            ep.velocity = v * Random.Range(speed.x, speed.y);
            ep.startLifetime = Random.Range(lifetime.x, lifetime.y);
            ep.startSize = Random.Range(size.x, size.y);
            ep.startColor = Color.white;
            ep.applyShapeToPosition = false;
            ps.Emit(ep, 1);
        }
    }

    public void Clear() { if (ps != null) ps.Clear(); }

    void Update()
    {
        if (ps != null)
        {
            var m = ps.main;
            m.simulationSpeed = timeScale;
        }
    }

    void Ensure()
    {
        if (ps != null) return;
        var go = new GameObject("BlackFlashSparks");
        go.transform.SetParent(transform, false);
        ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        psr = go.GetComponent<ParticleSystemRenderer>();

        var m = ps.main;
        m.loop = true;
        m.playOnAwake = false;
        m.maxParticles = 1000;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.useUnscaledTime = true;
        m.scalingMode = ParticleSystemScalingMode.Hierarchy;
        var em = ps.emission; em.enabled = false;
        var sh = ps.shape; sh.enabled = false;

        mat = new Material(Shader.Find("Sprites/Default")) { name = "BlackFlashSparks", renderQueue = 3101 };
        psr.sharedMaterial = mat;
        psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psr.receiveShadows = false;
        ps.Play();
    }

    void Apply()
    {
        var m = ps.main;
        m.gravityModifier = gravity;
        m.simulationSpeed = timeScale;

        var lv = ps.limitVelocityOverLifetime;
        lv.enabled = drag > 0f;
        lv.limit = 1000f;
        lv.drag = drag;
        lv.multiplyDragByParticleSize = false;
        lv.multiplyDragByParticleVelocity = false;

        float f = Mathf.Clamp(fadeStart, 0f, 0.98f);
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, f), new GradientAlphaKey(0f, 1f) });
        col.color = g;

        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(f, 0.85f), new Keyframe(1f, 0.1f)));

        var c = ps.collision;
        c.enabled = bounceOnGround;
        c.type = ParticleSystemCollisionType.World;
        c.mode = ParticleSystemCollisionMode.Collision3D;
        c.quality = ParticleSystemCollisionQuality.Medium;
        c.bounce = bounce;
        c.dampen = bounceDamp;
        c.lifetimeLoss = 0f;
        c.radiusScale = 0.5f;
        c.collidesWith = ~0;
        c.enableDynamicColliders = false;

        if (stretch > 0.001f)
        {
            psr.renderMode = ParticleSystemRenderMode.Stretch;
            psr.velocityScale = stretch * 0.05f;
            psr.lengthScale = 1f;
        }
        else psr.renderMode = ParticleSystemRenderMode.Billboard;

        int key = (coreRatio, rimWidth, glow, coreColor, rimColor).GetHashCode();
        if (tex == null || key != texKey) { texKey = key; MakeTex(); mat.mainTexture = tex; }
    }

    // 圓點貼圖：中間黑、外圈紅、再外面淡紅光暈，邊緣反鋸齒
    void MakeTex()
    {
        const int N = 64;
        if (tex == null) tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "BlackFlashDot", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        float aa = 1.5f / (N * 0.5f);
        float coreR = coreRatio;
        float rimR = coreR + (1f - coreR) * rimWidth;
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float fx = (x + 0.5f) / N * 2f - 1f, fy = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(fx * fx + fy * fy);
                float toRim = Mathf.SmoothStep(0f, 1f, (r - coreR + aa) / (2f * aa));   // 黑→紅
                Color c = Color.Lerp(coreColor, rimColor, toRim);
                float solid = 1f - Mathf.SmoothStep(0f, 1f, (r - rimR + aa) / (2f * aa));
                float halo = r < 1f ? glow * Mathf.Pow(1f - Mathf.Clamp01((r - rimR) / (1f - rimR)), 2f) : 0f;
                c.a = Mathf.Max(solid, halo) * (r < 1f ? 1f : 0f);
                px[y * N + x] = c;
            }
        tex.SetPixels(px);
        tex.Apply(false, false);
    }

    void OnDestroy()
    {
        if (mat != null) Destroy(mat);
        if (tex != null) Destroy(tex);
    }
}
