using System;
using Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 失敗那一刻的電影運鏡：子彈時間＋Cinemachine 慢慢繞著車子轉、壓低成仰角、鏡頭微微手持晃動。
/// 世界照常在跑（物理、車流都只是變慢），運鏡結束後時間回到正常，鏡頭改成很慢的空拍繞圈。
///   時間（真實秒數）：0.2 s 降到 0.2 倍速 → 維持 2.6 s → 0.8 s 回到正常速度，總共約 3.6 s
///   Space / Enter / 左鍵：直接跳到回速段
/// 由 LevelHud 在失敗時加上；換場景（回車廠、R 重來）時會自動把時間速度還原。
/// </summary>
public class FailCinematic : MonoBehaviour
{
    [Header("時間（真實秒數）")]
    public float dropTime = 0.2f;      // 從正常速度掉到慢動作
    public float slowHold = 2.6f;      // 慢動作維持多久
    public float rampBack = 0.8f;      // 回到正常速度
    [Range(0.05f, 1f)] public float slowScale = 0.2f;

    [Header("鏡頭")]
    public float sweepDegrees = 70f;   // 慢動作期間繞車子轉幾度
    public float idleOrbitSpeed = 6f;  // 結束後空拍繞圈（度/秒）
    public float blendTime = 0.9f;     // 從原本的追車鏡頭切過來的過渡
    public float lowHeight = 0.6f;     // 最後壓到多低（越低越像仰拍）

    LevelRunner level;
    Action onDone;
    Camera cam;
    OrbitCamera orbit;
    CinemachineBrain brain;
    bool addedBrain;
    CinemachineVirtualCamera startCam, shotCam;
    CinemachineBasicMultiChannelPerlin noise;
    NoiseSettings noiseAsset;
    Transform focus;

    float baseFixed, t, yaw0, radius0, height0, fov0, side, curDist = -1f;
    int frames;
    bool done;
    Vector3 lastBody;

    float CineLength => dropTime + slowHold + rampBack;

    /// <summary>小孩反擊（黑閃）交棒用：鏡頭留在原地不移動、不繞圈，只轉頭看飛走的車身。</summary>
    public class StayPut
    {
        public float groundY;          // 地面高度：車身低於這裡就不看（避免看到地底）
        public Vector3 origin;         // 撞到的地方：車身離這裡太遠（飛出地圖）就不看
        public Behaviour brain;        // KidCounter 關掉的 Cinemachine Brain，結束時打開
        public float fov0;             // 原本的 FOV，結束時還原
    }
    /// <summary>KidCounter 在呼叫 FinishKidCounter 前設定，Play 時取走。</summary>
    public static StayPut PendingStay;
    /// <summary>瓦斯桶大爆炸（GasBlast 在 Finish 前設定）：鏡頭不跟車，往後上方拉成遠景看整個連環爆和蘑菇雲。</summary>
    public static Vector3? PendingWide;
    /// <summary>爆炸震動（GasFx 呼叫）：鏡頭晃得更大、更快，慢慢消退。</summary>
    public static float ShakeAmount;
    public static void Shake(float a) { ShakeAmount = Mathf.Max(ShakeAmount, a); }
    bool wide;
    Vector3 wideCenter;
    const float WideRadius = 30f, WideHeight = 11f;
    /// <summary>目前有沒有一個原地不動模式的運鏡在控制鏡頭。</summary>
    public static bool StayActive { get; private set; }
    StayPut stay;
    Vector3 stayPos, stayLook, stayPrev;
    float stayFov, stayStill, orbitYaw, orbitR, orbitH, orbitT, orbitDist = -1f;
    bool orbiting;
    public bool Playing => !done;

