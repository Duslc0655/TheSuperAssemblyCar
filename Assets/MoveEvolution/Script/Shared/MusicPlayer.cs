using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 背景音樂總管（遊戲一開始自動建立，跨場景保留，不用放進場景）。
///   蓋車：車廠裡（選單、訂單、組裝）。從城市回來會接著上次的地方播，不會每次都聽到同一段開頭
///   上路：城市實測，出車廠過場就開始。按 R 重來不會中斷
///   失敗：任務失敗。上路的音樂先像卡帶沒電一樣「變慢變低沉」收掉，讓撞擊聲講完，失敗音樂才進來
/// 其他細節：
///   過關 → 音樂退到後面；暫停（回車廠確認框）→ 變悶、變小聲；失敗結算看久了 → 慢慢變小聲
///   三首原本大小聲不一樣，Song.volume 已經調到差不多（原始音量：蓋車 −17、失敗 −16、上路 −19 dB）
/// 音檔：Assets/Music/Resources/Music/。要換歌：同檔名蓋掉，再改下面 Song 的循環點（秒）。
/// 總音量：MusicPlayer.Volume（PlayerPrefs "SAC_musicvol"，預設 1）。
/// </summary>
public class MusicPlayer : MonoBehaviour
{
    class Song
    {
        public string file;
        public float volume;       // 這首歌的音量（越大越大聲）
        public float start;        // 從第幾秒開始播（跳過檔頭的空白）
        public float loopTo;       // 循環時跳回第幾秒
        public float loopAt;       // 播到第幾秒開始接下一輪
        public float outTime, inTime;   // 接下一輪時：舊的幾秒淡出、新的幾秒淡入
        public float fadeIn;       // 進場淡入秒數
        public bool resume;        // 離開再回來時接著播
        public AudioClip clip;
        public float resumeAt = -1f;
    }

    // 蓋車、失敗：整首沒有重複段 → 播到結尾邊淡出邊接回開頭
    // 上路：12.6 秒和 107.9 秒是同一段旋律 → 前奏只播一次，之後在中間無縫循環
    readonly Song build = new Song { file = "carBuilding", volume = 0.32f, start = 0.08f, loopTo = 0.08f, loopAt = 58.4f, outTime = 1.7f, inTime = 0.5f, fadeIn = 1.5f, resume = true };
    readonly Song road = new Song { file = "StartingOnRoad", volume = 0.35f, start = 0.1f, loopTo = 12.60f, loopAt = 107.937f, outTime = 0.12f, inTime = 0.12f, fadeIn = 0.6f };
    readonly Song fail = new Song { file = "fail", volume = 0.37f, start = 0.15f, loopTo = 0.15f, loopAt = 82.2f, outTime = 1.2f, inTime = 0.4f, fadeIn = 0.15f };

    [Header("失敗")]
    [Tooltip("失敗後幾秒（真實時間）失敗音樂才進來，先讓撞擊聲講完")] public float failDelay = 1.1f;
    [Tooltip("上路音樂變慢收掉的秒數")] public float tapeStop = 0.9f;

    public static float Volume
    {
        get { return PlayerPrefs.GetFloat("SAC_musicvol", 1f); }
        set { PlayerPrefs.SetFloat("SAC_musicvol", Mathf.Clamp01(value)); PlayerPrefs.Save(); volume = Mathf.Clamp01(value); }
    }
    static float volume = 1f;

    // 一個正在響的音源（同一首歌接循環時會有兩個）
    class Voice
    {
        public Song song;
        public AudioSource src;
        public AudioLowPassFilter lp;
        public double dsp0;        // 這個音源在音訊時鐘的哪一刻開始
        public float from;         // 從歌的第幾秒開始
        public double fadeAt;      // 淡入／淡出從哪一刻開始
        public float fadeLen, g0, g1;
        public bool ending, chained, tape;
        public float Pos(double now) { return from + (float)(now - dsp0); }
        public float Gain(double now) { return Mathf.Lerp(g0, g1, fadeLen <= 0f ? 1f : Mathf.Clamp01((float)((now - fadeAt) / fadeLen))); }
    }
    readonly List<Voice> voices = new List<Voice>();

