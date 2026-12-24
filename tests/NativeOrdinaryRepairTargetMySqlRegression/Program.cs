using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using System.Text.Json;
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
if(db.Server!="127.0.0.1" || db.Port!=33360 || db.UserID!="cn100_audit" ||
    string.IsNullOrEmpty(db.Password) || !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$"))
    throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
using(var preflight=new MySqlConnection(connection))
{
    preflight.Open();
    using var version=new MySqlCommand("SELECT VERSION()",preflight);
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"", @"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("This integration requires MySQL 8.4.13.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)
        throw new InvalidOperationException("Audit schema must be freshly created and empty.");
}
string output=Path.GetFullPath(Path.Combine("artifacts","native-repair-target-audit",db.Database));
Directory.CreateDirectory(output);
var log=new FileLog(output);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
int checks=0;
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
Check(store.Backend=="mysql" && store.Counts()==(0,0),"fresh dedicated MySQL world");

const string account="legacyrepairqa";
const int originalGold=100000,first=101030782,second=101040585,damaged=20;
Check(RepairCatalog.Rule(first) is {} firstRule && firstRule.Price==640 && firstRule.Grade==1 &&
    firstRule.Maximum==45 && RepairCatalog.MaxDurability(second)==48 &&
    EquipmentMetadata.WornSlot(first)==11 && EquipmentMetadata.WornSlot(second)==11 &&
    RepairCatalog.Cost(first,damaged,0,false)>0,
    "known original equipped weapon templates and actual paid repair oracle");

// This is a deliberately constructed old native snapshot, not a claim that
// normal modern gameplay produces it. The original supported import routine
// accepts it, without direct SQL inserts or bypassing validation.
CharRow OldRole(int id,JsonArray inventory,JsonArray? worn,int repairKey)
{
    var state=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    state["tutorial_finished"]=true;
    state["gold"]=originalGold;
    state["inventory"]=inventory;
    if(worn!=null)state["equipment"]=worn;
    state["durability"]=new JsonObject{[repairKey.ToString()]=damaged};
    return new CharRow(id,account,id-1,"旧修审"+id,100,0,state.ToJsonString());
}
var rows=new[]{
    OldRole(1,new JsonArray(new JsonArray(9,first,1)),null,9),
    OldRole(2,new JsonArray(new JsonArray(9,first,1),new JsonArray(9,second,1)),null,9),
    OldRole(3,new JsonArray(new JsonArray(9,first,2)),null,9),
    OldRole(4,new JsonArray(),new JsonArray(new JsonArray(11,first),new JsonArray(11,second)),65536+11)
};
var source=new
{
    Accounts=new[]{new AccountRow(account,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-legacy-repair-import-only"))},
    Characters=rows,
    NextCharId=5
};
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(source));
CharRow Durable(int id)=>new CharStore(cfg,log,output).FindCharacter(id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
Check(store.Counts()==(1,4) && store.ValidateDb().Ok && Revision()==1 &&
    rows.All(r=>Durable(r.Id).StateJson==r.StateJson),
    "real supported once-only legacy NativeSave import persisted exact character state");
Check(CharStore.GetInventory(Durable(2)).Count(i=>i.Slot==9)==2 &&
    CharStore.GetInventory(Durable(3)).Single(i=>i.Slot==9).Count==2 &&
    CharStore.GetEquipment(Durable(4)).Count(i=>i.EquipSlot==11)==2,
    "actual authoritative readers still expose each imported ambiguous source");

var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
byte[] Frame(byte list,ushort slot)=>[list,(byte)slot,(byte)(slot>>8),255,255,0,0,0];
(byte Class,ushort Op,byte[] Body)[] Send(CharRow before,byte[] body)
{
    using var stream=new MemoryStream();
    var s=new GameSession{Authed=true,Account=account,Selected=before,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(before),Phase="Town",Town=38,Area=1,Stream=stream,GamePort=10019};
    if(!online.TryAdd(before.Id,s))throw new InvalidOperationException("synthetic own-role session");
    try
    {
        ((Task)dispatch.Invoke(game,[stream,s,"synthetic-legacy-repair-target",(ushort)23,body,null,null])!)
            .GetAwaiter().GetResult();
        stream.Position=0;
        var replies=new List<(byte,ushort,byte[])>();
        while(stream.Position<stream.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            replies.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
        }
        return replies.ToArray();
    }
    finally{online.TryRemove(before.Id,out _);}
}

var valid=Durable(1);
long validRevision=Revision();
long fee=RepairCatalog.Cost(first,damaged,0,false);
var good=Send(valid,Frame(0,9));
var repaired=Durable(1);
Check(good.Single(p=>p.Class==1 && p.Op==23).Body.SequenceEqual(
        Packets.RepairSuccess((uint)(originalGold-fee),0,9)) &&
    CharStore.GetGold(repaired)==originalGold-fee &&
    CharStore.GetDurabilityFor(repaired,first,9)==45 &&
    CharStore.GetInventory(repaired).SequenceEqual(CharStore.GetInventory(valid)) &&
    CharStore.GetEquipment(repaired).SequenceEqual(CharStore.GetEquipment(valid)) &&
    Revision()==validRevision+1 && store.FindCharacter(1)==repaired,
    "actual ordinary C23 legitimate single target preserves original fee, ACK and one commit");

// Record all three concrete negative observations before failing the
// regression, so the red baseline distinguishes ACK, gold, durability and CAS.
var failures=new List<string>();
foreach(var v in new (int Id,byte List,ushort Slot,int Key,string Label)[]
    {(2,0,9,9,"duplicate bag slot"),(3,0,9,9,"two copies in one repairable slot"),
     (4,3,12,65536+11,"duplicate worn slot")})
{
    var before=Durable(v.Id);
    long revision=Revision();
    var frames=Send(before,Frame(v.List,v.Slot));
    var ack=frames.Single(p=>p.Class==1 && p.Op==23).Body;
    var after=Durable(v.Id);
    long afterRevision=Revision();
    bool sameRows=CharStore.GetInventory(before).SequenceEqual(CharStore.GetInventory(after)) &&
        CharStore.GetEquipment(before).SequenceEqual(CharStore.GetEquipment(after));
    int prior=CharStore.GetDurability(before).GetValueOrDefault(v.Key,-1);
    int current=CharStore.GetDurability(after).GetValueOrDefault(v.Key,-1);
    Console.WriteLine($"OBS {v.Label}: ack={Convert.ToHexString(ack)} gold={CharStore.GetGold(before)}->{CharStore.GetGold(after)} durability={prior}->{current} revision={revision}->{afterRevision} rowsSame={sameRows}");
    bool rejected=ack.SequenceEqual(Packets.Fail(17)) && before==after &&
        Revision()==revision && store.FindCharacter(v.Id)==before && sameRows;
    if(rejected)Check(true,v.Label+" rejected without any durable write");
    else failures.Add(v.Label);
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "dedicated MySQL world validates with no local fallback");
if(failures.Count!=0)
    throw new InvalidOperationException("FAIL ordinary C23 ambiguous old targets did not safely reject: "+string.Join("; ",failures));
Console.WriteLine($"Native ordinary repair target MySQL: {checks} assertions passed (real legacy import/C23 dispatch; no clients or real accounts).");
