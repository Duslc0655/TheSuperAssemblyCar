using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// NPC 車輛的損毀外觀（SimpleVehicle 建立時自動加上）：
///   每次被撞：撞到的地方車身真的凹進去（改網格頂點，撞越大力凹越深、可以累積）、噴出車漆碎片
///   報廢時：玻璃碎片、1～2 顆輪子飛出去、冒黑煙（撞很大力還會起小火；腳踏車不冒煙不起火）、機車／腳踏車的騎士被甩下車
/// 只影響外觀，報廢的判定還是 SimpleVehicle 原本的（撞擊速度變化 > crashDeltaV）。
/// 碎片和飛出去的輪子過幾秒會自己消失；整台車由 CityTraffic 照原本的規則回收。
/// </summary>
public class NpcDamage : MonoBehaviour
{
    // 想調效果就改這幾個
    const float DentPerDv = 0.07f;      // 每 1 m/s 撞擊速度變化凹多深（公尺）
    const float MaxDent = 0.45f;        // 單次最多凹多深
    const float MaxTotalDent = 1.2f;    // 整台車累積最多凹多少（避免穿模）
    const float MinDvForEffects = 1.2f; // 小於這個撞擊就當作擦到，不處理
    const float DebrisLife = 6f;
    const int MaxDebris = 250;          // 全場碎片上限：超過就先清掉最舊的（車流一多才不會卡）

    static readonly Queue<GameObject> live = new Queue<GameObject>();

    // 有救護拖吊勤務時，報廢現場的東西留著等人來收；沒有就照原本幾秒後消失
    static float Life(float normal, bool scene) => scene && RescueService.Active ? RescueService.LooseLife : normal;

    static void Track(GameObject g)
    {
        live.Enqueue(g);
        while (live.Count > MaxDebris)
        {
            var old = live.Dequeue();
            if (old != null) Destroy(old);
        }
    }

    SimpleVehicle car;
    Rigidbody rb;
    MeshFilter body;
    Mesh mesh;
    Vector3[] verts;
    float bodySize = 1f;
    float dentTotal;
    float lastHitTime = -9f;
    readonly List<Transform> wheels = new List<Transform>();
    Transform rider;
    PassengerAvatar riderAvatar;   // 3D 騎士（路人 NPC 模型）：報廢時變 ragdoll
    Color paint = Color.gray;
    bool wrecked;
    Vector3 lastPoint, lastDir;
    bool hasLast;
    float lastDv;

    public void Init(SimpleVehicle v)
    {
        car = v;
        rb = GetComponent<Rigidbody>();
        riderAvatar = GetComponentInChildren<PassengerAvatar>(true);

        // 車身：模型裡最大的那塊網格（不是輪子）
        float best = 0f;
        foreach (var mf in GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            if (mf.name.Contains("Wheel_")) { wheels.Add(mf.transform); continue; }
            if (mf.name == "Capsule") { rider = mf.transform; continue; }
            float s = mf.sharedMesh.bounds.size.sqrMagnitude;
            if (s > best) { best = s; body = mf; }
        }
        if (body != null)
        {
            // 每台車自己一份網格才能各自凹
            mesh = Instantiate(body.sharedMesh);
            mesh.name = body.sharedMesh.name + "_dented";
            mesh.MarkDynamic();
            body.sharedMesh = mesh;
            verts = mesh.vertices;
            bodySize = Mathf.Max(0.5f, mesh.bounds.size.magnitude * body.transform.lossyScale.x);

            // 車漆顏色（碎片用）
            var r = body.GetComponent<Renderer>();
            if (r != null)
                foreach (var m in r.sharedMaterials)
                    if (m != null && m.name.Contains("_Paint"))
                    { paint = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color; break; }
        }
    }

