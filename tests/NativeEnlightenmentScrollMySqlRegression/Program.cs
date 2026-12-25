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
string output=Path.GetFullPath(Path.Combine("artifacts","native-enlightenment-scroll-audit",db.Database));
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





const int job=0,branch=1;
const byte grow=33;
const uint scrollQuest=12313,cascade=6413,storyPrerequisite=12301,gatePrerequisite=3161;
const uint selectedDungeon=100000325;
var stageOne=AwakeningProfiles.Get(job,branch,1);
var stageTwo=AwakeningProfiles.Get(job,branch,2);
Check(stageOne is {Stage:1}&&stageTwo is {Stage:2}&&SkillBranches.HasBranch(job,branch)&&
    StoryEntry.At(40,7) is {Id:185,Finished:3161}&&EnlightenmentScene.Dungeon==100000175&&EnlightenmentScene.Map==100000443,
    "actual native second awakening profile and exact memory-scene gate");
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
CharStore Reload()=>new(cfg,log,output);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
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
CharRow Make(string account,string name)
{
    Check(store.CreateAccount(account,"synthetic-native-scroll-only"),"isolated synthetic scroll account");
    var born=store.CreateCharacter(account,name,job,0,(byte)branch)!;
    var row=store.SetLevel(account,born.Id,100)!;
    // This is deliberately a synthetic earlier-quest snapshot, not a claim
    // that the earlier 100-level campaign or awakening was played in this test.
    uint[] route1=AwakeningProfiles.TicketRoute(row,stageOne!);
    uint[] route2=AwakeningProfiles.TicketRoute(row,stageTwo!);
    Check(route1.Length>0&&route2.Length>0,"actual original native stage1 and stage2 route definitions");
    var root=JsonNode.Parse(row.StateJson)!.AsObject();
    root["tutorial_finished"]=true;root["grow_type"]=grow;
    root["completed_quests"]=JsonSerializer.SerializeToNode(route1.Concat(route2).Append(storyPrerequisite).Append(gatePrerequisite).Distinct().ToArray());
    root["accepted_quests"]=new JsonArray();
    root["gold"]=1000;
    row=(CharRow)commit.Invoke(store,[row,root.ToJsonString()])!;
    row=store.ReconcileCompletionTickets(row);
    Check(row!=null&&row.Level==100&&CharStore.GetGrowType(row)==grow&&
        CharStore.GetCompletedQuests(row).Contains(storyPrerequisite)&&CharStore.GetCompletedQuests(row).Contains(gatePrerequisite)&&
        QuestCatalog.CharacterEligible(row,scrollQuest)&&QuestCatalog.RequirementsMet(row,scrollQuest)&&
        !AwakeningSp.Enabled(row)&&CharStore.GetSpSpent(row)==0&&Held(row,CharStore.EnlightenmentItem)==0&&
        !CharStore.GetCompletedQuests(row).Contains(cascade)&&!CharStore.GetCompletedQuests(row).Contains(scrollQuest),
        "source-exact eligible original stage2 synthetic snapshot without discount or scroll");
    return row;
}
var ordinary=Make("native12313ordinaryqa","卷轴原审");
var full=Make("native12313fullqa","卷轴满审");
var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
GameSession Session(CharRow row)=>new(){Authed=true,Account=row.AccountId,Selected=row,Roster=store.ListCharacters(row.AccountId),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=40,Area=7,Stream=new MemoryStream(),GamePort=10019};
(byte Class,ushort Op,byte[] Body)[] Send(GameSession s,ushort op,byte[] body)
{
    using var memory=new MemoryStream();s.Stream=memory;
    ((Task)dispatch.Invoke(game,[memory,s,"synthetic-native-enlightenment",op,body])!).GetAwaiter().GetResult();
    memory.Position=0;var result=new List<(byte,ushort,byte[])>();
    while(memory.Position<memory.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
        result.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
    }
    return result.ToArray();
}
bool Reply((byte Class,ushort Op,byte[] Body)[] f,ushort op)=>f.Any(x=>x.Class==1&&x.Op==op&&x.Body.Length>0&&x.Body[0]==1);
bool Has((byte Class,ushort Op,byte[] Body)[] f,ushort op)=>f.Any(x=>x.Class==0&&x.Op==op);
string AckHex((byte Class,ushort Op,byte[] Body)[] f,ushort op)=>string.Join(",",f.Where(x=>x.Class==1&&x.Op==op).Select(x=>Convert.ToHexString(x.Body)));
byte[] QuestBody(ushort op)
{
    var body=new byte[op==31?4:op==33?6:10];
    BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(0),op);
    BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2),(ushort)scrollQuest);
    if(op==34){BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(4),ushort.MaxValue);BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(8),ushort.MaxValue);}
    return body;
}
void BeforeScene(GameSession s)
{
    var accepted=Send(s,31,QuestBody(31));
    var row=Durable(s.Selected!.Id);
    Check(Reply(accepted,31)&&CharStore.GetAcceptedQuests(row).Contains(scrollQuest)&&CharStore.EnlightenmentEligible(row)&&
        !CharStore.EnlightenmentReady(row)&&CharStore.GetGrowType(row)==grow,
        "actual native C31 accepts 12313 only from the exact eligible prior-state fixture");
    string fingerprint=Fingerprint();var incomplete=Send(s,34,QuestBody(34));
    Check(!Reply(incomplete,34)&&Fingerprint()==fingerprint,"premature actual C34 does not award scroll, discount or any durable state");
    Check(StoryEntry.ForSelection(row,selectedDungeon) is {Gate:185,Level:100,FixedDifficulty:0}&&
        EnlightenmentScene.Destination(row,selectedDungeon)==EnlightenmentScene.Dungeon,"actual eligible exact original memory route alias");
    var selector=Send(s,15,[]);
    Check(Reply(selector,15)&&Has(selector,27),"actual native C15 memory gate selector");
    byte[] request=new byte[25];BinaryPrimitives.WriteUInt32LittleEndian(request,selectedDungeon);
    var enter=Send(s,16,request);
    Console.WriteLine($"OBS scroll C16 ack={AckHex(enter,16)} phase={s.Phase} dungeon={s.DungeonId} map={s.MapId} fatigue={CharStore.GetFatigue(row)}->{CharStore.GetFatigue(Durable(row.Id))}");
    Check(Reply(enter,16)&&Has(enter,29)&&s.Phase=="DungeonSelect"&&s.DungeonId==EnlightenmentScene.Dungeon&&s.MapId==EnlightenmentScene.Map&&s.DungeonDifficulty==0,
        "actual original C16 enters the intended native memory map without any direct state assignment");
    var loaded=Send(s,37,[]);
    Check(Reply(loaded,37)&&Has(loaded,30)&&s.Phase=="Dungeon"&&EnlightenmentScene.IsCurrent(s),"actual original memory C37 loads native scene");
    var terminal=new byte[74];BinaryPrimitives.WriteUInt32LittleEndian(terminal,SirocoStory.Terminal);
    BinaryPrimitives.WriteUInt16LittleEndian(terminal.AsSpan(4),ushort.MaxValue);terminal[68]=7;
    Check(SirocoStory.TerminalReport(terminal),"original terminal C39 request shape");
    var ready=Send(s,39,terminal);
    row=Durable(row.Id);
    Check(Has(ready,38)&&Has(ready,561)&&Has(ready,115)&&Has(ready,31)&&s.Op31Sent&&
        CharStore.EnlightenmentReady(row)&&!AwakeningSp.Enabled(row)&&Held(row,CharStore.EnlightenmentItem)==0,
        "actual original memory terminal stores only dialogue readiness; no scroll or discount yet");
    var replay=Fingerprint();var duplicate=Send(s,39,terminal);
    Check(!Has(duplicate,31)&&Fingerprint()==replay,"actual duplicate terminal cannot generate a second readiness transition");
    var dialogue=Send(s,33,QuestBody(33));
    Check(Reply(dialogue,33)&&CharStore.EnlightenmentReady(Durable(row.Id)),"actual original C33 receives the existing scene readiness");
}
var s=Session(ordinary);online.TryAdd(ordinary.Id,s);
var skills=CharStore.GetSkills(ordinary);
int candidate=Enumerable.Range(1,2000).FirstOrDefault(id=>{
    var def=SkillBranches.Get(job,id,grow);int rank=skills.GetValueOrDefault(id).Level+1;
    if(def==null||def.UsesTp||rank>SkillCatalog.Cap(def,100)||id==FixedSkillLevels.BasicAttack||
       id==FixedSkillLevels.Awakening(job,grow)||ExpertJobs.IsSkill(id)||
       SkillCatalog.Cost(def,rank)<=AwakeningSp.Cost(true,job,id,def,rank))return false;
    for(int k=0;k+1<def.Prereq.Length;k+=2)if(skills.GetValueOrDefault(def.Prereq[k]).Level<def.Prereq[k+1])return false;
    return true;
});
Check(candidate>0,"actual original learnable non-TP paid rank with source-defined enlightenment reduction");
var definition=SkillBranches.Get(job,candidate,grow)!;int originalRank=skills.GetValueOrDefault(candidate).Level;
int fullPrice=SkillCatalog.Cost(definition,originalRank+1),reducedPrice=AwakeningSp.Cost(true,job,candidate,definition,originalRank+1);
var learn=new byte[7];learn[1]=1;BinaryPrimitives.WriteUInt16LittleEndian(learn.AsSpan(2),(ushort)candidate);learn[5]=1;
var learnReply=Send(s,29,learn);var learned=Durable(ordinary.Id);
Console.WriteLine($"OBS original ordinary skill={candidate} rank={originalRank}->{CharStore.GetSkills(learned).GetValueOrDefault(candidate).Level} full={fullPrice} reduced={reducedPrice} spent={CharStore.GetSpSpent(learned)} ack={AckHex(learnReply,29)}");
Check(Reply(learnReply,29)&&Has(learnReply,19)&&CharStore.GetSkills(learned).GetValueOrDefault(candidate).Level==originalRank+1&&
    CharStore.GetSpSpent(learned)==fullPrice&&AwakeningSp.Reprice(learned)==reducedPrice&&!AwakeningSp.Enabled(learned),
    "actual C29 pays full price and original exact paid ledger qualifies for the source-defined reduction");
