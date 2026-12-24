using FreshRoot;
using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

int checks=0;
void Check(bool ok,string name)
{
    if(!ok)throw new Exception(name);
    checks++;
    Console.WriteLine("PASS "+name);
}
var now=new DateTimeOffset(2026,12,26,9,0,0,TimeSpan.FromHours(8));
var order=SiroccoChallengeDungeons.ChallengeOrder;
Check(order.Length==9 && SiroccoChallengeDungeons.DailyEntryCap==1 &&
    SiroccoChallengeDungeons.WeeklyEntryCap==2 && SiroccoChallengeDungeons.FatigueCost==30,
    "real native conquest order and caps");
CharRow Role(int id,DateTimeOffset day,DateTimeOffset week,int daily,int weekly,
    bool open=false,uint[]? cleared=null,int fatigue=90,string account="synthetic")
{
    var root=new JsonObject {
        ["sirocochallenge_day"]=CharStore.DungeonCountsDay(day),
        ["sirocochallenge_week"]=CharStore.DungeonCountsWeek(week),
        ["sirocochallenge_daily"]=daily,["sirocochallenge_weekly"]=weekly,
        ["sirocochallenge_cleared"]=new JsonArray((cleared??[]).Select(q=>(JsonNode)q).ToArray()),
        ["fatigue_day"]=CharStore.FatigueDay(now),["fatigue"]=fatigue
    };
    if(open)root["sirocochallenge_open"]=true;
    return new(id,account,id,"test"+id,100,0,root.ToJsonString());
}
CharStore.SiroccoChallengeState State(CharRow row,DateTimeOffset t)=>CharStore.GetSiroccoChallengeState(row,t);
var normalizer=typeof(CharStore).GetMethod("NormalizeSiroccoChallengeState",BindingFlags.Static|BindingFlags.NonPublic)!;
(string State,CharStore.SiroccoChallengeState Counts) Normalize(CharRow row,DateTimeOffset at)
{
    object?[] args=[row.StateJson,at,null];
    return ((string)normalizer.Invoke(null,args)!,(CharStore.SiroccoChallengeState)args[2]!);
}
// Install only a synthetic in-memory roster. No MySQL connection or original
// account is made. Actual blocked/resumed TryStart paths must not save.
var store=(CharStore)RuntimeHelpers.GetUninitializedObject(typeof(CharStore));
const BindingFlags Instance=BindingFlags.Instance|BindingFlags.NonPublic;
var fileType=typeof(CharStore).GetNestedType("FileDb",BindingFlags.NonPublic)!;
var file=Activator.CreateInstance(fileType,true)!;
var rows=new List<CharRow>();
fileType.GetProperty("Characters")!.SetValue(file,rows);
typeof(CharStore).GetField("_gate",Instance)!.SetValue(store,new object());
typeof(CharStore).GetField("_file",Instance)!.SetValue(store,file);
var weeklyRecord=typeof(CharStore).GetMethod("WeeklyRecord",Instance)!;
(byte Step,uint Mask,byte Remaining,ushort WeeklyUsed,byte Exhausted) Sequential(CharRow row,DateTimeOffset at)
{
    var wire=GameServer.BuildSiroccoChallengeSequential589(row,at);
    if(wire.Length!=17 || BinaryPrimitives.ReadUInt32LittleEndian(wire)!=194 ||
        BinaryPrimitives.ReadUInt32LittleEndian(wire.AsSpan(9,4))!=1)throw new Exception("original N589 framing");
    return(wire[4],BinaryPrimitives.ReadUInt32LittleEndian(wire.AsSpan(5,4)),wire[13],
        BinaryPrimitives.ReadUInt16LittleEndian(wire.AsSpan(14,2)),wire[16]);
}
(int Daily,int Weekly,byte Available) Weekly(CharRow row,DateTimeOffset at)
{
    byte[] wire=(byte[])weeklyRecord.Invoke(store,[row,at])!;
    if(wire.Length!=252)throw new Exception("original N706 record length");
    return(BinaryPrimitives.ReadInt32LittleEndian(wire.AsSpan(112+4*20,4)),
        BinaryPrimitives.ReadInt32LittleEndian(wire.AsSpan(4*20,4)),wire[224+20]);
}
bool AllowNew(CharStore.SiroccoChallengeState counts,int fatigue=90)=>
    CharStore.NewSiroccoChallengeAllowed(counts,()=>fatigue,SiroccoChallengeDungeons.FatigueCost);
