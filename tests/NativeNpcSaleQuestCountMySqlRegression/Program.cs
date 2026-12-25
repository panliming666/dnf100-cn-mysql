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
string output=Path.GetFullPath(Path.Combine("artifacts","native-sale-quest-count-audit",db.Database));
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





const uint quest=3346,prerequisite=3345;
const long crystal=3033,otherCrystal=3175,material=3166;
const string account="salequestcountqa";
Check(QuestCollectionDrops.Get(quest) is { } definition&&definition.Requirements.SequenceEqual(new[]{3033,30,3166,10})&&
    CharStore.FixedCubeSlot(crystal)==363&&CharStore.FixedCubeSlot(otherCrystal)<0&&
    CharStore.CategoryRange(material).Start==121&&CharStore.IsPlainMoveMaterial(material)&&
    !CharStore.IsPlainMoveMaterial(crystal),
    "actual original quest3346 requirements; ordinary native material and fixed crystal policy");
Check(store.CreateAccount(account,"synthetic-native-sale-quest-count-only"),"fresh synthetic account");
var row=store.CreateCharacter(account,"出售任务审",0,0,1)!;
row=store.SetLevel(account,row.Id,100)!;
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
CharRow Seed(CharRow expected,Action<JsonObject> edit)
{
    var root=JsonNode.Parse(expected.StateJson)!.AsObject();edit(root);
    return (CharRow?)commit.Invoke(store,[expected,root.ToJsonString()])??throw new InvalidOperationException("synthetic fixture commit failed");
}
// Only the original source-defined prior quest is seeded; no claim of
// replaying the preceding storyline or forcing an active quest.
row=Seed(row,r=>{r["tutorial_finished"]=true;r["completed_quests"]=JsonSerializer.SerializeToNode(new[]{prerequisite});});
Check(QuestCatalog.CharacterEligible(row,quest)&&QuestCatalog.RequirementsMet(row,quest)&&
    EpicQuests.ParentOf(quest)==0,"actual original quest eligibility and exact predecessor");
var cubeGrant=store.AddInventoryItem(account,row.Id,crystal,30);
var otherGrant=store.AddInventoryItem(account,row.Id,otherCrystal,5);
var ordinaryGrant=store.AddInventoryItem(account,row.Id,material,11);
Check(cubeGrant.Row!=null&&cubeGrant.Slot==363&&otherGrant.Row!=null&&ordinaryGrant.Row!=null&&
    otherGrant.Slot!=ordinaryGrant.Slot,"actual native inventory grants use fixed authority and distinct ordinary slots");
row=store.FindCharacter(row.Id)!;
var normalize=typeof(CharStore).GetMethod("NormalizeAvatarOptions",BindingFlags.Public|instance);
if(normalize!=null)row=(CharRow?)normalize.Invoke(store,[row])??row;
CharStore Reload()=>new(cfg,log,output);
CharRow Durable()=>Reload().FindCharacter(row.Id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
string Fingerprint()
{
    using var sql=new MySqlConnection(connection);sql.Open();using var tx=sql.BeginTransaction();
    var all=new List<string[]>();
    foreach(var query in new[]{
        "SELECT revision,globals_json FROM cn100_world WHERE singleton=1",
        "SELECT account_id,snapshot_json FROM cn100_accounts ORDER BY account_id",
        "SELECT character_id,snapshot_json FROM cn100_characters ORDER BY character_id",
        "SELECT document_key,revision,payload FROM cn100_documents ORDER BY document_key"})
    {
        using var cmd=new MySqlCommand(query,sql,tx);using var reader=cmd.ExecuteReader();
        while(reader.Read())all.Add(Enumerable.Range(0,reader.FieldCount).Select(i=>Convert.ToString(reader.GetValue(i))??"").ToArray());
    }
    tx.Commit();return JsonSerializer.Serialize(all);
}
var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
var player=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=0,Stream=new MemoryStream(),GamePort=10019};
online.TryAdd(row.Id,player);
(byte Class,ushort Op,byte[] Body)[] Send(ushort op,byte[] body)
{
    using var memory=new MemoryStream();player.Stream=memory;
    ((Task)dispatch.Invoke(game,[memory,player,"synthetic-native-sale-quest-count",op,body,null,null])!).GetAwaiter().GetResult();
    memory.Position=0;var frames=new List<(byte,ushort,byte[])>();
    while(memory.Position<memory.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
    }
    return frames.ToArray();
}

ushort materialSlot=checked((ushort)ordinaryGrant.Slot),otherSlot=checked((ushort)otherGrant.Slot);
Check(CharStore.AllowedBagPosition(row,material,materialSlot)&&CharStore.AllowedBagPosition(row,otherCrystal,otherSlot)&&
    CharStore.GetInventory(row).Single(i=>i.Slot==materialSlot)==(ordinaryGrant.Slot,material,11L)&&
    CharStore.GetInventory(row).Single(i=>i.Slot==otherSlot)==(otherGrant.Slot,otherCrystal,5L),
    "actual lawful native material placements before original sale");
