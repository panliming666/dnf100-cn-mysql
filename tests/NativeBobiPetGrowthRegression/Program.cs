using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

int checks=0;
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
const uint Bobi=100330838,Serial=90101,Reserve=90102;
const uint Quest=3581,Dungeon=91,Opening=70077,Ending=70078;
const ushort OpeningActor=414,EndingActor=415,SceneActor=416;
var form=PetProgress.Definition(Bobi);
Check(form is {Kind:258,Egg:false,Start:1,Max:20,Output:0,Quest:false},
    "actual CN100 gold Bobi template species258 start1 max20 and no evolution");
var first=PetProgress.New(1000,Bobi,Serial);
var spare=PetProgress.New(0,Bobi,Reserve);
Check(first.Level==1&&first.Exp==0&&first.Satiety>0&&first.Serial==Serial&&spare.Serial==Reserve,
    "actual two distinct instances of the same original template");
CharRow Fixture(PetItem equipped,PetItem other)=>new(1,"synthetic_bobi",0,"波比审计",73,0,
    PetInventory.Write("{}",[equipped,other]));
var sample=Fixture(first,spare);
CharRow Growth(CharRow row,uint serial,int paid)=>row with{StateJson=PetProgress.Grow(row,row.StateJson,serial,paid)};
PetItem Worn(CharRow row)=>PetInventory.Read(row).Single(p=>p.Slot==1000);
Check(Growth(sample,Serial,0)==sample&&Growth(sample,0,5)==sample&&Growth(sample,Reserve,5)==sample,
    "zero paid fatigue or a different instance cannot grow this equipped pet");
var hungry=Fixture(first with{Satiety=0},spare);
Check(Growth(hungry,Serial,5)==hungry,"empty satiety cannot grant pet growth under existing rule");
var once=Growth(sample,Serial,1);
Check(Worn(once)==(first with{Exp=1})&&PetInventory.Read(once).Single(p=>p.Slot==0)==spare,
    "current paid-fatigue fallback awards one point only to the correct instance");
var twice=Growth(once,Serial,1);
Check(Worn(twice)==(first with{Exp=2,Level=2}),"actual cumulative threshold2 gives level2");
var five=Growth(twice,Serial,3);
Check(Worn(five)==(first with{Exp=5,Level=3}),"actual cumulative threshold5 gives level3");
var max=Growth(five,Serial,1000);
Check(Worn(max)==(first with{Exp=315,Level=20})&&Growth(max,Serial,1)==max&&
    PetInventory.Read(max).Single(p=>p.Slot==0)==spare,
    "current actual cap level20 at cumulative315, no mutation beyond cap or to reserve pet");
var route=SirocoQuestChain.ForQuest(Quest);
Check(route is {Quest:3581,Dungeon:91,First:70072,Target:0,Maze:0,Boss:70078}&&
    Packets.BaseRoomMonsters(Opening).Any(m=>m.Item1==OpeningActor&&m.Item2==70136)&&
    Packets.BaseRoomMonsters(Ending).Any(m=>m.Item1==EndingActor&&m.Item2==70136)&&
    Packets.IsExtendedFriend(Ending,SceneActor),"original already verified native story route and terminal actor identifiers");
