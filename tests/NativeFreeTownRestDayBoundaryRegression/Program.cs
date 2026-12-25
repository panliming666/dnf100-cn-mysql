using System.Reflection;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

if(args is not ["--mysql"])throw new InvalidOperationException("Use --mysql with isolated temporary MySQL only.");
int checks=0;
var failures=new List<string>();
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
void Expect(bool value,string label)
{
    if(!value){failures.Add(label);Console.WriteLine("FAIL "+label);}
    else {checks++;Console.WriteLine("PASS "+label);}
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
string output=Path.GetFullPath(Path.Combine("artifacts","native-free-town-rest-day-boundary",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();var log=new FileLog(output);CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
CharStore Reload()=>new(cfg,log,output);
Check(store.Backend=="mysql"&&store.Counts()==(0,0),"fresh isolated native MySQL world");

DateTimeOffset actual=DateTimeOffset.UtcNow;
var local=actual.ToOffset(TimeSpan.FromHours(8));
var reset=new DateTimeOffset(local.Year,local.Month,local.Day,6,0,0,TimeSpan.FromHours(8));
if(local<reset)reset=reset.AddDays(-1);
var stale=reset.AddTicks(-1);
string today=CharStore.FatigueDay(actual),oldDay=CharStore.FatigueDay(stale);
void SameDay()
{
    if(CharStore.FatigueDay(DateTimeOffset.UtcNow)!=today)
        throw new InvalidOperationException("Audit naturally crossed another service day; rerun on a fresh schema.");
}
Check(oldDay!=today&&CharStore.FatigueDay(reset)==today,
    "trusted preceding 06:00 Beijing service-day boundary");
const uint product=100538;
const string historicAccount="free_rest_historical_fixture",controlAccount="free_rest_control_fixture";
const int beforePurchase=1000,cost=160,gold=123456;
const long duration=7L*86400;
long historicalUntil=stale.ToUnixTimeSeconds()+duration;
Check(CharStore.ServiceProduct(product)&&CashShopCatalog.TryGet(product,out var offer)&&
    offer is {Item:2681930,Count:1,Cera:160}&&historicalUntil>actual.ToUnixTimeSeconds(),
    "actual catalog 100538 free recovery contract and valid historical seven-day duration");

// Explicit synthetic import into the empty disposable schema. The account
// and original NewState role are not taken from any real/legacy user save.
// Just model a previous service day on which nine legitimate uses occurred
// and the unexpired 7-day service had cost 160 Cera.
var created=stale.AddDays(-1).ToUnixTimeSeconds();
var priorState=JsonNode.Parse(CharStore.NewState(0,60,1))!.AsObject();
priorState["created"]=created;
priorState["gold"]=gold;
priorState["cera"]=beforePurchase-cost;
var syntheticRole=new CharRow(1,historicAccount,0,"往日恢复",60,0,priorState.ToJsonString());
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=new[]{new AccountRow(historicAccount,created,null)},
    Characters=new[]{syntheticRole},NextCharId=2,
    AccountCera=new Dictionary<string,int>{{historicAccount,beforePurchase-cost}},
    DevilServices=new Dictionary<string,object>{
        [historicAccount]=new{Day=oldDay,FreeStaminaUntil=historicalUntil,StaminaUsed=9}
    }
}));
store=Reload();
var historical=store.FindCharacter(1)??throw new InvalidOperationException("synthetic historical role import");
Check(historical.AccountId==historicAccount&&CharStore.GetGold(historical)==gold&&
    CharStore.GetCera(historical)==beforePurchase-cost&&store.ValidateDb().Ok,
    "synthetic historical native contract world imported and reopened");

