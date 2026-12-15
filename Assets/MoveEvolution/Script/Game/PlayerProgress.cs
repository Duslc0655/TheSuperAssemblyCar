using UnityEngine;

/// <summary>
/// 玩家進度（存在 PlayerPrefs，關掉遊戲還在）：點數、口碑、已解鎖零件、每個委託的最佳星數。
/// 循環：好評 → 口碑 +1（接到更多委託＝客源）；不論好壞都拿點數 → 解鎖新零件。
/// </summary>
public static class PlayerProgress
{
    const string Prefix = "ME_";
    public const int StartPoints = 15;

    public static int Points
    {
        get { return PlayerPrefs.GetInt(Prefix + "points", StartPoints); }
        set { PlayerPrefs.SetInt(Prefix + "points", Mathf.Max(0, value)); PlayerPrefs.Save(); }
    }

    public static int Reputation
    {
        get { return PlayerPrefs.GetInt(Prefix + "rep", 0); }
        set { PlayerPrefs.SetInt(Prefix + "rep", Mathf.Max(0, value)); PlayerPrefs.Save(); }
    }

    // 測試用：所有委託都能接
    public static bool UnlockAllCommissions
    {
        get { return PlayerPrefs.GetInt(Prefix + "allc", 0) == 1; }
        set { PlayerPrefs.SetInt(Prefix + "allc", value ? 1 : 0); PlayerPrefs.Save(); }
    }

    public static bool IsUnlocked(PartDef d)
    {
        if (d == null) return false;
        if (d.unlockCost <= 0) return true;
        return PlayerPrefs.GetInt(Prefix + "part_" + d.PartKey, 0) == 1;
    }

    public static bool TryUnlock(PartDef d)
    {
        if (IsUnlocked(d)) return true;
        if (Points < d.unlockCost) return false;
        Points -= d.unlockCost;
        PlayerPrefs.SetInt(Prefix + "part_" + d.PartKey, 1);
        PlayerPrefs.Save();
        return true;
    }

    public static int BestStars(int commissionId)
    {
        return PlayerPrefs.GetInt(Prefix + "stars_" + commissionId, 0);
    }

    public static bool IsAvailable(Commission c)
    {
        return UnlockAllCommissions || Reputation >= c.requiredReputation;
    }

    /// <summary>記錄一次實測結果，回傳這次拿到的點數。</summary>
    public static int Record(Commission c, bool success, int stars, float progress01, int bonus)
    {
        int gained;
        if (success)
        {
            gained = 20 + stars * 10 + bonus;
            // 好評（2 星以上）第一次拿到時，口碑 +1
            if (stars >= 2 && BestStars(c.id) < 2) Reputation += 1;
            if (stars > BestStars(c.id)) { PlayerPrefs.SetInt(Prefix + "stars_" + c.id, stars); PlayerPrefs.Save(); }
        }
        else
        {
            // 差評也給一點點數，才不會卡死在沒錢改車
            gained = 5 + Mathf.RoundToInt(10f * Mathf.Clamp01(progress01));
        }
        Points += gained;
        return gained;
    }

    public static void ResetAll()
    {
        PlayerPrefs.DeleteKey(Prefix + "points");
        PlayerPrefs.DeleteKey(Prefix + "rep");
        PlayerPrefs.DeleteKey(Prefix + "allc");
        foreach (var d in PartCatalog.All) PlayerPrefs.DeleteKey(Prefix + "part_" + d.PartKey);
        foreach (var c in CommissionBook.All) PlayerPrefs.DeleteKey(Prefix + "stars_" + c.id);
        PlayerPrefs.Save();
    }
}
