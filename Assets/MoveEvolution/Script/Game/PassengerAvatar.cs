using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 乘客的 3D 角色（林阿嬤……）：坐在座椅上播動畫（停車＝坐著待機、車在跑＝開車晃動），
/// 被甩出去時關掉動畫、打開 ragdoll。
/// 其他系統（失敗鏡頭、對話泡泡、診斷）用「根物件上有沒有 Rigidbody」判斷人飛出去了沒，
/// 所以 ragdoll 時根物件會加一個不碰撞的 kinematic Rigidbody 當記號，並且每幀跟著屁股走。
/// </summary>
public class PassengerAvatar : MonoBehaviour
{
    public Animator animator;
    public Transform hips;
    public Rigidbody[] bodies;
    public Collider[] colliders;
    [Tooltip("車速超過多少 m/s 就播開車晃動")] public float driveSpeed = 1.5f;
    [Tooltip("坐姿時，模型原點到屁股底的高度（公尺，模型原尺寸）")] public float seatHeight = 0.37f;
    [Tooltip("坐姿時，屁股底到頭頂的高度（公尺，模型原尺寸）")] public float seatedHeight = 1.0f;

    /// <summary>成人坐著時「坐墊到頭頂」的真實高度（公尺）。乘客大小用公尺算，不再跟著格子縮（以前城市 0.25 m 一格，人只剩真人的四成）。</summary>
    public const float RealSeatedHeight = 0.92f;   // 角色是大頭比例：坐高 0.92 ≈ 成人站 1.52 m、阿嬤 1.4 m。配合座椅頭頂只留 1 格（成人頭頂剛好不頂到屋頂）

    public bool IsRagdoll { get; private set; }
    VehicleDriver car;
    static readonly int DrivingId = Animator.StringToHash("Driving");
    static readonly int SteerId = Animator.StringToHash("Steer");
    static readonly int BikeId = Animator.StringToHash("Bike");
    bool rideMode;   // 騎機車／腳踏車：身體前傾（Ride_Lean），手用 IK 抓握把
    [Tooltip("手跟上方向盤的平滑時間（秒）")] public float steerDamp = 0.12f;

    // 乘客名字 → Resources 裡的角色 prefab。新角色做好就加一行。
    static readonly Dictionary<string, string> Library = new Dictionary<string, string>
    {
        { "林阿嬤", "Characters/GrandmaLin" },
        { "阿傑", "Characters/AhJie" },
        { "陳先生", "Characters/MrChen" },
        { "孫子", "Characters/Grandson" },
        { "兒子", "Characters/ChenSon" },   // 陳先生的兒子
        { "阿哲", "Characters/AhZhe" },
        { "阿明", "Characters/AhMing" },
        { "朋友", "Characters/ZheFriend" },   // 阿哲的朋友
    };

    public static GameObject LoadPrefab(string passengerName)
    {
        string path;
        return Library.TryGetValue(passengerName, out path) ? Resources.Load<GameObject>(path) : null;
    }

    void Awake()
    {
        SetPhysics(false);
        // 記住骨頭的原始姿勢（站直、手放兩側）：被抬上擔架時把散開的 ragdoll 擺回來平躺
        if (hips != null)
        {
            hipsParent = hips.parent;
            foreach (var t in hips.GetComponentsInChildren<Transform>(true)) rest.Add((t, t.localPosition, t.localRotation));
        }
    }

    Transform hipsParent;
    readonly List<(Transform t, Vector3 p, Quaternion r)> rest = new List<(Transform, Vector3, Quaternion)>();
    /// <summary>平躺中（擔架上／地上）：骨頭收回角色底下，跟著根物件走。</summary>
    public bool Lying { get; private set; }

    /// <summary>
    /// 平躺：關掉物理和動畫，骨頭擺回原始姿勢，臉朝上、頭朝 headDir，屁股放在 hipsWorld。
    /// 用在：救護人員把 ragdoll 的傷者抬上擔架、汽車駕駛被抬出來躺在車旁。
    /// </summary>
    public void Lie(Transform parent, Vector3 hipsWorld, Vector3 headDir)
    {
        Lying = true;
        if (animator) animator.enabled = false;
        SetPhysics(false);
        if (bodies != null) foreach (var rb in bodies) if (rb) { rb.interpolation = RigidbodyInterpolation.None; }
        var marker = GetComponent<Rigidbody>(); if (marker) marker.detectCollisions = false;
        transform.SetParent(parent, true);
        if (hips != null && hipsParent != null && hips.parent != hipsParent) hips.SetParent(hipsParent, false);
        foreach (var x in rest) if (x.t) { x.t.localPosition = x.p; x.t.localRotation = x.r; }
        headDir.y = 0f;
        if (headDir.sqrMagnitude < 1e-4f) headDir = Vector3.forward;
        transform.rotation = Quaternion.LookRotation(Vector3.up, headDir.normalized);   // 臉朝上，頭朝前
        if (hips) transform.position += hipsWorld - hips.position;
    }