(long Revision,string Globals) World()
{
    using var conn=new MySqlConnection(connection);conn.Open();
    using var cmd=new MySqlCommand("SELECT revision,globals_json FROM cn100_world WHERE singleton=1",conn);
    using var read=cmd.ExecuteReader();
    if(!read.Read())throw new InvalidOperationException("missing world");
    return (read.GetInt64(0),read.GetString(1));
}
JsonObject Terms(string account)=>JsonNode.Parse(World().Globals)!["DevilServices"]![account]!.AsObject();
bool HasTerms(string account,string day,int used,long until)
{
    var terms=Terms(account);
    return terms["Day"]?.GetValue<string>()==day&&terms["StaminaUsed"]?.GetValue<int>()==used&&
        terms["FreeStaminaUntil"]?.GetValue<long>()==until;
}
Check(HasTerms(historicAccount,oldDay,9,historicalUntil),
    "actual durable previous-day ledger still has nine uses and an active contract");
var beforeStatus=World();
byte[] status=store.NativeDevilStatus(historical,false,out _);
Check(status.Length==77&&status[5+9*5+8]==0&&
    BitConverter.ToUInt32(status,5+9*5+4)==historicalUntil&&World()==beforeStatus,
    "real current contract projection resets displayed daily count without writing old ledger");

var game=new GameServer(cfg,store,log);
const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",flags)!;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
using var streamA=new MemoryStream();using var streamB=new MemoryStream();
GameSession Session(CharRow role,MemoryStream memory)=>new(){Authed=true,Account=role.AccountId,Selected=role,
    Roster=store.ListCharacters(role.AccountId),Stream=memory,Phase="Town",Town=38,Area=1,GamePort=10019};
