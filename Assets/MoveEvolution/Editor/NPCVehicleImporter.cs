using UnityEditor;
using UnityEngine;

// NPC 車輛模型（Assets/MoveEvolution/Resources/Vehicles/*.fbx）的匯入規則：
// 不加碰撞（SimpleVehicle 自己有 BoxCollider）、車漆/玻璃調光澤、車燈自發光。
public class NPCVehicleImporter : AssetPostprocessor
{
    const string Dir = "Assets/MoveEvolution/Resources/Vehicles/";
    bool IsOurs => assetPath.StartsWith(Dir);

    public override uint GetVersion() => 3;

    void OnPreprocessModel()
    {
        if (!IsOurs) return;
        var mi = (ModelImporter)assetImporter;
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
        mi.addCollider = false;
        mi.isReadable = true;   // NpcDamage 撞凹車身要改頂點；不開的話打包後讀不到網格
        mi.importCameras = false;
        mi.importLights = false;
        mi.importAnimation = false;
        mi.animationType = ModelImporterAnimationType.None;
        mi.importNormals = ModelImporterNormals.Import;   // 用 Blender 調好的法線
    }

    void OnPostprocessMaterial(Material m)
    {
        if (!IsOurs) return;
        string n = m.name;
        void Smooth(float s, float metal)
        {
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", s);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
        }
        if (n.Contains("Paint")) Smooth(0.75f, 0.3f);
        else if (n.Contains("Glass")) Smooth(0.92f, 0f);
        else if (n.Contains("Chrome")) Smooth(0.85f, 1f);
        else if (n.Contains("Rim")) Smooth(0.6f, 0.8f);
        else if (n.Contains("Tire") || n.Contains("Black")) Smooth(0.15f, 0f);
        else if (n.Contains("Wood")) Smooth(0.2f, 0f);
        else if (n.Contains("White")) Smooth(0.7f, 0.1f);
        else if (n.Contains("Gray")) Smooth(0.35f, 0f);
        else if (n.Contains("Headlight") || n.Contains("Taillight") || n.Contains("Indicator"))
        {
            Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * (n.Contains("Headlight") ? 1.2f : 1.5f));
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            Smooth(0.9f, 0f);
        }
    }
}