    public void Bind(VehicleDriver vehicle) { car = vehicle; }

    // ── 機車：手黏在握把（或後座扶駕駛的腰），用 Humanoid 手部 IK ──
    [Tooltip("機車龍頭跟著轉向最多轉幾度")] public float barTurnDeg = 15f;
    Transform handL, handR, steerPivot, pivotUpRef;
    Quaternion pivotBase;
    public void SetHands(Transform left, Transform right, Transform pivot, Transform upRef)
    {
        handL = left; handR = right; steerPivot = pivot; pivotUpRef = upRef;
        rideMode = true;
        if (pivot != null) pivotBase = pivot.localRotation;
    }

    // ── 汽車的乘客（不是開車的人）：雙手放在大腿上，不跟著方向盤轉 ──
    bool lapMode;
    public void SetLapHands() { lapMode = true; }

    void LapGoal(AvatarIKGoal goal, AvatarIKHint hint, HumanBodyBones upperLeg, HumanBodyBones lowerLeg, float side)
    {
        var ul = animator.GetBoneTransform(upperLeg); var ll = animator.GetBoneTransform(lowerLeg);
        if (ul == null || ll == null) { animator.SetIKPositionWeight(goal, 0f); return; }
        float s = transform.lossyScale.x;
        // 大腿上、靠近膝蓋的地方（大腿厚度往上一點、稍微往內）
        Vector3 p = Vector3.Lerp(ul.position, ll.position, 0.65f) + transform.up * 0.07f * s - transform.right * side * 0.02f * s;
        animator.SetIKPositionWeight(goal, 1f);
        animator.SetIKPosition(goal, p);
        animator.SetIKHintPositionWeight(hint, 0.6f);
        animator.SetIKHintPosition(hint, p + transform.right * side * 0.18f * s - transform.forward * 0.2f * s + transform.up * 0.1f * s);
    }

    void OnAnimatorIK(int layerIndex)
    {
        if (IsRagdoll || animator == null) return;
        if (lapMode)
        {
            LapGoal(AvatarIKGoal.LeftHand, AvatarIKHint.LeftElbow, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, -1f);
            LapGoal(AvatarIKGoal.RightHand, AvatarIKHint.RightElbow, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 1f);
            return;
        }
        HandGoal(AvatarIKGoal.LeftHand, AvatarIKHint.LeftElbow, HumanBodyBones.LeftUpperArm, handL, -1f);
        HandGoal(AvatarIKGoal.RightHand, AvatarIKHint.RightElbow, HumanBodyBones.RightUpperArm, handR, 1f);
    }

    void HandGoal(AvatarIKGoal goal, AvatarIKHint hint, HumanBodyBones shoulderBone, Transform target, float side)
    {
        float w = target != null ? 1f : 0f;
        animator.SetIKPositionWeight(goal, w);
        animator.SetIKHintPositionWeight(hint, w * 0.6f);
        if (target == null) return;
        var sh = animator.GetBoneTransform(shoulderBone);
        float s = transform.lossyScale.x;
        Vector3 goalPos = target.position;
        // 握把太遠就停在手伸直的 97%：硬拉到搆不到的地方，IK 會把手肘反折
        if (sh != null)
        {
            float reach = ArmLength(shoulderBone) * 0.97f;
            Vector3 d = goalPos - sh.position;
            if (reach > 0f && d.magnitude > reach) goalPos = sh.position + d.normalized * reach;
        }
        animator.SetIKPosition(goal, goalPos);
        // 手肘：肩膀和手中間，往外、往下、往後推一點（像真的握龍頭），不會往身體裡折
        Vector3 mid = sh != null ? (sh.position + goalPos) * 0.5f : goalPos;
        animator.SetIKHintPosition(hint, mid + transform.right * side * 0.22f * s - transform.up * 0.18f * s - transform.forward * 0.08f * s);
    }

    float armL = -1f, armR = -1f;
    float ArmLength(HumanBodyBones upper)
    {
        bool left = upper == HumanBodyBones.LeftUpperArm;
        float cached = left ? armL : armR;
        if (cached > 0f) return cached * transform.lossyScale.x;
        var u = animator.GetBoneTransform(upper);
        var l = animator.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
        var h = animator.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
        if (u == null || l == null || h == null) return 0f;
        float len = ((l.position - u.position).magnitude + (h.position - l.position).magnitude) / Mathf.Max(1e-4f, transform.lossyScale.x);
        if (left) armL = len; else armR = len;
        return len * transform.lossyScale.x;
    }

