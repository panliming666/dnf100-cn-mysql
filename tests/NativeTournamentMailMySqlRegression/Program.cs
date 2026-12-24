using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;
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
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"",@"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("This integration requires MySQL 8.4.13.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)
        throw new InvalidOperationException("The audit schema must be newly created and empty.");
}
string root=Path.GetFullPath(Path.Combine("artifacts","native-tournament-mail-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0) || GmPanelRates.FreeTickets ||
   GmPanelRates.UnlimitedEntries || GmPanelRates.FreeFatigue)
    throw new InvalidOperationException("Expected fresh MySQL storage and unmodified entry rules.");
var game=new GameServer(cfg,store,log);
var instance=BindingFlags.Instance|BindingFlags.NonPublic;
var stateMethod=typeof(GameServer).GetMethod("EnsureAuctionStateAsync",instance)!;
var commitMethod=typeof(GameServer).GetMethod("CommitTournamentRewardMail",instance)!;
var charCommit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
var gate=(SemaphoreSlim)typeof(GameServer).GetField("_auctionLock",instance)!.GetValue(game)!;
var load=(Task)stateMethod.Invoke(game,null)!;
await load;
object state=load.GetType().GetProperty("Result")!.GetValue(load)!;
int checks=0,seq=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    ++checks;
    Console.WriteLine("PASS "+label);
}
CharRow Save(CharRow row,JsonObject json)=>(CharRow?)charCommit.Invoke(store,[row,json.ToJsonString()])
    ?? throw new InvalidOperationException("fixture CAS failed");
JsonObject Parse(CharRow row)=>JsonNode.Parse(row.StateJson)!.AsObject();
CharStore Reload()=>new(cfg,log,root);
CharRow Durable(CharRow row)=>Reload().FindCharacter(row.Id)!;
JsonArray Inbox()=>JsonNode.Parse(Reload().ReadNativeDocument("auction-mailbox")??Encoding.UTF8.GetBytes("{\"Mails\":[]}"))!["Mails"]!.AsArray();
JsonNode[] Letters(CharRow row)=>Inbox().Where(n=>n?["ToCharId"]?.GetValue<int>()==row.Id &&
    n["ToAccount"]?.GetValue<string>()==row.AccountId).Cast<JsonNode>().ToArray();
CharRow? CommitMail(CharRow row,SoulTournament run)
{
    gate.Wait();
    try{return (CharRow?)commitMethod.Invoke(game,[state,row,run]);}
    finally{gate.Release();}
}
(CharRow Row,SoulTournament Run) Fixture(uint dungeon=123,bool full=true)
{
    string account="tournamentmail"+(++seq);
    if(!store.CreateAccount(account,"synthetic-tournament-mail-audit-only"))throw new InvalidOperationException("account fixture");
    var row=store.CreateCharacter(account,"大会审"+seq,0,0,0)!;
    row=store.SetLevel(account,row.Id,75)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    var rules=SoulTournament.Find(dungeon);
    uint quest=dungeon==123?5144u:5146u;
    var json=Parse(row);
    json["grow_type"]=17;
    json["accepted_quests"]=new JsonArray((int)quest);
    json["completed_quests"]=new JsonArray((int)quest-1);
    json["inventory_expansion_stage"]=0;
    var bag=new JsonArray();
    var range=CharStore.BagRange(row,rules.Material);
    if(full)
        foreach(int slot in Enumerable.Range(range.Start,range.End-range.Start+1))
            bag.Add(new JsonArray(slot,3166,1));
    json["inventory"]=bag;
    row=Save(row,json);
    Check(SoulTournament.EligibleStep(row,rules)==quest,"actual eligible original quest "+quest);
    return (row,new SoulTournament(rules,quest,row.Id));
}
void Crown(SoulTournament run)
{
    Check(!run.Defeat(404) && run.Wins==0,"out-of-order win refused");
    for(uint actor=401;actor<=404;actor++)
        Check(run.Defeat(actor),"real opponent "+actor);
    Check(run.Crowned && !run.Defeat(404),"four wins, duplicate final defeat cannot advance");
}
void ExactLetter(CharRow row,uint item)
{
    var letters=Letters(row);
    Check(letters.Length==1 && letters[0]["Gold"]!.GetValue<long>()==0 &&
        letters[0]["Cera"]!.GetValue<long>()==0 && letters[0]["Items"]!.AsArray().Count==1 &&
        letters[0]["Items"]![0]!["ItemId"]!.GetValue<long>()==item &&
        letters[0]["Items"]![0]!["Count"]!.GetValue<long>()==1,
        "one exact native material letter");
}
foreach(uint dungeon in new[]{123u,124u})
{
    var (row,run)=Fixture(dungeon);
    Check(CharStore.PlanTournamentRewardMail(row,run)==null && CommitMail(row,run)==null &&
        Durable(row)==row && Letters(row).Length==0,"no reward before four wins");
    Crown(run);
    Check(store.CreditTournament(row,run)==null && !CharStore.WisdomReady(row,run.Quest),
        "ordinary bag award actually refused at capacity");
    Check(CharStore.PlanTournamentRewardMail(row,run)!=null && Durable(row)==row,
        "read-only full material fallback");
    var results=await Task.WhenAll(Task.Run(()=>CommitMail(row,run)),Task.Run(()=>CommitMail(row,run)));
    var saved=Durable(row);
    Check(results.Count(r=>r!=null)==1 && saved==results.Single(r=>r!=null) &&
        CharStore.WisdomReady(saved,run.Quest) &&
        JsonNode.DeepEquals(Parse(saved)["inventory"],Parse(row)["inventory"]),
        "one atomic CAS with original awarded readiness and untouched inventory");
    ExactLetter(row,run.Rules.Material);
    Check(CommitMail(saved,run)==null && store.CreditTournament(saved,run)==null &&
        Letters(row).Length==1,"ready replay grants nothing");
}
var (free,freeRun)=Fixture(full:false);
Crown(freeRun);
Check(CommitMail(free,freeRun)==null && Durable(free)==free,"free material slot cannot mail");
var direct=store.CreditTournament(free,freeRun);
Check(direct!=null && CharStore.WisdomReady(Durable(free),freeRun.Quest) &&
    CharStore.GetInventory(Durable(free)).Sum(x=>x.ItemId==freeRun.Rules.Material?x.Count:0)==1 &&
    Letters(free).Length==0,"unchanged normal direct material award");
