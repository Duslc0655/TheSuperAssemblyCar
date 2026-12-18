using UnityEngine;

/// <summary>一次性的特效：幾秒後整個刪掉；有燈的話，燈在 flashTime 秒內暗掉（爆炸的閃光）。</summary>
public class VfxAutoDestroy : MonoBehaviour
{
    public float life = 8f;
    public Light flash;
    public float flashTime = 0.4f;
    float t, flash0;

    void OnEnable()
    {
        t = 0f;
        if (flash != null) flash0 = flash.intensity;
    }

    void Update()
    {
        t += Time.deltaTime;
        if (flash != null)
        {
            float k = Mathf.Clamp01(1f - t / Mathf.Max(0.01f, flashTime));
            flash.intensity = flash0 * k * k;
        }
        if (life > 0f && t >= life) Destroy(gameObject);
    }
}
