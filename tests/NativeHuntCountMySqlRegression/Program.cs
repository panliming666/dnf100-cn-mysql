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
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") || db.UserID!="cn100_audit" ||
    string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
using(var conn=new MySqlConnection(connection))
{
    conn.Open();
    using var version=new MySqlCommand("SELECT VERSION()",conn);
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"",@"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("MySQL 8.4.13 audit instance required.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",conn);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)throw new InvalidOperationException("New empty audit schema required.");
}
string root=Path.GetFullPath(Path.Combine("artifacts","native-hunt-count-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0))throw new InvalidOperationException("Expected fresh MySQL world.");
var flags=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",flags,null,[typeof(CharRow),typeof(string)],null)!;
var activities=new ActivityControl(root);
int seq=0,checks=0;
void Check(bool yes,string label)
{
    if(!yes)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
JsonObject Parse(CharRow row)=>JsonNode.Parse(row.StateJson)!.AsObject();
CharRow Save(CharRow row,JsonObject state)=>(CharRow?)commit.Invoke(store,[row,state.ToJsonString()])
    ?? throw new InvalidOperationException("synthetic fixture CAS failed");
CharRow Durable(CharRow row)=>new CharStore(cfg,log,root).FindCharacter(row.Id)!;
CharRow Fixture(uint id,int level,uint[] previous,bool accept=true)
{
    string account="huntcount"+(++seq);
    if(!store.CreateAccount(account,"synthetic-native-hunt-count-only"))
        throw new InvalidOperationException("account fixture");
    var row=store.CreateCharacter(account,"狩猎审"+seq,0,0,0)!;
    row=store.SetLevel(account,row.Id,level)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    var json=Parse(row);
    json["accepted_quests"]=new JsonArray();
    json["completed_quests"]=new JsonArray(previous.Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray());
    json["inventory"]=new JsonArray();
    row=Save(row,json);
    Check(QuestCatalog.CharacterEligible(row,id) && QuestCatalog.RequirementsMet(row,id) &&
        QuestCatalog.CanAccept(row,id,activities),"actual native quest offer and prerequisite "+id);
    if(accept)
    {
        row=store.CommitQuestList(row,[id])??throw new InvalidOperationException("actual quest acceptance failed");
        Check(Durable(row)==row && CharStore.GetAcceptedQuests(row).Contains(id),"actual accepted list commit "+id);
    }
    return row;
}
void Projection(CharRow row,uint id,uint packed,uint total,int[] done,string label)
{
    Check(Durable(row)==row && EpicQuests.GetHuntCounts(row,id).SequenceEqual(done) &&
        CharStore.QuestRemaining(row,id)==total && CharStore.TryQuestRemainingWire(row,id,out var wire) &&
        wire==packed,label+" persisted objective counters and distinct total/wire");
    var n561=Packets.ActiveQuestList(new[]{id},row);
    var c33=Packets.QuestTriggerProgress(row,(ushort)id);
    Check(n561.Length==10 && BitConverter.ToUInt32(n561,0)==1 && BitConverter.ToUInt16(n561,4)==id &&
        BitConverter.ToUInt32(n561,6)==packed && c33!=null && c33.Length==7 && c33[0]==1 &&
        BitConverter.ToUInt16(c33,1)==id && BitConverter.ToUInt32(c33,3)==packed,
        label+" actual N561/C33 production projection");
}
void NoCount(CharRow row,uint dungeon,uint monster,int difficulty,int kind,string label)
{
    var result=store.RecordEpicHuntKill(row,dungeon,monster,difficulty,kind,false);
    Check(!result.Changed && result.Row==row && Durable(row)==row,label+" leaves durable row untouched");
}
CharRow Count(CharRow row,uint dungeon,uint monster,int difficulty)
{
    var result=store.RecordEpicHuntKill(row,dungeon,monster,difficulty,1,false);
    if(!result.Changed || result.Row==null)throw new InvalidOperationException("native target did not commit");
    return result.Row;
}
void NotReady(CharRow row,uint id,string label)
{
    Check(CharStore.QuestRemaining(row,id)>0 &&
        store.FinishRegularQuest(row,id,0,handIn:true)==null && Durable(row)==row,
        label+" ordinary quest hand-in rejects incomplete target");
}
void HandIn(CharRow row,uint id)
{
    Check(CharStore.QuestRemaining(row,id)==0,"true completed objective ready "+id);
    var result=store.FinishRegularQuest(row,id,0,handIn:true);
    Check(result!=null && Durable(row)==result.Row &&
        CharStore.GetCompletedQuests(result.Row).Contains(id) && !CharStore.GetAcceptedQuests(result.Row).Contains(id),
        "actual regular C34 store boundary commits native reward and completion "+id);
    var saved=result!.Row;
    Check(store.FinishRegularQuest(saved,id,0,handIn:true)==null && Durable(saved)==saved,
        "ordinary hand-in replay does not write or reward again");
}
var native2=EpicQuests.GetHunt(3520)!;
Check(native2.Targets is [{Dungeon:80,Monster:61803,Count:25},{Dungeon:80,Monster:66315,Count:1}],
    "exact source 3520 two-target catalog");
var unaccepted=Fixture(3520,63,[3519],accept:false);
NoCount(unaccepted,80,61803,0,1,"unaccepted actual quest");
var row2=Fixture(3520,63,[3519]);
Projection(row2,3520,537,26,[0,0],"3520 initial");
NotReady(row2,3520,"3520 initial");
NoCount(row2,81,61803,0,1,"wrong dungeon");
NoCount(row2,80,61804,0,1,"wrong monster");
NoCount(row2,80,61803,0,2,"wrong target kind");
var stale=row2;
row2=Count(row2,80,61803,0);
Projection(row2,3520,536,25,[1,0],"3520 one actual source count");
var staleAttempt=store.RecordEpicHuntKill(stale,80,66315,0,1,false);
Check(staleAttempt.Changed && staleAttempt.Row==null && Durable(row2)==row2,
    "stale expected revision cannot replace another committed target");
row2=Count(row2,80,66315,0);
Projection(row2,3520,24,24,[1,1],"3520 separate second source");
NotReady(row2,3520,"3520 partially ready");
NoCount(row2,80,66315,0,1,"completed one-count target");
for(int i=1;i<25;i++)row2=Count(row2,80,61803,0);
Projection(row2,3520,0,0,[25,1],"3520 all exact targets");
NoCount(row2,80,61803,0,1,"completed 25-count target");
HandIn(row2,3520);

var native3=EpicQuests.GetHunt(674)!;
Check(native3.Targets is [{Dungeon:163,Monster:63021,Count:1,Difficulty:2},
    {Dungeon:163,Monster:59018,Count:1,Difficulty:2},
    {Dungeon:163,Monster:59046,Count:1,Difficulty:2}],
    "exact source 674 three-target catalog");
var row3=Fixture(674,60,[]);
Projection(row3,674,0x40201,3,[0,0,0],"674 initial");
NoCount(row3,163,63021,1,1,"674 below original difficulty");
NoCount(row3,164,59018,2,1,"674 wrong dungeon");
NoCount(row3,163,59019,2,1,"674 unrelated monster");
row3=Count(row3,163,59018,2);
Projection(row3,674,0x40001,2,[0,1,0],"674 second target only");
NotReady(row3,674,"674 partial");
row3=Count(row3,163,63021,3);
Projection(row3,674,0x40000,1,[1,1,0],"674 higher difficulty legitimate first target");
NoCount(row3,163,63021,3,1,"674 capped first target");
row3=Count(row3,163,59046,2);
Projection(row3,674,0,0,[1,1,1],"674 all exact targets");
NoCount(row3,163,59046,2,1,"674 capped third target");
HandIn(row3,674);
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "isolated MySQL state without local fallback");
Console.WriteLine($"Native hunt count MySQL: {checks} assertions passed; production counter/hand-in/C33-N561 projection, synthetic event tuples, no C39 or original client.");
