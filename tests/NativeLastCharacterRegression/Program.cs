using System.Reflection;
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
string output=Path.GetFullPath(Path.Combine("artifacts","native-last-character-mysql",db.Database));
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
async Task<(byte Class,ushort Op,byte[] Body)[]> Send(GameSession s,byte[] body,ushort op=5)
{
    var memory=(MemoryStream)s.Stream!;
    memory.SetLength(0);memory.Position=0;
    await ((Task)dispatch.Invoke(game,[memory,s,"synthetic-native-last-character",op,body])!);
    memory.Position=0;
    var frames=new List<(byte Class,ushort Op,byte[] Body)>();
    while(memory.Position<memory.Length)
    {
        var raw=await Wire.ReadServerFrameAsync(memory,CancellationToken.None);
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}



const string account="creation_last_role";
const int balance=10000;
const long item=3300;
Check(store.CreateAccount(account,"synthetic-last-role-only"),"real synthetic account created");
GameSession Session(MemoryStream memory)=>new(){Authed=true,Account=account,Roster=store.ListCharacters(account),
    Stream=memory,Phase="Roster",GamePort=10019};
using var stream=new MemoryStream();
var session=Session(stream);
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

var seed=await Create("唯一角色",1,0,false);
// Prepare only the established synthetic legal warehouse fixture using
// the actual stored character mutation and existing account cargo methods.
seed=store.SetLevel(account,seed.Id,100)??throw new InvalidOperationException("set synthetic fixture level");
seed=store.SetGold(account,seed.Id,1000000)??throw new InvalidOperationException("seed synthetic gold");
seed=store.SetCera(account,seed.Id,balance)??throw new InvalidOperationException("seed synthetic Cera");
var root=JsonNode.Parse(seed.StateJson)!.AsObject();
root["inventory"]=new JsonArray(new JsonArray(121,item,30));
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
seed=(CharRow?)commit.Invoke(store,[seed,root.ToJsonString()])??throw new InvalidOperationException("synthetic material fixture");
Check(AccountCargoPolicy.Allows(item,false)&&CharStore.CategoryRange(item).Start==121&&
    CharStore.GetInventory(seed).Any(x=>x.Slot==121&&x.ItemId==item&&x.Count==30),
    "catalog-backed legal material in real persisted synthetic role");
seed=store.CreateAccountCargo(seed)??throw new InvalidOperationException("create actual account cargo");
Check(store.AccountCargoCapacity(account)==1&&CharStore.GetGold(seed)==900000&&CharStore.GetCera(seed)==balance,
    "real account warehouse creation pays actual gold, not Cera");
var moved=store.MoveAccountCargo(seed,true,121,0,24,item);
seed=moved.Row??throw new InvalidOperationException("actual account cargo deposit");
Check(moved.Slot==0&&CharStore.GetInventory(seed).Any(x=>x.Slot==121&&x.ItemId==item&&x.Count==6),
    "actual deposit moves 24 of 30 materials into account warehouse");
var cargo=store.AccountCargoSnapshot(account);
Check(cargo["Capacity"]!.GetValue<int>()==1&&cargo["Gold"]!.GetValue<long>()==0&&
    cargo["Items"]!.AsArray().Count==1&&cargo["Items"]![0]![0]!.GetValue<int>()==0&&
    cargo["Items"]![0]![1]!.GetValue<long>()==item&&cargo["Items"]![0]![2]!.GetValue<long>()==24,
    "original account cargo has exactly deposited item and capacity");
(long Revision,int Next,int Wallet,int Capacity,string Cargo,int Accounts,int Roles) ReadWorld()
{
    using var conn=new MySqlConnection(connection);
    conn.Open();
    using var cmd=new MySqlCommand("SELECT revision,globals_json,(SELECT COUNT(*) FROM cn100_accounts),(SELECT COUNT(*) FROM cn100_characters) FROM cn100_world WHERE singleton=1",conn);
    using var row=cmd.ExecuteReader();
    if(!row.Read())throw new InvalidDataException("Missing synthetic world");
    using var doc=JsonDocument.Parse(row.GetString(1));var data=doc.RootElement;
    return (row.GetInt64(0),data.GetProperty("NextCharId").GetInt32(),
        data.GetProperty("AccountCera").GetProperty(account).GetInt32(),
        data.GetProperty("AccountCargoCapacity").GetProperty(account).GetInt32(),
        data.GetProperty("AccountCargoItems").GetProperty(account).GetString()!,
        row.GetInt32(2),row.GetInt32(3));
}
var before=ReadWorld();
Check(before.Next==2&&before.Wallet==balance&&before.Capacity==1&&before.Accounts==1&&before.Roles==1&&
    JsonNode.DeepEquals(JsonNode.Parse(before.Cargo),cargo)&&
    Reload().ListCharacters(account).SequenceEqual(new[]{seed})&&
    JsonNode.DeepEquals(Reload().AccountCargoSnapshot(account),cargo),
    "SQL and independent reopen confirm sole character and account assets");
session=Session(stream);
Check(session.Selected==null&&session.Roster.Count==1&&session.Roster.Single()==seed,
    "actual roster deletion starts with single unselected role");
var nameBytes=encoding.GetBytes(seed.Name);
var delete=new byte[6+nameBytes.Length];
BitConverter.GetBytes(checked((ushort)seed.Id)).CopyTo(delete,0);
BitConverter.GetBytes((uint)nameBytes.Length).CopyTo(delete,2);
nameBytes.CopyTo(delete,6);
var response=await Send(session,delete,6);
var ack=response.Single(x=>x.Class==1&&x.Op==6).Body;
Check(ack.Length==3&&ack[0]==1&&BitConverter.ToUInt16(ack,1)==seed.Id&&session.Roster.Count==0&&
    response.Count(x=>x.Class==0&&x.Op==2)==1&&
    response.Single(x=>x.Class==0&&x.Op==2).Body.SequenceEqual(Packets.Roster(session.Roster,cfg.RosterSlots)),
    "actual C6 deletes only role and emits exact empty roster");
var after=ReadWorld();var empty=Reload();
Check(after.Next==before.Next&&after.Accounts==1&&after.Roles==0&&after.Revision>before.Revision&&
    after.Wallet==before.Wallet&&after.Capacity==before.Capacity&&after.Cargo==before.Cargo&&
    empty.Counts()==(1,0)&&empty.ListCharacters(account).Count==0&&empty.FindCharacter(seed.Id)==null&&
    JsonNode.DeepEquals(empty.AccountCargoSnapshot(account),cargo),
    "native SQL empty roster keeps account Cera, warehouse exact data and ID highwater");
store=empty;game=new GameServer(cfg,store,log);session=Session(stream);
var replacement=await Create("重新创建",2,0,true);
var final=ReadWorld();var reopened=Reload();
Check(final.Next==3&&final.Accounts==1&&final.Roles==1&&final.Revision>after.Revision&&
    reopened.Counts()==(1,1)&&reopened.FindCharacter(seed.Id)==null&&
    reopened.FindCharacter(replacement.Id)==replacement&&replacement.Id!=seed.Id&&replacement.Level==1&&
    CharStore.GetExp(replacement)==0&&CharStore.GetGold(replacement)==0&&CharStore.GetInventory(replacement).Count==0,
    "replacement is new ID, first empty slot, ordinary fresh Lv1 state and no personal asset inheritance");
Check(CharStore.GetCera(replacement)==balance&&final.Wallet==before.Wallet&&
    final.Capacity==before.Capacity&&final.Cargo==before.Cargo&&
    JsonNode.DeepEquals(reopened.AccountCargoSnapshot(account),cargo),
    "replacement inherits account Cera once; exact account cargo survives without duplication");
Check(reopened.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "reopened original native MySQL state validates without local fallback");
Console.WriteLine($"Native last character deletion and recreation: {checks} actual MySQL assertions; synthetic account only, no client/listener.");
