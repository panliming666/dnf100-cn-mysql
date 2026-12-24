using System.Reflection;
using FreshRoot;

internal static class StoryBossSettlementAuditCases
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException("FAIL "+name);
            checks++;
            Console.WriteLine("PASS "+name);
        }
        var route=SirocoQuestChain.ForQuest(3275);
        Check(route is {Quest:3275,Dungeon:239,First:70162,Target:0,Maze:2},
            "native Noire Ferra route and original maze remain intact");
        var baseRoom=route!.Rooms.Single(r=>r.Id==70168);
        var endRoom=route.Rooms.Single(r=>r.Id==70171);
        Check(!baseRoom.Layer && endRoom.Layer && baseRoom.X==5 && baseRoom.Y==0 &&
            endRoom.X==baseRoom.X && endRoom.Y==baseRoom.Y &&
            SirocoQuestChain.NextLayer(route,baseRoom)==endRoom,
            "base and ending layer remain original rooms on the same tile");
        var packet=new byte[10];
        SirocoQuestChain.ApplyDungeonInfo(packet,route);
        Check(packet[7]==2 && packet[8]==5 && packet[9]==0,
            "original maze and boss tile projection are unchanged");
        Check(!StoryEntry.NoResultCard(route.Dungeon),
            "original dungeon is eligible for ordinary result cards");

        Check(Packets.BaseRoomMonsters(baseRoom.Id).Any(m=>m.Item1==436 && m.Item2==70150 && m.Item4==3) &&
            Packets.BaseRoomMonsters(endRoom.Id).Any(m=>m.Item1==437 && m.Item2==70150 && m.Item4==3) &&
            Packets.RoomMonsterCount(baseRoom.Id)==1 && Packets.RoomMonsterCount(endRoom.Id)==1 &&
            Packets.IsExtendedFriend(endRoom.Id,440),
            "native placements distinguish base boss, actual ending boss and non-enemy AI actor");

        var row=new CharRow(1,"story_boss_test",0,"测试",41,0,"""{"accepted_quests":[3275]}""");
        var session=new GameSession
        {
            Authed=true,Account=row.AccountId,Selected=row,Phase="Dungeon",DungeonId=239,
            DungeonEnteredAt=DateTimeOffset.UnixEpoch.AddDays(1),AcceptedQuests=[3275],
            SirocoChainQuest=3275,ActiveDungeonRoute=route,MapId=baseRoom.Id,
            Room=Array.IndexOf(route.Rooms,baseRoom)
        };
        var ordinary=(bool)typeof(GameServer).GetMethod("IsOrdinaryStory",
            BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[session])!;
        Check(ordinary,"Noire Ferra uses ordinary atomic story-settlement path");
        // Shared terminal-room and in-room combat evidence checked by
        // CommitStoryClear. No database write or result-card grant is simulated.
        bool ClearEvidence()=>SirocoQuestChain.IsEndRoom(route,session.MapId) &&
            StoryScene.EndConfirmed(session);
        session.KilledByMap[baseRoom.Id]=[436];
        bool openingCombat=GameServer.StoryRoomCleared(session,baseRoom.Id);
        bool openingClear=ClearEvidence();
        session.MapId=endRoom.Id;
        session.Room=Array.IndexOf(route.Rooms,endRoom);
        Check(!ClearEvidence(),"arriving on the ending layer without a kill cannot settle");
        session.KilledByMap[endRoom.Id]=[436,440];
        Check(!ClearEvidence(),"wrong-layer boss identity and AI actor cannot satisfy actual ending combat");
        session.KilledByMap[endRoom.Id].Add(437);
        Check(ClearEvidence(),"defeating actual ending boss 437 satisfies the terminal room and combat checks");
        Check(openingCombat && !openingClear,"the opening base boss can be defeated without authorizing settlement");
        session.MapId=baseRoom.Id;session.Room=Array.IndexOf(route.Rooms,baseRoom);
        Check(!ClearEvidence(),"retreating to the opening base room cannot authorize settlement");

        var earlier=SirocoQuestChain.ForQuest(3274);
        Check(earlier is {Dungeon:239,Boss:70161,Target:70161,Maze:1} &&
            SirocoQuestChain.IsEndRoom(earlier,70161) && !SirocoQuestChain.IsEndRoom(earlier,70171),
            "another quest in Noire Ferra retains its own maze and ending");

        var other=SirocoQuestChain.ForQuest(3214);
        Check(other is {Dungeon:26} && SirocoQuestChain.IsEndRoom(other,53536) &&
            !SirocoQuestChain.IsEndRoom(other,70171),
            "unrelated story keeps its original ending and cannot settle on Noire Ferra layer");
        Console.WriteLine($"Story boss settlement contract: {checks} assertions passed (native route + combat eligibility; no DB, C46 persistence or real client).");
    }
}
