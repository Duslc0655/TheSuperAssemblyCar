using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 乘客對白泡泡：實測時乘客會依路上發生的事講話（半透明泡泡，隨機出現在畫面上方偏左或偏右）。
///   觸發：出發、坑洞（被顛到）、急煞／急轉（被甩）、淋雨／有屋頂躲雨、小孩衝出來、
///         貨物受損、舒適度很低、快到終點、送達、失敗那一刻。
///   同一件事有好幾句會隨機挑；同一個人講完要等一下才會再講，不會洗版。
/// 目前寫了第 1 關（林阿嬤＋孫子）和第 2 關（外送員阿傑）的台詞，其他委託不會冒泡泡。
/// 加新的委託：在 Script() 裡照格式加一段（key = 委託編號）。
/// 只在城市場景、有接委託時生效；自己掛在 sceneLoaded 上，不用改其他人的程式。
/// </summary>
public class PassengerChatter : MonoBehaviour
{
    enum Ev { Start, Bump, Brake, RainWet, RainDry, Kid, Wind, Barrel, CargoHurt, Dizzy, Fast, NearGoal, Success, Ejected, CargoLost, Flipped, Hurt }

    // 台詞：誰講（乘客編號，0 = 第一位）＋ 內容
    struct Line { public int who; public string text; public Line(int w, string t) { who = w; text = t; } }

    static Dictionary<Ev, List<Line>> Script(int commission)
    {
        var s = new Dictionary<Ev, List<Line>>();
        void A(Ev e, int who, string t) { if (!s.ContainsKey(e)) s[e] = new List<Line>(); s[e].Add(new Line(who, t)); }

        if (commission == 1)   // 林阿嬤（0，開車的人）＋孫子（1，坐旁邊），載雞蛋和青菜
        {
            A(Ev.Start, 0, "坐好喔，阿嬤要出發囉。");
            A(Ev.Start, 1, "阿嬤衝啊！");
            A(Ev.Bump, 0, "哎喲我的腰！");
            A(Ev.Bump, 0, "這路是被炸過喔？");
            A(Ev.Bump, 1, "哇喔～阿嬤再壓一個！");
            A(Ev.Brake, 0, "哎喲，阿嬤踩太大力了！");
            A(Ev.Brake, 1, "阿嬤，妳的假牙飛出來了！");
            A(Ev.Brake, 1, "阿嬤，妳是賽車手喔！");
            A(Ev.RainWet, 0, "我的頭髮！早上剛去燙的！");
            A(Ev.RainWet, 1, "下雨了！可以玩水嗎？");
            A(Ev.RainDry, 0, "還好有屋頂，那個阿弟車子做得不錯。");
            A(Ev.Kid, 1, "是我同學！嗨～！");
            A(Ev.Kid, 0, "唉喲，阿嬤差點沒看到！");
            A(Ev.CargoHurt, 0, "我的蛋！！");
            A(Ev.CargoHurt, 1, "阿嬤，蛋好像變炒蛋了。");
            A(Ev.Dizzy, 1, "阿嬤，我想吐……");
            A(Ev.Dizzy, 0, "這台車晃到阿嬤自己都頭暈……");
            A(Ev.Fast, 1, "阿嬤妳在開飛機喔？");
            A(Ev.Fast, 0, "阿嬤年輕時也是飆仔啦！");
            A(Ev.NearGoal, 1, "快到了！快到了！");
            A(Ev.NearGoal, 0, "到了到了，阿彌陀佛。");
            A(Ev.Success, 0, "這台車真好開，下次還找你！");
            A(Ev.Success, 1, "阿嬤明天再載我一次！");
            A(Ev.Ejected, 0, "哎呀呀呀——！");
            A(Ev.Ejected, 1, "我會飛了——！");
            A(Ev.Hurt, 0, "哎喲我的老腰！");
            A(Ev.Hurt, 1, "阿嬤，我的頭撞到椅背了……");
            A(Ev.Hurt, 0, "這趟要掛急診了啦！");
            A(Ev.CargoLost, 0, "我的菜！！");
            A(Ev.Flipped, 1, "天跟地交換了！");
        }
        else if (commission == 2)   // 外送員阿傑（0），載熱湯
        {
            A(Ev.Start, 0, "湯是滿的，拜託穩一點。");
            A(Ev.Start, 0, "五分鐘內送到，衝！");
            A(Ev.Bump, 0, "這坑比我的人生還深。");
            A(Ev.Bump, 0, "湯在晃！湯在晃！");
            A(Ev.Brake, 0, "欸欸欸——湯！");
            A(Ev.Brake, 0, "前面那台是在急什麼啦！");
            A(Ev.RainWet, 0, "湯淋到雨會變冷湯啦！");
            A(Ev.RainWet, 0, "又打雷，準時下午三點。");
            A(Ev.RainDry, 0, "有蓋子讚啦，湯還是熱的。");
            A(Ev.Kid, 0, "巷子裡小孩超多，我每天都在練反應。");
            A(Ev.CargoHurt, 0, "完了，湯灑一半了……");
            A(Ev.CargoHurt, 0, "客人會給一星啦……");
            A(Ev.Fast, 0, "再快一點！湯要涼了！");
            A(Ev.NearGoal, 0, "到了！湯還熱嗎？");
            A(Ev.Success, 0, "五星好評，謝啦老闆！");
            A(Ev.Ejected, 0, "我的機車駕照沒教這個——！");
            A(Ev.Hurt, 0, "鼻子撞到儀表板了啦！");
            A(Ev.Hurt, 0, "工傷！這算工傷！");
            A(Ev.CargoLost, 0, "湯——！！");
            A(Ev.Flipped, 0, "今天的湯是倒過來的。");
        }
        return s;
    }

