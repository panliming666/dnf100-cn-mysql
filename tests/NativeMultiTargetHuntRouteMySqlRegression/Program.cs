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
string output=Path.GetFullPath(Path.Combine("artifacts","native-multitarget-hunt-route",db.Database));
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





const uint quest=3203,dungeon=24;
const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
var hunt=EpicQuests.GetHunt(quest);
Check(hunt is not null && hunt.Targets is [
    {Dungeon:24,Monster:271,Count:4,Kind:1},
    {Dungeon:24,Monster:272,Count:6,Kind:1},
    {Dungeon:24,Monster:280,Count:7,Kind:1}],
    "actual native quest3203 three distinct monster targets and caps");
Check(StoryEntry.At(40,4) is {Id:4,Finished:3194},"actual native entry gate40/4 and prior3194");
// Original quest-specific route, not the generic D24 free-dungeon map.
// Source: epic-quest-layouts.json.gz (91ea24f9) and epic-quest-rooms.json.gz
// (ef88fe9c), extended overlay (304a7bcd). The fifth room tests saturation.
uint[] maps=[53393,53394,53395,53396,53397];
(byte X,byte Y)[] cells=[(0,3),(1,3),(1,2),(1,1),(2,1)];
int[][] expectedActors=[
    [402,403,404,405,406,407,408],
    [409,410,411,412,413,414,415,416,417,418,419],
    [420,421,422,423,424,425,426,427,428,429,430,431],
    [432,433,434,435,436,437,438,439,440],
    [441,442,443,444,445,446,447]];
uint[][] expectedCodes=[
    [260,263,260,263,263,260,260],
    [263,262,263,272,271,272,271,272,280,280,280],
    [260,262,263,262,260,280,280,280,280,272,272,272],
    [260,262,263,260,263,272,272,271,271],
    [280,280,280,280,280,280,280]];
var sourceLayout=SirocoQuestChain.ForQuest(quest);
Check(sourceLayout is {Dungeon:24,First:53393,Boss:53399,Maze:1}&&
    sourceLayout.Rooms.Select(r=>r.Id).SequenceEqual(new uint[]{53393,53394,53395,53396,53397,53398,53399})&&
    sourceLayout.Rooms.Take(5).Select(r=>(r.X,r.Y)).SequenceEqual(cells)&&sourceLayout.Rooms.All(r=>!r.Layer),
    "actual original quest-specific 3203 maze1 route and coordinates");
Check(Packets.BaseRoomMonsters(53393).Any(a=>a.Item1==457&&a.Item2==2001)&&
    Packets.IsExtendedFriend(53393,457),"original overlay passive actor457 not an enemy objective");
