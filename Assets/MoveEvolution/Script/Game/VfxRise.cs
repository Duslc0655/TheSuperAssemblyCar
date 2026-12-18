using UnityEngine;

/// <summary>
/// 特效用：物件從原本的位置慢慢往上升（越升越慢），可以順便變大。
/// 蘑菇雲的「蘑菇頭」掛這個：火球序列圖一邊播一邊往上衝，後面留下的黑煙就是蘑菇柄。
/// </summary>
public class VfxRise : MonoBehaviour
{
    [Tooltip("升多高（公尺）")] public float height = 18f;
    [Tooltip("幾秒升到頂")] public float riseTime = 3.5f;
    [Tooltip("升到頂時放大幾倍")] public float endScale = 1.6f;
    [Tooltip("幾秒後把整個特效刪掉（0 = 不刪）")] public float destroyAfter = 0f;

    Vector3 startLocal, startScale;
    float t;

    void OnEnable()
    {
        startLocal = transform.localPosition;
        startScale = transform.localScale;
        t = 0f;
    }

    void Update()
    {
        t += Time.deltaTime;
        float k = Mathf.Clamp01(t / Mathf.Max(0.01f, riseTime));
        float e = 1f - (1f - k) * (1f - k) * (1f - k);   // 一開始衝很快，越上面越慢
        transform.localPosition = startLocal + Vector3.up * height * e;
        transform.localScale = startScale * Mathf.Lerp(1f, endScale, e);
        if (destroyAfter > 0f && t >= destroyAfter) Destroy(transform.root.gameObject);
    }
}
