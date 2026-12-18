using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 用 Blender 模擬算出來的序列圖（Art/VFX/Blast_8x8、Smoke_8x8）組出三個特效 Prefab，放在 Resources/VFX：
///   VFX_Blast     一顆瓦斯桶爆炸：火球序列圖 ×3 疊在一起＋之後冒出的黑煙＋火花＋閃光（約 4～5 m）
///   VFX_Smoke     持續冒黑煙（燒毀的車、卡車殘骸）：一直噴，關掉 Emission 就停
///   VFX_Mushroom  卡車大爆炸：大火球往上衝 18 m（VfxRise），一路留下黑煙當蘑菇柄，頂端噴一圈往外翻的黑煙當蘑菇頭，地面一圈塵土往外衝
/// 選單：移動演化 → 特效 → 重新產生爆炸 Prefab（改了數字或重新算了序列圖就按一次）。
/// 拖進場景按 Play 就能看；程式裡用 Resources.Load&lt;GameObject&gt;("VFX/VFX_Blast") 生成。
/// </summary>
public static class VfxPrefabBuilder
{
    const string Folder = "Assets/MoveEvolution/Resources/VFX/";

    [MenuItem("移動演化/特效/重新產生爆炸 Prefab")]
    public static void BuildAll()
    {
        var blast = Mat("Blast_Mat", "Assets/MoveEvolution/Art/VFX/Blast_8x8.png", 0.9f, 0.15f);
        var smoke = Mat("Smoke_Mat", "Assets/MoveEvolution/Art/VFX/Smoke_8x8.png", 0.9f, 0.6f);
        var spark = SparkMat();
        Save(BuildBlast(blast, smoke, spark, 1f), "VFX_Blast");
        Save(BuildSmoke(smoke), "VFX_Smoke");
        Save(BuildMushroom(blast, smoke, spark), "VFX_Mushroom");
        AssetDatabase.SaveAssets();
        Debug.Log("[VFX] 已產生 VFX_Blast、VFX_Smoke、VFX_Mushroom（Resources/VFX）");
    }

    // ───────── 材質 ─────────

