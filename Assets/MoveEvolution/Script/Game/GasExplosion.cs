using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 瓦斯桶大爆炸（BarrelHazard 用）：
///   玩家撞到滾出來的瓦斯桶（或用力撞上載瓦斯桶的卡車）→ 第一顆馬上爆，玩家的車被炸散、乘客飛出去，
///   接著其他滾出來的瓦斯桶照距離一顆一顆爆，再來卡車上 16 顆由近到遠「嘣嘣嘣嘣」連環爆，
///   最後整台卡車一起大爆炸：蘑菇雲（Resources/VFX/VFX_Mushroom）＋衝擊波（45 m 內的車全部轟飛），卡車被炸飛、燒成黑色。
///   每一下爆炸都用 Blender 模擬的序列圖特效（ExplosionFx），畫面會震（CameraShake），而且有衝擊波推飛附近的東西（Shockwave）。
///   失敗鏡頭（FailCinematic）改成往後上方拉成遠景，慢動作看完整個連環爆。
/// 時間（遊戲時間，會被失敗鏡頭的慢動作放慢）：
///   0 s 第一顆 → 滾出來的瓦斯桶 0.08 s 起 → 卡車上的 16 顆 0.3 s 起每 0.06 s 一顆（約 1.2 s 炸完）→ 0.12 s 後卡車大爆炸
///   失敗鏡頭 0.35 倍速維持 4.2 秒真實時間 ≈ 1.5 秒遊戲時間，剛好把連環爆演完，大爆炸之後回到正常速度看蘑菇雲升起。
/// </summary>
public class GasBlast : MonoBehaviour
{
    LevelRunner level;
    Transform truck;
    List<GameObject> truckCans, rolling;
    public bool Blown { get; private set; }

    public void Setup(LevelRunner lv, Transform truckRoot, List<GameObject> cansOnTruck, List<GameObject> rollingCans)
    {
        level = lv; truck = truckRoot; truckCans = cansOnTruck; rolling = rollingCans;
    }

    public bool IsPlayer(Collider c)
    {
        return level != null && !level.Finished && level.IsPlayerCar(c);
    }

    /// <summary>點燃：first 是被撞到的那顆瓦斯桶（撞到卡車本體就是卡車）。</summary>
    public void Ignite(Vector3 at, GameObject first)
    {
        if (Blown || level == null || level.Finished) return;
        Blown = true;
        if (first != null && (rolling.Contains(first) || truckCans.Contains(first)))
        {
            at = first.transform.position;
            rolling.Remove(first); truckCans.Remove(first);
            Destroy(first);
        }
        ExplosionFx.Small(at, 1.3f);   // Blender 模擬的爆炸＋畫面震動＋衝擊波
        HitPlayer(at);
        FailCinematic.PendingWide = truck != null ? Vector3.Lerp(at, truck.position, 0.6f) : at;   // 鏡頭拉遠景
        level.Finish(false, FailKind.CarBroken, "撞到瓦斯桶，引爆整台卡車的瓦斯桶連環大爆炸");
        StartCoroutine(Chain(at));
    }

    void HitPlayer(Vector3 p)
    {
        var car = level.Car;
        if (car != null)
        {
            var body = car.MainBody;
            Vector3 dir = body != null ? body.worldCenterOfMass - p : Vector3.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            car.BlowApart(p, dir.normalized * 9f + Vector3.up * 9f, 0.45f);   // 車子炸散，碎塊往外、往上噴
        }
        if (level.Monitor != null) level.Monitor.BlastPassengers(p, 11f);
    }

