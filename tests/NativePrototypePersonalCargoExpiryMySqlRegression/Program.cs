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
string output=Path.GetFullPath(Path.Combine("artifacts","native-prototype-personal-cargo-expiry-audit",db.Database));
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

const long item=10302653;
const string expiry="adventure_item_expiry";
const int BagSlot=65,CargoSlot=0,CargoKey=131072,WrongBag=9;
const int gold=100000;
long end=DateTimeOffset.UtcNow.AddHours(20).ToUnixTimeSeconds();
const BindingFlags nonpublic=BindingFlags.Static|BindingFlags.NonPublic;
var capacity=typeof(CharStore).GetMethod("StackCapacity",nonpublic)!;
var splitLimit=typeof(CharStore).GetMethod("SplitLimit",nonpublic)!;
Check(GiftCatalog.Contains(item)&&CharStore.VoucherDays(item)==2&&
    (long)capacity.Invoke(null,[item])! ==1&&(int)splitLimit.Invoke(null,[item])! ==1&&
    !CharStore.SeparateCopies(item)&&CharStore.CategoryRange(item)==(65,120),
    "same-version actual original two-day prototype voucher and legacy split allowance, no other ticket inferred");
int defects=0;
void Expect(bool value,string label)
{
    if(value){checks++;Console.WriteLine("PASS "+label);}
    else{defects++;Console.WriteLine("RED "+label);}
}
CharRow Old(int id,bool inCargo,int count,int lockedKey=-1)
{
    var root=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    root["tutorial_finished"]=true;root["gold"]=gold;
    root["inventory"]=inCargo?new JsonArray():new JsonArray(new JsonArray(BagSlot,item,count));
    root["personal_cargo_items"]=inCargo?new JsonArray(new JsonArray(CargoSlot,item,count)):new JsonArray();
    root[expiry]=new JsonObject{[(inCargo?CargoKey:BagSlot).ToString()]=new JsonArray(item,end)};
    if(lockedKey>=0)root["inventory_locks"]=new JsonObject{[lockedKey.ToString()]=true};
    return new CharRow(id,"protocargoqa"+id,0,"旧券仓审"+id,100,0,root.ToJsonString());
}
var rows=new[]{Old(1,false,1),Old(2,false,2),Old(3,true,2),
    Old(4,false,2,BagSlot),Old(5,false,2,CargoKey),
    Old(6,true,2,CargoKey),Old(7,true,2,BagSlot),
    Old(8,true,2),Old(9,false,2)};
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=rows.Select(r=>new AccountRow(r.AccountId,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-personal-cargo-prototype-"+r.Id))).ToArray(),
    Characters=rows,NextCharId=10
}));
CharStore Reload()=>new(cfg,log,output);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
string Fingerprint()
{
    using var sql=new MySqlConnection(connection);sql.Open();using var tx=sql.BeginTransaction();
    var all=new List<string[]>();
    foreach(var query in new[]{
        "SELECT revision,globals_json FROM cn100_world WHERE singleton=1",
        "SELECT account_id,snapshot_json FROM cn100_accounts ORDER BY account_id",
        "SELECT character_id,snapshot_json FROM cn100_characters ORDER BY character_id",
        "SELECT document_key,revision,payload FROM cn100_documents ORDER BY document_key"})
    {
        using var cmd=new MySqlCommand(query,sql,tx);using var reader=cmd.ExecuteReader();
        while(reader.Read())all.Add(Enumerable.Range(0,reader.FieldCount).Select(i=>Convert.ToString(reader.GetValue(i))??"").ToArray());
    }
    tx.Commit();return JsonSerializer.Serialize(all);
}
JsonNode? Dates(CharRow row)=>JsonNode.Parse(row.StateJson)?[expiry];
JsonObject Expected(params int[] positions)
{
    var result=new JsonObject();
    foreach(int slot in positions)result[slot.ToString()]=new JsonArray(item,end);
    return result;
}
bool ExactDates(CharRow row,params int[] positions)=>JsonNode.DeepEquals(Dates(row),Expected(positions));
long Bag(CharRow row)=>CharStore.GetInventory(row).Where(i=>i.Slot==BagSlot&&i.ItemId==item).Sum(i=>i.Count);
long Cargo(CharRow row)=>CharStore.GetPersonalCargo(row).Where(i=>i.Slot==CargoSlot&&i.ItemId==item).Sum(i=>i.Count);
JsonObject OtherState(CharRow row)
{
    var state=JsonNode.Parse(row.StateJson)!.AsObject();
    state.Remove("inventory");state.Remove("personal_cargo_items");state.Remove(expiry);return state;
}
Check(store.Counts()==(9,9)&&store.ValidateDb().Ok&&Revision()==1&&
    rows.All(r=>Durable(r.Id).StateJson==r.StateJson),
    "supported original legacy import persists exact old physical bag/cargo rows and recorded deadlines");
