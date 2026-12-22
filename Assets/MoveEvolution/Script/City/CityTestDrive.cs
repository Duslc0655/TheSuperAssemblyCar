using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 城市實測：把車廠帶過來的藍圖生成在車廠門口的路上，玩家親駕或交給 NPC（RoadDriver）開。
///   R   車翻了或卡住時，放回最近的車道（委託中：整趟重來）
///   Esc 回車廠（車子的配置會帶回去）
/// 剛到城市時先播出車廠的過場（FactoryExitCutscene），Esc 跳過。
/// 由 CityBootstrap 自動加上。
/// </summary>
public class CityTestDrive : MonoBehaviour
{
    public string spawnNear = "Factory_Parking";
    public float cameraDistance = 7f;     // 車子在城市縮小了，鏡頭也拉近
    [Tooltip("開到城市時一格多大（公尺）。車廠是 1 格 = 1 m，5 格寬的車會佔兩條車道，所以城市裡縮小。")]
    public float cityCellSize = VehicleProfile.CityCellSize;
    [Tooltip("到城市時先播「從車廠開到馬路上」的過場")]
    public bool playExitCutscene = true;

    VehicleDriver car;
    PlayerVehicleInput playerInput;
    RoadDriver ai;
    OrbitCamera orbit;
    CityTraffic traffic;
    RoadNetwork net;
    bool npc;

    Canvas canvas;
    GameObject drivePrompts;   // 手把的駕駛提示（開車時才顯示）
    GameObject driveKeys;      // 同一個位置：鍵盤的駕駛提示
    Text modeText, statusText;
    Button modeBtn;
    FactoryExitCutscene cutscene;

    public Transform CarTransform => car != null ? car.VehicleTransform : null;
    public float CellSize => cityCellSize;
    public bool InCutscene => cutscene != null && cutscene.Playing;
    public VehicleDriver Car => car;
    public RoadDriver AI => ai;

    LevelRunner level;
    /// <summary>目前的關卡（沒接委託是 null）；MusicPlayer 用。</summary>
    public LevelRunner Level => level;
    int goalNode = -1;

    public void SetPlayerInput(bool on)
    {
        if (playerInput != null) playerInput.enabled = on;
    }

    void Awake()
    {
        net = RoadNetwork.Instance;
        npc = false;   // 一律玩家親駕（拿掉 NPC 自動駕駛）
        TestDriveSession.GoingToCity = false;

        Vector3 pos; Quaternion rot;
        FindSpawn(out pos, out rot);
        SpawnCar(pos, rot);

        // 有接委託：加上關卡（路線、事件、乘客貨物判定、結算）
        var commission = TestDriveSession.CurrentCommission;
        if (commission != null && car != null)
        {
            level = gameObject.AddComponent<LevelRunner>();
            level.Setup(this, commission);
            goalNode = level.goalNode;
        }
        SetupCamera();
        BuildUI();
        ApplyMode();

        // 出車廠過場：播完才把車交給玩家／NPC
        if (playExitCutscene && car != null)
        {
            cutscene = gameObject.AddComponent<FactoryExitCutscene>();
            if (cutscene.Play(car.transform, pos, rot, cityCellSize, car.wheelScale, OnCutsceneDone))
            {
                if (orbit != null) orbit.enabled = false;
                if (canvas != null) canvas.enabled = false;
                if (playerInput != null) playerInput.enabled = false;
                if (ai != null) ai.enabled = false;
            }
        }
    }

    void OnCutsceneDone()
    {
        SetupCamera();
        if (orbit != null) orbit.enabled = true;
        if (canvas != null) canvas.enabled = true;
        ApplyMode();
    }

    // ───────── 生成 ─────────

    void FindSpawn(out Vector3 pos, out Quaternion rot)
    {
        // 出生在車廠東側大門口（也是出車過場的終點）
        if (FactoryExitCutscene.TryGetEnd(out pos, out rot)) return;

        Vector3 near = Vector3.zero;
        foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            if (r.name == spawnNear) { near = r.bounds.center; break; }
        LanePose(near, Vector3.zero, out pos, out rot);
    }