    IEnumerator Chain(Vector3 at)
    {
        var order = new List<KeyValuePair<float, GameObject>>();
        foreach (var b in rolling)
            if (b != null) order.Add(new KeyValuePair<float, GameObject>(0.08f + Vector3.Distance(b.transform.position, at) * 0.025f, b));
        if (truck != null)
        {
            float t0 = Mathf.Max(0.3f, Vector3.Distance(truck.position, at) * 0.03f);
            var cans = new List<GameObject>();
            foreach (var c in truckCans) if (c != null) cans.Add(c);
            cans.Sort((a, b) => (a.transform.position - at).sqrMagnitude.CompareTo((b.transform.position - at).sqrMagnitude));
            for (int i = 0; i < cans.Count; i++) order.Add(new KeyValuePair<float, GameObject>(t0 + i * 0.06f, cans[i]));
        }
        order.Sort((a, b) => a.Key.CompareTo(b.Key));

        float clock = 0f;
        foreach (var e in order)
        {
            if (e.Key > clock) { yield return new WaitForSeconds(e.Key - clock); clock = e.Key; }
            if (e.Value == null) continue;
            Vector3 p = e.Value.transform.position;
            Destroy(e.Value);
            ExplosionFx.Small(p, 1f);
        }
        if (truck != null)
        {
            yield return new WaitForSeconds(0.12f);
            Mega();
        }
    }

    void Mega()
    {
        Vector3 p = truck.position + Vector3.up * 1.6f;
        ExplosionFx.Mega(p);   // 蘑菇雲＋閃白＋大震動＋45 m 衝擊波（周圍的車全部轟飛）
        // 卡車本體被炸飛、燒成黑色
        foreach (var col in truck.GetComponentsInChildren<Collider>(true)) col.enabled = true;
        var rb = truck.GetComponent<Rigidbody>();
        if (rb == null) rb = truck.gameObject.AddComponent<Rigidbody>();
        rb.mass = 4000f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        Vector2 h = Random.insideUnitCircle * 3f;
        rb.AddForce(new Vector3(h.x, 10f, h.y), ForceMode.VelocityChange);
        rb.AddTorque(Random.insideUnitSphere * 2.5f, ForceMode.VelocityChange);
        var mpb = new MaterialPropertyBlock();
        foreach (var r in truck.GetComponentsInChildren<Renderer>())
        {
            r.GetPropertyBlock(mpb);
            mpb.SetColor("_BaseColor", new Color(0.16f, 0.14f, 0.13f));
            r.SetPropertyBlock(mpb);
        }
    }

    // 爆炸把附近會動的東西往外推（車子碎塊、乘客、還沒爆的瓦斯桶、NPC 車）
    static readonly Collider[] hits = new Collider[256];
    static void Push(Vector3 p, float radius, float speed)
    {
        int n = Physics.OverlapSphereNonAlloc(p, radius, hits, ~0, QueryTriggerInteraction.Ignore);
        var done = new HashSet<Rigidbody>();
        for (int i = 0; i < n; i++)
        {
            var rb = hits[i] != null ? hits[i].attachedRigidbody : null;
            if (rb == null || rb.isKinematic || !done.Add(rb)) continue;
            rb.AddExplosionForce(speed, p, radius, 1.2f, ForceMode.VelocityChange);
        }
    }
}

/// <summary>掛在瓦斯桶和卡車上：被玩家的車撞到就點燃。</summary>
public class GasHit : MonoBehaviour
{
    public GasBlast blast;
    public bool truckBody;   // 卡車本體：要撞得夠用力（> 4 m/s）才算

    void OnCollisionEnter(Collision c)
    {
        if (blast == null || blast.Blown || !blast.IsPlayer(c.collider)) return;
        if (truckBody && c.relativeVelocity.magnitude < 4f) return;
        blast.Ignite(c.contactCount > 0 ? c.GetContact(0).point : transform.position, gameObject);
    }
}

/// <summary>
/// 爆炸特效（全部程式生成，不用素材）：火球和煙都是一顆一顆的球（不透明 → 漫畫濾鏡會幫它們描黑邊，像卡通爆炸），
/// 先膨脹再縮到不見；顏色 白黃 → 橘 → 紅 → 黑煙。
/// </summary>
public static class GasFx
{
    static Mesh sphere;
    static Material fireMat, smokeMat;

