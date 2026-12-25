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
string output=Path.GetFullPath(Path.Combine("artifacts","native-single-account-active-role-audit",db.Database));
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


const string account="fixedonlineqa",foreign="fixedonlineforeign";
const long ordinary=3166;
long[] ids=[3033,3034,3035,3036,3037,3262,10100115,10100116,10099773,10099774,10099775,10158124];
long[] shared=[1,2,3,4,15,6,7,8,9,10,11,12],outside=[0,0,0,0,5,0,0,0,0,0,0,0];
CharRow Old(int id,string owner,int slot,long[] counts,int common)
{
    var root=JsonNode.Parse(CharStore.NewState(0,1,0))!.AsObject();
    root["tutorial_finished"]=true;
    root["gold"]=id*1000;
    var inv=new JsonArray(new JsonArray(121,ordinary,common));
    for(int i=0;i<ids.Length;i++)if(counts[i]>0)inv.Add(new JsonArray(363+i,ids[i],counts[i]));
    root["inventory"]=inv;
    return new CharRow(id,owner,slot,"同在线审"+id,1,0,root.ToJsonString());
}
var rows=new[]{Old(1,account,0,shared,31),Old(2,account,1,new long[12],47),
    Old(3,foreign,0,outside,53)};
string Password(string owner)=>"synthetic-live-shared-"+owner;
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=new[]{account,foreign}.Select(owner=>new AccountRow(owner,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword(Password(owner)))).ToArray(),
    Characters=rows,NextCharId=4
}));
CharStore Reload()=>new(cfg,log,output);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
string RawRole(int id)
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT snapshot_json FROM cn100_characters WHERE character_id=@id",sql);
    cmd.Parameters.AddWithValue("@id",id);return (string)cmd.ExecuteScalar()!;
}
string RawWorld()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT globals_json FROM cn100_world WHERE singleton=1",sql);
    return (string)cmd.ExecuteScalar()!;
}
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
long[] ReadPool(CharRow row)=>ids.Select(id=>Held(row,id)).ToArray();
bool PoolBoth(long[] expected)=>ReadPool(Durable(1)).SequenceEqual(expected)&&ReadPool(Durable(2)).SequenceEqual(expected);
string Fingerprint()=>JsonSerializer.Serialize(new{Revision=Revision(),World=RawWorld(),Roles=rows.Select(r=>RawRole(r.Id)).ToArray()});
bool Ordinary()=>rows.All(r=>Held(Durable(r.Id),ordinary)==Held(r,ordinary)&&CharStore.GetGold(Durable(r.Id))==CharStore.GetGold(r));
Check(PoolBoth(shared)&&ReadPool(Durable(3)).SequenceEqual(outside)&&Ordinary(),"fresh migrated canonical shared pool and foreign control");
var pending=new AuthPending();
var game=new GameServer(cfg,store,log,pending);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
var current=typeof(GameServer).GetMethod("CurrentPlayer",instance)!;
bool Live(GameSession session)=>(bool)current.Invoke(game,[session])!;
using var memA=new MemoryStream();
using var memB=new MemoryStream();
using var memC=new MemoryStream();
GameSession Session(MemoryStream stream)=>new(){IsLoopback=true,Stream=stream,Phase="CharacterList",GamePort=10019};
var a=Session(memA);var b=Session(memB);var c=Session(memC);
List<Frame> Drain(GameSession session)
{
    var stream=(MemoryStream)session.Stream!;
    stream.Position=0;var frames=new List<Frame>();
    while(stream.Position<stream.Length)
    {
        var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add(new(raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    stream.SetLength(0);stream.Position=0;return frames;
}
List<Frame> Send(GameSession session,ushort op,byte[] body)
{
    // Preserve asynchronous sibling notifications already queued in this
    // isolated session buffer; never erase them before parsing.
    var stream=(MemoryStream)session.Stream!;stream.Position=stream.Length;
    ((Task)dispatch.Invoke(game,[stream,session,"127.0.0.1",op,body])!).GetAwaiter().GetResult();
    return Drain(session);
}
bool Ack(List<Frame> frames,ushort op)=>frames.Any(x=>x.Class==1&&x.Op==op&&x.Body.Length>0&&x.Body[0]==1);
byte[] LoginBody(string owner)
{
    var body=new List<byte>();
    void Blob(byte[] data){Wire.PutU32(body,(uint)data.Length);body.AddRange(data);}
    Blob(Encoding.ASCII.GetBytes(owner));body.Add(0);Blob([]);body.Add(0);Blob([]);Blob(new byte[512]);
    Wire.PutU32(body,0);Wire.PutU32(body,0);Wire.PutU32(body,0);Wire.PutU16(body,0);
    return body.ToArray();
}
void Login(GameSession s,string owner,string mac)
{
    // Only test-local account credentials from the synthetic import. Use the
    // original verifier and one-use pending registry, then actual C585/C1/C8;
    // never assign Authed/Account or inject online membership.
    Check(AccountCredentials.Verify(store,owner,Password(owner)),"real verifier accepts synthetic credentials "+owner);
    pending.Set(owner,mac);
    var report=new byte[20];Encoding.ASCII.GetBytes(mac).CopyTo(report,8);
    Send(s,585,report);
    Check(s.Authed&&s.Account==owner&&s.Selected==null,"actual C585 consumes its own verified pending entry "+owner);
    var login=LoginBody(owner);
    Check(LoginRequest.Parse(login).MidText==owner&&Ack(Send(s,1,login),1),"actual C1 confirms same authenticated synthetic owner "+owner);
    var roster=Send(s,8,[]);
    Check(roster.Any(f=>f.Class==0&&f.Op==2)&&s.Roster.Count==(owner==account?2:1),"actual C8 original roster for owner "+owner);
}
byte[] Request(uint item,uint qty=1)
{
    var body=new byte[17];BitConverter.GetBytes(item).CopyTo(body,0);BitConverter.GetBytes(qty).CopyTo(body,4);
    BitConverter.GetBytes(15u).CopyTo(body,8);BitConverter.GetBytes(2u).CopyTo(body,12);return body;
}
byte[] AreaRequest(byte area)
{
    var body=new byte[10];BitConverter.GetBytes(38u).CopyTo(body,0);body[4]=area;
    BitConverter.GetBytes((ushort)450).CopyTo(body,5);BitConverter.GetBytes((ushort)234).CopyTo(body,7);body[9]=5;
    return body;
}
List<Frame> Select(GameSession session,int id)
{
    int index=session.Roster.FindIndex(row=>row.Id==id);
    if(index<0)throw new InvalidOperationException("Synthetic owned role absent.");
    var frames=Send(session,4,BitConverter.GetBytes((ushort)index));
    Check(Ack(frames,4)&&session.Selected?.Id==id&&session.Phase=="Town", "actual C4 selects original synthetic role "+id);
    Check(session.Town==38&&session.Area==1&&CharStore.SeriaShopRoom(session.Town,session.Area,
        session.SpecialRunKind,session.SpecialRunPartyId,false),"actual selected ordinary Seria room "+id);
    return frames;
}
byte[][] MainRows(List<Frame> frames)
{
    var candidates=frames.Where(f=>f.Class==0&&f.Op==13&&f.Body.Length>=5&&f.Body[0]==0&&
        f.Body.Length==5+153*BitConverter.ToUInt16(f.Body,3)).ToArray();
    if(candidates.Length==0)throw new InvalidOperationException("Missing original N13 main container.");
    var body=candidates[0].Body;
    return Enumerable.Range(0,BitConverter.ToUInt16(body,3)).Select(i=>body.AsSpan(5+153*i,153).ToArray()).ToArray();
}
bool FullRow(byte[] row,int slot,long item,long count)=>
    row.AsSpan().SequenceEqual(Packets.UpdateItem14(slot,item,count).AsSpan(3));
bool WirePool(List<Frame> frames,long[] expected)
{
    var rows=MainRows(frames);
    for(int i=0;i<ids.Length;i++)
    {
        var found=rows.Where(r=>BitConverter.ToUInt16(r,0)==363+i).ToArray();
        if(expected[i]==0){if(found.Length!=0)return false;}
        else if(found.Length!=1||!FullRow(found[0],363+i,ids[i],expected[i]))return false;
    }
    return true;
}
bool WireDelta(List<Frame> frames,int slot,long item,long count)=>
    frames.Any(f=>f.Class==0&&f.Op==14&&f.Body.AsSpan().SequenceEqual(Packets.UpdateItem14(slot,item,count)));
bool WirePurchase(List<Frame> frames,CharRow after,uint item)
{
    var ack=frames.FirstOrDefault(f=>f.Class==1&&f.Op==21&&f.Body.Length>0&&f.Body[0]==1);
    if(ack==null||ack.Body.Length!=171)return false;
    int target=CharStore.FixedCubeSlot(item);
    return ack.Body.AsSpan(17,153).SequenceEqual(Packets.UpdateItem14(target,item,Held(after,item)).AsSpan(3))&&
        WireDelta(frames,target,item,Held(after,item))&&
        WireDelta(frames,367,Held(after,3037)==0?uint.MaxValue:3037,Held(after,3037));
}

// Two independently verified connections may hold rosters, but only
// one role from the same account may enter the game at a time.
Login(a,account,"020000000001");var initA=Select(a,1);
Login(b,account,"020000000002");
Login(c,foreign,"020000000003");var initC=Select(c,3);
Check(Live(a)&&Live(c)&&!Live(b)&&game.IsOnline(1)&&!game.IsOnline(2)&&game.IsOnline(3)&&
    WirePool(initA,shared)&&WirePool(initC,outside),
    "first same-account role and independent owner online with exact original N13 pools");
Drain(a);Drain(b);Drain(c);
int bIndex=b.Roster.FindIndex(row=>row.Id==2);
Check(bIndex>=0,"second verified roster contains its own sibling");
var aBefore=a.Selected;var outsideBefore=c.Selected;
string deniedBefore=Fingerprint();
var rejected=Send(b,4,BitConverter.GetBytes((ushort)bIndex));
bool Denied4(List<Frame> frames)=>frames.Any(f=>f.Class==1&&f.Op==4&&f.Body.SequenceEqual(Packets.Fail(20)));
Check(Denied4(rejected)&&!Ack(rejected,4)&&b.Selected==null&&!Live(b)&&
    Live(a)&&a.Selected==aBefore&&game.IsOnline(1)&&!game.IsOnline(2)&&
    Live(c)&&c.Selected==outsideBefore&&Fingerprint()==deniedBefore,
    "second authenticated same-account C4 rejected before any role/world write or active-session change");
var forbidden=Send(b,21,Request(3033));
Check(!Ack(forbidden,21)&&Fingerprint()==deniedBefore&&!Live(b)&&Live(a),
    "rejected connection cannot use its owned roster or shared balance without a live selected role");
Send(b,8,[]);
deniedBefore=Fingerprint();
var rejectedAgain=Send(b,4,BitConverter.GetBytes((ushort)b.Roster.FindIndex(row=>row.Id==2)));
Check(Denied4(rejectedAgain)&&Fingerprint()==deniedBefore&&!Live(b)&&Live(a)&&game.IsOnline(1),
    "fresh C8 and repeated selection cannot bypass account ownership");
var originalCargo=store.AccountCargoSnapshot(account);string foreignRaw=RawRole(3);
var paidA=Send(a,21,Request(3033));
shared[4]-=5;shared[0]++;
Check(Ack(paidA,21)&&WirePurchase(paidA,Durable(1),3033)&&PoolBoth(shared)&&Ordinary(),
    "only active A can execute original shared C21, sibling durable view follows account pool");
Check(!Drain(b).Any(f=>f.Class==0&&f.Op==14&&f.Body.Length>=5&&BitConverter.ToUInt16(f.Body,3) is >=363 and <=374)&&
    !Drain(c).Any(f=>f.Class==0&&f.Op==14&&f.Body.Length>=5&&BitConverter.ToUInt16(f.Body,3) is >=363 and <=374)&&
    RawRole(3)==foreignRaw&&ReadPool(Durable(3)).SequenceEqual(outside),
    "no shared balance notification to rejected connection or foreign owner");
var returnedA=Send(a,7,[]);
Check(Ack(returnedA,7)&&a.Selected==null&&!Live(a)&&!game.IsOnline(1)&&!game.IsOnline(2),
    "normal original C7 releases first account active role");
Send(b,8,[]);var initB=Select(b,2);
Check(Live(b)&&!Live(a)&&game.IsOnline(2)&&!game.IsOnline(1)&&WirePool(initB,shared),
    "second authenticated connection may select its different sibling only after original release, exact N13 reads earned balance");
var paidB=Send(b,21,Request(3034));shared[4]-=5;shared[1]++;
Check(Ack(paidB,21)&&WirePurchase(paidB,Durable(2),3034)&&PoolBoth(shared)&&Ordinary(),
    "now legitimate B consumption commits to same account pool exactly once");
Send(a,8,[]);string aRetry=Fingerprint();
var oldReconnect=Send(a,4,BitConverter.GetBytes((ushort)a.Roster.FindIndex(r=>r.Id==1)));
Check(Denied4(oldReconnect)&&Fingerprint()==aRetry&&!Live(a)&&Live(b)&&game.IsOnline(2),
    "formerly released older connection cannot reclaim account while newer sibling active");
Check(Ack(Send(b,7,[]),7)&&!Live(b)&&!game.IsOnline(2),"newer connection can release through original C7");
Send(b,8,[]);var nextSameSession=Select(b,1);
Check(Live(b)&&game.IsOnline(1)&&!game.IsOnline(2)&&WirePool(nextSameSession,shared),
    "normal same-session C7/C8/C4 switch to other role remains valid and shares exact pool");
var unregister=typeof(GameServer).GetMethod("UnregisterOnline",instance)!;
string lateBefore=Fingerprint();
int[] lateRemoved=(int[])unregister.Invoke(game,[a])!;
Check(lateRemoved.Length==0&&Fingerprint()==lateBefore&&Live(b)&&game.IsOnline(1)&&!game.IsOnline(2),
    "actual late old-session disconnect cleanup cannot remove newer session now owning the identical role ID");
var last=Send(b,21,Request(3035));shared[4]-=5;shared[2]++;
Check(Ack(last,21)&&WirePurchase(last,Durable(1),3035)&&PoolBoth(shared)&&WireDelta(last,367,uint.MaxValue,0),
    "legitimately switched active role consumes last shared crystals once and emits original zero row");
string emptyBalanceFingerprint=Fingerprint();var noStock=Send(b,21,Request(3036));
Check(!Ack(noStock,21)&&Fingerprint()==emptyBalanceFingerprint,"depleted original shared balance cannot be spent twice");
Check(Ack(Send(b,7,[]),7)&&!Live(b)&&!game.IsOnline(1),"release before simultaneous new login selection");

using var memD=new MemoryStream();using var memE=new MemoryStream();
var d=Session(memD);var e=Session(memE);
Login(d,account,"020000000004");Login(e,account,"020000000005");
int indexD=d.Roster.FindIndex(r=>r.Id==1),indexE=e.Roster.FindIndex(r=>r.Id==2);
List<Frame>? resultD=null,resultE=null;
Parallel.Invoke(()=>resultD=Send(d,4,BitConverter.GetBytes((ushort)indexD)),
                ()=>resultE=Send(e,4,BitConverter.GetBytes((ushort)indexE)));
Check(resultD!=null&&resultE!=null&&Ack(resultD,4)!=Ack(resultE,4)&&
    (Ack(resultD,4)?Denied4(resultE):Denied4(resultD))&&Live(d)!=Live(e)&&
    game.IsOnline(1)!=game.IsOnline(2)&&Live(c)&&game.IsOnline(3),
    "actual simultaneous authenticated C4 selects exactly one same-account winner; independent owner unaffected");
var winner=Live(d)?d:e;var loser=Live(d)?e:d;
var winnersFrames=Live(d)?resultD!:resultE!;
Check(loser.Selected==null&&WirePool(winnersFrames,shared)&&PoolBoth(shared)&&Ordinary()&&
    RawRole(3)==foreignRaw&&ReadPool(Durable(3)).SequenceEqual(outside)&&
    JsonNode.DeepEquals(originalCargo,Reload().AccountCargoSnapshot(account)),
    "one winner has exact current pool, rejected role remains unselected and all ordinary/foreign/cargo assets preserved");
string staleLoser=Fingerprint();
int[] noRelease=(int[])unregister.Invoke(game,[loser])!;
Check(noRelease.Length==0&&Fingerprint()==staleLoser&&Live(winner),
    "rejected simultaneous connection disconnect cannot release active winner");
Check(Ack(Send(winner,7,[]),7)&&!game.IsOnline(1)&&!game.IsOnline(2)&&Live(c)&&store.ValidateDb().Ok,
    "winning session normal release completes cleanly; independent owner remains online and MySQL validates");
Console.WriteLine($"Native single account active role MySQL: {checks} actual assertions passed.");
internal sealed record Frame(byte Class,ushort Op,byte[] Body);