    // ───────── 啟動 ─────────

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
        if (Script(c.id).Count == 0) return;
        if (Object.FindFirstObjectByType<PassengerChatter>() != null) return;
        var go = new GameObject("PassengerChatter");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<PassengerChatter>().script = Script(c.id);
    }

    // ───────── 狀態 ─────────

    Dictionary<Ev, List<Line>> script;
    LevelRunner level;
    TripMonitor mon;
    Canvas canvas;
    RectTransform canvasRect;

    class Bubble { public RectTransform rt; public Text text; public int who; public float born, life; public Transform target; public Vector2 pos; public bool left; }
    readonly List<Bubble> bubbles = new List<Bubble>();
    readonly Dictionary<int, float> quietUntil = new Dictionary<int, float>();   // 每個人講完要休息
    float globalQuiet;
    readonly HashSet<Ev> once = new HashSet<Ev>();
    readonly HashSet<Hazard> seenHazards = new HashSet<Hazard>();
    float bumpCd, brakeCd, fastCd;
    Hazard bumpZone;
    float dryTime;
    bool rainSaid, cargoSaid, dizzySaid, endSaid;

    const float BubbleLife = 3.6f;

    void Update()
    {
        if (level == null)
        {
            level = FindFirstObjectByType<LevelRunner>();
            if (level == null) return;
        }
        if (mon == null) { mon = level.Monitor; if (mon == null || mon.riders.Count == 0) return; BuildCanvas(); }

        // 過場演出中（小孩反擊）：泡泡全部藏起來、不講話
        if (canvas != null) canvas.enabled = !level.HoldFinish;
        if (level.HoldFinish) return;

        float now = Time.time;
        if (!level.Finished)
        {
            Watch(now);
        }
        else if (!endSaid)
        {
            endSaid = true;
            if (level.Success) Say(Ev.Success, true);
            else if (level.FailReason == FailKind.PassengerEjected) SayBy(Ev.Ejected, EjectedRider(), true);
            else if (level.FailReason == FailKind.PassengerInjured) SayBy(Ev.Hurt, HurtRider(), true);
            else if (level.FailReason == FailKind.CargoLost) Say(Ev.CargoLost, true);
            else if (level.FailReason == FailKind.Flipped) Say(Ev.Flipped, true);
        }
        Animate();
    }

    void Watch(float now)
    {
        if (level.Elapsed > 0.8f && !once.Contains(Ev.Start)) { once.Add(Ev.Start); Say(Ev.Start); return; }
        if (level.Elapsed < 0.8f) return;

        // 路上的事件：開進去的那一刻講
        foreach (var h in level.hazards)
        {
            if (h == null || !h.Entered || seenHazards.Contains(h)) continue;
            seenHazards.Add(h);
            if (h is BumpsHazard) bumpZone = h;   // 坑洞路：開進去後第一次被顛到就講
            else if (h is KidHazard) Say(Ev.Kid);
            else if (h is BarrelHazard) Say(Ev.Barrel);
            else if (h is WindHazard) Say(Ev.Wind);
            // 雨、坑洞、急煞用下面的實際感受來講（有沒有淋到、有沒有被顛到）
        }

        // 被顛到（垂直）、被甩（水平）
        bool inBumps = bumpZone != null && bumpZone.CarInside;
        if (now > bumpCd && ((inBumps && mon.VerticalG > 0.12f) || mon.VerticalG > 0.35f)) { bumpCd = now + 5f; Say(Ev.Bump, inBumps); }
        if (now > brakeCd && mon.HorizontalGSlow > 0.4f) { brakeCd = now + 5f; Say(Ev.Brake); }
        if (now > fastCd && Mathf.Abs(mon.Speed) * 3.6f > 45f) { fastCd = now + 20f; Say(Ev.Fast); }

        // 雨：有沒有人淋到
        if (mon.InRain && !rainSaid)
        {
            rainSaid = true;
            bool wet = false;
            foreach (var r in mon.riders) if (!r.covered) wet = true;
            foreach (var l in mon.loads) if (!l.covered && l.spec.fearsWater) wet = true;
            Say(wet ? Ev.RainWet : Ev.RainDry);
        }
        // 離開雨區超過 8 秒才算「下一場雨」（雨區邊緣會一進一出，不要重複講）
        if (mon.InRain) dryTime = 0f; else dryTime += Time.deltaTime;
        if (dryTime > 8f) rainSaid = false;

        if (!cargoSaid && mon.loads.Count > 0 && mon.MinIntegrity < 70f) { cargoSaid = true; Say(Ev.CargoHurt, true); }
        if (!dizzySaid && mon.MinComfort < 40f) { dizzySaid = true; Say(Ev.Dizzy, true); }
        if (!once.Contains(Ev.NearGoal) && level.DistanceToGoal < 40f) { once.Add(Ev.NearGoal); Say(Ev.NearGoal); }
    }

    int HurtRider()
    {
        int w = 0;
        for (int i = 1; i < mon.riders.Count; i++) if (mon.riders[i].hurt > mon.riders[w].hurt) w = i;
        return w;
    }

    int EjectedRider()
    {
        for (int i = 0; i < mon.riders.Count; i++)
            if (mon.riders[i].visual != null && mon.riders[i].visual.GetComponent<Rigidbody>() != null) return i;
        return 0;
    }

    // ───────── 講話 ─────────

    void Say(Ev e, bool urgent = false) { SayBy(e, -1, urgent); }

    void SayBy(Ev e, int forceWho, bool urgent)
    {
        if (script == null || !script.TryGetValue(e, out var lines) || lines.Count == 0) return;
        float now = Time.time;
        if (!urgent && now < globalQuiet) return;

        // 挑一句：指定的人優先，其次挑現在沒在講話的人
        var pool = new List<Line>();
        foreach (var l in lines)
        {
            if (l.who >= mon.riders.Count) continue;
            if (forceWho >= 0 && l.who != forceWho) continue;
            if (!urgent && quietUntil.TryGetValue(l.who, out var q) && now < q) continue;
            pool.Add(l);
        }
        if (pool.Count == 0 && forceWho >= 0) foreach (var l in lines) if (l.who < mon.riders.Count) pool.Add(l);
        if (pool.Count == 0) return;
        var pick = pool[Random.Range(0, pool.Count)];

        // 同一個人的舊泡泡先收掉
        for (int i = bubbles.Count - 1; i >= 0; i--)
            if (bubbles[i].who == pick.who) { Destroy(bubbles[i].rt.gameObject); bubbles.RemoveAt(i); }

        var r = mon.riders[pick.who];
        bubbles.Add(MakeBubble(pick.who, r.spec.name, pick.text, r.visual != null ? r.visual.transform : null));
        quietUntil[pick.who] = now + BubbleLife + 1.5f;
        globalQuiet = now + 1.2f;
    }

    // ───────── 泡泡 ─────────

    void BuildCanvas()
    {
        canvas = UiKit.NewCanvas("ChatterCanvas", 65);   // 在結算畫面、失敗字卡（LevelHud = 70）下面
        canvas.transform.SetParent(transform, false);
        canvasRect = (RectTransform)canvas.transform;
    }

    Bubble MakeBubble(int who, string name, string text, Transform target)
    {
        var b = new Bubble { who = who, born = Time.unscaledTime, life = BubbleLife, target = target };
        b.rt = UiKit.NewUI("Bubble", canvasRect);
        b.rt.pivot = new Vector2(0.5f, 0f);

        // 位置：畫面上方偏左或偏右，隨機挑；另一邊有人在講就換邊
        b.left = PickLeft();
        b.pos = new Vector2((b.left ? -1f : 1f) * Random.Range(380f, 620f), Random.Range(150f, 290f));

        var bg = UiKit.Panel(b.rt, "Bg", new Color(1f, 0.97f, 0.9f, BgAlpha));
        bg.raycastTarget = false;
        UiKit.Stretch(bg.rectTransform);
        foreach (var sh in bg.GetComponents<Shadow>()) sh.effectColor = new Color(0f, 0f, 0f, 0.18f);   // 陰影淡一點

        // 小尾巴：朝畫面中間（車子的方向）
        var tail = UiKit.Panel(b.rt, "Tail", new Color(1f, 0.97f, 0.9f, BgAlpha));
        tail.raycastTarget = false;
        UiKit.Anchor(tail.rectTransform, new Vector2(b.left ? 0.8f : 0.2f, 0f), new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), new Vector2(20f, 20f));
        tail.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        tail.transform.SetAsFirstSibling();

        string nm = "<color=#888888><size=20>" + name + "</size></color>\n";
        b.text = UiKit.Label(b.rt, "T", nm + text, 30, FontStyle.Bold, new Color(0.1f, 0.1f, 0.1f));
        b.text.supportRichText = true;
        b.text.horizontalOverflow = HorizontalWrapMode.Wrap;
        UiKit.Stretch(b.text.rectTransform);
        b.text.rectTransform.offsetMin = new Vector2(18f, 10f);
        b.text.rectTransform.offsetMax = new Vector2(-18f, -8f);

        // 大小照字數
        float w = Mathf.Clamp(text.Length * 31f + 44f, 170f, 520f);
        b.text.rectTransform.sizeDelta = Vector2.zero;
        float lines = Mathf.Ceil((text.Length * 31f) / (w - 40f));
        b.rt.sizeDelta = new Vector2(w, 48f + lines * 38f);   // 名字一行＋台詞
        return b;
    }

    const float BgAlpha = 0.72f;   // 泡泡底色的透明度（越小越透明）

    // 兩邊都沒人：隨機；有一邊有人在講：換另一邊
    bool PickLeft()
    {
        bool usedL = false, usedR = false;
        foreach (var o in bubbles) { if (o.left) usedL = true; else usedR = true; }
        if (usedL && !usedR) return false;
        if (usedR && !usedL) return true;
        return Random.value < 0.5f;
    }

    void Animate()
    {
        float now = Time.unscaledTime;
        for (int i = bubbles.Count - 1; i >= 0; i--)
        {
            var b = bubbles[i];
            float age = now - b.born;
            if (age > b.life || b.rt == null) { if (b.rt != null) Destroy(b.rt.gameObject); bubbles.RemoveAt(i); continue; }

            // 位置：建立時隨機挑好的上方左／右
            b.rt.anchorMin = b.rt.anchorMax = new Vector2(0.5f, 0.5f);
            b.rt.anchoredPosition = b.pos;

            // 冒出來時彈一下，最後 0.3 秒淡掉
            float pop = age < 0.18f ? Mathf.Lerp(0.4f, 1.08f, age / 0.18f) : age < 0.28f ? Mathf.Lerp(1.08f, 1f, (age - 0.18f) / 0.1f) : 1f;
            b.rt.localScale = Vector3.one * pop;
            float a = Mathf.Clamp01((b.life - age) / 0.3f);
            foreach (var g in b.rt.GetComponentsInChildren<Graphic>()) { var c = g.color; c.a = g is Text ? a : a * BgAlpha; g.color = c; }
        }

        // 兩個人同時講話時泡泡會疊在一起：後講的往上推
        for (int i = 1; i < bubbles.Count; i++)
            for (int j = 0; j < i; j++)
            {
                var a = bubbles[i].rt; var b = bubbles[j].rt;
                if (a == null || b == null || a.anchorMin != b.anchorMin) continue;
                Vector2 pa = a.anchoredPosition, pb = b.anchoredPosition;
                bool overlapX = Mathf.Abs(pa.x - pb.x) < (a.sizeDelta.x + b.sizeDelta.x) * 0.5f;
                bool overlapY = pa.y < pb.y + b.sizeDelta.y + 12f && pa.y + a.sizeDelta.y > pb.y;
                if (overlapX && overlapY) { bubbles[i].pos = new Vector2(pa.x, pb.y - a.sizeDelta.y - 16f); a.anchoredPosition = bubbles[i].pos; }
            }
    }
}
