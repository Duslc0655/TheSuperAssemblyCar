using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 撞擊時的鏡頭震動。不用擺在場景裡，遊戲一開始就自動接上車子的撞擊事件。
/// 只有「真的撞壞了」才震，一般碰撞、壓路緣、急煞都不震：
///   1. 撞到零件斷掉：跟 VehicleDriver.ReportImpact 同一個規則（單一方塊受到的衝量 > 方塊耐受 × strengthMultiplier）。
///      超過耐受越多震越大。
///   2. 人或貨物被撞飛出去（乘客甩出、貨物飛出、翻車）：只有在失敗前 impactWindow 秒內車子真的撞到東西才震；
///      單純急煞、急轉把人甩出去不算衝擊，不震。
/// 實際晃動 = 震動量²（小的輕抖、大的很猛），每秒衰減；離鏡頭越遠的撞擊越弱。
/// 只在畫面渲染時把晃動加上去、渲染完就還原，不會干擾追車鏡頭或失敗運鏡本身的計算。
/// </summary>
[DisallowMultipleComponent]
public class CameraShake : MonoBehaviour
{
    public static bool Enabled = true;

    [Header("零件斷掉")]
    public float breakBase = 0.45f;      // 剛好超過耐受就有的震動量
    public float breakPerOver = 0.35f;   // 每多超過耐受 1 倍再加多少（例如衝量是耐受的 2 倍 → 0.45 + 0.35）

    [Header("人／貨物被撞飛")]
    public float ejectTrauma = 0.7f;
    public float impactWindow = 0.4f;    // 失敗前這麼多秒（遊戲時間）內有撞到東西，才算「被撞飛」
    public float impactMinDeltaV = 2f;   // 這一撞讓車塊速度瞬間變化超過多少（m/s）才算「撞到東西」

    [Header("距離")]
    public float nearDistance = 10f;     // 這距離內全額
    public float farDistance = 40f;      // 超過這距離就不震

    [Header("晃動")]
    public float decayPerSecond = 1.5f;                   // 震動量每秒掉多少（1 = 滿格震 0.67 秒）
    public float frequency = 22f;                         // 晃動頻率
    public Vector3 maxAngles = new Vector3(3f, 2f, 4f);   // 上下、左右、翻滾（度）
    public float maxOffset = 0.12f;                       // 位置晃動（公尺）

    public float Trauma { get; private set; }

    Camera cam;
    float seed, noiseTime;
    bool applied;
    Vector3 savedPos;
    Quaternion savedRot;

    // 最近一次「撞到東西」（給被撞飛的判斷用）
    VehicleDriver lastHitCar;
    float lastHitTime = -100f;
    Vector3 lastHitPoint;

    // 關卡（看有沒有人被撞飛）
    LevelRunner level;
    float nextLevelSearch;
    bool ejectHandled;

    // ───────── 自動接上撞擊事件 ─────────

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Hook()
    {
        VehicleChunk.Impact -= OnImpact;
        VehicleChunk.Impact += OnImpact;
    }

    static CameraShake Get()
    {
        var main = Camera.main;
        if (main == null) return null;
        var shake = main.GetComponent<CameraShake>();
        if (shake == null) shake = main.gameObject.AddComponent<CameraShake>();
        return shake;
    }

    static void OnImpact(VehicleChunk chunk, Collision c)
    {
        if (!Enabled || chunk == null || c == null || chunk.driver == null) return;
        var shake = Get();
        if (shake != null) shake.HandleImpact(chunk, c);
    }

