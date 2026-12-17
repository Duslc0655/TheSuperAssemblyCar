using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// NPC 車燈：煞車燈、方向燈、故障燈（報廢時雙黃燈）、緊急車輛警示燈（含真的會照亮周圍的紅色點光源）。
/// 靠模型材質名稱找燈：
///   *_Taillight         尾燈（平常微亮、煞車時大亮）
///   *_Indicator_L / _R  左右方向燈
///   *_IndicatorRed      救護拖吊車紅色警示燈
///   *_IndicatorAmber    救護拖吊車車頂黃燈（和紅燈交替閃）
/// 警示燈的點光源放在模型裡名稱含 "Beacon_L" / "Beacon_R" 的空物件位置。
/// SimpleVehicle.Create 會自動加上；方向燈讀同一台車的 RoadDriver.TurnSignal。
/// </summary>
public class VehicleLights : MonoBehaviour
{
    [Tooltip("-1 左、0 不打、1 右；有 RoadDriver 時以 RoadDriver 為準")]
    public int turn;
    [Tooltip("雙黃燈（報廢時自動打開）")]
    public bool hazard;
    [Tooltip("緊急車輛警示燈（救護拖吊車出勤）")]
    public bool beacons;

    [Header("亮度（乘在模型原本的發光顏色上，> 1 會有光暈）")]
    public float tailRunning = 0.25f;
    public float tailBrake = 3.5f;
    public float indicatorOn = 3f;
    public float indicatorOff = 0.03f;
    public float beaconOn = 4f;
    public float beaconOff = 0.04f;

    [Header("警示燈光源")]
    public Color beaconLightColor = new Color(1f, 0.08f, 0.05f);
    public float beaconLightIntensity = 8f;
    public float beaconLightRange = 16f;

    struct Slot { public Material m; public Color e; }
    readonly List<Slot> tails = new List<Slot>(), lefts = new List<Slot>(), rights = new List<Slot>(),
                        reds = new List<Slot>(), ambers = new List<Slot>();
    Light beaconL, beaconR;

    SimpleVehicle sv;
    RoadDriver rd;
    bool collected;
    float brakeHold;
    float phase;
    float lastTail = -1f;
    int lastL = -1, lastR = -1, lastRed = -1, lastAmber = -1;

    void Awake()
    {
        sv = GetComponent<SimpleVehicle>();
        phase = Random.value;   // 每台車方向燈不要同步閃
    }

    void Collect()
    {
        collected = true;
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            bool any = false;
            foreach (var m in r.sharedMaterials)
                if (m != null && IsLamp(m.name)) { any = true; break; }
            if (!any) continue;

            foreach (var m in r.materials)   // 每台車自己的材質副本
            {
                if (m == null) continue;
                string n = m.name;
                if (!IsLamp(n)) continue;
                Color e = m.HasProperty("_EmissionColor") ? m.GetColor("_EmissionColor") : Color.white;
                if (e.maxColorComponent < 0.01f && m.HasProperty("_BaseColor")) e = m.GetColor("_BaseColor");
                m.EnableKeyword("_EMISSION");
                var s = new Slot { m = m, e = e };
                if (n.Contains("Taillight")) tails.Add(s);
                else if (n.Contains("Indicator_L")) lefts.Add(s);
                else if (n.Contains("Indicator_R")) rights.Add(s);
                else if (n.Contains("IndicatorRed")) reds.Add(s);
                else if (n.Contains("IndicatorAmber")) ambers.Add(s);
            }
        }

        // 警示燈光源：左右各一顆，放在 Beacon 空物件的平均位置、略高一點（不要被車頂擋住）
        Vector3 l = Vector3.zero, r2 = Vector3.zero; int nl = 0, nr = 0;
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.Contains("Beacon_")) continue;
            Vector3 p = transform.InverseTransformPoint(t.position);
            if (t.name.Contains("Beacon_L")) { l += p; nl++; }
            else if (t.name.Contains("Beacon_R")) { r2 += p; nr++; }
        }
        if (nl > 0) beaconL = MakeLight("BeaconLight_L", l / nl);
        if (nr > 0) beaconR = MakeLight("BeaconLight_R", r2 / nr);
    }

    static bool IsLamp(string n) => n.Contains("Taillight") || n.Contains("Indicator_L") || n.Contains("Indicator_R")
                                  || n.Contains("IndicatorRed") || n.Contains("IndicatorAmber");

    Light MakeLight(string name, Vector3 local)
    {
        var g = new GameObject(name);
        g.transform.SetParent(transform, false);
        g.transform.localPosition = local + Vector3.up * 0.35f;
        var li = g.AddComponent<Light>();
        li.type = LightType.Point;
        li.color = beaconLightColor;
        li.intensity = beaconLightIntensity;
        li.range = beaconLightRange;
        li.shadows = LightShadows.None;
        li.renderMode = LightRenderMode.ForcePixel;
        li.enabled = false;
        return li;
    }

    void LateUpdate()
    {
        if (!collected) Collect();
        if (rd == null) rd = GetComponent<RoadDriver>();
        bool wrecked = sv != null && sv.Wrecked;

        // ── 煞車燈：有在踩就全亮，放開後留 0.15 秒免得閃爍 ──
        float b = sv != null && !wrecked ? sv.BrakeInput : 0f;
        if (b > 0.05f) brakeHold = 0.15f; else brakeHold -= Time.deltaTime;
        float tailK = wrecked ? tailRunning * 0.5f : brakeHold > 0f ? tailBrake : tailRunning;
        if (!Mathf.Approximately(tailK, lastTail)) { Apply(tails, tailK); lastTail = tailK; }

        // ── 方向燈 / 雙黃燈 ──
        int t = rd != null && rd.enabled && !wrecked ? rd.TurnSignal : turn;
        bool haz = hazard || wrecked;
        bool blink = Mathf.Repeat(Time.time + phase, 0.8f) < 0.42f;
        int lOn = blink && (haz || t < 0) ? 1 : 0;
        int rOn = blink && (haz || t > 0) ? 1 : 0;
        if (lOn != lastL) { Apply(lefts, lOn == 1 ? indicatorOn : indicatorOff); lastL = lOn; }
        if (rOn != lastR) { Apply(rights, rOn == 1 ? indicatorOn : indicatorOff); lastR = rOn; }

        // ── 警示燈：紅燈快閃、黃燈反相；點光源左右交替 ──
        int redOn = 0, amberOn = 0;
        bool lightL = false, lightR = false;
        if (beacons)
        {
            bool fast = Mathf.Repeat(Time.time, 0.44f) < 0.22f;
            redOn = fast ? 1 : 0;
            amberOn = fast ? 0 : 1;
            bool side = Mathf.Repeat(Time.time, 0.6f) < 0.3f;
            lightL = side; lightR = !side;
            if (beaconR == null) lightL = fast;
            if (beaconL == null) lightR = fast;
        }
        if (redOn != lastRed) { Apply(reds, redOn == 1 ? beaconOn : beaconOff); lastRed = redOn; }
        if (amberOn != lastAmber) { Apply(ambers, amberOn == 1 ? beaconOn * 0.8f : beaconOff); lastAmber = amberOn; }
        if (beaconL != null && beaconL.enabled != lightL) beaconL.enabled = lightL;
        if (beaconR != null && beaconR.enabled != lightR) beaconR.enabled = lightR;
    }

    static void Apply(List<Slot> list, float k)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i].m != null) list[i].m.SetColor("_EmissionColor", list[i].e * k);
    }
}
