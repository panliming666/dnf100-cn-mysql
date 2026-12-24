using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
Console.OutputEncoding=new UTF8Encoding(false);
if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")))
    throw new InvalidOperationException("Explicit disposable CN100_MYSQL_CONNECTION is required.");
var cfg=new AppConfig();
string connection=MySqlNativeStorage.Connection(cfg);
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1" || db.Port!=33360 ||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") || db.UserID!="cn100_audit" ||
    string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
using(var conn=new MySqlConnection(connection))
{
    conn.Open();
    using var version=new MySqlCommand("SELECT VERSION()",conn);
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"",@"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("MySQL 8.4.13 audit instance required.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",conn);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)throw new InvalidOperationException("New empty audit schema required.");
}
string root=Path.GetFullPath(Path.Combine("artifacts","native-lost-land-collection-eligibility-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0))throw new InvalidOperationException("Expected fresh MySQL world.");
var flags=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",flags,null,[typeof(CharRow),typeof(string)],null)!;
var game=new GameServer(cfg,store,log);
var mayEnter=typeof(GameServer).GetMethod("MayEnterLand",flags)!;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
var activities=new ActivityControl(root);
int seq=0,checks=0;
void Check(bool yes,string label)
{
    if(!yes)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
JsonObject Parse(CharRow row)=>JsonNode.Parse(row.StateJson)!.AsObject();
CharRow Save(CharRow row,JsonObject state)=>(CharRow?)commit.Invoke(store,[row,state.ToJsonString()])
    ?? throw new InvalidOperationException("synthetic fixture CAS failed");
CharRow Durable(CharRow row)=>new CharStore(cfg,log,root).FindCharacter(row.Id)!;
long Count(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
int Day()=>int.Parse(CharStore.FatigueDay(DateTimeOffset.UtcNow),System.Globalization.CultureInfo.InvariantCulture);
CharRow Fixture(uint id,int level,uint[] previous)
{
    string account="landcollect"+(++seq);
    if(!store.CreateAccount(account,"synthetic-native-land-collection-only"))
        throw new InvalidOperationException("account fixture");
    var row=store.CreateCharacter(account,"遗地审"+seq,0,0,0)!;
    row=store.SetLevel(account,row.Id,level)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    var json=Parse(row);
    json["accepted_quests"]=new JsonArray();
    json["completed_quests"]=new JsonArray(previous.Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray());
    json["inventory"]=new JsonArray();
    row=Save(row,json);
    Check(QuestCatalog.CharacterEligible(row,id) && QuestCatalog.RequirementsMet(row,id) &&
        QuestCatalog.CanAccept(row,id,activities),"actual original quest offering "+id);
    row=store.CommitQuestList(row,[id])??throw new InvalidOperationException("actual acceptance failed");
    Check(Durable(row)==row && CharStore.GetAcceptedQuests(row).Contains(id) &&
        !CharStore.GetCompletedQuests(row).Contains(id),"native accepted task durable "+id);
    return row;
}
(CharRow Row,LostLandCN.Run Run) Enter(CharRow row)
{
    using var memory=new MemoryStream();
    var s=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Phase="Town",
        Town=40,Area=0,GamePort=10019,Stream=memory,Roster=store.ListCharacters(row.AccountId)};
    if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("duplicate synthetic session");
    try
    {
        Check(mayEnter.Invoke(game,[s]) is true,"actual ordinary Joann island entrance still permits this role");
        var run=new LostLandCN.Run(row);
        int day=Day();
        var entered=store.EnterLand(row,run,day);
        Check(entered!=null && CharStore.HasLandEntry(entered,run) &&
            CharStore.LandLeft(entered,day)==0 && Durable(row)==entered,
            "actual native DGN4000 single admission persisted");
        return (entered!,run);
    }
    finally{online.TryRemove(row.Id,out _);}
}
uint Target(uint id,LostLandCN.Run run)=>id switch
{
    13607=>69625,13611=>69619,
    13612=>run.Route.Boss switch {11247=>69667,11248=>69668,11249=>69669,
        _=>throw new InvalidOperationException("unexpected original tower route")},
    _=>throw new InvalidOperationException("unknown fixture")
};
void NoDrop(CharRow row,uint dungeon,uint code,long item,int kind,string label)
{
    var result=store.GrantQuestCollections(row,dungeon,0,code,kind,draw:()=>0);
    Check(result.Row==row && result.Updates.Count==0 && Durable(row)==row &&
        Count(Durable(row),item)==Count(row,item),label+" no new item or state write");
}
foreach(var (id,min,prior,item,chain) in new (uint,int,uint,long,uint[])[]
{
    (13607,35,13606,10093080,[13601,13613,13606]),
    (13611,55,13610,10093079,[13601,13613,13610]),
    (13612,55,13613,10093078,[13601,13613])
})
{
    var def=QuestCollectionDrops.Get(id)!;
    Check(def.Requirements.SequenceEqual(new[]{checked((int)item),1}) &&
        def.Dungeons.SequenceEqual(new[]{4000,-1}) &&
        def.Rules.All(r=>r[4]==item && r[5]==1 && r[6]==100 && r[7]==1),
        "original fixed one-piece hand-in/drop catalog "+id);
    var missing=Fixture(id,min,chain);
    var undone=store.UncompleteQuest(missing.AccountId,missing.Id,prior);
    Check(undone.Deleted==1 && undone.Row!=null && !QuestCatalog.RequirementsMet(undone.Row,id) &&
        CharStore.GetAcceptedQuests(undone.Row).Contains(id) && Durable(missing)==undone.Row,
        "existing legitimate prerequisite-revocation path retains active task "+id);
    var missingRun=Enter(undone.Row!);
    uint missCode=Target(id,missingRun.Run);
    Check(def.Rules.Any(r=>QuestCollectionDrops.Matches(def,r,4000,0,missCode,1)),
        "fixed original monster in actual island family");
    NoDrop(missingRun.Row,4000,missCode,item,1,"stale predecessor");

    var lower=Fixture(id,min,chain);
    var lowered=store.SetLevel(lower.AccountId,lower.Id,25)!;
    Check(lowered.Level==25 && QuestCatalog.RequirementsMet(lowered,id) &&
        CharStore.GetAcceptedQuests(lowered).Contains(id) && Durable(lower)==lowered,
        "existing level-change path retains original active task "+id);
    var lowerRun=Enter(lowered);
    NoDrop(lowerRun.Row,4000,Target(id,lowerRun.Run),item,1,"below original task minimum");

    // Rebuild legitimate eligibility on an isolated offline fixture, before admission.
    var restored=Fixture(id,min,chain);
    var removed=store.UncompleteQuest(restored.AccountId,restored.Id,prior);
    var priorRestored=store.CompleteQuests(restored.AccountId,restored.Id,[prior]);
    Check(removed.Deleted==1 && priorRestored.Row!=null && QuestCatalog.RequirementsMet(priorRestored.Row,id),
        "actual restored prerequisite before admission");
    restored=store.SetLevel(restored.AccountId,restored.Id,25)!;
    restored=store.SetLevel(restored.AccountId,restored.Id,min)!;
    Check(restored.Level==min && CharStore.GetAcceptedQuests(restored).Contains(id),
        "actual restored original minimum level");
    var valid=Enter(restored);
    uint code=Target(id,valid.Run);
    NoDrop(valid.Row,4001,code,item,1,"wrong map family");
    NoDrop(valid.Row,4000,code,item,2,"wrong enemy kind");
    var reward=store.GrantQuestCollections(valid.Row,4000,0,code,1,draw:()=>0);
    Check(reward.Row!=null && reward.Updates.Count==1 && Count(reward.Row,item)==1 &&
        Durable(valid.Row)==reward.Row && QuestCollectionDrops.Remaining(reward.Row,id)==0 &&
        !CharStore.GetCompletedQuests(reward.Row).Contains(id),
        "restored actual eligibility yields exactly original one task item");
    var saved=reward.Row!;
    NoDrop(saved,4000,code,item,1,"native held-cap prevents another item");
    var staleHeld=store.UncompleteQuest(saved.AccountId,saved.Id,prior).Row!;
    Check(Count(staleHeld,item)==1 && CharStore.GetAcceptedQuests(staleHeld).Contains(id),
        "existing quest and legitimate material retained on prerequisite edit");
    NoDrop(staleHeld,4000,code,item,1,"stale holder keeps existing item and task");
}
var other=Fixture(3545,70,[3544]);
var example=QuestCollectionDrops.Get(3545)!;
Check(example.Rules.Any(r=>QuestCollectionDrops.Matches(example,r,84,0,61009,1)),
    "unrelated original collection source remains present");
var unchanged=store.GrantQuestCollections(other,84,0,61009,1,draw:()=>0);
Check(unchanged.Row!=null && Count(unchanged.Row,10164802)==1 && Durable(other)==unchanged.Row,
    "unrelated original collection path unchanged");
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "actual isolated MySQL storage only");
Console.WriteLine($"Native Lost Land collection eligibility MySQL: {checks} assertions passed; genuine stored acceptance/edits/admission and synthetic source tuples, no original client.");
