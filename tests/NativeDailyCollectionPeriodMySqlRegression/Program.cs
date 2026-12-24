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
string root=Path.GetFullPath(Path.Combine("artifacts","native-daily-collection-period-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0))throw new InvalidOperationException("Expected fresh MySQL world.");
var flags=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",flags,null,[typeof(CharRow),typeof(string)],null)!;
int seq=0,checks=0;
void Check(bool yes,string label)
{
    if(!yes)throw new InvalidOperationException("FAIL "+label);
    ++checks;Console.WriteLine("PASS "+label);
}
JsonObject Parse(CharRow row)=>JsonNode.Parse(row.StateJson)!.AsObject();
CharRow Save(CharRow row,JsonObject state)=>(CharRow?)commit.Invoke(store,[row,state.ToJsonString()])
    ?? throw new InvalidOperationException("synthetic fixture CAS failed");
CharRow Durable(CharRow row)=>new CharStore(cfg,log,root).FindCharacter(row.Id)!;
long Count(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
string? Stamp(CharRow row)=>Parse(row)["quest_daily_day"]?.GetValue<string>();
var now=DateTimeOffset.UtcNow;
var future=now.AddDays(3);
string today=CharStore.FatigueDay(now),futureDay=CharStore.FatigueDay(future);
uint[] nativeIds=[2683,2901,2902,4099,4100,8714,10019];
uint Pre(uint id)=>id switch
{
    2683 or 10019=>3778,2901 or 2902=>4872,4099 or 4111=>5760,4100=>5759,8714=>6405,
    _=>throw new InvalidOperationException("unexpected fixture ID")
};
CharRow Fixture(uint id,string day,bool active=true,bool sufficient=true,bool alreadyDone=false)
{
    string account="nativeperiod"+(++seq);
    if(!store.CreateAccount(account,"synthetic-native-period-only"))throw new InvalidOperationException("account fixture");
    var row=store.CreateCharacter(account,"日常审"+seq,0,0,0)!;
    row=store.SetLevel(account,row.Id,100)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    uint a=id==2683?10019u:2683u;
    var json=Parse(row);
    json["quest_daily_day"]=day;
    json["fatigue_day"]=today;
    json["accepted_quests"]=active?new JsonArray((int)id):new JsonArray();
    json["completed_quests"]=new JsonArray(new[]{Pre(id),Pre(a),a}.Distinct().Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray());
    if(alreadyDone)json["completed_quests"]!.AsArray().Add(id);
    json["inventory_expansion_stage"]=0;
    var inv=new JsonArray();
    var slots=new HashSet<int>();
    var definition=QuestCollectionDrops.Get(id)??throw new InvalidOperationException("actual quest missing");
    foreach(var pair in QuestCollectionDrops.Required(definition))
    {
        if(!sufficient)continue;
        var range=CharStore.BagRange(row,pair.Key);
        int slot=Enumerable.Range(range.Start,range.End-range.Start+1).First(slots.Add);
        inv.Add(new JsonArray(slot,pair.Key,pair.Value));
    }
    json["inventory"]=inv;
    row=Save(row,json);
    Check(EpicQuests.IsDaily(id) && QuestCatalog.CharacterEligible(row,id) &&
        QuestCatalog.RequirementsMet(row,id),"actual daily catalog/prerequisite "+id);
    return row;
}
foreach(uint id in nativeIds)
{
    var row=Fixture(id,futureDay);
    uint a=id==2683?10019u:2683u;
    var prepared=store.RefreshDailyFatigue(row,now);
    Check(prepared!=null && Stamp(prepared)==futureDay &&
        CharStore.GetCompletedQuests(prepared).Contains(a),"normal refresh refuses backwards day");
    row=prepared!;
    var definition=QuestCollectionDrops.Get(id)!;
    var materials=QuestCollectionDrops.Required(definition);
    var award=QuestRewards.Resolve(row,id,0)??throw new InvalidOperationException("native reward is unavailable");
    Check(CharStore.QuestRemaining(row,id)==0 && materials.All(p=>Count(row,p.Key)==p.Value),
        "actual collection materials ready "+id);
    var claimed=store.FinishRegularQuest(row,id,0);
    Check(claimed!=null && Durable(row)==claimed.Row,"actual MySQL quest completion "+id);
    var saved=claimed!.Row;
    Check(Stamp(saved)==futureDay &&
        CharStore.GetCompletedQuests(saved).Contains(a) &&
        CharStore.GetCompletedQuests(saved).Contains(id) &&
        !CharStore.GetAcceptedQuests(saved).Contains(id),"retain existing prepared period and both claims");
    Check(materials.All(p=>Count(saved,p.Key)==award.Items.Where(x=>x.Item==p.Key).Sum(x=>x.Count)) &&
        CharStore.GetGold(saved)==CharStore.GetGold(row)+award.Gold,
        "unchanged exact material cost and gold award");
    Check(store.FinishRegularQuest(saved,id,0)==null && Durable(saved)==saved,
        "same period replay cannot grant twice");
    var restored=store.RefreshDailyFatigue(saved,future)!;
    Check(Stamp(restored)==futureDay && CharStore.GetCompletedQuests(restored).Contains(a) &&
        CharStore.GetCompletedQuests(restored).Contains(id),"clock restored: both claims stay closed");
    var next=store.RefreshDailyFatigue(restored,future.AddDays(1))!;
    Check(Stamp(next)==CharStore.FatigueDay(future.AddDays(1)) &&
        !CharStore.GetCompletedQuests(next).Contains(a) &&
        !CharStore.GetCompletedQuests(next).Contains(id) &&
        CharStore.GetCompletedQuests(next).Contains(Pre(id)),
        "real next day only clears original daily claims");
}
var normal=Fixture(10019,today);
var normalClaim=store.FinishRegularQuest(normal,10019,0);
Check(normalClaim!=null && Stamp(normalClaim.Row)==today &&
    CharStore.GetCompletedQuests(normalClaim.Row).Contains(10019u),"current day normal award");
var missing=Fixture(10019,futureDay,sufficient:false);
Check(CharStore.QuestRemaining(missing,10019)!=0 && store.FinishRegularQuest(missing,10019,0)==null &&
    Durable(missing)==missing,"missing materials cannot mutate anchor or reward");
var inactive=Fixture(10019,futureDay,active:false);
Check(store.FinishRegularQuest(inactive,10019,0)==null && Durable(inactive)==inactive,
    "unaccepted quest rejected without changing anchor");
var done=Fixture(10019,futureDay,alreadyDone:true);
Check(store.FinishRegularQuest(done,10019,0)==null && Durable(done)==done,
    "legacy active but already completed cannot replay");
var different=Fixture(4111,futureDay);
var differentClaim=store.FinishRegularQuest(different,4111,0);
Check(differentClaim!=null && Stamp(differentClaim.Row)==today,
    "non-whitelist daily preserves existing completion behavior");
Check(CharStore.FatigueDay(new DateTimeOffset(2026,12,24,5,59,59,TimeSpan.FromHours(8)))=="20261223" &&
    CharStore.FatigueDay(new DateTimeOffset(2026,12,24,6,0,0,TimeSpan.FromHours(8)))=="20261224",
    "original China 06:00 game-day boundary");
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "isolated MySQL storage only");
Console.WriteLine($"Native daily collection period MySQL: {checks} assertions passed; no original client.");
