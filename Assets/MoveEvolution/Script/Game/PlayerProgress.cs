using UnityEngine;

/// <summary>
/// 玩家進度（存在 PlayerPrefs，關掉遊戲還在）：點數、口碑、已解鎖零件、每個委託的最佳星數。
/// 循環：好評 → 口碑 +1（接到更多委託＝客源）；不論好壞都拿點數 → 解鎖新零件。
/// </summary>
public static class PlayerProgress
{
    const string Prefix = "ME_";
    // 點數從 0 開始，靠關卡獎勵慢慢解鎖。
    // 數值概念：5 位委託人第一次都拿 2 星 ≈ 200 點，全部可解鎖零件 ≈ 410 點 → 第一輪大約買得起一半，重玩、拿 3 星才買得齊。
    public const int StartPoints = 0;
    const int EconVersion = 2;   // 改了點數規則：舊的測試點數、已解鎖零件清掉重來（只做一次）

    static void Migrate()
    {
        if (PlayerPrefs.GetInt(Prefix + "econ", 0) >= EconVersion) return;
        PlayerPrefs.SetInt(Prefix + "econ", EconVersion);
        PlayerPrefs.SetInt(Prefix + "points", StartPoints);
        foreach (var d in PartCatalog.All) PlayerPrefs.DeleteKey(Prefix + "part_" + d.PartKey);
        PlayerPrefs.Save();
    }

    public static int Points
    {
        get { Migrate(); return PlayerPrefs.GetInt(Prefix + "points", StartPoints); }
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
            // 第一次過關全拿；已經過過的委託重玩只拿一半（避免一直刷同一關）
            gained = 15 + stars * 10 + bonus;
            if (BestStars(c.id) > 0) gained = Mathf.CeilToInt(gained * 0.5f);
            // 好評（2 星以上）第一次拿到時，口碑 +1
            if (stars >= 2 && BestStars(c.id) < 2) Reputation += 1;
            if (stars > BestStars(c.id)) { PlayerPrefs.SetInt(Prefix + "stars_" + c.id, stars); PlayerPrefs.Save(); }
        }
        else
        {
            // 差評也給一點點數，才不會卡死在沒錢改車
            gained = 3 + Mathf.RoundToInt(7f * Mathf.Clamp01(progress01));
        }
        Points += gained;
        return gained;
    }

    // ───── 齒輪挑戰：每張委託 3 個齒輪 ─────
    // 失敗 −1（同時送一次免費回車廠）；開到一半回車廠 −1（有免費的就用免費的）。
    // 齒輪還沒用完就過關 → 挑戰成功，額外 ChallengeBonus 點（只有第一次過關給，重玩不能刷）。
    // 齒輪用完不會懲罰：可以繼續玩、過關照樣拿一般點數，只是沒有挑戰獎勵。過關後齒輪補滿。
    public const int MaxGears = 3;
    public const int ChallengeBonus = 100;

    /// <summary>這張委託現在過關的話，拿不拿得到齒輪挑戰獎勵（還有齒輪、而且還沒過關過）。</summary>
    public static bool ChallengeAvailable(int id) { return Gears(id) > 0 && BestStars(id) == 0; }

    public static int Gears(int commissionId) { return Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "gears_" + commissionId, MaxGears), 0, MaxGears); }
    static void SetGears(int id, int v) { PlayerPrefs.SetInt(Prefix + "gears_" + id, Mathf.Clamp(v, 0, MaxGears)); PlayerPrefs.Save(); }
    public static bool FreeReturn(int id) { return PlayerPrefs.GetInt(Prefix + "freeback_" + id, 0) == 1; }
    static void SetFreeReturn(int id, bool v) { PlayerPrefs.SetInt(Prefix + "freeback_" + id, v ? 1 : 0); PlayerPrefs.Save(); }

    /// <summary>回車廠要花幾個齒輪（有失敗送的免費機會就是 0）。</summary>
    public static int ReturnCost(int id) { return FreeReturn(id) || Gears(id) <= 0 ? 0 : 1; }   // 用完了就不再扣

    /// <summary>失敗：扣 1 個，送一次免費回車廠。回傳剩幾個。</summary>
    public static int LoseGear(int id)
    {
        if (Gears(id) <= 0) return 0;   // 已經用完：不再扣（免費回車廠也不用送，本來就不扣）
        int g = Gears(id) - 1;
        SetGears(id, g);
        SetFreeReturn(id, true);
        return g;
    }

    /// <summary>回車廠：用掉免費機會或扣 1 個。回傳剩幾個。</summary>
    public static int SpendReturn(int id)
    {
        if (FreeReturn(id)) { SetFreeReturn(id, false); return Gears(id); }
        if (Gears(id) <= 0) return 0;
        int g = Gears(id) - 1;
        SetGears(id, g);
        return g;
    }

    /// <summary>齒輪補滿（過關）。</summary>
    public static void RefillGears(int id) { SetGears(id, MaxGears); SetFreeReturn(id, false); }

    public static void ResetAll()
    {
        PlayerPrefs.DeleteKey(Prefix + "points");
        PlayerPrefs.DeleteKey(Prefix + "rep");
        PlayerPrefs.DeleteKey(Prefix + "allc");
        TutorialGuide.ResetDone();   // 新手教學重新出現
        foreach (var d in PartCatalog.All) PlayerPrefs.DeleteKey(Prefix + "part_" + d.PartKey);
        foreach (var c in CommissionBook.All)
        {
            PlayerPrefs.DeleteKey(Prefix + "stars_" + c.id);
            PlayerPrefs.DeleteKey(Prefix + "gears_" + c.id);
            PlayerPrefs.DeleteKey(Prefix + "freeback_" + c.id);
        }
        PlayerPrefs.Save();
    }
}
