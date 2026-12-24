using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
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
if(db.Server!="127.0.0.1" || db.Port!=33360 ||
   !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") ||
   db.UserID!="cn100_audit" || string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
using(var preflight=new MySqlConnection(connection))
{
    preflight.Open();
    using var version=new MySqlCommand("SELECT VERSION()",preflight);
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"", @"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("MySQL 8.4.13 audit instance required.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)throw new InvalidOperationException("New empty audit schema required.");
}
string root=Path.GetFullPath(Path.Combine("artifacts","native-faction-question-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0))throw new InvalidOperationException("Expected fresh MySQL world.");
var table=new ChannelTable(ChannelTable.DefaultScript());
var game=new GameServer(cfg,store,log,table:table);
var flags=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",flags)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",flags,null,[typeof(CharRow),typeof(string)],null)!;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
var port=table.Endpoints.First(e=>e.Def.Type==22).Port;
int checks=0,seq=0;
void Check(bool yes,string label)
{
    if(!yes)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
JsonObject Parse(CharRow row)=>JsonNode.Parse(row.StateJson)!.AsObject();
CharRow Save(CharRow row,JsonObject state)=>(CharRow?)commit.Invoke(store,[row,state.ToJsonString()])
    ?? throw new InvalidOperationException("synthetic fixture commit failed");
CharRow Durable(CharRow row)=>new CharStore(cfg,log,root).FindCharacter(row.Id)!;
CharRow NewRow(int job,ushort question,bool prerequisite=true,int level=85)
{
    string account="factionaudit"+(++seq);
    if(!store.CreateAccount(account,"synthetic-faction-audit-only"))
        throw new InvalidOperationException("create synthetic account");
    var row=store.CreateCharacter(account,"阵营审"+seq,job,0,0)!;
    row=store.SetLevel(account,row.Id,level)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    var json=Parse(row);
    json["completed_quests"]=prerequisite?new JsonArray(3867):new JsonArray();
    json["accepted_quests"]=new JsonArray(question);
    json["inventory"]=new JsonArray();
    json["faction_audit_test"]=seq;
    return Save(row,json);
}
GameSession Role(CharRow row)
{
    var player=new GameSession
    {
        Authed=true,Account=row.AccountId,Selected=row,Roster=store.ListCharacters(row.AccountId),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Stream=new MemoryStream(),Phase="Town",
        Town=22,Area=3,X=1369,Y=223,Dir=5,GamePort=port,BackpackInitSent=true
    };
    if(!online.TryAdd(row.Id,player))throw new InvalidOperationException("duplicate synthetic session");
    return player;
}
byte[] Answer(ushort id,byte answer,byte reserved=0)=>[33,0,(byte)id,(byte)(id>>8),reserved,answer];
byte[] TurnIn(ushort id)=>[34,0,(byte)id,(byte)(id>>8),0,0];
async Task<List<(byte Class,ushort Op,byte[] Body)>> Send(GameSession player,ushort op,byte[] body)
{
    var stream=(MemoryStream)player.Stream!;
    stream.SetLength(0);stream.Position=0;
    await ((Task)dispatch.Invoke(game,[stream,player,"synthetic-faction-question",op,body,null,null])!);
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=await Wire.ReadServerFrameAsync(stream,CancellationToken.None);
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames;
}
bool Reply(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op,bool ok)=>
    frames.Count(f=>f.Class==1&&f.Op==op)==1&&frames.Single(f=>f.Class==1&&f.Op==op).Body[0]==(ok?1:0);
byte Flag(CharRow row,ushort id)=>Wire.ZlibDecompress(QuestCatalog.Completed(row))[4+id];
ushort[] factionIds=[3870,3871,3872,3873,3874];

bool HasAnswer(CharRow row,ushort id,byte expected)=>FactionQuests.TryAnswer(row,id,out byte? selected)&&selected==expected;
foreach(var (job,id,answer,branch) in new (int,ushort,byte,uint)[]
{
    (0,3868,0,3870),(0,3868,1,3871),(0,3868,2,3873),(11,3869,0,3872),(11,3869,1,3874)
})
{
    var before=NewRow(job,id);
    var player=Role(before);
    Check(CharStore.QuestRemaining(before,id)==1 && FactionQuests.Branch(id,answer)==branch,
        $"{id}/{answer} exact current PVF branch mapping, no default choice");
    Check(Reply(await Send(player,34,TurnIn(id)),34,false) && Durable(before)==before,
        $"{id}/{answer} C34 blocked until native answer");
    player.Area=2;
    Check(Reply(await Send(player,33,Answer(id,answer)),33,false) && Durable(before)==before,
        $"{id}/{answer} wrong town area no award/answer");
    player.Area=3;
    Check(Reply(await Send(player,33,Answer(id,answer,1)),33,false) &&
        Reply(await Send(player,33,[..Answer(id,answer),0]),33,false) && Durable(before)==before,
        $"{id}/{answer} invalid reserved or 7B shape refused");
    byte invalid=(byte)(id==3868?3:2);
    Check(Reply(await Send(player,33,Answer(id,invalid)),33,false) && Durable(before)==before,
        $"{id}/{answer} out-of-range answer rejected");
    var response=await Send(player,33,Answer(id,answer));
    var chosen=Durable(before);
    Check(Reply(response,33,true) &&
        response.Single(f=>f.Class==1&&f.Op==33).Body.SequenceEqual(new byte[]{1,(byte)id,(byte)(id>>8),0,0,0,0}) &&
        HasAnswer(chosen,id,answer) && CharStore.QuestRemaining(chosen,id)==0,
        $"{id}/{answer} native C33 exact ACK and durable answer/readiness");
    Check(!CharStore.GetCompletedQuests(chosen).Contains(id) && Flag(chosen,id)==0 &&
        CharStore.GetGold(chosen)==CharStore.GetGold(before) && CharStore.GetExp(chosen)==CharStore.GetExp(before) &&
        CharStore.GetInventory(chosen).SequenceEqual(CharStore.GetInventory(before)),
        $"{id}/{answer} C33 no original completion or rewards");
    byte different=(byte)((answer+1)%(id==3868?3:2));
    Check(Reply(await Send(player,33,Answer(id,answer)),33,true) &&
        Reply(await Send(player,33,Answer(id,different)),33,false) && Durable(chosen)==chosen,
        $"{id}/{answer} repeat same idempotent, different refused");
    player.Area=4;
    Check(Reply(await Send(player,34,TurnIn(id)),34,false) && Durable(chosen)==chosen,
        $"{id}/{answer} C34 wrong context rejected");
    player.Area=3;
    var handIn=await Send(player,34,TurnIn(id));
    var completed=Durable(chosen);
    Check(Reply(handIn,34,true) && handIn.Any(f=>f.Class==0&&f.Op==342) &&
        CharStore.GetCompletedQuests(completed).Contains(id) && !CharStore.GetAcceptedQuests(completed).Contains(id) &&
        HasAnswer(completed,id,answer) && Flag(completed,id)==answer+1 && Flag(completed,3867)==1,
        $"{id}/{answer} actual C34 only completion and native N342 answer+1");
    Check(factionIds.Where(i=>QuestCatalog.CharacterEligible(completed,i)).All(i=>FactionQuests.Visible(completed,i)==(i==branch)),
        $"{id}/{answer} only original matching answer branch visible");
    uint wrong=factionIds.First(i=>i!=branch&&QuestCatalog.CharacterEligible(completed,i));
    Check(store.CommitQuestList(completed,[wrong])==null && Durable(completed)==completed,
        $"{id}/{answer} wrong subsequent C31 branch planner rejects");
    Check(Reply(await Send(player,33,Answer(id,answer)),33,true) &&
        Reply(await Send(player,33,Answer(id,different)),33,false) &&
        Reply(await Send(player,34,TurnIn(id)),34,false) && Durable(completed)==completed,
        $"{id}/{answer} completed replays cannot alter choice or pay again");
    online.TryRemove(before.Id,out _);
    player.Stream!.Dispose();
}
foreach(var (job,id,level,pre) in new (int,ushort,int,bool)[]{(11,3868,85,true),(0,3869,85,true),(0,3868,84,true),(0,3868,85,false)})
{
    var row=NewRow(job,id,pre,level);
    var player=Role(row);
    Check(Reply(await Send(player,33,Answer(id,0)),33,false) && Durable(row)==row &&
        CharStore.QuestRemaining(row,id)==1,"wrong job/level/prerequisite may not answer "+row.Id);
    online.TryRemove(row.Id,out _);player.Stream!.Dispose();
}
var stale=NewRow(0,3868);
var newerState=Parse(stale);newerState["faction_audit_race"]=true;
var newer=Save(stale,newerState);
Check(store.ChooseFactionQuestion(stale,3868,1)==null && Durable(newer)==newer &&
    !HasAnswer(newer,3868,1),"stale real MySQL revision cannot write answer/readiness");
var selected=store.ChooseFactionQuestion(newer,3868,1)!;
Check(selected!=null && Durable(selected)==selected && HasAnswer(selected,3868,1),"fresh revision answers after rollback");
var abandoned=store.AbandonRegularQuest(selected,3868);
Check(abandoned!=null && Durable(abandoned)==abandoned && !HasAnswer(abandoned,3868,1) &&
    !CharStore.GetAcceptedQuests(abandoned).Contains(3868),"abandon clears uncompleted answer without inventing a default");
var reaccepted=store.CommitQuestList(abandoned,[3868u])!;
Check(reaccepted!=null && CharStore.QuestRemaining(reaccepted,3868)==1 &&
    store.ChooseFactionQuestion(reaccepted,3868,2)!=null,"reaccepted unanswered quest accepts new native choice");

var legacy=NewRow(0,3868);
var old=Parse(legacy);
old["completed_quests"]=new JsonArray(3867,3868);
old["accepted_quests"]=new JsonArray(3871);
old["faction_choice"]=3871;
legacy=Save(legacy,old);
Check(Flag(legacy,3868)==1 && FactionQuests.Visible(legacy,3871) && !FactionQuests.Visible(legacy,3870) &&
    store.ChooseFactionQuestion(legacy,3868,1)==null && Durable(legacy)==legacy,
    "legacy completed/no-answer flag and existing accepted branch preserved, cannot invent history");
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "actual isolated MySQL storage, no local fallback");
Console.WriteLine($"Native faction questions MySQL: {checks} assertions passed; current C33/C34 synthetic frames, persistent choices, no original client.");
