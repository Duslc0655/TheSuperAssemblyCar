using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 怪天鎮的天氣（讓世界觀「看得到」）：接了委託開到城市時，依委託的怪天氣換整個城市的天色。
///   雷陣雨：天色暗、起霧、毛毛雨、不時打雷閃電
///   暴風雨（雨＋風）：更暗、斜斜的大雨、風線、閃電
///   強陣風：黃沙色的霾、風線和被吹跑的樹葉
///   淹水坑洞：陰天、灰綠色的霧、一點點雨
/// 另外開場時畫面下方會播一段「怪天鎮氣象台」快報（打字機效果）。
/// 2026-12-18 起：平常是晴天（跟自由組裝一樣），只有開進「午後雷陣雨」的藍色範圍才變成雷陣雨，開出來再變回晴天。
/// 只在城市場景、有接委託時生效；不用改場景檔，也不用改其他人的程式（自己掛在 sceneLoaded 上）。
/// 天空材質是複製一份再改，不會動到專案裡的 Default-Skybox。
/// 想調顏色、霧、台詞：改下面的 Presets() 和 Lines()。
/// </summary>
public class CityWeather : MonoBehaviour
{
    public enum Kind { Thunder, Storm, Gale, Flood }

    class Preset
    {
        public string headline;
        public Color skyTint; public float exposure, atmosphere;
        public float sunIntensity; public Color sunColor;
        public Color fogColor; public float fogDensity;
        public Color skyTop;               // 卡通天空（Stylized/Sky）天頂的顏色；地平線＝霧的顏色
        public float sunDisc = 1f;         // 太陽、光暈看得到幾成（陰天幾乎看不到）
        public float ambient;              // 環境光倍率
        public float rainRate;             // 0 = 不下雨
        public float rainSlant;            // 雨斜斜的（m/s 水平速度）
        public bool windStreaks, leaves, lightning;
        public Color icon;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != TestDriveSession.CityScene) return;
        var c = TestDriveSession.CurrentCommission;
        if (c == null || TestDriveSession.Blueprint == null) return;
        if (Object.FindFirstObjectByType<CityWeather>() != null) return;
        var go = new GameObject("CityWeather");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<CityWeather>().Begin(c);
    }

    public static Kind KindOf(Commission c)
    {
        bool rain = false, wind = false;
        foreach (var h in c.hazards)
        {
            string cat = Commission.HazardCategory(h.kind);
            if (cat == "雨") rain = true;
            if (cat == "風") wind = true;
        }
        if (rain && wind) return Kind.Storm;
        if (rain) return Kind.Thunder;
        if (wind) return Kind.Gale;
        return Kind.Flood;
    }

    static Preset Presets(Kind k)
    {
        switch (k)
        {
            case Kind.Thunder:
                return new Preset { headline = "午後雷陣雨特報",
                    skyTint = new Color(0.28f, 0.30f, 0.36f), exposure = 0.55f, atmosphere = 1.6f,
                    sunIntensity = 0.5f, sunColor = new Color(0.75f, 0.80f, 0.95f),
                    fogColor = new Color(0.42f, 0.45f, 0.50f), fogDensity = 0.0055f, ambient = 0.7f,
                    skyTop = new Color(0.22f, 0.25f, 0.31f), sunDisc = 0.08f,
                    rainRate = 500f, lightning = true, icon = IconKit.RainColor };
            case Kind.Storm:
                return new Preset { headline = "風雨交加特報",
                    skyTint = new Color(0.22f, 0.24f, 0.28f), exposure = 0.42f, atmosphere = 2f,
                    sunIntensity = 0.32f, sunColor = new Color(0.70f, 0.76f, 0.90f),
                    fogColor = new Color(0.34f, 0.37f, 0.42f), fogDensity = 0.0075f, ambient = 0.6f,
                    skyTop = new Color(0.15f, 0.17f, 0.21f), sunDisc = 0f,
                    rainRate = 1000f, rainSlant = 7f, windStreaks = true, leaves = true, lightning = true, icon = IconKit.WindColor };
            case Kind.Gale:
                return new Preset { headline = "強陣風特報",
                    skyTint = new Color(0.62f, 0.56f, 0.44f), exposure = 1.05f, atmosphere = 1.8f,
                    sunIntensity = 1.5f, sunColor = new Color(1f, 0.90f, 0.75f),
                    fogColor = new Color(0.74f, 0.69f, 0.58f), fogDensity = 0.0045f, ambient = 0.9f,
                    skyTop = new Color(0.55f, 0.60f, 0.62f), sunDisc = 0.6f,
                    windStreaks = true, leaves = true, icon = IconKit.WindColor };
            default:
                return new Preset { headline = "淹水坑洞特報",
                    skyTint = new Color(0.42f, 0.46f, 0.44f), exposure = 0.8f, atmosphere = 1.4f,
                    sunIntensity = 0.9f, sunColor = new Color(0.90f, 0.92f, 0.88f),
                    fogColor = new Color(0.55f, 0.58f, 0.54f), fogDensity = 0.0045f, ambient = 0.8f,
                    skyTop = new Color(0.36f, 0.43f, 0.46f), sunDisc = 0.3f,
                    rainRate = 140f, icon = IconKit.FloodColor };
        }
    }

    // 氣象台的結尾（隨機挑一句）
    static List<string> Lines(Kind k, Commission c)
    {
        string who = c.passengers.Count > 0 ? c.passengers[0].name : c.client;
        var l = new List<string>();
        switch (k)
        {
            case Kind.Thunder:
                l.Add("出門請帶傘，或帶一台有屋頂的車。");
                l.Add("雷公今天也很準時，鎮民可以拿來對錶。");
                break;
            case Kind.Storm:
                l.Add("建議民眾待在家裡……喔你要出門？那祝你好運。");
                l.Add("風雨交加，請把" + who + "綁好。");
                break;
            case Kind.Gale:
                l.Add("請把" + who + "綁好。");
                l.Add("今天適合放風箏，不適合開很高的車。");
                break;
            default:
                l.Add("坑洞比路還多，請放慢速度。");
                l.Add("今天的路面可以養魚。");
                break;
        }
        return l;
    }

    Kind kind;
    Preset p;          // 開進藍色雨區時要變成的樣子：午後雷陣雨（委託同時有風＝風雨交加）
    Light sun;
    float baseSun;     // 目前（晴天和雷雨混過）的太陽，閃電在這上面加亮
    Color baseSunColor;
    float clearSun = 1f, clearAmbient = 1f;
    Color clearSunColor = Color.white;
    Material sky;
    // 晴天天空原本的值（雨區外就是這個樣子，跟自由組裝一樣）
    Color cTop, cBottom, cHorizon, cHalo, cTint;
    float cDisc, cHaloC, cExp, cAtm;
    ParticleSystem rain, wind, leaves;
    float rainMax, windMax, leavesMax;
    Transform follow;
    float nextBolt, boltT = -1f;
    Image flash;
    LevelRunner level;
    float storm;                       // 0 = 晴天、1 = 雷陣雨
    float lastStorm = -1f, nextGi;
    const float BlendTime = 1.5f;      // 進出雨區時，天色花幾秒變過去

    // 氣象台
    RectTransform tv;
    Text tvBody;
    string tvText;
    float tvStart;
    const float TvDelay = 0.8f, TvCharsPerSec = 22f, TvHold = 4.5f;

    void Begin(Commission c)
    {
        kind = KindOf(c);
        p = Presets(kind == Kind.Storm ? Kind.Storm : Kind.Thunder);
        SetupSky();
        BuildParticles();
        BuildUi(c);
        Blend(0f, true);   // 一開始是晴天
        nextBolt = Time.time + Random.Range(3f, 6f);
    }

    // ───────── 天色 ─────────
    // 平常是晴天（卡通天空、沒有霧、場景原本的太陽）；車子開進「午後雷陣雨」的藍色範圍才慢慢變暗、下雨、打雷，開出來再變回晴天。

    void SetupSky()
    {
        var src = AtmosphereFx.TownSky;
        if (src == null) src = RenderSettings.skybox;
        if (src != null)
        {
            sky = new Material(src) { name = "CityWeatherSky" };   // 複製，不改到原本的資產
            if (sky.HasProperty("_SkyTint")) cTint = sky.GetColor("_SkyTint");
            if (sky.HasProperty("_Exposure")) cExp = sky.GetFloat("_Exposure");
            if (sky.HasProperty("_AtmosphereThickness")) cAtm = sky.GetFloat("_AtmosphereThickness");
            if (sky.HasProperty("_SkyGradientTop"))
            {
                cTop = sky.GetColor("_SkyGradientTop"); cBottom = sky.GetColor("_SkyGradientBottom");
                cHorizon = sky.GetColor("_HorizonLineColor"); cHalo = sky.GetColor("_SunHaloColor");
                cDisc = sky.GetFloat("_SunDiscMultiplier"); cHaloC = sky.GetFloat("_SunHaloContribution");
            }
            RenderSettings.skybox = sky;
        }
        clearAmbient = RenderSettings.ambientIntensity;
        sun = RenderSettings.sun;
        if (sun == null)
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { sun = l; break; }
        if (sun != null) { clearSun = sun.intensity; clearSunColor = sun.color; }
    }

    /// <summary>k：0 = 晴天、1 = 雷陣雨，中間照比例混。</summary>
    void Blend(float k, bool force)
    {
        if (!force && Mathf.Abs(k - lastStorm) < 0.002f) return;
        lastStorm = k;
        if (sky != null)
        {
            if (sky.HasProperty("_SkyTint")) sky.SetColor("_SkyTint", Color.Lerp(cTint, p.skyTint, k));
            if (sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", Mathf.Lerp(cExp, p.exposure, k));
            if (sky.HasProperty("_AtmosphereThickness")) sky.SetFloat("_AtmosphereThickness", Mathf.Lerp(cAtm, p.atmosphere, k));
            if (sky.HasProperty("_SkyGradientTop"))
            {
                sky.SetColor("_SkyGradientTop", Color.Lerp(cTop, p.skyTop, k));
                sky.SetColor("_SkyGradientBottom", Color.Lerp(cBottom, p.fogColor, k));
                sky.SetColor("_HorizonLineColor", Color.Lerp(cHorizon, Color.Lerp(p.fogColor, Color.white, 0.2f), k));
                float disc = Mathf.Lerp(1f, p.sunDisc, k);
                sky.SetFloat("_SunDiscMultiplier", cDisc * disc);
                sky.SetFloat("_SunHaloContribution", cHaloC * disc);
                sky.SetColor("_SunHaloColor", Color.Lerp(cHalo, Color.Lerp(p.fogColor, cHalo, p.sunDisc), k));
            }
        }
        // 霧：晴天沒有霧；雨區裡照天氣起霧（配備「大燈」霧變淡）
        var eqp = TestDriveSession.Blueprint != null ? TestDriveSession.Blueprint.equip : null;
        RenderSettings.fog = k > 0.001f;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = p.fogColor;
        RenderSettings.fogDensity = p.fogDensity * k * (eqp != null && eqp.lights ? 0.55f : 1f);
        RenderSettings.ambientIntensity = Mathf.Lerp(clearAmbient, p.ambient, k);
        baseSun = Mathf.Lerp(clearSun, p.sunIntensity, k);
        baseSunColor = Color.Lerp(clearSunColor, p.sunColor, k);
        if (sun != null && boltT < 0f) { sun.intensity = baseSun; sun.color = baseSunColor; }
        SetRate(rain, rainMax * k);
        SetRate(wind, windMax * k);
        SetRate(leaves, leavesMax * k);
        Wet = k > 0.5f;   // 雨區裡輪胎才是濕的
        // 環境光跟著天空（很花效能，變化中每 0.25 秒更新一次，到底時再補一次）
        if (force || k <= 0f || k >= 1f || Time.unscaledTime >= nextGi)
        {
            nextGi = Time.unscaledTime + 0.25f;
            DynamicGI.UpdateEnvironment();
        }
    }

    static void SetRate(ParticleSystem ps, float rate)
    {
        if (ps == null) return;
        var em = ps.emission; em.rateOverTime = rate;
        if (rate > 0.5f && !ps.isPlaying) ps.Play();
        if (rate <= 0.5f && ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    /// <summary>現在在下雨（輪胎用濕地抓地力）：只有在雷陣雨範圍裡。</summary>
    public static bool Wet;

    void OnDestroy() { Wet = false; }

    void BuildParticles()
    {
        var holder = new GameObject("WeatherFx").transform;
        holder.SetParent(transform, false);
        follow = holder;

        if (p.rainRate > 0f)
        {
            rain = LevelFx.Rain(holder);
            // 配備「雨刷」：鏡頭前的雨比較少，比較看得清楚
            var eqw = TestDriveSession.Blueprint != null ? TestDriveSession.Blueprint.equip : null;
            rainMax = p.rainRate * (eqw != null && eqw.wiper ? 0.4f : 1f);
            var sh = rain.shape; sh.scale = new Vector3(44f, 0.5f, 44f);
            if (p.rainSlant > 0f)
            {
                var vel = rain.velocityOverLifetime;
                vel.x = new ParticleSystem.MinMaxCurve(p.rainSlant);
            }
            rain.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if (p.windStreaks)
        {
            wind = LevelFx.Wind(holder);
            LevelFx.SetWindDirection(wind, new Vector3(16f, 0f, 3f));
            windMax = 180f;
            wind.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if (p.leaves)
        {
            leaves = LevelFx.Wind(holder);
            leaves.name = "Leaves";
            var main = leaves.main;
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.25f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.45f, 0.62f, 0.25f), new Color(0.75f, 0.55f, 0.20f));
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            var r = leaves.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            var rot = leaves.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-6f, 6f);
            var noise = leaves.noise; noise.enabled = true; noise.strength = 1.5f; noise.frequency = 0.6f;
            LevelFx.SetWindDirection(leaves, new Vector3(12f, 0.6f, 2f));
            leavesMax = 40f;
            leaves.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }

    /// <summary>玩家的車在「午後雷陣雨」藍色範圍裡。</summary>
    bool InStormZone()
    {
        if (level == null) level = FindFirstObjectByType<LevelRunner>();
        if (level == null || level.hazards == null) return false;
        foreach (var h in level.hazards)
            if (h != null && h is RainHazard && h.CarInside) return true;
        return false;
    }

    // ───────── 每格 ─────────

    void LateUpdate()
    {
        var cam = Camera.main;
        if (cam != null && follow != null)
        {
            // 雨和風跟著攝影機（往前一點，畫面前方才有）
            Vector3 fwd = cam.transform.forward; fwd.y = 0f;
            follow.position = cam.transform.position + fwd.normalized * 10f + Vector3.down * 4f;
        }

        storm = Mathf.MoveTowards(storm, InStormZone() ? 1f : 0f, Time.deltaTime / BlendTime);
        Blend(storm, false);

        if (p.lightning && storm > 0.6f) Lightning();
        else if (boltT >= 0f)
        {
            boltT = -1f;
            if (sun != null) { sun.intensity = baseSun; sun.color = baseSunColor; }
            if (flash != null) flash.color = new Color(0.9f, 0.95f, 1f, 0f);
        }
        UpdateTv();
    }

    void Lightning()
    {
        if (boltT < 0f && Time.time >= nextBolt)
        {
            boltT = 0f;
            nextBolt = Time.time + Random.Range(5f, 11f);
        }
        if (boltT < 0f) return;
        boltT += Time.deltaTime;
        // 兩下閃光：0–0.08 秒、0.16–0.24 秒，之後 0.5 秒慢慢暗回去
        float k;
        if (boltT < 0.08f) k = 1f;
        else if (boltT < 0.16f) k = 0.25f;
        else if (boltT < 0.24f) k = 0.85f;
        else k = Mathf.Clamp01(1f - (boltT - 0.24f) / 0.5f) * 0.5f;
        if (boltT > 0.75f) { boltT = -1f; k = 0f; }

        if (sun != null)
        {
            sun.intensity = baseSun + k * 3.5f;
            sun.color = Color.Lerp(baseSunColor, new Color(0.85f, 0.9f, 1f), k);
        }
        if (flash != null) flash.color = new Color(0.9f, 0.95f, 1f, k * 0.28f);
    }

    // ───────── 怪天鎮氣象台 ─────────

    void BuildUi(Commission c)
    {
        var canvas = UiKit.NewCanvas("CityWeatherCanvas", 80);
        canvas.transform.SetParent(transform, false);

        // 閃電的全畫面白光
        flash = UiKit.Panel(canvas.transform, "Flash", new Color(1f, 1f, 1f, 0f));
        flash.raycastTarget = false;
        UiKit.Stretch(flash.rectTransform);

        // 氣象台快報（漫畫說明框）：米白圓角框，左上角斜貼紅色「怪天鎮氣象台」標籤
        tv = UiKit.NewUI("WeatherTV", canvas.transform);
        UiKit.Anchor(tv, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, -260f), new Vector2(1100f, 190f));

        var box = UiKit.Panel(tv, "TvCard", UiKit.Cream);
        box.raycastTarget = false;
        UiKit.Anchor(box.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, new Vector2(1100f, 160f));

        IconKit.Add(box.rectTransform, kind == Kind.Gale || kind == Kind.Storm ? UiIcon.Wind : kind == Kind.Flood ? UiIcon.Flood : UiIcon.Rain,
                    p.icon, new Vector2(0f, 0.5f), new Vector2(64f, 0f), 72f);
        var ht = UiKit.Label(box.rectTransform, "Headline", p.headline + "　<color=#888888><size=24>" + c.client + " 出門的路上</size></color>", 34, FontStyle.Normal, UiKit.Ink, TextAnchor.UpperLeft);
        ht.supportRichText = true;
        ht.rectTransform.anchorMin = Vector2.zero; ht.rectTransform.anchorMax = Vector2.one;
        ht.rectTransform.offsetMin = new Vector2(124f, 0f); ht.rectTransform.offsetMax = new Vector2(-24f, -22f);

        tvBody = UiKit.Label(box.rectTransform, "Text", "", 26, FontStyle.Normal, new Color(0.25f, 0.22f, 0.22f), TextAnchor.LowerLeft);
        tvBody.rectTransform.anchorMin = Vector2.zero; tvBody.rectTransform.anchorMax = Vector2.one;
        tvBody.rectTransform.offsetMin = new Vector2(124f, 16f); tvBody.rectTransform.offsetMax = new Vector2(-24f, -66f);
        tvBody.resizeTextForBestFit = true;   // 字太多就自動縮小，不會超出框
        tvBody.resizeTextMinSize = 16;
        tvBody.resizeTextMaxSize = 26;
        tvBody.verticalOverflow = VerticalWrapMode.Truncate;

        var live = UiKit.Panel(tv, "Live", new Color(0.85f, 0.22f, 0.18f, 1f));
        live.raycastTarget = false;
        UiKit.Anchor(live.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(-14f, -8f), new Vector2(300f, 52f));
        live.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 4f);
        var lt = UiKit.Label(live.rectTransform, "T", "怪天鎮氣象台 ● 快報", 26, FontStyle.Normal, Color.white);
        UiKit.Stretch(lt.rectTransform);

        // 內容：往目的地的路上依序會遇到什麼，再加一句結尾
        var steps = new List<string>();
        foreach (var h in c.hazards) steps.Add(Short(h.kind));
        var ends = Lines(kind, c);
        tvText = "往" + c.destinationName + "：" + string.Join(" → ", steps) + "。" + ends[Random.Range(0, ends.Count)];
        tvStart = Time.unscaledTime;
    }

    void UpdateTv()
    {
        if (tv == null) return;
        float t = Time.unscaledTime - tvStart - TvDelay;
        float typeTime = tvText.Length / TvCharsPerSec;
        // 滑進來（0.35 秒）→ 打字 → 停一下 → 滑出去
        float inK = Mathf.Clamp01(t / 0.35f);
        float outK = Mathf.Clamp01((t - typeTime - TvHold) / 0.35f);
        if (tvRestY < 0f) tvRestY = PickTvY();
        float y = Mathf.Lerp(-260f, tvRestY, Smooth(inK)) + Mathf.Lerp(0f, -(tvRestY + 260f), Smooth(outK));
        tv.anchoredPosition = new Vector2(0f, y);
        int n = Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(0f, t - 0.35f) * TvCharsPerSec), 0, tvText.Length);
        tvBody.text = tvText.Substring(0, n);
        if (outK >= 1f) { Destroy(tv.gameObject); tv = null; }
    }

    float tvRestY = -1f;

    /// <summary>
    /// 快報停在哪個高度：盡量放低（離底 64），但左下的乘客欄（LevelHud StatusBg）、右下的小地圖（MapFrame）
    /// 如果左右有重疊，就停在它們上面，不會擋到。
    /// </summary>
    float PickTvY()
    {
        float y = 64f;
        if (tv == null) return y;
        var tc = new Vector3[4];
        tv.GetWorldCorners(tc);   // Overlay 畫布：世界座標＝螢幕像素（0 左下、2 右上）
        float scale = tv.lossyScale.y > 0.0001f ? tv.lossyScale.y : 1f;
        foreach (var name in new[] { "StatusBg", "MapFrame" })
        {
            var go = GameObject.Find(name);
            if (go == null) continue;
            var rt = go.transform as RectTransform;
            if (rt == null) continue;
            var c = new Vector3[4];
            rt.GetWorldCorners(c);
            bool overlapX = c[0].x < tc[2].x && c[2].x > tc[0].x;
            if (overlapX) y = Mathf.Max(y, c[2].y / scale + 12f);
        }
        // 車子的時速框（OnGUI 畫的，在乘客欄上面）
        var hr = VehicleDriver.HudScreenRect;
        if (hr.width > 0f && hr.xMin < tc[2].x && hr.xMax > tc[0].x)
            y = Mathf.Max(y, (Screen.height - hr.yMin) / scale + 12f);
        return y;
    }

    static float Smooth(float x) { return x * x * (3f - 2f * x); }

    static string Short(HazardKind k)
    {
        switch (k)
        {
            case HazardKind.Bumps: return "淹水坑洞路";
            case HazardKind.KidCrossing: return "躲雨衝出來的小孩";
            case HazardKind.Rain: return "雷陣雨";
            case HazardKind.SideWind: return "強陣風";
            case HazardKind.FallingBarrels: return "被吹跑的瓦斯桶";
            case HazardKind.SuddenStop: return "急煞車潮";
        }
        return k.ToString();
    }
}
