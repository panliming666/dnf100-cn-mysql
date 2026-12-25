using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

const uint parent=3347,child=3425,next=3426,dungeon=61,firstMap=76330,targetMap=76331,objectCode=109001851;
const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
int passed=0,failed=0;
void Check(bool ok,string name)
{
    if(ok){passed++;Console.WriteLine("PASS "+name);}
    else {failed++;Console.WriteLine("FAIL "+name);}
}
void Require(bool ok,string name)
{
    Check(ok,name);
    if(!ok)throw new InvalidOperationException("Fixture failed: "+name);
}
if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")))
    throw new InvalidOperationException("Explicit disposable audit connection is required.");
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var cfg=new AppConfig();
string connection=MySqlNativeStorage.Connection(cfg);
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1" || db.Port!=33360 ||
   !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") ||
   db.UserID!="cn100_audit" || string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Dedicated local synthetic audit schema only.");
using(var preflight=new MySqlConnection(connection))
{
    preflight.Open();
    using var version=new MySqlCommand("SELECT VERSION()",preflight);
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"", @"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("Audit needs MySQL 8.4.13.");
    using var tables=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(tables.ExecuteScalar())!=0)throw new InvalidOperationException("Audit schema must be empty.");
}
var folder=Path.GetFullPath(Path.Combine("artifacts","quest-object-wallet-mysql",db.Database));
Directory.CreateDirectory(folder);
var log=new FileLog(folder);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,folder);
Require(store.Backend=="mysql" && store.Counts()==(0,0) && !GmPanelRates.FreeFatigue,
    "fresh isolated MySQL and ordinary fatigue");
const string account="object_wallet_audit";
Require(store.CreateAccount(account,"synthetic-only"),"synthetic account creation");
var row=store.CreateCharacter(account,"钱包审计",0,0,0)!;
row=store.SetLevel(account,row.Id,48)!;
row=store.SetTutorialFinished(account,row.Id)!;
row=store.SetFatigue(account,row.Id,156)!;
var state=JsonNode.Parse(row.StateJson)!.AsObject();
// Seed the actual gate and preceding parent receipt; never seed the tested objective as ready.
state["completed_quests"]=new JsonArray(3332,3346);
var accepted=new List<uint>{parent};
Require(EpicQuests.AddNextSteps(accepted,new HashSet<uint>{3332,3346}) &&
    accepted.SequenceEqual(new[]{parent,child}),"native ordered parent activates the first child");
state["accepted_quests"]=new JsonArray(accepted.Select(x=>JsonValue.Create(x)).ToArray());
var commit=typeof(CharStore).GetMethod("CommitCharacterState",Flags,null,[typeof(CharRow),typeof(string)],null)!;
row=(CharRow)commit.Invoke(store,[row,state.ToJsonString()])!;
var route=SirocoQuestChain.ForQuest(child);
Require(route is {Quest:child,Dungeon:dungeon,First:firstMap,Boss:targetMap,Maze:5} &&
    route.Rooms.Length==2 && route.Rooms.Any(r=>r is {Id:targetMap,X:1,Y:0,Layer:false}),
    "exact native dungeon61 child3425 two-room route");
Require(QuestObjects.Find(dungeon,targetMap,objectCode) is {Quest:child,Count:1,Collection:false} &&
    EpicQuests.ParentOf(child)==parent && EpicQuests.NextStep(parent,CharStore.GetCompletedQuests(row))==child &&
    QuestCatalog.RequirementsMet(row,parent) && QuestCatalog.CharacterEligible(row,child),
    "real native object, parent and active eligibility");
var reward=QuestRewards.Resolve(row,child,ushort.MaxValue);
Require(reward.HasValue && reward.Value.Gold==3132 && reward.Value.Exp==0 && reward.Value.Items.Count==0,
    "same-version production reward data resolves exactly 3132 gold, no EXP or items");
