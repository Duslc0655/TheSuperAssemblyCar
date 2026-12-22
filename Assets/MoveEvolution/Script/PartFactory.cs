using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 生成零件：根物件負責碰撞（永遠是一整格的方塊），外觀是子物件。
/// 外觀「有模型就用模型，沒有就用方塊」：
///   去找 Resources/PartModels/零件英文名（例如 Wheel、Engine）的 prefab，找到就用美術的模型，找不到就用內建方塊/圓柱。
///   物理、碰撞、重量完全不受外觀影響，所以美術做好一個就能換一個。
///   模型規格寫在 Assets/MoveEvolution/Resources/PartModels/README_模型規格.md。
/// </summary>
public static class PartFactory
{
    /// <summary>關掉就全部用方塊（比對手感、截圖對照用）。</summary>
    public static bool UseModels = true;

    public const string ModelFolder = "PartModels";
    static readonly Dictionary<PartType, GameObject> cache = new Dictionary<PartType, GameObject>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetCache() { cache.Clear(); named.Clear(); }

    /// <summary>這種零件有沒有美術模型（沒有回傳 null）。</summary>
    /// <summary>零件的模型：有指定路徑（底盤）就用那個，不然用 PartModels/零件英文名。</summary>
    public static GameObject FindModel(PartDef def)
    {
        if (def == null) return null;
        if (string.IsNullOrEmpty(def.modelName)) return FindModel(def.type);
        GameObject m;
        if (!named.TryGetValue(def.modelName, out m)) { m = Resources.Load<GameObject>(def.modelName); named[def.modelName] = m; }
        return m;
    }
    static readonly Dictionary<string, GameObject> named = new Dictionary<string, GameObject>();

    public static GameObject FindModel(PartType t)
    {
        GameObject m;
        if (!cache.TryGetValue(t, out m))
        {
            m = Resources.Load<GameObject>(ModelFolder + "/" + t);
            cache[t] = m;
        }
        return m;
    }

    public static GameObject Create(PartDef def, float cellSize) { return Create(def, cellSize, def.Footprint); }

    /// <summary>size = 佔幾格（薄板照方向）。根物件在這幾格的正中央，碰撞剛好包住這幾格。</summary>
    public static GameObject Create(PartDef def, float cellSize, Vector3Int size)
    {
        GameObject root = new GameObject(def.displayName);
        BoxCollider box = root.AddComponent<BoxCollider>();
        box.size = new Vector3(size.x, size.y, size.z) * cellSize;
        var info = root.AddComponent<BlockInfo>();
        info.def = def;
        info.cellSize = cellSize;
        info.size = size;

        // 薄板：倒角的車漆方塊（裝到車上後 CarShell 會重畫，跟旁邊的車身連在一起）
        if (def.IsBodyPiece)
        {
            var holder = new GameObject("Visual").transform;
            holder.SetParent(root.transform, false);
            holder.localScale = Vector3.one * cellSize;
            var piece = new GameObject(def.type.ToString());
            piece.transform.SetParent(holder, false);
            OwnedMesh.Assign(piece, CarShell.PieceMesh(new Vector3(size.x, size.y, size.z), Vector3.zero));
            piece.AddComponent<MeshRenderer>().sharedMaterial = CarShell.PaintMaterial;
            root.AddComponent<PartVisual>().Capture(true);
            return root;
        }

        // 主體、輪胎是 2×2×2：模型做在 1×1×1 裡，放大 2 倍；
        // 座椅（1×2×1）、引擎（2×1×2）這種不是正方體的：模型直接照實際格數做（1 單位 = 1 格），只乘格子大小
        bool cubic = size.x == size.y && size.y == size.z;
        float vis = cubic ? cellSize * size.x : cellSize * def.modelMul;
        GameObject model = UseModels ? FindModel(def) : null;
        if (model != null) CreateModelVisual(root.transform, def, model, vis);
        else CreatePrimitiveVisual(root.transform, def, vis);

        root.AddComponent<PartVisual>().Capture(model != null);
        return root;
    }

    // 原本的方塊/圓柱外觀
    static Material primitiveMat;
    static void CreatePrimitiveVisual(Transform root, PartDef def, float cellSize)
    {
        GameObject visual = GameObject.CreatePrimitive(def.shape);
        Object.Destroy(visual.GetComponent<Collider>());
        visual.transform.SetParent(root, false);
        Vector3 sc = def.scale * cellSize;
        if (def.IsWheel) { sc.x *= def.WheelRadiusMul; sc.z *= def.WheelRadiusMul; }
        visual.transform.localScale = sc;
        visual.transform.localEulerAngles = def.euler;
        // 一定要自己給 URP 材質：內建形狀的預設材質打包後不支援 URP，會變粉紅色
        if (primitiveMat == null) primitiveMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "PartPrimitive" };
        visual.GetComponent<Renderer>().sharedMaterial = primitiveMat;
        PartVisual.SetColor(visual.GetComponent<Renderer>(), def.color);   // 不複製材質（.material 會留下回收不掉的材質）
    }

    // 美術模型：模型做在 1×1×1 的格子裡（中心在原點、車頭朝 +Z、上方 +Y），這裡乘上格子大小
    static void CreateModelVisual(Transform root, PartDef def, GameObject model, float cellSize)
    {
        var holder = new GameObject("Visual").transform;
        holder.SetParent(root, false);
        var inst = Object.Instantiate(model, holder);
        inst.name = model.name;
        inst.transform.localPosition = Vector3.zero;
        Vector3 baseScale = model.transform.localScale;

        if (def.IsWheel)
        {
            // 輪胎：外層跟原本的圓柱一模一樣（轉 90 度、直徑 × 輪胎倍率），
            // 這樣試駕時 VehicleDriver 放大輪胎（只放大第一個子物件的 x、z）照樣正確。
            // 裡面的模型反轉回來，並抵消外層不等比的縮放 → 模型看起來就是「車軸沿 X、直徑 1 格 × 倍率」。
            float mul = def.WheelRadiusMul;
            holder.localEulerAngles = def.euler;   // (0, 0, 90)
            holder.localScale = new Vector3(cellSize * mul, def.scale.y * cellSize, cellSize * mul);
            inst.transform.localRotation = Quaternion.Inverse(Quaternion.Euler(def.euler));
            inst.transform.localScale = Vector3.Scale(baseScale, new Vector3(1f / Mathf.Max(def.scale.y, 0.01f), 1f, 1f));
        }
        else
        {
            holder.localScale = Vector3.one * cellSize;
            inst.transform.localRotation = model.transform.localRotation;
            inst.transform.localScale = baseScale;
        }

        // 模型上的碰撞體、剛體一律拿掉：碰撞永遠用根物件的一整格方塊
        foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        foreach (var rb in inst.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
    }
}
