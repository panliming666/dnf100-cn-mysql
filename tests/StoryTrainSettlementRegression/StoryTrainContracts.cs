using System.Collections.Concurrent;
using System.Reflection;
using FreshRoot;

internal static class StoryTrainContracts
{
    internal const uint Quest=3581, Dungeon=91, Opening=70077, Ending=70078;
    internal const ushort OpeningActor=414, EndingActor=415, SceneActor=416;
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;

    internal static void Run(Action<bool,string> check)
    {
        var route=SirocoQuestChain.ForQuest(Quest);
        check(route is {Quest:3581,Dungeon:91,First:70072,Target:0,Maze:0,Boss:70078},
            "3581 native terminal is the real ending layer, not the opening base room");
        var opening=route!.Rooms.Single(r=>r.Id==Opening);
        var ending=route.Rooms.Single(r=>r.Id==Ending);
        check(route.Rooms.Length==7 && opening is {X:4,Y:0,Layer:false} && ending is {X:4,Y:0,Layer:true} &&
            SirocoQuestChain.NextLayer(route,opening)==ending && SirocoQuestChain.NextLayer(route,ending)==opening,
            "original rooms, same-cell transitions and grid remain intact");
        var mapInfo=new byte[10];SirocoQuestChain.ApplyDungeonInfo(mapInfo,route);
        check(mapInfo[7]==0 && mapInfo[8]==4 && mapInfo[9]==0 && !StoryEntry.NoResultCard(Dungeon),
            "original maze index, boss coordinates and result card eligibility preserved");
        check(Packets.BaseRoomMonsters(Opening).Any(m=>m.Item1==OpeningActor&&m.Item2==70136&&m.Item4==3) &&
            Packets.BaseRoomMonsters(Ending).Any(m=>m.Item1==EndingActor&&m.Item2==70136&&m.Item4==3) &&
            Packets.BaseRoomMonsters(Ending).Any(m=>m.Item1==SceneActor&&m.Item2==65478&&m.Item4==0) &&
            Packets.RoomMonsterCount(Opening)==1 && Packets.RoomMonsterCount(Ending)==1 &&
            Packets.IsExtendedFriend(Ending,SceneActor),
            "both native boss placements and the non-enemy scene actor are unchanged");
        var hunt=EpicQuests.GetHunt(Quest);
        check(hunt is {Targets.Length:1} && hunt.Targets[0].Dungeon==Dungeon &&
            hunt.Targets[0].Monster==70136 && hunt.Targets[0].Count==1,
            "original hunt target and count are unchanged");

        var row=new CharRow(1,"train_contract",0,"测试",73,0,"""{"accepted_quests":[3581]}""");
        var session=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Phase="Dungeon",
            DungeonId=Dungeon,DungeonEnteredAt=DateTimeOffset.UnixEpoch.AddDays(1),AcceptedQuests=[Quest],
            SirocoChainQuest=Quest,ActiveDungeonRoute=route,MapId=Opening,Room=Array.IndexOf(route.Rooms,opening)};
        bool ClearEvidence()=>SirocoQuestChain.IsEndRoom(route,session.MapId)&&StoryScene.EndConfirmed(session);
        session.KilledByMap[Opening]=[OpeningActor];
        check(GameServer.StoryRoomCleared(session,Opening) && !ClearEvidence(),
            "opening boss death cannot authorize terminal settlement");
        session.MapId=Ending;session.Room=Array.IndexOf(route.Rooms,ending);
        check(!ClearEvidence(),"arrival alone cannot settle");
        session.KilledByMap[Ending]=[OpeningActor,SceneActor];
        check(!ClearEvidence(),"opening actor and non-enemy scene actor cannot satisfy ending combat");
        session.KilledByMap[Ending].Add(EndingActor);
        check(ClearEvidence(),"actual ending boss 415 satisfies native terminal and combat checks");
        session.MapId=Opening;session.Room=Array.IndexOf(route.Rooms,opening);
        check(!ClearEvidence(),"returning to opening room cannot settle even after real final kill");

        // Strict resolver controls: same raw map pair with another quest,
        // dungeon, maze, target or invalid layer/coordinate cannot be rewritten.
        var resolve=typeof(SirocoQuestChain).GetMethod("ResolveStoryRooms",BindingFlags.Static|BindingFlags.NonPublic)!;
        SirocoQuestChain.Layout Resolve(SirocoQuestChain.Layout raw)=>
            (SirocoQuestChain.Layout)resolve.Invoke(null,[raw])!;
        var raw=route with {Boss=Opening};
        check(Resolve(raw).Boss==Ending,"precise raw production layout resolves original ending layer");
        foreach(var invalid in new[]{
            raw with {Quest=3582},raw with {Dungeon=92},raw with {Maze=1},raw with {Target=Opening},
            raw with {Rooms=raw.Rooms.Select(r=>r.Id==Ending?r with {Layer=false}:r).ToArray()},
            raw with {Rooms=raw.Rooms.Select(r=>r.Id==Ending?r with {X=3}:r).ToArray()}})
            check(Resolve(invalid).Boss==Opening,"resolver preserves unrelated or inconsistent layout");
        var older=SirocoQuestChain.ForQuest(3275);
        check(older is {Quest:3275,Dungeon:239,Boss:70171,Target:0,Maze:2} &&
            SirocoQuestChain.IsEndRoom(older,70171) && !SirocoQuestChain.IsEndRoom(older,70168) &&
            !SirocoQuestChain.IsEndRoom(older,Ending),
            "previous verified Noire Ferra ending correction is unchanged");

        // Actual production C45 handler, synthetic known loaded base cache.
        // No fake C37 persistence or fabricated combat success.
        var folder=Path.Combine(Path.GetTempPath(),"cn100-train-contract-"+Guid.NewGuid().ToString("N"));
        var game=new GameServer(new AppConfig(),null!,new FileLog(folder));
        var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",Flags)!.GetValue(game)!;
        var move=typeof(GameServer).GetMethod("HandleSirocoChainMoveAsync",Flags)!;
        using var memory=new MemoryStream();
        session.Stream=memory;session.KilledByMap.Clear();
        session.LoadedRooms[(4,0)]=Opening;online[row.Id]=session;
        var request=new byte[64];request[0]=3;request[1]=0;request[10]=1;
        bool handled=((Task<bool>)move.Invoke(game,[memory,session,request])!).GetAwaiter().GetResult();
        check(handled && session.MapId==Opening && session.Phase=="Dungeon" && memory.Length==0,
            "wrong-cell layer request cannot leave its actual base room");
        request[0]=4;
        handled=((Task<bool>)move.Invoke(game,[memory,session,request])!).GetAwaiter().GetResult();
        memory.Position=0;
        var frames=new List<byte[]>();
        while(memory.Position<memory.Length)
            frames.Add(Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult());
        check(handled && session.MapId==Ending && session.Phase=="DungeonSelect" &&
            frames.Count==2 && frames[0][0]==1 && BitConverter.ToUInt16(frames[0],1)==45 &&
            frames[1][0]==0 && BitConverter.ToUInt16(frames[1],1)==29,
            "real C45 acknowledges exactly one normal transition into original ending layer");
        var packet=frames[1][16..];
        check(packet.Length>=23 && packet[0]==4 && packet[1]==0 && packet[2]==1 &&
            packet[13]==1 && BitConverter.ToUInt32(packet,14)==Ending &&
            session.LoadedRooms[(4,0)]==Opening && session.PendingRoom==null,
            "N29 full layer entry retains real map 70078 and the base-room cache");
    }
}
