using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 沙盒模式（自由組裝、沒接委託就開去城市試駕）的駕駛：最前面的座位坐一個灰色路人甲（NPC_Generic）。
/// 汽車：跟著玩家的轉向轉方向盤（共用乘客動畫的 Steer）；機車：手抓龍頭。
/// 數值高到離譜：不算 G 力、舒適度、受傷，急煞、撞擊、翻車都不會飛出去。
/// 只有「整台車報銷」才變 ragdoll 甩出去：
///   機車底盤撞爛、主車體散掉、主車體原本能開卻撞到沒引擎／沒輪胎、駕駛坐的那張椅子被撞離主車體。
/// 掛在車子本體上：按 R 放回車道（整台車重生）時跟著車子一起清掉，新車再坐一個。
/// 由 CityTestDrive 在沒接委託時加上。
/// </summary>
public class SandboxDriver : MonoBehaviour
{
    VehicleDriver car;
    float cell;
    BlockInfo seatBlock;
    Transform seat;
    GameObject av;
    PassengerAvatar pa;
    bool thrown;
    bool wasOperational;
    float grace = 1.5f;   // 剛生成時車子落地會彈一下，不算

    public static SandboxDriver Attach(VehicleDriver car, float cellSize)
    {
        if (car == null) return null;
        var d = car.gameObject.AddComponent<SandboxDriver>();
        d.car = car;
        d.cell = cellSize;
        d.Seat();
        return d;
    }

    void Seat()
    {
        // 最前面的座位（跟委託一樣：前面的先坐）
        BlockInfo best = null;
        foreach (var bi in car.MainBlocks)
            if (bi != null && bi.def != null && bi.def.seats > 0 && (best == null || bi.cell.z > best.cell.z)) best = bi;
        if (best == null) return;   // 沒裝座椅：沒有駕駛
        var prefab = Resources.Load<GameObject>("Characters/NPC_Generic");
        if (prefab == null) return;
        seatBlock = best;

        // 座位錨點：模型裡有 SeatMarker_0 就對齊標記，沒有就坐零件中心（零件本體縮放 1，人才不會被縮）
        seat = new GameObject("SandboxSeat").transform;
        seat.SetParent(best.transform, false);
        var mk = FindDeep(best.transform, "SeatMarker_0");
        seat.SetPositionAndRotation(mk != null ? mk.position : best.transform.position, best.transform.rotation);
        // 坐墊高度（跟 TripMonitor.CushionDrop 一樣）
        float drop = best.def.type == PartType.Interior ? 0.125f * best.def.Footprint.y * cell + 0.05f : 0.25f * cell;

        // 先生在關閉的物件底下，縮放好再啟用：ragdoll 關節才會用正確的大小建立
        var holder = new GameObject("SandboxHolder");
        holder.SetActive(false);
        holder.transform.SetParent(seat, false);
        av = Instantiate(prefab, holder.transform);
        pa = av.GetComponent<PassengerAvatar>();
        float s = PassengerAvatar.RealSeatedHeight / Mathf.Max(0.01f, pa.seatedHeight);   // 成人真人尺寸
        float ps = Mathf.Max(1e-4f, seat.lossyScale.x);
        av.transform.localScale = Vector3.one * (s / ps);
        av.transform.rotation = seat.rotation;
        av.transform.position = seat.position + seat.up * (-drop - pa.seatHeight * s);
        av.transform.SetParent(seat, true);
        Destroy(holder);
        av.name = "SandboxDriver";
        pa.Bind(car);
        if (car.IsTwoWheel) GripHandlebar();
        wasOperational = car.IsOperational;
    }

