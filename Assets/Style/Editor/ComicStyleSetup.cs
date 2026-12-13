using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 漫畫風開關（編輯器選單「移動演化 → 漫畫風」）。
/// 在 PC_Renderer 和 Mobile_Renderer 上加一個 Full Screen Pass（材質 Assets/Style/ComicScreen.mat），
/// 關掉只是把它停用，隨時可以再開。效果參數都在材質上，選材質就能在 Inspector 調。
/// </summary>
public static class ComicStyleSetup
{
    const string MatPath = "Assets/Style/ComicScreen.mat";
    const string FeatureName = "ComicStyle";
    static readonly string[] Renderers = { "Assets/Settings/PC_Renderer.asset", "Assets/Settings/Mobile_Renderer.asset" };

    [MenuItem("移動演化/漫畫風/開啟")]
    public static void Enable() { Set(true); }

    [MenuItem("移動演化/漫畫風/關閉")]
    public static void Disable() { Set(false); }

    [MenuItem("移動演化/漫畫風/選取材質（調參數）")]
    public static void SelectMaterial() { Selection.activeObject = GetMaterial(); }

    static Material GetMaterial()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (mat == null)
        {
            var sh = Shader.Find("SAC/ComicScreen");
            if (sh == null) { Debug.LogError("找不到 SAC/ComicScreen shader"); return null; }
            mat = new Material(sh);
            AssetDatabase.CreateAsset(mat, MatPath);
        }
        return mat;
    }

    public static string Set(bool on)
    {
        var mat = GetMaterial();
        if (mat == null) return "no material";
        string log = "";
        foreach (var path in Renderers)
        {
            var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            if (data == null) continue;
            FullScreenPassRendererFeature feat = null;
            foreach (var f in data.rendererFeatures)
                if (f is FullScreenPassRendererFeature fs && f.name == FeatureName) feat = fs;

            if (feat == null && on)
            {
                feat = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
                feat.name = FeatureName;
                AssetDatabase.AddObjectToAsset(feat, data);
                data.rendererFeatures.Add(feat);
                // 讓 URP 的 Inspector 認得這個 feature（m_RendererFeatureMap 要跟著加）
                if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out string _, out long localId))
                {
                    var so = new SerializedObject(data);
                    var map = so.FindProperty("m_RendererFeatureMap");
                    map.arraySize++;
                    map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            if (feat != null)
            {
                feat.passMaterial = mat;
                feat.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.AfterRenderingPostProcessing;
                feat.fetchColorBuffer = true;
                feat.requirements = ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal;
                feat.SetActive(on);
                EditorUtility.SetDirty(feat);
            }
            data.SetDirty();
            EditorUtility.SetDirty(data);
            log += path + (on ? " 開" : " 關") + "\n";
        }
        AssetDatabase.SaveAssets();
        return log;
    }
}
