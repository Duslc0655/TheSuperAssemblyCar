using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 波動拳特效的共用工具：執行時用程式畫貼圖（不用另外找素材）、做粒子材質、開粒子系統。
///   Glow：中間亮、往外柔和變淡的光點（核心、火花、閃光用，加亮混合）
///   Wisp：邊緣被雜訊咬得不規則的一團（火焰、能量塊用，半透明混合——白天的亮背景下顏色才不會被洗白）
///   Ring：一圈細環（命中的衝擊波）
/// </summary>
public static class HadoukenFx
{
    static Texture2D glow, wisp, ring;
    static Material glowAdd, wispAlpha, ringAdd;

    public static Texture2D Glow => glow != null ? glow : (glow = Make("FxGlow", (x, y, r, a) => Mathf.Pow(Mathf.Clamp01(1f - r), 1.8f)));
    public static Texture2D Wisp => wisp != null ? wisp : (wisp = Make("FxWisp", (x, y, r, a) =>
    {
        // 邊緣半徑隨角度用雜訊起伏 → 火舌狀的輪廓；裡面再加一點雜訊斑紋
        float edge = 0.55f + 0.42f * Mathf.PerlinNoise(Mathf.Cos(a) * 1.7f + 3.1f, Mathf.Sin(a) * 1.7f + 7.7f);
        float body = Mathf.Clamp01((edge - r) / (edge * 0.65f));
        body = body * body * (3f - 2f * body);
        float grain = 0.7f + 0.3f * Mathf.PerlinNoise(x * 4f + 11f, y * 4f + 5f);
        return body * grain;
    }));
    public static Texture2D Ring => ring != null ? ring : (ring = Make("FxRing", (x, y, r, a) =>
    {
        float d = (r - 0.8f) / 0.08f;
        return Mathf.Exp(-d * d) * Mathf.Clamp01((1f - r) * 10f);
    }));

    // Blender 渲染的藍色火球：4×4 共 16 格的循環動畫（Blender/HadoukenFX.blend 重新渲染會直接覆蓋這張）
    static Texture2D sheet; static bool sheetTried; static Material sheetAlpha;
    public static Texture2D FireballSheet
    {
        get
        {
            if (!sheetTried) { sheetTried = true; sheet = Resources.Load<Texture2D>("FX/Hadouken_Fireball_4x4"); }
            return sheet;
        }
    }
    /// <summary>火球動畫貼圖的材質；找不到貼圖時是 null（改用程式畫的 Wisp）。</summary>
    public static Material FireballMat => sheetAlpha != null ? sheetAlpha : (FireballSheet != null ? (sheetAlpha = Mat(FireballSheet, false)) : null);

    /// <summary>粒子播放火球的 16 格動畫：一輩子播 cycles 輪。</summary>
    public static void Flipbook(ParticleSystem ps, float cycles = 1f)
    {
        var ts = ps.textureSheetAnimation; ts.enabled = true;
        ts.mode = ParticleSystemAnimationMode.Grid;
        ts.numTilesX = 4; ts.numTilesY = 4;
        ts.animation = ParticleSystemAnimationType.WholeSheet;
        ts.frameOverTime = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, 1f));
        ts.cycleCount = Mathf.Max(1, Mathf.RoundToInt(cycles));
    }

    /// <summary>淡入 → 維持 → 淡出（給兩顆交疊播放的火球用，交接時亮度不會掉）。</summary>
    public static void FadeInOut(ParticleSystem ps)
    {
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.65f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
    }

    public static Material GlowAdd => glowAdd != null ? glowAdd : (glowAdd = Mat(Glow, true));
    public static Material WispAlpha => wispAlpha != null ? wispAlpha : (wispAlpha = Mat(Wisp, false));
    public static Material RingAdd => ringAdd != null ? ringAdd : (ringAdd = Mat(Ring, true));

    delegate float Shape(float x, float y, float r, float angle);

    static Texture2D Make(string name, Shape f)
    {
        const int N = 64;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[N * N];
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                float x = (i + 0.5f) / N * 2f - 1f, y = (j + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(x * x + y * y);
                float a = Mathf.Clamp01(f(x, y, r, Mathf.Atan2(y, x)));
                px[j * N + i] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        t.SetPixels32(px);
        t.Apply(false, true);
        return t;
    }

    static Material Mat(Texture2D tex, bool additive)
    {
        var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        Material m;
        if (sh != null)
        {
            m = new Material(sh);
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", additive ? 2f : 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
        }
        else
        {
            m = new Material(Shader.Find("Sprites/Default"));
            m.mainTexture = tex;
        }
        return m;
    }

    /// <summary>開一個粒子系統（先停著，設定完再 Play）。sortFudge 越小越畫在上面。</summary>
    public static ParticleSystem System(Transform parent, string name, Material mat, bool world, float sortFudge = 0f)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main;
        m.playOnAwake = false;
        m.loop = true;
        m.duration = 5f;
        m.simulationSpace = world ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
        m.scalingMode = ParticleSystemScalingMode.Hierarchy;   // 球整個縮放（OD 鼓起來、消散縮小）時粒子跟著變
        m.emitterVelocityMode = ParticleSystemEmitterVelocityMode.Transform;
        m.maxParticles = 400;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.sortingFudge = sortFudge;
        return ps;
    }

    /// <summary>出生時淡入一下，之後淡出到 0。</summary>
    public static void FadeOut(ParticleSystem ps, float peak = 1f)
    {
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(peak, 0.12f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
    }

    public static void SizeOverLife(ParticleSystem ps, float from, float to)
    {
        var s = ps.sizeOverLifetime; s.enabled = true;
        s.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, from), new Keyframe(1f, to)));
    }

    public static void Spin(ParticleSystem ps, float radPerSec)
    {
        var m = ps.main; m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        var rol = ps.rotationOverLifetime; rol.enabled = true;
        rol.z = new ParticleSystem.MinMaxCurve(-radPerSec, radPerSec);
    }

    public static void Burst(ParticleSystem ps, int count)
    {
        var m = ps.main; m.loop = false; m.duration = 0.5f;
        var e = ps.emission; e.rateOverTime = 0f;
        e.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
    }
}

