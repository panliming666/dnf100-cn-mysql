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
string output=Path.GetFullPath(Path.Combine("artifacts","native-character-delete-identity-audit",db.Database));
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

const string account="native_delete_identity_qa";
const int wallet=12345;
var encoding=Encoding.GetEncoding(54936);
Check(store.CreateAccount(account,"synthetic-native-delete-identity-only"),"original fresh synthetic account");

var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
using var stream=new MemoryStream();
var session=new GameSession{Authed=true,Account=account,Roster=store.ListCharacters(account),
    Stream=stream,Phase="Roster",GamePort=10019};
(byte Class,ushort Op,byte[] Body)[] Send(ushort op,byte[] body)
{
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,session,"synthetic-native-delete-identity",op,body])!)
        .GetAwaiter().GetResult();
    stream.Position=0;var replies=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        replies.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
    }
    return replies.ToArray();
}
byte[] CreateRequest(string name)
{
    byte[] text=encoding.GetBytes(name);
    var body=new byte[5+text.Length+8];
    body[0]=0;BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(1),(uint)text.Length);
    text.CopyTo(body,5);body[5+text.Length+2]=255;
    return body;
}
bool RosterReply((byte Class,ushort Op,byte[] Body)[] frames,IReadOnlyList<CharRow> expected)=>
    frames.Count(x=>x.Class==0&&x.Op==2)==1 &&
    frames.Single(x=>x.Class==0&&x.Op==2).Body.SequenceEqual(Packets.Roster(expected.ToList(),cfg.RosterSlots)) &&
    session.Roster.SequenceEqual(expected);
CharRow Create(string name,int slot)
{
    var frames=Send(5,CreateRequest(name));
    var ack=frames.Single(x=>x.Class==1&&x.Op==5).Body;
    if(ack.Length<7 || ack[0]!=1 || BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(3))!=ack.Length-7 ||
        encoding.GetString(ack.AsSpan(7))!=name)
        throw new InvalidOperationException("actual native C5 fixture creation failed");
    int index=BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(1));
    if(index>=session.Roster.Count||session.Roster[index].Slot!=slot||session.Roster[index].Name!=name||
        session.Roster[index].AccountId!=account||!RosterReply(frames,session.Roster))
        throw new InvalidOperationException("actual C5 roster identity/position failed");
    return session.Roster[index];
}
var first=Create("删验甲",0);
var control=Create("删验乙",1);
var otherA=Create("删验丙",2);
var otherB=Create("删验丁",3);
Check(store.SetCera(account,control.Id,wallet)!=null,"actual synthetic shared account wallet preparation");
var rosterFrames=Send(8,[]);
var originalRoster=store.ListCharacters(account).ToArray();
CharStore Reopen()=>new(cfg,log,output);
Check(store.Counts()==(1,4) && originalRoster.Select(r=>r.Id).SequenceEqual(new[]{first.Id,control.Id,otherA.Id,otherB.Id}) &&
    originalRoster.Select(r=>r.Slot).SequenceEqual(new[]{0,1,2,3}) && originalRoster.All(r=>CharStore.GetCera(r)==wallet) &&
    session.Selected==null && RosterReply(rosterFrames,originalRoster) &&
    Reopen().ListCharacters(account).SequenceEqual(originalRoster),
    "actual native C5/C8 created four own distinct synthetic roles and primed exact roster/wallet");

