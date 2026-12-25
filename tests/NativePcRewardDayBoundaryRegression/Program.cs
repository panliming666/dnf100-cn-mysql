using System.Reflection;
using System.Collections.Concurrent;
using System.Text;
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
string output=Path.GetFullPath(Path.Combine("artifacts","native-pc-reward-day-boundary",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();var log=new FileLog(output);CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
CharStore Reload()=>new(cfg,log,output);
Check(store.Backend=="mysql"&&store.Counts()==(0,0),"fresh isolated native MySQL world");
const string account="pc_reward_day_fixture",stampKey="pc_room_inventory_day";
const long loginItem=490007905,rentalItem=490018656;
Check(store.CreateAccount(account,"synthetic-pc-day-boundary-only"),"actual disposable synthetic account");
var first=store.CreateCharacter(account,"网吧甲",0,0,1)??throw new InvalidOperationException("seed A");
var second=store.CreateCharacter(account,"网吧乙",0,1,1)??throw new InvalidOperationException("seed B");
Check(SoloPerks.Legacy.Epic&&SoloPerks.Legacy.HasRewardGrade&&SoloPerks.Legacy.LoginItem==loginItem&&
    CharStore.PcDailyItem(loginItem)&&CharStore.PcDailyItem(rentalItem),
    "actual original epic PC room entitlement and daily item templates");
var game=new GameServer(cfg,store,log);
const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",flags)!;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
using var streamA=new MemoryStream();using var streamB=new MemoryStream();
GameSession Session(int id,MemoryStream memory)=>new(){Authed=true,Account=account,Selected=store.FindCharacter(id),
    Roster=store.ListCharacters(account),Stream=memory,Phase="Town",Town=38,Area=1,GamePort=10019,Perks=SoloPerks.Legacy};
var a=Session(first.Id,streamA);var b=Session(second.Id,streamB);
Check(online.TryAdd(first.Id,a)&&online.TryAdd(second.Id,b),"two actual current synthetic role sessions");
void Refresh(GameSession s){s.Selected=store.FindCharacter(s.Selected!.Id);s.Roster=store.ListCharacters(account);}
async Task<(byte Class,ushort Op,byte[] Body)[]> Send(GameSession s,ushort op)
{
    var memory=(MemoryStream)s.Stream!;
    memory.SetLength(0);memory.Position=0;
    await ((Task)dispatch.Invoke(game,[memory,s,"synthetic-pc-reward-day",op,Array.Empty<byte>()])!);
    memory.Position=0;
    var frames=new List<(byte Class,ushort Op,byte[] Body)>();
    while(memory.Position<memory.Length)
    {
        var raw=await Wire.ReadServerFrameAsync(memory,CancellationToken.None);
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(x=>x.ItemId==item).Sum(x=>x.Count);
string? Stamp(CharRow row)=>JsonNode.Parse(row.StateJson)?[stampKey]?.GetValue<string>();
(long Revision,string Globals) World()
{
    using var conn=new MySqlConnection(connection);conn.Open();
    using var cmd=new MySqlCommand("SELECT revision,globals_json FROM cn100_world WHERE singleton=1",conn);
    using var read=cmd.ExecuteReader();
    if(!read.Read())throw new InvalidOperationException("missing world");
    return (read.GetInt64(0),read.GetString(1));
}
bool Success((byte Class,ushort Op,byte[] Body)[] frames,ushort op)=>
    frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.SequenceEqual(new byte[]{1,0,0,0,0}));
bool Declined((byte Class,ushort Op,byte[] Body)[] frames,ushort op)=>
    frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length==7&&f.Body[0]==0)&&!Success(frames,op);

// The real handler captures trusted UtcNow before ClaimPcReward enters
// its storage lock. Supply the previous service day's final tick directly
// to that internal method, to simulate a delayed server request without
// changing the host clock or exposing any time field to the client.
DateTimeOffset actual=DateTimeOffset.UtcNow;
string today=CharStore.FatigueDay(actual);
var local=actual.ToOffset(TimeSpan.FromHours(8));
var reset=new DateTimeOffset(local.Year,local.Month,local.Day,6,0,0,TimeSpan.FromHours(8));
if(local<reset)reset=reset.AddDays(-1);
var stale=reset.AddTicks(-1);
Check(CharStore.FatigueDay(stale)!=today&&CharStore.FatigueDay(reset)==today,
    "trusted 06:00 Beijing service-day boundary");
void SameDay()
{
    if(CharStore.FatigueDay(DateTimeOffset.UtcNow)!=today)
        throw new InvalidOperationException("Audit naturally crossed another service day; rerun on a fresh schema.");
}
Check(!store.PcDay(account,actual).Login&&!store.PcDay(account,actual).Rented(first.Id)&&
    Held(a.Selected!,loginItem)==0&&Held(a.Selected!,rentalItem)==0&&Stamp(a.Selected!)==null,
    "fresh role and account have no previous PC room grants");
foreach(var (op,item) in new[]{((ushort)1542,loginItem),((ushort)1629,rentalItem)})
{
    SameDay();Refresh(a);var before=a.Selected!;var world=World();
    var result=store.ClaimPcReward(before,op,stale,SoloPerks.Legacy);
    var reopened=Reload();var persisted=reopened.FindCharacter(before.Id)!;
    Expect(result==null&&World()==world&&persisted.StateJson==before.StateJson&&
        Held(persisted,item)==Held(before,item)&&Stamp(persisted)==Stamp(before),
        $"delayed trusted pre-reset C{op} may not write current stock or an old-day receipt");
    // Keep subsequent real route tests independent from whether the old
    // implementation accepted the invalid stale attempt.
    Refresh(a);
}
SameDay();Refresh(a);
var liveLogin=await Send(a,1542);
Check(Success(liveLogin,1542)&&liveLogin.Any(f=>f.Class==0&&f.Op==14),
    "actual C1542 current-day login grant follows original ACK and item notification");
Expect(Held(a.Selected!,loginItem)==1&&Stamp(a.Selected!)==today&&store.PcDay(account,actual).Login,
    "one and only one current-day account login item with durable receipt");
var liveRental=await Send(a,1629);
Check(Success(liveRental,1629)&&liveRental.Any(f=>f.Class==0&&f.Op==14),
    "actual C1629 current-day rental grant follows original ACK and item notification");
Expect(Held(a.Selected!,rentalItem)==1&&Stamp(a.Selected!)==today&&store.PcDay(account,actual).Rented(first.Id),
    "one and only one current-day character rental item with durable receipt");
foreach(ushort op in new ushort[]{1542,1629})
{
    SameDay();Refresh(a);var world=World();var role=a.Selected!;
    var repeat=await Send(a,op);
    Check(Declined(repeat,op)&&!repeat.Any(f=>f.Class==0&&f.Op==14)&&World()==world&&
        Reload().FindCharacter(role.Id)!.StateJson==role.StateJson,
        $"actual same-role C{op} replay rejects without mutation");
}
SameDay();Refresh(b);
var beforeB=b.Selected!;var beforeWorld=World();
var duplicateLogin=await Send(b,1542);
Check(Declined(duplicateLogin,1542)&&World()==beforeWorld&&Reload().FindCharacter(second.Id)!.StateJson==beforeB.StateJson,
    "actual C1542 second role cannot repeat the account login grant");
var otherRental=await Send(b,1629);
Check(Success(otherRental,1629)&&Held(b.Selected!,rentalItem)==1&&Held(b.Selected!,loginItem)==0,
    "actual C1629 second role preserves existing independent character entitlement");
SameDay();var durable=Reload();var receipt=durable.PcDay(account,DateTimeOffset.UtcNow);
var durableA=durable.FindCharacter(first.Id)!;var durableB=durable.FindCharacter(second.Id)!;
Expect(receipt.Day==today&&receipt.Login&&receipt.Rented(first.Id)&&receipt.Rented(second.Id)&&
    Held(durableA,loginItem)==1&&Held(durableA,rentalItem)==1&&Held(durableB,loginItem)==0&&Held(durableB,rentalItem)==1&&
    Stamp(durableA)==today&&Stamp(durableB)==today,
    "independent MySQL reopen preserves exact account and per-character once-only grants");
online.TryRemove(first.Id,out _);online.TryRemove(second.Id,out _);
Check(durable.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "native MySQL-only world remains valid");
if(failures.Count!=0)throw new InvalidOperationException($"PC reward service-day regression: {failures.Count} failed assertions");
Console.WriteLine($"Native PC reward service-day boundary: {checks} actual MySQL assertions; synthetic account only.");
