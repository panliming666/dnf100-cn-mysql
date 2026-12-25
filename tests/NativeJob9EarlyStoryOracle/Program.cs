using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

const uint dungeon=10001;
const int job=9;
const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
int passed=0;
void Check(bool valid,string message)
{
    if(!valid)throw new InvalidOperationException("FAIL "+message);
    passed++;Console.WriteLine("PASS "+message);
}
if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")))
    throw new InvalidOperationException("Explicit disposable local audit connection required.");
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var cfg=new AppConfig();
string connection=MySqlNativeStorage.Connection(cfg);
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1" || db.Port!=33360 ||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") ||
    db.UserID!="cn100_audit" || string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Only dedicated synthetic local audit schema allowed.");
using(var preflight=new MySqlConnection(connection))
{
    preflight.Open();
    using var version=new MySqlCommand("SELECT VERSION()",preflight);
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"", @"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("Audit needs MySQL 8.4.13.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)throw new InvalidOperationException("Audit schema must be empty.");
}
var output=Path.GetFullPath(Path.Combine("artifacts","native-job9-early-story-oracle",db.Database));
Directory.CreateDirectory(output);
var log=new FileLog(output);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
Check(store.Backend=="mysql"&&store.Counts()==(0,0)&&!GmPanelRates.FreeFatigue,
    "fresh empty isolated MySQL ordinary game policy");
var route=TutorialCatalog.Routes.Single(x=>x.Job==job&&!x.EventOnly);
var layout=TutorialCatalog.Find(dungeon)!;
uint[] maps=[61007,61008,61009,61010,61011,61012,61013];
int[][] enemies=[[],[401,402],[401,402],[401,402,403],[401,402,403,404],[401,402,403,404],[401]];
Check(route.Dungeon==dungeon&&route.Grow==0&&route.Town.SequenceEqual(new[]{38,0})&&
    route.Position.SequenceEqual(new[]{1677,222})&&layout.Maze==0&&layout.BossX==6&&layout.BossY==0&&
    layout.Rooms.Select(r=>r.Id).SequenceEqual(maps)&&layout.Rooms.Select(r=>(r.X,r.Y)).SequenceEqual(
        Enumerable.Range(0,7).Select(x=>((byte)x,(byte)0))),
    "source-exact seven native room layout and normal return point");
for(int i=0;i<maps.Length;i++)
{
    var room=TutorialCatalog.Map(maps[i])!;
    Check(room.Enemies.SequenceEqual(enemies[i])&&Packets.BaseRoomMonsters(maps[i]).Where(a=>a.Item5!=1&&!Packets.IsExtendedFriend(maps[i],a.Item1))
        .Select(a=>(int)a.Item1).SequenceEqual(enemies[i]),"source catalog and actual monster projection match room "+maps[i]);
}
Check(TutorialCatalog.Map(maps[^1])!.Monsters is [[401,1,1,0,0,255]],"last native room has a single actual actor401 code1");

const string account="job9earlystoryqa", name="主线审计九";
Check(store.CreateAccount(account,"synthetic-native-tutorial-only"),"synthetic account");
var game=new GameServer(cfg,store,log);
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",Flags)!;
using var memory=new MemoryStream();
var player=new GameSession{Authed=true,Account=account,Roster=store.ListCharacters(account),
    Stream=memory,Phase="Roster",GamePort=10019};
var trace=new List<object>();
var settlementObservations=new List<object>();
int character=0;
CharRow? Durable()=>character==0?null:new CharStore(cfg,log,output).FindCharacter(character);
object? Projection(CharRow? row)=>row==null?null:new
{
    row.Id,row.Job,row.Level,Exp=CharStore.GetExp(row),Fatigue=CharStore.GetFatigue(row),
    Tutorial=CharStore.IsTutorialFinished(row),Gold=CharStore.GetGold(row),Grow=CharStore.GetGrowType(row),
    Inventory=CharStore.GetInventory(row).Select(i=>new{ i.Slot,i.ItemId,i.Count }).OrderBy(i=>i.Slot).ToArray(),
    Completed=CharStore.GetCompletedQuests(row).Order().ToArray(),Accepted=CharStore.GetAcceptedQuests(row).Order().ToArray()
};
void WriteTrace(bool complete=false)=>File.WriteAllText(Path.Combine(output,"job9-early-story-server-oracle.json"),
    JsonSerializer.Serialize(new{source="89c2ae96840ac2fd2b6a8e8f2e356e137809f520c",wireOracleSource="0b922aab78452d5cc0e279ff24eee6181125c9b9",synthetic=true,scope="actual native server dispatch and fresh MySQL; synthetic combat and C36 reported area, no graphical client",completed=complete,
        job,dungeon,frames=trace,settlementObservations,assertions=passed},new JsonSerializerOptions{WriteIndented=true}));
