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
string output=Path.GetFullPath(Path.Combine("artifacts","native-enchant-material-audit",db.Database));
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

const string account="legacyenchantqa";
const int recipe=10015132,card=3600,gear=101011021,goldCube=3262,originalGold=100000;
const int targetSlot=9,misplaced=10,fixedSlot=368,legacySlot=152;
const int experience=939,durability=300;
Check(EnchantCards.Formulas[recipe] is {Learn:9,Guaranteed:10} formula &&
    formula.Costs.SequenceEqual(new[]{3227,30,3167,40,goldCube,10}) &&
    EnchantCards.Items[card].Recipe==recipe && EnchantCards.Items[card].Slots==(1<<11) &&
    EquipmentMetadata.WornSlot(gear)==11 && WeaponCraftCN.AllowEnchant(gear) &&
    CharStore.FixedCubeSlot(goldCube)==fixedSlot && CharStore.LegacyGoldCube(goldCube,legacySlot) &&
    !CharStore.LegacyGoldCube(goldCube,misplaced),
    "native enchanter formula, card weapon mask, target equipment and gold-cube placement policy");

var profession=ExpertJobs.Paths.Single(p=>p.Id==1);
var skillWriter=typeof(CharStore).GetMethod("WithSkillsAndSpSpent",BindingFlags.Static|BindingFlags.NonPublic)!;
CharRow blank=new(1,account,0,"旧附审1",100,0,CharStore.NewState(0,100,0));
var used=new HashSet<int>{targetSlot,misplaced,fixedSlot,legacySlot};
int Allocate(long item)
{
    var range=CharStore.BagRange(blank,item);
    int slot=Enumerable.Range(range.Start,range.End-range.Start+1)
        .First(pos=>!used.Contains(pos)&&CharStore.AllowedBagPosition(blank,item,pos));
    used.Add(slot);return slot;
}
int cardSlot=Allocate(card),firstMaterial=Allocate(3227),secondMaterial=Allocate(3167);
CharRow OldRole(int id,params (int Slot,int Count)[] cubes)
{
    var root=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    root["tutorial_finished"]=true;
    root["gold"]=originalGold;
    ExpertJobs.Grant(root,profession);
    root["expert_job"]!["exp"]=experience;
    if(!ExpertJobs.RefreshRank(root,100))throw new InvalidOperationException("native rank projection did not advance");
    root["expert_job"]!["durability"]=durability;
    var inventory=new JsonArray(new JsonArray(targetSlot,gear,1),new JsonArray(cardSlot,card,1),
        new JsonArray(firstMaterial,3227,30),new JsonArray(secondMaterial,3167,40));
    foreach(var (slot,count) in cubes)inventory.Add(new JsonArray(slot,goldCube,count));
    root["inventory"]=inventory;
    root["equipment_craft"]=new JsonObject{[targetSlot.ToString()]=JsonSerializer.SerializeToNode(
        new CharStore.CraftState(gear,Type:3,Value:11,Upgrade:10,Quality:543210,Forge:2,EnchantCard:3624,EnchantStage:1))};
    root["equipment_craft"]![targetSlot.ToString()]!["audit_extension"]=17;
    var row=new CharRow(id,account,id-1,"旧附审"+id,100,0,root.ToJsonString());
    var skills=CharStore.GetSkills(row);
    ExpertJobs.LearnSkill(row,profession,skills);
    string state=(string)skillWriter.Invoke(null,[row.StateJson,skills,CharStore.GetSpSpent(row)])!;
    return row with {StateJson=state};
}
var rows=new[]{
    OldRole(1,(fixedSlot,10)),
    OldRole(2,(legacySlot,10)),
    OldRole(3,(misplaced,10)),
    // Preserve the old serialized row order. The existing helper takes
    // actual costs in reverse order; the unrelated invalid row must remain.
    OldRole(4,(fixedSlot,10),(misplaced,10))
};
var source=new
{
    Accounts=new[]{new AccountRow(account,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-legacy-enchant-import-only"))},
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
int Rank(CharRow row)=>ExpertJobs.State(row)!["level"]!.GetValue<int>();
int Experience(CharRow row)=>ExpertJobs.State(row)!["exp"]!.GetValue<int>();
int Uses(CharRow row)=>ExpertJobs.State(row)!["durability"]!.GetValue<int>();
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
Check(store.Counts()==(1,4) && store.ValidateDb().Ok && Revision()==1 &&
    rows.All(r=>Durable(r.Id).StateJson==r.StateJson &&
        ExpertJobs.Current(Durable(r.Id))==1 && Rank(Durable(r.Id))==10 &&
        Experience(Durable(r.Id))==experience && Uses(Durable(r.Id))==durability &&
        ExpertJobs.State(Durable(r.Id))!["recipes"]!.AsArray().Any(x=>x!.GetValue<int>()==recipe) &&
        CharStore.GetSkills(Durable(r.Id)).ContainsKey(191)),
    "real legacy import retains legitimate native rank-ten enchanter, learned recipe and skill across MySQL reopening");
Check(CharStore.AllowedBagPosition(Durable(1),goldCube,fixedSlot) &&
    CharStore.AllowedBagPosition(Durable(2),goldCube,legacySlot) &&
    !CharStore.AllowedBagPosition(Durable(3),goldCube,misplaced) &&
    CharStore.GetInventory(Durable(4)).Where(i=>i.ItemId==goldCube)
        .Select(i=>i.Slot).SequenceEqual(new[]{fixedSlot,misplaced}) &&
    rows.All(r=>CharStore.AllowedBagPosition(r,card,cardSlot) &&
        CharStore.AllowedBagPosition(r,3227,firstMaterial) &&
        CharStore.AllowedBagPosition(r,3167,secondMaterial)),
    "actual shared fixed material predicate permits canonical and valid legacy placement, not equipment slot");
var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
byte[] Request(CharRow row)
{
    var bytes=new byte[13];
    BinaryPrimitives.WriteUInt16LittleEndian(bytes,(ushort)row.Id);
    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2),recipe);
    bytes[6]=2;
    BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8),(ushort)cardSlot);
    BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(11),targetSlot);
    return bytes;
}
byte[] Success()
{
    using var mem=new MemoryStream();using var writer=new BinaryWriter(mem);
    // C593 starts with the common expert ACK success, then its own native result byte.
    writer.Write((byte)1);writer.Write((byte)1);writer.Write((uint)card);writer.Write((byte)0);
    writer.Write((uint)(durability-1));writer.Write(0u);writer.Write((uint)card);
    return mem.ToArray();
}
byte[] Send(CharRow before)
{
    using var stream=new MemoryStream();
    var s=new GameSession{Authed=true,Account=account,Selected=before,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(before),Phase="Town",Town=40,Area=0,Stream=stream,GamePort=10019};
    if(!online.TryAdd(before.Id,s))throw new InvalidOperationException("synthetic own-role session");
    try
    {
        ((Task)dispatch.Invoke(game,[stream,s,"synthetic-legacy-enchant-material",(ushort)593,Request(before),null,null])!)
            .GetAwaiter().GetResult();
        stream.Position=0;
        var replies=new List<byte[]>();
        while(stream.Position<stream.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            if(raw[0]==1&&BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1))==593)
                replies.Add(raw[16..]);
        }
        return replies.Single();
    }
    finally{online.TryRemove(before.Id,out _);}
}
bool ActualEnchant(CharRow before,CharRow after,byte[] ack,long revision)
{
    var old=CharStore.GetCraftState(before)[targetSlot];
    var current=CharStore.GetCraftState(after)[targetSlot];
    Console.WriteLine($"OBS valid enchant: role={after.Id} ack={Convert.ToHexString(ack)} expected={Convert.ToHexString(Success())} attributesSame={current==(old with {EnchantCard=card,EnchantStage=0})} retainedExtension={JsonNode.Parse(after.StateJson)!["equipment_craft"]![targetSlot.ToString()]!["audit_extension"]} gear={Held(after,gear)} card={Held(after,card)} cost3227={Held(after,3227)} cost3167={Held(after,3167)} gold={CharStore.GetGold(after)} uses={Uses(after)} exp={Experience(after)} rank={Rank(after)} skillSame={CharStore.GetSkills(after).OrderBy(x=>x.Key).SequenceEqual(CharStore.GetSkills(before).OrderBy(x=>x.Key))} wornSame={CharStore.GetEquipment(after).SequenceEqual(CharStore.GetEquipment(before))} durableSame={store.FindCharacter(after.Id)==after} revision={revision}->{Revision()}");
    return ack.SequenceEqual(Success()) &&
        current==(old with {EnchantCard=card,EnchantStage=0}) &&
        JsonNode.Parse(after.StateJson)!["equipment_craft"]![targetSlot.ToString()]!["audit_extension"]!.GetValue<int>()==17 &&
        Held(after,card)==0 && Held(after,3227)==0 && Held(after,3167)==0 && Held(after,gear)==1 &&
        CharStore.GetGold(after)==originalGold && Uses(after)==durability-1 &&
        Experience(after)-experience is >=12 and <=15 && Rank(after)==10 &&
        CharStore.GetSkills(after).OrderBy(x=>x.Key).SequenceEqual(CharStore.GetSkills(before).OrderBy(x=>x.Key)) &&
        CharStore.GetEquipment(after).SequenceEqual(CharStore.GetEquipment(before)) &&
        store.FindCharacter(after.Id)==after && Revision()==revision+1;
}
foreach(int id in new[]{1,2})
{
    var before=Durable(id);long revision=Revision();
    var ack=Send(before);var after=Durable(id);
    Check(ActualEnchant(before,after,ack,revision) && Held(after,goldCube)==0,
        id==1 ? "actual C593 fixed368 input preserves original complete enchant costs and effects" :
        "actual C593 valid historical material-slot input remains usable at original costs");
}
var failures=new List<string>();
{
    var before=Durable(3);long revision=Revision();
    var ack=Send(before);var after=Durable(3);
    Console.WriteLine($"OBS misplaced only: ack={Convert.ToHexString(ack)} goldCube={Held(after,goldCube)} card={Held(after,card)} uses={Uses(before)}->{Uses(after)} exp={Experience(before)}->{Experience(after)} revision={revision}->{Revision()}");
    if(ack.SequenceEqual(Packets.Fail(20)) && before==after && store.FindCharacter(before.Id)==before &&
        Revision()==revision)
        Check(true,"misplaced gold cube must not spend card, material or machine use");
    else failures.Add("misplaced-only source");
}
{
    var before=Durable(4);long revision=Revision();
    var ack=Send(before);var after=Durable(4);
    var cubes=CharStore.GetInventory(after).Where(i=>i.ItemId==goldCube).ToArray();
    Console.WriteLine($"OBS mixed sources: ack={Convert.ToHexString(ack)} retainedCubeSlots={string.Join(",",cubes.Select(i=>i.Slot+":"+i.Count))} uses={Uses(before)}->{Uses(after)} revision={revision}->{Revision()}");
    if(ActualEnchant(before,after,ack,revision) && cubes.SequenceEqual(new[]{(misplaced,(long)goldCube,10L)}))
        Check(true,"mixed sources only consume legal fixed stack, preserving misplaced row");
    else failures.Add("mixed source selection");
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "dedicated MySQL world validates without local fallback");
if(failures.Count!=0)
    throw new InvalidOperationException("FAIL C593 gold cube source validation: "+string.Join("; ",failures));
Console.WriteLine($"Native enchant fixed material MySQL: {checks} assertions passed (real legacy import/C593; no clients or real accounts).");
