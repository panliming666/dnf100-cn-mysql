using System.Reflection;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

if(args is not ["--mysql"])throw new InvalidOperationException("Use --mysql with isolated temporary MySQL only.");
int checks=0;
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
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
    using var emptySchema=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(emptySchema.ExecuteScalar())!=0)
        throw new InvalidOperationException("Audit schema must be freshly created and empty.");
}
string output=Path.GetFullPath(Path.Combine("artifacts","native-account-cargo-period-mysql",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();var log=new FileLog(output);CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
CharStore Reload()=>new(cfg,log,output);
Check(store.Backend=="mysql"&&store.Counts()==(0,0)&&cfg.RosterSlots>=6,
    "fresh isolated native MySQL world with normal roster capacity");

var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
async Task<(byte Class,ushort Op,byte[] Body)[]> Send(GameSession s,byte[] body,ushort op)
{
    var memory=(MemoryStream)s.Stream!;
    memory.SetLength(0);memory.Position=0;
    await ((Task)dispatch.Invoke(game,[memory,s,"synthetic-account-cargo-period",op,body])!);
    memory.Position=0;
    var frames=new List<(byte Class,ushort Op,byte[] Body)>();
    while(memory.Position<memory.Length)
    {
        var raw=await Wire.ReadServerFrameAsync(memory,CancellationToken.None);
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}




const string account="cargo_period_fixture";
const string Week="monday_shop_cargo_week",Month="cash_item_cargo_month";
const string BagWeek="monday_shop_inventory_week",BagMonth="cash_item_inventory_month";
const long weekly=490710156,monthly=490710134,personalWeek=490710157,personalMonth=490710136;
var failures=new List<string>();
void Expect(bool actual,string label)
{
    if(!actual){failures.Add(label);Console.WriteLine("FAIL "+label);}
    else {checks++;Console.WriteLine("PASS "+label);}
}
Check(store.CreateAccount(account,"synthetic-account-cargo-period-only"),"actual new disposable account");
var first=store.CreateCharacter(account,"周期甲",0,0,1)??throw new InvalidOperationException("seed A");
var second=store.CreateCharacter(account,"周期乙",0,1,1)??throw new InvalidOperationException("seed B");
first=store.SetLevel(account,first.Id,60)!;second=store.SetLevel(account,second.Id,60)!;
first=store.SetGold(account,first.Id,10000000)!;first=store.SetCera(account,first.Id,100000)!;
using var streamA=new MemoryStream();using var streamB=new MemoryStream();
GameSession Session(int id,MemoryStream memory)=>new(){Authed=true,Account=account,Selected=store.FindCharacter(id),
    Roster=store.ListCharacters(account),Stream=memory,Phase="Town",Town=38,Area=1,GamePort=10019};
var a=Session(first.Id,streamA);var b=Session(second.Id,streamB);
Check(online.TryAdd(first.Id,a)&&online.TryAdd(second.Id,b),"two legitimate synthetic roles in current town");
void Refresh(GameSession s){s.Selected=store.FindCharacter(s.Selected!.Id);s.Roster=store.ListCharacters(account);}
Check(AccountCargoPolicy.Binding(weekly)=="[account]"&&AccountCargoPolicy.Binding(monthly)=="[account]"&&
    AccountCargoPolicy.Binding(personalWeek)=="[account]"&&AccountCargoPolicy.Binding(personalMonth)=="[account]"&&
    AccountCargoPolicy.Allows(weekly,false)&&AccountCargoPolicy.Allows(monthly,false)&&
    CharStore.MondayCashItem(weekly)&&CharStore.MonthlyCashItem(monthly)&&
    CashShopCatalog.Offers[106051].Item==weekly&&CashShopCatalog.Offers[106043].Item==monthly&&
    CashShopCatalog.Offers[106052].Item==personalWeek&&CashShopCatalog.Offers[106045].Item==personalMonth,
    "same-version actual account-bound weekly/monthly templates and original sale IDs");
bool Ack((byte Class,ushort Op,byte[] Body)[] frames,ushort op)=>
    frames.Any(x=>x.Class==1&&x.Op==op&&x.Body.Length>0&&x.Body[0]==1);
byte[] Cart(params uint[] products)
{
    var body=new byte[4+15*products.Length];body[2]=(byte)products.Length;
    for(int i=0;i<products.Length;i++)BitConverter.GetBytes(products[i]).CopyTo(body,7+15*i);
    return body;
}
byte[] Move(byte source,ushort slot,long id,uint count,byte destination,ushort target)
{
    var bytes=new byte[28];bytes[0]=source;
    BitConverter.GetBytes(slot).CopyTo(bytes,1);BitConverter.GetBytes(checked((uint)id)).CopyTo(bytes,3);
    BitConverter.GetBytes(count).CopyTo(bytes,7);
    bytes[11]=destination;BitConverter.GetBytes(target).CopyTo(bytes,12);
    return bytes;
}
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(x=>x.ItemId==item).Sum(x=>x.Count);
ushort Slot(CharRow row,long item)=>checked((ushort)CharStore.GetInventory(row).Single(x=>x.ItemId==item).Slot);
JsonObject State(CharRow row)=>JsonNode.Parse(row.StateJson)!.AsObject();
string? Stamp(JsonObject obj,string key)=>obj[key]?.GetValue<string>();
string? StampRole(CharRow row,string key)=>Stamp(State(row),key);
JsonObject RawCargo()
{
    using var conn=new MySqlConnection(connection);conn.Open();
    using var cmd=new MySqlCommand("SELECT globals_json FROM cn100_world WHERE singleton=1",conn);
    using var doc=JsonDocument.Parse((string)cmd.ExecuteScalar()!);
    string raw=doc.RootElement.GetProperty("AccountCargoItems").GetProperty(account).GetString()!;
    return JsonNode.Parse(raw)!.AsObject();
}
long Revision()
{
    using var conn=new MySqlConnection(connection);conn.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",conn);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
var create=await Send(a,[],305);Check(Ack(create,305)&&store.AccountCargoCapacity(account)==1,"actual C305 creates one account slot");
var upgrade=await Send(a,[],306);Check(Ack(upgrade,306)&&store.AccountCargoCapacity(account)==8,"actual C306 expands to eight legal slots");
Refresh(a);
var buy=await Send(a,Cart(106051,106043),64);
Check(buy.Count(x=>x.Class==1&&x.Op==64&&x.Body[0]==1)==2&&Held(a.Selected!,weekly)==1&&Held(a.Selected!,monthly)==1,
    "actual C64 buys both original dated account items");
string week=StampRole(a.Selected!,BagWeek)??throw new InvalidOperationException("missing ordinary weekly bag stamp");
string month=StampRole(a.Selected!,BagMonth)??throw new InvalidOperationException("missing ordinary monthly bag stamp");
string oldWeek=DateTime.ParseExact(week,"yyyyMMdd",CultureInfo.InvariantCulture).AddDays(-7).ToString("yyyyMMdd",CultureInfo.InvariantCulture);
string oldMonth=DateTime.ParseExact(month+"01","yyyyMMdd",CultureInfo.InvariantCulture).AddMonths(-1).ToString("yyyyMM",CultureInfo.InvariantCulture);
Check(StampRole(a.Selected!,Week)==null&&StampRole(a.Selected!,Month)==null,
    "fresh role personal warehouse is independent and has no periodic stamps");
foreach(var target in new[]{(Item:weekly,Slot:(ushort)0),(Item:monthly,Slot:(ushort)1)})
{
    ushort from=Slot(a.Selected!,target.Item);
    var frames=await Send(a,Move(0,from,target.Item,1,12,target.Slot),19);
    Check(frames.Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceAck(0,from,1,12,target.Slot)))&&
        Held(a.Selected!,target.Item)==0,"actual owner C19 deposit consumed one original item and returned exact ACK");
}
var deposited=RawCargo();
Expect(Stamp(deposited,Week)==week&&Stamp(deposited,Month)==month,
    "both current account-cargo period stamps must be durably stored by legal C19");
Expect(StampRole(a.Selected!,Week)==null&&StampRole(a.Selected!,Month)==null,
    "account cargo deposit must not write periodic markers into unrelated personal warehouse");
var reopened=Reload();
Expect(JsonNode.DeepEquals(reopened.AccountCargoSnapshot(account),store.AccountCargoSnapshot(account))&&
    Stamp(reopened.AccountCargoSnapshot(account),Week)==week&&Stamp(reopened.AccountCargoSnapshot(account),Month)==month,
    "account cargo period stamps survive independent MySQL reopening");
Refresh(b);
var buyPersonal=await Send(b,Cart(106052,106045),64);
Check(buyPersonal.Count(x=>x.Class==1&&x.Op==64&&x.Body[0]==1)==2&&
    Held(b.Selected!,personalWeek)==1&&Held(b.Selected!,personalMonth)==1,
    "actual second role purchases distinct allowed personal warehouse fixtures");
foreach(var target in new[]{(Item:personalWeek,Slot:(ushort)0),(Item:personalMonth,Slot:(ushort)1)})
{
    ushort from=Slot(b.Selected!,target.Item);
    var frames=await Send(b,Move(0,from,target.Item,1,2,target.Slot),19);
    Check(frames.Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceAck(0,from,1,2,target.Slot)))&&
        Held(b.Selected!,target.Item)==0,"actual ordinary personal warehouse deposit");
}
Check(StampRole(b.Selected!,Week)==week&&StampRole(b.Selected!,Month)==month,
    "the original personal cargo correctly stamps both periods");