// Read the emitted bytes independently of Packets.QuestList and
// QuestCatalog.Completed. Record whole available order and all nonzero
// completed flags; the 30,004-byte decoded body is also kept in the trace.
static uint QuestVarint(byte[] data,ref int at)
{
    uint value=0;
    for(int shift=0;shift<=28;shift+=7)
    {
        if(at>=data.Length)throw new InvalidDataException("truncated observed quest varint");
        byte next=data[at++];
        if(shift==28&&(next&0xf0)!=0)throw new InvalidDataException("oversized observed quest varint");
        value|=(uint)(next&0x7f)<<shift;
        if((next&0x80)==0)return value;
    }
    throw new InvalidDataException("invalid observed quest varint");
}
static (uint Level,uint[] Ids) DecodeAvailable(byte[] body)
{
    if(body.Length<4||BitConverter.ToUInt32(body,0)!=body.Length-4)
        throw new InvalidDataException("unexpected observed N21 protobuf length");
    int at=4;
    if(QuestVarint(body,ref at)!=8||QuestVarint(body,ref at)!=21||
        QuestVarint(body,ref at)!=16)
        throw new InvalidDataException("unexpected observed N21 opcode or level fields");
    uint level=QuestVarint(body,ref at);
    if(QuestVarint(body,ref at)!=24||QuestVarint(body,ref at)!=level)
        throw new InvalidDataException("unexpected observed N21 repeated level");
    var ids=new List<uint>();
    while(at<body.Length)
    {
        if(QuestVarint(body,ref at)!=32)throw new InvalidDataException("unexpected observed N21 quest field");
        ids.Add(QuestVarint(body,ref at));
    }
    return (level,ids.ToArray());
}
static byte[] DecodeCompleted(byte[] body)
{
    using var input=new MemoryStream(body);
    using var compressed=new System.IO.Compression.ZLibStream(input,System.IO.Compression.CompressionMode.Decompress);
    var result=new byte[30004];compressed.ReadExactly(result);
    if(compressed.ReadByte()!=-1||BitConverter.ToUInt32(result,0)!=30000)
        throw new InvalidDataException("unexpected observed N342 decoded completion array");
    return result;
}
static QuestWireObservation[] ObserveQuestResponse(ushort command,byte[] request,List<Frame> frames)
{
    if(command is not (4 or 31 or 33 or 34 or 42))return [];
    var observations=new List<QuestWireObservation>();
    for(int i=0;i<frames.Count;i++)
    {
        var f=frames[i];
        if(f.Class!=0||f.Op is not (21 or 342 or 345 or 561))continue;
        var hex=Convert.ToHexString(f.Body);
        if(f.Op==21)
        {
            if(f.Compression!=0)throw new InvalidDataException("unexpected compressed N21");
            var available=DecodeAvailable(f.Body);
            observations.Add(new(i,f.Op,f.Compression,hex,available.Level,available.Ids));
        }
        else if(f.Op==342)
        {
            if(f.Compression!=1)throw new InvalidDataException("missing native N342 compression marker");
            var decoded=DecodeCompleted(f.Body);
            var flags=Enumerable.Range(0,30000).Where(id=>decoded[4+id]!=0)
                .Select(id=>new CompletedQuestFlag(id,decoded[4+id])).ToArray();
            observations.Add(new(i,f.Op,f.Compression,hex,DecodedLength:decoded.Length,
                CompletedFlags:flags,DecodedSha256:Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(decoded)),
                DecodedBase64:Convert.ToBase64String(decoded)));
        }
        else observations.Add(new(i,f.Op,f.Compression,hex));
    }
    // Empty notices on repeat/ineligible C31 are an observed outcome, not a
    // synthetic packet. Keep the exact original response order for Rust.
    Console.WriteLine("OBS native quest wire "+JsonSerializer.Serialize(new{
        command,quest=(command is 31 or 33 or 34)&&request.Length>=4?(uint?)BitConverter.ToUInt16(request,2):null,
        order=frames.Select((f,i)=>new{Index=i,f.Class,f.Op,Length=f.Body.Length,f.Compression,
            Ack=f.Class==1&&f.Op==command?Convert.ToHexString(f.Body):null}).ToArray(),
        notices=observations.Select(o=>new{o.Index,o.Opcode,o.Compression,o.RawBodyHex,o.Level,o.AvailableIds,
            o.DecodedLength,o.CompletedFlags,o.DecodedSha256}).ToArray()
    }));
    return observations.ToArray();
}
List<Frame> Send(ushort op,byte[] body)
{
    var before=Durable();
    var beforePhase=player.Phase;
    var beforeMap=player.MapId;
    memory.SetLength(0);memory.Position=0;
    ((Task)dispatch.Invoke(game,[memory,player,"synthetic-job9-early-story",op,body])!).GetAwaiter().GetResult();
    memory.Position=0;
    var frames=new List<Frame>();
    while(memory.Position<memory.Length)
    {
        var raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add(new(raw[0],BitConverter.ToUInt16(raw,1),raw[16..],raw[15]));
    }
    if(character==0&&op==5&&store.ListCharacters(account) is {Count:1} roster)character=roster[0].Id;
    var after=Durable();
    var observedQuestWire=ObserveQuestResponse(op,body,frames);
    trace.Add(new{command=op,request=Convert.ToHexString(body),beforePhase,beforeMap,observedQuestWire,
        before=Projection(before),phase=player.Phase,player.DungeonId,player.MapId,
        player.Town,player.Area,player.X,player.Y,player.Dir,player.Op31Sent,player.SettlementStarted,player.SettlementPublished,
        after=Projection(after),frames=frames.Select(f=>new {f.Class,f.Op,length=f.Body.Length,
            body=f.Op is 15 or 16 or 28 or 29 or 30 or 31 or 33 or 34 or 35 or 36 or 37 or 38 or 42 or 45 or 46 or 475?Convert.ToHexString(f.Body):null}).ToArray()});
    WriteTrace();
    return frames;
}

 // These are bounded observations of the existing native dispatch, not
 // new grant, claim, activity, challenge, or card actions.
 void ObserveStoryWire(string label,ushort command,List<Frame> frames)
 {
     ushort[] notices=[14,19,23,24,31,34,35,36,37,38,71,561,1337];
     var selectedFrames=frames.Select((f,i)=>new{Frame=f,Index=i})
         .Where(x=>(x.Frame.Class==0&&notices.Contains(x.Frame.Op))||
             (x.Frame.Class==1&&(x.Frame.Op==command||command==42&&x.Frame.Op==71)))
         .Select(x=>new{x.Index,x.Frame.Class,x.Frame.Op,x.Frame.Compression,
             Length=x.Frame.Body.Length,BodyHex=x.Frame.Body.Length<=2048?Convert.ToHexString(x.Frame.Body):null,
             Sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(x.Frame.Body))}).ToArray();
     var observation=new{label,command,player.DungeonId,player.MapId,
         order=frames.Select((f,i)=>new{Index=i,f.Class,f.Op,Length=f.Body.Length}).ToArray(),selectedFrames};
     settlementObservations.Add(observation);
     Console.WriteLine("OBS native story wire "+JsonSerializer.Serialize(observation));
 }
 // Read only this fixture's synthetic AdventureAccounts member. Never
 // select the full world document, account records, or unrelated members.
 (long Revision,string Presence,JsonElement? Value) ReadSyntheticAdventure()
 {
     using var conn=new MySqlConnection(connection);conn.Open();
     using var cmd=new MySqlCommand("SELECT revision,JSON_EXTRACT(globals_json,@ownerAdventurePath) FROM cn100_world WHERE singleton=1",conn);
     cmd.Parameters.AddWithValue("@ownerAdventurePath","$.AdventureAccounts."+JsonSerializer.Serialize(account));
     using var reader=cmd.ExecuteReader();
     if(!reader.Read())throw new InvalidDataException("missing synthetic native world");
     long revision=reader.GetInt64(0);
     if(reader.IsDBNull(1))return (revision,"SQL-null-or-missing",null);
     using var raw=JsonDocument.Parse(reader.GetString(1));
     return (revision,raw.RootElement.ValueKind==JsonValueKind.Null?"JSON-null":
         raw.RootElement.ValueKind==JsonValueKind.Object?"JSON-object":"JSON-other",raw.RootElement.Clone());
 }
 void ObserveStoryState(string label)
 {
     // Fresh store reload, read-only AdventureFor/token/Challenges(false).
     // AdventureData itself applies service-week/month projections, so it is
     // separately named as normalized data, not claimed raw SQL state.
     var rawBefore=ReadSyntheticAdventure();
     var reopened=new CharStore(cfg,log,output);
     var committedRole=reopened.FindCharacter(character)!;
     var dataMethod=typeof(CharStore).GetMethod("AdventureData",Flags)!;
     object? adventure=dataMethod.Invoke(reopened,[account]);
     var normalized=JsonSerializer.SerializeToElement(adventure,adventure!.GetType());
     var challenges=reopened.AdventureChallenges(account,refreshRoster:false)
         .Where(x=>x.Id is 58 or 59 or 60).ToArray();
     var round=player.CardRound;
     int member=round==null?-1:Array.IndexOf(round.Members,player);
     uint? cardGold=member>=0&&round!.Gold.TryGetValue(member,out uint draw)?draw:null;
     var rawAfter=ReadSyntheticAdventure();
     string[] rawFields=rawAfter.Value is {ValueKind:JsonValueKind.Object} rawObject
         ?rawObject.EnumerateObject().Select(x=>x.Name).Order().ToArray():[];
     string[] normalizedFields=normalized.EnumerateObject().Select(x=>x.Name).Order().ToArray();
     var observation=new{label,world=WorldRevision(),
         rawAdventureSql=new{rawAfter.Revision,rawAfter.Presence,rawAfter.Value,
             rawFields,rawFieldCount=rawFields.Length,unknownFields=rawFields.Except(normalizedFields).ToArray(),
             missingFields=normalizedFields.Except(rawFields).ToArray(),
             stableAcrossRead=rawBefore.Revision==rawAfter.Revision&&rawBefore.Presence==rawAfter.Presence&&
                 rawBefore.Value?.GetRawText()==rawAfter.Value?.GetRawText()},
         accountAdventureNormalized=normalized,
         challengeToken=reopened.AdventureChallengeToken(account),challenges,
         teamProgress=reopened.AdventureFor(account),sessionAdventure=player.Adventure,
         battlePassEnabled=game.Activities.Enabled(2520),
         rewardGrade=player.Perks.HasRewardGrade,blackDiamond=player.Perks.BlackDiamond,
         cardGold,player.FreeCardIndex,player.FreeCardClaimed,
         roleGold=CharStore.GetGold(committedRole),roleExp=CharStore.GetExp(committedRole),roleLevel=committedRole.Level,
         roleSkills=CharStore.GetSkills(committedRole).OrderBy(kv=>kv.Key).Select(kv=>new{Id=kv.Key,Rank=kv.Value.Level,kv.Value.Slot}).ToArray(),
         roleSpentSp=CharStore.GetSpSpent(committedRole),roleAvailableSp=CharStore.AvailableSp(committedRole),
         roleAvailableTp=CharStore.AvailableTp(committedRole)};
     settlementObservations.Add(observation);
     Console.WriteLine("OBS native story state "+JsonSerializer.Serialize(observation));
 }

