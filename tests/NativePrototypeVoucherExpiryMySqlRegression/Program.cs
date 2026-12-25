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
string output=Path.GetFullPath(Path.Combine("artifacts","native-prototype-voucher-expiry-audit",db.Database));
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

const string account="legacyprototypeqa",expiryKey="adventure_item_expiry";
const long item=10302653;
const int originalGold=100000;
const ushort sourceSlot=65,targetSlot=66,illegalSlot=9;
long end=DateTimeOffset.UtcNow.AddHours(20).ToUnixTimeSeconds();
const BindingFlags nonpublic=BindingFlags.Static|BindingFlags.NonPublic;
var capacity=typeof(CharStore).GetMethod("StackCapacity",nonpublic)!;
var splitLimit=typeof(CharStore).GetMethod("SplitLimit",nonpublic)!;
Check(GiftCatalog.Contains(item) && CharStore.VoucherDays(item)==2 &&
    (long)capacity.Invoke(null,[item])! ==1 &&
    (int)splitLimit.Invoke(null,[item])! ==1 &&
    !CharStore.SeparateCopies(item) && CharStore.CategoryRange(item)==(65,120),
    "exact native two-day prototype selection box uses stack limit one and explicit legacy split allowance");

CharRow OldRole(int id,int count,int lockSlot=-1)
{
    var root=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    root["tutorial_finished"]=true;
    root["gold"]=originalGold;
    root["inventory"]=new JsonArray(new JsonArray(sourceSlot,item,count));
    root[expiryKey]=new JsonObject{[sourceSlot.ToString()]=new JsonArray(item,end)};
    if(lockSlot>=0)root["inventory_locks"]=new JsonObject{[lockSlot.ToString()]=true};
    return new CharRow(id,account,id-1,"旧券审"+id,100,0,root.ToJsonString());
}
var rows=new[]{
    OldRole(1,1),OldRole(2,2),
    OldRole(3,2,sourceSlot),OldRole(4,2,targetSlot),OldRole(5,2)
};
var source=new
{
    Accounts=new[]{new AccountRow(account,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-legacy-prototype-voucher-only"))},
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
JsonObject? Dates(CharRow row)=>JsonNode.Parse(row.StateJson)?[expiryKey] as JsonObject;
JsonObject ExpectedDates(params ushort[] slots)
{
    var result=new JsonObject();
    foreach(var slot in slots)result[slot.ToString()]=new JsonArray(item,end);
    return result;
}
JsonObject OtherState(CharRow row)
{
    var root=JsonNode.Parse(row.StateJson)!.AsObject();
    root.Remove("inventory");root.Remove(expiryKey);return root;
}
Check(store.Counts()==(1,5) && store.ValidateDb().Ok && Revision()==1 &&
    rows.All(r=>Durable(r.Id).StateJson==r.StateJson && JsonNode.DeepEquals(Dates(Durable(r.Id)),ExpectedDates(sourceSlot))),
    "supported native legacy import persisted exact recorded future expiry");
Check(CharStore.GetInventory(Durable(1)).Single()==((int)sourceSlot,item,1L) &&
    CharStore.GetInventory(Durable(2)).Single()==((int)sourceSlot,item,2L) &&
    CharStore.AllowedBagPosition(Durable(2),item,sourceSlot) &&
    CharStore.AllowedBagPosition(Durable(2),item,targetSlot) &&
    !CharStore.AllowedBagPosition(Durable(2),item,illegalSlot),
    "actual authoritative inventory exposes legacy two-copy stack and valid ordinary split positions");
Check(CharStore.LockedInBag(Durable(3),sourceSlot) && CharStore.LockedInBag(Durable(4),targetSlot),
    "actual original source and empty destination lock guards");

var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
byte[] Request(ushort destination)
{
    var body=new byte[28];
    BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1),sourceSlot);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(3),(uint)item);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(7),1);
    BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12),destination);
    return body;
}
(byte Class,ushort Op,byte[] Body)[] Send(CharRow before,ushort destination)
{
    using var stream=new MemoryStream();
    var s=new GameSession{Authed=true,Account=account,Selected=before,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(before),Phase="Town",Town=38,Area=0,Stream=stream,GamePort=10019};
    if(!online.TryAdd(before.Id,s))throw new InvalidOperationException("synthetic own-role session");
    try
    {
        ((Task)dispatch.Invoke(game,[stream,s,"synthetic-legacy-prototype-split",(ushort)19,Request(destination),null,null])!)
            .GetAwaiter().GetResult();
        stream.Position=0;var replies=new List<(byte,ushort,byte[])>();
        while(stream.Position<stream.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            replies.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
        }
        return replies.ToArray();
    }
    finally{online.TryRemove(before.Id,out _);}
}
bool ActualMove(CharRow before,CharRow after,(byte Class,ushort Op,byte[] Body)[] frames,long revision,bool split)
{
    var bag=CharStore.GetInventory(after).OrderBy(x=>x.Slot).ToArray();
    var expected=split?new[]{((int)sourceSlot,item,1L),((int)targetSlot,item,1L)}
        :new[]{((int)targetSlot,item,1L)};
    return frames.Single(f=>f.Class==1&&f.Op==19).Body.SequenceEqual(Packets.MoveItemspaceAck(0,sourceSlot,1,0,targetSlot)) &&
        frames.Any(f=>f.Class==0&&f.Op==13&&f.Body[0]==0) &&
        bag.SequenceEqual(expected) && JsonNode.DeepEquals(OtherState(before),OtherState(after)) &&
        CharStore.GetGold(after)==originalGold && store.FindCharacter(after.Id)==after && Revision()==revision+1;
}
var normal=Durable(1);long normalRevision=Revision();
var normalFrames=Send(normal,targetSlot);var moved=Durable(1);
Console.WriteLine($"OBS single voucher move: ack={Convert.ToHexString(normalFrames.Single(f=>f.Class==1&&f.Op==19).Body)} expiry={Dates(moved)?.ToJsonString()??"missing"} revision={normalRevision}->{Revision()}");
Check(ActualMove(normal,moved,normalFrames,normalRevision,false) &&
    JsonNode.DeepEquals(Dates(moved),ExpectedDates(targetSlot)),
    "actual C19 normal single-copy move preserves the exact original expiry on its destination");

