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
string root=Path.GetFullPath(Path.Combine("artifacts","native-lost-land-doctor-mysql",db.Database));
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
int seq=0,checks=0;
void Check(bool yes,string label)
{
    if(!yes)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
CharRow Durable(CharRow row)=>new CharStore(cfg,log,root).FindCharacter(row.Id)!;
CharRow Fixture(uint quest,int level,uint[] previous)
{
    string account="landdoctor"+(++seq);
    if(!store.CreateAccount(account,"synthetic-native-doctor-only"))throw new InvalidOperationException("account fixture");
    var row=store.CreateCharacter(account,"医生审"+seq,0,0,0)!;
    row=store.SetLevel(account,row.Id,level)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    var json=JsonNode.Parse(row.StateJson)!.AsObject();
    json["accepted_quests"]=new JsonArray();
    json["completed_quests"]=new JsonArray(previous.Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray());
    row=(CharRow?)commit.Invoke(store,[row,json.ToJsonString()])??throw new InvalidOperationException("fixture CAS");
    Check(QuestCatalog.CharacterEligible(row,quest) && QuestCatalog.RequirementsMet(row,quest) &&
        QuestCatalog.CanAccept(row,quest,activities),"actual original quest offer "+quest);
    row=store.CommitQuestList(row,[quest])??throw new InvalidOperationException("actual accept failed");
    Check(Durable(row)==row && CharStore.GetAcceptedQuests(row).Contains(quest) &&
        !CharStore.GetCompletedQuests(row).Contains(quest) && CharStore.QuestRemaining(row,quest)!=0,
        "actual accepted native objective not pre-completed "+quest);
    return row;
}
GameSession Town(CharRow row,MemoryStream memory)
{
    var s=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Phase="Town",
        Town=40,Area=0,GamePort=10019,Stream=memory,Roster=store.ListCharacters(row.AccountId),
        AcceptedQuests=CharStore.GetAcceptedQuests(row)};
    if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("duplicate synthetic session");
    return s;
}
List<(byte Class,ushort Op,byte[] Body)> Send(GameSession s,MemoryStream memory,ushort op,byte[] body)
{
    memory.SetLength(0);memory.Position=0;
    ((Task)dispatch.Invoke(game,[memory,s,"synthetic-native-doctor",op,body,null,null])!).GetAwaiter().GetResult();
    memory.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(memory.Position<memory.Length)
    {
        var raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames;
}
bool Reply(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op)=>frames.Count(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==1)==1;
bool Failed(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op)=>frames.Count(f=>f.Class==1&&f.Op==op&&f.Body.SequenceEqual(Packets.Fail(7)))==1;
bool Has(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op)=>frames.Any(f=>f.Class==0&&f.Op==op);
byte[] QuestFrame(ushort op,ushort quest)
{
    var body=new byte[6];
    BitConverter.GetBytes(op).CopyTo(body,0);
    BitConverter.GetBytes(quest).CopyTo(body,2);
    return body;
}
void RejectEncounter(GameSession s,MemoryStream memory,string label)
{
    var before=s.Selected!;
    var reply=Send(s,memory,33,QuestFrame(33,13609));
    Check(Failed(reply,33) && !Has(reply,561) && s.Selected==before && Durable(before)==before &&
        CharStore.QuestRemaining(before,13609)!=0,label+" native C33 refuses without write/projection");
}
void Load(GameSession s,MemoryStream memory)
{
    var loaded=Send(s,memory,37,[]);
    Check(Reply(loaded,37)&&Has(loaded,30)&&s.Phase=="Dungeon"&&s.Land!=null,
        "native C37 loaded original island room "+s.MapId);
}
void GoDoctor(GameSession s,MemoryStream memory)
{
    RejectEncounter(s,memory,"town is not the doctor scene");
    var entry=new byte[25];
    BitConverter.GetBytes(LostLandCN.Dungeon).CopyTo(entry,0);
    var opened=Send(s,memory,16,entry);
    Check(Reply(opened,16)&&Has(opened,28)&&Has(opened,29)&&s.Land is {} &&
        s.DungeonId==4000&&s.MapId==11200&&CharStore.HasLandEntry(s.Selected!,s.Land!)&&
        Durable(s.Selected!)==s.Selected,"actual Joann C16 native paid entry");
    Load(s,memory);
    RejectEncounter(s,memory,"wrong island room");
    // Both straight doors and native warp edges come from the original DGN.
    // No actor kill or artificial room clear is used.
    foreach(var (x,y,map,warp) in new (byte,byte,uint,bool)[]
    {
        (8,6,11251,false),(8,7,11202,false),(7,7,11203,false),(6,7,38039,false),
        (6,6,38034,false),(5,6,38033,false),(5,5,38018,false),(4,5,38061,false),
        (4,4,38057,false),(3,4,38056,false),(1,2,38062,true),(0,2,11250,true)
    })
    {
        var move=new byte[64];move[0]=x;move[1]=y;move[10]=(byte)(warp?1:0);
        var frames=Send(s,memory,45,move);
        Check(Reply(frames,45)&&Has(frames,29)&&s.MapId==map&&s.Phase=="DungeonSelect",
            "actual native C45 room "+map);
        Load(s,memory);
    }
    Check(s.MapId==LostLandCN.Doctor && s.Land!=null && s.Land.Playing(s) &&
        CharStore.HasLandEntry(s.Selected!,s.Land) && s.Kills==0,
        "actual loaded doctor room, valid paid visit, no manufactured kill");
}
Check(NpcQuests.Destination(13609)==1052 && NpcQuests.Destination(13601)==146,
    "actual original NPC identities");
var low=Fixture(13609,45,[13601,13613,13608]);
low=store.SetLevel(low.AccountId,low.Id,25)!;
Check(low.Level==25 && QuestCatalog.RequirementsMet(low,13609) &&
    CharStore.GetAcceptedQuests(low).Contains(13609u) && Durable(low)==low,
    "actual level edit preserves accepted 45-level task and prerequisites");
using(var memory=new MemoryStream())
{
    var session=Town(low,memory);
    try
    {
        GoDoctor(session,memory);
        RejectEncounter(session,memory,"level-25 paid visit cannot newly meet level-45 doctor task");
    }
    finally{online.TryRemove(low.Id,out _);}
}
var restored=Fixture(13609,45,[13601,13613,13608]);
restored=store.SetLevel(restored.AccountId,restored.Id,25)!;
restored=store.SetLevel(restored.AccountId,restored.Id,45)!;
Check(restored.Level==45 && CharStore.GetAcceptedQuests(restored).Contains(13609u),
    "actual restored minimum level before entrance");
CharRow ready;
using(var memory=new MemoryStream())
{
    var session=Town(restored,memory);
    try
    {
        GoDoctor(session,memory);
        var before=session.Selected!;
        var frames=Send(session,memory,33,QuestFrame(33,13609));
        ready=session.Selected!;
        Check(Reply(frames,33)&&Has(frames,561)&&ready!=before&&Durable(ready)==ready&&
            CharStore.QuestRemaining(ready,13609)==0 &&
            !CharStore.GetCompletedQuests(ready).Contains(13609u),
            "actual loaded level-45 native encounter records readiness without handing in");
        var replay=Send(session,memory,33,QuestFrame(33,13609));
        Check(Reply(replay,33)&&session.Selected==ready&&Durable(ready)==ready,"same dialogue replay is idempotent");
        var exit=Send(session,memory,42,[]);
        Check(Reply(exit,42)&&session.Phase=="Town"&&session.Land==null,
            "actual native return to town retains previously earned readiness");
        ready=session.Selected!;
        Check(Durable(ready)==ready && CharStore.QuestRemaining(ready,13609)==0,
            "prior true encounter survives ordinary town exit");
    }
    finally{online.TryRemove(restored.Id,out _);}
}
ready=store.SetLevel(ready.AccountId,ready.Id,25)!;
using(var memory=new MemoryStream())
{
    var session=Town(ready,memory);
    try
    {
        var result=Send(session,memory,34,QuestFrame(34,13609));
        var finished=session.Selected!;
        Check(Reply(result,34)&&Durable(finished)==finished&&CharStore.GetCompletedQuests(finished).Contains(13609u)&&
            !CharStore.GetAcceptedQuests(finished).Contains(13609u),
            "already earned old dialogue preserves native C34 path even after level edit");
        var repeat=Send(session,memory,34,QuestFrame(34,13609));
        Check(Failed(repeat,34)&&Durable(finished)==finished,"old dialogue hand-in replay not paid again");
    }
    finally{online.TryRemove(ready.Id,out _);}
}
var joann=Fixture(13601,25,[]);
using(var memory=new MemoryStream())
{
    var session=Town(joann,memory);
    try
    {
        var frames=Send(session,memory,33,QuestFrame(33,13601));
        Check(Reply(frames,33)&&Durable(session.Selected!)==session.Selected &&
            CharStore.QuestRemaining(session.Selected!,13601)==0,
            "unchanged level-25 original Joann task encounter");
    }
    finally{online.TryRemove(joann.Id,out _);}
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "isolated MySQL storage without local fallback");
Console.WriteLine($"Native Lost Land doctor MySQL: {checks} assertions passed; actual server C16/C37/C45/C33/C34, synthetic actor role, no original client or C39.");
