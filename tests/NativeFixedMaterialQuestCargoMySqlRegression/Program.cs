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
string output=Path.GetFullPath(Path.Combine("artifacts","native-fixed-quest-cargo-audit",db.Database));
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
const string account="fixedquestcargoqa";
Check(QuestCollectionDrops.Get(quest) is { } definition&&definition.Requirements.SequenceEqual(new[]{3033,30,3166,10})&&
    CharStore.FixedCubeSlot(crystal)==363&&CharStore.FixedCubeSlot(otherCrystal)==364&&
    CharStore.CategoryRange(material).Start==121&&CharStore.IsPlainMoveMaterial(material)&&
    !CharStore.IsPlainMoveMaterial(crystal)&&!CharStore.IsPlainMoveMaterial(otherCrystal),
    "actual original quest3346 materials and native fixed crystal slots; ordinary material retains plain policy");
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
long Cargo(CharRow r,long item)=>CharStore.GetPersonalCargo(r).Where(i=>i.ItemId==item).Sum(i=>i.Count);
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
rev=Revision();var normalOut=Move(0,121,material,1,2,0);
var stored=Durable();
Check(Ack(normalOut,0,121,1,2,0)&&HasBag(normalOut,0)&&HasBag(normalOut,2)&&
    Held(stored,material)==9&&Cargo(stored,material)==1&&QuestCollectionDrops.Remaining(stored,quest)==2&&Revision()==rev+1,
    "ordinary material deposit changes the actual relevant requirement bit only");
CheckNotice("normal material deposit publishes exact changed task mask2",normalOut,2);
rev=Revision();var normalBack=Move(2,0,material,1,0,121,material);
var restored=Durable();
Check(Ack(normalBack,2,0,1,0,121)&&Held(restored,material)==10&&Cargo(restored,material)==0&&
    QuestCollectionDrops.Remaining(restored,quest)==0&&Revision()==rev+1,
    "ordinary material retrieval restores true two-stack task readiness");
CheckNotice("normal material withdrawal publishes exact restored mask0",normalBack,0);
// Irrelevant fixed crystal is not a requirement: its legitimate storage
// movement does not require the newly proposed task refresh.
rev=Revision();var irrelevant=Move(0,364,otherCrystal,1,2,0);
var afterIrrelevant=Durable();
Check(Ack(irrelevant,0,364,1,2,0)&&HasBag(irrelevant,0)&&HasBag(irrelevant,2)&&
    Held(afterIrrelevant,otherCrystal)==4&&Cargo(afterIrrelevant,otherCrystal)==1&&
    Held(afterIrrelevant,crystal)==30&&QuestCollectionDrops.Remaining(afterIrrelevant,quest)==0&&Revision()==rev+1&&
    !HasQuest(irrelevant),"irrelevant fixed source storage changes only its own persisted count, not the task or notification");
rev=Revision();var outFrames=Move(0,363,crystal,1,2,1);
var afterOut=Durable();
Console.WriteLine($"OBS actual relevant fixed deposit ACK={AckHex(outFrames)} Held={Held(afterIrrelevant,crystal)}->{Held(afterOut,crystal)} cargo={Cargo(afterOut,crystal)} mask={QuestCollectionDrops.Remaining(afterOut,quest)} world={rev}->{Revision()}");
Check(Ack(outFrames,0,363,1,2,1)&&HasBag(outFrames,0)&&HasBag(outFrames,2)&&
    Held(afterOut,crystal)==29&&Cargo(afterOut,crystal)==1&&Held(afterOut,material)==10&&
    QuestCollectionDrops.Remaining(afterOut,quest)==1&&Revision()==rev+1,
    "actual legal fixed pool personal deposit updates persisted crystal count and real requirement mask1");
CheckNotice("relevant fixed crystal deposit publishes changed real task mask1",outFrames,1);
// The established native physical personal-cargo lock is independent of
// the account-wide fixed-material pool, so only this actual cargo cell is locked.
player.Selected=Seed(player.Selected!,r=>r["inventory_locks"]=new JsonObject{["131073"]=true});
player.Roster=store.ListCharacters(account);string locked=Fingerprint();
var denied=Move(2,1,crystal,1,0,363,crystal);
Check(denied.Any(x=>x.Class==1&&x.Op==19&&x.Body[0]==0)&&Fingerprint()==locked&&!HasQuest(denied)&&
    Held(Durable(),crystal)==29&&Cargo(Durable(),crystal)==1,"locked physical cargo source cannot change real task count or publish a false task snapshot");
player.Selected=Seed(player.Selected!,r=>r.Remove("inventory_locks"));player.Roster=store.ListCharacters(account);
rev=Revision();var inFrames=Move(2,1,crystal,1,0,363,crystal);
var afterIn=Durable();
Console.WriteLine($"OBS actual relevant fixed withdrawal ACK={AckHex(inFrames)} Held=29->{Held(afterIn,crystal)} cargo={Cargo(afterIn,crystal)} mask={QuestCollectionDrops.Remaining(afterIn,quest)} world={rev}->{Revision()}");
Check(Ack(inFrames,2,1,1,0,363)&&HasBag(inFrames,0)&&HasBag(inFrames,2)&&
    Held(afterIn,crystal)==30&&Cargo(afterIn,crystal)==0&&Held(afterIn,material)==10&&
    QuestCollectionDrops.Remaining(afterIn,quest)==0&&Revision()==rev+1,
    "actual legal fixed pool personal withdrawal restores persisted count30 and requirement mask0");
CheckNotice("relevant fixed crystal withdrawal publishes restored real task mask0",inFrames,0);
string replay=Fingerprint();var stale=Move(2,1,crystal,1,0,363,crystal);
Check(stale.Any(x=>x.Class==1&&x.Op==19&&x.Body[0]==0)&&Fingerprint()==replay&&!HasQuest(stale)&&
    Durable()==afterIn,"stale empty physical cargo source cannot move or publish another task notification");
online.TryRemove(row.Id,out _);
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"fresh dedicated MySQL validates, no file fallback");
if(failed.Count!=0)throw new InvalidOperationException("Failed native quest notification cases: "+string.Join("; ",failed));
Console.WriteLine($"Native fixed material quest cargo MySQL: {checks} actual assertions.");
