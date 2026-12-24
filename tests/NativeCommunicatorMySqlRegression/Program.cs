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
string root=Path.GetFullPath(Path.Combine("artifacts","native-communicator-mysql",db.Database));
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
const ushort quest=12122;
var start=new DateTimeOffset(2026,12,24,9,0,0,TimeSpan.FromHours(8));
int seq=0,checks=0;
void Check(bool yes,string label)
{
    if(!yes)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
JsonObject Parse(CharRow row)=>JsonNode.Parse(row.StateJson)!.AsObject();
CharRow Save(CharRow row,JsonObject state)=>(CharRow?)commit.Invoke(store,[row,state.ToJsonString()])
    ?? throw new InvalidOperationException("synthetic fixture commit failed");
CharStore Reload()=>new(cfg,log,root);
CharRow Durable(CharRow row)=>Reload().FindCharacter(row.Id)!;
long Stamp(CharRow row)=>Parse(row)[CharStore.AirshipCooldownKey]?.GetValue<long>()??0;
long Count(CharRow row)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
CharRow Fixture(int level=96,bool prior=true,bool active=true,bool completed=false,ushort slot=65,
    bool locked=false,long count=1,uint template=item)
{
    string account="communicator"+(++seq);
    if(!store.CreateAccount(account,"synthetic-airship-audit-only"))
        throw new InvalidOperationException("create synthetic account");
    var row=store.CreateCharacter(account,"船审"+seq,0,0,0)!;
    row=store.SetLevel(account,row.Id,level)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    var json=Parse(row);
    json["completed_quests"]=completed?new JsonArray(12121,12122):prior?new JsonArray(12121):new JsonArray();
    json["accepted_quests"]=active&&!completed?new JsonArray(12122):new JsonArray();
    json["inventory_expansion_stage"]=0;
    json["inventory"]=new JsonArray(new JsonArray(slot,template,count));
    if(locked)json["inventory_locks"]=new JsonObject{[slot.ToString()]=true};
    json["communicator_audit"]=seq;
    return Save(row,json);
}
GameSession Role(CharRow row)
{
    var s=new GameSession
    {
        Authed=true,Account=row.AccountId,Selected=row,Roster=store.ListCharacters(row.AccountId),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Stream=new MemoryStream(),Phase="Town",
        Town=6,Area=0,X=886,Y=204,Dir=5,GamePort=port,BackpackInitSent=true
    };
    if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("duplicate synthetic session");
    return s;
}
byte[] C44(ushort slot)
{
    byte[] body=new byte[15];
    BitConverter.GetBytes(slot).CopyTo(body,0);
    BitConverter.GetBytes(item).CopyTo(body,7);
    return body;
}
byte[] C507(ushort slot)
{
    byte[] body=new byte[19];
    BitConverter.GetBytes(slot).CopyTo(body,0);
    // Gitee native reference action; current existing handler is unchanged.
    BitConverter.GetBytes(239u).CopyTo(body,7);
    return body;
}
async Task<List<(byte Class,ushort Op,byte[] Body)>> Send(GameSession s,ushort op,byte[] body)
{
    var stream=(MemoryStream)s.Stream!;
    stream.SetLength(0);stream.Position=0;
    await ((Task)dispatch.Invoke(game,[stream,s,"synthetic-communicator",op,body,null,null])!);
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=await Wire.ReadServerFrameAsync(stream,CancellationToken.None);
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames;
}
bool Reply(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op,bool ok)=>
    frames.Count(f=>f.Class==1&&f.Op==op)==1&&frames.Single(f=>f.Class==1&&f.Op==op).Body[0]==(ok?1:0);
const ushort normalSlot=65;
var row=Fixture();
Check(CharStore.AllowedBagPosition(row,item,normalSlot) && CharStore.AllowedBagPosition(row,item,3) &&
    !CharStore.AllowedBagPosition(row,item,9),"current native consumable and quickbar slot policy");
var first=store.BoardAirshipAt(row,normalSlot,start)!;
Check(first!=null && Durable(first)==first && Count(first)==1 &&
    Stamp(first)==start.ToUnixTimeMilliseconds() && CharStore.UsedAirshipItem(first),
    "first use atomically persists exact cooldown and existing quest fact without consuming communicator");
var reconnect=Reload();
var loaded=reconnect.FindCharacter(first.Id)!;
Check(loaded==first && reconnect.BoardAirshipAt(loaded,normalSlot,start.AddMilliseconds(2999))==null &&
    reconnect.BoardAirshipAt(loaded,normalSlot,start.AddMilliseconds(-1))==null && Durable(first)==first,
    "new store/reconnect before 3000ms and backward clock fail without changing row");
var next=reconnect.BoardAirshipAt(loaded,normalSlot,start.AddMilliseconds(3000))!;
Check(next!=null && Durable(next)==next && Count(next)==1 && Stamp(next)==start.AddMilliseconds(3000).ToUnixTimeMilliseconds(),
    "exact 3000ms boundary permits repeated use after reload");
store=Reload();
game=new GameServer(cfg,store,log,table:table);
online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
Check(store.BoardAirshipAt(row,normalSlot,start.AddSeconds(10))==null && Durable(next)==next,
    "stale original character revision cannot rewrite cooldown");

var pre=Fixture(active:false);
var preUsed=store.BoardAirshipAt(pre,normalSlot,start)!;
Check(preUsed!=null && Count(preUsed)==1 && !CharStore.UsedAirshipItem(preUsed) && Durable(preUsed)==preUsed,
    "existing pre-accept boarding retained, no premature quest fact");
var done=Fixture(active:false,completed:true);
var doneUsed=store.BoardAirshipAt(done,normalSlot,start)!;
Check(doneUsed!=null && Count(doneUsed)==1 && !CharStore.UsedAirshipItem(doneUsed) &&
    CharStore.GetCompletedQuests(doneUsed).Contains(quest) && Durable(doneUsed)==doneUsed,
    "already completed native quest can still board without reward or invented active quest");
var quick=Fixture(slot:3);
Check(store.BoardAirshipAt(quick,3,start)!=null && Count(Durable(quick))==1,"native quickbar use kept");
foreach(var (invalid,slot,label) in new (CharRow,ushort,string)[]
{
    (Fixture(locked:true),65,"locked consumable"),(Fixture(slot:3,locked:true),3,"locked quickbar"),
    (Fixture(slot:9),9,"wrong tab"),(Fixture(slot:120),120,"unopened expansion slot"),
    (Fixture(count:2),65,"wrong non-single quantity"),(Fixture(template:8),65,"wrong template"),
    (Fixture(level:95),65,"below required level"),(Fixture(prior:false),65,"missing original prerequisite")
})
    Check(store.BoardAirshipAt(invalid,slot,start)==null && Durable(invalid)==invalid &&
        Stamp(invalid)==0 && !CharStore.UsedAirshipItem(invalid),label+" stays unchanged");
var duplicate=Fixture();var dup=Parse(duplicate);
dup["inventory"]!.AsArray().Add(new JsonArray(65,item,1));duplicate=Save(duplicate,dup);
Check(store.BoardAirshipAt(duplicate,65,start)==null && Durable(duplicate)==duplicate,
    "duplicate matching slot is not a valid item instance");
foreach(JsonNode invalidStamp in new JsonNode[]{JsonValue.Create(-1L)!,JsonValue.Create("bad")!,JsonValue.Create(start.ToUnixTimeMilliseconds()+1)!})
{
    var invalid=Fixture();var json=Parse(invalid);json[CharStore.AirshipCooldownKey]=invalidStamp;invalid=Save(invalid,json);
    Check(store.BoardAirshipAt(invalid,65,start)==null && Durable(invalid)==invalid,"invalid/future persistent time fails closed");
}
// Exercise both existing live-handler paths without an original client.
foreach(ushort op in new ushort[]{44,507})
{
    var locked=Fixture(locked:true);var s=Role(locked);
    var denied=await Send(s,op,op==44?C44(65):C507(65));
    Check(Reply(denied,op,false) && Durable(locked)==locked && s.Town==6 &&
        !denied.Any(f=>f.Class==0&&f.Op is 14 or 23 or 24),$"C{op} locked communicator rejects without transition/item notice");
    online.TryRemove(locked.Id,out _);s.Stream!.Dispose();

    var source=Fixture();s=Role(source);
    var frames=await Send(s,op,op==44?C44(65):C507(65));
    var saved=Durable(source);
    Check(Reply(frames,op,true) && Count(saved)==1 && Stamp(saved)>0 && CharStore.UsedAirshipItem(saved) &&
        s.Town==76 && s.Area==0 && s.X==1783 && s.Y==300,
        $"C{op} existing native ACK and destination unchanged, durable use");
    online.TryRemove(source.Id,out _);s.Stream!.Dispose();

    var limited=Fixture();var future=Parse(limited);
    future[CharStore.AirshipCooldownKey]=DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeMilliseconds();
    limited=Save(limited,future);s=Role(limited);
    Check(Reply(await Send(s,op,op==44?C44(65):C507(65)),op,false) &&
        s.Town==6 && Durable(limited)==limited,
        $"C{op} fresh session honors stored future/cooldown guard");
    online.TryRemove(limited.Id,out _);s.Stream!.Dispose();
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "actual isolated MySQL storage, no local fallback");
Console.WriteLine($"Native communicator MySQL: {checks} assertions passed; existing C44/C507 synthetic frames and fixed-time reload, no original client.");
