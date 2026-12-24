using System.Reflection;
using System.Text.Json.Nodes;
using System.Text;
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
    db.UserID!="cn100_audit" ||
    string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
using(var preflight=new MySqlConnection(connection))
{
    preflight.Open();
    using var version=new MySqlCommand("SELECT VERSION()",preflight);
    string server=Convert.ToString(version.ExecuteScalar())??"";
    if(!Regex.IsMatch(server,@"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("This integration requires MySQL 8.4.13.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)
        throw new InvalidOperationException("The audit schema must be newly created and empty; no reset or reuse is permitted.");
}
string root=Path.GetFullPath(Path.Combine("artifacts","full-repair-plan-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0) ||
   GmPanelRates.FreeTickets || GmPanelRates.UnlimitedEntries || GmPanelRates.FreeFatigue)
    throw new InvalidOperationException("Expected fresh MySQL storage and unmodified entry rules.");

int checks=0;
void Check(bool ok,string label)
{
    if(!ok) throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}


const uint low=27601,high=101040585,title=400330062;
const int worn=65536+11;
const BindingFlags methods=BindingFlags.Instance|BindingFlags.NonPublic;
var planMethod=typeof(CharStore).GetMethod("PlanGiteeFullRepair",BindingFlags.Static|BindingFlags.NonPublic)!;
var commitMethod=typeof(CharStore).GetMethod("CommitCharacterState",methods,null,[typeof(CharRow),typeof(string)],null)!;
object? Plan(CharRow row)=>planMethod.Invoke(null,[row]);
T Field<T>(object plan,string property)=>(T)plan.GetType().GetProperty(property)!.GetValue(plan)!;
object[] Targets(object plan)=>Field<System.Collections.IEnumerable>(plan,"Targets").Cast<object>().ToArray();
CharRow? Commit(CharRow row,string state)=>(CharRow?)commitMethod.Invoke(store,[row,state]);
CharStore Reload()=>new(cfg,log,root);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
int sequence=0;
CharRow Fixture(int gold)
{
    string account="repairplan"+(++sequence);
    if(!store.CreateAccount(account,"synthetic-repair-audit-only"))throw new InvalidOperationException("fixture account");
    var row=store.CreateCharacter(account,"全修审"+sequence,0,0,0)
        ?? throw new InvalidOperationException("fixture role");
    row=store.SetLevel(account,row.Id,100)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    var state=JsonNode.Parse(row.StateJson)!.AsObject();
    state["gold"]=gold;
    state["inventory_expansion_stage"]=0;
    state["inventory"]=new JsonArray(new JsonArray(8,low,1),new JsonArray(9,low,1),
        new JsonArray(10,title,1),new JsonArray(40,high,1));
    state["equipment"]=new JsonArray(new JsonArray(11,high));
    state["durability"]=new JsonObject{["8"]=0,["9"]=10,[worn.ToString()]=10};
    state["inventory_locks"]=new JsonObject{["9"]=true,[worn.ToString()]=true};
    state["equipment_craft"]=new JsonObject{["9"]=new JsonObject{["Item"]=low,["Upgrade"]=8}};
    state["repair_audit_marker"]=new JsonArray("keep",123);
    row=Commit(row,state.ToJsonString())??throw new InvalidOperationException("fixture CAS");
    Check(Durable(row.Id)==row && CharStore.GetGold(row)==gold,"synthetic fixture durable: "+account);
    return row;
}

Check(RepairCatalog.Rule((int)low)==(1680,3,45) &&
    RepairCatalog.Rule((int)high)==(151200,105,48),"current embedded equipment samples");
var row=Fixture(200000);
var before=Durable(row.Id);
var plan=Plan(before)??throw new InvalidOperationException("valid planner rejected");
Check(Targets(plan).Select(t=>Field<int>(t,"Key")).SequenceEqual(new[]{8,9,worn}) &&
    Field<long>(plan,"Total")==111001 && Durable(row.Id)==before,
    "quickbar, ordinary bag and worn candidate fees planned without any write");
// No production C217 entry: exercise only the existing generic CAS from
// the test harness. This is not an opcode, NPC service, GM action or ACK.
var repaired=Commit(before,Field<string>(plan,"ProposedState"))??throw new InvalidOperationException("candidate CAS rejected");
var stored=Durable(row.Id);
Check(stored==repaired && CharStore.GetGold(stored)==88999 &&
    CharStore.GetDurabilityFor(stored,(int)low,8)==45 &&
    CharStore.GetDurabilityFor(stored,(int)low,9)==45 &&
    CharStore.GetDurabilityFor(stored,(int)high,worn)==48,
    "one real MySQL commit repairs all three distinct instances and exact aggregate gold");
var preState=JsonNode.Parse(before.StateJson)!.AsObject();
var postState=JsonNode.Parse(stored.StateJson)!.AsObject();
foreach(var key in new[]{"gold","durability"}){preState.Remove(key);postState.Remove(key);}
Check(JsonNode.DeepEquals(preState,postState) &&
    CharStore.GetInventory(stored).SequenceEqual(CharStore.GetInventory(before)) &&
    CharStore.GetEquipment(stored).SequenceEqual(CharStore.GetEquipment(before)),
    "locked and crafted item metadata, unrelated state, positions and counts unchanged");
Check(!CharStore.GetDurability(stored).ContainsKey(10) &&
    !CharStore.GetDurability(stored).ContainsKey(40) &&
    CharStore.GetDurabilityFor(stored,(int)high,40)==48,
    "nonrepairable title and already full ordinary equipment untouched");
Check(Commit(before,Field<string>(plan,"ProposedState"))==null && Durable(row.Id)==stored,
    "stale original snapshot cannot replay candidate repair");
var noOp=Plan(stored)!;
Check(Field<long>(noOp,"Total")==0 && Targets(noOp).Length==0 &&
    Field<string>(noOp,"ProposedState")==stored.StateJson && Durable(row.Id)==stored,
    "full-repair repeat has no proposed change or second debit");

var shortMoney=Fixture(111000);
Check(Plan(shortMoney)==null && Durable(shortMoney.Id)==shortMoney,
    "one gold short refuses the entire plan, no persisted repair or debit");
var exact=Fixture(111001);
var exactPlan=Plan(exact)!;
var paid=Commit(exact,Field<string>(exactPlan,"ProposedState"))!;
Check(paid!=null && Durable(exact.Id)==paid && CharStore.GetGold(paid)==0 &&
    CharStore.GetDurabilityFor(paid,(int)low,8)==45 &&
    CharStore.GetDurabilityFor(paid,(int)low,9)==45 &&
    CharStore.GetDurabilityFor(paid,(int)high,worn)==48,
    "exact wallet pays once and every damaged item is persisted");
Check(Durable(row.Id)==stored && Durable(shortMoney.Id)==shortMoney,
    "repair planning and persistence do not mutate other roles");
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "fresh isolated MySQL validates, no local fallback");
Console.WriteLine($"Full repair candidate MySQL: {checks} assertions passed (planner + existing CAS only; no C217 dispatch, no client, no listener).");
