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
string output=Path.GetFullPath(Path.Combine("artifacts","native-raid-material-oracle",db.Database));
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

const string account="raidmaterialoracle",stamp="raid_ticket_inventory_week";
const long ticket=10316916,tradeA=10319615,tradeB=10319635;
Check(store.CreateAccount(account,"synthetic-raid-material-oracle-only"),"dedicated synthetic account");
var row=store.CreateCharacter(account,"材料期审",0,0,0)??
    throw new InvalidOperationException("synthetic character creation failed");
const BindingFlags stat=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var bindingMethod=typeof(AccountCargoPolicy).GetMethod("Binding",stat,null,[typeof(long)],null)!;
var capMethod=typeof(CharStore).GetMethod("StackCapacity",stat)!;
var separateMethod=typeof(CharStore).GetMethod("SeparateCopies",stat)!;
var writeInventory=typeof(CharStore).GetMethod("WithInventory",stat,null,[typeof(string),typeof(List<(int,long,long)>)],null)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
CharRow Durable()=>new CharStore(cfg,log,output).FindCharacter(row.Id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
var expandedState=JsonNode.Parse(row.StateJson)!.AsObject();
expandedState["inventory_expansion_stage"]=3;
var expanded=row with {StateJson=expandedState.ToJsonString()};

// Binding is independently present in the current account-cargo-policy
// resource. Exact stack limits and SeparateCopies are observations of the
// current server, NOT a claim that the missing STK documents are known.
foreach(var (id,expectedBinding) in new (long,string)[]
    {(ticket,"[account]"),(tradeA,"[trade]"),(tradeB,"[trade]"),(490023247,"[account]"),(490023248,"[account]")})
{
    var actualBinding=(string?)bindingMethod.Invoke(null,[id]);
    var range=CharStore.CategoryRange(id);
    var cap=Convert.ToInt64(capMethod.Invoke(null,[Convert.ChangeType(id,capMethod.GetParameters()[0].ParameterType)]));
    var separate=(bool)separateMethod.Invoke(null,[id])!;
    var baseRange=CharStore.BagRange(row,id);
    var fullRange=CharStore.BagRange(expanded,id);
    Console.WriteLine($"ORACLE id={id} binding={actualBinding} category={range.Start}..{range.End} capacity={cap} separate={separate} exact_pvf_stack_limit=unverified");
    Check(actualBinding==expectedBinding && range==(121,176) &&
        baseRange==(121,152) && fullRange==(121,176) && cap>0 &&
        CharStore.AllowedBagPosition(row,id,121) && CharStore.AllowedBagPosition(row,id,152) &&
        !CharStore.AllowedBagPosition(row,id,153) && !CharStore.AllowedBagPosition(row,id,120) &&
        !CharStore.AllowedBagPosition(row,id,3) &&
        CharStore.AllowedBagPosition(expanded,id,176) && !CharStore.AllowedBagPosition(expanded,id,177),
        $"actual original material placement and binding {id}, current cap/copy predicate observed");
}

// Saturday 06:00 mainland = Friday 22:00 UTC. The fixed boundary is
// independent of the real wall-clock time that controls persisted bag reads.
var beforeCutoff=new DateTimeOffset(2026,12,25,21,59,59,TimeSpan.Zero);
Check(CharStore.RaidTicket(ticket) && RaidAdmission.KindOf(ticket)==10 &&
    CharStore.RaidTicketWeek(beforeCutoff)=="20261219" &&
    CharStore.RaidTicketWeek(beforeCutoff.AddSeconds(1))=="20261226",
    "actual original guide/squad ticket and exact Saturday 06:00 boundary");
var now=DateTimeOffset.UtcNow;
string currentWeek=CharStore.RaidTicketWeek(now),oldWeek=CharStore.RaidTicketWeek(now.AddDays(-7));
if(currentWeek==oldWeek)throw new InvalidOperationException("fixture week calculation");
void AssertSameWeek()
{
    if(CharStore.RaidTicketWeek(DateTimeOffset.UtcNow)!=currentWeek)
        throw new InvalidOperationException("Live audit crossed the Saturday cutoff; rerun a fresh isolated schema.");
}
CharRow Save(CharRow before,string state)
{
    var saved=(CharRow?)commit.Invoke(store,[before,state])??
        throw new InvalidOperationException("synthetic original storage CAS failed");
    return saved;
}
CharRow Seed(string? week)
{
    AssertSameWeek();
    var before=Durable();
    var state=JsonNode.Parse(before.StateJson)!.AsObject();
    state["inventory"]=new JsonArray(new JsonArray(121,ticket,1),new JsonArray(122,tradeA,1));
    if(week==null)state.Remove(stamp);else state[stamp]=week;
    return Save(before,state.ToJsonString());
}
string? Stamp(CharRow value)=>JsonNode.Parse(value.StateJson)?[stamp]?.GetValue<string>();
bool Have(CharRow value,int slot,long id)=>CharStore.GetInventory(value).Any(i=>i.Slot==slot && i.ItemId==id && i.Count==1);
bool RawTicket(CharRow value)=>JsonNode.Parse(value.StateJson)!["inventory"]!.AsArray()
    .Any(v=>v is JsonArray a && a.Count>=3 && a[0]!.GetValue<int>()==121 && a[1]!.GetValue<long>()==ticket);
CharRow Write(CharRow before,List<(int Slot,long ItemId,long Count)> items,string label)
{
    AssertSameWeek();
    long revision=Revision();
    string next=(string)writeInventory.Invoke(null,[before.StateJson,items])!;
    var saved=Save(before,next);
    AssertSameWeek();
    Check(Durable()==saved && store.FindCharacter(saved.Id)==saved &&
        saved.Id==row.Id && saved.AccountId==account && Revision()==revision+1,
        label+" actual character CAS and independent durable reopen");
    return saved;
}
var old=Seed(oldWeek);
long oldRevision=Revision();
Check(Durable()==old && Stamp(old)==oldWeek && RawTicket(old) &&
    !Have(old,121,ticket) && Have(old,122,tradeA) && Revision()==oldRevision,
    "known previous Saturday stamp hides only expired ticket without writing during read");
var cleaned=Write(old,CharStore.GetInventory(old),"normal original bag write after expired ticket read");
Check(!RawTicket(cleaned) && !Have(cleaned,121,ticket) && Stamp(cleaned)==null && Have(cleaned,122,tradeA),
    "next bag write removes expired raw ticket and obsolete stamp, not black-crow material");

var unstamped=Seed(null);
long legacyRevision=Revision();
Check(Durable()==unstamped && Stamp(unstamped)==null && RawTicket(unstamped) &&
    Have(unstamped,121,ticket) && Have(unstamped,122,tradeA) && Revision()==legacyRevision,
    "legacy missing stamp is compatible, not a fabricated prior expiration");
var stamped=Write(unstamped,CharStore.GetInventory(unstamped),"first original write of legacy ticket");
Check(Stamp(stamped)==currentWeek && RawTicket(stamped) && Have(stamped,121,ticket) &&
    Have(stamped,122,tradeA),"first legacy bag write records current real Saturday stamp without losing ticket");

// A normal independent bag change in the same week preserves that ticket;
// this is not a mail claim or renewal of a known expired ticket.
var currentItems=CharStore.GetInventory(stamped);
currentItems.Add((123,tradeB,1));
var current=Write(stamped,currentItems,"current stamped ticket, independent material bag update");
Check(Stamp(current)==currentWeek && Have(current,121,ticket) && Have(current,122,tradeA) &&
    Have(current,123,tradeB) && RawTicket(current),
    "same-week stamp and exact ticket preserved with independent material");
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "dedicated MySQL world validates, no file fallback or mail operations");
Console.WriteLine($"Native raid material oracle MySQL: {checks} assertions passed (current predicates and bag lifecycle; no mail grant, original client or PVF stack limit claim).");
