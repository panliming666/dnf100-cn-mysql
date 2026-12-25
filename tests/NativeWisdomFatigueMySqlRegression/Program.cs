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
string output=Path.GetFullPath(Path.Combine("artifacts","native-wisdom-fatigue-audit",db.Database));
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

const string account="wisdomfatigueqa";
const long ticket=10314853,stones=10312874;
const int originalGold=100000,legal=121;
const uint dungeon=100000151;
const int fatigueCost=8;
Check(GuidanceItems.IsMaterial(ticket) && GuidanceItems.IsMaterial(stones) &&
    CharStore.CategoryRange(ticket)==(121,176) && CharStore.CategoryRange(stones)==(121,176) &&
    StoryEntry.At(78,0) is {Id:182,Level:96,Finished:12173,Alternative:12196},
    "actual original Wisdom material and WDM gate metadata");

// The original quest catalog defines the synthetic historical receipts.
// The same C16 fixture in the earlier actual audit admitted and consumed a
// legal ticket, but deducted nine fatigue instead of the native eight.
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
CharRow OldRole(int id,int fatigue,bool stonePayment=false)
{
    var root=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    root["tutorial_finished"]=true;
    root["town_id"]=78;root["area_id"]=0;
    root["gold"]=originalGold;root["fatigue"]=fatigue;
    root["completed_quests"]=JsonSerializer.SerializeToNode(done.OrderBy(id=>id));
    root["inventory"]=new JsonArray(new JsonArray(legal,stonePayment?stones:ticket,stonePayment?18:1));
    return new CharRow(id,account,id-1,"智疲审"+id,100,0,root.ToJsonString());
}
var rows=new[]{
    OldRole(1,156),OldRole(2,9),OldRole(3,8),OldRole(4,7),OldRole(5,1),OldRole(6,0),
    OldRole(7,156,true)
};
var source=new
{
    Accounts=new[]{new AccountRow(account,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-wisdom-fatigue-import-only"))},
    Characters=rows,
    NextCharId=8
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
Check(store.Counts()==(1,7) && store.ValidateDb().Ok && Revision()==1 &&
    rows.All(r=>Durable(r.Id).StateJson==r.StateJson &&
        QuestCatalog.EffectiveCompleted(Durable(r.Id)).Contains(12173u) &&
        QuestCatalog.EffectiveCompleted(Durable(r.Id)).Contains(12177u) &&
        CharStore.GetFatigue(Durable(r.Id))==CharStore.GetFatigue(r) &&
        CharStore.AllowedBagPosition(Durable(r.Id),r.Id==7?stones:ticket,legal)),
    "supported native import persists original unlocked Wisdom route, legitimate payment positions and all fatigue boundaries");

var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
(byte[] Ack,bool Selected) Send(CharRow before)
{
    using var stream=new MemoryStream();
    var s=new GameSession{Authed=true,Account=account,Selected=before,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(before),Phase="Town",Town=78,Area=0,Stream=stream,GamePort=10019};
    var admission=StoryEntry.ForSelection(before,dungeon)??StoryEntry.Linked(dungeon);
    if(admission is not {Gate:182,Level:96,Fatigue:1,StartCost:8,DifficultyMask:3} ||
        !admission.Finished.SequenceEqual(new[]{12177u}) ||
        StoryEntry.Check(s,admission,1,0)!=(CharStore.GetFatigue(before)>0?null:"fatigue"))
        throw new InvalidOperationException("actual original Wisdom route prerequisites or positive fatigue gate differ");
    if(!online.TryAdd(before.Id,s))throw new InvalidOperationException("synthetic own-role session");
    try
    {
        var body=new byte[5];BinaryPrimitives.WriteUInt32LittleEndian(body,dungeon);
        ((Task)dispatch.Invoke(game,[stream,s,"synthetic-wisdom-fatigue",(ushort)16,body,null,null])!)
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

var failures=new List<string>();
var durableAfter=new Dictionary<int,CharRow>();
foreach(var seed in rows)
{
    var before=Durable(seed.Id);int original=CharStore.GetFatigue(before);long revision=Revision();
    bool preflight=CharStore.CanEnterWisdom(before,0);
    var reply=Send(before);var after=Durable(seed.Id);long nextRevision=Revision();
    bool sameGear=CharStore.GetEquipment(before).SequenceEqual(CharStore.GetEquipment(after));
    bool sameSkills=CharStore.GetSkills(before).OrderBy(x=>x.Key).SequenceEqual(CharStore.GetSkills(after).OrderBy(x=>x.Key));
    bool sameCompleted=CharStore.GetCompletedQuests(before).SequenceEqual(CharStore.GetCompletedQuests(after));
    bool sameWallet=CharStore.GetGold(after)==originalGold;
    bool durable=store.FindCharacter(after.Id)==after;
    Console.WriteLine($"OBS wisdom fatigue role={seed.Id} preflight={preflight} ack={Convert.ToHexString(reply.Ack)} selected={reply.Selected} fatigue={original}->{CharStore.GetFatigue(after)} ticket={Held(before,ticket)}->{Held(after,ticket)} stones={Held(before,stones)}->{Held(after,stones)} revision={revision}->{nextRevision} gearSame={sameGear} skillsSame={sameSkills} completedSame={sameCompleted} walletSame={sameWallet} durable={durable}");
    bool ok;
    if(original==0)
        ok=!preflight && reply.Ack.SequenceEqual(Packets.Fail(20)) && !reply.Selected &&
            before==after && durable && nextRevision==revision;
    else
    {
        byte[] expected=[1,3,..BitConverter.GetBytes((ushort)seed.Id)];
        ok=preflight && reply.Ack.SequenceEqual(expected) && reply.Selected &&
            CharStore.GetFatigue(after)==Math.Max(0,original-fatigueCost) &&
            Held(after,ticket)==0 && Held(after,stones)==0 &&
            sameGear && sameSkills && sameCompleted && sameWallet && durable && nextRevision==revision+1;
    }
    if(ok)Check(true,original==0 ? "zero fatigue native C16 rejects without charging ticket" :
        $"native Wisdom C16 uses exactly min({original},8) fatigue, with original {(seed.Id==7?"stone":"ticket")} payment");
    else failures.Add($"role {seed.Id}, fatigue {original}");
    durableAfter[seed.Id]=after;
}
Check(durableAfter.All(x=>Durable(x.Key)==x.Value) && store.ValidateDb().Ok &&
    !File.Exists(Path.Combine(output,"state","store.json")),
    "all independent roles retain exact durable outcomes; dedicated MySQL world validates");
if(failures.Count!=0)
    throw new InvalidOperationException("FAIL native Wisdom duplicate fatigue charge: "+string.Join("; ",failures));
Console.WriteLine($"Native Wisdom fatigue MySQL: {checks} assertions passed (actual C16, legacy import, original fatigue and payment; no clients or real accounts).");