Check(Bag(Durable(1))==1&&Bag(Durable(2))==2&&Cargo(Durable(3))==2&&
    ExactDates(Durable(1),BagSlot)&&ExactDates(Durable(2),BagSlot)&&ExactDates(Durable(3),CargoKey)&&
    CharStore.GetCargoCapacity(Durable(2))>CargoSlot&&
    CharStore.AllowedBagPosition(Durable(3),item,BagSlot)&&!CharStore.AllowedBagPosition(Durable(3),item,WrongBag),
    "actual original visible old two-copy bag and warehouse stacks, open personal cargo and legal recipient bag cell");
Check(CharStore.LockedInBag(Durable(4),BagSlot)&&CharStore.LockedInBag(Durable(5),CargoKey)&&
    CharStore.LockedInBag(Durable(6),CargoKey)&&CharStore.LockedInBag(Durable(7),BagSlot),
    "actual preexisting locks on source/destination in both native containers");
var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
byte[] Request(bool deposit,ushort slot)
{
    var body=new byte[28];body[0]=(byte)(deposit?0:2);
    BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1),(ushort)(deposit?BagSlot:CargoSlot));
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(3),(uint)item);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(7),1);
    body[11]=(byte)(deposit?2:0);
    BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12),slot);return body;
}
(byte Class,ushort Op,byte[] Body)[] Send(CharRow before,bool deposit,ushort slot)
{
    using var stream=new MemoryStream();
    var session=new GameSession{Authed=true,Account=before.AccountId,Selected=before,Roster=store.ListCharacters(before.AccountId),
        AcceptedQuests=CharStore.GetAcceptedQuests(before),Phase="Town",Town=38,Area=0,Stream=stream,GamePort=10019};
    if(!online.TryAdd(before.Id,session))throw new InvalidOperationException("synthetic native warehouse fixture");
    try
    {
        ((Task)dispatch.Invoke(game,[stream,session,"synthetic-personal-prototype-cargo",(ushort)19,Request(deposit,slot),null,null])!).GetAwaiter().GetResult();
        stream.Position=0;var result=new List<(byte,ushort,byte[])>();
        while(stream.Position<stream.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            result.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
        }
        return result.ToArray();
    }
    finally{online.TryRemove(before.Id,out _);}
}
bool ActualTransfer(CharRow before,CharRow after,(byte Class,ushort Op,byte[] Body)[] frames,long rev,bool deposit,long remainingBag,long remainingCargo)
{
    return frames.Single(f=>f.Class==1&&f.Op==19).Body.SequenceEqual(
        Packets.MoveItemspaceAck((byte)(deposit?0:2),(ushort)(deposit?BagSlot:CargoSlot),1,
            (byte)(deposit?2:0),(ushort)(deposit?CargoSlot:BagSlot)))&&
        frames.Any(f=>f.Class==0&&f.Op==13&&f.Body.Length>0&&f.Body[0]==0)&&
        frames.Any(f=>f.Class==0&&f.Op==13&&f.Body.Length>0&&f.Body[0]==2)&&
        Bag(after)==remainingBag&&Cargo(after)==remainingCargo&&
        CharStore.GetInventory(after).Count==(remainingBag>0?1:0)&&
        CharStore.GetPersonalCargo(after).Count==(remainingCargo>0?1:0)&&
        CharStore.GetGold(after)==gold&&JsonNode.DeepEquals(OtherState(before),OtherState(after))&&
        store.FindCharacter(after.Id)==after&&Revision()==rev+1;
}
string AckHex((byte Class,ushort Op,byte[] Body)[] frames)=>string.Join(",",frames.Where(f=>f.Class==1&&f.Op==19).Select(f=>Convert.ToHexString(f.Body)));
var first=Durable(1);long rev=Revision();var singleIn=Send(first,true,CargoSlot);var deposited=Durable(1);
Console.WriteLine($"OBS normal deposit ack={AckHex(singleIn)} expiry={Dates(deposited)?.ToJsonString()}");
Check(ActualTransfer(first,deposited,singleIn,rev,true,0,1)&&ExactDates(deposited,CargoKey),
    "actual original single voucher C19 deposit moves exactly one copy and original expiry to personal cargo");
