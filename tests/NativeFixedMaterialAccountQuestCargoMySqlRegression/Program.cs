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
string output=Path.GetFullPath(Path.Combine("artifacts","native-fixed-quest-account-cargo-audit",db.Database));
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
const long crystal=3033,otherCrystal=3034,material=3166;
const string account="fixedquestaccountqa";
Check(QuestCollectionDrops.Get(quest) is { } definition&&definition.Requirements.SequenceEqual(new[]{3033,30,3166,10})&&
    CharStore.FixedCubeSlot(crystal)==363&&CharStore.FixedCubeSlot(otherCrystal)==364&&
    CharStore.CategoryRange(material).Start==121&&CharStore.IsPlainMoveMaterial(material)&&
    !CharStore.IsPlainMoveMaterial(crystal)&&!CharStore.IsPlainMoveMaterial(otherCrystal)&&
    new[]{crystal,otherCrystal,material}.All(id=>AccountCargoPolicy.Binding(id)=="[free]"&&AccountCargoPolicy.Allows(id,false)),
    "actual original quest3346 and native fixed slots, actual runtime account-warehouse free binding for every fixture item");
Check(store.CreateAccount(account,"synthetic-fixed-quest-cargo-only"),"fresh synthetic account");
var row=store.CreateCharacter(account,"材料任务审",0,0,1)!;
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
var ordinaryGrant=store.AddInventoryItem(account,row.Id,material,10);
Check(cubeGrant.Row!=null&&cubeGrant.Slot==363&&otherGrant.Row!=null&&otherGrant.Slot==364&&
    ordinaryGrant.Row!=null&&ordinaryGrant.Slot==121,"actual original native inventory grants use fixed authority and legal ordinary slots");
row=store.SetGold(account,row.Id,1_000_000)!;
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
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,Stream=new MemoryStream(),GamePort=10019};
online.TryAdd(row.Id,player);
(byte Class,ushort Op,byte[] Body)[] Send(ushort op,byte[] body)
{
    using var memory=new MemoryStream();player.Stream=memory;
    ((Task)dispatch.Invoke(game,[memory,player,"synthetic-fixed-quest-cargo",op,body,null,null])!).GetAwaiter().GetResult();
    memory.Position=0;var frames=new List<(byte,ushort,byte[])>();
    while(memory.Position<memory.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
    }
    return frames.ToArray();
}
(byte Class,ushort Op,byte[] Body)[] Move(byte src,ushort from,long item,uint count,byte dst,ushort to,long dstItem=0)
{
    var body=new byte[28];body[0]=src;BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1),from);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(3),(uint)item);BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(7),count);
    body[11]=dst;BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12),to);BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(14),(uint)dstItem);
    return Send(19,body);
}
bool Ack((byte Class,ushort Op,byte[] Body)[] frames,byte src,ushort from,uint count,byte dst,ushort to)=>
    frames.Any(f=>f.Class==1&&f.Op==19&&f.Body.SequenceEqual(Packets.MoveItemspaceAck(src,from,count,dst,to)));
bool HasBag((byte Class,ushort Op,byte[] Body)[] frames,byte list)=>frames.Any(x=>x.Class==0&&x.Op==13&&x.Body.Length>0&&x.Body[0]==list);
bool HasQuest((byte Class,ushort Op,byte[] Body)[] frames)=>frames.Any(f=>f.Class==0&&f.Op==561);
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
long Cargo(CharRow r,long item)=>Reload().AccountCargoSnapshot(r.AccountId)["Items"]!.AsArray()
    .Where(x=>x![1]!.GetValue<long>()==item).Sum(x=>x![2]!.GetValue<long>());
