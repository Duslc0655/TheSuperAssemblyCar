using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 車廠放零件的進場動畫（只有玩家親手放的那一塊才播；讀存檔、基礎款、上一步不播）：
///   1. 從上面掉下來（DropCells 格高），同時從小變大（easeOutBack，最後稍微撐大再回來）
///   2. 落地時壓扁一下再彈回（像果凍）
///   3. 落地那一刻底下噴一圈灰白色的灰塵＋幾顆亮亮的小星星
/// 只動「零件底下的子物件」（外觀、車殼、貼紙），零件本身的位置、碰撞都不動，
/// 所以動畫播到一半又放別的零件（車殼重畫）也不會壞。播完自己拿掉。
/// </summary>
public class BuildPop : MonoBehaviour
{
    public const float Dur = 0.32f;        // 掉下來＋變大花幾秒
    public const float SquashDur = 0.16f;  // 落地壓扁彈回花幾秒
    public const float DropCells = 1.6f;   // 從幾格高掉下來（照零件高度算）
    public const float StartScale = 0.35f; // 一開始多小

    float t, height, cell;
    Vector3 size;
    bool landed;
    readonly Dictionary<Transform, Vector3> restPos = new Dictionary<Transform, Vector3>();
    readonly Dictionary<Transform, Vector3> restScale = new Dictionary<Transform, Vector3>();

    public static void Play(GameObject block, float cellSize)
    {
        if (block == null) return;
        var old = block.GetComponent<BuildPop>();
        if (old != null) { old.Restore(); Destroy(old); }
        var p = block.AddComponent<BuildPop>();
        var bi = block.GetComponent<BlockInfo>();
        p.cell = cellSize;
        p.size = bi != null ? new Vector3(bi.size.x, bi.size.y, bi.size.z) * cellSize : Vector3.one * cellSize;
        p.height = DropCells * Mathf.Max(cellSize, p.size.y);
        p.Step();   // 第一格就先縮小、拉到上面，不會先閃一下完整的
    }

    void LateUpdate()
    {
        t += Time.unscaledDeltaTime;
        Step();
        if (t >= Dur + SquashDur) { Restore(); Destroy(this); }
    }

    void Step()
    {
        float k = Mathf.Clamp01(t / Dur);
        // 掉下來：加速往下（像真的掉），最後一刻落地
        float drop = (1f - k * k) * height;
        float s = Mathf.LerpUnclamped(StartScale, 1f, EaseOutBack(k));
        Vector3 sc = new Vector3(s, s, s);

        // 落地：壓扁（變矮變寬）再彈回
        if (t >= Dur)
        {
            if (!landed) { landed = true; Dust(); }
            float q = Mathf.Clamp01((t - Dur) / SquashDur);
            float sq = Mathf.Sin(q * Mathf.PI) * (1f - q * 0.5f);
            sc = new Vector3(1f + 0.12f * sq, 1f - 0.18f * sq, 1f + 0.12f * sq);
            drop = 0f;
        }

        for (int i = 0; i < transform.childCount; i++)
        {
            var c = transform.GetChild(i);
            if (c == null || c.GetComponent<ParticleSystem>() != null) continue;
            if (!restPos.ContainsKey(c)) { restPos[c] = c.localPosition; restScale[c] = c.localScale; }   // 新長出來的（車殼重畫）也記
            c.localPosition = Vector3.Scale(restPos[c], sc) + Vector3.up * drop - Vector3.up * (1f - sc.y) * size.y * 0.5f;   // 壓扁時底部貼著地
            c.localScale = Vector3.Scale(restScale[c], sc);
        }
    }

    void Restore()
    {
        foreach (var kv in restPos) if (kv.Key != null) kv.Key.localPosition = kv.Value;
        foreach (var kv in restScale) if (kv.Key != null) kv.Key.localScale = kv.Value;
        restPos.Clear(); restScale.Clear();
    }

    static float EaseOutBack(float x)
    {
        const float c1 = 1.7f, c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }

    static Material fxMat;
    static Material FxMat { get { if (fxMat == null) fxMat = LevelFx.Unlit(Color.white); return fxMat; } }

    // 落地的灰塵圈＋小星星（世界座標，不跟著零件動）
    void Dust()
    {
        Vector3 bottom = transform.position - transform.up * size.y * 0.5f;
        float r = Mathf.Max(size.x, size.z) * 0.5f;

        var go = new GameObject("BuildDust");
        go.transform.position = bottom + Vector3.up * 0.02f;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.5f; main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.55f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(cell * 0.25f, cell * 0.5f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.92f, 0.9f, 0.86f, 0.8f), new Color(0.75f, 0.73f, 0.7f, 0.6f));
        main.gravityModifier = -0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.useUnscaledTime = true;
        main.stopAction = ParticleSystemStopAction.Destroy;
        var em = ps.emission; em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Clamp(Mathf.RoundToInt(10 + r * 12), 10, 28)) });
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = r; sh.radiusThickness = 0.1f;
        sh.rotation = new Vector3(-90f, 0f, 0f);   // 平躺，往外噴
        var vel = ps.limitVelocityOverLifetime; vel.enabled = true; vel.limit = 0.4f; vel.dampen = 0.25f;
        var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.4f));
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var pr = go.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = FxMat;
        pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ps.Play();

        // 小星星：往上彈幾顆亮黃的
        var sgo = new GameObject("BuildSparkle");
        sgo.transform.position = transform.position + transform.up * size.y * 0.3f;
        var sp = sgo.AddComponent<ParticleSystem>();
        sp.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var sm = sp.main;
        sm.duration = 0.4f; sm.loop = false;
        sm.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.5f);
        sm.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3.2f);
        sm.startSize = new ParticleSystem.MinMaxCurve(cell * 0.08f, cell * 0.16f);
        sm.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.95f, 0.6f), new Color(1f, 1f, 1f));
        sm.gravityModifier = 0.6f;
        sm.simulationSpace = ParticleSystemSimulationSpace.World;
        sm.useUnscaledTime = true;
        sm.stopAction = ParticleSystemStopAction.Destroy;
        var sem = sp.emission; sem.rateOverTime = 0f;
        sem.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)6) });
        var ssh = sp.shape; ssh.shapeType = ParticleSystemShapeType.Hemisphere; ssh.radius = r * 0.6f;
        ssh.rotation = new Vector3(-90f, 0f, 0f);
        var scol = sp.colorOverLifetime; scol.enabled = true; scol.color = g;
        var spr = sgo.GetComponent<ParticleSystemRenderer>();
        spr.sharedMaterial = FxMat;
        spr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        sp.Play();
    }
}
