using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 城市實測：把車廠帶過來的藍圖生成在車廠門口的路上，玩家親駕或交給 NPC（RoadDriver）開。
///   N   切換 玩家親駕 / NPC 自動
///   R   車翻了或卡住時，放回最近的車道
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
    Text modeText, statusText;
    Button modeBtn;
    FactoryExitCutscene cutscene;

    public Transform CarTransform => car != null ? car.VehicleTransform : null;
    public float CellSize => cityCellSize;
    public bool InCutscene => cutscene != null && cutscene.Playing;
    public VehicleDriver Car => car;
    public RoadDriver AI => ai;

    LevelRunner level;
    int goalNode = -1;

    public void SetPlayerInput(bool on)
    {
        if (playerInput != null) playerInput.enabled = on;
    }

    void Awake()
    {
        net = RoadNetwork.Instance;
        npc = TestDriveSession.NpcDrive;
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
        if (cityCellSize > 0.01f) car.topSpeed /= cityCellSize;
        car.showHud = true;
        playerInput = car.GetComponent<PlayerVehicleInput>();
        ai = car.gameObject.AddComponent<RoadDriver>();
        ai.enabled = false;
        ai.speedLimitKmh = 35f;
        ai.junctionPatience = 6f;   // 玩家的車不要在路口等太久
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
            var k = Keyboard.current;
            if (k != null && k.escapeKey.wasPressedThisFrame) cutscene.Skip();
            return;
        }

        if (traffic == null) traffic = FindFirstObjectByType<CityTraffic>();
        if (traffic != null) traffic.keepClearOf = CarTransform;
        if (orbit != null) orbit.followTarget = CarTransform;   // 方塊車撞斷時主車體會換

        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.nKey.wasPressedThisFrame) ToggleMode();
            if (kb.rKey.wasPressedThisFrame)
            {
                // 委託中按 R：整趟重來（乘客、事件都重置）
                if (level != null) TestDriveSession.GoToCity(TestDriveSession.Blueprint, npc);
                else Respawn();
            }
            if (kb.escapeKey.wasPressedThisFrame) Back();
        }

        if (statusText != null)
        {
            string s = "";
            if (car == null) s = "車子無法生成（藍圖有問題）";
            else if (level != null) s = "";
            else if (!car.IsOperational) s = "車子不能開了：" + (car.EngineCount == 0 ? "主車體沒有引擎" : "主車體沒有輪胎") + "\n按 R 放回車道，或按 Esc 回車廠修改";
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

    void Back()
    {
        TestDriveSession.BackToFactory();
    }

    // ───────── 介面 ─────────

    void BuildUI()
    {
        UiKit.EnsureEventSystem();
        canvas = UiKit.NewCanvas("CityTestDriveCanvas", 60);
        canvas.transform.SetParent(transform, false);

        var panel = UiKit.Panel(canvas.transform, "Panel", new Color(0.07f, 0.07f, 0.08f, 0.82f));
        UiKit.Anchor(panel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(430f, 330f));
        var pr = panel.rectTransform;

        var title = UiKit.Label(pr, "Title", level != null ? "委託實測" : "城市實測", 40, FontStyle.Bold, Color.white);
        UiKit.Anchor(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -16f), new Vector2(400f, 56f));

        modeBtn = UiKit.Button(pr, "ModeBtn", "", 28, new Color(0.16f, 0.17f, 0.19f, 0.95f));
        UiKit.Anchor((RectTransform)modeBtn.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -82f), new Vector2(390f, 64f));
        modeText = modeBtn.GetComponentInChildren<Text>();
        modeBtn.onClick.AddListener(ToggleMode);

        var help = UiKit.Label(pr, "Help",
            (level != null ? "N 切換駕駛　R 整趟重來　Esc 回車廠" : "N 切換駕駛　R 放回車道　Esc 回車廠") + "\nWASD 駕駛　Shift 煞車　Space 手煞車\n中鍵拖曳轉視角　滾輪縮放",
            21, FontStyle.Normal, new Color(1f, 1f, 1f, 0.8f), TextAnchor.UpperLeft);
        UiKit.Anchor(help.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -160f), new Vector2(390f, 90f));

        var back = UiKit.Button(pr, "BackBtn", "回車廠", 28, new Color(0.80f, 0.20f, 0.18f, 1f));
        UiKit.Anchor((RectTransform)back.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(390f, 58f));
        back.onClick.AddListener(Back);

        statusText = UiKit.Label(canvas.transform, "Status", "", 28, FontStyle.Bold, new Color(1f, 0.75f, 0.4f));
        UiKit.Anchor(statusText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, level != null ? -200f : -30f), new Vector2(900f, 90f));
    }
}