bool PersonalEmpty()=>CharStore.GetPersonalCargo(Durable()).Count==0;
long Held(CharRow r,long item)=>QuestCollectionDrops.Held(r,item);
string AckHex((byte Class,ushort Op,byte[] Body)[] f)=>string.Join(",",f.Where(x=>x.Class==1&&x.Op==19).Select(x=>Convert.ToHexString(x.Body)));
var failed=new List<string>();
void CheckNotice(string label,(byte Class,ushort Op,byte[] Body)[] frames,uint expected)
{
    uint? mask=WireMask(frames);
    Console.WriteLine($"OBS {label} wireMask={mask?.ToString()??"missing"} expected={expected} N561="+
        string.Join(",",frames.Where(x=>x.Class==0&&x.Op==561).Select(x=>Convert.ToHexString(x.Body))));
    bool valid=mask==expected&&frames.Any(f=>f.Class==0&&f.Op==561&&
        f.Body.SequenceEqual(Packets.ActiveQuestList(QuestCatalog.EffectiveAccepted(player.Selected!,player.AcceptedQuests),player.Selected!)));
    if(valid){checks++;Console.WriteLine("PASS "+label);}else{failed.Add(label);Console.WriteLine("FAIL "+label);}
}
long createRev=Revision();var create=Send(305,[]);
Check(create.Any(x=>x.Class==1&&x.Op==305&&x.Body.SequenceEqual(new byte[]{1}))&&HasBag(create,0)&&HasBag(create,12)&&
    Reload().AccountCargoCapacity(account)==1&&CharStore.GetGold(Durable())==900_000&&Revision()==createRev+1&&
    PersonalEmpty(),"actual original C305 creates one-cell account warehouse at original gold cost without personal cargo effects");
byte[] accept=[31,0,(byte)(quest&255),(byte)(quest>>8)];
var accepted=Send(31,accept);
var afterAccept=Durable();
Check(accepted.Any(x=>x.Class==1&&x.Op==31&&x.Body[0]==1)&&CharStore.GetAcceptedQuests(afterAccept).Contains(quest)&&
    QuestCollectionDrops.Remaining(afterAccept,quest)==0&&Held(afterAccept,crystal)==30&&Held(afterAccept,material)==10,
    "actual native C31 accepts the exact source quest with both required material counts satisfied");
CheckNotice("native initial task snapshot contains the real requirement mask0",accepted,0);
// Normal ordinary exact-quantity split does not change total or readiness.
long rev=Revision();var split=Move(0,121,material,4,0,122);
var afterSplit=Durable();
Check(Ack(split,0,121,4,0,122)&&CharStore.GetInventory(afterSplit).Count(i=>i.ItemId==material)==2&&
    Held(afterSplit,material)==10&&QuestCollectionDrops.Remaining(afterSplit,quest)==0&&Revision()==rev+1,
    "actual legal two-stack ordinary material split conserves quest count and readiness");
// Existing plain material notification behavior is a positive control.
rev=Revision();var normalOut=Move(0,121,material,1,12,0);
var stored=Durable();
Check(Ack(normalOut,0,121,1,12,0)&&HasBag(normalOut,0)&&HasBag(normalOut,12)&&PersonalEmpty()&&
    Held(stored,material)==9&&Cargo(stored,material)==1&&QuestCollectionDrops.Remaining(stored,quest)==2&&Revision()==rev+1,
    "ordinary material deposit changes the actual relevant requirement bit only");
CheckNotice("normal material deposit publishes exact changed task mask2",normalOut,2);
rev=Revision();var normalBack=Move(12,0,material,1,0,121,material);
var restored=Durable();
Check(Ack(normalBack,12,0,1,0,121)&&Held(restored,material)==10&&Cargo(restored,material)==0&&
    QuestCollectionDrops.Remaining(restored,quest)==0&&Revision()==rev+1,
    "ordinary material retrieval restores true two-stack task readiness");
CheckNotice("normal material withdrawal publishes exact restored mask0",normalBack,0);
// Irrelevant fixed crystal is not a requirement: its legitimate storage
// movement does not require the newly proposed task refresh.
rev=Revision();var irrelevant=Move(0,364,otherCrystal,1,12,0);
var afterIrrelevant=Durable();
Check(Ack(irrelevant,0,364,1,12,0)&&HasBag(irrelevant,0)&&HasBag(irrelevant,12)&&
    Held(afterIrrelevant,otherCrystal)==4&&Cargo(afterIrrelevant,otherCrystal)==1&&
    Held(afterIrrelevant,crystal)==30&&QuestCollectionDrops.Remaining(afterIrrelevant,quest)==0&&Revision()==rev+1&&
    !HasQuest(irrelevant),"irrelevant fixed source storage changes only its own persisted count, not the task or notification");
