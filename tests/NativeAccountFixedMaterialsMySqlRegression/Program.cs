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
string output=Path.GetFullPath(Path.Combine("artifacts","native-account-fixed-materials-audit",db.Database));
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


int defects=0;
void Expect(bool value,string label)
{
    if(value){checks++;Console.WriteLine("PASS "+label);}
    else{defects++;Console.WriteLine("RED "+label);}
}
const string account="fixedpoolqa", foreign="fixedforeignqa", raceAccount="fixedraceqa";
long[] ids=[3033,3034,3035,3036,3037,3262,10100115,10100116,10099773,10099774,10099775,10158124];
const long ordinary=3166;
long[] aCounts=[2,3,4,5,12,7,8,9,10,11,12,13];
long[] bCounts=[5,6,7,8,3,10,11,12,13,14,15,16];
long[] cCounts=[1,2,3,4,3,6,7,8,9,10,11,12];
long[] dCounts=[0,0,0,0,5,0,0,0,0,0,0,0];
long[] eCounts=new long[12];
long[] pool=aCounts.Zip(bCounts,(a,b)=>a+b).ToArray();
Check(ids.Select(CharStore.FixedCubeSlot).SequenceEqual(Enumerable.Range(363,12))&&
    ids.All(id=>CharStore.CategoryRange(id)==(CharStore.FixedCubeSlot(id),CharStore.FixedCubeSlot(id)))&&
    CharStore.FixedCubeSlot(ordinary)<0&&CharStore.FixedCubeSlot(490023249)<0,
    "source exact native six crystals and six souls slots 363..374; ordinary material and non-pool soul-like item excluded");
CharRow OldRole(int id,string owner,int slot,long[] counts,int common)
{
    // Legal old native save: existing independent character balances, no locks,
    // no malformed/alternate slots, no hidden expiry or equipment metadata.
    var root=JsonNode.Parse(CharStore.NewState(0,1,0))!.AsObject();
    root["tutorial_finished"]=true;
    root["gold"]=id*1000;
    var inv=new JsonArray();
    if(common>0)inv.Add(new JsonArray(121,ordinary,common));
    for(int i=0;i<ids.Length;i++)
        if(counts[i]>0)inv.Add(new JsonArray(363+i,ids[i],counts[i]));
    root["inventory"]=inv;
    return new CharRow(id,owner,slot,"共享审"+id,1,0,root.ToJsonString());
}
var rows=new[]{OldRole(1,account,0,aCounts,31),OldRole(2,account,1,bCounts,47),
    OldRole(3,foreign,0,cCounts,53),OldRole(4,raceAccount,0,dCounts,0),OldRole(5,raceAccount,1,eCounts,0)};
Check(rows.All(row=>CharStore.GetInventory(row).All(i=>CharStore.AllowedBagPosition(row,i.ItemId,i.Slot)&&
    !CharStore.LockedInBag(row,i.Slot))),
    "all old import rows are valid original bag locations with no locked or abnormal input");
var rawSource=new
{
    Accounts=new[]{account,foreign,raceAccount}.Select(a=>new AccountRow(a,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-fixed-materials-"+a))).ToArray(),
    Characters=rows,NextCharId=6
};
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(rawSource));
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
    cmd.Parameters.AddWithValue("@id",id);
    return (string)cmd.ExecuteScalar()!;
}
string RawWorld()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT globals_json FROM cn100_world WHERE singleton=1",sql);
    return (string)cmd.ExecuteScalar()!;
}
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
long[] ReadPool(CharRow row)=>ids.Select(id=>Held(row,id)).ToArray();
bool PoolRole(int id,long[] expected)=>ReadPool(Durable(id)).SequenceEqual(expected);
bool PoolBoth(long[] expected)=>PoolRole(1,expected)&&PoolRole(2,expected);
string Fingerprint()=>JsonSerializer.Serialize(new{Revision=Revision(),World=RawWorld(),Roles=rows.Select(x=>RawRole(x.Id)).ToArray()});
bool Ordinary()
{
    return Held(Durable(1),ordinary)==31&&Held(Durable(2),ordinary)==47&&Held(Durable(3),ordinary)==53&&
        CharStore.GetGold(Durable(1))==1000&&CharStore.GetGold(Durable(2))==2000&&CharStore.GetGold(Durable(3))==3000;
}
Check(store.Counts()==(3,5)&&store.ValidateDb().Ok&&Ordinary()&&PoolRole(3,cCounts),
    "actual isolated native import preserves independent other-account pool and ordinary per-character material and wallet controls");