    /// <summary>開始運鏡。沒有車或沒有攝影機就直接結束（回傳 false），finished 一樣會被呼叫。</summary>
    public bool Play(LevelRunner lv, Action finished)
    {
        level = lv;
        onDone = finished;
        cam = Camera.main;
        var st = PendingStay;
        PendingStay = null;
        var wc = PendingWide;
        PendingWide = null;
        Transform body = lv != null && lv.Car != null ? lv.Car.VehicleTransform : null;
        if (cam == null || body == null)
        {
            done = true;
            onDone?.Invoke();
            return false;
        }

        baseFixed = Time.fixedDeltaTime;
        orbit = cam.GetComponent<OrbitCamera>();
        if (orbit != null) orbit.enabled = false;   // 鏡頭交給 Cinemachine

        lastBody = body.position;
        if (st != null)
        {
            // 原地不動模式：不用 Cinemachine，直接在 LateUpdate 轉鏡頭
            stay = st;
            StayActive = true;
            stayPos = cam.transform.position;
            stayFov = cam.fieldOfView;
            stayLook = stayPrev = body.position;
            SetTime(1f);   // 小孩反擊前面已經有慢動作了，這裡不再放慢
            var b = cam.GetComponent<CinemachineBrain>();
            if (b != null && b.enabled) { b.enabled = false; if (stay.brain == null) stay.brain = b; }
            return true;
        }
        focus = new GameObject("FailFocus").transform;
        if (wc.HasValue)
        {
            // 遠景模式：慢一點（0.35 倍）、久一點（4.2 秒），連環爆剛好在慢動作裡演完
            wide = true; wideCenter = wc.Value; lastBody = wideCenter;
            slowScale = 0.35f; slowHold = 4.2f; sweepDegrees = 25f;
        }
        focus.position = (wide ? wideCenter : body.position) + Vector3.up * 0.3f;

        // 從現在的追車鏡頭位置開始轉，切過去才不會跳
        Vector3 rel = cam.transform.position - focus.position;
        Vector3 flat = new Vector3(rel.x, 0f, rel.z);
        if (flat.sqrMagnitude < 0.01f) flat = -body.forward;
        yaw0 = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
        radius0 = Mathf.Clamp(flat.magnitude * 0.6f, 2.5f, 7f);
        height0 = Mathf.Clamp(rel.y * 0.4f, 0.8f, 2.5f);
        fov0 = cam.fieldOfView;
        side = UnityEngine.Random.value < 0.5f ? 1f : -1f;

        brain = cam.GetComponent<CinemachineBrain>();
        if (brain == null) { brain = cam.gameObject.AddComponent<CinemachineBrain>(); addedBrain = true; }
        brain.m_IgnoreTimeScale = true;   // 世界慢動作，鏡頭照真實時間在動
        brain.m_UpdateMethod = CinemachineBrain.UpdateMethod.LateUpdate;
        brain.m_BlendUpdateMethod = CinemachineBrain.BrainUpdateMethod.LateUpdate;
        brain.m_DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.EaseInOut, blendTime);
        brain.m_ShowDebugText = false;

