using FreshRoot;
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
const uint temple=5097,trial=5098,quest=2942;
const long material=10161610;
var empty=new CharRow(1,"ekern_clock_test",0,"test",90,0,"{}");
int slot=CharStore.BagRange(empty,material).Start;
var templeRule=EpicQuests.DungeonEntry(temple);
var trialRule=EpicQuests.DungeonEntry(trial);
Check(new[]{templeRule,trialRule}.All(r=>r!=null && r.Min==90 && r.Difficulty==2 && r.Fatigue==0 &&
    r.Cost.SequenceEqual(new[]{10161610,5}) && r.Mazes.All(m=>m.Quest==0)),"real original 5097/5098 rules");
var activities=new ActivityControl(Path.Combine(Path.GetTempPath(),"ekern-clock-"+Guid.NewGuid().ToString("N")));
// Only invoke the actual pure dungeon planning branch, using synthetic rows.
var store=(CharStore)RuntimeHelpers.GetUninitializedObject(typeof(CharStore));
CharRow Role(DateTimeOffset at,int entries,int clears,int trials,bool accepted=true,int materials=20,Guid? token=null,uint? map=null)
{
    var root=new JsonObject {
        ["completed_quests"]=new JsonArray(JsonValue.Create(2941)),
        ["accepted_quests"]=accepted?new JsonArray(JsonValue.Create(quest)):new JsonArray(),
        ["ekern_day"]=CharStore.DungeonCountsDay(at),
        ["ekern_entries"]=entries,["ekern_clears"]=clears,["ekern_trials"]=trials,
        ["fatigue_day"]=CharStore.FatigueDay(now),["fatigue"]=56,
        ["inventory"]=new JsonArray(new JsonArray(slot,material,materials)),
        ["epic_hunt_counts"]=new JsonObject{[quest.ToString()]=new JsonArray(clears,0)}
    };
    if(token.HasValue)root["ekern_entry"]=token.Value.ToString("N");
    if(map.HasValue)root["ekern_map"]=map.Value;
    return empty with {StateJson=root.ToJsonString()};
}
CharRow? Plan(CharRow row,uint dungeon,DateTimeOffset at)=>
    store.PlanQuestDungeon(row,dungeon,2,dungeon==temple?templeRule:trialRule,activities,at);
