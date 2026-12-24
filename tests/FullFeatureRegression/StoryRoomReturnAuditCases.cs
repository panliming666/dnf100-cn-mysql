using System.Collections.Concurrent;
using System.Reflection;
using FreshRoot;

internal static class StoryRoomReturnAuditCases
{
    internal static void Run()
    {
        var folder=Path.Combine(Path.GetTempPath(),"cn100-story-return-"+Guid.NewGuid().ToString("N"));
        var game=new GameServer(new AppConfig(),null!,new FileLog(folder));
        try
        {
            int checks=0;
            void Check(bool ok,string name)
            {
                if(!ok)throw new InvalidOperationException("FAIL "+name);
                checks++;
                Console.WriteLine("PASS "+name);
            }
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
            var move=typeof(GameServer).GetMethod("HandleSirocoChainMoveAsync",flags)!;
            var visit=typeof(GameServer).GetMethod("RoomVisitPacket",BindingFlags.Static|BindingFlags.NonPublic)!;
            var cases=new (uint Quest,uint Layer,uint Base)[]
            {
                (3204,53501,53480),(3214,53544,53530),(3444,53662,53654),(3599,76113,76114),
                (12147,100000294,292106830),(12165,100000295,292106929),
                (12368,100001965,100001824),(12424,100003348,100003323)
            };
            GameSession Session(uint quest,uint source)
            {
                var route=SirocoQuestChain.ForQuest(quest);
                var row=new CharRow((int)quest,"story_return",0,"测试",100,0,
                    $"{{\"accepted_quests\":[{quest}]}}");
                var s=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Stream=new MemoryStream(),
                    AcceptedQuests=[quest],Phase="Dungeon",ActiveDungeonRoute=route,SirocoChainQuest=quest,
                    DungeonId=route.Dungeon,MapId=source,Room=Array.FindIndex(route.Rooms,r=>r.Id==source)};
                online[row.Id]=s;
                return s;
            }
            byte[] Move(GameSession s,uint expected)
            {
                var source=s.ActiveDungeonRoute.Rooms[s.Room];
                var request=new byte[64];request[0]=source.X;request[1]=source.Y;request[10]=1;
                var memory=(MemoryStream)s.Stream!;
                bool handled=((Task<bool>)move.Invoke(game,[memory,s,request])!).GetAwaiter().GetResult();
                Check(handled && s.MapId==expected && s.Phase=="DungeonSelect","native C45 selects its original map");
                memory.Position=0;
                var result=new List<byte[]>();
                while(memory.Position<memory.Length)
                    result.Add(Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult());
                Check(result.Count==2 && result[0][0]==1 && BitConverter.ToUInt16(result[0],1)==45 &&
                    result[1][0]==0 && BitConverter.ToUInt16(result[1],1)==29,"native C45 ack precedes exactly one N29");
                return result[1][16..];
            }
            bool Full(byte[] body,uint map,byte transition) =>
                body.Length>=23 && body[2]==transition && body[13]==1 && BitConverter.ToUInt32(body,14)==map;
            bool Revisit(byte[] body,byte transition) =>
                body.Length==16 && body[2]==transition && body[13]==0 && body[15]==byte.MaxValue;

            foreach(var (quest,layer,baseMap) in cases)
            {
                var s=Session(quest,layer);
                using var memory=s.Stream!;
                var target=s.ActiveDungeonRoute.Rooms.Single(r=>r.Id==baseMap && !r.Layer);
                // C37's cache effect is a test fixture, not a DB-backed C37.
                s.LoadedRooms[(target.X,target.Y)]=baseMap;
                var n29=Move(s,baseMap);
                Check(Revisit(n29,2) && n29[0]==target.X && n29[1]==target.Y &&
                    s.PendingRoom==null && s.LoadedRooms[(target.X,target.Y)]==baseMap,
                    $"{quest}: loaded base return ({layer}->{baseMap}) preserves transition 2 without rebuilding room");
            }

            var loaded=Session(3214,53530);
            using(var memory=loaded.Stream!)
            {
                loaded.LoadedRooms[(0,2)]=53530;
                var n29=Move(loaded,53544);
                Check(Full(n29,53544,1) && loaded.PendingRoom==null &&
                    loaded.LoadedRooms[(0,2)]==53530,"layer entry keeps full packet and cannot replace base cache");
            }

            foreach(bool wrongMap in new[]{false,true})
            {
                var s=Session(3214,53544);
                using var memory=s.Stream!;
                if(wrongMap)s.LoadedRooms[(0,2)]=53531;
                var n29=Move(s,53530);
                Check(Full(n29,53530,2) && s.PendingRoom==(0,2,53530u),
                    wrongMap ? "different cached map still requires full packet and fresh C37" :
                        "new entry with empty cache still requires full packet and fresh C37");
                Check(!s.LoadedRooms.TryGetValue((0,2),out var map) || map!=53530,
                    "full packet alone never marks base loaded before C37");
            }

            // Explicit policy controls for RoomVisitPacket, which is shared by
            // non-story routes and special dungeons. Do not simulate raid entry.
            foreach(var control in new[]{"no-story","wrong-route","special","wrong-cell","layer-not-base"})
            {
                var s=Session(3214,53530);
                using var memory=s.Stream!;
                var packet=Packets.StartMap(53530,523124044u);
                packet[0]=0;packet[1]=2;packet[2]=2;
                s.LoadedRooms[(0,2)]=53530;
                if(control=="no-story"){s.ActiveDungeonRoute=s.ActiveDungeonRoute with {Quest=0};s.SirocoChainQuest=0;}
                else if(control=="wrong-route")s.SirocoChainQuest=3204;
                else if(control=="special")s.SpecialRunKind=8;
                else if(control=="wrong-cell"){packet[0]=1;s.LoadedRooms[(1,2)]=53530;}
                else if(control=="layer-not-base")
                {
                    s.MapId=53544;s.Room=Array.FindIndex(s.ActiveDungeonRoute.Rooms,r=>r.Id==53544);
                    packet=Packets.StartMap(53544,523124044u);packet[0]=0;packet[1]=2;packet[2]=2;
                    s.LoadedRooms[(0,2)]=53544;
                }
                var result=(byte[])visit.Invoke(null,[s,packet])!;
                Check(ReferenceEquals(packet,result) && Full(result,s.MapId,2) && s.PendingRoom==null,
                    $"{control}: return without eligible base route retains full packet");
            }

            var normal=Session(3214,53530);
            using(var memory=normal.Stream!)
            {
                var packet=Packets.StartMap(53530,523124044u);
                packet[0]=0;packet[1]=2;packet[2]=0;
                normal.LoadedRooms[(0,2)]=53530;
                var result=(byte[])visit.Invoke(null,[normal,packet])!;
                Check(Revisit(result,0),"ordinary loaded-cell revisit remains unchanged");
            }
            Console.WriteLine($"Story room return contract: {checks} assertions passed (production C45 + N29 wire; synthetic C37 cache, no database or real client).");
        }
        finally { Directory.Delete(folder,recursive:true); }
    }
}