rev=Revision();var singleOut=Send(deposited,false,BagSlot);var returned=Durable(1);
Console.WriteLine($"OBS normal withdraw ack={AckHex(singleOut)} expiry={Dates(returned)?.ToJsonString()}");
Check(ActualTransfer(deposited,returned,singleOut,rev,false,1,0)&&ExactDates(returned,BagSlot),
    "actual original single voucher C19 withdrawal returns exact original deadline, no invented date");
var oldBag=Durable(2);rev=Revision();var splitIn=Send(oldBag,true,CargoSlot);var afterIn=Durable(2);
Console.WriteLine($"OBS old partial deposit ack={AckHex(splitIn)} bag={Bag(afterIn)} cargo={Cargo(afterIn)} expiry={Dates(afterIn)?.ToJsonString()} world={rev}->{Revision()}");
Check(ActualTransfer(oldBag,afterIn,splitIn,rev,true,1,1),
    "actual legacy old two-copy bag partial deposit conserves two original pieces in legal cells with one world commit");
Expect(ExactDates(afterIn,BagSlot,CargoKey),
    "partial deposit retains the same original recorded deadline on remaining bag and moved warehouse copy");
var oldCargo=Durable(3);rev=Revision();var splitOut=Send(oldCargo,false,BagSlot);var afterOut=Durable(3);
Console.WriteLine($"OBS old partial withdrawal ack={AckHex(splitOut)} bag={Bag(afterOut)} cargo={Cargo(afterOut)} expiry={Dates(afterOut)?.ToJsonString()} world={rev}->{Revision()}");
Check(ActualTransfer(oldCargo,afterOut,splitOut,rev,false,1,1),
    "actual legacy old two-copy personal cargo partial withdrawal conserves two original pieces in legal cells with one world commit");
Expect(ExactDates(afterOut,BagSlot,CargoKey),
    "partial withdrawal retains the same original recorded deadline on remaining warehouse and moved bag copy");
ushort badCargo=CharStore.GetCargoCapacity(Durable(9));
foreach(var v in new (int Id,bool Deposit,ushort Target,string Label)[]{
    (4,true,CargoSlot,"locked bag source"),(5,true,CargoSlot,"locked warehouse destination"),
    (6,false,BagSlot,"locked warehouse source"),(7,false,BagSlot,"locked bag destination"),
    (8,false,WrongBag,"illegal equipment destination"),(9,true,badCargo,"unopened warehouse destination")})
{
    var before=Durable(v.Id);var fingerprint=Fingerprint();var frames=Send(before,v.Deposit,v.Target);
    Check(frames.Any(f=>f.Class==1&&f.Op==19&&f.Body.SequenceEqual(Packets.MoveItemspaceFail(2,
        (byte)(v.Deposit?0:2),(byte)(v.Deposit?2:0),(uint)item)))&&
        Fingerprint()==fingerprint&&Durable(v.Id)==before,
        v.Label+" original C19 denial, all durable state and old expiry unchanged");
}
Check(Durable(1)==returned&&Durable(2)==afterIn&&Durable(3)==afterOut&&store.ValidateDb().Ok&&
    !File.Exists(Path.Combine(output,"state","store.json")),"fresh MySQL reread preserves all tested results; no local file fallback");
Console.WriteLine($"Native personal cargo prototype expiry MySQL: {checks} passed; {defects} failed expectations.");
if(defects!=0)throw new InvalidOperationException("FAIL original prototype personal cargo residual deadline contract");
