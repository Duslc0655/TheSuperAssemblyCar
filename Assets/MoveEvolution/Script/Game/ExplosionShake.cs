using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 爆炸震動畫面：ExplosionShake.Small(位置) 給一顆瓦斯桶、ExplosionShake.Big(位置) 給卡車大爆炸（蘑菇雲＋衝擊波）。
/// 每一下震動各自獨立（自己的大小、頻率、消退速度），全部加起來：
///   小（瓦斯桶）：轉 0.5°、每秒抖 12 下、0.35 秒消退；小震動加總最多到 1.2°（連環爆不會一直疊上去）
///   大（蘑菇雲）：轉 5°、每秒抖 30 下的猛震＋每秒 6 下的低沉搖晃（2.5°），約 3 秒慢慢收掉
/// → 小震、小震、小震……哇，大震，然後慢慢停。
/// 離爆炸越遠越小：× 1 / (1 + 距離 / 25 m)。時間用真實時間（慢動作時一樣震）。
/// 在所有人都算完鏡頭之後才加上晃動，畫完這一格馬上拿掉，不會影響追車鏡頭、失敗運鏡下一格的計算。
/// 第一次呼叫時自動掛到主攝影機上。
/// </summary>
[DefaultExecutionOrder(10000)]
public class ExplosionShake : MonoBehaviour
{
    class Shake
    {
        public float deg, meters, freq, life, age, seed;
        public bool small;
    }

    static readonly List<Shake> shakes = new List<Shake>();
    const float SmallCapDeg = 1.2f;   // 所有小震動加起來最多轉幾度

    /// <summary>一顆瓦斯桶：小、慢一點、很快就停。</summary>
    public static void Small(Vector3 at, float size = 1f)
    {
        Add(at, 0.5f * size, 0.04f * size, 12f, 0.35f, true);
    }

    /// <summary>卡車大爆炸（蘑菇雲、衝擊波）：猛烈的快震＋低沉的大搖晃，約 3 秒收掉。</summary>
    public static void Big(Vector3 at)
    {
        Add(at, 5f, 0.35f, 30f, 1.6f, false);    // 爆開那一下：又大又快
        Add(at, 2.5f, 0.25f, 6f, 3.2f, false);   // 衝擊波過去後的低沉搖晃
    }

    /// <summary>自訂：deg 最多轉幾度、meters 最多移幾公尺、freq 每秒抖幾下、life 幾秒消退。</summary>
    public static void Add(Vector3 at, float deg, float meters, float freq, float life, bool small = false)
    {
        var cam = Camera.main;
        if (cam == null) return;
        float fall = 1f / (1f + Vector3.Distance(cam.transform.position, at) / 25f);
        shakes.Add(new Shake { deg = deg * fall, meters = meters * fall, freq = freq, life = Mathf.Max(0.05f, life), seed = Random.value * 100f, small = small });
        if (cam.GetComponent<ExplosionShake>() == null) cam.gameObject.AddComponent<ExplosionShake>();
    }

    Quaternion appliedRot = Quaternion.identity;
    Vector3 appliedPos;
    bool applied;
    Camera cam;

    void OnEnable()
    {
        cam = GetComponent<Camera>();
        RenderPipelineManager.endCameraRendering += Restore;
    }

    void OnDisable()
    {
        RenderPipelineManager.endCameraRendering -= Restore;
        Undo();
    }

    void OnDestroy() { shakes.Clear(); }

    void LateUpdate()
    {
        Undo();
        if (shakes.Count == 0) return;
        float dt = Time.unscaledDeltaTime, now = Time.unscaledTime;
        Vector3 smallRot = Vector3.zero, bigRot = Vector3.zero, pos = Vector3.zero;
        for (int i = shakes.Count - 1; i >= 0; i--)
        {
            var s = shakes[i];
            s.age += dt;
            float k = 1f - s.age / s.life;
            if (k <= 0f) { shakes.RemoveAt(i); continue; }
            k *= k;   // 一開始最大，慢慢收掉
            float t = now * s.freq + s.seed;
            Vector3 r = new Vector3(N(t, 0.3f), N(1.7f, t), N(t, t) * 0.5f) * s.deg * k;
            if (s.small) smallRot += r; else bigRot += r;
            pos += new Vector3(N(t + 5f, 2.1f), N(3.3f, t + 5f), 0f) * s.meters * k;
        }
        smallRot = Vector3.ClampMagnitude(smallRot, SmallCapDeg);   // 連環爆：小震動疊再多也不會變成大震動
        appliedRot = Quaternion.Euler(smallRot + bigRot);
        appliedPos = transform.rotation * pos;
        transform.rotation = transform.rotation * appliedRot;
        transform.position += appliedPos;
        applied = true;
    }

    static float N(float x, float y) { return Mathf.PerlinNoise(x, y) * 2f - 1f; }

    void Restore(ScriptableRenderContext ctx, Camera c)
    {
        if (c == cam) Undo();
    }

    void Undo()
    {
        if (!applied) return;
        transform.position -= appliedPos;
        transform.rotation = transform.rotation * Quaternion.Inverse(appliedRot);
        applied = false;
    }
}
