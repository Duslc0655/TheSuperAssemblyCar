using UnityEngine;

/// <summary>
/// 黑閃實驗室：一直重播黑閃（閃電＋噴濺粒子），方便在 Inspector 調 BlackFlashFx / BlackFlashSparks 的數值。
/// 左上角：放黑閃、自動重播、白底（像打擊幀）、只看閃電 / 只看粒子、播放速度、停止時保留數值。
/// 「停止時保留數值」打勾時，按停止那一刻會把 Play 中調的數值寫回場景並存檔（BlackFlashLabKeeper 處理）。
/// </summary>
public class BlackFlashLab : MonoBehaviour
{
    public BlackFlashFx fx;
    public BlackFlashSparks sparks;
    [Tooltip("打擊點（拳頭）")] public Transform fist;
    [Tooltip("出拳方向（世界座標）")] public Vector3 punchDir = Vector3.forward;
    public bool autoRepeat = true;
    public float repeatEvery = 1.6f;
    [Range(0.02f, 1f)] public float speed = 1f;
    public Camera cam;
    public Color nightBg = new Color(0.05f, 0.06f, 0.09f);
    [Tooltip("按停止時把 Play 中調的數值留下來")] public bool keepOnStop = true;

    /// <summary>Play 中的數值暫存檔（Editor 退出 Play 時讀它寫回場景）。</summary>
    public static string PendingPath => System.IO.Path.Combine(Application.dataPath, "../Temp/BlackFlashLab_pending.json");

    float t;
    bool whiteBg, showBolts = true, showSparks = true;

    void Start()
    {
        if (fx == null) fx = GetComponent<BlackFlashFx>();
        if (sparks == null) sparks = GetComponent<BlackFlashSparks>();
        if (cam == null) cam = Camera.main;
        Fire();
    }

    void Update()
    {
        if (fx != null) fx.timeScale = speed;
        if (sparks != null) sparks.timeScale = speed;
        if (autoRepeat)
        {
            t += Time.unscaledDeltaTime * speed;
            float maxLife = Mathf.Max(fx != null ? fx.life : 0f, sparks != null ? sparks.lifetime.y : 0f);
            if (t >= Mathf.Max(repeatEvery, maxLife * 0.5f)) Fire();
        }
        if (cam != null) cam.backgroundColor = whiteBg ? Color.white : nightBg;
    }

    public void Fire()
    {
        t = 0f;
        Vector3 o = fist != null ? fist.position : transform.position;
        if (fx != null && showBolts) fx.Play(o, punchDir);
        if (sparks != null && showSparks) sparks.Play(o, punchDir);
    }

    void OnGUI()
    {
        GUILayout.BeginArea(new Rect(10, 10, 250, 230), GUI.skin.box);
        if (GUILayout.Button("放黑閃", GUILayout.Height(32))) Fire();
        autoRepeat = GUILayout.Toggle(autoRepeat, " 自動重播");
        whiteBg = GUILayout.Toggle(whiteBg, " 白底（像打擊幀）");
        showBolts = GUILayout.Toggle(showBolts, " 閃電");
        showSparks = GUILayout.Toggle(showSparks, " 噴濺粒子");
        GUILayout.Label($"播放速度 {speed:0.00}x");
        speed = GUILayout.HorizontalSlider(speed, 0.02f, 1f);
        keepOnStop = GUILayout.Toggle(keepOnStop, " 停止時保留數值");
        GUILayout.EndArea();
    }

    void OnDisable()
    {
#if UNITY_EDITOR
        if (!keepOnStop || !Application.isPlaying) return;
        try
        {
            var json = (fx != null ? JsonUtility.ToJson(fx) : "") + "\n" + (sparks != null ? JsonUtility.ToJson(sparks) : "");
            System.IO.File.WriteAllText(PendingPath, json);
        }
        catch (System.Exception e) { Debug.LogWarning("[黑閃實驗室] 數值暫存失敗：" + e.Message); }
#endif
    }
}