    static Material Mat(string name, string texPath, float bright, float smokeLight)
    {
        string p = Folder + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(p);
        if (m == null) { m = new Material(Shader.Find("SAC/FlipbookPremul")); AssetDatabase.CreateAsset(m, p); }
        m.shader = Shader.Find("SAC/FlipbookPremul");
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
        m.SetFloat("_Brightness", bright);
        m.SetFloat("_SmokeLight", smokeLight);
        m.SetFloat("_SoftDistance", 0.8f);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material SparkMat()
    {
        string p = Folder + "Spark_Mat.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(p);
        if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")); AssetDatabase.CreateAsset(m, p); }
        m.SetTexture("_BaseMap", AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd"));
        m.SetColor("_BaseColor", new Color(1f, 0.75f, 0.35f, 1f));
        // 半透明＋相加（火花疊起來會更亮）
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 2f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        EditorUtility.SetDirty(m);
        return m;
    }

    // ───────── 共用 ─────────

    static void Save(GameObject go, string name)
    {
        PrefabUtility.SaveAsPrefabAsset(go, Folder + name + ".prefab");
        Object.DestroyImmediate(go);
    }

    static ParticleSystem NewPs(string name, Transform parent, Material mat, bool flipbook)
    {
        var go = new GameObject(name);
        if (parent != null) go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.playOnAwake = true;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.maxParticles = 200;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sortMode = ParticleSystemSortMode.Distance;
        r.flip = new Vector3(0.5f, 0f, 0f);   // 一半左右鏡像，看起來不會每顆都一樣
        if (flipbook)
        {
            var ts = ps.textureSheetAnimation;
            ts.enabled = true;
            ts.mode = ParticleSystemAnimationMode.Grid;
            ts.numTilesX = 8; ts.numTilesY = 8;
            ts.animation = ParticleSystemAnimationType.WholeSheet;
            ts.cycleCount = 1;
            // 黑煙序列圖後半段本來就會淡掉；活比較久的煙只播前 65%（還很濃的那段），淡出交給粒子的透明度
            float end = mat != null && mat.name.StartsWith("Smoke") ? 0.65f : 0.999f;
            ts.frameOverTime = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, end));
            // 兩格之間平滑過渡（Shader 用 UV2 + AnimBlend）
            r.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color,
                ParticleSystemVertexStream.UV, ParticleSystemVertexStream.UV2, ParticleSystemVertexStream.AnimBlend,
            });
        }
        var emission = ps.emission; emission.enabled = true; emission.rateOverTime = 0f;
        return ps;
    }

    static void Burst(ParticleSystem ps, float time, int count)
    {
        var e = ps.emission;
        var list = new List<ParticleSystem.Burst>();
        for (int i = 0; i < e.burstCount; i++) list.Add(e.GetBurst(i));
        list.Add(new ParticleSystem.Burst(time, (short)count));
        e.SetBursts(list.ToArray());
    }

    // 透明度：淡入 fadeIn（0～1 生命比例），在 fadeOutStart 之後淡出
    static ParticleSystem.MinMaxGradient AlphaFade(float fadeIn, float fadeOutStart, Color tint)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(tint, 0f), new GradientColorKey(tint, 1f) },
            new[] { new GradientAlphaKey(fadeIn > 0f ? 0f : 1f, 0f), new GradientAlphaKey(1f, Mathf.Max(0.001f, fadeIn)),
                    new GradientAlphaKey(1f, fadeOutStart), new GradientAlphaKey(0f, 1f) });
        return new ParticleSystem.MinMaxGradient(g);
    }

    static ParticleSystem.MinMaxCurve Curve(params float[] tv)
    {
        var c = new AnimationCurve();
        for (int i = 0; i + 1 < tv.Length; i += 2) c.AddKey(tv[i], tv[i + 1]);
        return new ParticleSystem.MinMaxCurve(1f, c);
    }

    static Light Flash(Transform parent, float intensity, float range)
    {
        var go = new GameObject("Flash");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.up * 1f;
        var l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = new Color(1f, 0.6f, 0.25f);
        l.intensity = intensity;
        l.range = range;
        l.shadows = LightShadows.None;
        return l;
    }

    // ───────── 一顆瓦斯桶爆炸 ─────────

    static GameObject BuildBlast(Material blast, Material smoke, Material spark, float s)
    {
        var root = new GameObject("VFX_Blast");

        // 火球：3 張序列圖疊在一起，各自轉不同角度，看起來才不會是一張紙
        var fire = NewPs("Fireball", root.transform, blast, true);
        var m = fire.main;
        m.duration = 0.1f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 2.8f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.3f * s);
        m.startSize = new ParticleSystem.MinMaxCurve(19f * s, 23f * s);   // 序列圖一格 19 m，火球最大約佔 8 m
        m.startRotation = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
        m.gravityModifier = -0.04f;
        var sh = fire.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.15f * s;
        Burst(fire, 0f, 3);
        var rol = fire.rotationOverLifetime; rol.enabled = true; rol.z = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
        var sol = fire.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.75f, 0.3f, 1f, 1f, 1.2f);
        var col = fire.colorOverLifetime; col.enabled = true; col.color = AlphaFade(0f, 0.7f, Color.white);
        fire.transform.localPosition = Vector3.up * 7f * s;   // 序列圖裡火球在畫面中心下方，往上抬才會貼地

        // 之後冒出的黑煙（火球燒完，煙繼續往上飄、散開）
        var sm = NewPs("Smoke", root.transform, smoke, true);
        m = sm.main;
        m.duration = 0.6f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(3.5f, 5f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0.5f * s, 1.5f * s);
        m.startSize = new ParticleSystem.MinMaxCurve(6f * s, 9f * s);   // 黑煙序列圖一格 7.5 m
        m.startRotation = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
        m.gravityModifier = -0.06f;
        m.startColor = new Color(0.85f, 0.85f, 0.85f, 1f);
        sh = sm.shape; sh.shapeType = ParticleSystemShapeType.Hemisphere; sh.radius = 1f * s;
        Burst(sm, 0.35f, 5);
        rol = sm.rotationOverLifetime; rol.enabled = true; rol.z = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
        sol = sm.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.6f, 1f, 1.5f);
        col = sm.colorOverLifetime; col.enabled = true; col.color = AlphaFade(0.12f, 0.6f, Color.white);
        var lv = sm.limitVelocityOverLifetime; lv.enabled = true; lv.limit = 0.8f * s; lv.dampen = 0.15f;
        sm.transform.localPosition = Vector3.up * 1.5f * s;

        // 火花：往四面八方噴，被重力拉下來
        var sp = NewPs("Sparks", root.transform, spark, false);
        m = sp.main;
        m.duration = 0.1f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.2f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(8f * s, 20f * s);
        m.startSize = new ParticleSystem.MinMaxCurve(0.08f * s, 0.18f * s);
        m.gravityModifier = 1.2f;
        sh = sp.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.3f * s;
        Burst(sp, 0f, Mathf.RoundToInt(40 * s));
        var spr = sp.GetComponent<ParticleSystemRenderer>(); spr.renderMode = ParticleSystemRenderMode.Stretch; spr.lengthScale = 4f; spr.velocityScale = 0.03f;
        col = sp.colorOverLifetime; col.enabled = true; col.color = AlphaFade(0f, 0.5f, Color.white);
        sp.transform.localPosition = Vector3.up * 1f * s;

        var auto = root.AddComponent<VfxAutoDestroy>();
        auto.life = 8f;
        auto.flash = Flash(root.transform, 12f * s, 18f * s);
        auto.flashTime = 0.5f;
        return root;
    }

    // ───────── 持續冒黑煙 ─────────

    static GameObject BuildSmoke(Material smoke)
    {
        var root = new GameObject("VFX_Smoke");
        var sm = NewPs("Smoke", root.transform, smoke, true);
        var m = sm.main;
        m.loop = true;
        m.duration = 5f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(5f, 7f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(1f, 2f);
        m.startSize = new ParticleSystem.MinMaxCurve(4f, 6f);
        m.startRotation = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
        m.gravityModifier = -0.05f;
        var e = sm.emission; e.rateOverTime = 3f;
        var sh = sm.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 8f; sh.radius = 0.5f;
        sm.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);   // 錐形往上噴
        var rol = sm.rotationOverLifetime; rol.enabled = true; rol.z = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
        var sol = sm.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.5f, 1f, 2.4f);
        var col = sm.colorOverLifetime; col.enabled = true; col.color = AlphaFade(0.08f, 0.55f, Color.white);
        // 風把煙往旁邊吹一點
        var vel = sm.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0.2f, 0.6f); vel.y = new ParticleSystem.MinMaxCurve(0f, 0f); vel.z = new ParticleSystem.MinMaxCurve(0f, 0.2f);
        return root;
    }

    // ───────── 卡車大爆炸＋蘑菇雲 ─────────

    static GameObject BuildMushroom(Material blast, Material smoke, Material spark)
    {
        var root = new GameObject("VFX_Mushroom");

        // 地面的大爆炸（同一套，放大 1.6 倍；太大會把蘑菇柄蓋掉）
        var b = BuildBlast(blast, smoke, spark, 1.6f);
        Object.DestroyImmediate(b.GetComponent<VfxAutoDestroy>());
        b.name = "GroundBlast";
        var gs = b.transform.Find("Smoke").GetComponent<ParticleSystem>();
        var gsm = gs.main; gsm.startSize = new ParticleSystem.MinMaxCurve(7f, 10f); gsm.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 3.5f);
        var gse = gs.emission; gse.SetBursts(new[] { new ParticleSystem.Burst(0.35f, (short)3) });
        b.transform.SetParent(root.transform, false);

        // 蘑菇頭：往上衝的點，掛火球＋翻滾的黑煙
        var cap = new GameObject("CapRiser");
        cap.transform.SetParent(root.transform, false);
        cap.transform.localPosition = Vector3.up * 3f;
        var rise = cap.AddComponent<VfxRise>();
        rise.height = 26f; rise.riseTime = 4f; rise.endScale = 1.2f;   // 蘑菇頭的粒子會跟著放大，倍率不能太大

        var capFire = NewPs("CapFire", cap.transform, blast, true);
        var m = capFire.main;
        m.duration = 1.6f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 2.8f);
        m.startSpeed = 0f;
        m.startSize = new ParticleSystem.MinMaxCurve(15f, 19f);
        m.startRotation = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
        m.simulationSpace = ParticleSystemSimulationSpace.Local;   // 跟著蘑菇頭一起往上
        var e = capFire.emission; e.rateOverTime = 4f;
        Burst(capFire, 0f, 2);
        var sh = capFire.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 1.5f;
        var col = capFire.colorOverLifetime; col.enabled = true; col.color = AlphaFade(0f, 0.7f, Color.white);
        var sol = capFire.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.7f, 1f, 1.2f);

        // 蘑菇頭的黑煙：一圈往外、往下翻（甜甜圈形狀）
        var capSmoke = NewPs("CapSmoke", cap.transform, smoke, true);
        m = capSmoke.main;
        m.duration = 3.2f;
        m.startDelay = 0.6f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(6f, 8f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3f);
        m.startSize = new ParticleSystem.MinMaxCurve(9f, 13f);
        m.startRotation = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
        m.startColor = new Color(0.8f, 0.8f, 0.8f, 1f);
        m.simulationSpace = ParticleSystemSimulationSpace.Local;
        m.maxParticles = 120;
        e = capSmoke.emission; e.rateOverTime = 14f;
        sh = capSmoke.shape; sh.shapeType = ParticleSystemShapeType.Donut; sh.radius = 3f; sh.donutRadius = 1.2f;
        capSmoke.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);   // 甜甜圈躺平
        var rol = capSmoke.rotationOverLifetime; rol.enabled = true; rol.z = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
        sol = capSmoke.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.5f, 0.4f, 1f, 1f, 1.4f);
        col = capSmoke.colorOverLifetime; col.enabled = true; col.color = AlphaFade(0.1f, 0.65f, Color.white);
        var lv = capSmoke.limitVelocityOverLifetime; lv.enabled = true; lv.limit = 0.6f; lv.dampen = 0.1f;

        // 蘑菇柄：蘑菇頭往上衝時，一路在世界座標留下黑煙
        var stem = NewPs("Stem", cap.transform, smoke, true);
        m = stem.main;
        m.duration = 4f;
        m.startDelay = 0.3f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(8f, 10f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.6f);
        m.startSize = new ParticleSystem.MinMaxCurve(6.5f, 8.5f);   // 蘑菇柄比頭細很多，蘑菇的形狀才看得出來
        m.startRotation = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
        m.startColor = new Color(0.75f, 0.75f, 0.75f, 1f);
        m.maxParticles = 120;
        e = stem.emission; e.rateOverTime = 24f;
        sh = stem.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.8f;
        rol = stem.rotationOverLifetime; rol.enabled = true; rol.z = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
        sol = stem.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.6f, 1f, 1.6f);
        col = stem.colorOverLifetime; col.enabled = true; col.color = AlphaFade(0.1f, 0.6f, Color.white);

        // 地面塵環：貼著地面往外衝的一圈煙
        var ring = NewPs("DustRing", root.transform, smoke, true);
        m = ring.main;
        m.duration = 0.2f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 3.5f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(14f, 20f);
        m.startSize = new ParticleSystem.MinMaxCurve(7f, 10f);
        m.startRotation = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
        m.startColor = new Color(0.95f, 0.9f, 0.82f, 1f);   // 偏土色
        Burst(ring, 0.05f, 36);
        sh = ring.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 2f; sh.radiusThickness = 0f;
        ring.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        ring.transform.localPosition = Vector3.up * 0.6f;
        lv = ring.limitVelocityOverLifetime; lv.enabled = true; lv.limit = 1f; lv.dampen = 0.25f;
        sol = ring.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.5f, 1f, 1.6f);
        col = ring.colorOverLifetime; col.enabled = true; col.color = AlphaFade(0.05f, 0.4f, Color.white);

        var auto = root.AddComponent<VfxAutoDestroy>();
        auto.life = 14f;
        auto.flash = Flash(root.transform, 40f, 70f);
        auto.flashTime = 1.2f;
        return root;
    }
}
