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
string output=Path.GetFullPath(Path.Combine("artifacts","native-cargo-tool-position-audit",db.Database));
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


const long tool=110;
const long parentBox=490710286;
const int wrongSlot=9;
const string legal="silvertoollegalqa",locked="silvertoollockqa",wrong="silvertoolwrongqa";
CharRow Old(int id,string account,bool misplaced)
{
    var root=JsonNode.Parse(CharStore.NewState(0,1,0))!.AsObject();
    root["tutorial_finished"]=true;root["gold"]=1000;
    root["inventory"]=misplaced?new JsonArray(new JsonArray(wrongSlot,tool,1)):new JsonArray();
    return new CharRow(id,account,0,"金库工具审"+id,1,0,root.ToJsonString());
}
var rows=new[]{Old(1,legal,false),Old(2,locked,false),Old(3,wrong,true)};
Check(GiftCatalog.Contains(parentBox)&&PassItems.CargoTool(parentBox)==tool&&PassItems.CargoStage(tool)==2&&
    CharStore.GetCargoCapacity(rows[0])==8&&!CharStore.AllowedBagPosition(rows[2],tool,wrongSlot),
    "source-exact native silver cargo tool110 from original 490710286, stage2 and genuinely invalid gear cell");
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=rows.Select(r=>new AccountRow(r.AccountId,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-native-cargo-tool-"+r.Id))).ToArray(),
    Characters=rows,NextCharId=4
}));
CharStore Reload()=>new(cfg,log,output);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
long Held(CharRow row)=>CharStore.GetInventory(row).Where(i=>i.ItemId==tool).Sum(i=>i.Count);
long At(CharRow row,int slot)=>CharStore.GetInventory(row).Where(i=>i.ItemId==tool&&i.Slot==slot).Sum(i=>i.Count);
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
Check(store.Counts()==(3,3)&&At(Durable(3),wrongSlot)==1&&
    Durable(3).StateJson==rows[2].StateJson&&store.ValidateDb().Ok,
    "supported old native import preserves the wrong original physical tool cell exactly");
var first=store.AddInventoryItem(legal,1,tool,1);var second=store.AddInventoryItem(locked,2,tool,1);
Check(first.Row!=null&&second.Row!=null&&first.Slot==second.Slot&&first.Slot!=wrongSlot&&
    CharStore.AllowedBagPosition(Durable(1),tool,first.Slot)&&CharStore.AllowedBagPosition(Durable(2),tool,second.Slot)&&
    At(Durable(1),first.Slot)==1&&At(Durable(2),second.Slot)==1,
    "actual native inventory grant places each known original silver tool in a legitimate current bag cell");
Console.WriteLine($"OBS silver tool110 category={CharStore.CategoryRange(tool)} legalSlot={first.Slot} wrongSlot={wrongSlot} catalogContainsStandalone={GiftCatalog.Contains(tool)}");
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
var lockedRow=store.FindCharacter(2)!;var state=JsonNode.Parse(lockedRow.StateJson)!.AsObject();
state["inventory_locks"]=new JsonObject{[second.Slot.ToString()]=true};
Check(commit.Invoke(store,[lockedRow,state.ToJsonString()])!=null&&CharStore.LockedInBag(Durable(2),second.Slot),
    "original native persistence retains explicit lock on the actual legal tool");
var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
(byte Class,ushort Op,byte[] Body)[] Send(CharRow row,int slot)
{
    using var memory=new MemoryStream();
    var player=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Roster=store.ListCharacters(row.AccountId),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,Stream=memory,GamePort=10019};
    if(!online.TryAdd(row.Id,player))throw new InvalidOperationException("synthetic ordinary cargo tool fixture");
    try
    {
        // Existing original C44 standard stackable format: U16 slot,
        // list0, instance, actual template code and four trailing bytes.
        var body=new byte[15];BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(0),(ushort)slot);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(7),(uint)tool);
        ((Task)dispatch.Invoke(game,[memory,player,"synthetic-native-cargo-tool",(ushort)44,body,null,null])!).GetAwaiter().GetResult();
        memory.Position=0;var result=new List<(byte,ushort,byte[])>();
        while(memory.Position<memory.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
            result.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
        }
        return result.ToArray();
    }
    finally{online.TryRemove(row.Id,out _);}
}
string AckHex((byte Class,ushort Op,byte[] Body)[] frames)=>string.Join(",",frames.Where(f=>f.Class==1&&f.Op==44).Select(f=>Convert.ToHexString(f.Body)));
// Actual rejected C44 trace reports a 12-byte body. Verify the compact error or its exact zero-padded form; report the complete observed bytes.
byte[] expectedFail=Packets.Fail(20);
bool Denied((byte Class,ushort Op,byte[] Body)[] frames)=>frames.Count(f=>f.Class==1&&f.Op==44)==1&&
    frames.Any(f=>f.Class==1&&f.Op==44&&(f.Body.SequenceEqual(expectedFail)||
    f.Body.Length==12&&f.Body.AsSpan(0,expectedFail.Length).SequenceEqual(expectedFail)&&
    f.Body.Skip(expectedFail.Length).All(v=>v==0)));
