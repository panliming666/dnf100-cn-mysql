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
string output=Path.GetFullPath(Path.Combine("artifacts","native-wisdom-ticket-position-audit",db.Database));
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

const string account="legacywisdomqa";
const long ticket=10314853,stones=10312874;
const int originalGold=100000,legal=121,misplaced=10,stoneSlot=122;
const uint dungeon=100000151;
const int fatigueCost=8;
var origin=StoryEntry.At(78,0);
var rawDoor=(StoryEntry.Door?)typeof(StoryEntry).GetMethod("Find",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[dungeon]);
Console.WriteLine($"OBS original Wisdom metadata: ticket material={GuidanceItems.IsMaterial(ticket)} category={CharStore.CategoryRange(ticket)} stones material={GuidanceItems.IsMaterial(stones)} category={CharStore.CategoryRange(stones)} origin={JsonSerializer.Serialize(origin)} rawDoor={JsonSerializer.Serialize(rawDoor)} nullRoleDoor={JsonSerializer.Serialize(StoryEntry.ForSelection(null,dungeon))}");
Check(GuidanceItems.IsMaterial(ticket) && GuidanceItems.IsMaterial(stones),
    "actual same-version ordinary Wisdom ticket and stone material catalog");
Check(CharStore.CategoryRange(ticket)==(121,176) && CharStore.CategoryRange(stones)==(121,176),
    "actual authority classifies both Wisdom costs in the material bag");
Check(origin is {Id:182,Level:96,Finished:12173,Alternative:12196},
    "actual original WDM Wisdom origin and required quest receipts");

