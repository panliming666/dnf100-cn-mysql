using System.Collections.Concurrent;
using System.Reflection;
using FreshRoot;

internal static class StoryObjectContractAuditCases
{
    internal static void Run()
    {
        // Exercise production handlers with a live in-memory session, without
        // opening a database or pretending to save a newly completed objective.
        var folder = Path.Combine(Path.GetTempPath(), "cn100-story-object-" + Guid.NewGuid().ToString("N"));
        var game = new GameServer(new AppConfig(), null!, new FileLog(folder));
        try
        {
            int checks = 0;
            void Check(bool ok, string name)
            {
                if (!ok) throw new InvalidOperationException("FAIL " + name);
                checks++;
                Console.WriteLine("PASS " + name);
            }

            const uint quest = 3214, map = 53536, code = 80459;
            var route = SirocoQuestChain.ForQuest(quest);
            Check(route != null && route.Dungeon == 26 && route.Rooms.Any(r => r.Id == map),
                "native 3214 route contains the real scene room");
            var otherRoom = Array.FindIndex(route!.Rooms, r => r.Id != map);
            int sceneRoom = Array.FindIndex(route.Rooms, r => r.Id == map);
            Check(otherRoom >= 0, "route contains another native room for stale-map control");

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var online = (ConcurrentDictionary<int, GameSession>)typeof(GameServer).GetField("_online", flags)!.GetValue(game)!;
            var hold = typeof(GameServer).GetMethod("HoldStoryObject", flags)!;
            var resume = typeof(GameServer).GetMethod("ResumeStoryObjectAsync", flags)!;
            var handle = typeof(GameServer).GetMethod("HandleStorySceneObjectAsync", flags)!;
            var row = new CharRow(1, "story_object_test", 0, "测试", 37, 0,
                """{"accepted_quests":[3214]}""");
            var ready = row with { StateJson = """{"accepted_quests":[3214],"wisdom_map_ready":{"3214":true}}""" };
            Check(CharStore.QuestRemaining(row, quest) != 0 && CharStore.QuestRemaining(ready, quest) == 0,
                "fixture separates an unfinished objective from a previously ready objective");

            using var memory = new MemoryStream();
            var s = new GameSession
            {
                Authed = true, Account = row.AccountId, Selected = row, Stream = memory,
                Phase = "DungeonSelect", AcceptedQuests = [quest],
                ActiveDungeonRoute = route, SirocoChainQuest = quest, DungeonId = route.Dungeon,
                MapId = map, Room = sceneRoom, DungeonEnteredAt = DateTimeOffset.UnixEpoch.AddDays(1)
            };
            online[s.Selected.Id] = s;
            byte[] Report(uint objectCode)
            {
                var bytes = new byte[70];
                BitConverter.GetBytes(objectCode).CopyTo(bytes, 0);
                bytes[4] = bytes[5] = 255;
                bytes[37] = 1;
                return bytes;
            }
            bool Hold(byte[] bytes) => (bool)hold.Invoke(game, [s, bytes])!;
            void Resume() => ((Task)resume.Invoke(game, [memory, s])!).GetAwaiter().GetResult();
            bool Handle(byte[] bytes) => ((Task<bool>)handle.Invoke(game, [memory, s, code, bytes])!).GetAwaiter().GetResult();
            bool Untouched() => s.DestroyedQuestObjects.Count == 0 && !s.SettlementStarted &&
                !s.SettlementPublished && !StoryScene.EndConfirmed(s) && memory.Length == 0;

            var report = Report(code);
            Check(!Hold(Report(0)) && !Hold(report[..69]) && s.PendingStoryObject == null && Untouched(),
                "wrong object and short report do not create scene evidence");
            s.MapId = route.Rooms[otherRoom].Id; s.Room = otherRoom;
            Check(!Hold(report) && s.PendingStoryObject == null && Untouched(),
                "correct object on another room cannot create scene evidence");
            s.MapId = map; s.Room = sceneRoom;
            s.AcceptedQuests.Clear();
            Check(!Hold(report) && s.PendingStoryObject == null && Untouched(),
                "unaccepted objective cannot retain an early report");
            s.AcceptedQuests.Add(quest);

            Check(Hold(report) && s.PendingStoryObject is { } && Untouched(),
                "valid early object is held without advancing the unfinished objective");
            var first = s.PendingStoryObject!;
            Check(first.Character == row.Id && first.Entry == s.DungeonEnteredAt &&
                first.Route == quest && first.Dungeon == route.Dungeon && first.Map == map &&
                first.Code == code && first.Body.SequenceEqual(report) && !ReferenceEquals(first.Body, report),
                "pending report binds character, entry, route, dungeon, map and copied body");
            Check(Hold(report) && ReferenceEquals(first, s.PendingStoryObject) && Untouched(),
                "replayed early object retains only the first report");
            s.Phase = "Dungeon"; s.DungeonEnteredAt = s.DungeonEnteredAt.AddSeconds(1);
            Resume();
            Check(s.PendingStoryObject == null && Untouched() && CharStore.QuestRemaining(row, quest) != 0,
                "new dungeon entry discards stale pending report without completing the objective");

            s.Phase = "DungeonSelect";
            Check(Hold(report) && s.PendingStoryObject != null, "fresh early report is retained");
            s.Phase = "Dungeon"; s.MapId = route.Rooms[otherRoom].Id; s.Room = otherRoom;
            Resume();
            Check(s.PendingStoryObject == null && Untouched(),
                "room change discards pending report without settlement");
            s.MapId = map; s.Room = sceneRoom;

            // Already-ready is a synthetic persisted-state fixture, not a
            // successful database write. A fresh visit still needs its own object.
            s.Selected = ready;
            Check(Untouched(), "previously ready objective alone is not scene evidence");
            s.Phase = "DungeonSelect";
            Check(Hold(report) && Untouched(), "fresh scene evidence is held until load");
            s.Phase = "Dungeon";
            Resume();
            Check(s.PendingStoryObject == null && s.DestroyedQuestObjects.GetValueOrDefault((map, code)) == 1 &&
                StoryScene.EndConfirmed(s) && s.SettlementStarted && !s.SettlementPublished,
                "current early object confirms exactly one scene and starts settlement");
            long firstLength = memory.Length;
            Check(firstLength > 0, "first confirmation produces native output");
            Resume();
            Check(Handle(report) && memory.Length == firstLength &&
                s.DestroyedQuestObjects.GetValueOrDefault((map, code)) == 1,
                "duplicate resumed or direct report cannot publish a second settlement");
            memory.Position = 0;
            var frame = Wire.ReadServerFrameAsync(memory, CancellationToken.None).GetAwaiter().GetResult();
            Check(frame[0] == 0 && BitConverter.ToUInt16(frame, 1) == 31 && memory.Position == memory.Length,
                "exactly one native N31 clear notification is emitted");
            Console.WriteLine($"Story object contract: {checks} assertions passed (no DB; new objective persistence and real client not tested).");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
