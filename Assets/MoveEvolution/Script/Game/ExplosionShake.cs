using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 爆炸震動畫面：只要有爆炸就呼叫 ExplosionShake.Add(力道, 爆炸位置)，離鏡頭越近震越大。
///   力道 ÷ (1 + 距離 / 25 m)，可以疊加（連環爆會越震越大），最多 4；每秒（真實時間）消退 1.6。
///   震的方式：鏡頭轉一點點（最多約 1.6° × 力道）＋位置抖一點點，用 Perlin 雜訊，像手持攝影機被震到。
/// 不管鏡頭是誰在控制（追車鏡頭、失敗運鏡 Cinemachine、原地不動模式）都有效：
///   在所有人都算完鏡頭之後（執行順序 10000 的 LateUpdate）才加上晃動，畫完這一格馬上拿掉，
///   所以不會影響其他程式下一格算鏡頭（不會越晃越歪）。
/// 第一次 Add 時自動掛到主攝影機上，不用手動加。
/// </summary>
[DefaultExecutionOrder(10000)]
public class ExplosionShake : MonoBehaviour
{
    static float trauma;
    const float MaxTrauma = 4f;
    const float DecayPerSec = 1.6f;
    const float RotDeg = 1.6f;      // 力道 1 時最多轉幾度
    const float PosMeters = 0.12f;  // 力道 1 時最多移幾公尺

    public static void Add(float amount, Vector3 at)
    {
        var cam = Camera.main;
        if (cam == null || amount <= 0f) return;
        float d = Vector3.Distance(cam.transform.position, at);
        trauma = Mathf.Min(MaxTrauma, trauma + amount / (1f + d / 25f));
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

    void LateUpdate()
    {
        Undo();   // 保險：上一格沒畫到（例如被關掉）也先拿掉
        if (trauma <= 0.001f) { trauma = 0f; return; }
        float s = Mathf.Min(trauma, 3f);
        float t = Time.unscaledTime * 22f;   // 慢動作時也照真實時間抖，才有震的感覺
        Vector3 e = new Vector3(N(t, 0.3f), N(1.7f, t), N(t, t) * 0.5f) * RotDeg * s;
        Vector3 off = new Vector3(N(t + 5f, 2.1f), N(3.3f, t + 5f), 0f) * PosMeters * s;
        appliedRot = Quaternion.Euler(e);
        appliedPos = transform.rotation * off;
        transform.rotation = transform.rotation * appliedRot;
        transform.position += appliedPos;
        applied = true;
        trauma = Mathf.Max(0f, trauma - Time.unscaledDeltaTime * DecayPerSec);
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