bool Reply(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==1);
bool Has(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==0&&f.Op==op);
int Count(List<Frame> frames,ushort op)=>frames.Count(f=>f.Class==0&&f.Op==op);
bool ExpNotice(List<Frame> frames,CharRow row)=>frames.Any(f=>f.Class==0&&f.Op==37&&f.Body.Length>=9&&
    f.Body[0]==row.Level&&BitConverter.ToUInt64(f.Body,1)==Packets.ClientExperience(row.Level,CharStore.GetExp(row)));

// Same C5 ordinary request shape already exercised by native creation regression.
byte[] nameBytes=Encoding.GetEncoding(54936).GetBytes(name);
byte[] create=new byte[5+nameBytes.Length+4+4];
create[0]=job;BitConverter.GetBytes((uint)nameBytes.Length).CopyTo(create,1);nameBytes.CopyTo(create,5);
create[5+nameBytes.Length+2]=255;
var creation=Send(5,create);
var born=Durable()!;
Check(Reply(creation,5)&&born.Id==character&&born.Job==job&&born.Level==1&&CharStore.GetExp(born)==0&&
    CharStore.GetFatigue(born)==156&&!CharStore.IsTutorialFinished(born)&&player.Selected==null,
    "actual C5 creates durable unselected level1 job9 role");
