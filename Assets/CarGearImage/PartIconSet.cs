using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 零件圖示對照表（只給介面用）：每種零件對應一張圖。
/// 資產放在 Assets/CarGearImage/Resources/PartIconSet.asset，執行時自動讀取。
/// 換圖：選那個 asset，在 Inspector 把新的圖拖進對應的欄位就好。
/// </summary>
[CreateAssetMenu(fileName = "PartIconSet", menuName = "移動演化/零件圖示對照表")]
public class PartIconSet : ScriptableObject
{
    [System.Serializable]
    public struct Entry
    {
        public PartType type;
        public Texture2D icon;
    }

    public List<Entry> icons = new List<Entry>();

    static PartIconSet instance;
    static bool tried;

    /// <summary>找不到圖會回傳 null（介面會退回只顯示文字）。</summary>
    public static Texture2D Get(PartType t)
    {
        if (instance == null && !tried)
        {
            tried = true;
            instance = Resources.Load<PartIconSet>("PartIconSet");
        }
        if (instance == null) return null;
        foreach (var e in instance.icons) if (e.type == t) return e.icon;
        return null;
    }
}
