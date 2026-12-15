using UnityEngine;

/// <summary>標記：這個東西已經被救護拖吊車收走（在平台上、被抬走）。其他系統看到它就別再管它。</summary>
public class TowCargo : MonoBehaviour
{
    public static bool Is(Transform t) => t != null && t.GetComponentInParent<TowCargo>() != null;
}