var selected=Send(4,[0,0]);
Check(Reply(selected,4)&&player.Selected?.Id==character&&player.Phase=="Town"&&!CharStore.IsTutorialFinished(player.Selected!),
    "actual C4 selects correct native role");
var begin=Send(120,[]);
Check(Reply(begin,15)&&Reply(begin,16)&&Has(begin,27)&&Has(begin,28)&&Has(begin,29)&&
    player.Phase=="DungeonSelect"&&player.DungeonId==dungeon&&player.MapId==maps[0]&&
    CharStore.GetFatigue(Durable()!)==156,"C120 uses actual internal selector C15/C16 and original first map, no fatigue");
int kills=0,clearNotices=0;
for(int i=0;i<maps.Length;i++)
{
    Check(player.MapId==maps[i]&&player.Phase==(i==0?"DungeonSelect":"Dungeon"),"native arrival at "+maps[i]);
    var loaded=Send(37,[]);
    Check(Reply(loaded,37)&&Has(loaded,30)&&player.Phase=="Dungeon"&&Count(loaded,31)==0,
        "actual C37 loads native room, not a terminal clear "+maps[i]);
    foreach(int actor in enemies[i])
    {
        var placement=Packets.BaseRoomMonsters(maps[i]).Single(a=>a.Item1==actor);
        var before=Durable()!;
        uint baseExp=Packets.MonsterKillExp(placement.Item3,before.Level,1.0,player.DungeonDifficulty);
        uint expected=checked(baseExp*2);
        byte[] body=new byte[38];BitConverter.GetBytes((uint)actor).CopyTo(body,0);
        var death=Send(39,body);kills++;clearNotices+=Count(death,31);
        var after=Durable()!;
        Check(Has(death,38)&&player.KilledByMap.TryGetValue(maps[i],out var dead)&&dead.Contains((uint)actor)&&
            CharStore.GetExp(after)==CharStore.GetExp(before)+expected&&ExpNotice(death,after)&&
            player.Selected==after&&CharStore.GetFatigue(after)==156,"actual C39 and exact original-table EXP "+expected+" actor "+actor+" in "+maps[i]);
        bool terminal=i==maps.Length-1;
        Check(Count(death,31)==(terminal?1:0)&&CharStore.IsTutorialFinished(after)==terminal,
            terminal?"actual terminal enemy completes native tutorial before notification":"intermediate enemy has no completion");
        // A subsequent genuine duplicate report is a replay, not another kill.
        if(i==1&&actor==401)
        {
            var duplicate=Send(39,body);
            Check(Durable()==after&&!Has(duplicate,31)&&player.Kills==kills,
                "same native room actor replay cannot award EXP or complete again");
        }
    }
    if(i==maps.Length-1)break;
    var move=new byte[64];move[0]=(byte)(i+1);
    var moved=Send(45,move);
    Check(Reply(moved,45)&&Has(moved,29)&&player.MapId==maps[i+1],
        "actual C45 native adjacent route into "+maps[i+1]);
}
Check(kills==16&&clearNotices==1&&player.Op31Sent&&player.SettlementStarted&&CharStore.IsTutorialFinished(Durable()!),
    "original seven-room job9 completed through sixteen source actors and one N31");
var completed=Durable()!;
var settled=Send(46,new byte[16]);
Check(!Has(settled,34)&&!Has(settled,35)&&!Reply(settled,46)&&CharStore.IsTutorialFinished(Durable()!)&&
    CharStore.GetExp(Durable()!)==CharStore.GetExp(completed),"current native tutorial C46 saves completion without ordinary card settlement");
var before475=Durable()!;
var expected475=before475.Level<2?Math.Max(CharStore.GetExp(before475),CharStore.TotalExpForLevel(2)):CharStore.GetExp(before475);
var catchup=Send(475,[]);
var after475=Durable()!;
Check(Reply(catchup,475)&&ExpNotice(catchup,after475)&&Has(catchup,21)&&after475.Level>=2&&
    CharStore.GetExp(after475)==expected475,"actual post-tutorial C475 exact remaining level2 EXP if any, N37 and N21");
var exit=Send(42,[]);
var afterExit=Durable()!;
Check(Reply(exit,42)&&player.Phase=="Town"&&player.Town==38&&player.Area==0&&player.X==1677&&player.Y==222&&
    player.Dir==5&&CharStore.IsTutorialFinished(afterExit)&&CharStore.GetFatigue(afterExit)==156&&
    CharStore.GetExp(afterExit)==CharStore.GetExp(after475),"actual C42 normal original return location without ordinary fatigue or extra EXP");
Send(7,[]);
player.Roster=store.ListCharacters(account);
var reselection=Send(4,[0,0]);
Check(Reply(reselection,4)&&player.Phase=="Town"&&player.Selected!.Id==character&&CharStore.IsTutorialFinished(Durable()!),
    "re-selection from real durable role preserves tutorial completion");
var noRestart=Send(120,[]);
Check(!Reply(noRestart,16)&&player.Phase=="Town"&&CharStore.IsTutorialFinished(Durable()!)&&
    CharStore.GetExp(Durable()!)==CharStore.GetExp(afterExit),"actual ready event cannot start finished tutorial again");