// Build a synthetic prerequisite receipt closure from the same
// embedded original quest catalog, not guessed prerequisites or GM bypasses.
using var raw=typeof(QuestCatalog).Assembly.GetManifestResourceStream("FreshRoot.quest-catalog.json")!;
using var catalog=JsonDocument.Parse(raw);
var metadata=catalog.RootElement.EnumerateArray().ToDictionary(entry=>entry.GetProperty("Id").GetUInt32(),entry=>entry.Clone());
var done=new HashSet<uint>();var visiting=new HashSet<uint>();
void AddReceipt(uint id)
{
    if(!visiting.Add(id))return;
    if(!metadata.TryGetValue(id,out var entry))
        throw new InvalidOperationException("missing original quest receipt metadata "+id);
    foreach(uint prior in entry.GetProperty("Previous").EnumerateArray().Select(value=>value.GetUInt32()))
        AddReceipt(prior);
    if(entry.TryGetProperty("AnswerParent",out var parent)&&parent.GetUInt32()>0)
        AddReceipt(parent.GetUInt32());
    done.Add(id);
}
AddReceipt(12173);AddReceipt(12177);
CharRow OldRole(int id,params (int Slot,long Item,int Count)[] items)
{
    var root=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    root["tutorial_finished"]=true;
    root["town_id"]=78;root["area_id"]=0;
    root["gold"]=originalGold;root["fatigue"]=156;
    root["completed_quests"]=JsonSerializer.SerializeToNode(done.OrderBy(id=>id));
    root["inventory"]=new JsonArray(items.Select(x=>(JsonNode)new JsonArray(x.Slot,x.Item,x.Count)).ToArray());
    return new CharRow(id,account,id-1,"旧智审"+id,100,0,root.ToJsonString());
}
var rows=new[]{
    OldRole(1,(legal,ticket,1)),
    OldRole(2,(misplaced,ticket,1)),
    OldRole(3,(misplaced,ticket,1),(legal,ticket,1)),
    OldRole(4,(misplaced,ticket,1),(stoneSlot,stones,18))
};
var source=new
{
    Accounts=new[]{new AccountRow(account,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-legacy-wisdom-import-only"))},
    Characters=rows,
    NextCharId=5
};
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(source));
CharRow Durable(int id)=>new CharStore(cfg,log,output).FindCharacter(id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(x=>x.ItemId==item).Sum(x=>x.Count);
Check(store.Counts()==(1,4) && store.ValidateDb().Ok && Revision()==1 &&
    rows.All(r=>Durable(r.Id).StateJson==r.StateJson &&
        QuestCatalog.EffectiveCompleted(Durable(r.Id)).Contains(12173u) &&
        QuestCatalog.EffectiveCompleted(Durable(r.Id)).Contains(12177u) &&
        CharStore.GetFatigue(Durable(r.Id))==156),
    "original supported NativeSave import retains exact synthetic unlocked route, receipts and fatigue");
Check(CharStore.AllowedBagPosition(Durable(1),ticket,legal) &&
    !CharStore.AllowedBagPosition(Durable(2),ticket,misplaced) &&
    CharStore.AllowedBagPosition(Durable(4),stones,stoneSlot) &&
    CharStore.GetInventory(Durable(2)).Single(x=>x.Slot==misplaced).ItemId==ticket,
    "actual authoritative old inventory exposes the misplaced material without authorizing its position");

var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
(byte[] Ack,bool Selected) Send(CharRow before)
{
    using var stream=new MemoryStream();
    var s=new GameSession{Authed=true,Account=account,Selected=before,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(before),Phase="Town",Town=78,Area=0,Stream=stream,GamePort=10019};
    // Match the actual C16 handler: a real selected role, then the optional
    // ordinary/linked admission. If neither exists, C16 still owns its
    // separate CanEnterWisdom and PrepareQuestDungeon validations.
    var selectedDoor=StoryEntry.ForSelection(before,dungeon);
    var linkedDoor=StoryEntry.Linked(dungeon);
    var entry=selectedDoor??linkedDoor;
    Console.WriteLine($"OBS actual Wisdom admission role={before.Id} selected={JsonSerializer.Serialize(selectedDoor)} linked={JsonSerializer.Serialize(linkedDoor)}");
    if(entry!=null && StoryEntry.Check(s,entry,1,0)!=null)
        throw new InvalidOperationException("actual original town/quest/difficulty gate is not satisfied");
    if(selectedDoor!=null && (selectedDoor is not {Gate:182,Level:96,Fatigue:1,StartCost:8,DifficultyMask:3} ||
        !selectedDoor.Finished.SequenceEqual(new[]{12177u})))
        throw new InvalidOperationException("actual original selected Wisdom DGN metadata differs");
    if(!online.TryAdd(before.Id,s))throw new InvalidOperationException("synthetic own-role session");
    try
    {
        var body=new byte[5];BinaryPrimitives.WriteUInt32LittleEndian(body,dungeon);
        ((Task)dispatch.Invoke(game,[stream,s,"synthetic-legacy-wisdom-ticket",(ushort)16,body,null,null])!)
            .GetAwaiter().GetResult();
        stream.Position=0;var replies=new List<byte[]>();
        while(stream.Position<stream.Length)
        {
            byte[] frame=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            if(frame[0]==1&&BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(1))==16)
                replies.Add(frame[16..]);
        }
        return(replies.Single(),s.Phase=="DungeonSelect" && s.DungeonId==dungeon);
    }
    finally{online.TryRemove(before.Id,out _);}
}
bool GenuineEntry(CharRow before,CharRow after,(byte[] Ack,bool Selected) reply,long revision)
{
    byte[] success=[1,3,..BitConverter.GetBytes((ushort)before.Id)];
    bool receipt=reply.Ack.SequenceEqual(success);
    bool fatigue=CharStore.GetFatigue(after)==CharStore.GetFatigue(before)-fatigueCost;
    bool wallet=CharStore.GetGold(after)==originalGold;
    Console.WriteLine($"OBS wisdom entry role={after.Id} ack={Convert.ToHexString(reply.Ack)} selected={reply.Selected} fatigue={CharStore.GetFatigue(before)}->{CharStore.GetFatigue(after)} gold={CharStore.GetGold(after)} ticketSlots={string.Join(",",CharStore.GetInventory(after).Where(i=>i.ItemId==ticket).Select(i=>i.Slot+":"+i.Count))} stones={Held(after,stones)} revision={revision}->{Revision()}");
    return receipt && reply.Selected && fatigue && wallet &&
        CharStore.GetEquipment(before).SequenceEqual(CharStore.GetEquipment(after)) &&
        CharStore.GetSkills(before).OrderBy(x=>x.Key).SequenceEqual(CharStore.GetSkills(after).OrderBy(x=>x.Key)) &&
        CharStore.GetCompletedQuests(before).SequenceEqual(CharStore.GetCompletedQuests(after)) &&
        store.FindCharacter(after.Id)==after && Revision()==revision+1;
}
var valid=Durable(1);long validRevision=Revision();
Check(CharStore.CanEnterWisdom(valid,0),"actual legal Wisdom admission preflight");
var good=Send(valid);var paid=Durable(1);
Check(GenuineEntry(valid,paid,good,validRevision) && Held(paid,ticket)==0 && Held(paid,stones)==0,
    "actual native C16 spends one original legal ticket and eight fatigue in a durable entry");

var failures=new List<string>();
{
    var before=Durable(2);long revision=Revision();
    var reply=Send(before);var after=Durable(2);
    Console.WriteLine($"OBS misplaced only: ack={Convert.ToHexString(reply.Ack)} selected={reply.Selected} fatigue={CharStore.GetFatigue(before)}->{CharStore.GetFatigue(after)} ticket={Held(after,ticket)} revision={revision}->{Revision()}");
    if(reply.Ack.SequenceEqual(new byte[]{0,4,0,0}) && !reply.Selected &&
        before==after && store.FindCharacter(before.Id)==before && Revision()==revision)
        Check(true,"misplaced-only ticket cannot create paid entry or debit fatigue");
    else failures.Add("misplaced-only ticket");
}
foreach(int id in new[]{3,4})
{
    var before=Durable(id);long revision=Revision();
    var reply=Send(before);var after=Durable(id);
    bool exact=CharStore.GetInventory(after).Where(x=>x.ItemId==ticket)
        .SequenceEqual(new[]{(misplaced,ticket,1L)}) && Held(after,stones)==0;
    if(GenuineEntry(before,after,reply,revision) && exact)
        Check(true,id==3 ? "mixed ticket slots consume only the legal ticket" :
            "original ordinary stone fee is used when only an invalid ticket exists");
    else failures.Add(id==3 ? "mixed ticket slots" : "ordinary stone fallback");
}
Check(Durable(1)==paid && store.ValidateDb().Ok &&
    !File.Exists(Path.Combine(output,"state","store.json")),
    "previous valid role remains unchanged; dedicated MySQL world validates");
if(failures.Count!=0)
    throw new InvalidOperationException("FAIL ordinary Wisdom ticket source validation: "+string.Join("; ",failures));
Console.WriteLine($"Native Wisdom ticket position MySQL: {checks} assertions passed (actual legacy import/C16 dispatch; no clients or real accounts).");
