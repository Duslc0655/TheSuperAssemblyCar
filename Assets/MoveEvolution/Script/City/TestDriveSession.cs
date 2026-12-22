using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 車廠 ↔ 城市之間要帶的資料：玩家組好的車（藍圖）、要玩家開還是 NPC 開。
/// 換場景時靜態欄位不會消失，所以直接放這裡。
/// </summary>
public static class TestDriveSession
{
    public const string CityScene = "SampleScene";
    public const string FactoryScene = "CarBuilder";

    public static CarBlueprint Blueprint;
    public static bool NpcDrive;              // false = 玩家親駕，true = NPC 自動
    public static bool GoingToCity;           // 城市場景載入時要生成玩家的車（並跳過開始畫面）
    public static bool ReturningToFactory;    // 回到車廠時要把藍圖擺回格子上
    public static int CommissionId;           // 目前接的委託，0 = 自由試駕
    public static bool OpenOrders;            // 回到車廠時打開委託看板（下一位委託人）

    public static Commission CurrentCommission => CommissionId > 0 ? CommissionBook.Get(CommissionId) : null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        Blueprint = null; NpcDrive = false; GoingToCity = false; ReturningToFactory = false;
        CommissionId = 0; OpenOrders = false;
    }

    public static void GoToCity(CarBlueprint bp, bool npcDrive)
    {
        Blueprint = bp;
        NpcDrive = false;   // 12-20 拿掉 NPC 自動駕駛：一律玩家親駕（參數留著，舊的呼叫不用改）
        GoingToCity = true;
        ReturningToFactory = false;
        SceneManager.LoadScene(CityScene);
    }

    /// <summary>回到封面標題（重置進度後）：把帶在身上的車、委託都丟掉。</summary>
    public static void BackToTitle()
    {
        Reset();
        OrderBook.Current = null;
        OrderBook.Free = false;
        Time.timeScale = 1f;
        SceneManager.LoadScene(CityScene);   // GoingToCity = false → TitleScreen 會顯示封面
    }

    public static void BackToFactory(bool openOrders = false)
    {
        OpenOrders = openOrders;
        if (openOrders) CommissionId = 0;
        GoingToCity = false;
        ReturningToFactory = Blueprint != null;
        SceneManager.LoadScene(FactoryScene);
    }
}
