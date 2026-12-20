using UnityEngine;

/// <summary>
/// 水晶球方向盤的「靈魂狀態」：穿過東西的時候，整台車染成粉紫色、一閃一閃，身上飄出粉紫色的魂氣往上飄，再加一顆粉紫色的光。
/// 水晶球用完（穿過 3 次）時 Shatter()：粉紫色的碎片往四周噴、播水晶球碎掉的聲音。
/// VehicleDriver.GhostStep 自己會叫，不用另外掛。
/// </summary>
public class GhostAura : MonoBehaviour
{
    static readonly Color Pink = new Color(1f, 0.42f, 0.85f, 1f);
    static readonly Color Violet = new Color(0.62f, 0.38f, 1f, 1f);

    VehicleDriver d;
    readonly CarTint tint = new CarTint();
    ParticleSystem wisps;
    Light lamp;
    float level, holdUntil;

    public static GhostAura For(VehicleDriver d)
    {
        var g = d.GetComponent<GhostAura>();
        if (g == null) { g = d.gameObject.AddComponent<GhostAura>(); g.d = d; }
        return g;
    }

    /// <summary>維持靈魂狀態到「現在 + seconds」（正在穿過東西時每格都會叫）。</summary>
    public void Keep(float seconds)
    {
        holdUntil = Mathf.Max(holdUntil, Time.time + seconds);
        if (!tint.Active) tint.Begin(transform);
        EnsureFx();
    }

    void EnsureFx()
    {
        var body = d != null ? d.VehicleTransform : null;
        if (body == null) return;
        Bounds b = CarBounds();

        if (wisps == null)
        {
            wisps = HadoukenFx.System(body, "GhostWisps", HadoukenFx.WispAlpha, true, 0f);
            var m = wisps.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.1f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.8f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.5f, 1.0f);
            m.startColor = new ParticleSystem.MinMaxGradient(new Color(Pink.r, Pink.g, Pink.b, 0.55f), new Color(Violet.r, Violet.g, Violet.b, 0.55f));
            m.gravityModifier = -0.12f;   // 往上飄
            m.maxParticles = 120;
            var e = wisps.emission; e.rateOverTime = 0f;
            var s = wisps.shape; s.shapeType = ParticleSystemShapeType.Box;
            HadoukenFx.SizeOverLife(wisps, 0.6f, 1.5f);
            HadoukenFx.Spin(wisps, 2f);
            HadoukenFx.FadeOut(wisps, 0.8f);
            wisps.Play();

            var lg = new GameObject("GhostLight");
            lg.transform.SetParent(body, false);
            lamp = lg.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.color = Color.Lerp(Pink, Violet, 0.5f);
            lamp.range = 8f;
            lamp.intensity = 0f;
            lamp.shadows = LightShadows.None;
        }
        // 魂氣從整台車的範圍冒出來
        var sh = wisps.shape;
        sh.position = body.InverseTransformPoint(b.center);
        sh.scale = new Vector3(Mathf.Max(0.5f, b.size.x), Mathf.Max(0.5f, b.size.y), Mathf.Max(0.5f, b.size.z));
        if (lamp != null) lamp.transform.position = b.center + Vector3.up * 0.6f;
    }

    Bounds CarBounds()
    {
        var body = d.VehicleTransform;
        Bounds b = new Bounds(body.position, Vector3.one);
        bool first = true;
        foreach (var r in GetComponentsInChildren<MeshRenderer>())
        {
            if (!r.enabled) continue;
            if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
        }
        return b;
    }

    void Update()
    {
        float target = Time.time < holdUntil ? 1f : 0f;
        level = Mathf.MoveTowards(level, target, Time.deltaTime * (target > level ? 6f : 2f));

        if (tint.Active)
        {
            if (level <= 0f) tint.End();
            else
            {
                // 粉 ↔ 紫慢慢換，亮度一閃一閃（像半透明的靈魂）
                Color c = Color.Lerp(Pink, Violet, 0.5f + 0.5f * Mathf.Sin(Time.time * 3f));
                float k = level * (0.6f + 0.15f * Mathf.Sin(Time.time * 14f));
                tint.Set(c, k);
            }
        }
        if (wisps != null) { var e = wisps.emission; e.rateOverTime = 70f * level; }
        if (lamp != null) lamp.intensity = 3.5f * level * (0.85f + 0.15f * Mathf.Sin(Time.time * 14f));
    }

    /// <summary>水晶球碎掉：粉紫色碎片往四周噴、播碎掉的聲音，靈魂狀態慢慢退掉。</summary>
    public void Shatter()
    {
        Sfx.Play("crystal_break", 1f, 1f, 0f, 0.5f);
        holdUntil = Time.time + 0.25f;
        if (!tint.Active) tint.Begin(transform);
        Bounds b = d != null && d.VehicleTransform != null ? CarBounds() : new Bounds(transform.position, Vector3.one);

        var go = new GameObject("CrystalShards");
        go.transform.position = b.center + Vector3.up * 0.5f;
        var ps = HadoukenFx.System(go.transform, "Shards", HadoukenFx.GlowAdd, true, 0f);
        var m = ps.main;
        m.loop = false;
        m.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.2f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(4f, 10f);
        m.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.25f);
        m.startColor = new ParticleSystem.MinMaxGradient(Pink, Violet);
        m.gravityModifier = 1.2f;
        m.maxParticles = 80;
        var e = ps.emission; e.rateOverTime = 0f;
        var s = ps.shape; s.shapeType = ParticleSystemShapeType.Sphere; s.radius = 0.4f;
        HadoukenFx.FadeOut(ps);
        HadoukenFx.Burst(ps, 60);
        ps.Play();
        Destroy(go, 2f);
    }

    void OnDestroy()
    {
        tint.End();
        if (wisps != null) Destroy(wisps.gameObject);
        if (lamp != null) Destroy(lamp.gameObject);
    }
}