/// <summary>
/// 波動拳命中的爆炸（全部粒子）：
///   閃光（一下很亮的柔光）＋ 衝擊波環（快速往外擴）＋ 能量碎塊（往四面噴、減速、變小）＋ 火花（拉長亮點、受重力掉落）＋ 點光源閃一下。
/// OD：環和一半碎塊換金色、大一點、多一點。約 1 秒後整個收掉。
/// </summary>
public class HadoukenBurst : MonoBehaviour
{
    const float FlashDur = 0.35f;
    public bool od;
    float t;
    Light flash;

    void Start()
    {
        float big = od ? 1.3f : 1f;
        Color blue = new Color(0.3f, 0.65f, 1f, 1f), deep = new Color(0.12f, 0.38f, 1f, 1f);
        Color gold = new Color(1f, 0.82f, 0.25f, 1f);
        Color white = od ? new Color(1f, 0.96f, 0.78f, 1f) : new Color(0.85f, 0.96f, 1f, 1f);

        // 閃光
        var f = HadoukenFx.System(transform, "Flash", HadoukenFx.GlowAdd, true, -10f);
        { var m = f.main; m.startLifetime = 0.16f; m.startSpeed = 0f; m.startSize = 5f * big; m.startColor = white; }
        HadoukenFx.Burst(f, 1);
        HadoukenFx.SizeOverLife(f, 0.5f, 1.3f);
        HadoukenFx.FadeOut(f);

        // 衝擊波環（面向鏡頭往外擴，漫畫感）
        var ring = HadoukenFx.System(transform, "Shockwave", HadoukenFx.RingAdd, true, -5f);
        { var m = ring.main; m.startLifetime = 0.32f; m.startSpeed = 0f; m.startSize = 8f * big; m.startColor = od ? gold : white; }
        HadoukenFx.Burst(ring, 1);
        { var s = ring.sizeOverLifetime; s.enabled = true; s.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.08f, 0f, 3f), new Keyframe(1f, 1f, 0f, 0f))); }
        HadoukenFx.FadeOut(ring);

        // 能量碎塊
        var puff = HadoukenFx.System(transform, "Puffs", HadoukenFx.WispAlpha, true, 5f);
        {
            var m = puff.main; m.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.5f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(4f * big, 10f * big);
            m.startSize = new ParticleSystem.MinMaxCurve(0.6f * big, 1.3f * big);
            m.startColor = od ? new ParticleSystem.MinMaxGradient(blue, gold) : new ParticleSystem.MinMaxGradient(blue, deep);
            var sh = puff.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.3f;
            var lv = puff.limitVelocityOverLifetime; lv.enabled = true; lv.limit = 0.5f; lv.dampen = 0.15f;
        }
        HadoukenFx.Burst(puff, od ? 26 : 18);
        HadoukenFx.SizeOverLife(puff, 1f, 0.2f);
        HadoukenFx.Spin(puff, 5f);
        HadoukenFx.FadeOut(puff, 0.9f);

        // 火花
        var sp = HadoukenFx.System(transform, "Sparks", HadoukenFx.GlowAdd, true, -3f);
        {
            var m = sp.main; m.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(8f * big, 18f * big);
            m.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.13f);
            m.gravityModifier = 1.2f;
            m.startColor = od ? new ParticleSystem.MinMaxGradient(blue, gold) : new ParticleSystem.MinMaxGradient(white, blue);
            var sh = sp.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.2f;
            var r = sp.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch; r.lengthScale = 2f; r.velocityScale = 0.04f;
        }
        HadoukenFx.Burst(sp, od ? 45 : 30);
        HadoukenFx.FadeOut(sp);

        foreach (var ps in GetComponentsInChildren<ParticleSystem>()) ps.Play();

        flash = gameObject.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.color = od ? new Color(0.9f, 0.85f, 0.6f) : new Color(0.4f, 0.75f, 1f);
        flash.range = od ? 16f : 14f;
        flash.intensity = 8f;
    }

    void Update()
    {
        t += Time.deltaTime;
        if (flash != null) flash.intensity = 8f * (1f - Mathf.Clamp01(t / FlashDur));
        if (t >= 1.1f) Destroy(gameObject);
    }
}