    // 最近車道上的一個點和行進方向
    bool LanePose(Vector3 near, Vector3 heading, out Vector3 pos, out Quaternion rot)
    {
        pos = near; rot = Quaternion.identity;
        if (net == null) return false;
        int idx;
        var route = RoadRoute.FromPosition(net, near, heading, 0.5f, 1f, out idx);
        if (route == null) return false;
        Vector3 p = route.Point(idx);
        Vector3 d = route.Point(idx + 1) - p; d.y = 0f;
        RaycastHit hit;
        if (Physics.Raycast(p + Vector3.up * 5f, Vector3.down, out hit, 15f, ~0, QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
        pos = p + Vector3.up * 0.05f;
        rot = d.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(d.normalized, Vector3.up) : Quaternion.identity;
        return true;
    }

    void SpawnCar(Vector3 pos, Quaternion rot)
    {
        if (car != null) Destroy(car.gameObject);
        car = VehicleFactory.Spawn(TestDriveSession.Blueprint, pos, rot, true, cityCellSize);
        if (car == null) { Debug.LogWarning("[CityTestDrive] 車子生成失敗：" + TestDriveSession.Blueprint?.name); return; }
        // 輪胎變小、同樣轉速會變慢，把輪胎最高轉速放大回來，讓極速和在車廠試駕時差不多
        if (cityCellSize > 0.01f) car.topSpeed /= cityCellSize / VehicleProfile.FactoryCellSize;   // 城市裡車子縮小，輪胎轉速要補回來
        car.showHud = true;
        playerInput = car.GetComponent<PlayerVehicleInput>();
        ai = car.gameObject.AddComponent<RoadDriver>();
        ai.enabled = false;
        ai.speedLimitKmh = 35f;
        ai.junctionPatience = 6f;   // 玩家的車不要在路口等太久
        // 沙盒（沒接委託）：座位上坐一個路人甲當駕駛，只有整台車報銷才會飛出去
        if (TestDriveSession.CurrentCommission == null) SandboxDriver.Attach(car, cityCellSize);
    }

    void Respawn()
    {
        if (car == null || car.VehicleTransform == null) return;
        Transform body = car.VehicleTransform;
        Vector3 pos; Quaternion rot;
        if (!LanePose(body.position, body.forward, out pos, out rot)) return;
        SpawnCar(pos, rot);
        ApplyMode();
    }

    void SetupCamera()
    {
        var cam = Camera.main;
        if (cam == null) return;
        var intro = FindFirstObjectByType<CameraIntro>();
        if (intro != null) intro.enabled = false;
        Transform body = CarTransform;
        if (body != null)
        {
            Vector3 back = -body.forward; back.y = 0f;
            cam.transform.position = body.position + back.normalized * cameraDistance + Vector3.up * cameraDistance * 0.45f;
            cam.transform.LookAt(body.position);
        }
        orbit = cam.GetComponent<OrbitCamera>();
        if (orbit == null) orbit = cam.gameObject.AddComponent<OrbitCamera>();
        orbit.distance = cameraDistance;
        orbit.maxDistance = 60f;
        orbit.chase = true;
        orbit.followTarget = body;
    }

    // ───────── 模式 ─────────

    void ApplyMode()
    {
        if (car == null) return;
        if (level != null && level.Finished) return;
        if (playerInput != null) playerInput.enabled = !npc;
        if (ai != null)
        {
            if (npc)
            {
                Transform body = car.VehicleTransform;
                var prof = RoadDriver.ProfileFor(car);
                int idx = 0;
                var route = body != null && net != null
                    ? RoadRoute.FromPosition(net, body.position, body.forward, 0.5f, prof.size.x * 0.5f, out idx)
                    : null;
                if (route != null)
                {
                    if (goalNode >= 0) route.goalNode = goalNode;
                    ai.Init(car, route, idx, prof);
                    ai.enabled = true;
                }
                else ai.enabled = false;
            }
            else ai.enabled = false;
        }
        if (modeText != null) modeText.text = npc ? "駕駛：NPC 自動" : "駕駛：玩家親駕";
    }

    void Update()
    {
        // 過場中：Esc 跳過，其他按鍵不理
        if (cutscene != null && cutscene.Playing)
        {
            if (GameInput.BackPressed) cutscene.Skip();   // Esc／手把 Start
            return;
        }

        if (drivePrompts != null && drivePrompts.activeSelf != (PlayerVehicleInput.ActiveCount > 0)) drivePrompts.SetActive(PlayerVehicleInput.ActiveCount > 0);
        if (driveKeys != null && driveKeys.activeSelf != (PlayerVehicleInput.ActiveCount > 0)) driveKeys.SetActive(PlayerVehicleInput.ActiveCount > 0);

        if (traffic == null) traffic = FindFirstObjectByType<CityTraffic>();
        if (traffic != null) traffic.keepClearOf = CarTransform;
        if (orbit != null) orbit.followTarget = CarTransform;   // 方塊車撞斷時主車體會換

        // 回車廠的確認框開著：其他按鍵先不理（返回鍵由確認框自己處理＝取消）
        if (returnConfirm != null) return;

        // 鍵盤 N／R／Esc，手把 View／Y／Start
        {
            if (GameInput.ResetPressed)
            {
                // 委託中按 R：整趟重來（乘客、事件都重置）
                if (level != null) TestDriveSession.GoToCity(TestDriveSession.Blueprint, npc);
                else Respawn();
            }
            if (GameInput.BackPressed) Back();
        }

        if (statusText != null)
        {
            string s = "";
            if (car == null) s = "車子無法生成（藍圖有問題）";
            else if (level != null) s = "";
            else if (!car.IsOperational) s = "車子不能開了：" + (car.EngineCount == 0 ? "主車體沒有引擎" : "主車體沒有輪胎") + (GamepadNav.PadMode ? "\n按三角鍵放回車道，或按 Options 回車廠修改" : "\n按 R 放回車道，或按 Esc 回車廠修改");   // 跟著現在用手把還是鍵盤
            else if (npc && ai != null && ai.WaitingAtJunction) s = "NPC：路口有其他方向的車，等待中";
            statusText.text = s;
        }
    }

    void ToggleMode()
    {
        npc = !npc;
        TestDriveSession.NpcDrive = npc;
        ApplyMode();
    }

    GameObject returnConfirm;
    float pausedScale = -1f;

    /// <summary>
    /// 回車廠。接委託時（還沒過關）要先確認：消耗 1 個齒輪，失敗過一次就是免費（0 個）。
    /// 確認框開著時遊戲暫停。齒輪用完不懲罰（只是拿不到齒輪挑戰獎勵）。
    /// </summary>
    void Back()
    {
        var c = TestDriveSession.CurrentCommission;
        if (c == null || level == null || (level.Finished && level.Success)) { TestDriveSession.BackToFactory(); return; }
        if (returnConfirm != null) return;
        if (!level.Finished) { pausedScale = Time.timeScale; Time.timeScale = 0f; }
        returnConfirm = GearUi.Confirm(canvas.transform, PlayerProgress.Gears(c.id), PlayerProgress.ReturnCost(c.id), () =>
        {
            Unpause();
            PlayerProgress.SpendReturn(c.id);
            TestDriveSession.BackToFactory();
        }, () => { returnConfirm = null; Unpause(); });
    }

    void Unpause()
    {
        if (pausedScale >= 0f) { Time.timeScale = pausedScale; pausedScale = -1f; }
    }

    // ───────── 介面（精簡：駕駛模式＋一行按鍵提示＋回車廠） ─────────

    void BuildUI()
    {
        UiKit.EnsureEventSystem();
        canvas = UiKit.NewCanvas("CityTestDriveCanvas", 60);
        canvas.transform.SetParent(transform, false);

        var panel = UiKit.Panel(canvas.transform, "Panel", new Color(0.07f, 0.07f, 0.08f, 0.72f));
        UiKit.Anchor(panel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(360f, 70f));   // 拿掉駕駛模式按鈕後變矮
        var pr = panel.rectTransform;

        modeBtn = UiKit.Button(pr, "ModeBtn", "", 26, new Color(0.16f, 0.17f, 0.19f, 0.95f));
        UiKit.Anchor((RectTransform)modeBtn.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(340f, 54f));
        modeText = modeBtn.GetComponentInChildren<Text>();
        modeBtn.onClick.AddListener(ToggleMode);
        modeBtn.gameObject.SetActive(false);   // 拿掉玩家／NPC 切換

        const string K = "<color=#ffd27a>";
        var help = UiKit.Label(pr, "Help",
            K + "R</color>　" + (level != null ? "重來" : "放回車道"),   // 切換駕駛看按鈕角落的 N；手把的 Y 由下面的 PadPrompts 顯示
            20, FontStyle.Normal, new Color(1f, 1f, 1f, 0.85f), TextAnchor.MiddleLeft);
        help.supportRichText = true;
        UiKit.Anchor(help.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(14f, 8f), new Vector2(200f, 52f));

        var back = UiKit.Button(pr, "BackBtn", "回車廠", 20, new Color(0.80f, 0.20f, 0.18f, 1f));   // 按鍵畫在角落（手把 Options／鍵盤 Esc）
        UiKit.Anchor((RectTransform)back.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-10f, 12f), new Vector2(140f, 44f));
        back.onClick.AddListener(Back);
        UiPics.AddToButton(back, UiPics.Back, 28f);
        PadGlyph.Badges(back, PadBtn.Start, "Esc", 32f);
        // 手把：左下那行按鍵說明換成圖示提示
        PadOnly.Add(help.gameObject, true);
        var pp = new PadPrompts(pr, "PadPrompts", 32f, 0f);
        pp.root.anchorMin = pp.root.anchorMax = new Vector2(0f, 0f);
        pp.root.sizeDelta = new Vector2(0f, 36f);
        pp.root.anchoredPosition = new Vector2(16f, 34f);
        pp.Set(new List<PadPrompts.Item> { new PadPrompts.Item(level != null ? "重來" : "放回車道", PadBtn.Y) });

        // 手把：右上角的駕駛提示（直的一排；PadPrompts 直排是第一項在最下面，所以倒過來放，油門在最上面）
        var dp = new PadPrompts(canvas.transform, "DrivePrompts", 34f, 1f, true, true);
        dp.root.anchorMin = dp.root.anchorMax = new Vector2(1f, 1f);
        dp.root.sizeDelta = Vector2.zero;
        dp.root.anchoredPosition = new Vector2(-28f, -(28f + 4 * 42f + 34f));
        dp.Set(new List<PadPrompts.Item> {
            new PadPrompts.Item("視角", PadBtn.RStick), new PadPrompts.Item("手煞車", PadBtn.A), new PadPrompts.Item("轉向", PadBtn.LStick),
            new PadPrompts.Item("煞車／倒車", PadBtn.LT), new PadPrompts.Item("油門", PadBtn.RT) });
        drivePrompts = dp.root.gameObject;

        // 鍵盤：同一個位置（右上角）的駕駛提示
        var dk = new PadPrompts(canvas.transform, "DriveKeys", 34f, 1f, false, true);
        dk.root.anchorMin = dk.root.anchorMax = new Vector2(1f, 1f);
        dk.root.sizeDelta = Vector2.zero;
        dk.root.anchoredPosition = new Vector2(-28f, -(28f + 3 * 42f + 34f));
        dk.Set(new List<PadPrompts.Item> {
            new PadPrompts.Item("手煞車", new[] { "Space" }), new PadPrompts.Item("轉向", new[] { "A", "D" }),
            new PadPrompts.Item("煞車／倒車", new[] { "S" }), new PadPrompts.Item("油門", new[] { "W" }) });
        driveKeys = dk.root.gameObject;

        statusText = UiKit.Label(canvas.transform, "Status", "", 28, FontStyle.Bold, new Color(1f, 0.75f, 0.4f));
        UiKit.Anchor(statusText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, level != null ? -200f : -30f), new Vector2(900f, 90f));
    }
}
