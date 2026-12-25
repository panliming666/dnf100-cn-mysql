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
cfg.Market.Enabled=true;cfg.Market.RegistrationDeposit=10000;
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
string output=Path.GetFullPath(Path.Combine("artifacts","native-auction-target-audit",db.Database));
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

const string account="legacyauctionqa";
const int originalGold=100000,deposit=10000,first=101030782,second=101040585,damaged=20;
Check(AccountCargoPolicy.Binding(first)=="[free]" &&
    CharStore.CategoryRange(first).Start==9 && EquipmentMetadata.WornSlot(first)==11 &&
    EquipmentMetadata.WornSlot(second)==11 && RepairCatalog.MaxDurability(first)==45,
    "actual freely tradable native gear and original repair metadata");

CharRow OldRole(int id,JsonArray inventory)
{
    var state=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    state["tutorial_finished"]=true;
    state["gold"]=originalGold;
    state["inventory"]=inventory;
    state["durability"]=new JsonObject{["9"]=damaged};
    return new CharRow(id,account,id-1,"旧拍审"+id,100,0,state.ToJsonString());
}
var rows=new[]{
    OldRole(1,new JsonArray(new JsonArray(9,first,1))),
    OldRole(2,new JsonArray(new JsonArray(9,first,1),new JsonArray(9,second,1)))
};
var source=new
{
    Accounts=new[]{new AccountRow(account,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-legacy-auction-import-only"))},
    Characters=rows,
    NextCharId=3
};
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(source));
CharRow Durable(int id)=>new CharStore(cfg,log,output).FindCharacter(id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
byte[] Market()=>new CharStore(cfg,log,output).ReadNativeDocument("auction-mailbox")!;
JsonArray Listings()=>JsonNode.Parse(Market())!.AsObject()["Listings"]!.AsArray();
Check(store.Counts()==(1,2) && store.ValidateDb().Ok && Revision()==1 &&
    rows.All(r=>Durable(r.Id).StateJson==r.StateJson),
    "real native importer persisted both old character states unchanged");
Check(CharStore.GetInventory(Durable(2)).Count(i=>i.Slot==9)==2,
    "actual persisted legacy source remains ambiguous");

var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
byte[] Register()
{
    var packet=new byte[40];
    BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2),9);
    foreach(var (at,value) in new[]{(4,first),(8,1),(12,500),(16,1000),(20,1000),(24,24)})
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(at),value);
    return packet;
}
(byte Class,ushort Op,byte[] Body)[] Send(CharRow before,ushort opcode,byte[] body)
{
    using var stream=new MemoryStream();
    var s=new GameSession{Authed=true,Account=account,Selected=before,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(before),Phase="Town",Town=38,Area=1,Stream=stream,GamePort=10019};
    if(!online.TryAdd(before.Id,s))throw new InvalidOperationException("synthetic own-role session");
    try
    {
        ((Task)dispatch.Invoke(game,[stream,s,"synthetic-legacy-auction-source",opcode,body,null,null])!)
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
long originalRevision=Revision();
var packet=Register();
Check(NativeAuction.ReadRegistration(packet) is {List:0,Slot:9,Item:first,Quantity:1,Starting:500,Buyout:1000,Unit:1000,Hours:24},
    "actual native 40-byte registration request parser");
var good=Send(valid,183,packet);
var registered=Durable(1);
var listing=Listings().Single()!.AsObject();
Check(good.Single(p=>p.Class==1 && p.Op==183).Body.SequenceEqual(NativeAuction.Mutation(183,true)) &&
    CharStore.GetGold(registered)==originalGold-deposit &&
    !CharStore.GetInventory(registered).Any(i=>i.ItemId==first) &&
    !CharStore.GetDurability(registered).ContainsKey(9) &&
    listing["ItemId"]!.GetValue<long>()==first && listing["Count"]!.GetValue<long>()==1 &&
    listing["SellerCharId"]!.GetValue<int>()==valid.Id && listing["SourceSlot"]!.GetValue<int>()==9 &&
    listing["Deposit"]!.GetValue<uint>()==deposit &&
    Revision()>originalRevision && store.FindCharacter(1)==registered,
    "actual C183 single gear registration holds exact item and deposit durably");
ulong key=NativeAuction.Key(listing["Id"]!.GetValue<ulong>(),listing["ExpiresAt"]!.GetValue<long>());
byte[] cancel=[0,..BitConverter.GetBytes(key)];
var closed=Send(registered,184,cancel);
var returned=Durable(1);
var restored=CharStore.GetInventory(returned).Single(i=>i.ItemId==first);
Check(closed.Single(p=>p.Class==1 && p.Op==184).Body.SequenceEqual(NativeAuction.Mutation(184,true)) &&
    restored.Count==1 && CharStore.GetDurability(returned).GetValueOrDefault(restored.Slot,-1)==damaged &&
    CharStore.GetGold(returned)==originalGold-deposit && Listings().Count==0 &&
    store.FindCharacter(1)==returned,
    "actual C184 returns one original damaged gear instance without refunding the listing fee");

var before=Durable(2);
long revision=Revision();
byte[] market=Market();
Exception? error=null;
byte[]? ack=null;
try
{
    ack=Send(before,183,packet).SingleOrDefault(p=>p.Class==1&&p.Op==183).Body;
}
catch(Exception ex)
{
    error=ex is TargetInvocationException {InnerException:not null} invocation?invocation.InnerException:ex;
}
var after=Durable(2);
bool sameMarket=market.SequenceEqual(Market());
bool sameRows=CharStore.GetInventory(before).SequenceEqual(CharStore.GetInventory(after));
long afterRevision=Revision();
Console.WriteLine($"OBS ambiguous imported auction source: exception={error?.GetType().Name??"none"} ack={(ack==null?"missing":Convert.ToHexString(ack))} gold={CharStore.GetGold(before)}->{CharStore.GetGold(after)} revision={revision}->{afterRevision} rowsSame={sameRows} marketSame={sameMarket}");
Check(before==after && store.FindCharacter(2)==before && sameRows && afterRevision==revision &&
    sameMarket && Durable(1)==returned && store.ValidateDb().Ok &&
    !File.Exists(Path.Combine(output,"state","store.json")),
    "ambiguous registration must preserve both roles, gold, source custody, market and MySQL revision");
Check(error==null && ack!=null && ack.SequenceEqual(NativeAuction.Mutation(183,false)),
    "ambiguous imported auction source must return original reject ACK without an exception");
Console.WriteLine($"Native auction ambiguous source MySQL: {checks} assertions passed (real legacy import/C183/C184 dispatch; no clients or real accounts).");