byte[] Sell(ushort slot,uint count)
{
    using var mem=new MemoryStream();using var writer=new BinaryWriter(mem);
    writer.Write(1u);writer.Write(2u);writer.Write((byte)1);writer.Write((byte)0);
    writer.Write(slot);writer.Write(count);writer.Write((slot+count)*2u);
    return mem.ToArray();
}
byte[] Success(long gold,ushort slot,uint count)
{
    using var mem=new MemoryStream();using var writer=new BinaryWriter(mem);
    writer.Write((byte)1);writer.Write(checked((uint)gold));writer.Write(1u);
    writer.Write((byte)0);writer.Write(slot);writer.Write(count);
    return mem.ToArray();
}
bool HasQuest((byte Class,ushort Op,byte[] Body)[] frames)=>frames.Any(x=>x.Class==0&&x.Op==561);
bool HasBag((byte Class,ushort Op,byte[] Body)[] frames)=>frames.Any(x=>x.Class==0&&x.Op==13&&x.Body is {Length:>0}&&x.Body[0]==0);
uint? WireMask((byte Class,ushort Op,byte[] Body)[] frames)
{
    foreach(var frame in frames.Where(f=>f.Class==0&&f.Op==561))
    {
        var body=frame.Body;if(body.Length<4)continue;
        uint n=BinaryPrimitives.ReadUInt32LittleEndian(body);
        if(n>(body.Length-4)/6||body.Length!=4+6*n)continue;
        for(int i=0;i<n;i++)if(BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(4+6*i))==quest)
            return BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(6+6*i));
    }
    return null;
}
string AckHex((byte Class,ushort Op,byte[] Body)[] f)=>string.Join(",",f.Where(x=>x.Class==1&&x.Op==22).Select(x=>Convert.ToHexString(x.Body)));
long Held(CharRow r,long item)=>QuestCollectionDrops.Held(r,item);
long Total(CharRow r,long item)=>CharStore.GetInventory(r).Where(x=>x.ItemId==item).Sum(x=>x.Count);
byte[] accept=[31,0,(byte)(quest&255),(byte)(quest>>8)];
var accepted=Send(31,accept);
var afterAccept=Durable();
Check(accepted.Any(x=>x.Class==1&&x.Op==31&&x.Body[0]==1)&&CharStore.GetAcceptedQuests(afterAccept).Contains(quest)&&
    QuestCollectionDrops.Remaining(afterAccept,quest)==0&&Held(afterAccept,crystal)==30&&Held(afterAccept,material)==11&&WireMask(accepted)==0,
    "actual native C31 accepts source quest with initial surplus 11 and mask0");
var failed=new List<string>();
void Sale(ushort slot,long item,int unit,long expectedCount,uint expectedMask,bool notify,string label)
{
    var before=Durable();long rev=Revision();
    var frames=Send(22,Sell(slot,1));var after=Durable();
    Console.WriteLine($"OBS {label}: ack={AckHex(frames)} item={item} count={Total(before,item)}->{Total(after,item)} gold={CharStore.GetGold(before)}->{CharStore.GetGold(after)} mask={QuestCollectionDrops.Remaining(after,quest)} N561={WireMask(frames)?.ToString()??"missing"} world={rev}->{Revision()}");
    Check(frames.Any(f=>f.Class==1&&f.Op==22&&f.Body.SequenceEqual(Success(CharStore.GetGold(before)+unit,slot,1)))&&
        HasBag(frames)&&Total(after,item)==expectedCount&&CharStore.GetGold(after)==CharStore.GetGold(before)+unit&&
        Held(after,crystal)==30&&CharStore.GetAcceptedQuests(after).Contains(quest)&&
        QuestCollectionDrops.Remaining(after,quest)==expectedMask&&Revision()==rev+1,
        label+" exact original price/ACK/main inventory and durable task mask");
    bool valid=notify?WireMask(frames)==expectedMask&&frames.Any(f=>f.Class==0&&f.Op==561&&
        f.Body.SequenceEqual(Packets.ActiveQuestList(QuestCatalog.EffectiveAccepted(after,player.AcceptedQuests),after))):!HasQuest(frames);
    if(valid)Check(true,label+" exact original relevant quest notification policy");
    else{failed.Add(label);Console.WriteLine("FAIL "+label+" native quest notification policy");}
}
Sale(materialSlot,material,2,10,0,false,"legitimate surplus sale 11 to 10");
Sale(otherSlot,otherCrystal,1,4,0,false,"legitimate unrelated material sale");
Sale(materialSlot,material,2,9,2,true,"legitimate boundary sale 10 to 9");
void Reject(ushort slot,uint count,string label)
{
    string fp=Fingerprint();var before=Durable();var frames=Send(22,Sell(slot,count));
    Check(frames.Any(f=>f.Class==1&&f.Op==22&&f.Body.SequenceEqual(Packets.Fail(20)))&&
        Fingerprint()==fp&&Durable()==before&&!HasQuest(frames),label+" original failure without durable write or false notification");
}
Reject(materialSlot,10,"quantity exceeds remaining stack9");
player.Selected=Seed(player.Selected!,r=>r["inventory_locks"]=new JsonObject{[materialSlot.ToString()]=true});
player.Roster=store.ListCharacters(account);
Check(CharStore.LockedInBag(Durable(),materialSlot),"actual native source lock persisted");
Reject(materialSlot,1,"locked required ordinary material");
online.TryRemove(row.Id,out _);
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"fresh dedicated MySQL validates, no file fallback");
if(failed.Count!=0)throw new InvalidOperationException("Failed native sale quest notification cases: "+string.Join("; ",failed));
Console.WriteLine($"Native NPC sale quest count MySQL: {checks} actual assertions.");
