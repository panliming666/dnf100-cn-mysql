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
string output=Path.GetFullPath(Path.Combine("artifacts","native-full-repair-target-audit",db.Database));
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

const string account="legacyfullrepairqa";
const int originalGold=10000000,first=101030782,second=101040585,damaged=20,shared=45;
Check(RepairCatalog.Rule(first) is {} firstRule && firstRule.Price==640 && firstRule.Grade==1 &&
    firstRule.Maximum==45 && RepairCatalog.MaxDurability(second)==48 &&
    EquipmentMetadata.WornSlot(first)==11 && EquipmentMetadata.WornSlot(second)==11 &&
    RepairCatalog.Cost(first,damaged,0,false)>0 && RepairCatalog.Cost(second,shared,0,false)>0,
    "known original repairable templates with distinct maximums and a real nonzero partial-repair fee");

// A deliberately constructed old native snapshot, accepted by the original
// supported import; not a claim modern gameplay creates ambiguous equipment.
CharRow OldRole(int id,JsonArray inventory,JsonArray worn,JsonObject durability)
{
    var state=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    state["tutorial_finished"]=true;
    state["gold"]=originalGold;
    state["inventory"]=inventory;
    state["equipment"]=worn;
    state["durability"]=durability;
    return new CharRow(id,account,id-1,"旧全修审"+id,100,0,state.ToJsonString());
}
const int wornKey=65536+11;
var rows=new[]{
    // Native manual all repair must include occupied worn and quickbar 3,
    // but must NOT silently expand to damaged normal equipment cell 9.
    OldRole(1,new JsonArray(new JsonArray(3,second,1),new JsonArray(9,first,1)),
        new JsonArray(new JsonArray(11,first)),new JsonObject{[wornKey.ToString()]=damaged,["3"]=damaged,["9"]=damaged}),
    OldRole(2,new JsonArray(),new JsonArray(new JsonArray(11,first),new JsonArray(11,second)),
        new JsonObject{[wornKey.ToString()]=shared}),
    OldRole(3,new JsonArray(new JsonArray(3,first,1),new JsonArray(3,second,1)),new JsonArray(),
        new JsonObject{["3"]=shared}),
    OldRole(4,new JsonArray(new JsonArray(3,first,2)),new JsonArray(),
        new JsonObject{["3"]=damaged}),
    // Both duplicate entries damaged means two identical planned keys. This
    // is the existing CommitRepair rejection, used as a negative control.
    OldRole(5,new JsonArray(),new JsonArray(new JsonArray(11,first),new JsonArray(11,second)),
        new JsonObject{[wornKey.ToString()]=damaged})
};
var source=new
{
    Accounts=new[]{new AccountRow(account,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-legacy-full-repair-import-only"))},
    Characters=rows,
    NextCharId=6
};
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(source));
CharRow Durable(int id)=>new CharStore(cfg,log,output).FindCharacter(id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
Check(store.Counts()==(1,5) && store.ValidateDb().Ok && Revision()==1 &&
    rows.All(r=>Durable(r.Id).StateJson==r.StateJson),
    "real supported once-only legacy NativeSave import persisted exact character state");
Check(CharStore.GetEquipment(Durable(2)).Count(i=>i.EquipSlot==11)==2 &&
    CharStore.GetDurabilityFor(Durable(2),first,wornKey)==45 &&
    CharStore.GetDurabilityFor(Durable(2),second,wornKey)==45 &&
    CharStore.GetInventory(Durable(3)).Count(i=>i.Slot==3)==2 &&
    CharStore.GetDurabilityFor(Durable(3),first,3)==45 &&
    CharStore.GetDurabilityFor(Durable(3),second,3)==45 &&
    CharStore.GetInventory(Durable(4)).Single(i=>i.Slot==3).Count==2 &&
    CharStore.GetEquipment(Durable(5)).Count(i=>i.EquipSlot==11)==2,
    "actual original readers expose imported ambiguity, including full/damaged shared key");

var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
// list0, slot=FFFF, no repair tool, automatic=0, quick=0: ordinary manual all C23.
byte[] Frame()=>[0,255,255,255,255,0,0,0];
(byte Class,ushort Op,byte[] Body)[] Send(CharRow before,byte[] body)
{
    using var stream=new MemoryStream();
    var s=new GameSession{Authed=true,Account=account,Selected=before,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(before),Phase="Town",Town=38,Area=1,Stream=stream,GamePort=10019};
    if(!online.TryAdd(before.Id,s))throw new InvalidOperationException("synthetic own-role session");
    try
    {
        ((Task)dispatch.Invoke(game,[stream,s,"synthetic-legacy-full-repair-target",(ushort)23,body,null,null])!)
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
long fee=RepairCatalog.Cost(first,damaged,0,false)+RepairCatalog.Cost(second,damaged,0,false);
var good=Send(valid,Frame());
var repaired=Durable(1);
Check(good.Single(p=>p.Class==1 && p.Op==23).Body.SequenceEqual(
        Packets.RepairSuccess((uint)(originalGold-fee),0,ushort.MaxValue)) &&
    CharStore.GetGold(repaired)==originalGold-fee &&
    CharStore.GetDurabilityFor(repaired,first,wornKey)==45 &&
    CharStore.GetDurabilityFor(repaired,second,3)==48 &&
    CharStore.GetDurabilityFor(repaired,first,9)==damaged &&
    CharStore.GetInventory(repaired).SequenceEqual(CharStore.GetInventory(valid)) &&
    CharStore.GetEquipment(repaired).SequenceEqual(CharStore.GetEquipment(valid)) &&
    Revision()==validRevision+1 && store.FindCharacter(1)==repaired,
    "actual manual all repairs worn and shortcut only with exact original fee/ACK/CAS; ordinary cell9 stays damaged");
Console.WriteLine($"CONTROL valid fee={fee} gold={CharStore.GetGold(valid)}->{CharStore.GetGold(repaired)} worn={CharStore.GetDurabilityFor(repaired,first,wornKey)} quick={CharStore.GetDurabilityFor(repaired,second,3)} ordinary={CharStore.GetDurabilityFor(repaired,first,9)}");

var failures=new List<string>();
foreach(var v in new (int Id,int Key,string Label)[]
    {(2,wornKey,"duplicate worn: one full, one damaged"),
     (3,3,"duplicate shortcut: one full, one damaged"),
     (4,3,"two copies in one repairable shortcut"),
     (5,wornKey,"control duplicate worn both damaged")})
{
    var before=Durable(v.Id);
    long revision=Revision();
    var frames=Send(before,Frame());
    var ack=frames.Single(p=>p.Class==1 && p.Op==23).Body;
    var after=Durable(v.Id);
    long afterRevision=Revision();
    bool sameRows=CharStore.GetInventory(before).SequenceEqual(CharStore.GetInventory(after)) &&
        CharStore.GetEquipment(before).SequenceEqual(CharStore.GetEquipment(after));
    int prior=CharStore.GetDurability(before).GetValueOrDefault(v.Key,-1);
    int current=CharStore.GetDurability(after).GetValueOrDefault(v.Key,-1);
    Console.WriteLine($"OBS {v.Label}: ack={Convert.ToHexString(ack)} gold={CharStore.GetGold(before)}->{CharStore.GetGold(after)} rawDurability={prior}->{current} revision={revision}->{afterRevision} rowsSame={sameRows}");
    bool rejected=ack.SequenceEqual(Packets.Fail(17)) && before==after &&
        Revision()==revision && store.FindCharacter(v.Id)==before && sameRows;
    if(rejected)Check(true,v.Label+" rejected without any durable write");
    else failures.Add(v.Label);
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "dedicated MySQL world validates with no local fallback");
if(failures.Count!=0)
    throw new InvalidOperationException("FAIL ordinary all C23 ambiguous old repair targets did not safely reject: "+string.Join("; ",failures));
Console.WriteLine($"Native ordinary full repair target MySQL: {checks} assertions passed (real legacy import and manual C23 dispatch; no client/real accounts).");