BeforeScene(s);
var prior=Durable(ordinary.Id);var reward=QuestRewards.Resolve(prior,scrollQuest,ushort.MaxValue);
Check(reward.HasValue&&AwakeningSp.Reprice(prior)==reducedPrice&&Held(prior,CharStore.EnlightenmentItem)==0,
    "actual original 12313 reward and exact full-price ledger before hand-in");
long rev=Revision();var finished=Send(s,34,QuestBody(34));var after=Durable(ordinary.Id);
var ownScroll=CharStore.GetInventory(after).SingleOrDefault(i=>i.ItemId==CharStore.EnlightenmentItem);
var completedIds=finished.Where(x=>x.Class==1&&x.Op==34&&x.Body.Length>=3&&x.Body[0]==1).Select(x=>(uint)BitConverter.ToUInt16(x.Body,1)).ToArray();
Console.WriteLine($"OBS original 12313 C34 ack={AckHex(finished,34)} completed=[{string.Join(",",completedIds)}] scroll={ownScroll.Slot}/{ownScroll.Count} SP={CharStore.GetSpSpent(prior)}->{CharStore.GetSpSpent(after)} wallet={CharStore.GetGold(prior)}->{CharStore.GetGold(after)} world={rev}->{Revision()}");
Check(completedIds.SequenceEqual(new[]{scrollQuest,cascade})&&Has(finished,14)&&Has(finished,19)&&
    CharStore.GetCompletedQuests(after).Contains(scrollQuest)&&CharStore.GetCompletedQuests(after).Contains(cascade)&&
    !CharStore.GetAcceptedQuests(after).Contains(scrollQuest)&&!CharStore.EnlightenmentReady(after)&&
    ownScroll.Count==1&&ownScroll.Slot is >=177 and <=232&&CharStore.AllowedBagPosition(after,ownScroll.ItemId,ownScroll.Slot)&&
    Held(after,CharStore.EnlightenmentItem)==1&&AwakeningSp.Enabled(after)&&CharStore.GetSpSpent(after)==reducedPrice&&
    CharStore.GetSkills(after).OrderBy(x=>x.Key).SequenceEqual(CharStore.GetSkills(prior).OrderBy(x=>x.Key))&&
    CharStore.GetGold(after)==CharStore.GetGold(prior)+(long)reward!.Value.Gold&&CharStore.GetGrowType(after)==grow&&
    Revision()==rev+1,"actual original C34 completes both tasks, deposits one legal scroll, preserves skills, applies exact discount and ordinary reward once");