    /// <summary>SimpleVehicle.OnCollisionEnter 呼叫：dv = 撞擊造成的速度變化（m/s）。</summary>
    public void Hit(Collision c, float dv)
    {
        if (dv < MinDvForEffects || c.contactCount == 0) return;
        if (Time.time - lastHitTime < 0.12f) return;   // 同一次撞擊會連續回報好幾次接觸
        lastHitTime = Time.time;

        var cp = c.GetContact(0);
        Vector3 point = cp.point;
        // 往車子裡面推的方向（接觸法線指向自己這台車）
        Vector3 dir = cp.normal;
        if (Vector3.Dot(dir, transform.position - point) < 0f) dir = -dir;
        lastPoint = point; lastDir = dir; hasLast = true; lastDv = dv;

        Dent(point, dir, Mathf.Min(MaxDent, dv * DentPerDv));
        Debris(point, -dir, paint, Mathf.Clamp(Mathf.RoundToInt(dv * 1.5f), 2, 10), 0.08f, 0.18f, dv);
    }

    /// <summary>SimpleVehicle 記下撞擊點（輕擦但相對速度大時，Hit 可能沒記到）。</summary>
    public void Note(Vector3 point, float speed)
    {
        if (hasLast && Time.time - lastHitTime < 0.2f) return;
        Vector3 dir = transform.position - point; dir.y = 0f;
        lastPoint = point; lastDir = dir.sqrMagnitude > 1e-4f ? dir.normalized : transform.right; hasLast = true;
        lastDv = Mathf.Max(lastDv, speed);
    }

    bool TwoWheel => car != null && car.TwoWheel;
    bool IsBicycle => car != null && car.spec.kind == VehicleKind.Bicycle;

    /// <summary>SimpleVehicle.Wreck 呼叫：報廢的大場面。</summary>
    public void OnWreck()
    {
        if (wrecked) return;
        wrecked = true;
        Vector3 point = hasLast ? lastPoint : transform.position + transform.forward * 0.5f;
        Vector3 outDir = hasLast ? -lastDir : transform.forward;
        float dv = hasLast ? lastDv : 6f;

        // 玻璃碎片
        Debris(point + Vector3.up * 0.6f, outDir + Vector3.up, new Color(0.7f, 0.9f, 1f, 1f), 12, 0.05f, 0.12f, dv, true);

        // 輪子飛出去：離撞擊點最近的 1～2 顆（兩輪車掉一顆）
        // 兩輪車很脆：一撞至少噴一顆輪子，大力兩顆都飛；車殼碎片多噴一些
        int drop = wheels.Count >= 4 ? (dv > 8f ? 2 : 1) : (dv > 6f ? 2 : 1);
        if (TwoWheel) Debris(point, outDir + Vector3.up, paint, 14, 0.08f, 0.22f, Mathf.Max(dv, 4f), true);
        wheels.Sort((a, b) => (a.position - point).sqrMagnitude.CompareTo((b.position - point).sqrMagnitude));
        for (int i = 0; i < drop && i < wheels.Count; i++) DetachWheel(wheels[i], outDir, dv);

        // 騎士被甩下車
        if (riderAvatar != null) ThrowAvatar(outDir, Mathf.Max(dv, TwoWheel ? 5f : 0f));
        else if (rider != null) Throw(rider, outDir, Mathf.Max(dv, TwoWheel ? 5f : 0f));

        // 冒煙、起火（腳踏車不冒黑煙、不起火）
        if (!IsBicycle) Smoke(dv > 9f);
    }

    // ───────── 凹陷 ─────────

    void Dent(Vector3 worldPoint, Vector3 worldDir, float depth)
    {
        if (mesh == null || depth <= 0.005f || dentTotal >= MaxTotalDent) return;
        depth = Mathf.Min(depth, MaxTotalDent - dentTotal);
        dentTotal += depth;

        var t = body.transform;
        Vector3 lp = t.InverseTransformPoint(worldPoint);
        Vector3 ld = t.InverseTransformDirection(worldDir).normalized;
        float scale = Mathf.Max(0.0001f, t.lossyScale.x);
        float radius = Mathf.Clamp(bodySize * 0.22f, 0.5f, 1.6f) / scale;
        float d = depth / scale;

        bool any = false;
        for (int i = 0; i < verts.Length; i++)
        {
            float dist = Vector3.Distance(verts[i], lp);
            if (dist > radius) continue;
            float k = 1f - dist / radius;
            k = k * k * (3f - 2f * k);                                    // 平滑落差
            float jitter = 0.75f + 0.5f * Mathf.PerlinNoise(verts[i].x * 7f, verts[i].z * 7f);   // 凹得不規則一點
            verts[i] += ld * (d * k * jitter);
            any = true;
        }
        if (!any) return;
        mesh.vertices = verts;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }

