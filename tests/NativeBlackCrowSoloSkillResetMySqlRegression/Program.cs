using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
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
if(db.Server!="127.0.0.1" || db.Port!=33360 ||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") ||
    db.UserID!="cn100_audit" || string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
using(var conn=new MySqlConnection(connection))
{
    conn.Open();
    using var version=new MySqlCommand("SELECT VERSION()",conn);
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"",@"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("MySQL 8.4.13 audit instance required.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",conn);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)throw new InvalidOperationException("New empty audit schema required.");
}
string root=Path.GetFullPath(Path.Combine("artifacts","native-blackcrow-skill-reset-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql"||store.Counts()!=(0,0)||GmPanelRates.FreeFatigue||GmPanelRates.UnlimitedEntries)
    throw new InvalidOperationException("Expected fresh MySQL and ordinary native entry rules.");
// Channel 73 is the original BlackCrow selector, hosted at group 107.
var table=new ChannelTable(ChannelTable.DefaultScript()+"""
    
    [server]
    107
    1 `黑鸦之境` 73 `[blackpurgatory]` 0 0 0 0 0 0 0 0 0 0 0 `Lv.100~100`
    [/server]
    """);
var game=new GameServer(cfg,store,log,table:table);
int port=table.Endpoints.Single(e=>e.Def.Group==107&&e.Def.Type==73).Port;
const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",flags)!;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
var hub=(PartyHub)typeof(GameServer).GetField("_parties",flags)!.GetValue(game)!;
int sequence=0,passed=0;
var failures=new List<string>();
void Check(bool ok,string label)
{
    if(ok){passed++;Console.WriteLine("PASS "+label);}
    else{failures.Add(label);Console.WriteLine("FAIL "+label);}
}
void Require(bool ok,string label)
{
    Check(ok,label);
    if(!ok)throw new InvalidOperationException("Fixture failed: "+label);
}
long Revision()
{
    using var read=new MySqlConnection(connection);read.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",read);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
CharRow[] Snapshot(GameSession[] players)
{
    var reader=new CharStore(cfg,log,root);
    return players.Select(p=>reader.FindCharacter(p.Selected!.Id)!).ToArray();
}
GameSession Role()
{
    string account="crowreset"+(++sequence);
    if(!store.CreateAccount(account,"synthetic-crow-reset-only"))throw new InvalidOperationException("account fixture");
    var row=store.CreateCharacter(account,"鸦审"+sequence,0,0,0)!;
    row=store.SetLevel(account,row.Id,100)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    row=store.SetFatigue(account,row.Id,156)!;
    var p=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Stream=new MemoryStream(),Phase="Town",
        Town=85,Area=1,GamePort=port,X=500,Y=230,Dir=5};
    if(!online.TryAdd(row.Id,p))throw new InvalidOperationException("duplicate synthetic role");
    return p;
}
List<(byte Class,ushort Op,byte[] Body)> Read(GameSession p)
{
    var stream=(MemoryStream)p.Stream!;stream.Position=0;
    var output=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        output.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return output;
}
Dictionary<int,List<(byte Class,ushort Op,byte[] Body)>> Send(GameSession[] people,GameSession sender,ushort op,byte[] body)
{
    foreach(var p in people){var stream=(MemoryStream)p.Stream!;stream.SetLength(0);stream.Position=0;}
    ((Task)dispatch.Invoke(game,[sender.Stream,sender,"synthetic-native-crow-reset",op,body,null,null])!).GetAwaiter().GetResult();
    return people.ToDictionary(p=>p.Selected!.Id,Read);
}
bool Reply(List<(byte Class,ushort Op,byte[] Body)> fs,ushort op,bool success)=>
    fs.Count(f=>f.Class==1&&f.Op==op)==1&&fs.Single(f=>f.Class==1&&f.Op==op).Body is {Length:>0} response&&
    response[0]==(success?1:0);
bool Has(List<(byte Class,ushort Op,byte[] Body)> fs,ushort op)=>fs.Any(f=>f.Class==0&&f.Op==op);
byte[] Select(uint dungeon)
{
    var b=new byte[25];BitConverter.GetBytes(dungeon).CopyTo(b,0);b[4]=2;return b;
}
byte[] Death(uint actor){var b=new byte[38];BitConverter.GetBytes(actor).CopyTo(b,0);return b;}
void Begin(GameSession[] people,bool solo)
{
    var leader=people[0];var before=Snapshot(people);
    if(!solo)
    {
        // Existing, legitimate party fixture from the native raid regression.
        uint party=0;foreach(var p in people){party=hub.Join(party,p.Account!,(uint)p.Selected!.Id).PartyId;p.PartyId=party;}
    }
    var opened=solo?Send(people,leader,1851,[]):Send(people,leader,16,Select(BlackCrowRun.Weekly));
    uint id=solo?BlackCrowRun.Solo:BlackCrowRun.Weekly;
    var run=leader.BlackCrow;
    Require(run!=null&&run.EntryDungeon==id&&run.Mode==(solo?6:0)&&
        people.All(p=>ReferenceEquals(p.BlackCrow,run)&&p.SpecialRunKind==11&&
            p.SpecialRunMembers==people.Length&&p.MapId==run.FirstMap&&p.Phase=="DungeonSelect"&&
            CharStore.CrowPaid(p.Selected!,run,open:true))&&
        (solo?Reply(opened[leader.Selected!.Id],1851,true):
            people.All(p=>Reply(opened[p.Selected!.Id],16,true))),
        (solo?"solo":"party")+" production paid native entry and run at first room");
    var after=Snapshot(people);
    Require(after.Select((r,i)=>CharStore.GetFatigue(r)==CharStore.GetFatigue(before[i])-BlackCrowRun.FatigueCost).All(x=>x)&&
        after.All(r=>{var c=CharStore.GetDungeonCounts(r,DateTimeOffset.UtcNow);return c.BlackCrowDaily==1&&c.BlackCrowWeekly==1;}),
        "actual native original fatigue and entry counters persisted for this roster");
}
void Load(GameSession[] people,uint map)
{
    foreach(var p in people)
    {
        var fs=Send(people,p,37,[])[p.Selected!.Id];
        Require(Reply(fs,37,true)&&Has(fs,30)&&p.Phase=="Dungeon"&&p.MapId==map&&p.SpecialPeerReadyMap==map,
            "actual C37 loads original room "+map+" owner "+p.Selected.Id);
    }
}
void Clear(GameSession[] people)
{
    var p=people[0];var run=p.BlackCrow!;uint map=p.MapId;
    // Real resource placements, no fabricated enemy or room flags; the
    // optional MOD-induced guest is deliberately not enabled in this audit.
    Require(run.Encounter(map)==null,"no optional invasion guest in original audit room "+map);
    var actors=Packets.BaseRoomMonsters(map).Where(a=>a.Item5!=1&&!Packets.IsExtendedFriend(map,a.Item1)&&!run.IsRescueTrigger(a.Item2)).ToArray();
    foreach(var a in actors)
    {
        var fs=Send(people,p,39,Death(a.Item1));
        Require(people.All(m=>Has(fs[m.Selected!.Id],38)&&m.KilledByMap.TryGetValue(map,out var dead)&&dead.Contains(a.Item1)),
            "native placed synthetic enemy report "+map+"/"+a.Item1+" once for actual roster");
    }
}
bool Action(GameSession[] people,GameSession p,byte[] body,bool success,string label)
{
    var before=Snapshot(people);long revision=Revision();var run=p.BlackCrow;
    int kills=p.Kills;uint map=p.MapId;
    var fs=Send(people,p,1853,body)[p.Selected!.Id];
    bool exact=success?Reply(fs,1853,true)&&fs.Single(f=>f.Class==1&&f.Op==1853).Body.SequenceEqual(new byte[]{1,1,0,0,0}):
        Reply(fs,1853,false)&&fs.Single(f=>f.Class==1&&f.Op==1853).Body.SequenceEqual(Packets.Fail(20));
    Check(exact,label);
    Check(Revision()==revision&&Snapshot(people).SequenceEqual(before)&&
        people.Select(m=>m.Selected).SequenceEqual(before)&&ReferenceEquals(p.BlackCrow,run)&&
        p.MapId==map&&p.Kills==kills&&!p.SettlementStarted&&!Has(fs,31),
        label+" keeps durable role, revision, combat and settlement unchanged");
    return Reply(fs,1853,true);
}
void Reach(GameSession[] people,bool solo)
{
    Begin(people,solo);
    var p=people[0];var run=p.BlackCrow!;
    Load(people,run.FirstMap);
    Action(people,p,[],false,"wrong initial room reset rejected");
    // Exact directed path in BlackCrowRoutes.Pvf.cs for both mode0 and mode6.
    // RoomAt selects the actual original placed map of this run's rolled maze.
    foreach(var (x,y) in new (byte,byte)[]{(1,2),(3,2),(3,1),(6,2),(8,2),(8,1),(9,1),(10,1)})
    {
        Clear(people);
        uint target=run.RoomAt(x,y).MapId;
        Require(target!=0&&run.CanMove(p.MapId,x,y),"actual original directed door to "+target);
        var request=new byte[64];request[0]=x;request[1]=y;
        var fs=Send(people,p,45,request);
        Require(people.All(m=>Reply(fs[m.Selected!.Id],45,true)&&Has(fs[m.Selected.Id],29)&&m.MapId==target&&
            m.Phase=="Dungeon"&&m.SpecialPeerReadyMap==0),"actual native C45 changes original room "+target);
        if(x==10&&y==1)Action(people,p,[],false,"not-yet-C37-loaded Fosha room reset rejected");
        Load(people,target);
    }
    uint posia=run.RoomAt(10,1).MapId;
    uint[] original=solo?[100003924,100003959,100003994]:[100001864,100002089,100002124];
    Require(original.Contains(posia)&&p.MapId==posia&&p.SpecialPeerReadyMap==posia&&
        p.RoomKills.Count==0&&(!p.KilledByMap.TryGetValue(posia,out var dead)||dead.Count==0)&&
        Packets.BaseRoomMonsters(posia).Any(m=>m.Item5!=1&&!run.IsRescueTrigger(m.Item2)&&!Packets.IsExtendedFriend(posia,m.Item1))&&
        people.All(m=>!m.PlayerDead&&CharStore.CrowPaid(m.Selected!,run,open:true)),
        "exact Fosha room loaded, original enemy present, no C39 or previous room clear");
    Action(people,p,[1],false,"malformed C1853 body rejected without consuming the reset");
}
void Cleanup(GameSession[] players)
{
    foreach(var p in players)
    {
        if(p.PartyId!=0)hub.Leave(p.PartyId,p.Account!);
        online.TryRemove(p.Selected!.Id,out _);p.Stream?.Dispose();
    }
}
var solo=new[]{Role()};
try
{
    Reach(solo,true);
    bool early=Action(solo,solo[0],[],true,"intended: loaded living native solo Fosha reset is valid before first C39");
    Action(solo,solo[0],[],false,"repeat solo reset before clear rejected");
    Clear(solo);
    if(!early)Action(solo,solo[0],[],true,"baseline post-clear first solo reset remains available if early reset failed");
    Action(solo,solo[0],[],false,"repeat solo reset after legitimate clear rejected");
}
finally{Cleanup(solo);}
var deadRole=new[]{Role()};
try
{
    Reach(deadRole,true);
    Send(deadRole,deadRole[0],40,new byte[6]);
    Require(deadRole[0].PlayerDead,"actual C40 marks the synthetic current player dead");
    Action(deadRole,deadRole[0],[],false,"dead solo owner cannot reset before clear");
}
finally{Cleanup(deadRole);}
var group=new[]{Role(),Role()};
try
{
    Reach(group,false);
    Action(group,group[0],[],false,"actual two-role party cannot reset before clear");
    Clear(group);
    Action(group,group[0],[],true,"actual two-role party keeps native post-clear reset");
    Action(group,group[0],[],false,"same party owner cannot reset twice");
}
finally{Cleanup(group);}
Console.WriteLine($"Native BlackCrow skill reset: {passed} passed, {failures.Count} failed.");
if(failures.Count!=0)throw new InvalidOperationException("BlackCrow skill reset regression failed: "+string.Join("; ",failures));