var seed=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
var personal=State(b.Selected!);personal[Week]=oldWeek;personal[Month]=oldMonth;
var oldPersonalItems=personal["personal_cargo_items"]!.DeepClone();
b.Selected=(CharRow?)seed.Invoke(store,[b.Selected,personal.ToJsonString()])??throw new InvalidOperationException("historical synthetic personal fixture");
Check(CharStore.GetPersonalCargo(b.Selected!).Count==0&&StampRole(b.Selected!,Week)==oldWeek&&StampRole(b.Selected!,Month)==oldMonth,
    "historical synthetic personal cargo has original expired stamps, no visible periodic stock");
var projected=CharStore.GetPersonalCargo(CharStore.AccountCargoVirtual(b.Selected!,store.AccountCargoSnapshot(account)));
Expect(projected.Any(x=>x.ItemId==weekly&&x.Count==1)&&projected.Any(x=>x.ItemId==monthly&&x.Count==1),
    "current account cargo visibility must not inherit second character's expired personal stamps");
var currentWithdrawal=await Send(b,Move(12,0,weekly,1,0,ushort.MaxValue),19);
bool withdrew=Ack(currentWithdrawal,19);
Expect(withdrew&&Held(b.Selected!,weekly)==1,"actual second role can withdraw current account item despite unrelated expired personal stock");
Expect(StampRole(b.Selected!,Week)==oldWeek&&StampRole(b.Selected!,Month)==oldMonth&&
    JsonNode.DeepEquals(State(b.Selected!)["personal_cargo_items"],oldPersonalItems),
    "account withdrawal preserves both exact old personal stamps and hidden raw items");