    // 機車：手抓龍頭兩端（Piece_Handlebar 網格最長的那一軸），龍頭跟著轉向轉
    void GripHandlebar()
    {
        var bar = FindDeep(seatBlock.transform, "Piece_Handlebar");
        var mf = bar != null ? bar.GetComponentInChildren<MeshFilter>() : null;
        if (mf == null || mf.sharedMesh == null) return;
        var b = mf.sharedMesh.bounds; var e = b.extents;
        Vector3 ax = e.x >= e.y && e.x >= e.z ? Vector3.right : e.y >= e.z ? Vector3.up : Vector3.forward;
        float half = Vector3.Dot(e, ax) * 0.85f;
        Vector3 pA = mf.transform.TransformPoint(b.center + ax * half), pB = mf.transform.TransformPoint(b.center - ax * half);
        var pivot = new GameObject("GripPivot").transform;
        pivot.SetParent(bar, false); pivot.position = (pA + pB) * 0.5f; pivot.rotation = seatBlock.transform.rotation;
        bool aIsLeft = Vector3.Dot(pA - pivot.position, av.transform.right) < 0f;
        var gl = new GameObject("Grip_L").transform; gl.SetParent(pivot, false); gl.position = aIsLeft ? pA : pB;
        var gr = new GameObject("Grip_R").transform; gr.SetParent(pivot, false); gr.position = aIsLeft ? pB : pA;
        pa.SetHands(gl, gr, pivot, seatBlock.transform);
    }

    void FixedUpdate()
    {
        if (thrown || pa == null || car == null) return;
        if (grace > 0f) { grace -= Time.fixedDeltaTime; wasOperational |= car.IsOperational; return; }
        string why = Wrecked();
        if (why != null) Throw(why);
        wasOperational |= car.IsOperational;
    }

    // 整台車報銷了沒？回傳原因（null = 還好好的）
    string Wrecked()
    {
        if (car.ChassisBroken) return "機車底盤撞爛";
        if (car.MainBody == null) return "主車體撞散了";
        if (seatBlock == null || seat == null) return "座椅被撞爛";
        bool onMain = false;
        foreach (var bi in car.MainBlocks) if (bi == seatBlock) { onMain = true; break; }
        if (!onMain) return "座椅被撞離主車體";
        if (wasOperational && !car.IsOperational) return car.EngineCount == 0 ? "主車體撞到沒有引擎" : "主車體撞到沒有輪胎";
        return null;
    }

    void Throw(string why)
    {
        thrown = true;
        if (pa == null || pa.IsRagdoll) return;
        var body = car != null ? car.MainBody : null;
        Vector3 v = body != null ? body.linearVelocity : Vector3.zero;
        pa.Ragdoll(v + Vector3.up * 3f + Random.insideUnitSphere * 1.5f, Random.insideUnitSphere * 6f);
        Debug.Log("[沙盒駕駛] 整台車報銷（" + why + "），駕駛飛出去");
        if (pa.hips != null) StartCoroutine(IgnoreCarBriefly(pa.hips.gameObject, 0.4f));
    }

    // 剛甩出去的一瞬間人還卡在車裡：先不跟車子碰撞，免得被車身彈飛到天邊
    IEnumerator IgnoreCarBriefly(GameObject ragRoot, float t)
    {
        var mine = ragRoot.GetComponentsInChildren<Collider>();
        var carCols = new List<Collider>(GetComponentsInChildren<Collider>());
        foreach (var a in mine) foreach (var b in carCols) if (a && b) Physics.IgnoreCollision(a, b, true);
        yield return new WaitForSeconds(t);
        foreach (var a in mine) foreach (var b in carCols) if (a && b) Physics.IgnoreCollision(a, b, false);
    }

    void OnDestroy()
    {
        // 車子被清掉（按 R 重生、回車廠）：已經飛出去的人也一起清掉（坐在車上的會跟著車一起刪）
        if (av != null && pa != null && pa.IsRagdoll) Destroy(av);
    }

    static Transform FindDeep(Transform t, string name)
    {
        foreach (var c in t.GetComponentsInChildren<Transform>(true)) if (c.name == name) return c;
        return null;
    }
}