    static Mesh Sphere()
    {
        if (sphere == null)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere = g.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(g);
        }
        return sphere;
    }

    static Material Mat(string shader)
    {
        var sh = Shader.Find(shader);
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        var m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 0f);   // 不透明：寫深度，漫畫描邊才描得到
        return m;
    }

    static Material Fire => fireMat != null ? fireMat : (fireMat = Mat("Universal Render Pipeline/Particles/Unlit"));
    static Material Smoke => smokeMat != null ? smokeMat : (smokeMat = Mat("Universal Render Pipeline/Particles/Lit"));

    static ParticleSystem NewPs(string name, Transform parent, Vector3 pos, Material mat, bool mesh, bool world = true)
    {
        var go = new GameObject(name);
        if (parent != null) go.transform.SetParent(parent, false);
        go.transform.position = pos;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = world ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.stopAction = ParticleSystemStopAction.Destroy;
        main.maxParticles = 500;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        if (mesh)
        {
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = Sphere();
            r.alignment = ParticleSystemRenderSpace.World;
        }
        var shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Sphere;
        return ps;
    }

    static ParticleSystem.MinMaxGradient Grad(params object[] kc)
    {
        var g = new Gradient();
        var ck = new GradientColorKey[kc.Length / 2];
        for (int i = 0; i < ck.Length; i++) ck[i] = new GradientColorKey((Color)kc[i * 2 + 1], (float)kc[i * 2]);
        g.SetKeys(ck, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        return new ParticleSystem.MinMaxGradient(g);
    }

    static ParticleSystem.MinMaxCurve Curve(params float[] tv)
    {
        var c = new AnimationCurve();
        for (int i = 0; i + 1 < tv.Length; i += 2) c.AddKey(tv[i], tv[i + 1]);
        return new ParticleSystem.MinMaxCurve(1f, c);
    }

    static void Burst(ParticleSystem ps, int n)
    {
        var em = ps.emission; em.enabled = true; em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)n) });
    }

    static void Damp(ParticleSystem ps, float limit, float dampen)
    {
        var lv = ps.limitVelocityOverLifetime; lv.enabled = true; lv.limit = limit; lv.dampen = dampen;
    }

    static readonly ParticleSystem.MinMaxGradient FireGrad = Grad(
        0f, new Color(1f, 0.97f, 0.75f), 0.15f, new Color(1f, 0.85f, 0.2f), 0.4f, new Color(1f, 0.45f, 0.08f),
        0.7f, new Color(0.75f, 0.15f, 0.05f), 1f, new Color(0.22f, 0.19f, 0.19f));

    /// <summary>一顆瓦斯桶爆炸。size 1 = 一般大小（火球約 3～4 m）。</summary>
    public static void Boom(Vector3 pos, float size)
    {
        float q = Mathf.Sqrt(size);
        // 火球
        var fire = NewPs("GasBoom_Fire", null, pos, Fire, true);
        var m = fire.main;
        m.duration = 0.2f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(0.45f * q, 0.9f * q);
        m.startSpeed = new ParticleSystem.MinMaxCurve(3f * size, 8f * size);
        m.startSize = new ParticleSystem.MinMaxCurve(0.9f * size, 1.8f * size);
        m.gravityModifier = -0.25f;
        var sh = fire.shape; sh.radius = 0.3f * size;
        Burst(fire, Mathf.RoundToInt(24 * q));
        Damp(fire, 0.6f * size, 0.25f);
        var sol = fire.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.35f, 0.2f, 1f, 0.7f, 0.8f, 1f, 0f);
        var col = fire.colorOverLifetime; col.enabled = true; col.color = FireGrad;

        // 黑煙
        var smoke = NewPs("GasBoom_Smoke", null, pos, Smoke, true);
        m = smoke.main;
        m.duration = 0.2f;
        m.startDelay = 0.22f;   // 火球先秀，黑煙晚一點才冒出來
        m.startLifetime = new ParticleSystem.MinMaxCurve(1.4f * q, 2.6f * q);
        m.startSpeed = new ParticleSystem.MinMaxCurve(1.5f * size, 4f * size);
        m.startSize = new ParticleSystem.MinMaxCurve(0.9f * size, 2f * size);
        m.gravityModifier = -0.12f;
        sh = smoke.shape; sh.radius = 0.4f * size;
        Burst(smoke, Mathf.RoundToInt(14 * q));
        Damp(smoke, 0.4f * size, 0.15f);
        sol = smoke.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.3f, 0.3f, 1f, 1f, 0f);
        col = smoke.colorOverLifetime; col.enabled = true; col.color = Grad(0f, new Color(0.3f, 0.28f, 0.28f), 1f, new Color(0.55f, 0.53f, 0.52f));

        // 火花（拉長的小點）
        var spark = NewPs("GasBoom_Sparks", null, pos, Fire, false);
        m = spark.main;
        m.duration = 0.1f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.7f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(8f * q, 18f * q);
        m.startSize = new ParticleSystem.MinMaxCurve(0.08f * q, 0.16f * q);
        m.gravityModifier = 1.2f;
        Burst(spark, Mathf.RoundToInt(25 * q));
        var sr = spark.GetComponent<ParticleSystemRenderer>(); sr.renderMode = ParticleSystemRenderMode.Stretch; sr.lengthScale = 3f;
        col = spark.colorOverLifetime; col.enabled = true; col.color = Grad(0f, new Color(1f, 0.95f, 0.6f), 1f, new Color(1f, 0.4f, 0.1f));

        fire.Play(); smoke.Play(); spark.Play();
        FlashLight(pos, 6f * size, 10f * size, 0.35f * q);
        FailCinematic.Shake(0.6f * size);
    }

    /// <summary>整台卡車的瓦斯一起爆：超大火球＋地面塵環＋小蘑菇雲＋全畫面閃白。</summary>
    public static void Mega(Vector3 pos)
    {
        Boom(pos, 3.2f);
        float ground = LevelFx.GroundY(pos, pos.y - 1.6f);

        // 地面塵環：貼著地面往外衝
        var ring = NewPs("GasMega_DustRing", null, new Vector3(pos.x, ground + 0.4f, pos.z), Smoke, true);
        ring.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // 圓形發射面躺平
        var m = ring.main;
        m.duration = 0.2f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(14f, 22f);
        m.startSize = new ParticleSystem.MinMaxCurve(1.5f, 3f);
        var sh = ring.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 1.5f; sh.radiusThickness = 0f;
        Burst(ring, 70);
        Damp(ring, 1f, 0.3f);
        var sol = ring.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.5f, 0.3f, 1f, 1f, 0f);
        var col = ring.colorOverLifetime; col.enabled = true; col.color = Grad(0f, new Color(0.55f, 0.48f, 0.4f), 1f, new Color(0.72f, 0.68f, 0.62f));
        ring.Play();

        // 蘑菇雲：火球往上升（煙柱留在後面），頂端一圈翻滾的煙變成蘑菇頭
        var root = new GameObject("GasMega_Mushroom");
        root.transform.position = pos;
        var rise = root.AddComponent<MushroomRise>();
        rise.from = pos + Vector3.up * 1f;
        rise.to = pos + Vector3.up * 20f;

        var cap = NewPs("Cap", root.transform, pos, Fire, true, false);
        cap.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        m = cap.main;
        m.duration = 3f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 1.5f);
        m.startSize = new ParticleSystem.MinMaxCurve(2f, 3.8f);
        sh = cap.shape; sh.shapeType = ParticleSystemShapeType.Donut; sh.radius = 2.2f; sh.donutRadius = 1.2f;
        var em = cap.emission; em.rateOverTime = 45f;
        sol = cap.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.3f, 0.25f, 1f, 0.85f, 0.9f, 1f, 0f);
        col = cap.colorOverLifetime; col.enabled = true;
        col.color = Grad(0f, new Color(1f, 0.85f, 0.35f), 0.2f, new Color(1f, 0.5f, 0.1f), 0.45f, new Color(0.45f, 0.25f, 0.18f), 1f, new Color(0.32f, 0.3f, 0.3f));

        var core = NewPs("Core", root.transform, pos, Fire, true, false);
        m = core.main;
        m.duration = 2.2f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 1f);
        m.startSize = new ParticleSystem.MinMaxCurve(2f, 3.2f);
        sh = core.shape; sh.radius = 1.4f;
        em = core.emission; em.rateOverTime = 25f;
        sol = core.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.4f, 0.3f, 1f, 1f, 0f);
        col = core.colorOverLifetime; col.enabled = true; col.color = FireGrad;

        var stem = NewPs("Stem", root.transform, pos, Smoke, true, true);
        m = stem.main;
        m.duration = 3f;
        m.startLifetime = new ParticleSystem.MinMaxCurve(3f, 5f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 0.8f);
        m.startSize = new ParticleSystem.MinMaxCurve(1.8f, 3f);
        sh = stem.shape; sh.radius = 1.1f;
        em = stem.emission; em.rateOverTime = 35f;
        sol = stem.sizeOverLifetime; sol.enabled = true; sol.size = Curve(0f, 0.4f, 0.3f, 1f, 1f, 0f);
        col = stem.colorOverLifetime; col.enabled = true;
        col.color = Grad(0f, new Color(1f, 0.6f, 0.2f), 0.25f, new Color(0.5f, 0.32f, 0.22f), 1f, new Color(0.35f, 0.33f, 0.33f));

        cap.Play(); core.Play(); stem.Play();
        FlashLight(pos, 25f, 60f, 1.2f);
        ScreenFlash(0.85f, 0.6f);
        FailCinematic.Shake(3f);
    }

    static void FlashLight(Vector3 pos, float intensity, float range, float dur)
    {
        var go = new GameObject("GasBoom_Light");
        go.transform.position = pos + Vector3.up * 0.5f;
        var l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = new Color(1f, 0.62f, 0.25f);
        l.range = range;
        l.intensity = intensity;
        var f = go.AddComponent<FadeLight>();
        f.duration = dur;
        f.start = intensity;
    }

    /// <summary>全畫面閃白（真實時間淡掉，慢動作時也一樣快）。</summary>
    public static void ScreenFlash(float alpha, float dur)
    {
        var go = new GameObject("GasFlash");
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;
        var img = new GameObject("White").AddComponent<Image>();
        img.transform.SetParent(go.transform, false);
        img.raycastTarget = false;
        var rt = img.rectTransform; rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        img.color = new Color(1f, 0.97f, 0.9f, alpha);
        var f = go.AddComponent<FadeImage>();
        f.img = img; f.start = alpha; f.duration = dur;
    }
}