if(withdrew)
{
    ushort from=Slot(b.Selected!,weekly);
    var redeposit=await Send(b,Move(0,from,weekly,1,12,0),19);
    Check(Ack(redeposit,19)&&Held(b.Selected!,weekly)==0,"re-deposit of current legal item restores same account stock for historical fixture");
}
// Both items were actually purchased and moved through the original route.
// Simulate a historical world by changing only the two known account-cargo
// markers in this disposable schema through the existing native transaction.
// No real account, direct SQL mutation, clock change or live migration.
Refresh(a);
var beforeHist=store.AccountCargoSnapshot(account);var historical=(JsonObject)beforeHist.DeepClone();
historical[Week]=oldWeek;historical[Month]=oldMonth;
var cargoCommit=typeof(CharStore).GetMethod("CommitAccountCargoItems",instance,null,
    [typeof(CharRow),typeof(string),typeof(JsonObject),typeof(JsonObject)],null)!;
a.Selected=(CharRow?)cargoCommit.Invoke(store,[a.Selected,a.Selected!.StateJson,beforeHist,historical])??
    throw new InvalidOperationException("historical synthetic account fixture");
Check(Stamp(RawCargo(),Week)==oldWeek&&Stamp(RawCargo(),Month)==oldMonth&&
    RawCargo()["Items"]!.AsArray().Count==2,"explicit historical synthetic account markers persisted");
var oldReopen=Reload();var oldAccount=oldReopen.AccountCargoSnapshot(account);
var oldProjected=CharStore.GetPersonalCargo(CharStore.AccountCargoVirtual(oldReopen.FindCharacter(a.Selected!.Id)!,oldAccount));
Expect(!oldProjected.Any(x=>x.ItemId==weekly||x.ItemId==monthly),
    "expired account weekly and monthly goods must be invisible independently of personal cargo");
foreach(var target in new[]{(Item:weekly,Slot:(ushort)0),(Item:monthly,Slot:(ushort)1)})
{
    Refresh(a);var row=a.Selected!;long rev=Revision();var snapshot=RawCargo();
    var frames=await Send(a,Move(12,target.Slot,target.Item,1,0,ushort.MaxValue),19);
    Expect(frames.Any(x=>x.Class==1&&x.Op==19&&x.Body[0]==0)&&
        !Ack(frames,19)&&Revision()==rev&&JsonNode.DeepEquals(RawCargo(),snapshot)&&
        Reload().FindCharacter(row.Id)!.StateJson==row.StateJson,
        "expired account withdrawal is rejected without changing durable world or role");
}
online.TryRemove(first.Id,out _);online.TryRemove(second.Id,out _);
if(failures.Count!=0)throw new InvalidOperationException($"Account cargo period regression: {failures.Count} failed assertions");
Check(Reload().ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "real native MySQL-only world remains valid");
Console.WriteLine($"Native account cargo period stamps: {checks} actual MySQL assertions; synthetic account only.");
