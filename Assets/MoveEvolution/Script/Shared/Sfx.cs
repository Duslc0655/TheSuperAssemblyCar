using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 音效總管：Assets/MoveEvolution/Resources/Sfx/ 裡的 wav。
///   介面音（ui_*）：Kenney Interface Sounds（CC0）
///   其他（引擎、輪胎、撞擊、建材碎裂、爆炸……）：真實錄音（CC0），來源見 Resources/Sfx/SOURCES.txt
///   同一種聲音可以有好幾個版本：crash_heavy、crash_heavy_2、crash_heavy_3……播的時候隨機挑
/// 用法：
///   Sfx.Ui("ui_click")                    介面音（暫停時也會響）
///   Sfx.Play("success")                   一般 2D 音效
///   Sfx.At("explosion", pos)              世界裡的音效：離鏡頭越遠越小聲
///   Sfx.Loop(gameObject, "engine_loop")   掛一個迴圈音源在物件上（音量、音高自己調）
/// 同一個音效 0.04 秒內只響一次（一次拆一堆零件、讀藍圖時不會連發）。
/// 總音量：Sfx.Volume（PlayerPrefs "SAC_sfxvol"，預設 1）。
/// </summary>
public static class Sfx
{
    const string Folder = "Sfx/";
    static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
    static readonly Dictionary<string, float> lastPlay = new Dictionary<string, float>();
    static readonly Dictionary<string, List<AudioClip>> variants = new Dictionary<string, List<AudioClip>>();
    static SfxRunner runner;

    public static float Volume
    {
        get { return PlayerPrefs.GetFloat("SAC_sfxvol", 1f); }
        set { PlayerPrefs.SetFloat("SAC_sfxvol", Mathf.Clamp01(value)); PlayerPrefs.Save(); }
    }

    public static AudioClip Clip(string name)
    {
        AudioClip c;
        if (clips.TryGetValue(name, out c)) return c;
        c = Resources.Load<AudioClip>(Folder + name);
        if (c == null) Debug.LogWarning("[Sfx] 找不到音效 Resources/" + Folder + name);
        clips[name] = c;
        return c;
    }

    /// <summary>同一種聲音的幾個版本（name、name_2、name_3……）隨機挑一個，連撞好幾下才不會一模一樣。</summary>
    public static AudioClip Pick(string name)
    {
        List<AudioClip> list;
        if (!variants.TryGetValue(name, out list))
        {
            list = new List<AudioClip>();
            var c0 = Clip(name);
            if (c0 != null) list.Add(c0);
            for (int i = 2; i <= 6; i++)
            {
                var c = Resources.Load<AudioClip>(Folder + name + "_" + i);
                if (c == null) break;
                list.Add(c);
            }
            variants[name] = list;
        }
        return list.Count == 0 ? null : list[Random.Range(0, list.Count)];
    }

    static SfxRunner Runner
    {
        get
        {
            if (runner == null)
            {
                var go = new GameObject("Sfx");
                Object.DontDestroyOnLoad(go);
                runner = go.AddComponent<SfxRunner>();
            }
            return runner;
        }
    }

    /// <summary>開遊戲就建好（介面選擇的嗶聲、確保有 AudioListener）。</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot() { var r = Runner; }

    static bool Gap(string name, float minGap)
    {
        float now = Time.unscaledTime, last;
        if (lastPlay.TryGetValue(name, out last) && now - last < minGap) return false;
        lastPlay[name] = now;
        return true;
    }

    /// <summary>一般 2D 音效。pitchJitter：每次音高隨機差一點，聽起來比較不機械。</summary>
    public static void Play(string name, float vol = 1f, float pitch = 1f, float pitchJitter = 0.05f, float minGap = 0.04f)
    {
        if (vol <= 0.001f || !Gap(name, minGap)) return;
        var c = Pick(name);
        if (c == null) return;
        Runner.PlayOneShot(c, vol * Volume, pitch * (1f + Random.Range(-pitchJitter, pitchJitter)));
    }

