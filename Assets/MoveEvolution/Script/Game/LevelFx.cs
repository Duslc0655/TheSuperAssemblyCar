using UnityEngine;

/// <summary>關卡用的小工具：材質、簡單物件、粒子（雨、風）。都在執行時生成，不需要另外做 prefab。</summary>
public static class LevelFx
{
    // 不受光照的半透明顏色（導航線、標記用）
    public static Material Unlit(Color c)
    {
        var sh = Shader.Find("Sprites/Default");
        var m = new Material(sh);
        m.color = c;
        return m;
    }

    public static Material Lit(Color c)
    {
        var sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        var m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        m.color = c;
        return m;
    }

    public static GameObject Prim(PrimitiveType t, Transform parent, Vector3 pos, Vector3 scale, Color c, bool keepCollider = false, bool unlit = false)
    {
        var g = GameObject.CreatePrimitive(t);
        if (!keepCollider)
        {
            var col = g.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);
        }
        if (parent != null) g.transform.SetParent(parent, false);
        g.transform.position = pos;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = unlit ? Unlit(c) : Lit(c);
        return g;
    }

    static Material ParticleMat(Color c)
    {
        var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        var m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        m.color = c;
        // 粒子材質設成半透明
        if (m.HasProperty("_Surface"))
        {
            m.SetFloat("_Surface", 1f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        return m;
    }

    /// <summary>雨：在一個方框裡往下落的細長粒子。</summary>
    public static ParticleSystem Rain(Transform parent)
    {
        var go = new GameObject("Rain");
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.startLifetime = 1.1f;
        main.startSpeed = 0f;
        main.startSize = 0.06f;
        main.maxParticles = 4000;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startColor = new Color(0.75f, 0.85f, 1f, 0.55f);
        var em = ps.emission; em.rateOverTime = 1800f;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(36f, 0.5f, 36f);
        go.transform.localPosition = new Vector3(0f, 14f, 0f);
        var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f); vel.y = new ParticleSystem.MinMaxCurve(-22f); vel.z = new ParticleSystem.MinMaxCurve(0f);
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.06f;
        r.lengthScale = 2f;
        r.sharedMaterial = ParticleMat(new Color(0.8f, 0.9f, 1f, 0.6f));
        var snd = go.AddComponent<SfxParticleLoop>(); snd.clipName = "rain_loop"; snd.maxVolume = 0.35f;   // 雨聲：跟著粒子開關
        return ps;
    }

    /// <summary>風：水平飛過的白色細線，方向由呼叫的人每格更新。</summary>
    public static ParticleSystem Wind(Transform parent)
    {
        var go = new GameObject("WindStreaks");
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.startLifetime = 1.2f;
        main.startSpeed = 0f;
        main.startSize = 0.05f;
        main.maxParticles = 1500;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startColor = new Color(1f, 1f, 1f, 0.45f);
        var em = ps.emission; em.rateOverTime = 260f;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(30f, 5f, 30f);
        go.transform.localPosition = new Vector3(0f, 2.5f, 0f);
        var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f); vel.y = new ParticleSystem.MinMaxCurve(0f); vel.z = new ParticleSystem.MinMaxCurve(0f);
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.12f;
        r.lengthScale = 1f;
        r.sharedMaterial = ParticleMat(new Color(1f, 1f, 1f, 0.5f));
        var snd = go.AddComponent<SfxParticleLoop>(); snd.clipName = "wind_loop"; snd.maxVolume = 0.4f;   // 風聲
        return ps;
    }

    public static void SetWindDirection(ParticleSystem ps, Vector3 v)
    {
        var vel = ps.velocityOverLifetime;
        vel.x = new ParticleSystem.MinMaxCurve(v.x);
        vel.y = new ParticleSystem.MinMaxCurve(v.y);
        vel.z = new ParticleSystem.MinMaxCurve(v.z);
    }

    public static float GroundY(Vector3 p, float fallback)
    {
        RaycastHit hit;
        if (Physics.Raycast(p + Vector3.up * 6f, Vector3.down, out hit, 20f, ~0, QueryTriggerInteraction.Ignore)
            && hit.collider.attachedRigidbody == null)
            return hit.point.y;
        return fallback;
    }
}