(long Rev,int Next,int Wallet,int Accounts,int Roles,string Global,string Account) ReadWorld()
{
    using var dbConn=new MySqlConnection(connection);dbConn.Open();
    using var cmd=new MySqlCommand("SELECT revision,globals_json,(SELECT COUNT(*) FROM cn100_accounts),(SELECT COUNT(*) FROM cn100_characters),(SELECT snapshot_json FROM cn100_accounts WHERE account_id=@account) FROM cn100_world WHERE singleton=1",dbConn);
    cmd.Parameters.AddWithValue("account",account);
    using var reader=cmd.ExecuteReader();
    if(!reader.Read())throw new InvalidOperationException("missing synthetic native world");
    string globals=reader.GetString(1);using var doc=JsonDocument.Parse(globals);
    return(reader.GetInt64(0),doc.RootElement.GetProperty("NextCharId").GetInt32(),
        doc.RootElement.GetProperty("AccountCera").GetProperty(account).GetInt32(),
        reader.GetInt32(2),reader.GetInt32(3),globals,reader.GetString(4));
}
byte[] DeleteRequest(int roleId,string name)
{
    // Existing native C6 contract: U16 exact role identifier, U32 encoded
    // name byte count, then the role name. List position is a different C5/C4 field.
    byte[] text=encoding.GetBytes(name);
    var body=new byte[6+text.Length];
    BinaryPrimitives.WriteUInt16LittleEndian(body,checked((ushort)roleId));
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(2),(uint)text.Length);
    text.CopyTo(body,6);
    return body;
}
var beforeDelete=ReadWorld();
var success=Send(6,DeleteRequest(first.Id,first.Name));
var afterDelete=ReadWorld();
var remaining=originalRoster.Where(r=>r.Id!=first.Id).ToArray();
Check(success.Single(f=>f.Class==1&&f.Op==6).Body.SequenceEqual(new byte[]{1}.Concat(BitConverter.GetBytes((ushort)first.Id)).ToArray()) &&
    RosterReply(success,remaining) && Reopen().ListCharacters(account).SequenceEqual(remaining) &&
    Reopen().FindCharacter(first.Id)==null && store.FindCharacter(first.Id)==null &&
    afterDelete.Rev==beforeDelete.Rev+1 && afterDelete.Next==beforeDelete.Next &&
    afterDelete.Wallet==wallet && afterDelete.Accounts==1 && afterDelete.Roles==3 &&
    afterDelete.Account==beforeDelete.Account &&
    remaining.All(r=>store.FindCharacter(r.Id)==r && Reopen().FindCharacter(r.Id)==r),
    "matched native C6 exact ID/name deletes only requested synthetic role, preserves old ACK/N2 and wallet");

var failures=new List<string>();
foreach(var v in new (int Id,string Name,string Label)[]{
    (control.Id,otherA.Name,"mismatched current role identity"),
    (first.Id,otherB.Name,"stale deleted role identity")})
{
    var priorRoster=store.ListCharacters(account).ToArray();var prior=ReadWorld();
    var response=Send(6,DeleteRequest(v.Id,v.Name));
    var ack=response.Single(f=>f.Class==1&&f.Op==6).Body;
    var after=ReadWorld();var durable=Reopen().ListCharacters(account);
    bool same=priorRoster.SequenceEqual(durable) && priorRoster.SequenceEqual(store.ListCharacters(account));
    Console.WriteLine($"OBS {v.Label}: ack={Convert.ToHexString(ack)} roles={prior.Roles}->{after.Roles} revision={prior.Rev}->{after.Rev} wallet={prior.Wallet}->{after.Wallet} rosterSame={same}");
    if(ack.SequenceEqual(Packets.Fail(20)) && RosterReply(response,priorRoster) &&
        same && prior==after && session.Selected==null)
        Check(true,v.Label+" original failure reply preserves all own role states and account assets");
    else failures.Add(v.Label);
}
Check(Reopen().FindCharacter(control.Id)==originalRoster.Single(r=>r.Id==control.Id) &&
    ReadWorld().Wallet==wallet && store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "unrelated own role and nonzero shared wallet survive in dedicated MySQL without fallback");
if(failures.Count!=0)
    throw new InvalidOperationException("FAIL native C6 inconsistent role identifier/name did not reject: "+string.Join("; ",failures));
Console.WriteLine($"Native character delete identity MySQL: {checks} assertions passed (actual C5/C8/C6, fresh synthetic roles only; no clients or real accounts).");