async Task<(byte Class,ushort Op,byte[] Body)[]> Send(GameSession s,ushort op,byte[] body)
{
    var memory=(MemoryStream)s.Stream!;
    memory.SetLength(0);memory.Position=0;
    await ((Task)dispatch.Invoke(game,[memory,s,"synthetic-free-rest-day",op,body])!);
    memory.Position=0;
    var frames=new List<(byte Class,ushort Op,byte[] Body)>();
    while(memory.Position<memory.Length)
    {
        var raw=await Wire.ReadServerFrameAsync(memory,CancellationToken.None);
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
bool Ack((byte Class,ushort Op,byte[] Body)[] frames,ushort op)=>
    frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==1);
bool Recovered((byte Class,ushort Op,byte[] Body)[] frames,int expectedGold)=>
    frames.Any(f=>f.Class==1&&f.Op==9&&f.Body.SequenceEqual(Packets.AckU32((uint)expectedGold)))&&
    frames.Any(f=>f.Class==0&&f.Op==4&&f.Body.SequenceEqual(new byte[]{100}));

// Prepare the same persisted 600s rest as the existing retreat path.
// Use a trusted captured timestamp from the preceding service day only
// in the internal method, not from any new client field or changed clock.
SameDay();
historical=store.SaveTownRest(historical,600)??throw new InvalidOperationException("synthetic historic role rest");
Check(CharStore.RestSeconds(historical)==600&&HasTerms(historicAccount,oldDay,9,historicalUntil),
    "existing SaveTownRest persists legitimate rest without rolling the service ledger");
var beforeStale=World();
var staleResult=store.FreeTownRest(historical,stale);
var afterStale=Reload().FindCharacter(historical.Id)!;
Expect(staleResult==null&&World()==beforeStale&&afterStale.StateJson==historical.StateJson&&
    CharStore.RestSeconds(afterStale)==600&&HasTerms(historicAccount,oldDay,9,historicalUntil)&&
    CharStore.GetGold(afterStale)==gold&&CharStore.GetCera(afterStale)==beforePurchase-cost,
    "delayed trusted C9 free recovery cannot clear current rest or consume a previous day's charge");
// If testing the buggy baseline, prepare a separate new synthetic rest so
// the actual current-day C9 positive case can still be checked. No world or
// contract ledger is reset; the failure above remains a failed assertion.
historical=store.FindCharacter(historical.Id)!;
if(CharStore.RestSeconds(historical)==0)
{
    historical=store.SaveTownRest(historical,600)??throw new InvalidOperationException("second synthetic retreat after red case");
    Check(CharStore.RestSeconds(historical)==600,"independent positive-case synthetic rest prepared after stale grant");
}
var a=Session(historical,streamA);
Check(online.TryAdd(historical.Id,a),"historical synthetic role is current in town");
SameDay();
var actualHistorical=await Send(a,9,[1,0]);
Check(Recovered(actualHistorical,gold)&&CharStore.RestSeconds(a.Selected!)==0,
    "real current C9 clears historical-role rest with original ACK and N4");
Check(HasTerms(historicAccount,today,1,historicalUntil)&&CharStore.GetGold(a.Selected!)==gold&&
    CharStore.GetCera(a.Selected!)==beforePurchase-cost,
    "current C9 resets old ledger and consumes exactly one current-day use with no wallet debit");
var beforeReplay=World();var rested=a.Selected!;
var repeated=await Send(a,9,[1,0]);
Check(!Ack(repeated,9)&&repeated.Any(f=>f.Class==1&&f.Op==9&&f.Body[0]==0)&&
    World()==beforeReplay&&Reload().FindCharacter(rested.Id)!.StateJson==rested.StateJson,
    "real same-rest C9 replay is rejected without durable mutation");

// Independent positive control uses the real native C64 acquisition today.
Check(store.CreateAccount(controlAccount,"synthetic-control-free-rest-only"),"separate synthetic control account");
var control=store.CreateCharacter(controlAccount,"当日恢复",0,0,1)??throw new InvalidOperationException("control role");
control=store.SetLevel(controlAccount,control.Id,60)!;
control=store.SetGold(controlAccount,control.Id,gold)!;
control=store.SetCera(controlAccount,control.Id,beforePurchase)!;
var b=Session(control,streamB);
Check(online.TryAdd(control.Id,b),"control synthetic role is current in town");
byte[] cart=new byte[19];cart[2]=1;BitConverter.GetBytes(product).CopyTo(cart,7);
SameDay();long earliest=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+duration;
var purchased=await Send(b,64,cart);
long latest=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+duration;
long controlUntil=Terms(controlAccount)["FreeStaminaUntil"]!.GetValue<long>();
Check(Ack(purchased,64)&&CharStore.GetCera(b.Selected!)==beforePurchase-cost&&
    controlUntil>=earliest&&controlUntil<=latest&&HasTerms(controlAccount,today,0,controlUntil),
    "actual C64 purchases original 160 Cera seven-day contract once");
b.Selected=store.SaveTownRest(b.Selected!,600)??throw new InvalidOperationException("control role rest");
var positive=await Send(b,9,[1,0]);
Check(Recovered(positive,gold)&&CharStore.RestSeconds(b.Selected!)==0&&
    HasTerms(controlAccount,today,1,controlUntil)&&CharStore.GetCera(b.Selected!)==beforePurchase-cost,
    "actual purchased contract uses original free C9 and exactly one current-day charge");
var controlWorld=World();var controlAgain=await Send(b,9,[1,0]);
Check(!Ack(controlAgain,9)&&World()==controlWorld&&HasTerms(controlAccount,today,1,controlUntil),
    "control C9 repeat is rejected without changing receipt");
SameDay();var durable=Reload();
var savedA=durable.FindCharacter(historical.Id)!;var savedB=durable.FindCharacter(control.Id)!;
Check(CharStore.RestSeconds(savedA)==0&&CharStore.RestSeconds(savedB)==0&&
    CharStore.GetGold(savedA)==gold&&CharStore.GetGold(savedB)==gold&&
    CharStore.GetCera(savedA)==beforePurchase-cost&&CharStore.GetCera(savedB)==beforePurchase-cost&&
    HasTerms(historicAccount,today,1,historicalUntil)&&HasTerms(controlAccount,today,1,controlUntil),
    "independent MySQL reopen preserves both original contracts, used-count and wallet");
online.TryRemove(historical.Id,out _);online.TryRemove(control.Id,out _);
Check(durable.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "actual native MySQL-only world remains valid");
if(failures.Count!=0)throw new InvalidOperationException($"Free town rest service-day regression: {failures.Count} failed assertions");
Console.WriteLine($"Native free town rest day boundary: {checks} actual MySQL assertions; synthetic accounts only.");