var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",Flags)!.GetValue(game)!;
using var memory=new MemoryStream();
var player=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Stream=memory,Phase="Town",Town=39,Area=5,GamePort=10019};
online[row.Id]=player;
Require(StoryEntry.ForSelection(row,dungeon) is {} door &&
    StoryEntry.Check(player,door,1,0)==null,"original dungeon gate at town39 area5");
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",Flags)!;
List<Frame> Send(ushort op,byte[] body)
{
    memory.SetLength(0);memory.Position=0;
    ((Task)dispatch.Invoke(game,[memory,player,"synthetic-object-wallet",op,body,null,null])!).GetAwaiter().GetResult();
    memory.Position=0;
    var frames=new List<Frame>();
    while(memory.Position<memory.Length)
    {
        var raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add(new(raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames;
}
bool Reply(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==1);
bool Has(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==0&&f.Op==op);
bool Wallet(Frame f,int gold)=>f.Class==0&&f.Op==14&&f.Body.SequenceEqual(Packets.GoldWallet14((uint)gold));
CharRow Saved()=>new CharStore(cfg,log,folder).FindCharacter(row.Id)!;
void Load()
{
    var frames=Send(37,[]);
    Require(Reply(frames,37)&&player.Phase=="Dungeon","actual C37 loads native room "+player.MapId);
}
byte[] Obj(uint code)
{
    var body=new byte[74];BitConverter.GetBytes(code).CopyTo(body,0);
    body[4]=body[5]=byte.MaxValue;body[37]=1;
    return body;
}
byte[] Death(uint actor)
{
    var body=new byte[38];BitConverter.GetBytes(actor).CopyTo(body,0);return body;
}
var entry=new byte[25];BitConverter.GetBytes(dungeon).CopyTo(entry,0);
var open=Send(16,entry);
Require(Reply(open,16)&&Has(open,29)&&player.MapId==firstMap&&player.SirocoChainQuest==child &&
    player.ActiveDungeonRoute is {Quest:child,Dungeon:dungeon} && CharStore.GetFatigue(Saved())==155,
    "actual C16 selects the original accepted child route and charges ordinary entry");
Load();
var premature=Saved();
var wrongRoom=Send(39,Obj(objectCode));
Check(Saved()==premature&&!Has(wrongRoom,14)&&!CharStore.GetCompletedQuests(Saved()).Contains(child),
    "object report in the first room cannot advance the child or gold");
foreach(var actor in Packets.BaseRoomMonsters(firstMap).Where(m=>!Packets.IsExtendedFriend(firstMap,m.Item1)&&m.Item5!=1))
{
    var death=Send(39,Death(actor.Item1));
    Require(Has(death,38)&&player.KilledByMap.TryGetValue(firstMap,out var dead)&&dead.Contains(actor.Item1),
        "actual preceding enemy death "+actor.Item1);
}
var request=new byte[64];request[0]=1;
var move=Send(45,request);
Require(Reply(move,45)&&Has(move,29)&&player.MapId==targetMap,"actual C45 enters native object room");
Load();
var before=Saved();
int oldGold=CharStore.GetGold(before),newGold=checked(oldGold+3132);
ulong oldExp=CharStore.GetExp(before);
var bad=Obj(objectCode);bad[4]=0;
var malformed=Send(39,bad);
Check(Saved()==before&&!Has(malformed,14)&&!CharStore.GetCompletedQuests(Saved()).Contains(child),
    "non-native object-report envelope cannot award the child");
var done=Send(39,Obj(objectCode));
var after=Saved();
Check(CharStore.GetCompletedQuests(after).Contains(child)&&!CharStore.GetCompletedQuests(after).Contains(parent) &&
    CharStore.GetAcceptedQuests(after).Contains(next)&&!CharStore.GetAcceptedQuests(after).Contains(child),
    "actual object C39 atomically completes only child and activates next original step");
Check(CharStore.GetGold(after)==newGold&&CharStore.GetExp(after)==oldExp&&after==player.Selected&&
    CharStore.GetInventory(after).SequenceEqual(CharStore.GetInventory(before)),
    "actual durable reward is exactly 3132 gold with no item or EXP and selected row matches");
Check(Has(done,342)&&Has(done,21)&&Has(done,561),"existing quest notifications remain present");
Check(done.Count(f=>Wallet(f,newGold))==1,
    "actual successful child-object reply immediately publishes one N14 current wallet matching durable gold");
var replay=Send(39,Obj(objectCode));
Check(Saved()==after&&!Has(replay,14)&&!Has(replay,342)&&!Has(replay,561),
    "duplicate original object report emits no wallet or quest update and no second gold");
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(folder,"state","store.json")),
    "durable isolated MySQL validates without fallback");
Console.WriteLine($"QUEST_OBJECT_WALLET {passed} passed, {failed} failed");
return failed==0?0:1;
internal sealed record Frame(byte Class,ushort Op,byte[] Body);
