using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum SignalState { None, Green, Yellow, Red }

[System.Serializable]
public class SignalLamp
{
    public Vector3 p;      // 燈的中心（世界座標）
    public Vector3 n;      // 朝向（水平；只用來判斷是哪個方向的燈，正反沒差）
    public Vector3 size;   // 寬、高、厚
    public int color;      // 0 紅、1 黃、2 綠
}

[System.Serializable]
public class SignalLampData { public List<SignalLamp> lamps = new List<SignalLamp>(); }

/// <summary>
/// 城市紅綠燈：場景裡有 Prop_TrafficLights_Lamps_* 的號誌燈模型、又有 Resources/TrafficSignalLamps.json
///（選單「移動演化 > 產生紅綠燈資料」產生）就會自動啟動。
/// 每個有號誌燈的路口兩個時相輪流：南北向綠 → 黃 → 全紅 → 東西向綠 → 黃 → 全紅。
/// 感應式：另一個方向有車在等才換燈；這個方向還有車陸續開過來就延長綠燈（最短 MinGreen、最長幹道 MainMaxGreen／支道 SideMaxGreen 秒）。
/// 沒人等就一直維持綠燈，車流少的時候不會讓車白等紅燈。
/// 原本合併成一大塊的燈網格會被藏起來，換成一顆一顆可以單獨亮的燈。
/// RoadDriver 在停止線前問 StateFor()：紅燈停、黃燈來得及就停、綠燈過。
/// </summary>
public class TrafficSignals : MonoBehaviour
{
    public const string ResourceName = "TrafficSignalLamps";
    public const string LampPrefix = "Prop_TrafficLights_Lamps_";
    public const float GreenTime = 14f, YellowTime = 3f, AllRedTime = 1.5f;
    public const float MainGreen = 20f, SideGreen = 11f;   // 裝飾用（不在路網上）的燈：固定時制
    public const float MinGreen = 7f, MainMaxGreen = 35f, SideMaxGreen = 18f, EqualMaxGreen = 25f;   // 感應式
    const float Cycle = (GreenTime + YellowTime + AllRedTime) * 2f;   // 沒有幹支道之分的路口

    class Junction
    {
        public Vector3 axis;     // 時相 0 的方向
        public float offset;     // 各路口錯開，不要全城一起變燈
        public float green0 = GreenTime, green1 = GreenTime;   // 兩組時相各自的綠燈秒數
        public float Half0 => green0 + YellowTime + AllRedTime;
        public float Cycle => green0 + green1 + 2f * (YellowTime + AllRedTime);
        public readonly Dictionary<int, int> groupCache = new Dictionary<int, int>();
        // 感應式（路網上的路口）
        public bool actuated;
        public int green;              // 現在哪一組有路權
        public int stage;              // 0 綠、1 黃、2 全紅
        public float t;                // 這個階段過了幾秒
        public int mainGroup = -1;     // 幹道那組（-1 = 一樣寬）
        public readonly float[] lastDemand = new float[2];    // 這組最近有車快到停止線的時間
        public readonly float[] lastWaiting = new float[2];   // 這組最近有車停在紅燈前的時間
        public float MaxGreen(int g) => mainGroup < 0 ? EqualMaxGreen : g == mainGroup ? MainMaxGreen : SideMaxGreen;
    }

    class Lamp { public Renderer r; public int color; public Junction j; public int group; public int shown = -1; }

    static readonly Dictionary<int, Junction> junctions = new Dictionary<int, Junction>();
    static TrafficSignals instance;
    static bool hooked;

    readonly List<Lamp> lamps = new List<Lamp>();
    readonly List<Junction> actuatedList = new List<Junction>();
    readonly List<Junction> orphans = new List<Junction>();   // 不在路網路口旁的燈：自己輪，只是裝飾
    readonly Material[] onMat = new Material[3], offMat = new Material[3];
    float tick;

    // ───────── 啟動 ─────────

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { junctions.Clear(); instance = null; hooked = false; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (!hooked) { hooked = true; SceneManager.sceneLoaded += (s, m) => TryBuild(); }
        TryBuild();
    }

    static void TryBuild()
    {
        if (instance != null) return;
        var src = new List<Renderer>();
        foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            if (r.name.StartsWith(LampPrefix)) src.Add(r);
        if (src.Count == 0) return;
        var ta = Resources.Load<TextAsset>(ResourceName);
        if (ta == null) { Debug.LogWarning("[TrafficSignals] 找不到 Resources/TrafficSignalLamps.json，請執行選單「移動演化 > 產生紅綠燈資料」。"); return; }
        var data = JsonUtility.FromJson<SignalLampData>(ta.text);
        if (data == null || data.lamps.Count == 0) return;
        var go = new GameObject("TrafficSignals");
        instance = go.AddComponent<TrafficSignals>();
        instance.Build(data, src, RoadNetwork.Instance);
    }

