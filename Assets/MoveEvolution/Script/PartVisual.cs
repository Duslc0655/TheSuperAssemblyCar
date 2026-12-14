using UnityEngine;

/// <summary>
/// 零件外觀的原本顏色。尺寸紅框把超出的零件染紅、之後要還原時用這裡記的顏色，
/// 所以美術做的模型（有自己的貼圖和顏色）不會被染成零件表的單一顏色。
/// 由 PartFactory 自動加上。
///
/// 效能：顏色一律用 MaterialPropertyBlock 改（SetColor），不碰 renderer.material(s)。
/// renderer.materials 每次都會複製一份新材質、而且永遠不會被回收；
/// 車殼每放／刪一個方塊就整台重畫一次，以前蓋越久材質就越多，遊戲越來越卡。
/// </summary>
public class PartVisual : MonoBehaviour
{
    public bool IsModel { get; private set; }

    Renderer[] renderers;
    Color[][] original;
    Color[][] imported;   // 模型本來的顏色（車漆選「原色」時回到這個）

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static MaterialPropertyBlock mpb;
    static MaterialPropertyBlock Block { get { if (mpb == null) mpb = new MaterialPropertyBlock(); return mpb; } }

    // ───────── 共用：不複製材質的讀色／上色 ─────────

    /// <summary>目前顯示的顏色（有用 SetColor 改過就讀改過的，沒有就讀材質本身的顏色）。</summary>
    public static Color GetColor(Renderer r, int slot)
    {
        if (r == null) return Color.white;
        var sr = r as SpriteRenderer;   // 貼紙：SpriteRenderer 用自己的 color，不能用材質槽的 PropertyBlock
        if (sr != null) return sr.color;
        if (r.HasPropertyBlock())
        {
            var b = Block;
            b.Clear();
            r.GetPropertyBlock(b, slot);
            if (b.HasColor(BaseColorId)) return b.GetColor(BaseColorId);
            if (b.HasColor(ColorId)) return b.GetColor(ColorId);
        }
        var mats = r.sharedMaterials;
        if (slot < mats.Length && mats[slot] != null)
        {
            var m = mats[slot];
            if (m.HasProperty(BaseColorId)) return m.GetColor(BaseColorId);
            if (m.HasProperty(ColorId)) return m.GetColor(ColorId);
        }
        return Color.white;
    }

    /// <summary>改某一個材質槽的顏色（不複製材質）。</summary>
    public static void SetColor(Renderer r, int slot, Color c)
    {
        if (r == null) return;
        var sr = r as SpriteRenderer;
        if (sr != null) { sr.color = c; return; }
        var b = Block;
        b.Clear();
        r.GetPropertyBlock(b, slot);
        b.SetColor(BaseColorId, c);
        b.SetColor(ColorId, c);
        r.SetPropertyBlock(b, slot);
    }

    /// <summary>整個 renderer 的每個材質槽都改成這個顏色。</summary>
    public static void SetColor(Renderer r, Color c)
    {
        if (r == null) return;
        int n = Mathf.Max(1, r.sharedMaterials.Length);
        for (int k = 0; k < n; k++) SetColor(r, k, c);
    }

    // ───────── 零件 ─────────

    public void Capture(bool isModel)
    {
        IsModel = isModel;
        // 車殼重畫後會再抓一次：已經抓過的 renderer 沿用原本記的顏色
        // （不然剛好被紅框染紅時，紅色會被當成原本的顏色，之後就一直是紅的）
        var old = new System.Collections.Generic.Dictionary<Renderer, int>();
        if (renderers != null) for (int i = 0; i < renderers.Length; i++) if (renderers[i] != null) old[renderers[i]] = i;
        var oldOriginal = original; var oldImported = imported;

        renderers = GetComponentsInChildren<Renderer>(true);
        original = new Color[renderers.Length][];
        imported = new Color[renderers.Length][];
        for (int i = 0; i < renderers.Length; i++)
        {
            int n = Mathf.Max(1, renderers[i].sharedMaterials.Length), j;
            if (old.TryGetValue(renderers[i], out j) && oldOriginal[j] != null && oldOriginal[j].Length == n)
            {
                original[i] = oldOriginal[j];
                imported[i] = oldImported[j];
                continue;
            }
            original[i] = new Color[n];
            for (int k = 0; k < n; k++)
            {
                try { original[i][k] = GetColor(renderers[i], k); }
                catch (System.Exception) { original[i][k] = Color.white; }   // 讀不到就當白色，不要讓整個零件的顏色記錄壞掉
            }
            imported[i] = (Color[])original[i].Clone();
        }
    }

    /// <summary>換掉「原本的顏色」（車漆用）：馬上套用，之後紅框染色還原時也回到這個顏色。</summary>
    public void SetBase(Color c)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null || original[i] == null) continue;
            for (int k = 0; k < original[i].Length; k++)
            {
                original[i][k] = c;
                SetColor(renderers[i], k, c);
            }
        }
    }

    /// <summary>美術模型用的車漆：只塗名字裡有 Paint 的材質（例如 MAT_Part_Paint），輪框、玻璃等不動。null = 回到模型原本的顏色。</summary>
    public void SetPaint(Color? c)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null || original[i] == null) continue;
            var mats = renderers[i].sharedMaterials;
            for (int k = 0; k < mats.Length && k < original[i].Length; k++)
            {
                if (mats[k] == null || !mats[k].name.Contains("Paint")) continue;
                original[i][k] = c ?? imported[i][k];
                SetColor(renderers[i], k, original[i][k]);
            }
        }
    }

    /// <summary>tint 為 null 時還原原本顏色；否則往 tint 混 amount（0–1）。</summary>
    public void SetTint(Color? tint, float amount)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null || original[i] == null) continue;
            for (int k = 0; k < original[i].Length; k++)
                SetColor(renderers[i], k, tint.HasValue ? Color.Lerp(original[i][k], tint.Value, amount) : original[i][k]);
        }
    }
}
