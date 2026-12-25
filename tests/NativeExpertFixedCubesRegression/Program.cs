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
const int Recipe=2600141, Wrong=10, Fixed=363;
const uint Cube=3033, Material=2610030, Product=2610034;
const int StartingGold=1000;
var fixture=new CharRow(1,"synthetic-expert",0,"生产审",63,0,"{}");
Check(CharStore.FixedCubeSlot(Cube)==Fixed && CharStore.AllowedBagPosition(fixture,Cube,Fixed) &&
    !CharStore.AllowedBagPosition(fixture,Cube,Wrong),"actual original fixed crystal slot363, not equipment slot10");
Check(CharStore.CategoryRange(Material).Start==233 && CharStore.CategoryRange(Product).Start==233,
    "actual native profession material categories");
var recipeMethod=typeof(CharStore).Assembly.GetType("FreshRoot.ExpertJobs",true)!
    .GetMethod("FormulaFor",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)!;
object?[] argsForRecipe=[Recipe,null];
bool found=(bool)recipeMethod.Invoke(null,argsForRecipe)!;
var formula=argsForRecipe[1]!;
var ft=formula.GetType();
Check(found && Convert.ToInt32(ft.GetProperty("Job")!.GetValue(formula))==1 &&
    Convert.ToInt32(ft.GetProperty("Rank")!.GetValue(formula))==1 &&
    Convert.ToInt32(ft.GetProperty("Product")!.GetValue(formula))==Product &&
    Convert.ToInt32(ft.GetProperty("Count")!.GetValue(formula))==1 &&
    ((int[])ft.GetProperty("Inputs")!.GetValue(formula)!).SequenceEqual(new[]{3033,10,2610030,1}),
    "actual native rank1 enchanter recipe 2600141");
Console.WriteLine($"Native expert fixed cubes: {checks} pure assertions.");
if(args.Length==0)return;
if(args is not ["--mysql"])throw new InvalidOperationException("Use no argument for pure checks or --mysql for the isolated real C238 regression.");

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
string output=Path.GetFullPath(Path.Combine("artifacts","native-expert-fixed-cubes-mysql",db.Database));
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
byte[] Frame(ushort quantity)
{
    var body=new byte[8];
    BitConverter.GetBytes(Recipe).CopyTo(body,0);
    BitConverter.GetBytes(quantity).CopyTo(body,4);
    BitConverter.GetBytes(ushort.MaxValue).CopyTo(body,6);
    return body;
}
(byte Class,ushort Op,byte[] Body)[] Send(GameSession s,byte[] body)
{
    var stream=(MemoryStream)s.Stream!;
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-expert-fixed-audit",(ushort)238,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
const string account="expertfixedqa";
// The deliberately misplaced crystal is a historical save, not a legal new
// write into an active shared pool. Import through the original native-save
// path and verify that this one account retains its old isolated inventory.
var legacy=JsonNode.Parse(CharStore.NewState(0, growType:1))!.AsObject();
legacy["inventory"]=new JsonArray(new JsonArray(Wrong,Cube,100));
var imported=new CharRow(1,account,0,"生产审",1,0,legacy.ToJsonString());
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=new[]{new AccountRow(account,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-expert-fixed-only"))},
    Characters=new[]{imported},NextCharId=2
}));
var row=store.FindCharacter(1)??throw new InvalidOperationException("Synthetic legacy import failed.");
using(var sql=new MySqlConnection(connection))
{
    sql.Open();using var cmd=new MySqlCommand("SELECT globals_json FROM cn100_world WHERE singleton=1",sql);
    var global=JsonNode.Parse((string)cmd.ExecuteScalar()!)!;
    Check(store.Counts()==(1,1)&&row.StateJson==imported.StateJson&&
        CharStore.GetInventory(row).Any(i=>i.Slot==Wrong&&i.ItemId==Cube&&i.Count==100)&&
        global["AccountFixedMaterialBlocks"]?[account]?.GetValue<string>()?.Contains("misplaced") == true&&
        global["AccountFixedMaterials"]?[account]==null,
        "supported legacy import preserves malformed fixture in isolated blocked account");
}
row=store.SetLevel(account,row.Id,63)!;
row=store.SetTutorialFinished(account,row.Id)!;
var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,
    Stream=new MemoryStream(),GamePort=10019};
