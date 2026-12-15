using UnityEngine;

public enum VehicleKind { Bicycle, Motorcycle, Sedan, Truck, Bus, TowAmbulance }

/// <summary>NPC 交通工具的規格表。想調手感就改這裡。</summary>
[System.Serializable]
public struct VehicleSpec
{
    public VehicleKind kind;
    public Vector3 size;          // 碰撞盒大小 (寬, 高, 長)，長 = Z
    public float mass;
    public float maxSpeedKmh;
    public float accel;           // 最大加速度 m/s^2
    public float brake;           // 最大煞車減速度 m/s^2
    public float wheelbase;       // 軸距，決定轉彎半徑
    public float maxSteerDeg;     // 最大轉向角
    public float crashDeltaV;     // 受撞擊速度變化超過此值就翻車/報廢 (m/s)
    public float laneOffset;      // 預設走道路的哪一側（右為正）
    public Color color;
    public string model;          // Resources 底下的模型路徑（空字串 = 用方塊）；用 | 分隔多款外觀，生成時隨機挑一款
    public float wheelRadius;     // 模型輪子半徑，算輪子轉速用

    public static VehicleSpec Get(VehicleKind k)
    {
        switch (k)
        {
            case VehicleKind.Bicycle:
                return new VehicleSpec { kind = k, size = new Vector3(0.6f, 1.1f, 1.8f), mass = 85f, maxSpeedKmh = 18f, accel = 1.5f, brake = 5f, wheelbase = 1.1f, maxSteerDeg = 35f, crashDeltaV = 1.2f, laneOffset = 2.8f, color = new Color(0.2f, 0.7f, 0.3f), model = "Vehicles/NPC_Bike", wheelRadius = 0.31f };
            case VehicleKind.Motorcycle:
                return new VehicleSpec { kind = k, size = new Vector3(0.8f, 1.2f, 2.1f), mass = 220f, maxSpeedKmh = 55f, accel = 4f, brake = 8f, wheelbase = 1.4f, maxSteerDeg = 30f, crashDeltaV = 1.6f, laneOffset = 1.4f, color = new Color(0.9f, 0.5f, 0.1f), model = "Vehicles/NPC_Scooter|Vehicles/NPC_Naked", wheelRadius = 0.27f };
            case VehicleKind.Bus:
                return new VehicleSpec { kind = k, size = new Vector3(2.5f, 3.3f, 10.0f), mass = 11000f, maxSpeedKmh = 40f, accel = 1.6f, brake = 5f, wheelbase = 4.68f, maxSteerDeg = 45f, crashDeltaV = 10f, laneOffset = 0f, color = new Color(0.10f, 0.42f, 0.78f), model = "Vehicles/NPC_Bus", wheelRadius = 0.50f };
            case VehicleKind.Truck:
                return new VehicleSpec { kind = k, size = new Vector3(2.2f, 2.6f, 6.5f), mass = 4500f, maxSpeedKmh = 45f, accel = 2.0f, brake = 6f, wheelbase = 3.84f, maxSteerDeg = 38f, crashDeltaV = 9f, laneOffset = 0f, color = new Color(0.10f, 0.25f, 0.52f), model = "Vehicles/NPC_Truck", wheelRadius = 0.49f };
            case VehicleKind.TowAmbulance:   // 救護拖吊車：RescueService 派出來的，撞不壞
                return new VehicleSpec { kind = k, size = new Vector3(2.4f, 3.2f, 9.0f), mass = 9000f, maxSpeedKmh = 60f, accel = 2.4f, brake = 7f, wheelbase = 5.2f, maxSteerDeg = 40f, crashDeltaV = 999f, laneOffset = 0f, color = new Color(0.92f, 0.93f, 0.94f), model = "Vehicles/NPC_TowAmbulance", wheelRadius = 0.5f };
            default:
                return new VehicleSpec { kind = k, model = "Vehicles/NPC_Sedan", wheelRadius = 0.34f, size = new Vector3(1.9f, 1.4f, 4.4f), mass = 1300f, maxSpeedKmh = 50f, accel = 3.5f, brake = 8f, wheelbase = 2.7f, maxSteerDeg = 30f, crashDeltaV = 6f, laneOffset = 0f, color = new Color(0.25f, 0.45f, 0.9f) };
        }
    }
}