var beforeSplit=Durable(2);long splitRevision=Revision();
var splitFrames=Send(beforeSplit,targetSlot);var afterSplit=Durable(2);
bool actualSplit=ActualMove(beforeSplit,afterSplit,splitFrames,splitRevision,true);
Console.WriteLine($"OBS legacy two-copy split: ack={Convert.ToHexString(splitFrames.Single(f=>f.Class==1&&f.Op==19).Body)} rows={JsonSerializer.Serialize(CharStore.GetInventory(afterSplit).Select(r=>new long[]{r.Slot,r.ItemId,r.Count}))} expiry={Dates(afterSplit)?.ToJsonString()??"missing"} expected={ExpectedDates(sourceSlot,targetSlot).ToJsonString()} revision={splitRevision}->{Revision()}");
Check(actualSplit,"actual C19 supported legacy over-limit split conserves both copies at legal cells and one world commit");
bool preserved=JsonNode.DeepEquals(Dates(afterSplit),ExpectedDates(sourceSlot,targetSlot));

foreach(var v in new (int Id,ushort Slot,string Label)[]{
    (3,targetSlot,"locked source"),(4,targetSlot,"locked destination"),(5,illegalSlot,"illegal equipment destination")})
{
    var before=Durable(v.Id);long revision=Revision();
    var frames=Send(before,v.Slot);
    Check(frames.Single(f=>f.Class==1&&f.Op==19).Body.SequenceEqual(Packets.MoveItemspaceFail(2,0,0,(uint)item)) &&
        Durable(v.Id)==before && store.FindCharacter(v.Id)==before && Revision()==revision &&
        JsonNode.DeepEquals(Dates(Durable(v.Id)),ExpectedDates(sourceSlot)),
        v.Label+" rejects without spending, moving or extending any recorded expiry");
}
Check(Durable(1)==moved && Durable(2)==afterSplit && store.ValidateDb().Ok &&
    !File.Exists(Path.Combine(output,"state","store.json")),
    "dedicated MySQL durable world remains intact without local fallback");
Check(preserved,"legacy split must retain the same known original deadline for both remaining source and destination");
Console.WriteLine($"Native prototype voucher expiry MySQL: {checks} assertions passed (actual legacy import/C19; no clients or real accounts).");
