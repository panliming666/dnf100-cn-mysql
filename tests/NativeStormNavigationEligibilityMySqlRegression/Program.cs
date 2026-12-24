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
string root=Path.GetFullPath(Path.Combine("artifacts","native-storm-navigation-eligibility-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0))throw new InvalidOperationException("Expected fresh MySQL world.");
var table=new ChannelTable(ChannelTable.DefaultScript());
var game=new GameServer(cfg,store,log,table:table);
var flags=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",flags)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",flags,null,[typeof(CharRow),typeof(string)],null)!;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
var port=table.Endpoints.First(e=>e.Def.Type==22).Port;
const uint item=10312154;
const ushort quest=12196;
const ushort slot=65;
var activities=new ActivityControl(root);
int seq=0,checks=0;
void Check(bool yes,string label)
{
    if(!yes)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
CharRow Durable(CharRow row)=>new CharStore(cfg,log,root).FindCharacter(row.Id)!;
long WorldRevision()
{
    using var read=new MySqlConnection(connection);
    read.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",read);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
long Count(CharRow row)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
CharRow Fixture()
{
    string account="stormnav"+(++seq);
    if(!store.CreateAccount(account,"synthetic-storm-navigation-only"))throw new InvalidOperationException("account fixture");
    var row=store.CreateCharacter(account,"导航审"+seq,0,0,0)!;
    row=store.SetLevel(account,row.Id,96)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    var json=JsonNode.Parse(row.StateJson)!.AsObject();
    json["accepted_quests"]=new JsonArray();
    json["completed_quests"]=new JsonArray(12121,12122);
    json["inventory_expansion_stage"]=0;
    json["inventory"]=new JsonArray(new JsonArray(slot,item,1));
    row=(CharRow?)commit.Invoke(store,[row,json.ToJsonString()])??throw new InvalidOperationException("fixture CAS");
    Check(QuestCatalog.CharacterEligible(row,quest) && QuestCatalog.RequirementsMet(row,quest) &&
        QuestCatalog.CanAccept(row,quest,activities),"original level-96 navigation offer and 12122 prerequisite");
    row=store.CommitQuestList(row,[quest])??throw new InvalidOperationException("actual acceptance failed");
    Check(Durable(row)==row && CharStore.GetAcceptedQuests(row).Contains(quest) &&
        !CharStore.WisdomReady(row,quest) && Count(row)==1 &&
        CharStore.AllowedBagPosition(row,item,slot),"native accepted navigation and original communicator");
    return row;
}
GameSession Role(CharRow row)
{
    var s=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Roster=store.ListCharacters(row.AccountId),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Stream=new MemoryStream(),Phase="Town",
        Town=6,Area=0,X=886,Y=204,Dir=5,GamePort=port,BackpackInitSent=true};
    if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("duplicate synthetic session");
    return s;
}
void Close(GameSession s)
{
    online.TryRemove(s.Selected!.Id,out _);
    s.Stream?.Dispose();
}
async Task<List<(byte Class,ushort Op,byte[] Body)>> Send(GameSession s,ushort op,byte[] body)
{
    var stream=(MemoryStream)s.Stream!;
    stream.SetLength(0);stream.Position=0;
    await ((Task)dispatch.Invoke(game,[stream,s,"synthetic-storm-navigation",op,body,null,null])!);
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        var raw=await Wire.ReadServerFrameAsync(stream,CancellationToken.None);
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames;
}
bool Reply(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op,bool ok)=>
    frames.Count(f=>f.Class==1&&f.Op==op)==1&&frames.Single(f=>f.Class==1&&f.Op==op).Body[0]==(ok?1:0);
bool Has(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op)=>frames.Any(f=>f.Class==0&&f.Op==op);
byte[] C44()
{
    var body=new byte[15];
    BitConverter.GetBytes(slot).CopyTo(body,0);
    BitConverter.GetBytes(item).CopyTo(body,7);
    return body;
}
byte[] C33()
{
    var body=new byte[6];
    BitConverter.GetBytes((ushort)33).CopyTo(body,0);
    BitConverter.GetBytes(quest).CopyTo(body,2);
    return body;
}
async Task Reject(GameSession s,string label)
{
    var before=s.Selected!;
    long revision=WorldRevision();
    var frames=await Send(s,33,C33());
    Check(Reply(frames,33,false)&&!Has(frames,561)&&s.Selected==before&&Durable(before)==before&&
        WorldRevision()==revision&&!CharStore.WisdomReady(before,quest),
        label+" rejected actual C33 with no role or world revision change");
}
async Task Board(GameSession s)
{
    var frames=await Send(s,44,C44());
    var row=s.Selected!;
    Check(Reply(frames,44,true)&&s.Town==76&&s.Area==0&&s.Phase=="Town"&&
        Count(row)==1&&Durable(row)==row&&!CharStore.WisdomReady(row,quest),
        "actual original communicator C44 boards without consuming or advancing navigation");
}
var row=Fixture();
var initial=Role(row);
try{await Reject(initial,"wrong original town");}
finally{Close(initial);}
var undone=store.UncompleteQuest(row.AccountId,row.Id,12122);
Check(undone.Deleted==1&&undone.Row!=null&&
    CharStore.GetCompletedQuests(undone.Row).Contains(12121u)&&
    CharStore.GetAcceptedQuests(undone.Row).Contains(quest)&&
    !QuestCatalog.RequirementsMet(undone.Row,quest)&&Durable(row)==undone.Row,
    "actual prerequisite revocation preserves accepted task and earlier boarding right");
var stale=Role(undone.Row!);
try
{
    await Board(stale);
    await Reject(stale,"onboard but missing original navigation prerequisite");
    row=stale.Selected!;
}
finally{Close(stale);}
var restored=store.CompleteQuests(row.AccountId,row.Id,[12122]);
Check(restored.Row!=null&&QuestCatalog.RequirementsMet(restored.Row,quest)&&
    CharStore.GetAcceptedQuests(restored.Row).Contains(quest)&&Durable(row)==restored.Row,
    "actual prerequisite restored on offline isolated role");
row=restored.Row!;
// Respect the existing persisted 3000ms native communicator cooldown.
// No clock injection or reset in this real handler regression.
long last=JsonNode.Parse(row.StateJson)![CharStore.AirshipCooldownKey]!.GetValue<long>();
long wait=Math.Max(0,last+CharStore.AirshipCooldownMs-DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())+100;
if(wait>4000)throw new InvalidOperationException("unexpected synthetic clock");
await Task.Delay(checked((int)wait));
var valid=Role(row);
try
{
    await Board(valid);
    var before=valid.Selected!;
    var frames=await Send(valid,33,C33());
    var ready=valid.Selected!;
    Check(Reply(frames,33,true)&&Has(frames,561)&&ready!=before&&Durable(ready)==ready&&
        CharStore.WisdomReady(ready,quest)&&CharStore.QuestRemaining(ready,quest)==0&&
        !CharStore.GetCompletedQuests(ready).Contains(quest)&&Count(ready)==1,
        "qualified original navigation records readiness only");
    var repeat=await Send(valid,33,C33());
    Check(Reply(repeat,33,true)&&Durable(ready)==ready&&valid.Selected==ready&&
        !CharStore.GetCompletedQuests(ready).Contains(quest),
        "existing original ready dialogue replay remains idempotent in role state");
}
finally{Close(valid);}
var low=Fixture();
low=store.SetLevel(low.AccountId,low.Id,95)!;
Check(low.Level==95&&CharStore.GetAcceptedQuests(low).Contains(quest),
    "actual lowered role retains original accepted task");
var under=Role(low);
try
{
    long revision=WorldRevision();
    var frames=await Send(under,44,C44());
    Check(Reply(frames,44,false)&&under.Town==6&&under.Selected==low&&
        Durable(low)==low&&WorldRevision()==revision,"original low-level communicator remains denied, no fake onboard state");
}
finally{Close(under);}
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(root,"state","store.json")),
    "isolated MySQL state without local fallback");
Console.WriteLine($"Native Storm Lane navigation MySQL: {checks} assertions passed; actual server C44/C33, synthetic roles, no original client.");