using(var rates=new GmPanelRates.Scope(new GmPanelRates.Rules()))
{
    var futureDay=Role(1,now.AddDays(1),now,0,0);
    var futureWeek=Role(2,now,now.AddDays(7),0,0);
    var futureBoth=Role(3,now.AddDays(7),now.AddDays(7),1,2);
    var active=Role(4,now.AddDays(1),now,1,1,true,order.Take(2).ToArray(),0);
    var paidBeforeBoss=Role(5,now.AddDays(7),now.AddDays(7),1,2,true,[],0);
    rows.AddRange([futureDay,futureWeek,futureBoth,active,paidBeforeBoss]);
    foreach(var row in new[]{futureDay,futureWeek,futureBoth})
    {
        var n=Normalize(row,now);
        Check(n.State==row.StateJson && n.Counts.FutureAnchor && !n.Counts.Open,"future closed retains raw saved state");
        Check(!AllowNew(n.Counts),"future closed cannot acquire new entry");
        Check(Sequential(row,now)==(0,0u,0,2,1),"closed rollback N589 blocks without invented clear mask");
        Check(Weekly(row,now)==(1,2,1),"closed rollback actual N706 original used-count fields");
        Check(ReferenceEquals(store.TryStartSiroccoChallengeRun(row,now,out bool granted),row) && !granted,
            "actual store refuses closed rollback without committing");
    }
    Check(State(futureBoth,now).Daily==1 && State(futureBoth,now).Weekly==2,
        "future spent counters remain raw");
    var closedPartial=Role(16,now.AddDays(1),now,0,1,false,order.Take(2).ToArray());
    Check(!State(closedPartial,now).Open && Sequential(closedPartial,now)==(2,3u,0,2,1),
        "closed future projection preserves existing partial mask even when admission is blocked");
    var open=Normalize(active,now);
    Check(open.State==active.StateJson && open.Counts.FutureAnchor && open.Counts.Open &&
        open.Counts.Cleared.SequenceEqual(order.Take(2)),"paid open future retains exact real prefix");
    Check(Sequential(active,now)==(2,3u,1,0,0),"open rollback N589 preserves actual step/mask and continuation");
    Check(Weekly(active,now)==(1,1,1),"open rollback N706 still reports actual paid usage");
    Check(!AllowNew(open.Counts) && ReferenceEquals(store.TryStartSiroccoChallengeRun(active,now,out bool resumed),active) && resumed,
        "actual paid open store resumes without another charge even at zero fatigue");
    Check(JsonNode.Parse(active.StateJson)!["fatigue"]!.GetValue<int>()==0 &&
        open.Counts.Weekly==1 && open.Counts.Daily==1,"resumed original paid run counts and fatigue unchanged");
    Check(Sequential(paidBeforeBoss,now)==(0,0u,1,1,0) &&
        ReferenceEquals(store.TryStartSiroccoChallengeRun(paidBeforeBoss,now,out resumed),paidBeforeBoss) && resumed,
        "paid open before first boss is not discarded");
    var openState=State(active,now);
    Check(openState.Cleared.Length==2 && order.First(q=>!openState.Cleared.Contains(q))==order[2],
        "existing next-real-room sequence remains exact");
    var run=new SiroccoChallengeRun(active.Id);
    run.EnterDungeon(order[2],now);
    var session=new GameSession {
        Account=active.AccountId,Selected=active,SiroccoChallenge=run,DungeonId=order[2],
        MapId=SiroccoChallengeDungeons.Find(order[2])!.Boss,DungeonEnteredAt=now,SettlementStarted=true
    };
    Check(store.SaveConquestRoom(session,now,out var prizes)==null && prizes.Length==0 &&
        State(active,now).Cleared.SequenceEqual(order.Take(2)),
        "paid open rollback still cannot settle a room without actual boss evidence");

    var fresh=Role(6,now,now,0,0,account:"cap");
    var sibling1=Role(7,now.AddDays(7),now.AddDays(7),1,1,account:"cap");
    var sibling2=Role(8,now,now.AddDays(7),0,1,account:"cap");
    var sibling3=Role(9,now.AddDays(7),now.AddDays(7),1,2,account:"cap");
    rows.AddRange([fresh,sibling1,sibling2,sibling3]);
    var others=new[]{sibling1,sibling2,sibling3}.Select(r=>State(r,now)).ToArray();
    Check(others.All(s=>s.FutureAnchor&&s.Weekly>0),"actual future sibling weekly uses are retained");
    Check(!CharStore.SiroccoChallengeAccountSlotAvailable(State(fresh,now),others) &&
        CharStore.SiroccoChallengeAccountSlotAvailable(State(fresh,now),others.Take(2)) &&
        CharStore.SiroccoChallengeAccountSlotAvailable(State(Role(10,now,now,0,1),now),others),
        "original three-character admission rule retains real weekly users");
    Check(ReferenceEquals(store.TryStartSiroccoChallengeRun(fresh,now,out bool capped),fresh)&&!capped,
        "actual store refuses fourth account character after clock rollback");

    var normal=Role(11,now,now,0,0);
    var dailySpent=Role(12,now,now,1,1);
    var weeklySpent=Role(13,now,now,0,2);
    Check(AllowNew(State(normal,now),30)&&!AllowNew(State(normal,now),29),"normal exact 30 fatigue gate");
    Check(!AllowNew(State(dailySpent,now))&&!AllowNew(State(weeklySpent,now)),"normal day and week caps");
    Check(Sequential(normal,now)==(0,0u,1,0,0)&&Sequential(dailySpent,now)==(9,511u,0,1,1),
        "ordinary available and exhausted native N589 behavior unchanged");
    Check(Weekly(normal,now)==(0,0,1)&&Weekly(weeklySpent,now)==(0,2,1),"ordinary N706 counts");
    var yesterday=Role(14,now.AddDays(-1),now,1,1,true,order.Take(2).ToArray());
    var next=Normalize(yesterday,now);
    Check(!next.Counts.FutureAnchor&&!next.Counts.Open&&next.Counts.Daily==0&&next.Counts.Weekly==1 &&
        next.Counts.Cleared.Length==0 && next.State!=yesterday.StateJson,"real next day resets old run, preserves week");
    Check(AllowNew(next.Counts),"real next day second weekly admission allowed");
    var boundary=new DateTimeOffset(2026,12,24,6,0,0,TimeSpan.FromHours(8));
    var lastWeek=Role(15,boundary.AddSeconds(-1),boundary.AddSeconds(-1),1,2,true,order.Take(4).ToArray());
    Check(State(lastWeek,boundary.AddSeconds(-1)).Open,"normal pre-boundary paid state");
    var reset=Normalize(lastWeek,boundary);
    Check(!reset.Counts.FutureAnchor&&!reset.Counts.Open&&reset.Counts.Daily==0&&reset.Counts.Weekly==0 &&
        reset.Counts.Cleared.Length==0,"real Thursday 06:00 resets original weekly state");
    Check(!State(futureBoth,now.AddDays(7)).FutureAnchor && State(futureBoth,now.AddDays(7)).Weekly==2,
        "restoring actual clock does not reopen already exhausted period");
}
Console.WriteLine($"原版希洛克征战时间边界回归通过: {checks}");
