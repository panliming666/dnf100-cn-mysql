using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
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
if(db.Server!="127.0.0.1" || db.Port!=33360 ||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") || db.UserID!="cn100_audit" ||
    string.IsNullOrEmpty(db.Password))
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
string root=Path.GetFullPath(Path.Combine("artifacts","native-cinematic-3817-living-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0))throw new InvalidOperationException("Expected fresh MySQL world.");
var flags=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",flags,null,[typeof(CharRow),typeof(string)],null)!;
var game=new GameServer(cfg,store,log);
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",flags)!;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
var activities=new ActivityControl(root);
const ushort child=3817;
const uint parent=3494,dungeon=163;
int seq=0,checks=0;
void Check(bool yes,string label)
{
    if(!yes)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
CharRow Durable(CharRow row)=>new CharStore(cfg,log,root).FindCharacter(row.Id)!;
long WorldRevision()
{
    using var read=new MySqlConnection(connection);
    read.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",read);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
CharRow Fixture()
{
    string account="movie3817"+(++seq);
    if(!store.CreateAccount(account,"synthetic-native-movie-only"))throw new InvalidOperationException("account fixture");
    var row=store.CreateCharacter(account,"过场审"+seq,0,0,0)!;
    row=store.SetLevel(account,row.Id,60)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    row=store.SetFatigue(account,row.Id,156)!;
    var json=JsonNode.Parse(row.StateJson)!.AsObject();
    json["accepted_quests"]=new JsonArray();
    json["completed_quests"]=new JsonArray(3478,3493);
    json["inventory"]=new JsonArray();
    row=(CharRow?)commit.Invoke(store,[row,json.ToJsonString()])??throw new InvalidOperationException("fixture CAS");
    Check(QuestCatalog.CharacterEligible(row,parent)&&QuestCatalog.RequirementsMet(row,parent)&&
        QuestCatalog.CanAccept(row,parent,activities),"actual original parent offer at level60");
    var active=new List<uint>{parent};
    EpicQuests.AddNextSteps(active,CharStore.GetCompletedQuests(row));
    row=store.CommitQuestList(row,active)??throw new InvalidOperationException("actual task acceptance");
    Check(Durable(row)==row&&CharStore.GetAcceptedQuests(row).Contains(parent)&&
        CharStore.GetAcceptedQuests(row).Contains(child)&&!CharStore.GetCompletedQuests(row).Contains(child)&&
        EpicQuests.NextStep(parent,CharStore.GetCompletedQuests(row))==child,
        "original accepted parent and actual first substep");
    return row;
}
GameSession Role(CharRow row,MemoryStream stream)
{
    var s=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Roster=store.ListCharacters(row.AccountId),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Stream=stream,Phase="Town",Town=46,Area=4,GamePort=10019};
    if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("duplicate synthetic role");
    return s;
}
List<(byte Class,ushort Op,byte[] Body)> Send(GameSession s,MemoryStream stream,ushort op,byte[] body)
{
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-native-movie",op,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames;
}
bool Reply(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op,bool success)=>
    frames.Count(f=>f.Class==1&&f.Op==op)==1 &&
    frames.Single(f=>f.Class==1&&f.Op==op).Body.Length>0&&
    frames.Single(f=>f.Class==1&&f.Op==op).Body[0]==(success?1:0);
bool Has(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op)=>frames.Any(f=>f.Class==0&&f.Op==op);
byte[] Trigger()
{
    var body=new byte[6];
    BitConverter.GetBytes((ushort)33).CopyTo(body,0);
    BitConverter.GetBytes(child).CopyTo(body,2);
    return body;
}
byte[] Death(uint actor)
{
    var body=new byte[38];
    BitConverter.GetBytes(actor).CopyTo(body,0);
    return body;
}
void Reject(GameSession s,MemoryStream stream,string name)
{
    var before=s.Selected!;
    long revision=WorldRevision();
    var result=Send(s,stream,33,Trigger());
    Check(Reply(result,33,false)&&!Has(result,561)&&!Has(result,31)&&
        s.Selected==before&&Durable(before)==before&&WorldRevision()==revision,
        name+" actual C33 refuses without role/world revision change");
}
void Load(GameSession s,MemoryStream stream)
{
    var frames=Send(s,stream,37,[]);
    Check(Reply(frames,37,true)&&Has(frames,30)&&s.Phase=="Dungeon",
        "actual native C37 loaded "+s.MapId);
}
void Move(GameSession s,MemoryStream stream,byte x,byte y,uint target)
{
    var request=new byte[64];request[0]=x;request[1]=y;
    var frames=Send(s,stream,45,request);
    Check(Reply(frames,45,true)&&Has(frames,29)&&s.MapId==target&&s.Phase=="DungeonSelect",
        "actual original adjacent room "+target);
    Load(s,stream);
}
void ClearForNextRoom(GameSession s,MemoryStream stream)
{
    uint map=s.MapId;
    foreach(var actor in Packets.BaseRoomMonsters(map).Where(m=>!Packets.IsExtendedFriend(map,m.Item1)&&m.Item5!=1))
    {
        var frames=Send(s,stream,39,Death(actor.Item1));
        Check(Has(frames,38)&&!Has(frames,31)&&s.KilledByMap.TryGetValue(map,out var dead)&&dead.Contains(actor.Item1),
            "synthetic real placed enemy report in prior room "+map+"/"+actor.Item1);
    }
    Check(GameServer.StoryRoomCleared(s,map)&&!s.SettlementStarted,
        "actual prior room clear predicate without ending parent");
}
void ReachScene(GameSession s,MemoryStream stream)
{
    Reject(s,stream,"town is not the movie room");
    byte[] entry=new byte[25];BitConverter.GetBytes(dungeon).CopyTo(entry,0);
    var opened=Send(s,stream,16,entry);
    Check(Reply(opened,16,true)&&Has(opened,28)&&Has(opened,29)&&s.MapId==91591&&
        s.ActiveDungeonRoute is {Quest:3494,Dungeon:163,Maze:3,First:91591,Boss:91599}&&
        Durable(s.Selected!)==s.Selected,"actual native 3494 C16 original maze");
    Load(s,stream);
    Reject(s,stream,"wrong original loaded map");
    foreach(var (x,y,map) in new (byte,byte,uint)[]
    {
        (1,4,91592),(2,4,91593),(2,3,91594),(2,2,91595),(1,2,91596),(1,1,91597)
    })
    {
        ClearForNextRoom(s,stream);
        Move(s,stream,x,y,map);
    }
    Check(s.MapId==91597&&s.Phase=="Dungeon"&&!s.PlayerDead&&!s.SettlementStarted&&
        Packets.BaseRoomMonsters(91597).Any(m=>m.Item1==439&&m.Item2==68009)&&
        Packets.RoomMonsterCount(91597)==7&&
        EpicQuests.NextStep(parent,CharStore.GetCompletedQuests(s.Selected!))==child,
        "actual native loaded movie room with real living enemies and original first step");
}
var deadRole=Fixture();
using(var memory=new MemoryStream())
{
    var session=Role(deadRole,memory);
    try
    {
        ReachScene(session,memory);
        var life=Send(session,memory,40,new byte[6]);
        Check(session.PlayerDead&&!session.SettlementStarted,
            "actual native C40 production death report sets dead state in original scene");
        Reject(session,memory,"dead current role in correct actual movie room");
        Check(!CharStore.GetCompletedQuests(session.Selected!).Contains(child)&&
            !CharStore.WisdomReady(session.Selected!,child)&&
            EpicQuests.NextStep(parent,CharStore.GetCompletedQuests(session.Selected!))==child,
            "3817 remains unready and no automatic next child after dead callback");
    }
    finally{online.TryRemove(deadRole.Id,out _);}
}
var liveRole=Fixture();
using(var memory=new MemoryStream())
{
    var session=Role(liveRole,memory);
    try
    {
        ReachScene(session,memory);
        // Simulate a no-longer-current isolated session, not a real player.
        Check(online.TryRemove(liveRole.Id,out _),"remove synthetic current owner");
        Reject(session,memory,"detached owner in correct movie room");
        Check(online.TryAdd(liveRole.Id,session),"restore synthetic current owner");
        var result=Send(session,memory,33,Trigger());
        var saved=session.Selected!;
        var done=CharStore.GetCompletedQuests(saved);
        var active=CharStore.GetAcceptedQuests(saved);
        Check(Reply(result,33,true)&&Has(result,561)&&!Has(result,31)&&Durable(saved)==saved&&
            done.Contains(child)&&!done.Contains(parent)&&!active.Contains(child)&&active.Contains(parent)&&
            active.Contains(3818u)&&EpicQuests.NextStep(parent,done)==3818u,
            "living original callback completes 3817 only, preserves ordered next child and parent");
        Reject(session,memory,"already completed movie callback");
    }
    finally{online.TryRemove(liveRole.Id,out _);}
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "actual isolated MySQL storage without local fallback");
Console.WriteLine($"Native cinematic 3817 MySQL: {checks} assertions passed; actual server route and synthetic event reports, no original client or real-player hit.");
