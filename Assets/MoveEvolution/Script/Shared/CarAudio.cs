using UnityEngine;

/// <summary>
/// 玩家車子的聲音：引擎（跟著車速換檔、踩油門比較大聲）＋輪胎尖叫（甩尾、急煞）。
/// VehicleDriver 第一次 FixedUpdate 時自己加上；只有玩家在開（PlayerVehicleInput 開著）才會響。
/// 撞擊、零件撞斷的聲音在 VehicleDriver.ReportImpact／BreakBlock。
/// </summary>
public class CarAudio : MonoBehaviour
{
    VehicleDriver d;
    PlayerVehicleInput pin;
    AudioSource eng, skid;
    float rpm = 0.8f, engVol, skidVol;

    void Start()
    {
        d = GetComponent<VehicleDriver>();
        pin = GetComponent<PlayerVehicleInput>();
        eng = Sfx.Loop(gameObject, "engine_loop", 0f);
        skid = Sfx.Loop(gameObject, "skid_loop", 0f);
    }

    void Update()
    {
        if (d == null || eng == null) return;
        float ts = Time.timeScale;
        bool live = pin != null && pin.enabled && d.IsOperational && ts > 0.01f;
        float dt = Time.unscaledDeltaTime;

        // ── 引擎：假裝有 4 檔，每一檔轉速從低爬到高，換檔時掉下來 ──
        float top = Mathf.Max(20f, d.EstimatedMaxSpeedKmh);
        float sp = Mathf.Clamp01(d.CurrentSpeedKmh / top);
        float thr = Mathf.Abs(d.ThrottleInput);
        float g = Mathf.Min(sp * 4f, 3.999f);
        float inGear = g - Mathf.Floor(g);
        float target = 0.75f + Mathf.Floor(g) * 0.12f + inGear * 0.9f + thr * 0.2f;
        rpm = Mathf.Lerp(rpm, target, 1f - Mathf.Exp(-dt * 8f));
        engVol = Mathf.MoveTowards(engVol, live ? 0.22f + 0.3f * thr : 0f, dt * 1.5f);
        eng.volume = engVol * Sfx.Volume;
        eng.pitch = rpm * Mathf.Lerp(0.5f, 1f, Mathf.Clamp01(ts));   // 慢動作時引擎聲也變低沉

        // ── 輪胎：側滑太大或高速急煞 ──
        float want = 0f;
        var rb = d.MainBody;
        var tr = d.VehicleTransform;
        if (live && rb != null && tr != null)
        {
            Vector3 v = rb.linearVelocity;
            float lat = Mathf.Abs(Vector3.Dot(v, tr.right));
            float kmh = v.magnitude * 3.6f;
            if (kmh > 15f) want = Mathf.Clamp01((lat - 3f) / 6f) * 0.45f;
            if (d.BrakeInput && kmh > 30f) want = Mathf.Max(want, 0.3f);
        }
        skidVol = Mathf.MoveTowards(skidVol, want, dt * 2.5f);
        skid.volume = skidVol * Sfx.Volume;
        skid.pitch = Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(ts));
    }
}