var failed=new List<string>();
void ObserveDenial(string label,(byte Class,ushort Op,byte[] Body)[] frames,bool unchanged,bool roleUnchanged)
{
    bool denied=Denied(frames);
    Console.WriteLine($"OBS {label} C44 ack={AckHex(frames)} denied={denied} databaseSame={unchanged} roleSame={roleUnchanged}");
    if(denied&&unchanged&&roleUnchanged){checks++;Console.WriteLine("PASS "+label);}
    else{failed.Add(label);Console.WriteLine("FAIL "+label);}
}
var before=Durable(1);var separateAccountCargo=store.AccountCargoSnapshot(legal);long rev=Revision();var frames=Send(before,first.Slot);var after=Durable(1);
var ack=new List<byte>{1};Wire.PutU16(ack,(ushort)first.Slot);ack.Add(0);Wire.PutU32(ack,0);Wire.PutU32(ack,(uint)tool);
Console.WriteLine($"OBS legal C44 ack={AckHex(frames)} capacity={CharStore.GetCargoCapacity(before)}->{CharStore.GetCargoCapacity(after)} tool={Held(before)}->{Held(after)} world={rev}->{Revision()}");
Check(frames.Any(f=>f.Class==1&&f.Op==44&&f.Body.SequenceEqual(ack))&&
    frames.Any(f=>f.Class==0&&f.Op==66&&f.Body.SequenceEqual(Packets.CargoExpanded66(40)))&&
    frames.Any(f=>f.Class==0&&f.Op==14&&f.Body.SequenceEqual(Packets.UpdateItem14(first.Slot,uint.MaxValue,0)))&&
    Held(after)==0&&CharStore.GetCargoCapacity(after)==40&&
    CharStore.GetGold(after)==CharStore.GetGold(before)&&CharStore.GetExp(after)==CharStore.GetExp(before)&&
    CharStore.GetEquipment(after).SequenceEqual(CharStore.GetEquipment(before))&&
    CharStore.GetPersonalCargo(after).SequenceEqual(CharStore.GetPersonalCargo(before))&&
    JsonNode.DeepEquals(separateAccountCargo,Reload().AccountCargoSnapshot(legal))&&
    Revision()==rev+1&&store.FindCharacter(1)==after,
    "actual legal original C44 tool consumption once, real silver 40-slot personal warehouse, exact ACK/N66/N14 and one commit");
var extra=store.AddInventoryItem(legal,1,tool,1);
Check(extra.Row!=null&&CharStore.GetCargoCapacity(Durable(1))==40&&At(Durable(1),extra.Slot)==1,
    "actual extra legal silver warehouse tool retained at current original capacity");
var atLimit=Durable(1);string noExpand=Fingerprint();var limitFrames=Send(atLimit,extra.Slot);
ObserveDenial("original already-40-slot warehouse cannot consume a second silver tool or mutate any ledger",
    limitFrames,Fingerprint()==noExpand,Durable(1)==atLimit);
var lockBefore=Durable(2);string lockFingerprint=Fingerprint();var lockFrames=Send(lockBefore,second.Slot);
ObserveDenial("actual locked original tool refusal preserves all durable data",
    lockFrames,Fingerprint()==lockFingerprint,Durable(2)==lockBefore&&CharStore.LockedInBag(Durable(2),second.Slot));
var invalid=Durable(3);
Check(!CharStore.AllowedBagPosition(invalid,tool,wrongSlot)&&At(invalid,wrongSlot)==1&&CharStore.GetCargoCapacity(invalid)==8,
    "actual old saved standalone tool is still in the original forbidden gear cell");
string invalidFingerprint=Fingerprint();long invalidRev=Revision();var invalidFrames=Send(invalid,wrongSlot);var invalidAfter=Durable(3);
Console.WriteLine($"OBS old wrong C44 ack={AckHex(invalidFrames)} capacity={CharStore.GetCargoCapacity(invalid)}->{CharStore.GetCargoCapacity(invalidAfter)} tool={Held(invalid)}->{Held(invalidAfter)} world={invalidRev}->{Revision()}");
ObserveDenial("wrong original cargo tool bag position must refuse without consuming tool or changing warehouse or any durable data",
    invalidFrames,Fingerprint()==invalidFingerprint,invalidAfter==invalid&&
    At(invalidAfter,wrongSlot)==1&&CharStore.GetCargoCapacity(invalidAfter)==8);
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"fresh dedicated MySQL validates, no file fallback");
if(failed.Count!=0)throw new InvalidOperationException("Failed cargo-tool cases: "+string.Join("; ",failed));
Console.WriteLine($"Native silver cargo tool position MySQL: {checks} actual assertions.");
