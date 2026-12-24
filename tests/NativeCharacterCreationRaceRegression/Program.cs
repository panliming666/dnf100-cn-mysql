using System.Reflection;
using System.Text;
using System.Text.Json;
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
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)
        throw new InvalidOperationException("Audit schema must be freshly created and empty.");
}
string output=Path.GetFullPath(Path.Combine("artifacts","native-creation-race-mysql",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();var log=new FileLog(output);CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
CharStore Reload()=>new(cfg,log,output);
Check(store.Backend=="mysql"&&store.Counts()==(0,0)&&cfg.RosterSlots>=6,
    "fresh isolated native MySQL world with normal roster capacity");
var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
var encoding=Encoding.GetEncoding(54936);
byte[] Request(byte job,string name,byte rawBranch,bool extended)
{
    byte[] text=encoding.GetBytes(name);
    int prefix=extended?8:4;
    var body=new byte[5+text.Length+prefix+4];
    body[0]=job;BitConverter.GetBytes((uint)text.Length).CopyTo(body,1);text.CopyTo(body,5);
    int options=5+text.Length;body[options+prefix-2]=255;body[options+prefix]=rawBranch;
    return body;
}
async Task<(byte Class,ushort Op,byte[] Body)[]> Send(GameSession s,byte[] body)
{
    var memory=(MemoryStream)s.Stream!;
    memory.SetLength(0);memory.Position=0;
    await ((Task)dispatch.Invoke(game,[memory,s,"synthetic-native-create",(ushort)5,body])!);
    memory.Position=0;
    var frames=new List<(byte Class,ushort Op,byte[] Body)>();
    while(memory.Position<memory.Length)
    {
        var raw=await Wire.ReadServerFrameAsync(memory,CancellationToken.None);
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}

const string A="create_race_a", B="create_race_b";
Check(store.CreateAccount(A,"synthetic-creation-race-only")&&store.CreateAccount(B,"synthetic-creation-race-only"),
    "two synthetic accounts created");
GameSession Session(string account,MemoryStream stream)=>new(){Authed=true,Account=account,
    Roster=store.ListCharacters(account),Stream=stream,Phase="Roster",GamePort=10019};
async Task<CharRow?> CheckResponse(GameSession s,string name,(byte Class,ushort Op,byte[] Body)[] frames)
{
    // The first response of a concurrent pair may legitimately contain an
    // earlier roster. Check its own exact index and frame, not the final roster.
    var ack=frames.Single(x=>x.Class==1&&x.Op==5).Body;
    Check(s.Selected==null&&ack.Length>0,"C5 leaves session unselected and returns one ACK");
    if(ack[0]==0)
    {
        Check(!frames.Any(x=>x.Class==0&&x.Op==2),"rejected create has no success roster frame");
        return null;
    }
    Check(ack.Length>=7&&ack[0]==1&&BitConverter.ToUInt32(ack,3)==(uint)(ack.Length-7)&&
        encoding.GetString(ack,7,ack.Length-7)==name,"successful C5 ACK carries exact submitted name");
    int index=BitConverter.ToUInt16(ack,1);
    Check(index<s.Roster.Count&&s.Roster[index].Name==name&&s.Roster[index].AccountId==s.Account&&
        frames.Count(x=>x.Class==0&&x.Op==2)==1&&
        frames.Single(x=>x.Class==0&&x.Op==2).Body.SequenceEqual(Packets.Roster(s.Roster,cfg.RosterSlots)),
        "ACK index points to own role in corresponding original N2 frame");
    await Task.CompletedTask;
    return s.Roster[index];
}
using var seedStreamA=new MemoryStream();
using var seedStreamB=new MemoryStream();
var seedSessionA=Session(A,seedStreamA);
var seedSessionB=Session(B,seedStreamB);
var seedA=await CheckResponse(seedSessionA,"种子A",await Send(seedSessionA,Request(0,"种子A",0,false)))??
    throw new InvalidOperationException("seed A");
var seedB=await CheckResponse(seedSessionB,"种子B",await Send(seedSessionB,Request(0,"种子B",0,true)))??
    throw new InvalidOperationException("seed B");
Check(store.SetCera(A,seedA.Id,10000)!=null&&store.SetCera(B,seedB.Id,7000)!=null,"seed existing synthetic account wallets");

(long Revision,int NextId,int WalletA,int WalletB,int Count) ReadWorld()
{
    using var dbRead=new MySqlConnection(connection);
    dbRead.Open();
    using var cmd=new MySqlCommand("SELECT revision,globals_json,(SELECT COUNT(*) FROM cn100_characters) FROM cn100_world WHERE singleton=1",dbRead);
    using var row=cmd.ExecuteReader();
    if(!row.Read())throw new InvalidDataException("Missing synthetic world");
    using var globals=JsonDocument.Parse(row.GetString(1));
    var root=globals.RootElement;var wallet=root.GetProperty("AccountCera");
    return (row.GetInt64(0),root.GetProperty("NextCharId").GetInt32(),wallet.GetProperty(A).GetInt32(),
        wallet.GetProperty(B).GetInt32(),row.GetInt32(2));
}
void CheckWallets(CharStore reopened,(long Revision,int NextId,int WalletA,int WalletB,int Count) world)
{
    Check(world.WalletA==10000&&world.WalletB==7000&&reopened.ListCharacters(A).All(x=>CharStore.GetCera(x)==10000)&&
        reopened.ListCharacters(B).All(x=>CharStore.GetCera(x)==7000),
        "native persisted account wallet and every role mirror unchanged");
}
CheckWallets(Reload(),ReadWorld());
async Task Pair(string account1,string name1,string account2,string name2,int expectedSuccess)
{
    var before=ReadWorld();var initial=Reload();
    var oldRows=new[]{A,B}.SelectMany(initial.ListCharacters).ToArray();
    using var m1=new MemoryStream();using var m2=new MemoryStream();
    // Independently authenticated synthetic roster sessions with no selected
    // character. For one account these deliberately start from the same roster.
    var s1=Session(account1,m1);var s2=Session(account2,m2);
    Check(s1.Selected==null&&s2.Selected==null&&
        (account1!=account2||s1.Roster.SequenceEqual(s2.Roster)),"valid independent synthetic roster sessions");
    var go=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var ready1=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var ready2=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    Task<(byte Class,ushort Op,byte[] Body)[]> Submit(GameSession s,string n,bool extra,TaskCompletionSource<bool> ready)
        =>Task.Run(async ()=>{ready.SetResult(true);await go.Task;return await Send(s,Request(0,n,0,extra));});
    var t1=Submit(s1,name1,false,ready1);var t2=Submit(s2,name2,true,ready2);
    await Task.WhenAll(ready1.Task,ready2.Task).WaitAsync(TimeSpan.FromSeconds(15));
    go.SetResult(true);
    await Task.WhenAll(t1,t2).WaitAsync(TimeSpan.FromSeconds(30));
    var r1=await CheckResponse(s1,name1,await t1);var r2=await CheckResponse(s2,name2,await t2);
    var newRows=new[]{r1,r2}.OfType<CharRow>().ToArray();
    Check(newRows.Length==expectedSuccess,"competing valid C5 requests yield exact successful create count");
    var after=ReadWorld();var reopen=Reload();
    var all=new[]{A,B}.SelectMany(reopen.ListCharacters).ToArray();
    Check(after.NextId==before.NextId+expectedSuccess&&after.Count==before.Count+expectedSuccess&&
        after.Revision==before.Revision+expectedSuccess&&
        newRows.Select(x=>x.Id).Order().SequenceEqual(Enumerable.Range(before.NextId,expectedSuccess)),
        "only successful creates advance native world revision and highwater, no rejected ID burn");
    Check(oldRows.All(all.Contains)&&newRows.All(all.Contains)&&
        all.Length==after.Count&&all.Select(x=>x.Id).Distinct().Count()==all.Length&&
        all.Select(x=>(x.AccountId,x.Slot)).Distinct().Count()==all.Length&&
        all.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==all.Length,
        "reopened MySQL keeps old rows, exact successes and global identities/slots unique");
    if(account1==account2)
    {
        var occupied=oldRows.Where(x=>x.AccountId==account1).Select(x=>x.Slot).ToHashSet();
        Check(newRows.Select(x=>x.Slot).Order().SequenceEqual(
            Enumerable.Range(0,cfg.RosterSlots).Where(i=>!occupied.Contains(i)).Take(expectedSuccess)),
            "same-account competing requests recompute distinct current first-empty slots");
    }
    CheckWallets(reopen,after);
}
await Pair(A,"争名A0",B,"争名A0",1);
await Pair(A,"争名B0",B,"争名b0",1);
await Pair(A,"新角色C0",A,"新角色C1",2);
var final=Reload();
Check(final.Counts()==(2,6)&&final.ValidateDb().Ok&&
    !File.Exists(Path.Combine(output,"state","store.json")),"final reopened native MySQL world validates and has no file fallback");
Console.WriteLine($"Native C5 concurrent creation baseline: {checks} actual MySQL assertions; competing requests use original serialized dispatcher, no client or listener.");