public class FadeLight : MonoBehaviour
{
    public float duration = 0.3f, start = 5f;
    float t;
    Light l;
    void Awake() { l = GetComponent<Light>(); }
    void Update()
    {
        t += Time.deltaTime;
        float k = Mathf.Clamp01(1f - t / duration);
        if (l != null) l.intensity = start * k * k;
        if (t >= duration) Destroy(gameObject);
    }
}

public class FadeImage : MonoBehaviour
{
    public Image img;
    public float start = 0.8f, duration = 0.5f;
    float t;
    void Update()
    {
        t += Time.unscaledDeltaTime;
        if (img != null) { var c = img.color; c.a = start * Mathf.Clamp01(1f - t / duration); img.color = c; }
        if (t >= duration) Destroy(gameObject);
    }
}

/// <summary>蘑菇雲：3.2 秒內從地面升到 20 m（越升越慢），蘑菇頭跟著變大；10 秒後清掉。</summary>
public class MushroomRise : MonoBehaviour
{
    public Vector3 from, to;
    public float riseTime = 3.2f;
    float t;
    void Update()
    {
        t += Time.deltaTime;
        float k = Mathf.Clamp01(t / riseTime);
        float e = 1f - (1f - k) * (1f - k) * (1f - k);
        transform.position = Vector3.Lerp(from, to, e);
        transform.localScale = Vector3.one * Mathf.Lerp(0.6f, 2.2f, e);
        if (t > 10f) Destroy(gameObject);
    }
}