    static MusicPlayer instance;
    Song current;
    CityTestDrive city;
    int lookFrames;
    float failFor, duck = 1f, cutoff = Open;
    const float Open = 22000f, Muffled = 900f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("MusicPlayer");
        DontDestroyOnLoad(go);
        go.AddComponent<MusicPlayer>();
    }

    void Awake()
    {
        instance = this;
        volume = PlayerPrefs.GetFloat("SAC_musicvol", 1f);
        foreach (var s in new[] { build, road, fail })
        {
            s.clip = Resources.Load<AudioClip>("Music/" + s.file);
            if (s.clip == null) Debug.LogWarning("[MusicPlayer] 找不到音樂 Resources/Music/" + s.file);
            else s.clip.LoadAudioData();   // 先載好，切歌時才不會卡一下
        }
        SceneManager.sceneLoaded += OnSceneLoaded;
        lookFrames = 5;
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (instance == this) instance = null;
    }

    void OnSceneLoaded(Scene s, LoadSceneMode m) { city = null; lookFrames = 5; failFor = 0f; }

    // ───────── 現在該播哪一首 ─────────

    void Update()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (city == null && lookFrames > 0) { lookFrames--; city = FindFirstObjectByType<CityTestDrive>(); }

        Song want = null;
        float wantDuck = 1f, wantCut = Open;
        bool tape = false;
        if (SceneManager.GetActiveScene().name == TestDriveSession.FactoryScene) want = build;
        else if (city != null)
        {
            want = road;
            var lv = city.Level;
            if (lv != null && lv.Finished && !lv.Success)
            {
                failFor += dt;
                want = failFor >= failDelay ? fail : null;
                tape = true;
                if (failFor > 15f) wantDuck = 0.65f;       // 在看診斷書：退到後面
            }
            else if (lv != null && lv.FailFading) { want = null; tape = true; }   // 小孩反擊的演出：先安靜
            else if (lv != null && lv.Finished) wantDuck = 0.45f;                 // 過關結算
            else if (Time.timeScale <= 0.001f) { wantDuck = 0.6f; wantCut = Muffled; }   // 暫停
        }
        if (want != null && want.clip == null) want = null;
        if (want != null && want.clip.loadState == AudioDataLoadState.Loading) want = current;   // 還沒載好，下一格再說

        if (want != current)
        {
            StopCurrent(tape);
            current = want;
            if (want != null)
            {
                duck = wantDuck; cutoff = wantCut;
                float at = want.resume && want.resumeAt > 0f ? want.resumeAt : want.start;
                Play(want, at, AudioSettings.dspTime + 0.08, want.fadeIn);
            }
        }

        duck = Mathf.MoveTowards(duck, wantDuck, dt * 1.2f);
        // 頻率用比例變化，聽起來才平均
        cutoff = Mathf.Exp(Mathf.MoveTowards(Mathf.Log(cutoff), Mathf.Log(wantCut), dt * 9f));
        TickVoices(dt);
    }

    // ───────── 播放、循環、淡入淡出 ─────────

    Voice Play(Song s, float from, double when, float fadeIn)
    {
        Voice v = null;
        foreach (var x in voices) if (x.song == null) { v = x; break; }
        if (v == null)
        {
            var go = new GameObject("Voice" + voices.Count);
            go.transform.SetParent(transform, false);
            v = new Voice { src = go.AddComponent<AudioSource>(), lp = go.AddComponent<AudioLowPassFilter>() };
            v.src.playOnAwake = false;
            v.src.spatialBlend = 0f;
            v.src.priority = 0;                 // 音效再多也不會把音樂擠掉
            v.src.ignoreListenerPause = true;
            voices.Add(v);
        }
        v.song = s; v.from = from; v.dsp0 = when;
        v.fadeAt = when; v.fadeLen = fadeIn; v.g0 = 0f; v.g1 = 1f;
        v.ending = v.chained = v.tape = false;
        v.src.clip = s.clip;
        v.src.pitch = 1f;
        v.src.volume = 0f;
        v.src.timeSamples = Mathf.Clamp(Mathf.RoundToInt(from * s.clip.frequency), 0, s.clip.samples - 1);
        v.src.PlayScheduled(when);              // 用音訊時鐘排程，接循環時拍子才會準
        return v;
    }

    void FadeOut(Voice v, double at, float len)
    {
        float g = v.Gain(at);
        v.g0 = g; v.g1 = 0f; v.fadeAt = at; v.fadeLen = len; v.ending = true;
    }

    void StopCurrent(bool tape)
    {
        double now = AudioSettings.dspTime;
        foreach (var v in voices)
        {
            if (v.song == null) continue;
            if (v.dsp0 > now) { Free(v); continue; }   // 已經排好、還沒響的下一輪
            if (v.song.resume && (!v.ending || v.chained))
            {
                float p = v.Pos(now);
                v.song.resumeAt = p < v.song.loopAt - 4f ? p : v.song.start;
            }
            v.tape = tape;
            FadeOut(v, now, tape ? tapeStop : 0.8f);
        }
    }

    void Free(Voice v) { v.src.Stop(); v.src.clip = null; v.song = null; }

    void TickVoices(float dt)
    {
        double now = AudioSettings.dspTime;
        for (int i = 0; i < voices.Count; i++)
        {
            var v = voices[i];
            if (v.song == null) continue;
            float g = v.Gain(now);
            if (v.ending && now >= v.fadeAt + v.fadeLen) { Free(v); continue; }

            // 快到循環點：先把下一輪排好，準時接上
            if (!v.ending && !v.chained && v.Pos(now) > v.song.loopAt - 1.5f)
            {
                var s = v.song;
                double at = v.dsp0 + (s.loopAt - v.from);
                v.chained = true;
                if (at < now + 0.05) at = now + 0.05;   // 剛好卡住一下（載入場景）就晚一點接，不會斷掉
                Play(s, s.loopTo, at, s.inTime);
                FadeOut(v, at, s.outTime);
            }

            v.src.volume = Mathf.Clamp01(g * v.song.volume * duck * volume);
            v.lp.cutoffFrequency = cutoff;
            if (v.tape) v.src.pitch = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(g * 1.1f));   // 卡帶沒電：越來越慢、越低沉
        }
    }
}
