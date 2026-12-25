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
string output=Path.GetFullPath(Path.Combine("artifacts","native-extractor-position-audit",db.Database));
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


const long gear=400180181,tool=2600482,product=3227;
const int GearSlot=9,WrongToolSlot=10;
const string normal="extractnormalqa",wrong="extractwrongqa",locked="extractlockedqa";
CharRow Old(int id,string account,bool misplaced)
{
    var root=JsonNode.Parse(CharStore.NewState(0,63,1))!.AsObject();
    root["tutorial_finished"]=true;root["gold"]=1000;
    root["equipment"]=new JsonArray();
    root["inventory"]=misplaced?new JsonArray(new JsonArray(GearSlot,gear,1),new JsonArray(WrongToolSlot,tool,1)):
        new JsonArray(new JsonArray(GearSlot,gear,1));
    root["expert_job"]=new JsonObject{["id"]=1,["level"]=1,["exp"]=0,["machine_level"]=1,
        ["durability"]=300,["giveups"]=0,["recipes"]=new JsonArray(10015129)};
    return new CharRow(id,account,0,"提取审"+id,63,0,root.ToJsonString());
}
var rows=new[]{Old(1,normal,false),Old(2,wrong,true),Old(3,locked,false)};
Check(EquipmentMetadata.Rarity(gear)==0&&EquipmentMetadata.Level(gear)==1&&EquipmentMetadata.WornSlot(gear)==12&&
    CharStore.CategoryRange(gear)==(9,64)&&ExpertJobs.IsTool(tool)&&ExpertJobs.CanExtract(rows[0],tool)&&
    !CharStore.AllowedBagPosition(rows[1],tool,WrongToolSlot),
    "source-exact native white equipment, first-rank enchanter extractor and genuinely illegal tool position");
var sourceResult=ExpertJobs.Recover(gear,tool,0);
Check(sourceResult.Product==product&&sourceResult.Count>0&&sourceResult.Exp is >=0 and <=1,
    "actual production extraction formula provides original magic material and random 0–1 experience");
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=new[]{normal,wrong,locked}.Select(a=>new AccountRow(a,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-extractor-position-"+a))).ToArray(),
    Characters=rows,NextCharId=4
}));
CharStore Reload()=>new(cfg,log,output);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
long At(CharRow row,int slot,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item&&i.Slot==slot).Sum(i=>i.Count);
int JobValue(CharRow row,string key)=>ExpertJobs.State(row)![key]!.GetValue<int>();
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
Check(store.Counts()==(3,3)&&At(Durable(2),WrongToolSlot,tool)==1&&
    Durable(2).StateJson==rows[1].StateJson&&store.ValidateDb().Ok,
    "supported original native legacy import persists the incorrect ordinary tool position exactly");
var legal=store.AddInventoryItem(normal,1,tool,1);var forLock=store.AddInventoryItem(locked,3,tool,1);
Check(legal.Row!=null&&forLock.Row!=null&&legal.Slot==forLock.Slot&&legal.Slot!=WrongToolSlot&&
    legal.Slot!=GearSlot&&CharStore.AllowedBagPosition(Durable(1),tool,legal.Slot)&&
    CharStore.AllowedBagPosition(Durable(3),tool,forLock.Slot)&&At(Durable(1),legal.Slot,tool)==1&&
    At(Durable(3),forLock.Slot,tool)==1&&ExpertJobs.CanExtract(Durable(1),tool),
    "actual native item grant places both tools into their legitimate original bag position");
Console.WriteLine($"OBS current extractor category={CharStore.CategoryRange(tool)} legalSlot={legal.Slot} wrongSlot={WrongToolSlot} product={sourceResult.Product}/{sourceResult.Count}");
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
var lockRow=store.FindCharacter(3)!;var lockState=JsonNode.Parse(lockRow.StateJson)!.AsObject();
lockState["inventory_locks"]=new JsonObject{[forLock.Slot.ToString()]=true};
Check(commit.Invoke(store,[lockRow,lockState.ToJsonString()])!=null&&CharStore.LockedInBag(Durable(3),forLock.Slot),
    "ordinary synthetic explicit tool lock persists through original character save");
var game=new GameServer(cfg,store,log);var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
using var memoryA=new MemoryStream();using var memoryB=new MemoryStream();using var memoryC=new MemoryStream();
GameSession Session(string account,MemoryStream mem)=>new(){Authed=true,Account=account,Roster=store.ListCharacters(account),
    Phase="Roster",Stream=mem,GamePort=10019};
