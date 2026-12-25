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
string output=Path.GetFullPath(Path.Combine("artifacts","native-sale-gear-count-audit",db.Database));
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

const string account="legacysaleqa";
const int originalGold=100000,gear=101030782,gearPrice=115,material=3166,materialPrice=2,damaged=20;
Check(EquipmentMetadata.SellPrice(gear)==gearPrice && CharStore.CategoryRange(gear).Start==9 &&
    CharStore.SeparateCopies(gear) && RepairCatalog.MaxDurability(gear)==45 &&
    CharStore.CategoryRange(material).Start==121 && !CharStore.SeparateCopies(material),
    "current native equipment metadata and separate-copy contract; ordinary material stack");

CharRow OldRole(int id,JsonArray inventory,bool hasGear)
{
    var state=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    state["tutorial_finished"]=true;
    state["gold"]=originalGold;
    state["inventory"]=inventory;
    if(hasGear)state["durability"]=new JsonObject{["9"]=damaged};
    return new CharRow(id,account,id-1,"旧售审"+id,100,0,state.ToJsonString());
}
var rows=new[]{
    OldRole(1,new JsonArray(new JsonArray(9,gear,1)),true),
    OldRole(2,new JsonArray(new JsonArray(121,material,5)),false),
    OldRole(3,new JsonArray(new JsonArray(9,gear,2)),true),
    OldRole(4,new JsonArray(new JsonArray(9,gear,2),new JsonArray(121,material,5)),true)
};
var source=new
{
    Accounts=new[]{new AccountRow(account,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-legacy-npc-sale-import-only"))},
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
    "real supported native legacy import persisted all four synthetic role states");
Check(CharStore.GetInventory(Durable(3)).Single(i=>i.Slot==9).Count==2 &&
    CharStore.GetInventory(Durable(4)).Single(i=>i.Slot==9).Count==2 &&
    CharStore.AllowedBagPosition(Durable(2),material,121),
    "old supported import retains ambiguous two-copy gear and genuine material slots");

var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;

// NPC 1 / shop 2 in Town38 Area0 is an actual ordinary merchant from the
// existing NPC audit. Original C22 parser validates each native 11-byte row.
byte[] Sell(params (ushort Slot,uint Count)[] lines)
{
    using var mem=new MemoryStream();using var writer=new BinaryWriter(mem);
    writer.Write(1u);writer.Write(2u);writer.Write((byte)lines.Length);
    foreach(var (slot,count) in lines)
    {
        writer.Write((byte)0);writer.Write(slot);writer.Write(count);
        writer.Write((slot+count)*2u);
    }
    return mem.ToArray();
}
byte[] Success(int gold,params (ushort Slot,uint Count)[] lines)
{
    using var mem=new MemoryStream();using var writer=new BinaryWriter(mem);
    writer.Write((byte)1);writer.Write((uint)gold);writer.Write((uint)lines.Length);
    foreach(var (slot,count) in lines)
    { writer.Write((byte)0);writer.Write(slot);writer.Write(count); }
    return mem.ToArray();
}
byte[] Send(CharRow before,byte[] body)
{
    using var stream=new MemoryStream();
    var s=new GameSession{Authed=true,Account=account,Selected=before,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(before),Phase="Town",Town=38,Area=0,Stream=stream,GamePort=10019};
    if(!online.TryAdd(before.Id,s))throw new InvalidOperationException("synthetic own-role session");
    try
    {
        ((Task)dispatch.Invoke(game,[stream,s,"synthetic-legacy-npc-sale",(ushort)22,body,null,null])!)
            .GetAwaiter().GetResult();
        stream.Position=0;
        var replies=new List<byte[]>();
        while(stream.Position<stream.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            if(raw[0]==1&&BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1))==22)
                replies.Add(raw[16..]);
        }
        return replies.Single();
    }
    finally{online.TryRemove(before.Id,out _);}
}

var valid=Durable(1);long validRevision=Revision();
var gearAck=Send(valid,Sell((9,1)));
var soldGear=Durable(1);
Check(gearAck.SequenceEqual(Success(originalGold+gearPrice,(9,1))) &&
    CharStore.GetGold(soldGear)==originalGold+gearPrice &&
    !CharStore.GetInventory(soldGear).Any(i=>i.ItemId==gear) &&
    !CharStore.GetDurability(soldGear).ContainsKey(9) &&
    CharStore.GetEquipment(soldGear).SequenceEqual(CharStore.GetEquipment(valid)) &&
    store.FindCharacter(1)==soldGear && Revision()==validRevision+1,
    "actual C22 legitimate independent gear sells for original price and cleans consumed durability");

var bulk=Durable(2);long bulkRevision=Revision();
var bulkAck=Send(bulk,Sell((121,3)));
var soldBulk=Durable(2);
Check(bulkAck.SequenceEqual(Success(originalGold+3*materialPrice,(121,3))) &&
    CharStore.GetGold(soldBulk)==originalGold+3*materialPrice &&
    CharStore.GetInventory(soldBulk).Single(i=>i.Slot==121)==(121,(long)material,2L) &&
    store.FindCharacter(2)==soldBulk && Revision()==bulkRevision+1,
    "actual C22 legitimate bulk material stack retains original unit price and remaining quantity");

var failures=new List<string>();
foreach(var v in new (int Id,byte[] Request,string Label)[]{
    (3,Sell((9,1)),"old gear count two"),
    (4,Sell((121,3),(9,1)),"mixed valid material then old gear count two")})
{
    var before=Durable(v.Id);long revision=Revision();
    byte[] ack=Send(before,v.Request);
    var after=Durable(v.Id);long afterRevision=Revision();
    bool sameRows=CharStore.GetInventory(before).SequenceEqual(CharStore.GetInventory(after));
    long gearCount=CharStore.GetInventory(after).Where(i=>i.ItemId==gear).Sum(i=>i.Count);
    long materialCount=CharStore.GetInventory(after).Where(i=>i.ItemId==material).Sum(i=>i.Count);
    Console.WriteLine($"OBS {v.Label}: ack={Convert.ToHexString(ack)} gold={CharStore.GetGold(before)}->{CharStore.GetGold(after)} gear={gearCount} material={materialCount} durability={CharStore.GetDurability(after).GetValueOrDefault(9,-1)} revision={revision}->{afterRevision} rowsSame={sameRows}");
    if(ack.SequenceEqual(Packets.Fail(20)) && before==after && sameRows &&
        afterRevision==revision && store.FindCharacter(v.Id)==before)
        Check(true,v.Label+" rejected without any durable write");
    else failures.Add(v.Label);
}
Check(Durable(1)==soldGear && Durable(2)==soldBulk && store.ValidateDb().Ok &&
    !File.Exists(Path.Combine(output,"state","store.json")),
    "unrelated valid sale roles remain unchanged; dedicated MySQL world validates");
if(failures.Count!=0)
    throw new InvalidOperationException("FAIL ordinary C22 malformed legacy gear count was accepted: "+string.Join("; ",failures));
Console.WriteLine($"Native NPC ambiguous gear sale MySQL: {checks} assertions passed (real legacy import/C22 dispatch; no clients or real accounts).");