    void OnDestroy()
    {
        if (instance == this) { instance = null; junctions.Clear(); }
    }

    // ───────── 給 RoadDriver / RoadNetwork 問 ─────────

    /// <summary>從 approachKey 這條路進 node 路口現在的燈號；沒有紅綠燈回傳 None。</summary>
    public static SignalState StateFor(int node, int approachKey)
    {
        Junction j;
        if (!junctions.TryGetValue(node, out j)) return SignalState.None;
        return StateOf(j, Group(j, approachKey));
    }

    /// <summary>approachKey 在 node 路口屬於哪一組時相（0 / 1）。沒有紅綠燈的路口回傳 0。</summary>
    public static int GroupOf(int node, int approachKey)
    {
        Junction j;
        return junctions.TryGetValue(node, out j) ? Group(j, approachKey) : 0;
    }

    public static bool IsSignalized(int node) => junctions.ContainsKey(node);

    /// <summary>RoadDriver 快到停止線時回報：有車要過（綠燈延長）、有車在等紅燈（另一邊該換燈了）。</summary>
    public static void Report(int node, int approachKey, bool waitingAtRed)
    {
        Junction j;
        if (!junctions.TryGetValue(node, out j)) return;
        int g = Group(j, approachKey);
        j.lastDemand[g] = Time.time;
        if (waitingAtRed) j.lastWaiting[g] = Time.time;
    }

    static void Step(Junction j, float dt)
    {
        j.t += dt;
        float now = Time.time;
        int other = 1 - j.green;
        switch (j.stage)
        {
            case 0:
                bool otherWaiting = now - j.lastWaiting[other] < 0.6f;
                bool stillComing = now - j.lastDemand[j.green] < 1.5f;
                if (otherWaiting && j.t >= MinGreen && (!stillComing || j.t >= j.MaxGreen(j.green))) { j.stage = 1; j.t = 0f; }
                break;
            case 1:
                if (j.t >= YellowTime) { j.stage = 2; j.t = 0f; }
                break;
            default:
                if (j.t >= AllRedTime) { j.stage = 0; j.t = 0f; j.green = other; }
                break;
        }
    }

    static int Group(Junction j, int approachKey)
    {
        int g;
        if (j.groupCache.TryGetValue(approachKey, out g)) return g;
        var net = RoadNetwork.Instance;
        Vector3 d = net != null ? net.ApproachDir(approachKey) : Vector3.forward;
        g = Mathf.Abs(Vector3.Dot(d, j.axis)) >= 0.7071f ? 0 : 1;
        j.groupCache[approachKey] = g;
        return g;
    }

    static SignalState StateOf(Junction j, int group)
    {
        if (j.actuated)
        {
            if (group != j.green || j.stage == 2) return SignalState.Red;
            return j.stage == 0 ? SignalState.Green : SignalState.Yellow;
        }
        float t = Mathf.Repeat(Time.time + j.offset, j.Cycle);
        float g = j.green0;
        if (group == 1) { t -= j.Half0; g = j.green1; if (t < 0f) return SignalState.Red; }
        if (t < g) return SignalState.Green;
        if (t < g + YellowTime) return SignalState.Yellow;
        return SignalState.Red;
    }

    // ───────── 建立 ─────────

    void Build(SignalLampData data, List<Renderer> src, RoadNetwork net)
    {
        // 材質：用原本的紅黃綠燈材質複製出「亮」「暗」兩份
        string[] keys = { "sig_red", "sig_yel", "sig_grn" };
        Color[] fallback = { new Color(1f, 0.08f, 0.05f), new Color(1f, 0.7f, 0.05f), new Color(0.1f, 1f, 0.35f) };
        for (int k = 0; k < 3; k++)
        {
            Material baseMat = null;
            foreach (var r in src) if (r.name.Contains(keys[k])) { baseMat = r.sharedMaterial; break; }
            if (baseMat == null) baseMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            Color c = baseMat.HasProperty("_BaseColor") ? baseMat.GetColor("_BaseColor") : fallback[k];
            if (c.maxColorComponent < 0.2f) c = fallback[k];

            var on = new Material(baseMat) { name = "Signal_On_" + k };
            on.EnableKeyword("_EMISSION");
            on.SetColor("_EmissionColor", c * 4f);
            on.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            onMat[k] = on;

            var off = new Material(baseMat) { name = "Signal_Off_" + k };
            off.EnableKeyword("_EMISSION");
            off.SetColor("_EmissionColor", Color.black);
            if (off.HasProperty("_BaseColor")) off.SetColor("_BaseColor", c * 0.18f);
            offMat[k] = off;
        }
        foreach (var r in src) r.enabled = false;   // 藏起合併的燈網格，換成下面一顆一顆的燈

        Mesh cube = null;
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
        }

