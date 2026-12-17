#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>退出 Play 時，把 BlackFlashLab 暫存的數值寫回場景裡的 BlackFlashFx / BlackFlashSparks 並存檔。</summary>
[InitializeOnLoad]
static class BlackFlashLabKeeper
{
    static BlackFlashLabKeeper()
    {
        EditorApplication.playModeStateChanged += OnState;
    }

    static void OnState(PlayModeStateChange st)
    {
        if (st != PlayModeStateChange.EnteredEditMode) return;
        string path = BlackFlashLab.PendingPath;
        if (!System.IO.File.Exists(path)) return;
        string[] parts = System.IO.File.ReadAllText(path).Split('\n');
        System.IO.File.Delete(path);

        var fx = Object.FindFirstObjectByType<BlackFlashFx>();
        var sp = Object.FindFirstObjectByType<BlackFlashSparks>();
        if (fx != null && parts.Length > 0 && parts[0].Length > 2)
        {
            Undo.RecordObject(fx, "Keep BlackFlash values");
            JsonUtility.FromJsonOverwrite(parts[0], fx);
            fx.timeScale = 1f;   // 慢動作只是實驗室用的
            EditorUtility.SetDirty(fx);
        }
        if (sp != null && parts.Length > 1 && parts[1].Length > 2)
        {
            Undo.RecordObject(sp, "Keep BlackFlash values");
            JsonUtility.FromJsonOverwrite(parts[1], sp);
            sp.timeScale = 1f;
            EditorUtility.SetDirty(sp);
        }
        var go = fx != null ? fx.gameObject : sp != null ? sp.gameObject : null;
        if (go == null) return;
        EditorSceneManager.MarkSceneDirty(go.scene);
        EditorSceneManager.SaveScene(go.scene);
        Debug.Log("[黑閃實驗室] Play 中調的數值已保留並存檔");
    }
}
#endif