var a=Session(normal,memoryA);var b=Session(wrong,memoryB);var c=Session(locked,memoryC);
List<Frame> Send(GameSession session,ushort op,byte[] body)
{
    var stream=(MemoryStream)session.Stream!;stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,session,"synthetic-extractor-position",op,body])!).GetAwaiter().GetResult();
    stream.Position=0;var result=new List<Frame>();
    while(stream.Position<stream.Length)
    {
        var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        result.Add(new(raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return result;
}
bool Ack(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==1);
void Enter(GameSession session,int id,int toolSlot)
{
    Check(Ack(Send(session,4,[0,0]),4)&&session.Selected?.Id==id&&session.Phase=="Town",
        "actual native C4 synthetic role "+id);
    // Existing server C26 NPC11 fixture uses the actual C36 native format
    // and area40/1. This is a server-side request test, not a client trajectory.
    var area=new byte[10];BitConverter.GetBytes(40u).CopyTo(area,0);area[4]=1;
    BitConverter.GetBytes(checked((ushort)session.X)).CopyTo(area,5);
    BitConverter.GetBytes(checked((ushort)session.Y)).CopyTo(area,7);area[9]=session.Dir;
    Send(session,36,area);
    Check(session.Town==40&&session.Area==1&&session.Phase=="Town"&&
        At(Durable(id),GearSlot,gear)==1&&At(Durable(id),toolSlot,tool)==1&&
        ExpertJobs.CanExtract(Durable(id),tool)&&JobValue(Durable(id),"level")==1,
        "actual native NPC11 room and real persisted equipment/tool/profession for role "+id);
}
byte[] Frame26(int sourceSlot)
{
    var body=new byte[10];BitConverter.GetBytes((ushort)sourceSlot).CopyTo(body,1);
    BitConverter.GetBytes(11u).CopyTo(body,3);body[7]=1;
    BitConverter.GetBytes((ushort)GearSlot).CopyTo(body,8);return body;
}
bool Denied(List<Frame> frames)=>frames.Any(f=>f.Class==1&&f.Op==26&&f.Body.SequenceEqual(Packets.Fail(20)));
Enter(a,1,legal.Slot);
var before=Durable(1);long rev=Revision();
var frames=Send(a,26,Frame26(legal.Slot));var after=Durable(1);
var receipt=frames.Single(f=>f.Class==1&&f.Op==26).Body;
Console.WriteLine($"OBS legal C26 ack={Convert.ToHexString(receipt)} gear={Held(before,gear)}->{Held(after,gear)} product={Held(before,product)}->{Held(after,product)}");
Check(Ack(frames,26)&&receipt.Length==18&&receipt[1]==1&&BitConverter.ToUInt16(receipt,2)==GearSlot&&receipt[4]==0&&
    BitConverter.ToUInt16(receipt,5)==legal.Slot&&receipt[7]==1&&BitConverter.ToUInt32(receipt,10)==product&&
    BitConverter.ToUInt32(receipt,14)==sourceResult.Count&&
    CharStore.AllowedBagPosition(after,product,BitConverter.ToUInt16(receipt,8))&&
    Held(after,gear)==0&&At(after,legal.Slot,tool)==1&&Held(after,product)==Held(before,product)+sourceResult.Count&&
    JobValue(after,"id")==JobValue(before,"id")&&JobValue(after,"level")==JobValue(before,"level")&&
    JobValue(after,"exp")-JobValue(before,"exp") is >=0 and <=1&&
    JobValue(after,"durability")==JobValue(before,"durability")&&CharStore.GetGold(after)==CharStore.GetGold(before)&&
    Revision()>rev&&frames.Any(f=>f.Class==0&&f.Op==13)&&after==a.Selected,
    "actual legal C26 original receipt, exact product, preserved tool/fee/durability and valid original experience");
Enter(c,3,forLock.Slot);var lockedBefore=Fingerprint();
var lockedResult=Send(c,26,Frame26(forLock.Slot));
Check(Denied(lockedResult)&&Fingerprint()==lockedBefore&&Held(Durable(3),gear)==1&&
    At(Durable(3),forLock.Slot,tool)==1&&CharStore.LockedInBag(Durable(3),forLock.Slot),
    "original locked legal extractor denies atomically, all durable rows/documents unchanged");
Enter(b,2,WrongToolSlot);
Check(!CharStore.AllowedBagPosition(b.Selected!,tool,WrongToolSlot),
    "actual selected old wrong tool is still in a position forbidden by original bag rules");
string wrongBefore=Fingerprint();var wrongRow=Durable(2);long wrongRev=Revision();
var wrongResult=Send(b,26,Frame26(WrongToolSlot));var wrongAfter=Durable(2);
Console.WriteLine($"OBS old wrong C26 ack="+string.Join(",",wrongResult.Where(f=>f.Class==1&&f.Op==26).Select(f=>Convert.ToHexString(f.Body)))+
    $" gear={Held(wrongRow,gear)}->{Held(wrongAfter,gear)} product={Held(wrongRow,product)}->{Held(wrongAfter,product)} world={wrongRev}->{Revision()}");
Check(Denied(wrongResult)&&Fingerprint()==wrongBefore&&wrongAfter==wrongRow&&
    At(wrongAfter,WrongToolSlot,tool)==1&&Held(wrongAfter,gear)==1&&a.Selected==after,
    "wrong original extractor bag position must refuse without consuming equipment or changing any durable state");
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"real isolated MySQL validates, no file fallback");
Console.WriteLine($"Native extractor position MySQL: {checks} actual assertions.");
internal sealed record Frame(byte Class,ushort Op,byte[] Body);