int I(CharRow row,string key)=>JsonNode.Parse(row.StateJson)![key]!.GetValue<int>();
string Day(CharRow row)=>JsonNode.Parse(row.StateJson)!["ekern_day"]!.GetValue<string>();
long Held(CharRow row)=>CharStore.GetInventory(row).Where(x=>x.ItemId==material).Sum(x=>x.Count);
var clearPlan=typeof(CharStore).GetMethod("PlanEkernClear",BindingFlags.Static|BindingFlags.NonPublic)!;
bool Clear(GameSession s,CharRow row,JsonObject target)=>(bool)clearPlan.Invoke(null,[s,row,target])!;
GameSession Session(CharRow row,uint dungeon,bool boss=true,bool checker=true)
{
    var route=(dungeon==temple?templeRule:trialRule).Mazes[0];
    var s=new GameSession{
        Selected=row,Account=row.AccountId,Phase="Dungeon",DungeonId=dungeon,
        DungeonDifficulty=2,MapId=route.Boss,ActiveDungeonRoute=route,EkernEntry=CharStore.EkernStamp(row)
    };
    uint code=dungeon==temple?107001723u:107001865u;
    var actors=Packets.BaseRoomMonsters(route.Boss);
    var bossActor=actors.Single(a=>a.Item2==code && a.Item4==3);
    if(boss)s.KilledByMap[route.Boss]=actors.Select(a=>(uint)a.Item1).ToHashSet();
    else s.KilledByMap[route.Boss]=actors.Where(a=>a.Item1!=bossActor.Item1).Select(a=>(uint)a.Item1).ToHashSet();
    if(dungeon==temple&&checker)s.DestroyedQuestObjects[(route.Boss,53764)]=1;
    return s;
}
CharRow Settle(CharRow row,uint dungeon)
{
    var session=Session(row,dungeon);
    var root=JsonNode.Parse(row.StateJson)!.AsObject();
    Check(Ekern.Won(session)&&Clear(session,row,root),"actual paid boss and route settle");
    return row with {StateJson=root.ToJsonString()};
}
using(var rates=new GmPanelRates.Scope(new GmPanelRates.Rules()))
{
    var future=Role(now.AddDays(1),3,3,1);
    var futureToken=Guid.NewGuid();
    var futureOpen=Role(now.AddDays(1),3,2,0,token:futureToken,map:temple);
    foreach(var row in new[]{future,futureOpen})
    {
        string before=row.StateJson;
        Check(!CharStore.CanEnterEkern(row,temple,now)&&!CharStore.CanEnterEkern(row,trial,now),
            "future date blocks both real C16 gates");
        Check(Plan(row,temple,now)==null&&Plan(row,trial,now)==null,"future date blocks actual material admission planner");
        Check(CharStore.EkernRemaining(row,now)==(0,0)&&CharStore.EkernStatus(row,now).Contains("日期"),
            "future N537 source shows zero remaining and correct explanation");
        Check(row.StateJson==before&&Held(row)==20&&I(row,"fatigue")==56,"future rejection changes no paid state or material");
    }
    Check(CharStore.EkernStamp(futureOpen)==futureToken,"future paid receipt preserved");
    Check(!CharStore.CanEnterEkern(future,temple,now.AddDays(1)) &&
        !CharStore.CanEnterEkern(future,trial,now.AddDays(1)),"return to saved date preserves exhausted cycle");

    var normal=Role(now,0,0,0);
    Check(QuestCatalog.RequirementsMet(normal,quest)&&CharStore.CanEnterEkern(normal,temple,now) &&
        !CharStore.CanEnterEkern(normal,trial,now)&&CharStore.EkernRemaining(normal,now)==(3,1),
        "original temple and actual mission prerequisite");
    CharRow progress=normal;
    for(int i=1;i<=3;i++)
    {
        progress=Plan(progress,temple,now)??throw new Exception("normal temple entry");
        Check(I(progress,"ekern_entries")==i&&I(progress,"ekern_clears")==i-1 &&
            Held(progress)==20-5*i&&I(progress,"fatigue")==56,"entry pays five materials, not a clear or fatigue");
        Check(!CharStore.CanEnterEkern(progress,trial,now),"trial cannot open before three real clears");
        progress=Settle(progress,temple);
        Check(I(progress,"ekern_clears")==i&&CharStore.EkernStamp(progress)==Guid.Empty &&
            EpicQuests.GetHuntCounts(progress,quest).SequenceEqual(new[]{i,0}),"real temple clear increments native objective and closes ticket");
    }
    Check(!CharStore.CanEnterEkern(progress,temple,now)&&CharStore.CanEnterEkern(progress,trial,now),
        "three successful temple clears open exactly one trial");
    var trialPaid=Plan(progress,trial,now)??throw new Exception("normal trial entry");
    Check(I(trialPaid,"ekern_trials")==1&&Held(trialPaid)==0&&I(trialPaid,"fatigue")==56,"trial pays five materials once");
    var done=Settle(trialPaid,trial);
    Check(EpicQuests.GetHuntCounts(done,quest).SequenceEqual(new[]{3,1})&&
        CharStore.EkernRemaining(done,now)==(0,0)&&CharStore.EkernStamp(done)==Guid.Empty,"trial objective and original cap");
    Check(Plan(done,trial,now)==null&&Plan(done,temple,now)==null,"ordinary cap cannot be reused");
    var failed=Role(now,3,2,0);
    Check(!CharStore.CanEnterEkern(failed,temple,now)&&!CharStore.CanEnterEkern(failed,trial,now),"spent but not cleared cannot enter trial");
    Check(Plan(Role(now,0,0,0,materials:4),temple,now)==null,"original material gate");
    Check(!CharStore.CanEnterEkern(normal with{Level=89},temple,now)&&
        !CharStore.CanEnterEkern(normal with{StateJson="{}"},temple,now),"original level and completed quest gate");
    var past=Role(now.AddDays(-1),3,3,1);
    var reset=Plan(past,temple,now)??throw new Exception("later day rejected");
    Check(Day(reset)==CharStore.DungeonCountsDay(now)&&I(reset,"ekern_entries")==1 &&
        I(reset,"ekern_clears")==0&&I(reset,"ekern_trials")==0,"genuine next-day reset");
    var boundary=new DateTimeOffset(2026,12,26,6,0,0,TimeSpan.FromHours(8));
    var prev=Role(boundary.AddSeconds(-1),3,3,1);
    Check(!CharStore.CanEnterEkern(prev,temple,boundary.AddSeconds(-1)) &&
        CharStore.CanEnterEkern(prev,temple,boundary),"original China 06:00 boundary");

    foreach(var s in new[]{Session(futureOpen,temple,boss:false),Session(futureOpen,temple,checker:false)})
    {
        var root=JsonNode.Parse(futureOpen.StateJson)!.AsObject();
        Check(!Clear(s,futureOpen,root)&&JsonNode.DeepEquals(root,JsonNode.Parse(futureOpen.StateJson)),
            "future paid run still needs real boss and object");
    }
    var wrong=Session(futureOpen,temple);wrong.EkernEntry=Guid.NewGuid();
    Check(!Clear(wrong,futureOpen,JsonNode.Parse(futureOpen.StateJson)!.AsObject()),"wrong paid token is rejected");
    var continued=Settle(futureOpen,temple);
    Check(Day(continued)==Day(futureOpen)&&I(continued,"ekern_entries")==3&&I(continued,"ekern_clears")==3 &&
        Held(continued)==Held(futureOpen)&&EpicQuests.GetHuntCounts(continued,quest).SequenceEqual(new[]{3,0}),
        "valid paid rollback settles saved day, no new admission or material debit");
    Check(!Clear(Session(futureOpen,temple),continued,JsonNode.Parse(continued.StateJson)!.AsObject()),
        "closed paid receipt cannot replay");
    Check(!CharStore.CanEnterEkern(continued,trial,now)&&CharStore.CanEnterEkern(continued,trial,now.AddDays(1)),
        "paid rollback clear retains trial qualification only once clock returns");
    var futureTrial=Role(now.AddDays(1),3,3,1,token:Guid.NewGuid(),map:trial);
    var trialDone=Settle(futureTrial,trial);
    Check(Day(trialDone)==Day(futureTrial)&&I(trialDone,"ekern_trials")==1&&
        EpicQuests.GetHuntCounts(trialDone,quest).SequenceEqual(new[]{3,1})&&CharStore.EkernStamp(trialDone)==Guid.Empty,
        "already paid trial rollback closes exact receipt and native second objective");
}
Console.WriteLine($"原版艾肯时间边界回归通过: {checks}");