const uint quest=3145, nextQuest=4873, storyDungeon=3;
uint[] storyMaps=[76121,76122,76123,76124,76125,76126];
(byte X,byte Y)[] storyCells=[(0,1),(1,1),(2,1),(2,0),(3,0),(4,0)];
int[][] storyActors=[[402,403,404,405],[406,407,408,409,410],[411,412,413,414,415,416,417],
    [418,419,420,421,422],[423,424,425,426,427,428],[429]];
long[] fixedRewards=[10165055,101010438,400080187,400130184,400180184,400230182,400280189];
var story=SirocoQuestChain.ForQuest(quest)!;
Check(story is {Dungeon:storyDungeon,Maze:1,First:76121,Boss:76126}&&
    story.Rooms.Select(r=>r.Id).SequenceEqual(storyMaps)&&
    story.Rooms.Select(r=>(r.X,r.Y)).SequenceEqual(storyCells)&&
    story.Rooms.All(r=>!r.Layer)&&SirocoQuestChain.IsEndRoom(story,storyMaps[^1]),
    "runtime original story 3145 six-cell route and terminal");
Check(StoryEntry.At(38,2) is {Id:2,Level:1,Finished:0}&&
    StoryEntry.ForSelection(Durable(),storyDungeon) is {Gate:2,Level:1,FixedDifficulty:0,StartCost:1},
    "runtime original dungeon3 gate38/2 and fixed difficulty");
for(int i=0;i<storyMaps.Length;i++)
{
    var actors=Packets.BaseRoomMonsters(storyMaps[i])
        .Where(a=>a.Item5!=1&&!Packets.IsExtendedFriend(storyMaps[i],a.Item1)).ToArray();
    Check(actors.Select(a=>(int)a.Item1).SequenceEqual(storyActors[i])&&
        Packets.RoomMonsterCount(storyMaps[i])==storyActors[i].Length,
        "runtime native enemy set "+storyMaps[i]);
}
// extended-quest-rooms.json overrides the compressed epic room for 76126.
var bossActors=Packets.BaseRoomMonsters(storyMaps[^1]);
Check(bossActors.Any(a=>a.Item1==429&&a.Item2==107000903&&a.Item3==3&&a.Item4==3)&&
    bossActors.Any(a=>a.Item1==430&&a.Item2==107000906&&a.Item3==3)&&Packets.IsExtendedFriend(storyMaps[^1],430),
    "runtime native boss actor429 code107000903 Lv3 and excluded friendly actor430");
var tutorialHandoff=Durable()!;
Check(tutorialHandoff.Level==2&&CharStore.GetExp(tutorialHandoff)==1248&&
    CharStore.GetGold(tutorialHandoff)==0&&CharStore.GetInventory(tutorialHandoff).Count==0&&
    CharStore.GetAcceptedQuests(tutorialHandoff).Count==0&&CharStore.GetCompletedQuests(tutorialHandoff).Count==0&&
    CharStore.GetFatigue(tutorialHandoff)==156&&CharStore.IsTutorialFinished(tutorialHandoff)&&
    player.Phase=="Town"&&QuestCatalog.CharacterEligible(tutorialHandoff,quest)&&QuestCatalog.RequirementsMet(tutorialHandoff,quest)&&
    QuestCatalog.RequirementsMet(tutorialHandoff,nextQuest)==false,
    "actual unmodified tutorial handoff Lv2 EXP1248 gold0 empty quests and bag, only initial quest requirements");