Apply(s,row);
if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("Synthetic session registration failed.");
long At(CharRow value,int slot,uint item)=>CharStore.GetInventory(value)
    .Where(i=>i.Slot==slot&&i.ItemId==item).Sum(i=>i.Count);
int ExpertValue(CharRow value,string name)=>JsonNode.Parse(value.StateJson)!["expert_job"]![name]!.GetValue<int>();
CharRow Reset(int wrong,int normal)
{
    Apply(s,Set(s.Selected!,r=>{
        var bag=new JsonArray(new JsonArray(233,Material,3),new JsonArray(234,Product,7));
        if(wrong>0)bag.Add(new JsonArray(Wrong,Cube,wrong));
        if(normal>0)bag.Add(new JsonArray(Fixed,Cube,normal));
        r["inventory"]=bag;
        r["equipment"]=new JsonArray();
        r["gold"]=StartingGold;
        r["durability"]=new JsonObject();
        r.Remove("equipment_craft");
        r["expert_job"]=new JsonObject{
            ["id"]=1,["level"]=1,["exp"]=0,["machine_level"]=1,["durability"]=300,
            ["giveups"]=0,["recipes"]=new JsonArray(Recipe,10015129)
        };
    }));
    var saved=Reload().FindCharacter(row.Id)!;
    Check(saved==s.Selected&&At(saved,Wrong,Cube)==wrong&&At(saved,Fixed,Cube)==normal &&
        At(saved,233,Material)==3&&At(saved,234,Product)==7&&ExpertValue(saved,"level")==1,
        $"actual durable native recipe fixture misplaced{wrong} legal{normal}");
    return saved;
}
void Reject(int wrong,int normal,string label)
{
    var before=Reset(wrong,normal);
    long rev=Revision();
    var frames=Send(s,Frame(1));
    Check(frames.Any(x=>x.Class==1&&x.Op==238&&x.Body.SequenceEqual(Packets.Fail(20))) &&
        Reload().FindCharacter(row.Id)==before&&Revision()==rev&&s.Selected==before,
        label+" real C238 denial, all durable state unchanged");
}
void Accept(int wrong,int normal,string label)
{
    var before=Reset(wrong,normal);
    long rev=Revision();
    var frames=Send(s,Frame(1));
    var after=Reload().FindCharacter(row.Id)!;
    int gain=ExpertValue(after,"exp")-ExpertValue(before,"exp");
    var ack=new List<byte>{1,1};
    Wire.PutU32(ack,Product);Wire.PutU32(ack,1);Wire.PutU32(ack,1);Wire.PutU32(ack,0);
    // Original enchanter rank1 craft awards 0 or 1 experience. Observe
    // the actual saved result instead of forcing the random generator.
    if(gain is <0 or >1)throw new InvalidOperationException("Unexpected original experience gain "+gain);
    ack.Add((byte)gain);
    Check(frames.Any(x=>x.Class==1&&x.Op==238&&x.Body.SequenceEqual(ack.ToArray())) &&
        after==s.Selected&&At(after,Wrong,Cube)==wrong&&At(after,Fixed,Cube)==normal-10 &&
        At(after,233,Material)==2&&At(after,234,Product)==8 &&
        ExpertValue(after,"level")==1&&ExpertValue(after,"id")==1&&
        ExpertValue(after,"durability")==ExpertValue(before,"durability")&&
        CharStore.GetGold(after)==StartingGold&&Revision()==rev+1,
        label+" real C238 original ACK, product, experience, fixed valid crystal and one revision");
}
try
{
    Reject(100,0,"only misplaced fixed input");
    Reject(100,9,"insufficient legitimate fixed input");
    Accept(100,100,"mixed stock preserves all misplaced crystals");
    Accept(0,100,"old normal fixed source unchanged"); // clear only synthetic misplaced fixture
}
finally{online.TryRemove(row.Id,out _);s.Stream!.Dispose();}
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "real MySQL-only world validates");
Console.WriteLine($"Native expert fixed crystals pure + real C238/MySQL: {checks} assertions passed (no original client/listener).");
