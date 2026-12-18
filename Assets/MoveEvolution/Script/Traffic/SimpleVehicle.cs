using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// NPC 用的輕量街機車輛：一個剛體 + 一個碰撞盒，實作 IVehicleController。
/// 沒速度就不能轉彎；受到夠大的撞擊會報廢（翻車、失去控制）。
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class SimpleVehicle : MonoBehaviour, IVehicleController
{
    public VehicleSpec spec;
    public float grip = 8f;          // 側向抓地，越大越不會滑
    public bool Wrecked { get; private set; }
    public float WreckAge { get; private set; }

    Rigidbody rb;
    BoxCollider box;
    NpcDamage damage;   // 損毀外觀（凹陷、碎片、輪子飛出、冒煙）
    float throttle, steer, brake;
    bool handbrake;

    // ---- IVehicleController ----
    public void SetInput(float t, float s, float b, bool hb = false)
    {
        throttle = Mathf.Clamp(t, -1f, 1f);
        steer = Mathf.Clamp(s, -1f, 1f);
        brake = Mathf.Clamp01(b);
        handbrake = hb;
    }
    public Transform VehicleTransform => this != null ? transform : null;
    public float CurrentSpeedKmh => rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f;
    public float EstimatedMaxSpeedKmh => Wrecked ? 0f : spec.maxSpeedKmh;
    public float TotalMass => rb != null ? rb.mass : spec.mass;
    public bool IsOperational => !Wrecked;
    public Bounds LocalBounds => new Bounds(Vector3.zero, spec.size);
    public float ForwardSpeed => rb != null ? Vector3.Dot(rb.linearVelocity, transform.forward) : 0f;
    public Rigidbody Body => rb;
    /// <summary>目前的煞車輸入（0~1，手煞車算 1），給煞車燈用。</summary>
    public float BrakeInput => handbrake ? 1f : brake;

    // ---- 建立 ----
    public static SimpleVehicle Create(VehicleKind kind, Vector3 pos, Quaternion rot)
    {
        var spec = VehicleSpec.Get(kind);
        var go = new GameObject("NPC_" + kind);
        go.transform.SetPositionAndRotation(pos, rot);

        var rb = go.AddComponent<Rigidbody>();
        rb.mass = spec.mass;
        rb.constraints = RigidbodyConstraints.None;   // 前後/左右傾斜交給 AlignToGround() 控制，才會貼著坡面
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        var box = go.AddComponent<BoxCollider>();
        box.size = spec.size;
        box.sharedMaterial = new PhysicsMaterial("npc_slide") { dynamicFriction = 0f, staticFriction = 0f, frictionCombine = PhysicsMaterialCombine.Minimum, bounciness = 0f };

        var v = go.AddComponent<SimpleVehicle>();
        v.spec = spec;
        v.rb = rb;
        v.box = box;
        v.BuildVisual();
        go.AddComponent<VehicleLights>();   // 煞車燈、方向燈、報廢雙黃燈
        if (kind != VehicleKind.TowAmbulance)   // 救護拖吊車撞不壞，不用損毀外觀
        {
            v.damage = go.AddComponent<NpcDamage>();
            v.damage.Init(v);
        }
        return v;
    }

    void Awake()
    {
        if (rb == null) rb = GetComponent<Rigidbody>();
        if (box == null) box = GetComponent<BoxCollider>();
    }

    void BuildVisual()
    {
        if (!string.IsNullOrEmpty(spec.model) && TryBuildModel(spec.model, spec.wheelRadius))   // 有模型就用模型，沒有就退回方塊
        {
            if (spec.kind == VehicleKind.Motorcycle || spec.kind == VehicleKind.Bicycle)
            {
                // 騎士先用膠囊代替，坐在模型的 RiderSeat 標記上（每款外觀座墊位置不同）
                Vector3 seat = riderSeat != null ? transform.InverseTransformPoint(riderSeat.position) : new Vector3(0f, 0.28f, -0.30f);
                if (!SpawnRider(seat))   // 有路人 NPC 模型就用模型（撞車會變 ragdoll），沒有才用膠囊
                    Part(PrimitiveType.Capsule, seat + new Vector3(0f, 0.38f, 0f), new Vector3(0.4f, 0.38f, 0.35f), new Color(0.2f, 0.2f, 0.25f));
            }
            return;
        }

        Color c = spec.color;
        Color dark = new Color(0.1f, 0.1f, 0.1f);
        Vector3 s = spec.size;
        switch (spec.kind)
        {
            case VehicleKind.Bicycle:
                Part(PrimitiveType.Cube, new Vector3(0, -0.1f, 0), new Vector3(0.08f, 0.08f, 1.2f), c);
                Part(PrimitiveType.Cylinder, new Vector3(0, -0.3f, 0.65f), new Vector3(0.7f, 0.04f, 0.7f), dark, new Vector3(0, 0, 90));
                Part(PrimitiveType.Cylinder, new Vector3(0, -0.3f, -0.65f), new Vector3(0.7f, 0.04f, 0.7f), dark, new Vector3(0, 0, 90));
                Part(PrimitiveType.Capsule, new Vector3(0, 0.3f, -0.1f), new Vector3(0.35f, 0.4f, 0.35f), new Color(0.9f, 0.8f, 0.7f));
                break;
            case VehicleKind.Motorcycle:
                Part(PrimitiveType.Cube, new Vector3(0, -0.1f, 0), new Vector3(0.3f, 0.3f, 1.2f), c);
                Part(PrimitiveType.Cylinder, new Vector3(0, -0.35f, 0.7f), new Vector3(0.55f, 0.1f, 0.55f), dark, new Vector3(0, 0, 90));
                Part(PrimitiveType.Cylinder, new Vector3(0, -0.35f, -0.7f), new Vector3(0.55f, 0.1f, 0.55f), dark, new Vector3(0, 0, 90));
                Part(PrimitiveType.Capsule, new Vector3(0, 0.3f, -0.1f), new Vector3(0.4f, 0.45f, 0.4f), new Color(0.2f, 0.2f, 0.25f));
                break;
            default:
                Part(PrimitiveType.Cube, new Vector3(0, -0.15f, 0), new Vector3(s.x, 0.6f, s.z), c);
                Part(PrimitiveType.Cube, new Vector3(0, 0.35f, -0.2f), new Vector3(s.x * 0.9f, 0.5f, s.z * 0.5f), c * 0.8f);
                float wx = s.x * 0.5f, wz = s.z * 0.32f;
                foreach (var p in new[] { new Vector2(wx, wz), new Vector2(-wx, wz), new Vector2(wx, -wz), new Vector2(-wx, -wz) })
                    Part(PrimitiveType.Cylinder, new Vector3(p.x, -0.45f, p.y), new Vector3(0.7f, 0.12f, 0.7f), dark, new Vector3(0, 0, 90));
                break;
        }
    }

    // ---- 模型版外觀（Assets/MoveEvolution/Resources/Vehicles/*.fbx） ----
    static readonly Color[] SedanPaints = {
        new Color(0.62f, 0.64f, 0.67f), // 銀
        new Color(0.92f, 0.92f, 0.90f), // 白
        new Color(0.06f, 0.06f, 0.07f), // 黑
        new Color(0.35f, 0.36f, 0.38f), // 深灰
        new Color(0.60f, 0.06f, 0.06f), // 紅
        new Color(0.10f, 0.22f, 0.45f), // 藍
    };
    static readonly Color[] TruckPaints = {
        new Color(0.10f, 0.25f, 0.52f), // 藍
        new Color(0.16f, 0.34f, 0.20f), // 軍綠
        new Color(0.55f, 0.10f, 0.07f), // 紅
        new Color(0.80f, 0.74f, 0.58f), // 米白
        new Color(0.40f, 0.42f, 0.44f), // 灰
    };

    static readonly Color[] BusPaints = {   // 公車只換色帶，車身維持白色
        new Color(0.10f, 0.42f, 0.78f), // 藍
        new Color(0.12f, 0.55f, 0.28f), // 綠
        new Color(0.78f, 0.12f, 0.10f), // 紅
        new Color(0.95f, 0.50f, 0.08f), // 橘
        new Color(0.45f, 0.20f, 0.60f), // 紫
    };

    static readonly Color[] MotoPaints = {
        new Color(0.92f, 0.93f, 0.94f), // 白
        new Color(0.06f, 0.06f, 0.07f), // 黑
        new Color(0.70f, 0.08f, 0.06f), // 紅
        new Color(0.12f, 0.30f, 0.70f), // 藍
        new Color(0.95f, 0.75f, 0.10f), // 黃
        new Color(0.45f, 0.47f, 0.50f), // 灰
    };

    static readonly Color[] BikePaints = {   // 腳踏車只換土除/輪蓋顏色，車架維持白色
        new Color(0.98f, 0.78f, 0.08f), // 黃
        new Color(0.95f, 0.45f, 0.08f), // 橘
        new Color(0.35f, 0.70f, 0.25f), // 綠
        new Color(0.20f, 0.50f, 0.85f), // 藍
    };

    Transform[] wheelSteer, wheelSpin;
    bool[] wheelFront;
    float wheelRadius = 0.34f, wheelAngle;

    Transform riderSeat;

    bool TryBuildModel(string resPaths, float radius)
    {
        // 多款外觀（skin）用 | 分隔，隨機挑一款；同一車型物理都一樣
        var options = resPaths.Split('|');
        string resPath = options[Random.Range(0, options.Length)].Trim();
        var prefab = Resources.Load<GameObject>(resPath);
        if (prefab == null) return false;
        var m = Instantiate(prefab, transform);
        m.name = "Model";
        m.transform.localPosition = Vector3.zero;
        m.transform.localRotation = Quaternion.identity;
        m.transform.localScale = Vector3.one;

        // 找輪子：名稱含 "Wheel_" 的網格；"Wheel_F" 開頭的是前輪（會轉向）
        var wheels = new System.Collections.Generic.List<Transform>();
        foreach (var mf in m.GetComponentsInChildren<MeshFilter>(true))
            if (mf.name.Contains("Wheel_")) wheels.Add(mf.transform);

        foreach (var t in m.GetComponentsInChildren<Transform>(true))
            if (t.name.Contains("RiderSeat")) { riderSeat = t; break; }

        // 輪子半徑直接從模型量，每款外觀輪子大小不同也不會轉錯速度
        foreach (var w in wheels)
        {
            var mf = w.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            Vector3 e = Vector3.Scale(mf.sharedMesh.bounds.extents, w.lossyScale);
            float r = Mathf.Max(e.y, e.z);
            if (r > 0.05f) radius = r;
            break;
        }

        // 匯入軸向保險：前輪應該在車頭 (+Z)，不是的話整個模型轉 180°
        foreach (var w in wheels)
            if (w.name.Contains("Wheel_F"))
            {
                if (transform.InverseTransformPoint(w.position).z < 0f)
                    m.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                break;
            }

        // 每台車用自己的材質副本（報廢變暗才不會影響別台），並隨機車漆顏色
        var palette = spec.kind == VehicleKind.Truck ? TruckPaints
                    : spec.kind == VehicleKind.Bus ? BusPaints
                    : spec.kind == VehicleKind.Motorcycle ? MotoPaints
                    : spec.kind == VehicleKind.Bicycle ? BikePaints
                    : spec.kind == VehicleKind.TowAmbulance ? null : SedanPaints;   // 救護拖吊車照模型原本的配色
        if (palette != null)
        {
            Color paint = palette[Random.Range(0, palette.Length)];
            foreach (var r in m.GetComponentsInChildren<Renderer>())
                foreach (var mat in r.materials)
                    if (mat.name.Contains("_Paint")) SetMatColor(mat, paint);
        }

        // 輪子：Steer（左右擺）→ Spin（滾動）→ 原本的輪子網格
        int n = wheels.Count;
        wheelSteer = new Transform[n];
        wheelSpin = new Transform[n];
        wheelFront = new bool[n];
        for (int i = 0; i < n; i++)
        {
            var w = wheels[i];
            var steerT = new GameObject(w.name + "_Steer").transform;
            steerT.SetParent(w.parent, false);
            steerT.SetPositionAndRotation(w.position, transform.rotation);
            var spinT = new GameObject(w.name + "_Spin").transform;
            spinT.SetParent(steerT, false);
            w.SetParent(spinT, true);
            wheelSteer[i] = steerT;
            wheelSpin[i] = spinT;
            wheelFront[i] = w.name.Contains("Wheel_F");
        }
        wheelRadius = Mathf.Max(0.1f, radius);
        return true;
    }

    void LateUpdate()
    {
        if (wheelSpin == null) return;
        float v = Wrecked ? 0f : ForwardSpeed;
        wheelAngle = Mathf.Repeat(wheelAngle + v / wheelRadius * Mathf.Rad2Deg * Time.deltaTime, 360f);
        float steerDeg = Wrecked ? 0f : steer * spec.maxSteerDeg;
        for (int i = 0; i < wheelSpin.Length; i++)
        {
            wheelSteer[i].rotation = transform.rotation * Quaternion.Euler(0f, wheelFront[i] ? steerDeg : 0f, 0f);
            wheelSpin[i].localRotation = Quaternion.Euler(wheelAngle, 0f, 0f);
        }
    }

    static void SetMatColor(Material m, Color col)
    {
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
        m.color = col;
    }

    // ───────── 3D 騎士（路人 NPC）─────────
    static GameObject riderPrefab; static bool riderLoaded;
    static readonly Color[] ShirtCols = { new Color(0.85f,0.85f,0.83f), new Color(0.15f,0.15f,0.17f), new Color(0.2f,0.35f,0.6f), new Color(0.65f,0.15f,0.15f), new Color(0.25f,0.5f,0.3f), new Color(0.9f,0.75f,0.3f), new Color(0.55f,0.57f,0.6f), new Color(0.5f,0.35f,0.6f) };
    static readonly Color[] PantsCols = { new Color(0.18f,0.24f,0.4f), new Color(0.12f,0.12f,0.13f), new Color(0.4f,0.42f,0.45f), new Color(0.55f,0.48f,0.35f), new Color(0.25f,0.3f,0.35f) };
    static readonly Color[] SkinCols = { new Color(0.96f,0.8f,0.68f), new Color(0.88f,0.7f,0.56f), new Color(0.76f,0.58f,0.44f), new Color(0.6f,0.44f,0.32f) };
    static readonly Color[] HairCols = { new Color(0.08f,0.07f,0.07f), new Color(0.22f,0.15f,0.1f), new Color(0.5f,0.5f,0.5f), new Color(0.15f,0.12f,0.1f) };

    bool SpawnRider(Vector3 seatLocal)
    {
        if (!riderLoaded) { riderPrefab = Resources.Load<GameObject>("Characters/NPC_Generic"); riderLoaded = true; }
        if (riderPrefab == null) return false;
        // 先生在關閉的空物件底下，擺好大小位置才啟用（物理關節照最後的尺寸建）
        var holder = new GameObject("RiderHolder"); holder.SetActive(false); holder.transform.SetParent(transform, false);
        var av = Instantiate(riderPrefab, holder.transform);
        var pa = av.GetComponent<PassengerAvatar>();
        float s = Random.Range(0.93f, 1.05f);
        Vector3 ls = transform.lossyScale; float k = Mathf.Max(1e-4f, ls.y);
        av.transform.localScale = Vector3.one * (s / k);
        av.transform.localRotation = Quaternion.identity;
        av.transform.localPosition = seatLocal - Vector3.up * (pa.seatHeight * s / k);
        if (spec.kind == VehicleKind.Motorcycle) PutOnHelmet(av.transform);   // 機車騎士戴安全帽；腳踏車不用
        av.transform.SetParent(transform, false);
        Destroy(holder);
        av.name = "Rider";
        if (pa.animator) pa.animator.cullingMode = AnimatorCullingMode.CullCompletely;   // 路上很多台：看不到就不算動畫
        RandomLook(av);   // 每個人隨機換衣服、褲子、膚色、髮色
        // 手抓龍頭：車身網格裡「座位前方、最高的那一圈」頂點，左右兩端當握把
        Vector3 gl, gr;
        if (FindGrips(seatLocal, out gl, out gr))
        {
            var tl = new GameObject("Grip_L").transform; tl.SetParent(transform, false); tl.localPosition = gl;
            var tr = new GameObject("Grip_R").transform; tr.SetParent(transform, false); tr.localPosition = gr;
            pa.SetHands(tl, tr, null, null);
        }
        return true;
    }

    /// <summary>路人 NPC 模型隨機換衣服、褲子、膚色、髮色（騎士、被抬出來的汽車駕駛都用）。</summary>
    public static void RandomLook(GameObject av)
    {
        var smr = av.GetComponentInChildren<SkinnedMeshRenderer>();
        if (smr != null)
        {
            var mats = smr.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                string nm = mats[i].name; Color? col = null;
                if (nm.Contains("Shirt")) col = ShirtCols[Random.Range(0, ShirtCols.Length)];
                else if (nm.Contains("Pants")) col = PantsCols[Random.Range(0, PantsCols.Length)];
                else if (nm.Contains("Skin")) col = SkinCols[Random.Range(0, SkinCols.Length)];
                else if (nm.Contains("Hair")) col = HairCols[Random.Range(0, HairCols.Length)];
                if (col == null) continue;
                var mpb = new MaterialPropertyBlock(); smr.GetPropertyBlock(mpb, i);
                mpb.SetColor("_BaseColor", col.Value); mpb.SetColor("_Color", col.Value);
                smr.SetPropertyBlock(mpb, i);
            }
        }
    }

    // 安全帽：西瓜皮 40%、3/4 罩 30%、全罩 30%，隨機顏色。掛在頭骨上，摔車 ragdoll 也會跟著頭飛
    static GameObject helmetSet; static bool helmetLoaded;
    static readonly Color[] HelmetCols = { new Color(0.95f,0.95f,0.93f), new Color(0.08f,0.08f,0.09f), new Color(0.8f,0.12f,0.12f), new Color(0.15f,0.3f,0.7f), new Color(0.95f,0.8f,0.15f), new Color(0.7f,0.72f,0.75f), new Color(0.95f,0.55f,0.7f), new Color(0.2f,0.6f,0.3f), new Color(0.95f,0.5f,0.1f) };
    void PutOnHelmet(Transform rider)
    {
        if (!helmetLoaded) { helmetSet = Resources.Load<GameObject>("Characters/NPC_Helmets"); helmetLoaded = true; }
        if (helmetSet == null) return;
        Transform head = null;
        foreach (var t in rider.GetComponentsInChildren<Transform>(true)) if (t.name == "Head") { head = t; break; }
        if (head == null) return;
        float r = Random.value;
        string pick = r < 0.4f ? "Helmet_Half" : r < 0.7f ? "Helmet_Open" : "Helmet_Full";
        // 安全帽跟身體用同一個座標匯出：先對齊人物原點（靜止姿勢），再掛到頭骨上
        var set = Instantiate(helmetSet, rider, false);
        set.transform.localPosition = Vector3.zero; set.transform.localRotation = Quaternion.identity; set.transform.localScale = Vector3.one;
        Transform chosen = set.transform.Find(pick);
        if (chosen != null)
        {
            chosen.SetParent(head, true);
            chosen.name = "Helmet";
            var rend = chosen.GetComponent<Renderer>();
            if (rend != null)
            {
                Color col = HelmetCols[Random.Range(0, HelmetCols.Length)];
                var mats = rend.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !mats[i].name.Contains("Shell")) continue;
                    var mpb = new MaterialPropertyBlock(); rend.GetPropertyBlock(mpb, i);
                    mpb.SetColor("_BaseColor", col); mpb.SetColor("_Color", col); rend.SetPropertyBlock(mpb, i);
                }
            }
        }
        set.SetActive(false); Destroy(set);
    }

    bool FindGrips(Vector3 seatLocal, out Vector3 left, out Vector3 right)
    {
        left = right = Vector3.zero;
        MeshFilter body = null; float best = 0f;
        foreach (var mf in GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || mf.name.Contains("Wheel") || !mf.sharedMesh.isReadable) continue;
            float sz = mf.sharedMesh.bounds.size.sqrMagnitude; if (sz > best) { best = sz; body = mf; }
        }
        if (body == null) return false;
        var vs = body.sharedMesh.vertices; var pts = new List<Vector3>(vs.Length);
        foreach (var v in vs) { var p = transform.InverseTransformPoint(body.transform.TransformPoint(v)); if (p.z > seatLocal.z + 0.2f) pts.Add(p); }
        if (pts.Count == 0) return false;
        float top = float.MinValue; foreach (var p in pts) top = Mathf.Max(top, p.y);
        bool any = false;
        foreach (var p in pts)
        {
            if (p.y < top - 0.08f) continue;
            if (!any || p.x < left.x) left = p;
            if (!any || p.x > right.x) right = p;
            any = true;
        }
        if (!any || right.x - left.x < 0.2f) return false;   // 太窄就不是龍頭
        left.x += 0.04f; right.x -= 0.04f;   // 抓在握把上，不是最尾端
        left.x = Mathf.Max(left.x, -0.30f); right.x = Mathf.Min(right.x, 0.30f);   // 最寬的可能是後照鏡：手最多張開到左右 30 cm
        return true;
    }

    void Part(PrimitiveType t, Vector3 lp, Vector3 ls, Color col, Vector3 euler = default)
    {
        var g = GameObject.CreatePrimitive(t);
        var c = g.GetComponent<Collider>();
        if (c != null) DestroyImmediate(c);
        g.transform.SetParent(transform, false);
        g.transform.localPosition = lp;
        g.transform.localScale = ls;
        g.transform.localEulerAngles = euler;
        SetColor(g.GetComponent<Renderer>(), col);
    }

    static void SetColor(Renderer r, Color col)
    {
        var sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        var m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
        m.color = col;
        r.sharedMaterial = m;
    }

    // ---- 物理 ----
    void FixedUpdate()
    {
        if (Wrecked) { WreckAge += Time.fixedDeltaTime; return; }
        float dt = Time.fixedDeltaTime;
        Vector3 v = rb.linearVelocity;
        Vector3 fwd = transform.forward;
        Vector3 right = transform.right;
        float f = Vector3.Dot(v, fwd);
        float lat = Vector3.Dot(v, right);
        float maxV = spec.maxSpeedKmh / 3.6f;

        // 縱向
        if (throttle > 0f && f < maxV) f += throttle * spec.accel * dt;
        else if (throttle < 0f && f > -maxV * 0.3f) f += throttle * spec.accel * dt;
        float brk = brake * spec.brake + (handbrake ? spec.brake * 1.5f : 0f);
        if (brk > 0f) f = Mathf.MoveTowards(f, 0f, brk * dt);
        f = Mathf.MoveTowards(f, 0f, 0.3f * dt); // 滾動阻力

        // 側向抓地
        lat *= Mathf.Max(0f, 1f - grip * dt);

        // 垂直於車身的速度（重力、上下坡）原樣保留
        Vector3 up = transform.up;
        rb.linearVelocity = fwd * f + right * lat + up * Vector3.Dot(v, up);

        // 轉向：速度越慢越轉不動，停住完全不轉
        float yaw = f / spec.wheelbase * Mathf.Tan(steer * spec.maxSteerDeg * Mathf.Deg2Rad);
        rb.angularVelocity = up * yaw + AlignToGround();
        lastVel = rb.linearVelocity;
    }

    // ---- 貼地：四個輪子位置往下打射線，算出地面法線，讓車身慢慢對齊坡面 ----
    static readonly RaycastHit[] groundHits = new RaycastHit[8];
    const float AlignGain = 10f;          // 越大貼得越快（1/秒）
    const float AirGain = 2f;             // 騰空時慢慢回正
    const float MaxTiltDeg = 35f;         // 超過這個坡度當作牆，不跟

    Vector3 AlignToGround()
    {
        Vector3 s = spec.size;
        float hx = s.x * 0.4f, hz = Mathf.Min(spec.wheelbase * 0.5f, s.z * 0.45f);
        Vector3 pFL, pFR, pRL, pRR;
        bool ok = Ground(new Vector3(-hx, 0f, hz), out pFL) & Ground(new Vector3(hx, 0f, hz), out pFR)
                & Ground(new Vector3(-hx, 0f, -hz), out pRL) & Ground(new Vector3(hx, 0f, -hz), out pRR);

        Vector3 n = Vector3.up;
        float gain = AirGain;
        if (ok)
        {
            Vector3 along = (pFL + pFR) - (pRL + pRR);
            Vector3 across = (pFR + pRR) - (pFL + pRL);
            Vector3 c = Vector3.Cross(along, across);
            if (c.sqrMagnitude > 1e-6f)
            {
                c.Normalize();
                if (Vector3.Angle(c, Vector3.up) <= MaxTiltDeg) { n = c; gain = AlignGain; }
            }
        }

        Vector3 fwdOnGround = Vector3.ProjectOnPlane(transform.forward, n);
        if (fwdOnGround.sqrMagnitude < 1e-4f) return Vector3.zero;
        Quaternion target = Quaternion.LookRotation(fwdOnGround.normalized, n);
        Quaternion delta = target * Quaternion.Inverse(rb.rotation);
        delta.ToAngleAxis(out float ang, out Vector3 axis);
        if (float.IsNaN(axis.x) || float.IsInfinity(axis.x)) return Vector3.zero;
        if (ang > 180f) ang -= 360f;
        Vector3 w = axis * (ang * Mathf.Deg2Rad * gain);
        w -= Vector3.Project(w, transform.up);              // 轉向由 yaw 負責，這裡只管傾斜
        return Vector3.ClampMagnitude(w, 3f);
    }

    // 從車身上方往下找地面；忽略自己和其他會動的物體（別台車、玩家車）
    bool Ground(Vector3 local, out Vector3 point)
    {
        Vector3 origin = transform.TransformPoint(local) + Vector3.up * (spec.size.y * 0.5f + 0.3f);
        float maxDist = spec.size.y + 1.2f;
        int n = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, maxDist, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue; point = Vector3.zero;
        for (int i = 0; i < n; i++)
        {
            var h = groundHits[i];
            if (h.collider.attachedRigidbody != null) continue;
            if (h.distance < best) { best = h.distance; point = h.point; }
        }
        return best < float.MaxValue;
    }

    // ---- 兩輪車碰到靜態物（路面、路緣）：不高的檻直接騎上去，從檻上下來落地也不算撞 ----
    // 被會動的東西（玩家車、別台 NPC、掉下來的東西）撞到、撞到牆或柱子這類高的東西，還是照原本的脆弱度。
    const float MaxStepHeight = 0.32f;    // 騎得上去的檻最高多高（公尺）。城市的人行道路緣量起來約 0.26～0.27
    const float LandingCrashDV = 5f;      // 落地時速度變化超過這個才算摔車（從很高的地方掉下來）
    Vector3 lastVel;                      // 撞之前的速度（FixedUpdate 最後記下）
    float climbUntil;

    float BottomY() => transform.position.y - spec.size.y * 0.5f;

    /// <summary>回傳 true 表示這次碰到的是地面或騎得上去的檻，不算撞擊。</summary>
    bool HandleStatic(Collision c, float dv, bool enter)
    {
        float bottom = BottomY();
        bool allGround = true, step = false;
        float stepTop = 0f;
        for (int i = 0; i < c.contactCount; i++)
        {
            var cp = c.GetContact(i);
            if (cp.normal.y > 0.6f) continue;                       // 地面、坡道、路緣頂面
            allGround = false;
            if (cp.point.y - bottom > MaxStepHeight) return false;  // 碰到的地方太高：牆、柱子
            Vector3 into = cp.point - transform.position; into.y = 0f;
            if (into.sqrMagnitude < 1e-4f) return false;
            into.Normalize();
            // 往檻裡面一點點、從上往下打，量檻的頂面有多高
            Vector3 from = cp.point + into * 0.12f;
            from.y = bottom + MaxStepHeight + 0.3f;
            RaycastHit hit;
            if (!c.collider.Raycast(new Ray(from, Vector3.down), out hit, MaxStepHeight + 0.6f)) return false;
            float top = hit.point.y - bottom;
            if (top > MaxStepHeight) return false;
            step = true;
            stepTop = Mathf.Max(stepTop, top);
        }
        if (allGround) return !enter || dv < LandingCrashDV;
        if (!step) return false;
        if (stepTop > 0.003f) ClimbStep(stepTop);
        return true;
    }

    // 往上抬剛好越過檻的高度，並把撞擊吃掉的水平速度還回去（輪子壓上去，不會整台停住）
    void ClimbStep(float height)
    {
        if (Time.time < climbUntil) return;
        climbUntil = Time.time + 0.25f;
        float up = Mathf.Sqrt(2f * -Physics.gravity.y * (height + 0.04f));
        Vector3 flat = lastVel; flat.y = 0f;
        float curUp = rb.linearVelocity.y;
        rb.linearVelocity = flat * 0.85f + Vector3.up * Mathf.Max(up, curUp);
    }

    void OnCollisionStay(Collision c)
    {
        if (!Wrecked && ClimbsSteps && c.rigidbody == null) HandleStatic(c, 0f, false);
    }

    void OnCollisionEnter(Collision c)
    {
        float dv = c.impulse.magnitude / Mathf.Max(1f, rb.mass);
        if (!Wrecked && ClimbsSteps && c.rigidbody == null && HandleStatic(c, dv, true)) return;   // 落地、騎上路緣：不凹不倒
        // 只有玩家牽扯進來的撞擊才算車禍：玩家的車直接撞到、剛被玩家撞過（PlayerChainTime 內被推去撞別的東西）、
        // 或被「剛被玩家撞到的車」撞到（連環車禍）。NPC 自己互撞、撞牆、撞路緣都不會報廢，也不會凹、不噴碎片。
        bool direct = IsPlayerBody(c.rigidbody);
        if (direct) LastPlayerHit = Time.time;
        var other = c.rigidbody != null ? c.rigidbody.GetComponent<SimpleVehicle>() : null;
        bool chain = other != null && Time.time - other.LastPlayerHit < PlayerChainTime;
        if (chain) LastPlayerHit = Mathf.Max(LastPlayerHit, other.LastPlayerHit);
        if (!direct && !chain && Time.time - LastPlayerHit >= PlayerChainTime) return;
        if (damage != null) damage.Hit(c, dv);   // 報廢後被撞也會繼續凹
        if (Wrecked) return;
        if (dv > spec.crashDeltaV) { Wreck(c); return; }
        // 兩輪車很脆弱：被「車」（NPC 車、玩家車的方塊／輪子）用超過 TwoWheelCrashSpeed 的相對速度撞到就倒。
        // 不能只看衝量：玩家車的剛體質量很小（零件重量加總），撞 220 公斤的機車幾乎算不出速度變化。
        if (TwoWheel && c.relativeVelocity.magnitude > TwoWheelCrashSpeed && IsVehicle(c.rigidbody)) Wreck(c);
    }

    const float TwoWheelCrashSpeed = 2.0f;   // m/s（約 7 km/h）
    const float PlayerChainTime = 2f;        // 被玩家撞到後幾秒內，撞到別的東西也算（連環車禍）
    /// <summary>上一次被玩家牽扯到的時間（直接撞到或連環撞到）。</summary>
    public float LastPlayerHit { get; private set; } = -99f;
    public void MarkPlayerHit() { LastPlayerHit = Time.time; }

    static bool IsPlayerBody(Rigidbody r)
    {
        if (r == null) return false;
        return r.GetComponent<VehicleChunk>() != null || r.GetComponent<BlockInfo>() != null || r.GetComponentInParent<VehicleDriver>() != null;
    }
    public bool TwoWheel => spec.kind == VehicleKind.Motorcycle || spec.kind == VehicleKind.Bicycle;
    bool ClimbsSteps => TwoWheel || spec.kind == VehicleKind.TowAmbulance;   // 救護拖吊車進出車庫斜坡、擦到路緣也開得上去

    static bool IsVehicle(Rigidbody r)
    {
        if (r == null) return false;
        return r.GetComponent<SimpleVehicle>() != null || r.GetComponent<VehicleChunk>() != null || r.GetComponent<BlockInfo>() != null;
    }

    /// <summary>撞到東西報廢：記下撞擊點；兩輪車往撞擊的反方向摔倒。</summary>
    void Wreck(Collision c)
    {
        Vector3 point = c.contactCount > 0 ? c.GetContact(0).point : transform.position;
        if (damage != null) damage.Note(point, c.relativeVelocity.magnitude);
        Wreck();
        if (!TwoWheel) return;
        // 從右邊被撞 → 往左倒（繞車頭軸轉），再被推一下
        float side = Vector3.Dot(point - transform.position, transform.right) >= 0f ? 1f : -1f;
        rb.AddTorque(transform.forward * side * Random.Range(3f, 5f), ForceMode.VelocityChange);
        Vector3 push = c.relativeVelocity; push.y = 0f;
        rb.AddForce(Vector3.ClampMagnitude(push * 0.35f, 4f) + Vector3.up * 1.2f, ForceMode.VelocityChange);
    }

    public void Wreck()
    {
        if (Wrecked) return;
        Wrecked = true;
        throttle = steer = brake = 0f;
        rb.constraints = RigidbodyConstraints.None;
        box.sharedMaterial = new PhysicsMaterial("npc_wreck") { dynamicFriction = 0.6f, staticFriction = 0.6f, bounciness = 0.1f };
        rb.linearDamping = 0.3f;
        rb.angularDamping = 0.5f;
        if (TwoWheel) rb.centerOfMass = new Vector3(0f, spec.size.y * 0.25f, 0f);   // 重心偏高 → 站不住，一定倒
        foreach (var r in GetComponentsInChildren<Renderer>())
            foreach (var m in r.materials)   // 模型有多個材質槽，全部變暗
            {
                if (m == null) continue;
                Color col = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color;
                col *= 0.35f;
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
                m.color = col;
                if (m.IsKeywordEnabled("_EMISSION")) m.SetColor("_EmissionColor", Color.black); // 燈熄掉
            }
        if (damage != null) damage.OnWreck();   // 玻璃碎、輪子飛出去、冒煙
        RescueService.Report(this);              // 登記事故：等救護拖吊車來收，不會憑空消失
    }
}