byte[] QuestBody(ushort op,uint id,ushort choice=ushort.MaxValue)
{
    var body=new byte[op==31?4:6];body[0]=(byte)op;BitConverter.GetBytes((ushort)id).CopyTo(body,2);
    if(op==34)BitConverter.GetBytes(choice).CopyTo(body,4);
    return body;
}
List<Frame> Quest(ushort op,uint id)=>Send(op,QuestBody(op,id));
bool Denied(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==0);
long ItemCount(CharRow row,long item)=>CharStore.GetInventory(row).Where(x=>x.ItemId==item).Sum(x=>x.Count);
long WorldRevision()
{
    using var conn=new MySqlConnection(connection);conn.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",conn);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
string RawRole()
{
    using var conn=new MySqlConnection(connection);conn.Open();
    using var cmd=new MySqlCommand("SELECT snapshot_json FROM cn100_characters WHERE character_id=@id AND account_id=@account",conn);
    cmd.Parameters.AddWithValue("@id",character);cmd.Parameters.AddWithValue("@account",account);
    return (string)cmd.ExecuteScalar()!;
}
uint[] RawAccepted(string raw)
{
    var role=JsonSerializer.Deserialize<CharRow>(raw)!;
    using var state=JsonDocument.Parse(role.StateJson);
    return state.RootElement.TryGetProperty("accepted_quests",out var arr)
        ? arr.EnumerateArray().Select(v=>v.GetUInt32()).ToArray() : [];
}
bool SameExceptAccepted(string before,string after)
{
    var old=JsonSerializer.Deserialize<CharRow>(before)!;
    var next=JsonSerializer.Deserialize<CharRow>(after)!;
    var oldState=JsonNode.Parse(old.StateJson)!.AsObject();
    var nextState=JsonNode.Parse(next.StateJson)!.AsObject();
    oldState.Remove("accepted_quests");nextState.Remove("accepted_quests");
    return old==(next with {StateJson=old.StateJson})&&JsonNode.DeepEquals(oldState,nextState);
}
// The original C36 reports coordinates and area. This is a server-only
// synthetic area transition, not an assertion about physical map portals.
// The C42 assertion above verified the actual tutorial return position.
ushort observedX=checked((ushort)route.Position[0]),observedY=checked((ushort)route.Position[1]);
byte observedDir=5;
List<Frame> Area(byte area)
{
    var body=new byte[10];BitConverter.GetBytes(38u).CopyTo(body,0);body[4]=area;
    BitConverter.GetBytes(observedX).CopyTo(body,5);BitConverter.GetBytes(observedY).CopyTo(body,7);body[9]=observedDir;
    return Send(36,body);
}
byte[] selection=new byte[25];BitConverter.GetBytes(storyDungeon).CopyTo(selection,0);
string beforeAcceptanceRaw=RawRole();
long beforeAcceptanceRev=WorldRevision();
Check(RawAccepted(beforeAcceptanceRaw).Length==0,"direct MySQL tutorial handoff raw accepted list empty");
var lockedNext=Quest(31,nextQuest);
Check(Denied(lockedNext,31)&&Durable()==tutorialHandoff&&RawRole()==beforeAcceptanceRaw&&
    WorldRevision()==beforeAcceptanceRev,"before 3145, native next quest4873 cannot be accepted or write");
var accepted=Quest(31,quest);
var acceptedRole=Durable()!;
string acceptedRaw=RawRole();long acceptedRev=WorldRevision();
Check(Reply(accepted,31)&&CharStore.GetAcceptedQuests(acceptedRole).SequenceEqual(new[]{quest})&&
    RawAccepted(acceptedRaw).SequenceEqual(new[]{quest})&&
    !CharStore.GetCompletedQuests(acceptedRole).Contains(quest)&&CharStore.QuestRemaining(acceptedRole,quest)>0&&
    SirocoQuestChain.ForDungeon(storyDungeon,CharStore.GetAcceptedQuests(acceptedRole),acceptedRole)?.Quest==quest&&
    SameExceptAccepted(beforeAcceptanceRaw,acceptedRaw)&&acceptedRev==beforeAcceptanceRev+1,
    "actual C31 records exactly raw [3145], all other role scalars and assets unchanged and one world revision");
Console.WriteLine($"OBS C31 first raw=[{string.Join(",",RawAccepted(acceptedRaw))}] world={beforeAcceptanceRev}->{acceptedRev} XP={CharStore.GetExp(acceptedRole)} gold={CharStore.GetGold(acceptedRole)}");
var repeatAcceptance=Quest(31,quest);
Check(Reply(repeatAcceptance,31)&&Durable()==acceptedRole&&RawRole()==acceptedRaw&&
    WorldRevision()==acceptedRev&&CharStore.GetAcceptedQuests(Durable()!).SequenceEqual(new[]{quest}),
    "actual repeated active C31 original success without second durable write or award");
Console.WriteLine($"OBS C31 replay raw=[{string.Join(",",RawAccepted(RawRole()))}] world={acceptedRev}->{WorldRevision()}");
var premature=Quest(34,quest);
Check(Denied(premature,34)&&Durable()==acceptedRole&&RawRole()==acceptedRaw&&WorldRevision()==acceptedRev,
    "incomplete 3145 C34 cannot award quest or write");
var wrongGate=Area(0);
Check(player.Phase=="Town"&&player.Town==38&&player.Area==0&&Has(wrongGate,23),"C36 genuine town area0 selection");
var beforeWrong=Durable()!;
var wrongEntry=Send(16,selection);
Check(Denied(wrongEntry,16)&&player.Phase=="Town"&&Durable()==beforeWrong,
    "C16 wrong original gate rejected before payment or role mutation");
var gate=Area(2);
Check(Has(gate,23)&&player.Town==38&&player.Area==2&&player.Phase=="Town","actual C36 sets original gate38/2");
var selector=Send(15,[]);
Check(Reply(selector,15)&&Has(selector,27)&&Has(selector,561),"actual C15 original selector and quest snapshot");
var preEntry=Durable()!;
var entered=Send(16,selection);
Check(Reply(entered,16)&&Has(entered,29)&&player.Phase=="DungeonSelect"&&player.DungeonId==storyDungeon&&
    player.MapId==storyMaps[0]&&player.DungeonDifficulty==0&&player.ActiveDungeonRoute?.Quest==quest&&
    CharStore.GetFatigue(Durable()!)==CharStore.GetFatigue(preEntry)-1,
    "actual C16 enters the correct paid story room with one original start fatigue");
int storyKills=0,storyClearNotices=0;
for(int i=0;i<storyMaps.Length;i++)
{
    uint map=storyMaps[i];
    Check(player.MapId==map&&player.Phase=="DungeonSelect","native story room arrival awaiting C37 "+map);
    var loaded=Send(37,[]);
    Check(Reply(loaded,37)&&loaded.Any(f=>f.Class==0&&f.Op==30&&f.Body.SequenceEqual(new byte[5]))&&
        player.Phase=="Dungeon"&&!player.SettlementStarted,
        "native story C37 confirmed load "+map);
    foreach(int actor in storyActors[i])
    {
        bool last=i==storyMaps.Length-1&&actor==storyActors[i][^1];
        byte[] death=new byte[38];BitConverter.GetBytes((uint)actor).CopyTo(death,0);
        var before=Durable()!;
        var result=Send(39,death);storyKills++;storyClearNotices+=Count(result,31);
        if(i==0&&actor==storyActors[i][0]||last)ObserveStoryWire(last?"terminal C39":"first C39",39,result);
        var after=Durable()!;
        Console.WriteLine($"OBS story C39 map={map} actor={actor} level={before.Level}->{after.Level} XP={CharStore.GetExp(before)}->{CharStore.GetExp(after)} fatigue={CharStore.GetFatigue(before)}->{CharStore.GetFatigue(after)} gold={CharStore.GetGold(before)}->{CharStore.GetGold(after)} N31={Count(result,31)}");
        Check(Has(result,38)&&player.KilledByMap.TryGetValue(map,out var dead)&&dead.Contains((uint)actor)&&
            player.Selected==after&&CharStore.GetExp(after)>=CharStore.GetExp(before)&&Count(result,31)==(last?1:0),
            "actual enemy report persists original story progress "+map+"/"+actor);
        if(i==0&&actor==storyActors[i][0] || last)
        {
            long revision=WorldRevision();
            var duplicate=Send(39,death);
            ObserveStoryWire(last?"terminal C39 replay":"first C39 replay",39,duplicate);
            Check(Durable()==after&&WorldRevision()==revision&&!Has(duplicate,31)&&player.Kills==storyKills,
                "same-room actor replay cannot duplicate reward "+map+"/"+actor);
        }
    }
    if(i==storyMaps.Length-1)break;
    var move=new byte[64];move[0]=storyCells[i+1].X;move[1]=storyCells[i+1].Y;
    var moved=Send(45,move);
    Check(Reply(moved,45)&&moved.Any(f=>f.Class==0&&f.Op==29&&f.Body.Length>=23&&
        f.Body[0]==storyCells[i+1].X&&f.Body[1]==storyCells[i+1].Y&&f.Body[13]==1&&
        BitConverter.ToUInt32(f.Body,14)==storyMaps[i+1])&&player.MapId==storyMaps[i+1]&&
        player.Phase=="DungeonSelect",
        "native C45 adjacent original story route and first-load N29 "+storyMaps[i+1]);
}
var bossCleared=Durable()!;
Console.WriteLine($"OBS terminal kills={storyKills} N31={storyClearNotices} started={player.SettlementStarted} published={player.SettlementPublished} tutorialFlag={player.Op31Sent} remaining={CharStore.QuestRemaining(bossCleared,quest)} rawReady={CharStore.WisdomReady(bossCleared,quest)} XP={CharStore.GetExp(bossCleared)} level={bossCleared.Level}");
    // Ordinary C39 gates N31 on SettlementStarted. Op31Sent is the tutorial flag.
Check(storyKills==28&&storyClearNotices==1&&player.SettlementStarted&&!player.SettlementPublished&&
    CharStore.QuestRemaining(bossCleared,quest)==0&&CharStore.WisdomReady(bossCleared,quest)&&
    !CharStore.GetCompletedQuests(bossCleared).Contains(quest),
    "terminal native boss produces exactly one N31 and a durable ready objective, not hand-in");
ObserveStoryState("before C46");
var settledStory=Send(46,new byte[16]);
ObserveStoryWire("C46",46,settledStory);
ObserveStoryState("after C46");
var afterSettlement=Durable()!;
Console.WriteLine("OBS C46 before="+JsonSerializer.Serialize(Projection(bossCleared))+
    " after="+JsonSerializer.Serialize(Projection(afterSettlement))+" raw_after="+RawRole());
Check(player.SettlementPublished&&Has(settledStory,34)&&Has(settledStory,35)&&!Reply(settledStory,46)&&
    CharStore.GetExp(afterSettlement)>=CharStore.GetExp(bossCleared)&&CharStore.QuestRemaining(afterSettlement,quest)==0,
    "actual native ordinary story C46 publishes one result and persists progress");
long settledRevision=WorldRevision();
var replaySettlement=Send(46,new byte[16]);
ObserveStoryWire("C46 replay",46,replaySettlement);
ObserveStoryState("after C46 replay");
Check(!Has(replaySettlement,34)&&!Has(replaySettlement,35)&&Durable()==afterSettlement&&WorldRevision()==settledRevision,
    "same-story C46 duplicate has no result, second EXP or persistent mutation");
ObserveStoryState("before C42 exit");
var storyExit=Send(42,[]);
ObserveStoryWire("C42 exit",42,storyExit);
ObserveStoryState("after C42 exit");
var beforeHandIn=Durable()!;
Check(Reply(storyExit,42)&&player.Phase=="Town"&&player.Town==38&&player.Area==2&&
    CharStore.QuestRemaining(beforeHandIn,quest)==0,"actual C42 returns to original entered area with durable ready objective");
var reward=QuestRewards.Resolve(beforeHandIn,quest,ushort.MaxValue);
Check(reward.HasValue&&reward.Value.Items.OrderBy(x=>x.Item).SequenceEqual(fixedRewards.Order().Select(x=>(x,1L))),
    "current native job9 exact seven fixed quest3145 items, no selection needed");
ObserveStoryState("before C34 3145");
var handIn=Quest(34,quest);
ObserveStoryWire("C34 3145",34,handIn);
ObserveStoryState("after C34 3145");
var completedStory=Durable()!;
Console.WriteLine("OBS C34 3145 before="+JsonSerializer.Serialize(Projection(beforeHandIn))+
    " after="+JsonSerializer.Serialize(Projection(completedStory))+" raw_after="+RawRole());
var capMethod=typeof(CharStore).GetMethod("StackCapacity",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)!;
foreach(long item in fixedRewards)
{
    var cat=CharStore.CategoryRange(item);
    var range=CharStore.BagRange(completedStory,item);
    int cap=Convert.ToInt32(capMethod.Invoke(null,[item]));
    var rows=CharStore.GetInventory(completedStory).Where(i=>i.ItemId==item)
        .Select(i=>new {i.Slot,i.Count,locked=CharStore.LockedInBag(completedStory,i.Slot),
            recordedDurability=CharStore.GetDurability(completedStory).TryGetValue(i.Slot,out int d)?(int?)d:null,
            projectedDurability=CharStore.GetDurabilityFor(completedStory,checked((int)item),i.Slot)}).ToArray();
    Console.WriteLine("OBS C34 item="+JsonSerializer.Serialize(new{item,catStart=cat.Start,catEnd=cat.End,
        bagStart=range.Start,bagEnd=range.End,currentCapacity=cap,separate=CharStore.SeparateCopies(item),
        wornSlot=EquipmentMetadata.WornSlot(item),rarity=EquipmentMetadata.Rarity(item),
        requiredLevel=EquipmentMetadata.Level(item),maxDurability=RepairCatalog.MaxDurability(checked((int)item)),rows}));
}
Check(Reply(handIn,34)&&CharStore.GetCompletedQuests(completedStory).Contains(quest)&&
    !CharStore.GetAcceptedQuests(completedStory).Contains(quest)&&
    fixedRewards.All(item=>ItemCount(completedStory,item)==ItemCount(beforeHandIn,item)+1)&&
    CharStore.GetGold(completedStory)==CharStore.GetGold(beforeHandIn)+(long)reward!.Value.Gold&&
    CharStore.GetExp(completedStory)>CharStore.GetExp(beforeHandIn)&&
    ExpNotice(handIn,completedStory)&&QuestCatalog.RequirementsMet(completedStory,nextQuest),
    "actual C34 grants exact seven fixed items, original gold and earned EXP, unlocks next quest");
long handedRevision=WorldRevision();
var replayHandIn=Quest(34,quest);
Check(Denied(replayHandIn,34)&&Durable()==completedStory&&WorldRevision()==handedRevision,
    "replayed completed 3145 cannot grant second quest reward");
Check(NpcQuests.Handles(nextQuest)&&NpcQuests.Destination(nextQuest)==1&&NpcQuests.Items(nextQuest).Length==0,
    "next original quest4873 native NPC1 with no material cost");
var acceptNext=Quest(31,nextQuest);
var beforeNpc=Durable()!;
Check(Reply(acceptNext,31)&&CharStore.GetAcceptedQuests(beforeNpc).Contains(nextQuest)&&
    NpcQuests.Remaining(beforeNpc,nextQuest)>0,"actual C31 accepts newly eligible quest4873");
long wrongNpcRevision=WorldRevision();
var wrongTalk=Quest(33,nextQuest);
Check(Denied(wrongTalk,33)&&Durable()==beforeNpc&&WorldRevision()==wrongNpcRevision,
    "actual quest4873 first NPC conversation at gate38/2 rejected without progress");
var earlyNext=Quest(34,nextQuest);
Check(Denied(earlyNext,34)&&Durable()==beforeNpc&&WorldRevision()==wrongNpcRevision,
    "actual quest4873 C34 before original conversation rejected");
var npcArea=Area(0);
Check(player.Town==38&&player.Area==0&&player.Phase=="Town"&&Has(npcArea,23),"actual C36 returns to native NPC area38/0");
var talk=Quest(33,nextQuest);
var afterNpc=Durable()!;
Check(Reply(talk,33)&&Has(talk,561)&&NpcQuests.Remaining(afterNpc,nextQuest)==0&&
    !CharStore.GetCompletedQuests(afterNpc).Contains(nextQuest),
    "actual C33 stores native NPC dialogue readiness, not automatic completion");
var npcReward=QuestRewards.Resolve(afterNpc,nextQuest,ushort.MaxValue);
Check(npcReward.HasValue,"current native quest4873 reward resolves without invented item selection");
ObserveStoryState("before C34 4873");
var finishNext=Quest(34,nextQuest);
ObserveStoryWire("C34 4873",34,finishNext);
ObserveStoryState("after C34 4873");
var finishedRole=Durable()!;
Console.WriteLine("OBS C34 4873 before="+JsonSerializer.Serialize(Projection(afterNpc))+
    " after="+JsonSerializer.Serialize(Projection(finishedRole))+" raw_after="+RawRole());
Check(Reply(finishNext,34)&&CharStore.GetCompletedQuests(finishedRole).Contains(nextQuest)&&
    !CharStore.GetAcceptedQuests(finishedRole).Contains(nextQuest)&&
    CharStore.GetExp(finishedRole)>=CharStore.GetExp(afterNpc)&&
    CharStore.GetGold(finishedRole)==CharStore.GetGold(afterNpc)+(long)npcReward!.Value.Gold&&
    npcReward.Value.Items.GroupBy(i=>i.Item).All(g=>ItemCount(finishedRole,g.Key)==ItemCount(afterNpc,g.Key)+g.Sum(i=>i.Count)),
    "actual C34 finishes 4873 with native resolved reward");
long finishRevision=WorldRevision();
var replayNext=Quest(34,nextQuest);
Check(Denied(replayNext,34)&&Durable()==finishedRole&&WorldRevision()==finishRevision,
    "replayed completed 4873 cannot grant second reward");
Send(7,[]);player.Roster=store.ListCharacters(account);
var finalSelection=Send(4,[0,0]);
Check(Reply(finalSelection,4)&&player.Selected==Durable()&&
    JsonSerializer.Serialize(Projection(Durable()))==JsonSerializer.Serialize(Projection(finishedRole))&&
    CharStore.GetCompletedQuests(Durable()!).Contains(quest)&&CharStore.GetCompletedQuests(Durable()!).Contains(nextQuest),
    "actual durable role reselect retains both earned quest records and assets");
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"isolated MySQL validates with no local fallback");
WriteTrace(true);
Console.WriteLine($"JOB9_NATIVE_EARLY_STORY_ORACLE {passed} actual assertions; trace={Path.Combine(output,"job9-early-story-server-oracle.json")}");
internal sealed record Frame(byte Class,ushort Op,byte[] Body,byte Compression);
internal sealed record CompletedQuestFlag(int Id,byte Flag);
internal sealed record QuestWireObservation(int Index,ushort Opcode,byte Compression,string RawBodyHex,
    uint? Level=null,uint[]? AvailableIds=null,int? DecodedLength=null,CompletedQuestFlag[]? CompletedFlags=null,
    string? DecodedSha256=null,string? DecodedBase64=null);
