using System.Collections.Concurrent;
using System.Reflection;
using FreshRoot;

const uint quest=3265,dungeon=154,room=70174,actor=417,code=109012352;
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
const BindingFlags stat=BindingFlags.Static|BindingFlags.NonPublic;
int assertions=0;
void Check(bool condition,string text)
{
    if(!condition)throw new InvalidOperationException(text);
    assertions++;
}
var route=SirocoQuestChain.ForQuest(quest);
int index=Array.FindIndex(route.Rooms,r=>r.Id==room);
var actors=Packets.BaseRoomMonsters(room);
Check(route.Dungeon==dungeon&&route.Target==room&&index>=0&&route.Rooms[index].Layer,
    "the current loaded quest route ends in the original final scene layer");
Check(actors.Any(a=>a.Item1==actor&&a.Item2==code&&a.Item4==3)&&Packets.RoomMonsterCount(room)==1,
    "the scene's unique enemy has the exact N29 actor and code");
var folder=Path.Combine(Path.GetTempPath(),"cn100-story-dummy-"+Guid.NewGuid().ToString("N"));
try
{
    var game=new GameServer(new AppConfig(),null!,new FileLog(folder));
    var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
    var handle=typeof(GameServer).GetMethod("HandleStorySceneActorAsync",instance)!;
    var load=typeof(GameServer).GetMethod("RecordStoryRoomAsync",instance)!;
    var scene=typeof(GameServer).Assembly.GetType("FreshRoot.StoryScene")!;
    var confirmed=scene.GetMethod("EndConfirmed",stat)!;
    var remaining=typeof(CharStore).GetMethod("QuestRemaining",stat)!;
    var row=new CharRow(1,"synthetic-story-dummy",0,"Synthetic",40,0,
        """{"accepted_quests":[3265]}""");
    var ready=row with {StateJson="""{"accepted_quests":[3265],"wisdom_map_ready":{"3265":true}}"""};
    uint Left(CharRow r)=>(uint)remaining.Invoke(null,[r,quest])!;
    Check(Left(row)!=0&&Left(ready)==0,"unfinished and previously-ready synthetic persisted fixtures differ");
    using var stream=new MemoryStream();
    var s=new GameSession
    {
        Authed=true,Account=row.AccountId,Selected=row,Stream=stream,Phase="DungeonSelect",
        AcceptedQuests=[quest],ActiveDungeonRoute=route,SirocoChainQuest=quest,
        DungeonId=dungeon,MapId=room,Room=index,DungeonEnteredAt=DateTimeOffset.UnixEpoch.AddDays(1)
    };
    online[s.Selected.Id]=s;
    byte[] Report(uint id,byte reason)
    {
        var b=new byte[74]; BitConverter.GetBytes(id).CopyTo(b,0); b[68]=reason;
        return b;
    }
    bool Handle(byte[] bytes)=>((Task<bool>)handle.Invoke(game,[stream,s,bytes])!).GetAwaiter().GetResult();
    void Loaded()=>((Task)load.Invoke(game,[stream,s,route])!).GetAwaiter().GetResult();
    bool Confirmed()=>(bool)confirmed.Invoke(null,[s])!;
    bool Untouched()=>s.KilledByMap.Count==0&&!s.SettlementStarted&&!s.SettlementPublished&&stream.Length==0;
    List<ushort> Frames()
    {
        long old=stream.Position;stream.Position=0;
        var ops=new List<ushort>();
        while(stream.Position<stream.Length)
        {
            var frame=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            Check(frame[0]==0,"scene handler only emits notifications, not unrelated replies");
            ushort op=BitConverter.ToUInt16(frame,1);
            if(op==38)
                Check(frame.Length==25&&BitConverter.ToUInt16(frame,16)==actor&&
                    BitConverter.ToUInt16(frame,18)==0,"N38 identifies the exact actor and has no loot rows");
            ops.Add(op);
        }
        stream.Position=old;return ops;
    }
    byte[] real=Report(actor,7);
    if(args.Contains("--expect-baseline"))
    {
        Check(!Handle(real)&&Untouched()&&!Confirmed(),"baseline drops final early scene removal");
        Console.WriteLine($"STORY_DUMMY_BASELINE_REPRO {assertions} assertions");return;
    }
    Check(!Confirmed()&&Untouched(),"final room does not settle before a removal");
    Handle(real[..73]);
    Check(Untouched(),"truncated actor report cannot prove destruction");
    Handle(Report(code,7));
    Check(Untouched(),"32-bit monster code is not the native 16-bit actor report");
    Handle(Report(418,7));
    Check(Untouched(),"different APC is not the terminal actor");
    Handle(Report(actor,0));
    Check(Untouched(),"early reason-zero report cannot be treated as scene destruction");
    Handle(Report(actor,6));
    Check(Untouched(),"unknown reason cannot prove terminal removal");
    s.MapId=70173;s.Room=index-1;Handle(real);
    Check(Untouched(),"same actor report on previous layer cannot settle final room");
    s.MapId=room;s.Room=index;
    s.DungeonId=155;Handle(real);
    Check(Untouched(),"wrong dungeon cannot retain terminal removal");
    s.DungeonId=dungeon;
    s.SirocoChainQuest=3275;Handle(real);
    Check(Untouched(),"different active quest cannot retain terminal removal");
    s.SirocoChainQuest=quest;s.AcceptedQuests.Clear();Handle(real);
    Check(Untouched(),"unaccepted quest cannot retain terminal removal");
    s.AcceptedQuests.Add(quest);s.Account="wrong-account";Handle(real);
    Check(Untouched(),"wrong account cannot retain terminal removal");
    s.Account=row.AccountId;
    online.TryRemove(row.Id,out _);Handle(real);
    Check(Untouched(),"non-current role session cannot retain terminal removal");
    online[row.Id]=s;
    s.DungeonEnteredAt=default;Handle(real);
    Check(Untouched(),"no current dungeon entry cannot retain terminal removal");
    s.DungeonEnteredAt=DateTimeOffset.UnixEpoch.AddDays(1);
    s.PlayerDead=true;Handle(real);
    Check(Untouched(),"dead player cannot retain terminal removal");
    s.PlayerDead=false;
    Check(Handle(real)&&s.KilledByMap[room].SetEquals(new uint[]{actor})&&!s.SettlementStarted&&
        !s.SettlementPublished&&Confirmed()&&Left(row)!=0,
        "valid scene-destruction C39 records current actor before C37 without advancing a persisted objective");
    Check(Frames().SequenceEqual(new ushort[]{38}),"early destruction emits only native N38");
    Check(s.Kills==0&&s.Selected==row&&s.GroundDrops.Count==0,"scene removal does not produce ordinary kill, rewards, or state changes");
    // C37 runs RecordStoryRoomAsync. A previously-ready fixture permits testing
    // the actual N31 path without pretending to save a new objective.
    s.Selected=ready;s.Phase="Dungeon";
    Loaded();
    Check(s.SettlementStarted&&!s.SettlementPublished&&Frames().SequenceEqual(new ushort[]{38,31}),
        "only after actual load does the existing completion path emit one native N31");
    Handle(real);Loaded();
    Check(Frames().Count(op=>op==31)==1,"repeated destruction and C37 cannot emit duplicate N31");
    stream.SetLength(0);s.SettlementStarted=false;s.KilledByMap.Clear();
    s.DungeonEnteredAt=s.DungeonEnteredAt.AddSeconds(1);
    Check(!Confirmed()&&Untouched(),"the next entry has no evidence from prior destruction");
    Check(!Handle(Report(actor,0))&&Untouched(),"ordinary late reason-zero report remains on the original combat path");
    Check(Handle(real)&&s.SettlementStarted&&!s.SettlementPublished&&
        Frames().SequenceEqual(new ushort[]{38,31}),"a valid late reason-seven report uses the same existing settlement path");
    Console.WriteLine($"STORY_DUMMY_REGRESSION_PASS {assertions} assertions");
}
finally { Directory.Delete(folder,recursive:true); }
