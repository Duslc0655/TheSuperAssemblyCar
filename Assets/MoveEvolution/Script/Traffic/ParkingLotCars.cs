using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 車廠停車場的停放車：城市模型裡原本是方塊車（Factory_Cars_car1～car5），
/// 場景載入時把方塊車藏起來，改放和路上 NPC 一樣的車子模型（自動貼地，各自有箱形碰撞）。
/// 位置是從方塊車網格算出來寫死的（網格座標，掛在原本那個物件底下，所以城市模型怎麼擺都跟著走）。
/// 不用改場景，有 Factory_Cars_ 物件的場景都會自動換。
/// </summary>
public static class ParkingLotCars
{
    // 每台：網格座標 x, z、車頭方向（度）、底部高度
    struct Spot { public float x, z, yaw, y0; public Spot(float x, float z, float yaw, float y0) { this.x = x; this.z = z; this.yaw = yaw; this.y0 = y0; } }

    const float A = 7.6f, B = 97.6f;   // 兩排停車格的方向

    static readonly (string mesh, Spot[] spots)[] Lots =
    {
        ("Factory_Cars_car1", new[] { new Spot(-136.01f, 25.25f, A, 0.12f), new Spot(-133.43f, 24.91f, A, 0.12f),
                                      new Spot(-136.94f, 37.98f, A, 0.12f), new Spot(-134.36f, 37.64f, A, 0.12f) }),
        ("Factory_Cars_car2", new[] { new Spot(-100.85f, 33.17f, A, 0.12f), new Spot(-111.16f, 34.55f, A, 0.12f), new Spot(-108.58f, 34.21f, A, 0.12f),
                                      new Spot(-112.82f, 22.16f, A, 0.12f), new Spot(-143.74f, 26.28f, A, 0.12f), new Spot(-134.00f, 71.08f, B, 0.07f) }),
        ("Factory_Cars_car3", new[] { new Spot(-113.74f, 34.89f, A, 0.12f), new Spot(-134.73f, 65.63f, B, 0.07f),
                                      new Spot(-135.46f, 60.18f, B, 0.07f), new Spot(-136.91f, 49.27f, B, 0.07f) }),
        ("Factory_Cars_car4", new[] { new Spot(-107.66f, 21.47f, A, 0.12f), new Spot(-117.97f, 22.84f, A, 0.12f),
                                      new Spot(-130.86f, 24.56f, A, 0.12f), new Spot(-137.64f, 43.82f, B, 0.07f) }),
        ("Factory_Cars_car5", new[] { new Spot(-102.51f, 20.78f, A, 0.12f), new Spot(-115.39f, 22.50f, A, 0.12f), new Spot(-128.28f, 24.22f, A, 0.12f),
                                      new Spot(-138.59f, 25.59f, A, 0.12f), new Spot(-136.18f, 54.72f, B, 0.07f) }),
    };

    // 和路上 NPC 差不多的車漆，偏日常一點
    static readonly Color[] Paints =
    {
        new Color(0.81f, 0.82f, 0.84f), new Color(0.96f, 0.96f, 0.95f), new Color(0.20f, 0.21f, 0.23f),
        new Color(0.78f, 0.16f, 0.14f), new Color(0.20f, 0.45f, 0.80f), new Color(0.55f, 0.58f, 0.62f),
        new Color(0.98f, 0.78f, 0.08f), new Color(0.35f, 0.62f, 0.30f),
    };

    const string Tag = "ParkedCar_";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnLoaded;
        SceneManager.sceneLoaded += OnLoaded;
        for (int i = 0; i < SceneManager.sceneCount; i++) Apply(SceneManager.GetSceneAt(i));
    }

    static void OnLoaded(Scene s, LoadSceneMode m) { Apply(s); }

    public static int Apply(Scene scene)
    {
        if (!scene.isLoaded) return 0;
        var prefab = Resources.Load<GameObject>("Vehicles/NPC_Sedan");
        if (prefab == null) return 0;
        int made = 0;
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!mr.name.StartsWith("Factory_Cars_")) continue;
                Spot[] spots = null;
                foreach (var lot in Lots) if (lot.mesh == mr.name) { spots = lot.spots; break; }
                if (spots == null) continue;
                var t = mr.transform;
                bool already = false;
                for (int c = 0; c < t.childCount; c++) if (t.GetChild(c).name.StartsWith(Tag)) { already = true; break; }
                if (already) continue;

                mr.enabled = false;
                // 方塊車的碰撞體也關掉，每台模型車自己加一個貼合的箱形碰撞（不然會撞到看不見的方塊）
                foreach (var oc in t.GetComponents<Collider>()) oc.enabled = false;
                var rng = new System.Random(mr.name.GetHashCode());
                for (int k = 0; k < spots.Length; k++)
                {
                    var sp = spots[k];
                    var car = Object.Instantiate(prefab, t, false);
                    car.name = Tag + k;
                    float yaw = sp.yaw + (rng.NextDouble() < 0.3 ? 180f : 0f);   // 有幾台倒車入庫
                    car.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                    car.transform.localPosition = new Vector3(sp.x, sp.y0 + 0.71f, sp.z);
                    car.transform.localScale = Vector3.one;
                    foreach (var col in car.GetComponentsInChildren<Collider>(true)) Object.Destroy(col);
                    // 貼地：往下找地面（停車場或地形），輪子剛好踩在上面
                    Bounds vb = default; bool first = true;
                    foreach (var r in car.GetComponentsInChildren<Renderer>(true)) { if (first) { vb = r.bounds; first = false; } else vb.Encapsulate(r.bounds); }
                    float best = float.NegativeInfinity;
                    foreach (var h in Physics.RaycastAll(new Vector3(vb.center.x, vb.min.y + 0.5f, vb.center.z), Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore))
                        if (!h.collider.transform.IsChildOf(t) && h.point.y > best) best = h.point.y;
                    if (best > float.NegativeInfinity) car.transform.position += Vector3.up * (best - vb.min.y);
                    var box = car.AddComponent<BoxCollider>();
                    box.center = new Vector3(0f, 0.02f, 0f);
                    box.size = new Vector3(2.0f, 1.45f, 4.4f);
                    var paint = Paints[rng.Next(Paints.Length)];
                    foreach (var r in car.GetComponentsInChildren<Renderer>(true))
                    {
                        var mats = r.materials;
                        for (int i = 0; i < mats.Length; i++)
                            if (mats[i].name.Contains("_Paint")) mats[i].color = paint;
                    }
                    made++;
                }
            }
        }
        return made;
    }
}
