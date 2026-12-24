using FreshRoot;

internal static class BattlePassVisitAuditCases
{
    internal static void Run()
    {
        int checks = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("FAIL " + name);
            checks++;
            Console.WriteLine("PASS " + name);
        }

        var row = new CharStore.BattlePassMissionRow { Id = 2 };
        var unrelated = new CharStore.BattlePassMissionRow { Id = 14 };
        var state = new CharStore.BattlePassState { Daily = [row, unrelated] };
        Check(GameServer.TryApplyBattlePassShopVisit(state, 2, int.MaxValue, 0, out bool changed) && changed,
            "first active shop visit advances once");
        Check(row.Count == 1 && row.Ready && !row.Claimed && unrelated.Count == 0,
            "client count is ignored and other tasks are unchanged");
        Check(GameServer.TryApplyBattlePassShopVisit(state, 2, 1, 0, out changed) && !changed && row.Count == 1,
            "replayed shop visit requires no persistence");
        row.Claimed = true;
        Check(GameServer.TryApplyBattlePassShopVisit(state, 2, 1, 0, out changed) && !changed,
            "already claimed mission is not mutated");

        var absent = new CharStore.BattlePassState { Seasonal = [new() { Id = 2 }] };
        Check(!GameServer.TryApplyBattlePassShopVisit(absent, 2, 1, 0, out changed) && !changed
            && absent.Seasonal[0].Count == 0, "not a current daily or weekly mission");
        var invalid = new CharStore.BattlePassMissionRow { Id = 2 };
        var invalidState = new CharStore.BattlePassState { Daily = [invalid] };
        Check(!GameServer.TryApplyBattlePassShopVisit(invalidState, 14, 1, 0, out changed) && !changed,
            "wrong mission id rejected");
        Check(!GameServer.TryApplyBattlePassShopVisit(invalidState, 2, 0, 0, out changed) && !changed,
            "zero visit count rejected");
        Check(!GameServer.TryApplyBattlePassShopVisit(invalidState, 2, -1, 0, out changed) && !changed,
            "negative visit count rejected");
        Check(!GameServer.TryApplyBattlePassShopVisit(invalidState, 2, 1, 1, out changed) && !changed
            && invalid.Count == 0 && !invalid.Ready, "nonzero reserved value rejected without mutation");

        Console.WriteLine($"Battle pass shop visit contract: {checks} assertions passed.");
    }
}