var initialCargo=store.AccountCargoSnapshot(account);
long initialReadRevision=Revision();
Expect(PoolBoth(pool),"old independent canonical balances migrate and both same-account roles read the sum exactly once");
Console.WriteLine($"OBS imported A=[{string.Join(",",ReadPool(Durable(1)))}] B=[{string.Join(",",ReadPool(Durable(2)))}] expected=[{string.Join(",",pool)}] revision={Revision()}");
Expect(PoolBoth(pool)&&Revision()==initialReadRevision&&PoolBoth(pool)&&Revision()==initialReadRevision,
    "separate fresh store reopen reads same shared balances without repeating migration or writing");
Check(JsonNode.DeepEquals(initialCargo,Reload().AccountCargoSnapshot(account)),"ordinary account warehouse remains distinct");
var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
using var memory=new MemoryStream();
using var outsideMemory=new MemoryStream();
var player=new GameSession{Authed=true,Account=account,Roster=store.ListCharacters(account),
    Stream=memory,Phase="Roster",GamePort=10019};
var outsider=new GameSession{Authed=true,Account=foreign,Roster=store.ListCharacters(foreign),
    Stream=outsideMemory,Phase="Roster",GamePort=10019};
List<Frame> Send(GameSession session,ushort op,byte[] body)
{
    var stream=(MemoryStream)session.Stream!;
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,session,"synthetic-account-fixed-materials",op,body])!).GetAwaiter().GetResult();
    stream.Position=0;var response=new List<Frame>();
    while(stream.Position<stream.Length)
    {
        var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        response.Add(new(raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return response;
}
bool Ack(List<Frame> frames,ushort op)=>frames.Any(x=>x.Class==1&&x.Op==op&&x.Body.Length>0&&x.Body[0]==1);
bool SaleFail(List<Frame> frames)=>frames.Any(x=>x.Class==1&&x.Op==21&&x.Body.SequenceEqual(new byte[]{0,4,0}));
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
    session.Roster=store.ListCharacters(session.Account);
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
var selectedA=Select(player,1);
Check(WirePool(selectedA,ReadPool(Durable(1))),"actual C4/N13 emits exact canonical fixed rows and original zero attributes for A");
Expect(WirePool(selectedA,pool),"A original N13 projects entire shared account pool after legacy migration");
var foreignStart=Select(outsider,3);
Check(WirePool(foreignStart,cCounts),"cross-account original N13 exposes only its own exact pool");
string foreignRaw=RawRole(3);
string beforeWrong=Fingerprint();
var wrongArea=Send(player,36,AreaRequest(0));
Check(player.Town==38&&player.Area==0,"actual C36 changes ordinary area for invalid purchase control");
beforeWrong=Fingerprint();
var wrong=Send(player,21,Request(3033));
Check(SaleFail(wrong)&&Fingerprint()==beforeWrong,"wrong area original C21 rejected without any durable mutation");
Send(player,36,AreaRequest(1));
Check(player.Area==1,"actual C36 restores legitimate Seria room");
var oldA=Durable(1);
var paidA=Send(player,21,Request(3033));
var afterA=Durable(1);
Check(Ack(paidA,21)&&Held(afterA,3037)==Held(oldA,3037)-5&&Held(afterA,3033)==Held(oldA,3033)+1&&
    WirePurchase(paidA,afterA,3033)&&Ordinary(),"actual legal C21 spends 5 clear crystals and grants 1 red crystal with full original ACK and exact N14 rows");
pool[4]-=5;pool[0]++;
Expect(PoolBoth(pool),"one C21 purchase updates shared source and output once for both account roles");
Console.WriteLine($"OBS after A C21 A=[{string.Join(",",ReadPool(Durable(1)))}] B=[{string.Join(",",ReadPool(Durable(2)))}] expected=[{string.Join(",",pool)}]");
Send(player,7,[]);
var selectedB=Select(player,2);
Check(WirePool(selectedB,ReadPool(Durable(2))),"actual C4/N13 original fixed rows reflect authoritative second-role view");
Expect(WirePool(selectedB,pool),"switch to B projects exact account-wide C21 balances, not character-local old seed");
var beforeB=Durable(2);
long bRevision=Revision();
var paidB=Send(player,21,Request(3034));
var afterB=Durable(2);
bool bSuccess=Ack(paidB,21);
Expect(bSuccess&&Held(afterB,3037)==Held(beforeB,3037)-5&&Held(afterB,3034)==Held(beforeB,3034)+1&&
    WirePurchase(paidB,afterB,3034)&&Revision()>bRevision,
    "B actual original C21 may use shared clear crystals earned/held by A, with exact ACK and N14");
if(!bSuccess)Check(SaleFail(paidB)&&Revision()==bRevision&&Durable(2)==beforeB,
    "observed baseline rejects insufficient local second-role materials with no debit");
pool[4]-=5;pool[1]++;
Expect(PoolBoth(pool),"B consumption and reward update the same single account ledger");
Console.WriteLine($"OBS after B C21 success={bSuccess} A=[{string.Join(",",ReadPool(Durable(1)))}] B=[{string.Join(",",ReadPool(Durable(2)))}] expected=[{string.Join(",",pool)}]");
Send(player,7,[]);
var switchedA=Select(player,1);
Expect(WirePool(switchedA,pool),"return to A sees B's exact native C21 changes");
var oldLast=Durable(1);
var lastPaid=Send(player,21,Request(3035));
var afterLast=Durable(1);
Check(Ack(lastPaid,21)&&Held(afterLast,3037)==Held(oldLast,3037)-5&&
    Held(afterLast,3035)==Held(oldLast,3035)+1&&WirePurchase(lastPaid,afterLast,3035),
    "actual A third C21 original source and output delta are internally consistent");
pool[4]-=5;pool[2]++;
Expect(PoolBoth(pool)&&WireDelta(lastPaid,367,uint.MaxValue,0),
    "last shared clear crystals reach zero on both roles and original N14 MAX item/zero clears native slot367");
Send(player,7,[]);
var aZero=Select(player,1);
Expect(WirePool(aZero,pool),"zero-count shared material does not emit a fake N13 row");
string noFunds=Fingerprint();
var zeroDenied=Send(player,21,Request(3036));
Check(SaleFail(zeroDenied)&&Fingerprint()==noFunds,"insufficient balance original C21 cannot change any role or shared ledger");
Send(player,7,[]);
string foreignBefore=Fingerprint();
var foreignDenied=Send(outsider,21,Request(3036));
Check(SaleFail(foreignDenied)&&Fingerprint()==foreignBefore&&RawRole(3)==foreignRaw&&PoolRole(3,cCounts),
    "foreign account cannot consume sibling-account wealth or leak fixed spending");
Send(outsider,7,[]);
foreignRaw=RawRole(3); // Account owner may have ordinary logout bookkeeping.

// This is the actual production add transition used by incoming items,
// not a raw SQL write or a fabricated user reward.
var add=store.AddInventoryItem(account,2,10100115,2);
Check(add.Row!=null&&add.Slot==369&&Held(Durable(2),10100115)>=2,"actual ordinary native grant to B uses proper fixed soul slot369");
pool[6]+=2;
Expect(PoolBoth(pool),"actual soul grant is visible to sibling account role exactly once");
var newRole=store.CreateCharacter(account,"共享新角色",0,2,0);
Check(newRole!=null&&newRole.Id>5&&Held(newRole,ordinary)==0,"actual newly created role retains its own empty ordinary material bag");
Expect(ReadPool(Durable(newRole!.Id)).SequenceEqual(pool)&&PoolBoth(pool),
    "new same-account role sees existing account pool without cloning or re-summing");
var reopenRevision=Revision();
Expect(PoolBoth(pool)&&ReadPool(Durable(newRole.Id)).SequenceEqual(pool)&&Revision()==reopenRevision&&
    PoolBoth(pool)&&Revision()==reopenRevision,"fresh store reopen cannot repeat migration or duplicate grants");

// A genuine same-account scarce-material race through the existing native
// transaction entry point, not a public listener or actual client sessions.
long[] raceExpected=dCounts.ToArray();
Expect(PoolRole(4,raceExpected)&&PoolRole(5,raceExpected),"same-account race starts from the identical single pool of five");
var d=store.FindCharacter(4)!;var e=store.FindCharacter(5)!;
bool winD=false,winE=false;
Parallel.Invoke(()=>winD=store.BuySeriaShopItem(d,3033,1)!=null,
    ()=>winE=store.BuySeriaShopItem(e,3033,1)!=null);
Check(winD!=winE,"one scarce-material transaction succeeds and one refuses; no double spend");
raceExpected[4]=0;raceExpected[0]=1;
Expect(PoolRole(4,raceExpected)&&PoolRole(5,raceExpected),
    "after concurrent attempts both durable views show exactly one output and one exhausted shared payment");
Check(Ordinary()&&PoolRole(3,cCounts)&&RawRole(3)==foreignRaw&&
    JsonNode.DeepEquals(initialCargo,Reload().AccountCargoSnapshot(account)),
    "other-account raw role, all ordinary material/gold and separate account warehouse unchanged");
Console.WriteLine($"Native fixed account materials MySQL: {checks} controls/contracts passed; {defects} failed expectations.");
if(defects!=0)throw new InvalidOperationException("FAIL original same-account crystal/soul shared-pool contract");
internal sealed record Frame(byte Class,ushort Op,byte[] Body);