        int signalNodes = 0;
        foreach (var d in data.lamps)
        {
            Junction j = null;
            if (net != null)
            {
                int node = net.NearestNode(d.p);
                if (node >= 0)
                {
                    Vector3 off = net.Node(node).p - d.p; off.y = 0f;
                    if (off.magnitude <= net.Node(node).r + 20f)
                    {
                        if (!junctions.TryGetValue(node, out j))
                        {
                            j = new Junction { axis = NodeAxis(net, node), offset = Mathf.Repeat(node * 7.37f, Cycle), actuated = true, green = node % 2 };
                            SplitGreen(net, node, j);
                            actuatedList.Add(j);
                            junctions[node] = j;
                            signalNodes++;
                        }
                    }
                }
            }
            if (j == null) j = Orphan(d.p, d.n);

            var g = new GameObject("SignalLamp");
            g.transform.SetParent(transform, false);
            Vector3 n = d.n; n.y = 0f;
            if (n.sqrMagnitude < 1e-4f) n = Vector3.forward;
            g.transform.SetPositionAndRotation(d.p, Quaternion.LookRotation(n.normalized, Vector3.up));
            g.transform.localScale = d.size;
            g.AddComponent<MeshFilter>().sharedMesh = cube;
            var mr = g.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.sharedMaterial = offMat[Mathf.Clamp(d.color, 0, 2)];

            lamps.Add(new Lamp { r = mr, color = Mathf.Clamp(d.color, 0, 2), j = j, group = Mathf.Abs(Vector3.Dot(n.normalized, j.axis)) >= 0.7071f ? 0 : 1 });
        }
        Debug.Log("[TrafficSignals] 紅綠燈啟動：" + signalNodes + " 個路口、" + lamps.Count + " 顆燈。");
        Refresh();
    }

    // 幹道那組綠燈長、支道那組短（比較兩組進路口道路的最寬半路寬）
    static void SplitGreen(RoadNetwork net, int node, Junction j)
    {
        float w0 = 0f, w1 = 0f;
        foreach (int e in net.EdgesAt(node))
        {
            int key = e * 2 + (net.Edge(e).b == node ? 1 : 0);
            float hw = net.ApproachHalfWidth(key);
            if (Group(j, key) == 0) w0 = Mathf.Max(w0, hw); else w1 = Mathf.Max(w1, hw);
        }
        if (w0 > w1 + RoadNetwork.MainRoadMargin) { j.green0 = MainGreen; j.green1 = SideGreen; j.mainGroup = 0; }
        else if (w1 > w0 + RoadNetwork.MainRoadMargin) { j.green0 = SideGreen; j.green1 = MainGreen; j.mainGroup = 1; }
    }

    static Vector3 NodeAxis(RoadNetwork net, int node)
    {
        var edges = net.EdgesAt(node);
        if (edges.Count == 0) return Vector3.forward;
        int e = edges[0];
        int key = e * 2 + (net.Edge(e).b == node ? 1 : 0);
        return net.ApproachDir(key);
    }

    Junction Orphan(Vector3 p, Vector3 n)
    {
        // 30 公尺內已經有的就併在一起
        foreach (var o in orphans)
        {
            Vector3 d = OrphanCenter(o) - p; d.y = 0f;
            if (d.magnitude < 30f) return o;
        }
        n.y = 0f;
        var j = new Junction { axis = n.sqrMagnitude > 1e-4f ? n.normalized : Vector3.forward, offset = Random.value * Cycle };
        orphanCenters[j] = p;
        orphans.Add(j);
        return j;
    }
    readonly Dictionary<Junction, Vector3> orphanCenters = new Dictionary<Junction, Vector3>();
    Vector3 OrphanCenter(Junction j) => orphanCenters[j];

    // ───────── 更新燈號 ─────────

    void Update()
    {
        for (int i = 0; i < actuatedList.Count; i++) Step(actuatedList[i], Time.deltaTime);
        tick -= Time.deltaTime;
        if (tick > 0f) return;
        tick = 0.1f;
        Refresh();
    }

    void Refresh()
    {
        for (int i = 0; i < lamps.Count; i++)
        {
            var l = lamps[i];
            if (l.r == null) continue;
            SignalState s = StateOf(l.j, l.group);
            bool on = (s == SignalState.Red && l.color == 0) || (s == SignalState.Yellow && l.color == 1) || (s == SignalState.Green && l.color == 2);
            int v = on ? 1 : 0;
            if (v == l.shown) continue;
            l.shown = v;
            l.r.sharedMaterial = on ? onMat[l.color] : offMat[l.color];
        }
    }
}
