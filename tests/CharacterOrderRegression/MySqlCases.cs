using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

internal static class MySqlCases
{
    private static AppConfig Config()
    {
        var cfg = new AppConfig();
        cfg.MySql.ConnectionStringEnvironment = "CN100_CHARACTER_ORDER_TEST_MYSQL";
        var connection = new MySqlConnectionStringBuilder(MySqlNativeStorage.Connection(cfg));
        if (connection.Server is not ("127.0.0.1" or "localhost") ||
            !Regex.IsMatch(connection.Database, "^dnf100_character_order_test_[a-z0-9_]+$"))
            throw new InvalidOperationException("Character-order persistence tests require a dedicated local/tunneled test database.");
        return cfg;
    }

    internal static int Probe(string output)
    {
        var store = new CharStore(Config(), new FileLog(output), output);
        var expected = JsonSerializer.Deserialize<List<CharRow>>(File.ReadAllText(Path.Combine(output, "expected.json")))!;
        return store.ListCharacters(expected[0].AccountId).SequenceEqual(expected) ? 0 : 2;
    }

    internal static async Task Run(string output, Action<bool, string> check, string[] args)
    {
        var cfg = Config();
        CharStore.InitializeMySql(cfg);
        var log = new FileLog(output);
        var store = new CharStore(cfg, log, output);
        string suffix = Guid.NewGuid().ToString("N")[..10], account = "order_" + suffix;
        store.EnsureAccount(account);
        foreach (int slot in Enumerable.Range(0, 3))
            check(store.CreateCharacter(account, "Order" + slot + suffix, 0, slot) != null, "synthetic MySQL character is created");
        var initial = store.ListCharacters(account);
        var server = new GameServer(cfg, store, log);
        using var memory = new MemoryStream();
        var session = new GameSession { Authed = true, Account = account, Phase = "CharacterList", Roster = initial, Stream = memory };
        var dispatch = typeof(GameServer).GetMethod("DispatchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        async Task<bool> Send(ushort sequence, string hex)
        {
            memory.SetLength(0); session.CharacterOrderSequence = sequence;
            await (Task)dispatch.Invoke(server, [memory, session, "127.0.0.1", (ushort)295, Convert.FromHexString(hex)])!;
            memory.Position = 0;
            var frame = await Wire.ReadServerFrameAsync(memory, CancellationToken.None);
            bool expectedLength = session.Phase == "CharacterList" ? frame.Length == 24 : frame.Length >= 17 && frame[16] == 0;
            check(frame[0] == 1 && BitConverter.ToUInt16(frame, 1) == 295 && expectedLength,
                  "C295 dispatch acknowledges the selection operation or preserves the existing out-of-screen rejection");
            return frame[16] == 1;
        }
        check(await Send(1, "000000010000000102"), "actual server accepts an empty preferred slot");
        check(session.Roster[1].FavoriteSlot == 2 && store.ListCharacters(account)[1].FavoriteSlot == 2,
              "session and MySQL commit agree about the preferred slot");
        string held = JsonSerializer.Serialize(session.Roster);
        check(await Send(1, "000000010000000102") && JsonSerializer.Serialize(session.Roster) == held,
              "a repeated sequence is acknowledged without applying the placement twice");
        check(await Send(2, "0100000000000102000000"), "actual server swaps an occupied preferred position");
        held = JsonSerializer.Serialize(session.Roster);
        check(await Send(2, "0100000000000102000000") && JsonSerializer.Serialize(session.Roster) == held,
              "duplicate occupied-slot swap does not swap back");
        var reopened = new CharStore(cfg, log, output);
        check(reopened.ListCharacters(account).SequenceEqual(session.Roster), "preferred slots survive a fresh MySQL store instance");
        check(session.Roster.All(r => r.StateJson == initial.Single(o => o.Id == r.Id).StateJson),
              "real persisted placement leaves inventory, gold, quests and every state byte untouched");

        void Sql(string sql)
        {
            using var db = new MySqlConnection(MySqlNativeStorage.Connection(cfg)); db.Open();
            using var command = new MySqlCommand(sql, db); command.ExecuteNonQuery();
        }
        string trigger = "deny_order_" + suffix;
        int affected = session.Roster[0].Id;
        // A constraint in this disposable schema injects a real transactional write failure.
        // It needs no server-wide privileges or changes to binary-log/security settings.
        Sql($"ALTER TABLE cn100_characters ADD CONSTRAINT `{trigger}` CHECK (character_id<>{affected} OR COALESCE(CAST(JSON_UNQUOTE(JSON_EXTRACT(snapshot_json,'$.FavoriteSlot')) AS UNSIGNED),0)<>5)");
        held = JsonSerializer.Serialize(session.Roster);
        try
        {
            check(!await Send(3, "000000000000000105"), "database write rejection produces a failure acknowledgement");
            check(JsonSerializer.Serialize(session.Roster) == held &&
                new CharStore(cfg, log, output).ListCharacters(account).SequenceEqual(session.Roster),
                "failed preferred writes leave both durable placement and session placement unchanged");
        }
        finally { Sql($"ALTER TABLE cn100_characters DROP CHECK `{trigger}`"); }
        check(await Send(3, "000000000000000105"), "a failed durable write can be retried after the database recovers");

        session.Selected = session.Roster[0]; session.Phase = "Town";
        held = JsonSerializer.Serialize(store.ListCharacters(account));
        check(!await Send(4, "000000000000000101") && JsonSerializer.Serialize(store.ListCharacters(account)) == held,
              "town-state requests cannot change selection-screen placement");
        session.Selected = null; session.Phase = "CharacterList";
        check(await Send(5, "000101020000000000000000"), "preferred character can return to the ordinary list through real dispatch");

        var baseline = store.ListCharacters(account);
        var left = new CharacterOrderRequest(false, false, false, 0, true, 1);
        var right = left with { Target = 4 };
        var concurrent = await Task.WhenAll(Task.Run(() => store.ChangeCharacterOrder(account, baseline, left, out _)),
                                          Task.Run(() => store.ChangeCharacterOrder(account, baseline, right, out _)));
        check(concurrent.Count(s => s == CharacterOrderResult.Changed) == 1 &&
              concurrent.Count(s => s == CharacterOrderResult.Rejected) == 1,
              "concurrent writes from the same roster apply once and reject the stale placement");
        baseline = store.ListCharacters(account);
        var stale = new CharStore(cfg, log, output);
        check(store.ChangeCharacterOrder(account, baseline, left with { Target = 3 }, out var committed) == CharacterOrderResult.Changed,
              "current writer commits another preferred placement");
        check(stale.ChangeCharacterOrder(account, baseline, right with { Target = 2 }, out _) == CharacterOrderResult.PersistenceFailure &&
              new CharStore(cfg, log, output).ListCharacters(account).SequenceEqual(committed),
              "stale independent store cannot overwrite the current MySQL revision");

        File.WriteAllText(Path.Combine(output, "expected.json"), JsonSerializer.Serialize(committed));
        var process = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath!).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            process.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        foreach (string arg in new[] { "--restart-probe", "--output", Path.GetFullPath(output) }) process.ArgumentList.Add(arg);
        using var probe = Process.Start(process)!;
        var stdout = probe.StandardOutput.ReadToEndAsync(); var stderr = probe.StandardError.ReadToEndAsync();
        await probe.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);
        await Task.WhenAll(stdout, stderr);
        check(probe.ExitCode == 0, "preferred order survives an independent process restart and MySQL reload");
        await ServiceRepairCases.MySql(cfg,store,log,output,check);
        GuildFollowupCases.Run(cfg,store,log,output,check);
        await UpstreamDispatchCases.Run(cfg,new CharStore(cfg,log,output),log,output,check);
    }
}