    void SetPhysics(bool on)
    {
        if (bodies != null) foreach (var rb in bodies) if (rb) { rb.isKinematic = !on; rb.detectCollisions = on; }
        if (colliders != null) foreach (var c in colliders) if (c) c.enabled = on;
    }

    void Update()
    {
        if (!IsRagdoll && animator && rideMode)
        {
            animator.SetBool(BikeId, true);
            if (rideStart < 0f) { rideStart = Time.time; animator.Play("Ride_Lean", 0, 0f); }   // 一開始就是騎車姿勢，不用慢慢彎下去
        }
        if (IsRagdoll || !animator || car == null) return;
        var body = car.MainBody;
        if (body != null) animator.SetBool(DrivingId, body.linearVelocity.magnitude > driveSpeed);
        // 按 A／NPC 往左轉 → Steer 負 → 雙手把方向盤往左轉
        animator.SetFloat(SteerId, car.SteerAmount, steerDamp, Time.deltaTime);
        // 機車龍頭：握把跟著轉向轉，手就會跟著動（右轉 = 從上面看順時針）
        if (steerPivot != null && pivotUpRef != null && steerPivot.parent != null)
            steerPivot.rotation = Quaternion.AngleAxis(animator.GetFloat(SteerId) * barTurnDeg, pivotUpRef.up) * (steerPivot.parent.rotation * pivotBase);
    }

    public void Ragdoll(Vector3 velocity, Vector3 angular)
    {
        if (IsRagdoll) return;
        IsRagdoll = true;
        // 關節用「現在」的位置和大小重新接一次：角色被縮放過的話，舊的關節間距是錯的，會把手腳扯開
        foreach (var j in GetComponentsInChildren<CharacterJoint>(true))
        {
            var cb = j.connectedBody;
            if (cb == null) continue;
            j.autoConfigureConnectedAnchor = false;
            j.connectedAnchor = cb.transform.InverseTransformPoint(j.transform.TransformPoint(j.anchor));
            // 不重接 connectedBody：重接會把「當下姿勢」當成關節零點（坐姿彎著的手腳就伸不直、角度範圍也會跑掉）
        }
        transform.SetParent(null, true);
        if (animator) animator.enabled = false;
        if (hips) { hips.SetParent(null, true); hips.gameObject.AddComponent<RagdollPart>().owner = this; }   // 骨頭自己飛，根物件改成跟著屁股
        foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>()) smr.updateWhenOffscreen = true;
        SetPhysics(true);
        foreach (var rb in bodies)
        {
            if (!rb) continue;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.linearVelocity = velocity + Random.insideUnitSphere * 0.5f;
            rb.angularVelocity = angular * 0.5f;
        }
        var marker = gameObject.AddComponent<Rigidbody>();
        marker.isKinematic = true;
        marker.detectCollisions = false;
    }

    public void AddVelocity(Vector3 v, Vector3 angular)
    {
        if (bodies == null) return;
        foreach (var rb in bodies) if (rb && !rb.isKinematic) { rb.linearVelocity += v; rb.angularVelocity += angular; }
    }

    float rideStart = -1f;
    bool reachFitted;

    // 騎車：前傾姿勢到位後，手還搆不到握把就整個人往前坐一點（最多 35 cm），手才不會懸空或反折
    void FitReach()
    {
        reachFitted = true;
        var targets = new[] { handL, handR };
        var uppers = new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm };
        float best = 0f;
        for (float x = 0f; x <= 0.35f; x += 0.01f)
        {
            bool ok = true;
            for (int i = 0; i < 2; i++)
            {
                if (targets[i] == null) continue;
                var sh = animator.GetBoneTransform(uppers[i]); if (sh == null) continue;
                float reach = ArmLength(uppers[i]) * 0.93f;
                if ((targets[i].position - (sh.position + transform.forward * x)).magnitude > reach) ok = false;
            }
            best = x;
            if (ok) break;
        }
        if (best > 0f) transform.position += transform.forward * best;
    }

    void LateUpdate()
    {
        if (!IsRagdoll && rideMode && !reachFitted && animator && rideStart >= 0f && Time.time - rideStart > 0.3f && (handL != null || handR != null)) FitReach();
        if (IsRagdoll && hips && !Lying) transform.position = hips.position;
    }

    void OnDestroy()
    {
        if (IsRagdoll && hips && hips.parent == null) Destroy(hips.gameObject);   // 平躺後骨頭已經收回來，跟著一起刪
    }
}