rev=Revision();var irrelevantBack=Move(12,0,otherCrystal,1,0,364,otherCrystal);
var afterIrrelevantBack=Durable();
Check(Ack(irrelevantBack,12,0,1,0,364)&&HasBag(irrelevantBack,0)&&HasBag(irrelevantBack,12)&&
    Held(afterIrrelevantBack,otherCrystal)==5&&Cargo(afterIrrelevantBack,otherCrystal)==0&&
    Held(afterIrrelevantBack,crystal)==30&&QuestCollectionDrops.Remaining(afterIrrelevantBack,quest)==0&&
    Revision()==rev+1&&!HasQuest(irrelevantBack)&&PersonalEmpty(),"irrelevant fixed source withdrawal restores its pool and leaves task/notification unchanged");
rev=Revision();var outFrames=Move(0,363,crystal,1,12,0);
var afterOut=Durable();
Console.WriteLine($"OBS actual relevant fixed deposit ACK={AckHex(outFrames)} Held={Held(afterIrrelevantBack,crystal)}->{Held(afterOut,crystal)} cargo={Cargo(afterOut,crystal)} mask={QuestCollectionDrops.Remaining(afterOut,quest)} world={rev}->{Revision()}");
Check(Ack(outFrames,0,363,1,12,0)&&HasBag(outFrames,0)&&HasBag(outFrames,12)&&PersonalEmpty()&&
    Held(afterOut,crystal)==29&&Cargo(afterOut,crystal)==1&&Held(afterOut,material)==10&&
    QuestCollectionDrops.Remaining(afterOut,quest)==1&&Revision()==rev+1,
    "actual legal fixed pool account deposit updates persisted crystal count and real requirement mask1");
CheckNotice("relevant fixed crystal deposit publishes changed real task mask1",outFrames,1);
// The actual account warehouse has exactly one occupied cell now.
// A different material cannot replace that source; no artificial lock metadata is needed.
string occupied=Fingerprint();var denied=Move(0,364,otherCrystal,1,12,0);
Check(denied.Any(x=>x.Class==1&&x.Op==19&&x.Body[0]==0)&&Fingerprint()==occupied&&!HasQuest(denied)&&
    Held(Durable(),crystal)==29&&Cargo(Durable(),crystal)==1&&Held(Durable(),otherCrystal)==5&&PersonalEmpty(),
    "occupied real account warehouse cannot accept unrelated fixed source or change task count");
rev=Revision();var inFrames=Move(12,0,crystal,1,0,363,crystal);
var afterIn=Durable();
Console.WriteLine($"OBS actual relevant fixed withdrawal ACK={AckHex(inFrames)} Held=29->{Held(afterIn,crystal)} cargo={Cargo(afterIn,crystal)} mask={QuestCollectionDrops.Remaining(afterIn,quest)} world={rev}->{Revision()}");
Check(Ack(inFrames,12,0,1,0,363)&&HasBag(inFrames,0)&&HasBag(inFrames,12)&&PersonalEmpty()&&
    Held(afterIn,crystal)==30&&Cargo(afterIn,crystal)==0&&Held(afterIn,material)==10&&
    QuestCollectionDrops.Remaining(afterIn,quest)==0&&Revision()==rev+1,
    "actual legal fixed pool account withdrawal restores persisted count30 and requirement mask0");
CheckNotice("relevant fixed crystal withdrawal publishes restored real task mask0",inFrames,0);
string replay=Fingerprint();var stale=Move(12,0,crystal,1,0,363,crystal);
Check(stale.Any(x=>x.Class==1&&x.Op==19&&x.Body[0]==0)&&Fingerprint()==replay&&!HasQuest(stale)&&
    Durable()==afterIn&&PersonalEmpty(),"stale empty physical account cargo source cannot move or publish another task notification");
online.TryRemove(row.Id,out _);
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"fresh dedicated MySQL validates, no file fallback");
if(failed.Count!=0)throw new InvalidOperationException("Failed native quest notification cases: "+string.Join("; ",failed));
Console.WriteLine($"Native fixed material account quest cargo MySQL: {checks} actual assertions.");