for(int i=0;i<maps.Length;i++)
{
    var source=Packets.BaseRoomMonsters(maps[i])
        .Where(a=>a.Item5!=1&&!Packets.IsExtendedFriend(maps[i],a.Item1)).ToArray();
    Check(source.Select(a=>(int)a.Item1).SequenceEqual(expectedActors[i])&&
          source.Select(a=>a.Item2).SequenceEqual(expectedCodes[i]),
          "actual native map actor catalog "+maps[i]);
}
const string account="nativemultihuntqa";
Check(store.CreateAccount(account,"synthetic-original-hunt-route-only"),"synthetic fixture account");
var born=store.CreateCharacter(account,"多项狩猎审",0,0,0)!;
var row=store.SetLevel(account,born.Id,27)!;
row=store.SetTutorialFinished(account,row.Id)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",flags,null,[typeof(CharRow),typeof(string)],null)!;
// Isolated prerequisite snapshot only. No current progress/counts are seeded.
var state=JsonNode.Parse(row.StateJson)!.AsObject();
state["completed_quests"]=JsonSerializer.SerializeToNode(new uint[]{3194,3202});
state["accepted_quests"]=new JsonArray();
row=(CharRow?)commit.Invoke(store,[row,state.ToJsonString()])??throw new InvalidOperationException("synthetic prior state failed");
CharRow Durable()=>new CharStore(cfg,log,output).FindCharacter(row.Id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
Check(QuestCatalog.CharacterEligible(row,quest),"actual original quest character eligibility");
Check(QuestCatalog.RequirementsMet(row,quest),"actual original prerequisite completion");
Check(QuestCatalog.CanAccept(row,quest,new ActivityControl(output))&&
    !CharStore.GetCompletedQuests(row).Contains(quest)&&!CharStore.GetAcceptedQuests(row).Contains(quest),
    "actual eligible level27 isolated prior-state");
var door=StoryEntry.ForSelection(row,dungeon);
Console.WriteLine($"OBS actual door={door} gate={StoryEntry.At(40,4)}");
Check(door is {Gate:4,Level:27,DifficultyMask:3,FixedDifficulty:-1,StartCost:1},
    "actual D24 gate allows original mask 3, no forced difficulty; requested difficulty remains 0");
var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",flags)!;
var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=40,Area=4,Stream=new MemoryStream(),GamePort=10019};
online.TryAdd(row.Id,s);
(byte Class,ushort Op,byte[] Body)[] Send(ushort op,byte[] body)
{
    using var memory=new MemoryStream();s.Stream=memory;
    ((Task)dispatch.Invoke(game,[memory,s,"synthetic-native-multitarget-hunt",op,body])!).GetAwaiter().GetResult();
    memory.Position=0;
    var result=new List<(byte,ushort,byte[])>();
    while(memory.Position<memory.Length)
    {
        var raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
        result.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
    }
    return result.ToArray();
}
bool Reply((byte Class,ushort Op,byte[] Body)[] f,ushort op)=>f.Any(x=>x.Class==1&&x.Op==op&&x.Body.Length>0&&x.Body[0]==1);
bool Has((byte Class,ushort Op,byte[] Body)[] f,ushort op)=>f.Any(x=>x.Class==0&&x.Op==op);
byte[] QuestBody(ushort op)
{
    var request=new byte[op==31?4:6];
    BinaryPrimitives.WriteUInt16LittleEndian(request,op);
    BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(2),(ushort)quest);
    return request;
}
int[] caps=[4,6,7],done=[0,0,0];
uint Expected()=>checked((uint)((caps[0]-done[0])+((caps[1]-done[1])<<9)+((caps[2]-done[2])<<18)));
uint? QuestMask(byte[] body)
{
    if(body.Length<4)throw new InvalidOperationException("truncated native N561");
    uint n=BinaryPrimitives.ReadUInt32LittleEndian(body);
    if(n>(body.Length-4)/6||body.Length!=4+6*(int)n)throw new InvalidOperationException("wrong native N561 size");
    uint? found=null;
    for(int i=0;i<n;i++)
    {
        var entry=body.AsSpan(4+6*i,6);
        if(BinaryPrimitives.ReadUInt16LittleEndian(entry)!=quest)continue;
        if(found.HasValue)throw new InvalidOperationException("duplicate target quest in N561");
        found=BinaryPrimitives.ReadUInt32LittleEndian(entry[2..]);
    }
    return found;
}
void CheckProjection(string label)
{
    var actual=Durable();
    Check(EpicQuests.GetHuntCounts(actual,quest).SequenceEqual(done)&&
        CharStore.QuestRemaining(actual,quest)==caps.Sum()-done.Sum()&&
        CharStore.TryQuestRemainingWire(actual,quest,out var wire)&&wire==Expected()&&
        CharStore.GetAcceptedQuests(actual).Contains(quest)&&
        !CharStore.GetCompletedQuests(actual).Contains(quest),
        label+" actual durable counters/business sum/independent packed mask");
}
void CheckTrigger(string label)
{
    var before=Durable();long rev=Revision();
    var trigger=Send(33,QuestBody(33));
    var ack=trigger.SingleOrDefault(f=>f.Class==1&&f.Op==33).Body;
    Check(ack is {Length:7}&&ack[0]==1&&BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(1))==quest&&
        BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(3))==Expected()&&
        Durable()==before&&Revision()==rev,label+" actual C33 native mask and no write");
    Console.WriteLine($"OBS {label} counters={string.Join(",",done)} remaining={Expected()} C33={Convert.ToHexString(ack!)}");
}
var accepted=Send(31,QuestBody(31));
Check(Reply(accepted,31)&&CharStore.GetAcceptedQuests(Durable()).Contains(quest),"actual original C31 accepts eligible quest3203");
CheckProjection("initial");CheckTrigger("initial");
var selector=Send(15,[]);
Check(Reply(selector,15)&&Has(selector,27),"actual C15 original dungeon selector");
var selection=new byte[25];BinaryPrimitives.WriteUInt32LittleEndian(selection,dungeon);
var entered=Send(16,selection);
Console.WriteLine($"OBS C16 phase={s.Phase} dungeon={s.DungeonId} map={s.MapId} routeQuest={s.ActiveDungeonRoute?.Quest} difficulty={s.DungeonDifficulty}");
Check(Reply(entered,16)&&Has(entered,29)&&s.DungeonId==dungeon&&s.MapId==maps[0]&&s.DungeonDifficulty==0&&s.Phase=="DungeonSelect"&&
    s.ActiveDungeonRoute is {Quest:3203,Dungeon:24,First:53393,Maze:1},
    "actual C16 original route begins on confirmed source map; no alternate map is forced");
