using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// OD 技能的車身閃光（致敬 Street Fighter 6 放 OD 技時角色整個亮黃一下）：
///   發 OD 波動拳的瞬間，整台車「亮黃 → 不見 → 亮黃 → 不見」閃兩下，然後恢復正常。
/// 做法（12-20 效能版）：不再幫每個零件多疊一層半透明材質（會讓 draw call 多一倍、還要臨時編譯 shader，電腦會卡），
///   改成用 CarTint 直接把每個零件的顏色往亮黃混（PropertyBlock，不換材質），做兩次脈衝；
///   同時車上掛一顆黃色點光源（不投影），照亮旁邊的路面。閃完把原本的顏色改回去。
/// 用法：CarODFlash.Play(車子的任一元件)。在 Hadouken.Fire 發 OD 的時候自動呼叫。
/// 時間軸（秒）：第 1 下 0 ~ 0.10、空檔 0.10 ~ 0.17（完全沒顏色）、第 2 下 0.17 ~ 0.27，總長約 0.27 秒。
///   每一下：0.015 秒衝到最亮 → 撐 0.035 秒 → 0.05 秒淡掉。
/// </summary>
public class CarODFlash : MonoBehaviour
{
    static readonly float[] PulseStart = { 0f, 0.17f };
    const float Attack = 0.015f, Hold = 0.035f, Decay = 0.05f;
    const float PeakAlpha = 0.8f;          // 最亮時黃色蓋住車身的程度（1 = 完全變成純黃）
    const float LightIntensity = 6f;
    const float LightRange = 9f;
    static readonly Color Yellow = new Color(1f, 0.86f, 0.15f, 1f);

    readonly CarTint tint = new CarTint();
    Light lamp;
    float t;
    bool active;

    static float TotalTime => PulseStart[PulseStart.Length - 1] + Attack + Hold + Decay;

    public static void Play(Component car)
    {
        if (car == null) return;
        var f = car.GetComponent<CarODFlash>();
        if (f == null) f = car.gameObject.AddComponent<CarODFlash>();
        f.Begin();
    }

    void Begin()
    {
        Restore();   // 上一次還沒閃完又發一次：先還原再重來
        tint.Begin(transform);

        Bounds b = new Bounds(transform.position, Vector3.zero);
        bool first = true;
        foreach (var r in GetComponentsInChildren<MeshRenderer>())
        {
            if (!r.enabled) continue;
            if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
        }

        var lg = new GameObject("ODFlashLight");
        lg.transform.SetParent(transform, false);
        lg.transform.position = b.center + Vector3.up * 0.5f;
        lamp = lg.AddComponent<Light>();
        lamp.type = LightType.Point;
        lamp.color = Yellow;
        lamp.range = LightRange;
        lamp.shadows = LightShadows.None;

        t = 0f;
        active = true;
        Apply(Envelope(0f));
    }

    void Update()
    {
        if (!active) return;
        t += Time.deltaTime;
        if (t >= TotalTime) { Restore(); return; }
        Apply(Envelope(t));
    }

    // 兩下脈衝，中間是 0
    static float Envelope(float time)
    {
        float v = 0f;
        foreach (float s in PulseStart)
        {
            float x = time - s;
            if (x < 0f) continue;
            float k;
            if (x < Attack) k = x / Attack;
            else if (x < Attack + Hold) k = 1f;
            else if (x < Attack + Hold + Decay) k = 1f - (x - Attack - Hold) / Decay;
            else k = 0f;
            v = Mathf.Max(v, k);
        }
        return v;
    }

    void Apply(float k)
    {
        tint.Set(Yellow, PeakAlpha * k);
        if (lamp != null) lamp.intensity = LightIntensity * k;
    }

    void Restore()
    {
        tint.End();
        if (lamp != null) Destroy(lamp.gameObject);
        lamp = null;
        active = false;
    }

    void OnDisable() => Restore();

    void OnDestroy() => Restore();
}
