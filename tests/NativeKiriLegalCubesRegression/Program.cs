using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

int checks=0;
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
const uint Weapon=101040585, Cube=3037;
const int Target=9, Wrong=10, Fixed=367, StartingGold=1000000, Price=354600;
var fixture=new CharRow(1,"synthetic-kiri",0,"强化审",100,0,"{}");
Check(CharStore.FixedCubeSlot(Cube)==Fixed && CharStore.AllowedBagPosition(fixture,Cube,Fixed) &&
    !CharStore.AllowedBagPosition(fixture,Cube,Wrong),"actual original crystal slot367, not equipment slot10");
Check(KiriUpgrade.ClearCube==Cube && KiriUpgrade.Cubes[0]==10 &&
    KiriUpgrade.Price(Weapon,0,false)==Price && PortableReinforcement.Steps[0].WeaponFail==0,
    "actual unchanged +0 first-rank deterministic original payment");
Check(RepairCatalog.MaxDurability((int)Weapon)==48 && EquipmentMetadata.Level(Weapon)==100 &&
    EquipmentMetadata.WornSlot(Weapon)==11,"actual full durability target");
Console.WriteLine($"Native Kiri legal cubes: {checks} pure assertions.");
if(args.Length==0)return;
if(args is not ["--mysql"])throw new InvalidOperationException("Use no argument for pure checks or --mysql for the isolated real C80 regression.");

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
string connection=Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")??
    throw new InvalidOperationException("Explicit disposable CN100_MYSQL_CONNECTION is required.");
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1" || db.Port!=33360 || db.UserID!="cn100_audit" || string.IsNullOrEmpty(db.Password) ||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$"))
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
string output=Path.GetFullPath(Path.Combine("artifacts","native-kiri-legal-cubes-mysql",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();
var log=new FileLog(output);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
Check(store.Backend=="mysql" && store.Counts()==(0,0),"fresh MySQL world");
CharStore Reload()=>new(cfg,log,output);
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
CharRow Set(CharRow row,Action<JsonObject> edit)
{
    var root=JsonNode.Parse(row.StateJson)!.AsObject();
    edit(root);
    return (CharRow?)commit.Invoke(store,[row,root.ToJsonString()])??
        throw new InvalidOperationException("Synthetic fixture save failed.");
}
void Apply(GameSession session,CharRow row)
{
    session.Selected=store.NormalizeAvatarOptions(row)??row;
    session.Roster=store.ListCharacters(row.AccountId);
    session.AcceptedQuests.Clear();
    session.AcceptedQuests.AddRange(CharStore.GetAcceptedQuests(session.Selected));
}
byte[] Frame(byte list,ushort slot,uint weapon,ushort source)
{
    var body=new byte[20];
    body[0]=0; // ordinary method
    body[1]=list;
    BitConverter.GetBytes(slot).CopyTo(body,2);
    BitConverter.GetBytes(weapon).CopyTo(body,4);
    BitConverter.GetBytes(source).CopyTo(body,8);
    BitConverter.GetBytes(ushort.MaxValue).CopyTo(body,10); // no protection
    // display-name size and remaining four protocol bytes are zero
    return body;
}
(byte Class,ushort Op,byte[] Body)[] Send(GameSession s,byte[] body)
{
    var stream=(MemoryStream)s.Stream!;
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-kiri-legal-audit",(ushort)80,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
const string actualAccount="kirilegalqa";
// The deliberately misplaced crystal is a historical save, not a legal new
// write into an active shared pool. Import through the original native-save
// path and verify that this one account retains its old isolated inventory.
var legacy=JsonNode.Parse(CharStore.NewState(0, growType:1))!.AsObject();
legacy["inventory"]=new JsonArray(new JsonArray(Wrong,Cube,100));
var imported=new CharRow(1,actualAccount,0,"强化审",1,0,legacy.ToJsonString());
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=new[]{new AccountRow(actualAccount,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-kiri-legal-only"))},
    Characters=new[]{imported},NextCharId=2
}));
var row=store.FindCharacter(1)??throw new InvalidOperationException("Synthetic legacy import failed.");
using(var sql=new MySqlConnection(connection))
{
    sql.Open();using var cmd=new MySqlCommand("SELECT globals_json FROM cn100_world WHERE singleton=1",sql);
    var global=JsonNode.Parse((string)cmd.ExecuteScalar()!)!;
    Check(store.Counts()==(1,1)&&row.StateJson==imported.StateJson&&
        CharStore.GetInventory(row).Any(i=>i.Slot==Wrong&&i.ItemId==Cube&&i.Count==100)&&
        global["AccountFixedMaterialBlocks"]?[actualAccount]?.GetValue<string>()?.Contains("misplaced") == true&&
        global["AccountFixedMaterials"]?[actualAccount]==null,
        "supported legacy import preserves malformed fixture in isolated blocked account");
}
row=store.SetLevel(actualAccount,row.Id,100)!;
row=store.SetTutorialFinished(actualAccount,row.Id)!;
var s=new GameSession{Authed=true,Account=actualAccount,Selected=row,Roster=store.ListCharacters(actualAccount),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=39,Area=0,X=2701,Y=156,
    Stream=new MemoryStream(),GamePort=10019};
Apply(s,row);
if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("Synthetic session registration failed.");
long At(CharRow value,int slot)=>CharStore.GetInventory(value)
    .Where(i=>i.Slot==slot&&i.ItemId==Cube).Sum(i=>i.Count);
CharRow Reset(int wrong,int normal)
{
    Apply(s,Set(s.Selected!,r=>{
        var bag=new JsonArray(new JsonArray(Target,Weapon,1));
        if(wrong>0)bag.Add(new JsonArray(Wrong,Cube,wrong));
        if(normal>0)bag.Add(new JsonArray(Fixed,Cube,normal));
        r["inventory"]=bag;
        r["equipment"]=new JsonArray();
        r["completed_quests"]=new JsonArray(3156);
        r["gold"]=StartingGold;
        r["durability"]=new JsonObject{[Target.ToString()]=48};
        r.Remove("equipment_craft");
    }));
    var saved=Reload().FindCharacter(row.Id)!;
    Check(saved==s.Selected&&At(saved,Wrong)==wrong&&At(saved,Fixed)==normal,
        $"actual durable fixture misplaced{wrong} legal{normal}");
    return saved;
}
void Reject(int wrong,int normal,ushort source,string label)
{
    var before=Reset(wrong,normal);
    long rev=Revision();
    var frames=Send(s,Frame(0,Target,Weapon,source));
    Check(frames.Any(x=>x.Class==1&&x.Op==80&&x.Body.SequenceEqual(Packets.Fail(19))) &&
        Reload().FindCharacter(row.Id)==before && Revision()==rev && s.Selected==before,
        label+" real C80 denial, all durable state unchanged");
}
void Accept(int wrong,int normal,ushort source,string label)
{
    Reset(wrong,normal);
    long rev=Revision();
    var frames=Send(s,Frame(0,Target,Weapon,source));
    var after=Reload().FindCharacter(row.Id)!;
    var ack=new List<byte>{1,0};
    Wire.PutU16(ack,source);
    Wire.PutU32(ack,source==ushort.MaxValue?0u:(uint)(normal-10));
    Wire.PutU16(ack,ushort.MaxValue);
    ack.AddRange(new byte[]{0,0,0,1,0});
    Wire.PutU16(ack,Target);
    Wire.PutU16(ack,ushort.MaxValue);
    Wire.PutU16(ack,ushort.MaxValue);
    Wire.PutU32(ack,0);ack.AddRange(new byte[2]);
    Check(frames.Any(x=>x.Class==1&&x.Op==80&&x.Body.SequenceEqual(ack)) &&
        CharStore.GetCraftState(after).GetValueOrDefault(Target) is {Item:Weapon,Upgrade:1} &&
        At(after,Wrong)==wrong&&At(after,Fixed)==normal-10 &&
        CharStore.GetGold(after)==StartingGold-Price &&
        CharStore.GetDurabilityFor(after,(int)Weapon,Target)==48 &&
        Reload().FindCharacter(row.Id)==s.Selected && Revision()==rev+1,
        label+" actual original ACK, valid stack only, exact payment and one revision");
}
try
{
    Reject(100,0,Wrong,"explicit misplaced source");
    Reject(100,0,ushort.MaxValue,"automatic only misplaced source");
    Reject(100,9,ushort.MaxValue,"automatic insufficient legal source");
    Reject(100,100,Wrong,"explicit misplaced even with sufficient legal stock");
    Accept(100,100,ushort.MaxValue,"automatic mixed source");
    Accept(100,100,Fixed,"explicit legal mixed source");
    Accept(0,100,Fixed,"old legal source unchanged"); // clear only synthetic misplaced fixture
}
finally{online.TryRemove(row.Id,out _);s.Stream!.Dispose();}
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "real MySQL-only world validates");
Console.WriteLine($"Native Kiri legal cubes pure + real C80/MySQL: {checks} assertions passed (no original client/listener).");
