#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>選單 Tools/黑閃實驗室/開啟場景：沒有就建一個（地板、小孩膠囊、車子替身、鏡頭、BlackFlashLab）。</summary>
public static class BlackFlashLabBuilder
{
    const string ScenePath = "Assets/MoveEvolution/Lab/BlackFlashLab.unity";

    [MenuItem("Tools/黑閃實驗室/開啟場景")]
    public static void Open()
    {
        if (System.IO.File.Exists(ScenePath)) { EditorSceneManager.OpenScene(ScenePath); return; }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.22f, 0.24f, 0.3f);

        var sun = new GameObject("Moon Light").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 0.4f;
        sun.color = new Color(0.7f, 0.78f, 1f);
        sun.transform.rotation = Quaternion.Euler(45f, -30f, 0f);

        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Ground";
        ground.transform.localScale = new Vector3(3f, 1f, 3f);
        Tint(ground, new Color(0.25f, 0.25f, 0.27f));

        // 小孩：跟遊戲裡一樣大小的膠囊（半高 0.45）
        var kid = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        kid.name = "Kid";
        kid.transform.position = new Vector3(0f, 0.45f, 0f);
        kid.transform.localScale = new Vector3(0.45f, 0.45f, 0.45f);
        Tint(kid, new Color(0.9f, 0.75f, 0.55f));

        var fist = new GameObject("Fist").transform;
        fist.position = new Vector3(0f, 0.6f, 0.3f);

        // 車子替身：看閃電和車的比例
        var car = GameObject.CreatePrimitive(PrimitiveType.Cube);
        car.name = "Car (stand-in)";
        car.transform.position = new Vector3(0f, 0.5f, 1.4f);
        car.transform.localScale = new Vector3(1.6f, 0.8f, 2.2f);
        Tint(car, new Color(0.3f, 0.45f, 0.7f));

        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.06f, 0.09f);
        cam.fieldOfView = 48f;
        camGo.transform.position = new Vector3(4.5f, 1.2f, 1.0f);
        camGo.transform.LookAt(new Vector3(0f, 0.6f, 0.6f));

        var lab = new GameObject("BlackFlashLab");
        var fx = lab.AddComponent<BlackFlashFx>();
        var l = lab.AddComponent<BlackFlashLab>();
        l.fx = fx; l.fist = fist; l.cam = cam; l.punchDir = Vector3.forward;

        EditorSceneManager.SaveScene(scene, ScenePath);
        Selection.activeGameObject = lab;
    }

    static void Tint(GameObject go, Color c)
    {
        var r = go.GetComponent<Renderer>();
        var m = new Material(r.sharedMaterial) { color = c };
        r.sharedMaterial = m;
    }
}
#endif