    // ───────── 碎片 ─────────

    static Material debrisMat;

    static Material DebrisMat()
    {
        if (debrisMat == null) debrisMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        return debrisMat;
    }

    void Debris(Vector3 point, Vector3 outDir, Color col, int count, float sizeMin, float sizeMax, float dv, bool scene = false)
    {
        var mpb = new MaterialPropertyBlock();
        mpb.SetColor("_BaseColor", col);
        Vector3 carVel = rb != null ? rb.linearVelocity : Vector3.zero;
        for (int i = 0; i < count; i++)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = "NpcDebris";
            g.layer = gameObject.layer;
            g.transform.position = point + Random.insideUnitSphere * 0.25f;
            g.transform.rotation = Random.rotation;
            g.transform.localScale = new Vector3(Random.Range(sizeMin, sizeMax), Random.Range(sizeMin, sizeMax) * 0.4f, Random.Range(sizeMin, sizeMax));
            var r = g.GetComponent<Renderer>();
            r.sharedMaterial = DebrisMat();
            r.SetPropertyBlock(mpb);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var body = g.AddComponent<Rigidbody>();
            body.mass = 0.2f;
            Vector3 v = (outDir.normalized + Random.insideUnitSphere * 0.7f + Vector3.up * 0.6f).normalized * Random.Range(2f, 2f + dv * 0.8f);
            body.linearVelocity = carVel * 0.5f + v;
            body.angularVelocity = Random.insideUnitSphere * 15f;
            Destroy(g, Life(DebrisLife + Random.value * 2f, scene));
            Track(g);
        }
    }

    void DetachWheel(Transform w, Vector3 outDir, float dv)
    {
        if (w == null) return;
        Vector3 vel = rb != null ? rb.linearVelocity : Vector3.zero;
        w.SetParent(null, true);
        var mf = w.GetComponent<MeshFilter>();
        float radius = 0.3f;
        if (mf != null && mf.sharedMesh != null)
        {
            Vector3 e = Vector3.Scale(mf.sharedMesh.bounds.extents, w.lossyScale);
            radius = Mathf.Max(0.12f, Mathf.Max(e.y, e.z));
        }
        var col = w.gameObject.AddComponent<SphereCollider>();
        col.radius = radius / Mathf.Max(0.0001f, w.lossyScale.x);
        if (mf != null && mf.sharedMesh != null) col.center = mf.sharedMesh.bounds.center;
        var body = w.gameObject.AddComponent<Rigidbody>();
        body.mass = 15f;
        // 從車子側邊彈出去
        Vector3 side = Vector3.Dot(w.position - transform.position, transform.right) >= 0f ? transform.right : -transform.right;
        body.linearVelocity = vel + (side + outDir.normalized * 0.5f + Vector3.up * 0.8f).normalized * Random.Range(3f, 3f + dv * 0.5f);
        body.angularVelocity = transform.right * Random.Range(-25f, 25f) + Random.insideUnitSphere * 5f;
        Destroy(w.gameObject, Life(DebrisLife + 4f, true));
    }

    // 3D 騎士：跟膠囊一樣的飛法，只是整個人變 ragdoll
    void ThrowAvatar(Vector3 outDir, float dv)
    {
        var pa = riderAvatar; riderAvatar = null;
        if (pa == null || pa.IsRagdoll) return;
        Vector3 vel = rb != null ? rb.linearVelocity : Vector3.zero;
        Vector3 v = vel * 1.05f + transform.forward * 1.5f + (outDir.normalized + Vector3.up * 1.6f).normalized * Random.Range(3f, 3f + dv * 0.45f);
        pa.Ragdoll(v, transform.right * Random.Range(6f, 10f) + Random.insideUnitSphere * 4f);
        var self = GetComponent<Collider>();
        if (self != null && pa.colliders != null) foreach (var c in pa.colliders) if (c != null) Physics.IgnoreCollision(c, self);   // 騎士不要卡在自己的車上
        Destroy(pa.gameObject, Life(DebrisLife + 6f, true));
    }

    void Throw(Transform t, Vector3 outDir, float dv)
    {
        Vector3 vel = rb != null ? rb.linearVelocity : Vector3.zero;
        t.SetParent(null, true);
        var col = t.gameObject.AddComponent<CapsuleCollider>();
        var self = GetComponent<Collider>();
        if (self != null) Physics.IgnoreCollision(col, self);   // 騎士不要卡在自己的車上
        var body = t.gameObject.AddComponent<Rigidbody>();
        body.mass = 60f;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        // 慣性往前飛＋被撞的方向＋往上拋（摔車那種翻滾）
        body.linearVelocity = vel * 1.05f + transform.forward * 1.5f + (outDir.normalized + Vector3.up * 1.6f).normalized * Random.Range(3f, 3f + dv * 0.45f);
        body.angularVelocity = transform.right * Random.Range(6f, 10f) + Random.insideUnitSphere * 4f;
        Destroy(t.gameObject, Life(DebrisLife + 6f, true));
    }

    // ───────── 煙、火 ─────────

    static Material smokeMat;

    void Smoke(bool fire)
    {
        if (smokeMat == null)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            smokeMat = new Material(sh);
            smokeMat.SetFloat("_Surface", 1f);   // Transparent
            smokeMat.SetFloat("_Blend", 0f);     // Alpha
            smokeMat.SetOverrideTag("RenderType", "Transparent");
            smokeMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            smokeMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            smokeMat.SetInt("_ZWrite", 0);
            smokeMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            smokeMat.renderQueue = 3000;
            smokeMat.mainTexture = SoftDot();
            if (smokeMat.HasProperty("_BaseMap")) smokeMat.SetTexture("_BaseMap", SoftDot());
        }
        Emitter("WreckSmoke", new Color(0.18f, 0.17f, 0.17f, 0.75f), new Color(0.45f, 0.45f, 0.45f, 0f), 18f, 1.0f, 3.2f, 2.2f, 3.5f, 1.4f);
        if (fire) Emitter("WreckFire", new Color(1f, 0.75f, 0.2f, 0.95f), new Color(0.9f, 0.2f, 0.05f, 0f), 30f, 0.35f, 0.9f, 0.5f, 0.9f, 2.2f);
    }

    void Emitter(string name, Color start, Color end, float rate, float sizeA, float sizeB, float lifeA, float lifeB, float rise)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, 0.6f, 0.4f);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 1f;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifeA, lifeB);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(sizeA, sizeA * 1.6f);
        main.startColor = start;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = -rise * 0.1f;
        main.maxParticles = 200;
        var em = ps.emission; em.rateOverTime = rate;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.3f;
        var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f); vel.y = new ParticleSystem.MinMaxCurve(rise * 0.6f, rise); vel.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
        var size = ps.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, sizeB / sizeA));
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(start, 0f), new GradientColorKey(end, 1f) },
                  new[] { new GradientAlphaKey(start.a, 0f), new GradientAlphaKey(start.a * 0.6f, 0.5f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = smokeMat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        ps.Play();
    }

    static Texture2D softDot;

    static Texture2D SoftDot()
    {
        if (softDot != null) return softDot;
        const int N = 32;
        softDot = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(N / 2f, N / 2f)) / (N / 2f);
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(1f - d) * Mathf.Clamp01(1f - d) * 255f);
                px[y * N + x] = new Color32(255, 255, 255, a);
            }
        softDot.SetPixels32(px);
        softDot.Apply();
        return softDot;
    }
}
