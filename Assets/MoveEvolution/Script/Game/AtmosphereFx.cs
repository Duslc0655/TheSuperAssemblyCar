using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// 空氣感：讓遠的東西「看不那麼清楚」，畫面才不會每樣東西都一樣銳利、像模型擺在桌上。
///   1. 距離霧：越遠越淡、顏色往天空的藍灰靠（城市有委託天氣時用 CityWeather 自己的霧，這裡不蓋掉）
///   2. 景深（高斯）：FarStart 公尺以外開始慢慢糊，FarEnd 公尺糊到最大；近的車子、車廠裡的組裝畫面完全不受影響
///   3. 顏色：對比、飽和度稍微降一點，比較柔
///   4. 反鋸齒（SMAA）：邊緣不再一格一格的，墨線也比較不會閃
/// 自己掛在 sceneLoaded 上（城市、車廠），用一個優先度比較高的全域 Volume 疊在原本的設定上，不改場景檔和原本的 Profile。
/// 想調強弱：改下面的數字就好。
/// </summary>
public class AtmosphereFx : MonoBehaviour
{
    // ── 霧（沒有天氣系統的時候）：預設關掉，畫面比較明亮、像卡通 ──
    public const bool UseFog = false;
    public const float FogDensity = 0.0035f;                      // 指數平方霧：100 m 剩約 88%、200 m 剩約 61%、300 m 剩約 33%
    static readonly Color FogColor = new Color(0.64f, 0.71f, 0.80f);   // 淡淡的藍灰（找不到天空材質時才用；有天空就用天空地平線的顏色）

    // ── 天空：Customizable Skybox 的卡通漸層天空（Day1 複製到 Resources/Sky/TownSky，要換款式就換那個材質的顏色）──
    public const string SkyPath = "Sky/TownSky";
    /// <summary>晴天的基本天空（CityWeather 也用它當底，再照天氣改顏色）。</summary>
    public static Material TownSky => Resources.Load<Material>(SkyPath);

    // ── 景深 ──
    public const float FarStart = 45f;       // 幾公尺以外開始糊
    public const float FarEnd = 180f;        // 幾公尺糊到最大
    public const float BlurRadius = 1.1f;    // 最大模糊半徑（URP 高斯景深 0.5–1.5，越大越糊）

    // ── 顏色 ──
    public const float Contrast = 0f;        // −100 ~ 100（0 = 不動；原本 −12 會讓畫面灰灰的）
    public const float Saturation = 0f;      // −100 ~ 100（0 = 不動）

    Volume vol;
    float nextCamCheck;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != TestDriveSession.CityScene && scene.name != TestDriveSession.FactoryScene) return;
        var go = new GameObject("AtmosphereFx");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<AtmosphereFx>();

        // 有委託天氣：天空和霧由 CityWeather 管（它也是拿 TownSky 當底），這裡不蓋掉
        if (Object.FindFirstObjectByType<CityWeather>() != null) return;

        // 晴天的卡通天空（明亮卡通風：晴天不加霧，UseFog 打開才有）
        Color fog = FogColor;
        var sky = TownSky;
        if (sky != null)
        {
            RenderSettings.skybox = new Material(sky) { name = "TownSky (runtime)" };   // 複製，不改到資產
            if (sky.HasProperty("_SkyGradientBottom")) fog = sky.GetColor("_SkyGradientBottom");
            DynamicGI.UpdateEnvironment();   // 環境光跟著新天空
        }
        RenderSettings.fog = UseFog;
        if (UseFog)
        {
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fog;
            RenderSettings.fogDensity = FogDensity;
        }
    }

    void Awake()
    {
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "AtmosphereFxProfile";

        var dof = profile.Add<DepthOfField>(true);
        dof.mode.Override(DepthOfFieldMode.Gaussian);
        dof.gaussianStart.Override(FarStart);
        dof.gaussianEnd.Override(FarEnd);
        dof.gaussianMaxRadius.Override(BlurRadius);
        dof.highQualitySampling.Override(true);

        var ca = profile.Add<ColorAdjustments>(true);
        ca.contrast.Override(Contrast);
        ca.saturation.Override(Saturation);

        vol = gameObject.AddComponent<Volume>();
        vol.isGlobal = true;
        vol.priority = 10f;   // 疊在場景原本的 Global Volume（Bloom、暗角）上面
        vol.sharedProfile = profile;
    }

    void Update()
    {
        // 鏡頭可能會換（出車過場、城市跟車鏡頭）：每秒檢查一次，開反鋸齒
        if (Time.unscaledTime < nextCamCheck) return;
        nextCamCheck = Time.unscaledTime + 1f;
        foreach (var cam in Camera.allCameras)
        {
            var d = cam.GetUniversalAdditionalCameraData();
            if (d == null || d.renderType != CameraRenderType.Base) continue;
            if (!d.renderPostProcessing) continue;   // 沒開後製的鏡頭（例如做縮圖的）不動
            if (d.antialiasing != AntialiasingMode.SubpixelMorphologicalAntiAliasing)
            {
                d.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                d.antialiasingQuality = AntialiasingQuality.High;
            }
        }
    }

    void OnDestroy()
    {
        if (vol != null && vol.sharedProfile != null) Destroy(vol.sharedProfile);
    }
}
