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
        NpcDrive = npcDrive;
        GoingToCity = true;
        ReturningToFactory = false;
        SceneManager.LoadScene(CityScene);
    }

    /// <summary>
    /// 齒輪用完：齒輪補滿、回車廠重新來過。
    /// 車子不清掉（帶回組裝畫面）、左上的存檔也都留著（存檔本來就不會因為失敗被刪）。
    /// </summary>
    public static void RestartCommission()
    {
        var c = CurrentCommission;
        if (c != null) PlayerProgress.RefillGears(c.id);
        BackToFactory(false);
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