int relevant=0,replays=0;
for(int i=0;i<maps.Length;i++)
{
    Check(s.MapId==maps[i],"actual native arrival map "+maps[i]);
    var loaded=Send(37,[]);
    Check(Reply(loaded,37)&&Has(loaded,30)&&s.Phase=="Dungeon","actual C37 original room load "+maps[i]);
    for(int j=0;j<expectedActors[i].Length;j++)
    {
        int actor=expectedActors[i][j];
        uint monster=expectedCodes[i][j];
        int index=monster switch{271=>0,272=>1,280=>2,_=>-1};
        bool advances=index>=0&&done[index]<caps[index];
        var request=new byte[38];BinaryPrimitives.WriteUInt32LittleEndian(request,(uint)actor);
        var death=Send(39,request);
        if(advances){done[index]++;relevant++;}
        Check(Has(death,38)&&s.KilledByMap.TryGetValue(maps[i],out var killed)&&killed.Contains((uint)actor),
            $"actual native actor death {maps[i]}/{actor} code{monster}");
        CheckProjection($"C39 {maps[i]}/{actor}");
        var masks=death.Where(f=>f.Class==0&&f.Op==561).Select(f=>QuestMask(f.Body)).Where(v=>v.HasValue).ToArray();
        Check((!advances||masks.Contains(Expected()))&&(!masks.Any()||masks[^1]==Expected()),
            $"actual relevant N561 projection {maps[i]}/{actor} changed={advances}");
        if(j==0||advances)
        {
            var before=Durable();long rev=Revision();
            var replay=Send(39,request);
            Check(Durable()==before&&Revision()==rev&&!Has(replay,31)&&
                EpicQuests.GetHuntCounts(Durable(),quest).SequenceEqual(done),
                $"duplicate room actor {maps[i]}/{actor} no durable replay");
            replays++;
        }
    }
    CheckTrigger("completed room "+maps[i]);
    if(i+1<maps.Length)
    {
        var move=new byte[64];move[0]=cells[i+1].X;move[1]=cells[i+1].Y;
        var moved=Send(45,move);
        Check(Reply(moved,45)&&Has(moved,29)&&s.MapId==maps[i+1],"actual C45 adjacent original room "+maps[i+1]);
    }
}
Check(done.SequenceEqual(caps)&&relevant==17&&replays>0&&Expected()==0,"all 17 distinct native required objective counters saturated, no signed negative progress");
CheckProjection("final");CheckTrigger("final");
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"isolated MySQL no local fallback");
Console.WriteLine($"Native multi-target hunt route: {checks} assertions passed; original C31/C15/C16/C37/C39/C45/C33 synthetic server dispatch, no graphical client.");