        // 起點鏡頭：停在目前畫面的位置（Brain 第一格會直接切到它，畫面不變）
        startCam = NewVcam("CM_FailStart", 10);
        startCam.transform.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);

        // 運鏡鏡頭：位置由這支程式算，朝向交給 Composer 盯著車子（有阻尼，比較有攝影師的感覺）
        shotCam = NewVcam("CM_FailShot", 0);
        shotCam.LookAt = focus;
        var comp = shotCam.AddCinemachineComponent<CinemachineComposer>();
        comp.m_HorizontalDamping = 0.6f;
        comp.m_VerticalDamping = 0.6f;
        comp.m_LookaheadTime = 0f;
        comp.m_ScreenY = 0.55f;
        noiseAsset = HandheldNoise();
        noise = shotCam.AddCinemachineComponent<CinemachineBasicMultiChannelPerlin>();
        noise.m_NoiseProfile = noiseAsset;
        noise.m_AmplitudeGain = 0.5f;
        noise.m_FrequencyGain = 1f;
        PlaceShot(0f);
        return true;
    }

    CinemachineVirtualCamera NewVcam(string name, int priority)
    {
        var go = new GameObject(name);
        var v = go.AddComponent<CinemachineVirtualCamera>();
        v.m_Lens = LensSettings.FromCamera(cam);
        v.Priority = priority;
        return v;
    }

    // 手持攝影機的晃動（兩層：慢的大晃＋快的小抖）
    static NoiseSettings HandheldNoise()
    {
        var n = ScriptableObject.CreateInstance<NoiseSettings>();
        n.name = "FailHandheld";
        n.PositionNoise = new NoiseSettings.TransformNoiseParams[0];
        n.OrientationNoise = new[]
        {
            new NoiseSettings.TransformNoiseParams
            {
                X = new NoiseSettings.NoiseParams { Frequency = 0.35f, Amplitude = 0.9f },
                Y = new NoiseSettings.NoiseParams { Frequency = 0.28f, Amplitude = 0.7f },
                Z = new NoiseSettings.NoiseParams { Frequency = 0.20f, Amplitude = 0.4f },
            },
            new NoiseSettings.TransformNoiseParams
            {
                X = new NoiseSettings.NoiseParams { Frequency = 1.10f, Amplitude = 0.25f },
                Y = new NoiseSettings.NoiseParams { Frequency = 0.95f, Amplitude = 0.20f },
                Z = new NoiseSettings.NoiseParams { Frequency = 0.80f, Amplitude = 0.10f },
            },
        };
        return n;
    }

    void Update()
    {
        if (level == null || (shotCam == null && stay == null)) return;
        float dt = Time.unscaledDeltaTime;
        t += dt;
        frames++;
        // 第二格才把運鏡鏡頭的優先度拉高，Brain 才會從目前畫面平滑轉過去
        if (frames == 2 && shotCam != null) shotCam.Priority = 20;

        if (!done)
        {
            if (t > dropTime && t < dropTime + slowHold && SkipPressed()) t = dropTime + slowHold;

            float ts;
            if (stay != null) ts = 1f;
            else if (t < dropTime) ts = Mathf.Lerp(1f, slowScale, Smooth(t / dropTime));
            else if (t < dropTime + slowHold) ts = slowScale;
            else ts = Mathf.Lerp(slowScale, 1f, Smooth((t - dropTime - slowHold) / rampBack));
            SetTime(ts);
            if (t >= CineLength) End();
        }

        if (stay != null)
        {
            // 原地不動模式：只更新要看的點（車身），鏡頭在 LateUpdate 轉過去
            Transform sb = level.Car != null ? level.Car.VehicleTransform : null;
            bool ok = sb != null && !TowCargo.Is(sb) && sb.gameObject.activeInHierarchy && StayLookable(sb.position);
            if (ok)
            {
                stayLook = sb.position;
                float spd = dt > 0f ? (sb.position - stayPrev).magnitude / dt : 0f;
                stayStill = spd < 1f ? stayStill + dt : 0f;
                stayPrev = sb.position;
            }
            // 車子停下來了（或看不到了）→ 開始跟平常一樣慢慢繞圈（繞著撞到小孩的地方，不跟過去車子那邊）
            if (!orbiting && (!ok || stayStill > 0.4f)) StartOrbit();
            return;
        }

        // 盯著主車體（方塊撞斷時主車體會換，所以每格重抓；車子不見了就看最後的位置）
        Transform body = level.Car != null ? level.Car.VehicleTransform : null;
        // 車子被救護拖吊車載走以後，鏡頭留在原地繼續繞
        if (!wide && body != null && !TowCargo.Is(body) && body.gameObject.activeInHierarchy) lastBody = body.position;
        // 遠景：看的點慢慢往上抬，蘑菇雲升起來時還在畫面裡
        Vector3 lookAt = wide ? wideCenter + Vector3.up * (1f + 6f * Smooth((t - 1.2f) / 4f)) : lastBody + Vector3.up * 0.3f;
        focus.position = Vector3.Lerp(focus.position, lookAt, 1f - Mathf.Exp(-6f * dt));
        ShakeAmount *= Mathf.Exp(-2.5f * dt);

        PlaceShot(dt);
    }

    // 車身能不能看：不在地面以下、沒飛出地圖、沒貼到鏡頭上（否則維持上一個朝向，避免破圖）
    bool StayLookable(Vector3 p)
    {
        if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) || float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z)) return false;
        if (p.y < stay.groundY - 0.3f) return false;
        if ((p - stay.origin).sqrMagnitude > 80f * 80f) return false;
        if ((p - stayPos).sqrMagnitude < 1.5f * 1.5f) return false;
        return true;
    }

    void StartOrbit()
    {
        orbiting = true;
        orbitT = 0f;
        if (side == 0f) side = UnityEngine.Random.value < 0.5f ? 1f : -1f;   // 原地模式在 Play 裡提早 return，side 還沒設
        Vector3 rel = stayPos - stay.origin;
        orbitYaw = Mathf.Atan2(rel.x, rel.z) * Mathf.Rad2Deg;
        orbitR = Mathf.Max(new Vector2(rel.x, rel.z).magnitude, 2.5f);
        orbitH = Mathf.Max(rel.y, 0.6f);
    }

    void LateUpdate()
    {
        if (stay == null || cam == null) return;
        float dt = Time.unscaledDeltaTime;
        if (orbiting)
        {
            // 慢慢繞圈：速度在 1.5 秒內從 0 加到平常的空拍速度，鏡頭慢慢轉去看撞到的地方
            orbitT += dt;
            orbitYaw += side * idleOrbitSpeed * Mathf.Clamp01(orbitT / 1.5f) * dt;
            Vector3 center = stay.origin + Vector3.up * 0.5f;
            Vector3 want = stay.origin + Quaternion.Euler(0f, orbitYaw, 0f) * Vector3.forward * orbitR + Vector3.up * orbitH;
            Vector3 dv = want - center;
            float len = dv.magnitude;
            float allowed = len > 0.01f ? ClearDistance(center, dv / len, len) : len;   // 不要穿牆
            if (orbitDist < 0f) orbitDist = allowed;
            orbitDist = Mathf.Lerp(orbitDist, allowed, 1f - Mathf.Exp(-(allowed < orbitDist ? 20f : 3f) * dt));
            Vector3 pos = len > 0.01f ? center + dv / len * Mathf.Min(orbitDist, len) : want;
            cam.transform.position = pos;
            Quaternion lookC = Quaternion.LookRotation((center - pos).normalized, Vector3.up);
            cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, lookC, 1f - Mathf.Exp(-2.5f * dt));
            cam.fieldOfView = stayFov;
            return;
        }
        Vector3 dir = stayLook - stayPos;
        if (dir.sqrMagnitude > 1e-4f)
        {
            Quaternion want = Quaternion.LookRotation(dir.normalized, Vector3.up);
            cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, want, 1f - Mathf.Exp(-8f * dt));
        }
        cam.transform.position = stayPos;   // 位置釘死，不跟過去
        cam.fieldOfView = stayFov;
    }

    void PlaceShot(float dt)
    {
        float e = Smooth(Mathf.Clamp01(t / CineLength));
        float yaw = yaw0 + side * sweepDegrees * e;
        if (t > CineLength) yaw += side * idleOrbitSpeed * (t - CineLength);
        float ew = Smooth(Mathf.Clamp01((t - 0.1f) / 1.4f));   // 遠景：1.4 秒內往後上方拉開
        float r = wide ? Mathf.Lerp(radius0, WideRadius, ew) : Mathf.Lerp(radius0, radius0 * 0.8f, e);
        float h = wide ? Mathf.Lerp(height0, WideHeight, ew) : Mathf.Lerp(height0, lowHeight, e);

        Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        Vector3 from = focus.position;
        Vector3 want = from + dir * r + Vector3.up * h;

        // 不要穿牆：被建築物擋到就往車子拉近（拉近要快、退回去要慢，才不會一直跳）
        Vector3 d = want - from;
        float len = d.magnitude;
        float allowed = len > 0.01f ? ClearDistance(from, d / len, len) : len;
        if (curDist < 0f) curDist = allowed;
        float k = allowed < curDist ? 20f : 3f;
        curDist = dt > 0f ? Mathf.Lerp(curDist, allowed, 1f - Mathf.Exp(-k * dt)) : allowed;
        shotCam.transform.position = len > 0.01f ? from + d / len * Mathf.Min(curDist, len) : want;

        // 慢動作時鏡頭推近（FOV 變窄），回速後放鬆一點；晃動也跟著小一點
        bool slow = t < dropTime + slowHold;
        float fovTarget = wide ? fov0 * 1.1f : slow ? fov0 * 0.78f : fov0 * 0.9f;
        var lens = shotCam.m_Lens;
        lens.FieldOfView = dt > 0f ? Mathf.Lerp(lens.FieldOfView, fovTarget, 1f - Mathf.Exp(-3f * dt)) : lens.FieldOfView;
        shotCam.m_Lens = lens;
        if (noise != null)
        {
            noise.m_AmplitudeGain = (slow ? 0.5f : 0.3f) + ShakeAmount;
            noise.m_FrequencyGain = 1f + ShakeAmount * 4f;
        }
    }

    float ClearDistance(Vector3 from, Vector3 dir, float len)
    {
        float best = len;
        var hits = Physics.SphereCastAll(from, 0.25f, dir, len, ~0, QueryTriggerInteraction.Ignore);
        foreach (var hit in hits)
        {
            if (hit.collider == null || hit.distance <= 0f) continue;
            if (level.IsPlayerCar(hit.collider)) continue;   // 自己的車不算障礙
            if (hit.distance < best) best = hit.distance;
        }
        return best < len ? Mathf.Max(best - 0.2f, 1.2f) : len;
    }

    static bool SkipPressed()
    {
        return GameInput.SkipPressed;   // 空白、Enter、左鍵、手把 A
    }

    void SetTime(float ts)
    {
        Time.timeScale = ts;
        if (baseFixed > 0f) Time.fixedDeltaTime = baseFixed * ts;   // 物理步長跟著縮，慢動作才不會一格一格跳
    }

    void End()
    {
        done = true;
        SetTime(1f);
        onDone?.Invoke();
    }

    static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    void OnDestroy()
    {
        // 換場景（回車廠、R 重來）時一定要把時間還原
        ShakeAmount = 0f;
        PendingWide = null;
        Time.timeScale = 1f;
        if (baseFixed > 0f) Time.fixedDeltaTime = baseFixed;
        if (startCam != null) Destroy(startCam.gameObject);
        if (shotCam != null) Destroy(shotCam.gameObject);
        if (focus != null) Destroy(focus.gameObject);
        if (noiseAsset != null) Destroy(noiseAsset);
        if (addedBrain && brain != null) Destroy(brain);
        if (stay != null)
        {
            StayActive = false;
            if (stay.brain != null) stay.brain.enabled = true;
            if (cam != null && stay.fov0 > 1f) cam.fieldOfView = stay.fov0;
        }
        if (orbit != null) orbit.enabled = true;
    }
}