string done=Fingerprint();var second=Send(s,34,QuestBody(34));
Check(!Reply(second,34)&&Fingerprint()==done&&Durable(ordinary.Id)==after,"actual repeated 12313 hand-in cannot grant second scroll, reward or SP credit");
online.TryRemove(ordinary.Id,out _);

// Fill only the actual source-defined native quest tab with distinct original
// quest templates through normal storage allocation, no invented asset IDs.
var assembly=typeof(QuestCollectionDrops).Assembly;
using var resource=assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(n=>n.EndsWith("quest-collection-drops.json")))!;
var catalog=JsonSerializer.Deserialize<QuestCollectionDrops.Definition[]>(resource)!;
var itemRange=CharStore.BagRange(full,CharStore.EnlightenmentItem);
Check(itemRange.Start==177&&itemRange.End==208,"actual native unexpanded quest tab capacity for the enlightenment scroll");
var materials=catalog.SelectMany(q=>q.Rules).Select(rule=>(long)rule[4]).Distinct().Order()
    .Where(item=>item!=CharStore.EnlightenmentItem&&CharStore.CategoryRange(item).Start==177).Take(32).ToArray();
Check(materials.Length==32,"actual source-defined distinct quest templates exist to fill original quest inventory");
foreach(long item in materials)
{
    var added=store.AddInventoryItem(full.AccountId,full.Id,item,1);
    if(added.Row==null||!CharStore.AllowedBagPosition(added.Row,item,added.Slot))
        throw new InvalidOperationException("source quest material fixture cannot fill legal slot "+item);
}
full=Durable(full.Id);
Check(CharStore.GetInventory(full).Where(i=>i.Slot>=177&&i.Slot<=208).Select(i=>i.Slot).Distinct().Count()==32&&
    Held(full,CharStore.EnlightenmentItem)==0,"actual legally populated full original quest tab, no enlightenment scroll");
var f=Session(full);online.TryAdd(full.Id,f);BeforeScene(f);
var blocked=Durable(full.Id);string blockedFingerprint=Fingerprint();var rejected=Send(f,34,QuestBody(34));
Console.WriteLine($"OBS full original 12313 C34 ack={AckHex(rejected,34)} roleSame={Durable(full.Id)==blocked} dbSame={Fingerprint()==blockedFingerprint}");
Check(!Reply(rejected,34)&&Fingerprint()==blockedFingerprint&&Durable(full.Id)==blocked&&
    CharStore.EnlightenmentReady(blocked)&&!AwakeningSp.Enabled(blocked)&&Held(blocked,CharStore.EnlightenmentItem)==0,
    "actual full original quest bag rejects entire hand-in and keeps prior readiness, no scroll or discount");
online.TryRemove(full.Id,out _);
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"fresh dedicated MySQL validates, no file fallback");
Console.WriteLine($"Native enlightenment scroll MySQL: {checks} actual assertions.");
