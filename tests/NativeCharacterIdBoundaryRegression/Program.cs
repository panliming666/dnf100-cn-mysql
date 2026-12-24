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
string output=Path.GetFullPath(Path.Combine("artifacts","native-character-id-boundary-mysql",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();var log=new FileLog(output);CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
CharStore Reload()=>new(cfg,log,output);
Check(store.Backend=="mysql"&&store.Counts()==(0,0)&&cfg.RosterSlots>=6,
    "fresh isolated native MySQL world with normal roster capacity");

// Explicitly synthetic empty native save. The real import entry rejects
// a nonempty or nonzero-revision world. No SQL fixture mutation or old user save.
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=Array.Empty<AccountRow>(), Characters=Array.Empty<CharRow>(), NextCharId=(int)ushort.MaxValue-1
}));
store=Reload();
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
async Task<(byte Class,ushort Op,byte[] Body)[]> Send(GameSession s,byte[] body,ushort op=5)
{
    var memory=(MemoryStream)s.Stream!;
    memory.SetLength(0);memory.Position=0;
    await ((Task)dispatch.Invoke(game,[memory,s,"synthetic-native-id-boundary",op,body])!);
    memory.Position=0;
    var frames=new List<(byte Class,ushort Op,byte[] Body)>();
    while(memory.Position<memory.Length)
    {
        var raw=await Wire.ReadServerFrameAsync(memory,CancellationToken.None);
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}


const string account="create_id_boundary";
const int balance=10000;
Check(store.Counts()==(0,0),"native import contains no actual account or角色");
Check(store.CreateAccount(account,"synthetic-id-boundary-only"),"real synthetic account created");
GameSession Session(MemoryStream memory)=>new(){Authed=true,Account=account,Roster=store.ListCharacters(account),
    Stream=memory,Phase="Roster",GamePort=10019};
using var stream=new MemoryStream();
var session=Session(stream);

(long Revision,int Next,int Wallet,string Globals,string[] Rows) ReadWorld()
{
    using var dbRead=new MySqlConnection(connection);
    dbRead.Open();
    using var tx=dbRead.BeginTransaction(System.Data.IsolationLevel.RepeatableRead);
    long revision;string globals;
    using(var cmd=new MySqlCommand("SELECT revision,globals_json FROM cn100_world WHERE singleton=1",dbRead,tx))
    using(var row=cmd.ExecuteReader())
    {
        if(!row.Read())throw new InvalidDataException("Missing synthetic world");
        revision=row.GetInt64(0);globals=row.GetString(1);
    }
    using var json=JsonDocument.Parse(globals);var root=json.RootElement;
    var wallet=root.GetProperty("AccountCera");
    var rows=new List<string>();
    using(var cmd=new MySqlCommand("SELECT character_id,account_id,slot_value,character_name,ordinal_value,snapshot_json FROM cn100_characters ORDER BY character_id",dbRead,tx))
    using(var reader=cmd.ExecuteReader())
        while(reader.Read())rows.Add(JsonSerializer.Serialize(new{Id=reader.GetInt32(0),Account=reader.GetString(1),
            Slot=reader.GetInt32(2),Name=reader.GetString(3),Ordinal=reader.GetInt32(4),Snapshot=reader.GetString(5)}));
    tx.Commit();
    return (revision,root.GetProperty("NextCharId").GetInt32(),
        wallet.TryGetProperty(account,out var v)?v.GetInt32():0,globals,rows.ToArray());
}
bool SameWorld((long Revision,int Next,int Wallet,string Globals,string[] Rows) left,
    (long Revision,int Next,int Wallet,string Globals,string[] Rows) right)=>
    left.Revision==right.Revision&&left.Next==right.Next&&left.Wallet==right.Wallet&&
    left.Globals==right.Globals&&left.Rows.SequenceEqual(right.Rows);

async Task<CharRow> Create(string name,int expectedId,int expectedSlot,bool extended)
{
    var response=await Send(session,Request(0,name,0,extended));
    var ack=response.Single(x=>x.Class==1&&x.Op==5).Body;
    Check(ack.Length>=7&&ack[0]==1&&BitConverter.ToUInt32(ack,3)==(uint)(ack.Length-7)&&
        encoding.GetString(ack,7,ack.Length-7)==name,"actual C5 original success/name");
    int index=BitConverter.ToUInt16(ack,1);
    Check(index<session.Roster.Count&&session.Roster[index].Id==expectedId&&
        session.Roster[index].Slot==expectedSlot&&session.Roster[index].Name==name&&
        session.Roster[index].AccountId==account&&session.Selected==null&&
        response.Count(x=>x.Class==0&&x.Op==2)==1&&
        response.Single(x=>x.Class==0&&x.Op==2).Body.SequenceEqual(Packets.Roster(session.Roster,cfg.RosterSlots)),
        "C5 index resolves actual native role ID/slot within exact N2 roster frame");
    Check(Reload().ListCharacters(account).SequenceEqual(session.Roster),"C5 roster persisted and reopens");
    return session.Roster[index];
}
Check(ReadWorld().Next==65534,"valid native synthetic imported highwater 65534");
var seed=await Create("末号种子",65534,0,false);
Check(store.SetCera(account,seed.Id,balance)!=null,"existing native account Cera established");
var before=ReadWorld();var untouched=Reload().ListCharacters(account);
Check(before.Next==65535&&before.Wallet==balance&&before.Rows.Length==1&&
    untouched.All(x=>CharStore.GetCera(x)==balance),"seed persisted with next65535 and exact wallet");

 // Unsupported stale-service cache fixture only: no second server listener
 // and no claim that ordinary player requests run through two CharStores.
var stale=Reload();
var oldStaleRoster=stale.ListCharacters(account);
Check(oldStaleRoster.SequenceEqual(untouched),"second stale fixture captures exact previous world");
var last=await Create("最后号",65535,1,true);
var exhausted=ReadWorld();var full=Reload().ListCharacters(account);
Check(exhausted.Next==65536&&exhausted.Revision==before.Revision+1&&exhausted.Rows.Length==2&&
    exhausted.Wallet==balance&&full.Contains(last)&&full.Contains(untouched.Single())&&
    full.All(x=>CharStore.GetCera(x)==balance),"last legal u16 ID committed exactly once without wallet credit");
bool cas=false;
try
{
    _=stale.CreateCharacter(account,"失效缓存",0,2,0);
}
catch(InvalidOperationException e) when(e.Message=="MySQL 存档已由另一服务修改，拒绝覆盖，请停止旧服务后重新加载。")
{
    cas=true;
}
Check(cas,"actual stale native world rejected by exact CAS exception");
Check(stale.ListCharacters(account).SequenceEqual(oldStaleRoster)&&
    !stale.ListCharacters(account).Any(x=>x.Name=="失效缓存"),"failed stale candidate restored previous committed local snapshot");
Check(SameWorld(exhausted,ReadWorld())&&Reload().ListCharacters(account).SequenceEqual(full),
    "stale failure leaves exact SQL revision/globals/role rows and Cera unchanged");

async Task RejectExhausted(string name)
{
    var old=ReadWorld();var roster=Reload().ListCharacters(account);
    Check(roster.Count<cfg.RosterSlots&&old.Next==65536,"exhaustion fixture still has a legal empty roster slot");
    var response=await Send(session,Request(0,name,0,false));
    var ack=response.Single(x=>x.Class==1&&x.Op==5).Body;
    Check(ack.Length>0&&ack[0]==0&&!response.Any(x=>x.Class==0&&x.Op==2),
        "valid C5 rejected at exhausted highwater without success N2");
    Check(SameWorld(old,ReadWorld())&&Reload().ListCharacters(account).SequenceEqual(roster)&&
        session.Selected==null,"denied create does not consume counter or alter durable role/wallet");
}
await RejectExhausted("编号用尽");
// Original C6 body: u16 role identifier, u32 encoded name bytes, name.
var nameBytes=encoding.GetBytes(last.Name);
var delete=new byte[6+nameBytes.Length];
BitConverter.GetBytes((ushort)last.Id).CopyTo(delete,0);
BitConverter.GetBytes((uint)nameBytes.Length).CopyTo(delete,2);
nameBytes.CopyTo(delete,6);
var deleteResponse=await Send(session,delete,6);
var deleteAck=deleteResponse.Single(x=>x.Class==1&&x.Op==6).Body;
Check(deleteAck.Length==3&&deleteAck[0]==1&&BitConverter.ToUInt16(deleteAck,1)==65535&&
    deleteResponse.Count(x=>x.Class==0&&x.Op==2)==1&&
    deleteResponse.Single(x=>x.Class==0&&x.Op==2).Body.SequenceEqual(Packets.Roster(session.Roster,cfg.RosterSlots)),
    "actual C6 acknowledges deleted final ID and sends original roster");
var deleted=ReadWorld();var remaining=Reload().ListCharacters(account);
Check(deleted.Next==65536&&deleted.Revision==exhausted.Revision+1&&deleted.Rows.Length==1&&
    deleted.Wallet==balance&&remaining.SequenceEqual(untouched)&&session.Roster.SequenceEqual(remaining),
    "deleting final ID preserves original role/wallet and does not reset highwater");
store=Reload();game=new GameServer(cfg,store,log);session=Session(stream);
await RejectExhausted("删后不复用");
Check(store.Counts()==(1,1)&&store.ValidateDb().Ok&&
    !File.Exists(Path.Combine(output,"state","store.json")),"reopened native MySQL state valid without local fallback");
Console.WriteLine($"Native C5 ID boundary and stale CAS: {checks} actual MySQL assertions; synthetic native import only; no client/listener.");
