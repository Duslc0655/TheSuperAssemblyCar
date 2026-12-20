using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 爆炸的衝擊波：從爆炸點往外擴散的一圈，擴到哪裡、那裡的東西就被轟飛。
///   ‧看得到的：一顆邊緣發亮的半透明圓殼（Shader SAC/ShockDome）往外變大、慢慢變淡（只有大爆炸才顯示）
///   ‧物理：每一格把半徑內「還沒被打到」的剛體往外＋往上推一次；離中心越遠越弱（(1 - 距離/最大半徑)^1.5）
///   ‧NPC 車：直接報廢（Wreck）再炸飛，並記成「玩家牽扯的車禍」（MarkPlayerHit），救護拖吊車會來收
///   ‧玩家的車碎片、乘客 ragdoll、還沒爆的瓦斯桶、卡車：一樣被推
/// 例：卡車大爆炸 半徑 45 m、每秒擴 40 m（約 1.1 秒擴完）、中心推力 22 m/s → 15 m 外的車約 12 m/s 飛出去。
/// </summary>
public class Shockwave : MonoBehaviour
{
    float maxRadius, speed, power, r;
    Vector3 center;
    readonly HashSet<Rigidbody> done = new HashSet<Rigidbody>();
    static readonly Collider[] buf = new Collider[512];
    Transform dome;
    Material domeMat;
    static Material domeShared;

    public static Shockwave Spawn(Vector3 center, float radius, float speed, float power, bool showDome)
    {
        var go = new GameObject("Shockwave");
        go.transform.position = center;
        var s = go.AddComponent<Shockwave>();
        s.center = center; s.maxRadius = radius; s.speed = speed; s.power = power;
        if (showDome) s.MakeDome();
        return s;
    }

    void MakeDome()
    {
        if (domeShared == null)
        {
            domeShared = Resources.Load<Material>("VFX/ShockDome_Mat");
            if (domeShared == null) { var sh = Shader.Find("SAC/ShockDome"); if (sh != null) domeShared = new Material(sh); }
        }
        if (domeShared == null) return;
        var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(g.GetComponent<Collider>());
        g.name = "ShockDome";
        g.transform.SetParent(transform, false);
        g.transform.localScale = Vector3.zero;
        domeMat = new Material(domeShared);
        g.GetComponent<Renderer>().sharedMaterial = domeMat;
        g.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        dome = g.transform;
    }

    void FixedUpdate()
    {
        r = Mathf.Min(maxRadius, r + speed * Time.fixedDeltaTime);
        int n = Physics.OverlapSphereNonAlloc(center, r, buf, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var rb = buf[i] != null ? buf[i].attachedRigidbody : null;
            if (rb == null || !done.Add(rb)) continue;
            var npc = rb.GetComponent<SimpleVehicle>();
            if (npc == null) npc = rb.GetComponentInParent<SimpleVehicle>();
            if (npc != null && !npc.Wrecked) { npc.MarkPlayerHit(); npc.Wreck(); }
            if (rb.isKinematic) continue;
            Vector3 d = rb.worldCenterOfMass - center;
            float dist = d.magnitude;
            d.y = 0f;
            Vector3 dir = d.sqrMagnitude > 0.01f ? d.normalized : Random.onUnitSphere;
            float k = Mathf.Pow(Mathf.Clamp01(1f - dist / maxRadius), 1.5f);
            Vector3 dv = (dir + Vector3.up * 0.55f).normalized * power * k;
            rb.AddForce(dv, ForceMode.VelocityChange);
            rb.AddTorque(Random.insideUnitSphere * power * 0.12f * k, ForceMode.VelocityChange);
        }
        if (r >= maxRadius && dome == null) Destroy(gameObject);
    }

    void Update()
    {
        if (dome == null) return;
        float k = Mathf.Clamp01(r / maxRadius);
        dome.localScale = Vector3.one * (r * 2f);
        domeMat.SetFloat("_Alpha", 0.7f * (1f - k) * (1f - k));
        if (k >= 1f) { Destroy(domeMat); Destroy(gameObject); }
    }
}

/// <summary>
/// 爆炸的總入口（GasBlast 用）：特效＋畫面震動＋衝擊波一次搞定。
///   Small：一顆瓦斯桶（Resources/VFX/VFX_Blast），小衝擊波（9 m）只推東西、不顯示圓殼
///   Mega ：整台卡車（Resources/VFX/VFX_Mushroom，蘑菇雲）＋閃白＋大震動＋大衝擊波（45 m，有發亮圓殼）
/// 找不到 Prefab 時退回舊的程式球球特效（GasFx）。
/// </summary>
public static class ExplosionFx
{
    static GameObject blastPrefab, mushroomPrefab;

    static GameObject Load(ref GameObject cache, string path)
    {
        if (cache == null) cache = Resources.Load<GameObject>(path);
        return cache;
    }

    public static void Small(Vector3 pos, float size = 1f)
    {
        var p = Load(ref blastPrefab, "VFX/VFX_Blast");
        if (p != null)
        {
            var g = Object.Instantiate(p, pos + Vector3.down * 0.4f, Quaternion.identity);
            g.transform.localScale = Vector3.one * size;
        }
        else GasFx.Boom(pos, size);
        Sfx.At("explosion", pos, Mathf.Clamp01(0.7f + 0.2f * size), 1f / Mathf.Max(0.6f, Mathf.Sqrt(size)), 0.1f, 0.08f);
        ExplosionShake.Small(pos, size);       // 小震動（連環爆疊再多也有上限）
        FailCinematic.Shake(0.12f * size);      // 失敗運鏡的手持晃動只加一點點
        Shockwave.Spawn(pos, 9f * size, 30f, 7f * size, false);
    }

    public static void Mega(Vector3 pos)
    {
        float gy = LevelFx.GroundY(pos, pos.y - 1.6f);
        Vector3 ground = new Vector3(pos.x, gy, pos.z);
        var p = Load(ref mushroomPrefab, "VFX/VFX_Mushroom");
        if (p != null) Object.Instantiate(p, ground, Quaternion.identity);
        else GasFx.Mega(pos);
        Sfx.Play("explosion_mega", 1f, 1f, 0f, 0.5f);   // 蘑菇雲：不管多遠都很大聲
        GasFx.ScreenFlash(0.85f, 0.6f);
        ExplosionShake.Big(pos);               // 大震動：猛震＋低沉搖晃，約 3 秒收掉
        FailCinematic.Shake(3f);
        Shockwave.Spawn(ground + Vector3.up * 0.8f, 45f, 40f, 22f, true);
    }
}