var (stale,staleRun)=Fixture();
Crown(staleRun);
var newer=Parse(stale);newer["tournament_audit_revision"]=1;
var current=Save(stale,newer);
Check(CommitMail(stale,staleRun)==null && Durable(current)==current &&
    Letters(current).Length==0 && !CharStore.WisdomReady(current,staleRun.Quest),
    "stale actual CAS rolls back prepared letter");
Check(CommitMail(current,staleRun)!=null,"retry exact current revision");
ExactLetter(current,staleRun.Rules.Material);
var (locked,lockedRun)=Fixture();
Crown(lockedRun);
var lockedState=Parse(locked);
int lockedSlot=CharStore.BagRange(locked,lockedRun.Rules.Material).Start;
lockedState["inventory"]!.AsArray().RemoveAt(0);
lockedState["inventory_locks"]=new JsonObject{[lockedSlot.ToString()]=true};
locked=Save(locked,lockedState);
Check(CommitMail(locked,lockedRun)==null && Durable(locked)==locked && Letters(locked).Length==0,
    "locked empty slot is not physical capacity");
var (compatible,compatibleRun)=Fixture();
Crown(compatibleRun);
var compatibleState=Parse(compatible);
compatibleState["inventory"]![0]![1]=(long)compatibleRun.Rules.Material;
compatible=Save(compatible,compatibleState);
Check(CharStore.CanReceiveTournamentReward(compatible,compatibleRun.Rules) &&
    CommitMail(compatible,compatibleRun)==null && Letters(compatible).Length==0,
    "existing stack fits original bag path");
var (abandoned,abandonedRun)=Fixture();
Crown(abandonedRun);
var abandonedState=Parse(abandoned);abandonedState["accepted_quests"]=new JsonArray();
abandoned=Save(abandoned,abandonedState);
Check(CommitMail(abandoned,abandonedRun)==null && Durable(abandoned)==abandoned,
    "no active native quest, no mail");
var (other,otherRun)=Fixture();
Crown(otherRun);
Check(CommitMail(abandoned,otherRun)==null && Letters(abandoned).Length==0,
    "different run owner rejected");
var (duplicate,duplicateRun)=Fixture();
Crown(duplicateRun);
var duplicateState=Parse(duplicate);
duplicateState["inventory"]!.AsArray().Add(duplicateState["inventory"]![0]!.DeepClone());
duplicate=Save(duplicate,duplicateState);
Check(CommitMail(duplicate,duplicateRun)==null && Durable(duplicate)==duplicate,
    "malformed duplicate slot cannot trigger fallback");
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "actual isolated MySQL storage, no file fallback");
Console.WriteLine($"Native tournament mail MySQL: {checks} assertions passed; genuine four-win run and original quest readiness + durable mail, no original client.");