    /// <summary>介面音：小聲一點、音高幾乎不變。</summary>
    public static void Ui(string name, float vol = 0.55f) { Play(name, vol, 1f, 0.02f, 0.03f); }

    /// <summary>世界裡的音效：鏡頭 15 m 內全音量，越遠越小聲，150 m 外聽不到。</summary>
    public static void At(string name, Vector3 pos, float vol = 1f, float pitch = 1f, float pitchJitter = 0.08f, float minGap = 0.04f)
    {
        var cam = Camera.main;
        if (cam != null)
        {
            float d = Vector3.Distance(cam.transform.position, pos);
            vol *= Mathf.Clamp01(1f - (d - 15f) / 135f);
        }
        Play(name, vol, pitch, pitchJitter, minGap);
    }

    /// <summary>在物件上掛一個迴圈音源（2D，一開始音量 0；呼叫的人每格自己調 volume／pitch）。</summary>
    public static AudioSource Loop(GameObject host, string name, float vol = 0f)
    {
        var c = Clip(name);
        var s = host.AddComponent<AudioSource>();
        s.clip = c;
        s.loop = true;
        s.playOnAwake = false;
        s.spatialBlend = 0f;
        s.volume = vol * Volume;
        if (c != null) { s.time = Random.Range(0f, c.length * 0.9f); s.Play(); }
        return s;
    }
}

/// <summary>Sfx 的播放器：一組 2D 音源輪流用；介面被手把選到別的按鈕時嗶一聲；場景裡沒有 AudioListener 就幫鏡頭加一個。</summary>
public class SfxRunner : MonoBehaviour
{
    readonly List<AudioSource> pool = new List<AudioSource>();
    int next;
    GameObject lastSelected;
    float nextListenerCheck;

    void Awake()
    {
        for (int i = 0; i < 16; i++)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.ignoreListenerPause = true;
            pool.Add(s);
        }
    }

    public void PlayOneShot(AudioClip c, float vol, float pitch)
    {
        // 找一個沒在響的；都在響就搶最舊的
        AudioSource s = null;
        for (int i = 0; i < pool.Count; i++)
        {
            var p = pool[(next + i) % pool.Count];
            if (!p.isPlaying) { s = p; break; }
        }
        if (s == null) s = pool[next];
        next = (next + 1) % pool.Count;
        s.Stop();
        s.clip = c;
        s.volume = Mathf.Clamp01(vol);
        s.pitch = Mathf.Clamp(pitch, 0.1f, 3f);
        s.Play();
    }

    void Update()
    {
        // 手把／方向鍵在介面上換選到的按鈕：小小嗶一聲
        var es = EventSystem.current;
        var sel = es != null ? es.currentSelectedGameObject : null;
        if (sel != lastSelected)
        {
            if (sel != null && lastSelected != null) Sfx.Play("ui_tick", 0.3f, 1f, 0.02f, 0.05f);
            lastSelected = sel;
        }

        // 沒有耳朵就聽不到：場景裡沒有 AudioListener 時掛到主鏡頭上
        if (Time.unscaledTime >= nextListenerCheck)
        {
            nextListenerCheck = Time.unscaledTime + 1f;
            if (FindAnyObjectByType<AudioListener>() == null && Camera.main != null)
                Camera.main.gameObject.AddComponent<AudioListener>();
        }
    }
}

/// <summary>掛在雨、風的粒子上：粒子在噴就慢慢放大音量，停了就慢慢收掉。</summary>
public class SfxParticleLoop : MonoBehaviour
{
    public string clipName;
    public float maxVolume = 0.35f;
    ParticleSystem ps;
    AudioSource src;

    void Start()
    {
        ps = GetComponent<ParticleSystem>();
        src = Sfx.Loop(gameObject, clipName, 0f);
    }

    void Update()
    {
        if (src == null) return;
        bool on = ps != null && ps.isEmitting && Time.timeScale > 0.01f;
        float target = on ? maxVolume * Sfx.Volume : 0f;
        src.volume = Mathf.MoveTowards(src.volume, target, Time.unscaledDeltaTime * 0.5f);
    }
}
