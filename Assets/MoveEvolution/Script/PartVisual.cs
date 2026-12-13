using UnityEngine;

/// <summary>
/// 零件外觀的原本顏色。尺寸紅框把超出的零件染紅、之後要還原時用這裡記的顏色，
/// 所以美術做的模型（有自己的貼圖和顏色）不會被染成零件表的單一顏色。
/// 由 PartFactory 自動加上。
/// </summary>
public class PartVisual : MonoBehaviour
{
    public bool IsModel { get; private set; }

    Renderer[] renderers;
    Color[][] original;
    Color[][] imported;   // 模型本來的顏色（車漆選「原色」時回到這個）

    public void Capture(bool isModel)
    {
        IsModel = isModel;
        renderers = GetComponentsInChildren<Renderer>(true);
        original = new Color[renderers.Length][];
        imported = new Color[renderers.Length][];
        for (int i = 0; i < renderers.Length; i++)
        {
            var mats = renderers[i].materials;   // 每個方塊各自一份材質，染色才不會影響別的方塊
            original[i] = new Color[mats.Length];
            for (int k = 0; k < mats.Length; k++) original[i][k] = mats[k].color;
            imported[i] = (Color[])original[i].Clone();
        }
    }

    /// <summary>換掉「原本的顏色」（車漆用）：馬上套用，之後紅框染色還原時也回到這個顏色。</summary>
    public void SetBase(Color c)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) continue;
            var mats = renderers[i].materials;
            for (int k = 0; k < mats.Length && k < original[i].Length; k++)
            {
                original[i][k] = c;
                mats[k].color = c;
            }
        }
    }

    /// <summary>美術模型用的車漆：只塗名字裡有 Paint 的材質（例如 MAT_Part_Paint），輪框、玻璃等不動。null = 回到模型原本的顏色。</summary>
    public void SetPaint(Color? c)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) continue;
            var mats = renderers[i].materials;
            for (int k = 0; k < mats.Length && k < original[i].Length; k++)
            {
                if (!mats[k].name.Contains("Paint")) continue;
                original[i][k] = c ?? imported[i][k];
                mats[k].color = original[i][k];
            }
        }
    }

    /// <summary>tint 為 null 時還原原本顏色；否則往 tint 混 amount（0–1）。</summary>
    public void SetTint(Color? tint, float amount)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) continue;
            var mats = renderers[i].materials;
            for (int k = 0; k < mats.Length && k < original[i].Length; k++)
                mats[k].color = tint.HasValue ? Color.Lerp(original[i][k], tint.Value, amount) : original[i][k];
        }
    }
}