Console.WriteLine($"Native Bobi growth boundary: {checks} pure assertions.");
if(args.Length==0)return;
if(args is not ["--mysql"])throw new InvalidOperationException("Use no argument or --mysql with isolated temporary MySQL.");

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
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)
        throw new InvalidOperationException("Audit schema must be freshly created and empty.");
}
string output=Path.GetFullPath(Path.Combine("artifacts","native-bobi-growth-mysql",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();var log=new FileLog(output);
CharStore.InitializeMySql(cfg);var store=new CharStore(cfg,log,output);
CharStore Reload()=>new(cfg,log,output);
Check(store.Backend=="mysql"&&store.Counts()==(0,0)&&!GmPanelRates.FreeFatigue,
    "fresh isolated MySQL and ordinary fatigue policy");
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
const string account="bobi_growth_qa";
Check(store.CreateAccount(account,"synthetic-bobi-growth-only"),"synthetic account");
var row=store.CreateCharacter(account,"波比审计",0,0,0)!;
row=store.SetLevel(account,row.Id,73)!;
row=store.SetTutorialFinished(account,row.Id)!;
row=store.SetFatigue(account,row.Id,156)!;
var root=JsonNode.Parse(row.StateJson)!.AsObject();
// The already tested StoryTrainSettlementRegression initial quest snapshot,
// not a completed target quest or a fabricated run or entry receipt.
root["completed_quests"]=new JsonArray(3554,3580);
root["accepted_quests"]=new JsonArray(Quest);
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
row=(CharRow?)commit.Invoke(store,[row,root.ToJsonString()]) ??
    throw new InvalidOperationException("Synthetic original prerequisite snapshot failed.");
// Existing pet inventory commit, with the actual template and two distinct
// synthetic serials. Neither growth, fatigue nor quest completion is seeded.
row=store.CommitPets(row,[first,spare]) ?? throw new InvalidOperationException("Synthetic pet fixture failed");
Check(QuestCatalog.RequirementsMet(row,Quest)&&CharStore.GetAcceptedQuests(row).Contains(Quest)&&
    !CharStore.GetCompletedQuests(row).Contains(Quest)&&EpicQuests.HuntRemaining(row,Quest)==1&&
    PetInventory.Read(row).Count==2&&Worn(row)==first,
    "original accepted task, real pet template and distinct serials committed in isolated fixture");
var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
using var memory=new MemoryStream();
var player=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Stream=memory,Phase="Town",Town=9,Area=1,GamePort=10019};
if(!online.TryAdd(row.Id,player))throw new InvalidOperationException("Synthetic current owner registration");
// Use the real outer dispatcher, including the command gate and post-request
// fatigue accounting, rather than invoking DispatchCoreAsync directly.
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
(byte Class,ushort Op,byte[] Body)[] Send(ushort op,byte[] body)
{
    memory.SetLength(0);memory.Position=0;
    ((Task)dispatch.Invoke(game,[memory,player,"synthetic-bobi-growth",op,body])!).GetAwaiter().GetResult();
    memory.Position=0;
    var frames=new List<(byte Class,ushort Op,byte[] Body)>();
    while(memory.Position<memory.Length)
    {
        var raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
bool Reply((byte Class,ushort Op,byte[] Body)[] frames,ushort op)=>frames.Count(f=>f.Class==1&&f.Op==op&&f.Body[0]==1)==1;
bool Has((byte Class,ushort Op,byte[] Body)[] frames,ushort op)=>frames.Any(f=>f.Class==0&&f.Op==op);
byte[] Death(uint actor){var request=new byte[38];BitConverter.GetBytes(actor).CopyTo(request,0);return request;}
CharRow Saved()=>store.FindCharacter(row.Id)!;
bool NoGrowth(CharRow saved)=>PetInventory.Read(saved).Count==2&&Worn(saved)==first&&
    PetInventory.Read(saved).Single(p=>p.Slot==0)==spare;
void Load()
{
    var loaded=Send(37,[]);
    Check(Reply(loaded,37)&&Has(loaded,30)&&player.Phase=="Dungeon"&&!Has(loaded,102)&&NoGrowth(Saved()),
        "actual C37 loads room without pet growth "+player.MapId);
}
void Move(byte x,byte y,bool layer,uint target)
{
    var request=new byte[64];request[0]=x;request[1]=y;request[10]=(byte)(layer?1:0);
    var sent=Send(45,request);
    Check(Reply(sent,45)&&Has(sent,29)&&player.MapId==target&&player.Phase=="DungeonSelect"&&
        !Has(sent,102)&&NoGrowth(Saved()),"actual C45 transitions without pet growth "+target);
    Load();
}
try
{
    int startFatigue=CharStore.GetFatigue(Saved());
    var entry=new byte[25];BitConverter.GetBytes(Dungeon).CopyTo(entry,0);
    var opened=Send(16,entry);
    Check(Reply(opened,16)&&Has(opened,28)&&Has(opened,29)&&player.MapId==70072&&
        player.ActiveDungeonRoute is {Quest:3581,Boss:70078,Maze:0}&&
        CharStore.GetFatigue(Saved())==startFatigue-1&&player.EntryPetSerial==Serial&&player.PetFatiguePaid==1&&
        !Has(opened,102)&&NoGrowth(Saved()),
        "actual outer C16 records one paid fatigue and correct entry serial without growing either pet");
    Load();
    Move(0,0,true,70073);
    Move(0,0,true,70072);
    foreach(var (x,map) in new (byte,uint)[]{(1,70074),(2,70075),(3,70076)})
    {
        Move(x,0,false,map);
        foreach(var actor in Packets.BaseRoomMonsters(map).Where(m=>!Packets.IsExtendedFriend(map,m.Item1)&&m.Item5!=1))
        {
            // Same synthetic native death reports used in the current
            // verified train fixture; this does not simulate client damage.
            var death=Send(39,Death(actor.Item1));
            Check(Has(death,38)&&player.KilledByMap.TryGetValue(map,out var dead)&&dead.Contains(actor.Item1)&&
                !player.SettlementStarted&&!Has(death,31)&&!Has(death,102)&&NoGrowth(Saved()),
                "actual intermediate native report does not grow pet "+actor.Item1);
        }
    }
    Move(4,0,false,Opening);
    var opening=Send(39,Death(OpeningActor));
    Check(Has(opening,38)&&GameServer.StoryRoomCleared(player,Opening)&&
        !player.SettlementStarted&&!Has(opening,31)&&!Has(opening,102)&&NoGrowth(Saved()),
        "actual base room boss removal is not terminal growth");
    var early=Send(46,new byte[16]);
    Check(!Has(early,34)&&!Has(early,102)&&!player.SettlementPublished&&NoGrowth(Saved())&&
        JsonNode.Parse(Saved().StateJson)!["story_clear_entry"]==null,
        "actual premature C46 does not publish or persist pet growth");
    Move(4,0,true,Ending);
    var scene=Send(39,Death(SceneActor));
    Check(!Has(scene,31)&&!Has(scene,102)&&!player.SettlementStarted&&NoGrowth(Saved()),
        "original non-enemy scene object cannot establish a growth settlement");
    var final=Send(39,Death(EndingActor));
    Check(Has(final,38)&&final.Count(f=>f.Class==0&&f.Op==31)==1&&
        player.SettlementStarted&&GameServer.StoryRoomCleared(player,Ending)&&
        !Has(final,102)&&NoGrowth(Saved()),
        "actual final actor authorizes settlement, no growth before committed clear");
    int paid=startFatigue-CharStore.GetFatigue(Saved());
    Check(paid>0&&paid==player.PetFatiguePaid&&player.EntryPetSerial==Serial&&
        Worn(Reload().FindCharacter(row.Id)!)==first,
        "durable actually charged fatigue equals outer dispatcher paid counter; no pre-credit");
    var before=Saved();
    var expected=Growth(before,Serial,paid);
    var expectedPet=Worn(expected);
    Check(expectedPet.Exp==(uint)paid&&expectedPet.Serial==Serial&&expectedPet.Item==Bobi&&expectedPet.Slot==1000,
        "existing local fallback projects only actual paid fatigue, no guessed per-room formula");
    var result=Send(46,new byte[16]);
    Check(player.SettlementPublished&&Has(result,34)&&Has(result,35),"actual C46 publishes normal committed story settlement");
    var durable=Reload().FindCharacter(row.Id)!;
    var grown=Worn(durable);
    Check(grown==expectedPet&&PetInventory.Read(durable).Count==2&&PetInventory.Read(durable).Single(p=>p.Slot==0)==spare&&
        JsonNode.Parse(durable.StateJson)!["story_clear_entry"]?.GetValue<long>()==player.DungeonEnteredAt.UtcTicks,
        "same clear receipt and correctly identified pet growth persisted together, reserve unchanged");
    var updates=result.Where(f=>f.Class==0&&f.Op==102).ToArray();
    Check(updates.Length==1&&updates[0].Body.Length==6&&updates[0].Body[0]==grown.Level&&updates[0].Body[1]==0&&
        BitConverter.ToUInt32(updates[0].Body,2)==grown.Exp,
        "exactly one original N102 projects the committed pet level and EXP");
    var repeated=Send(46,new byte[16]);
    Check(!Has(repeated,34)&&!Has(repeated,102)&&Worn(Reload().FindCharacter(row.Id)!)==grown&&
        PetInventory.Read(Reload().FindCharacter(row.Id)!).Single(p=>p.Slot==0)==spare&&
        JsonNode.Parse(Reload().FindCharacter(row.Id)!.StateJson)!["story_clear_entry"]?.GetValue<long>()==player.DungeonEnteredAt.UtcTicks,
        "repeated C46 cannot grow again or change the pet when reread from MySQL");
    Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
        "isolated MySQL state validates without local fallback");
}
finally{online.TryRemove(row.Id,out _);}
Console.WriteLine($"Native Bobi growth pure + actual MySQL: {checks} assertions passed (no listener or original client).");
