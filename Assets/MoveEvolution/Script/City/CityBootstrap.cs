using UnityEngine;
using UnityEngine.SceneManagement;

// 城市場景（SampleScene）一載入就自動加上 NPC 車流；從車廠按「出發實測」過來時，再加上玩家的車。
// 不用改城市場景檔。
static class CityBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != TestDriveSession.CityScene) return;

        CityTestDrive drive = null;
        if (TestDriveSession.GoingToCity && TestDriveSession.Blueprint != null && Object.FindFirstObjectByType<CityTestDrive>() == null)
        {
            var go = new GameObject("CityTestDrive");
            SceneManager.MoveGameObjectToScene(go, scene);
            drive = go.AddComponent<CityTestDrive>();
        }

        if (Object.FindFirstObjectByType<RescueService>() == null && RoadNetwork.Instance != null)
        {
            var rs = new GameObject("RescueService");
            SceneManager.MoveGameObjectToScene(rs, scene);
            rs.AddComponent<RescueService>();
        }

        if (Object.FindFirstObjectByType<CityTraffic>() == null && RoadNetwork.Instance != null)
        {
            var go = new GameObject("CityTraffic");
            SceneManager.MoveGameObjectToScene(go, scene);
            var traffic = go.AddComponent<CityTraffic>();
            if (drive != null) traffic.keepClearOf = drive.CarTransform;
        }
    }
}
