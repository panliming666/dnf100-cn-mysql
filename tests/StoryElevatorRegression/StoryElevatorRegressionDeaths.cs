using System.Collections.Concurrent;
using System.Reflection;
using FreshRoot;

internal static class StoryElevatorRegressionDeaths
{
    internal static void Run(Action<bool,string> check)
    {
        var folder=Path.Combine(Path.GetTempPath(),"cn100-elevator-"+Guid.NewGuid().ToString("N"));
        var game=new GameServer(new AppConfig(),null!,new FileLog(folder));
        try
        {
            const ushort guard=423, finalActor=441;
            const uint quest=3352, map=76384;
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
            var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",flags)!;
            var route=SirocoQuestChain.ForQuest(quest);
            var row=new CharRow(1,"elevator_test",0,"测试",50,0,
                """{"accepted_quests":[3352]}""");

            GameSession Session(long entry)
            {
                var s=new GameSession{Authed=true,Account=row.AccountId,Selected=row,
                    Phase="Dungeon",Stream=new MemoryStream(),AcceptedQuests=[quest],ActiveDungeonRoute=route,
                    SirocoChainQuest=quest,DungeonId=route.Dungeon,MapId=map,
                    Room=Array.FindIndex(route.Rooms,r=>r.Id==map),
                    DungeonEnteredAt=DateTimeOffset.UnixEpoch.AddSeconds(entry)};
                online[row.Id]=s;
                return s;
            }
            static byte[] Death(uint actor,int size=38)
            {
                var result=new byte[size];
                BitConverter.GetBytes(actor).CopyTo(result,0);
                return result;
            }
            List<(byte Class,ushort Op,byte[] Body)> Send(GameSession s,byte[] body)
            {
                var memory=(MemoryStream)s.Stream!;
                memory.SetLength(0);
                ((Task)dispatch.Invoke(game,[memory,s,"synthetic-elevator",(ushort)39,body,null,null])!)
                    .GetAwaiter().GetResult();
                memory.Position=0;
                var frames=new List<(byte,ushort,byte[])>();
                while(memory.Position<memory.Length)
                {
                    var frame=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
                    frames.Add((frame[0],BitConverter.ToUInt16(frame,1),frame[16..]));
                }
                return frames;
            }
            bool NoReward(GameSession s)=>s.Kills==0 && s.GroundDrops.Count==0 &&
                s.Selected==row && !s.SettlementStarted && !s.SettlementPublished;
            bool NoDeath(GameSession s)=>!s.KilledByMap.TryGetValue(map,out var dead) || dead.Count==0;
            bool Empty(GameSession s,List<(byte Class,ushort Op,byte[] Body)> frames) =>
                frames.Count==0 && NoDeath(s) && NoReward(s);

            var session=Session(100);
            using var memory=session.Stream!;
            check(Empty(session,Send(session,Death(guard))),"early hidden guard death cannot advance elevator");
            check(Empty(session,Send(session,Death(999))),"unregistered wave actor is ignored by common C39");
            check(Empty(session,Send(session,Death(finalActor,4))),"short forged final report cannot stop elevator");
            var obj=Death(finalActor,70);obj[4]=obj[5]=255;obj[37]=1;
            check(Empty(session,Send(session,obj)),"passive-object-shaped report cannot masquerade as final actor");
            session.Phase="DungeonSelect";
            check(Empty(session,Send(session,Death(finalActor))),"before room load the final report is ignored");
            session.Phase="Dungeon";
            session.PlayerDead=true;
            check(Empty(session,Send(session,Death(finalActor))),"dead character cannot stop elevator");
            session.PlayerDead=false;
            session.AcceptedQuests.Clear();
            check(Empty(session,Send(session,Death(finalActor))),"unaccepted story cannot stop elevator");
            session.AcceptedQuests.Add(quest);
            session.DungeonEnteredAt=default;
            check(Empty(session,Send(session,Death(finalActor))),"no current entry cannot stop elevator");
            session.DungeonEnteredAt=DateTimeOffset.UnixEpoch.AddSeconds(100);
            session.SirocoChainQuest=3353;
            check(Empty(session,Send(session,Death(finalActor))),"wrong route cannot stop elevator");
            session.SirocoChainQuest=quest;
            session.MapId=76383;
            session.Room=Array.FindIndex(route.Rooms,r=>r.Id==76383);
            check(Empty(session,Send(session,Death(finalActor))),"same-tile base room cannot report layer final actor");
            session.MapId=map;
            session.Room=Array.FindIndex(route.Rooms,r=>r.Id==map);

            var frames=Send(session,Death(finalActor));
            check(frames.Count==2 && frames[0].Class==0 && frames[0].Op==254 &&
                frames[0].Body.SequenceEqual(new byte[]{0,1}) && frames[1].Class==0 && frames[1].Op==38 &&
                frames[1].Body.SequenceEqual(Packets.GroundDeath(finalActor,0,[])),
                "actual loaded final actor emits original stop N254 then no-reward N38");
            check(session.KilledByMap[map].SetEquals([(uint)finalActor]) && NoReward(session),
                "only final actor is recorded; no ordinary kill count, loot, EXP or settlement");
            frames=Send(session,Death(finalActor));
            check(frames.Count==1 && frames[0].Class==0 && frames[0].Op==38 &&
                frames[0].Body.SequenceEqual(Packets.GroundDeath(finalActor,0,[])) &&
                session.KilledByMap[map].Count==1 && NoReward(session),
                "duplicate final actor uses common replay without repeating N254");
            frames=Send(session,Death(guard));
            check(frames.Count==1 && frames[0].Class==0 && frames[0].Op==38 &&
                frames[0].Body.SequenceEqual(Packets.GroundDeath(guard,0,[])) &&
                session.KilledByMap[map].SetEquals([(uint)finalActor,(uint)guard]) && NoReward(session),
                "actual subsequent guard report clears the hidden guard without rewards or second stop");
            frames=Send(session,Death(guard));
            check(frames.Count==1 && frames[0].Op==38 && NoReward(session),
                "duplicate guard cannot award loot or repeat stop");
            check(Packets.StartMap(map,123u,session.KilledByMap[map])[18]==0,
                "existing N29 dead-actor filtering does not respawn removed fixtures");

            var next=Session(101);
            using var nextMemory=next.Stream!;
            frames=Send(session,Death(finalActor));
            check(frames.All(f=>f.Op!=254),"stale socket is rejected before elevator processing");
            check(Empty(next,Send(next,Death(guard))),"new entry does not inherit previous final actor evidence");
            // Use the existing longer ordinary actor report shape as a
            // compatibility control; no new reason/owner fields are assumed.
            frames=Send(next,Death(finalActor,74));
            check(frames.Count(f=>f.Op==254)==1 && frames.Count(f=>f.Op==38)==1 &&
                next.KilledByMap[map].SetEquals([(uint)finalActor]) && NoReward(next),
                "a fresh loaded entry can legitimately stop only on its own final actor");
        }
        finally { Directory.Delete(folder,recursive:true); }
    }
}