    void HandleImpact(VehicleChunk chunk, Collision c)
    {
        var driver = chunk.driver;

        // 記下「有撞到東西」（被撞飛的判斷用）
        float mass = chunk.rb != null ? Mathf.Max(chunk.rb.mass, 0.1f) : 1f;
        if (c.impulse.magnitude / mass > impactMinDeltaV)
        {
            lastHitCar = driver;
            lastHitTime = Time.time;
            lastHitPoint = c.contactCount > 0 ? c.GetContact(0).point : chunk.transform.position;
        }

        // 零件會不會斷：跟 VehicleDriver.ReportImpact 一樣，每個方塊把這次碰撞的衝量加總，跟耐受比
        float worst = 0f;
        Vector3 at = chunk.transform.position;
        for (int i = 0; i < c.contactCount; i++)
        {
            ContactPoint cp = c.GetContact(i);
            var bi = cp.thisCollider != null ? cp.thisCollider.GetComponent<BlockInfo>() : null;
            if (bi == null || bi.broken || bi.def == null) continue;
            float sum = 0f;
            for (int j = 0; j < c.contactCount; j++)
            {
                ContactPoint o = c.GetContact(j);
                if (o.thisCollider == cp.thisCollider) sum += o.impulse.magnitude;
            }
            float limit = bi.def.strength * driver.strengthMultiplier;
            if (limit <= 0f || sum <= limit) continue;
            float ratio = sum / limit;
            if (ratio > worst) { worst = ratio; at = cp.point; }
        }
        if (worst > 1f) AddAt(breakBase + breakPerOver * (worst - 1f), at);
    }

    void AddAt(float amount, Vector3 at)
    {
        float dist = Vector3.Distance(transform.position, at);
        float att = 1f - Mathf.Clamp01((dist - nearDistance) / Mathf.Max(1f, farDistance - nearDistance));
        AddTrauma(amount * att);
    }

    /// <summary>直接加震動量（0–1），其他事件（爆炸之類）也可以叫。</summary>
    public void AddTrauma(float amount)
    {
        if (amount <= 0f) return;
        Trauma = Mathf.Clamp01(Trauma + amount);
    }

    // ───────── 每格 ─────────

    void Awake()
    {
        cam = GetComponent<Camera>();
        seed = Random.value * 100f;
    }

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += BeginRender;
        RenderPipelineManager.endCameraRendering += EndRender;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= BeginRender;
        RenderPipelineManager.endCameraRendering -= EndRender;
        Restore();
    }

    void Update()
    {
        CheckEjection();

        // 衰減用真實時間（慢動作時一樣會停下來）；晃動速度跟著慢動作變慢一點，看起來比較順
        float udt = Time.unscaledDeltaTime;
        Trauma = Mathf.Max(0f, Trauma - decayPerSecond * udt);
        noiseTime += udt * Mathf.Max(Time.timeScale, 0.35f);
    }

    // 委託失敗的那一刻：如果是人／貨物飛出去（或翻車把人甩出去），而且剛剛真的撞到東西 → 震
    void CheckEjection()
    {
        if (level == null)
        {
            ejectHandled = false;
            if (Time.unscaledTime < nextLevelSearch) return;
            nextLevelSearch = Time.unscaledTime + 1f;
            level = FindFirstObjectByType<LevelRunner>();
            if (level == null) return;
        }
        if (ejectHandled || !level.Finished) return;
        ejectHandled = true;
        if (!Enabled || level.Success) return;

        var r = level.FailReason;
        bool thrown = r == FailKind.PassengerEjected || r == FailKind.PassengerInjured || r == FailKind.CargoLost || r == FailKind.Flipped;
        bool byImpact = level.Car != null && lastHitCar == level.Car && Time.time - lastHitTime <= impactWindow;
        if (thrown && byImpact) AddAt(ejectTrauma, lastHitPoint);
    }

    void BeginRender(ScriptableRenderContext ctx, Camera c)
    {
        if (c != cam || applied || Trauma <= 0f) return;
        float s = Trauma * Trauma;
        float t = noiseTime * frequency;
        float nx = Noise(seed, t), ny = Noise(seed + 10f, t), nz = Noise(seed + 20f, t);
        float px = Noise(seed + 30f, t), py = Noise(seed + 40f, t);

        savedPos = transform.position;
        savedRot = transform.rotation;
        applied = true;
        transform.rotation = savedRot * Quaternion.Euler(maxAngles.x * s * nx, maxAngles.y * s * ny, maxAngles.z * s * nz);
        transform.position = savedPos + (transform.right * px + transform.up * py) * (maxOffset * s);
    }

    void EndRender(ScriptableRenderContext ctx, Camera c)
    {
        if (c == cam) Restore();
    }

    void Restore()
    {
        if (!applied) return;
        transform.SetPositionAndRotation(savedPos, savedRot);
        applied = false;
    }

    static float Noise(float s, float t) { return Mathf.PerlinNoise(s, t) * 2f - 1f; }
}
