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
string root=Path.GetFullPath(Path.Combine("artifacts","exile-retry-mail-mysql",db.Database));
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
var commitMethod=typeof(GameServer).GetMethod("CommitExileRetryMail",instance)!;
var charCommit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
var gate=(SemaphoreSlim)typeof(GameServer).GetField("_auctionLock",instance)!.GetValue(game)!;
var load=(Task)stateMethod.Invoke(game,null)!;
await load;
object state=load.GetType().GetProperty("Result")!.GetValue(load)!;
var weekStart=new DateTimeOffset(2026,12,24,6,0,0,TimeSpan.FromHours(8));
var start=weekStart.AddHours(2);
var lost=start.AddSeconds(20);
var due=lost.AddSeconds(300);
var deadline=weekStart.AddDays(7);
int checks=0,seq=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;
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
long Tickets(CharRow row)=>CharStore.GetInventory(row).Where(x=>x.ItemId==CharStore.ExileDisconnectTicket).Sum(x=>x.Count);
CharRow Fixture(bool full=true,ushort mode=ExileRun.ModeSolo,int priorWeekly=0,bool restoreTicket=false)
{
    string account="exileretry"+(++seq);
    if(!store.CreateAccount(account,"synthetic-exile-retry-audit-only"))throw new InvalidOperationException("account fixture");
    var row=store.CreateCharacter(account,"流放审"+seq,0,0,0)!;
    row=store.SetLevel(account,row.Id,100)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    row=store.SetFatigue(account,row.Id,156)!;
    var json=Parse(row);
    json["inventory_expansion_stage"]=0;
    json["fatigue_day"]=CharStore.DungeonCountsDay(start);
    json["fatigue"]=156;
    json["dungeon_counts_day"]=CharStore.DungeonCountsDay(start);
    json["dungeon_counts_week"]=CharStore.DungeonCountsWeek(start);
    json["exile_daily"]=0;
    json["exile_weekly"]=priorWeekly;
    var bag=new JsonArray();
    var range=CharStore.BagRange(row,CharStore.ExileDisconnectTicket);
    if(full)
        foreach(int slot in Enumerable.Range(3,6).Concat(Enumerable.Range(range.Start,range.End-range.Start+1)))
            bag.Add(new JsonArray(slot,restoreTicket && slot==3 ? (long)CharStore.ExileDisconnectTicket : 8L,1));
    json["inventory"]=bag;
    json["retry_mail_audit"]=seq;
    row=Save(row,json);
    var paid=store.StartExileParty([row],mode,start);
    if(paid==null || paid.Length!=1 || Parse(paid[0])["fatigue"]!.GetValue<int>()!=126)
        throw new InvalidOperationException("actual admission charge did not persist");
    row=paid[0];
    var disconnected=new GameSession
    {
        Account=row.AccountId,Selected=row,PartyId=1,SpecialRunPartyId=1,
        SpecialRunKind=7,SpecialRunInitialMembers=1,SpecialRunMembers=1,Exile=new ExileRun(mode,start)
    };
    row=store.QueueWeeklyRetry(disconnected,lost)??throw new InvalidOperationException("actual native disconnect queue rejected");
    Check(Durable(row)==row && Parse(row)[CharStore.WeeklyRetries]!=null &&
        Parse(row)["exile_entry_fatigue"]!.GetValue<int>()==ExileRun.FatigueCost &&
        Tickets(row)==(restoreTicket?1:0) &&
        Parse(row)[CharStore.WeeklyRetries]!.AsObject().Single().Value!["paid_weekly"]!.GetValue<int>()==priorWeekly+1,
        "charged solo admission and actual disconnect queue durable "+account);
    return row;
}
CharRow? CommitMail(CharRow row,DateTimeOffset now)
{
    gate.Wait();
    try{return (CharRow?)commitMethod.Invoke(game,[state,row,now]);}
    finally{gate.Release();}
}
Check(CharStore.SpecialWeekly(CharStore.ExileDisconnectTicket) && CharStore.SpecialSingle(CharStore.ExileDisconnectTicket)
    && CharStore.BagRange(new CharRow(1,"q",0,"q",100,0,"{}"),CharStore.ExileDisconnectTicket).Start==65,
    "current native Exile ticket weekly deletion, single copy and consumable tab");
var row=Fixture();
Check(CharStore.PlanExileRetryMail(row,due.AddTicks(-1),out _)==null &&
    CommitMail(row,due.AddTicks(-1))==null && Durable(row)==row && Letters(row).Length==0,
    "300-second wait boundary preserves original queue");
var plan=CharStore.PlanExileRetryMail(row,due,out long expiry);
Check(plan!=null && expiry==deadline.ToUnixTimeSeconds() && Durable(row)==row,
    "read-only plan exact Thursday China 06 cutoff");
var results=await Task.WhenAll(Task.Run(()=>CommitMail(row,due)),Task.Run(()=>CommitMail(row,due)));
var saved=Durable(row);
Check(results.Count(r=>r!=null)==1 && saved==results.Single(r=>r!=null),
    "concurrent attempts serialize one actual database commit");
var letters=Letters(row);
Check(letters.Length==1 && letters[0]["ExpiresAt"]!.GetValue<long>()==deadline.ToUnixTimeSeconds() &&
    letters[0]["Gold"]!.GetValue<long>()==0 && letters[0]["Cera"]!.GetValue<long>()==0 &&
    letters[0]["Items"]!.AsArray().Count==1 &&
    letters[0]["Items"]![0]!["ItemId"]!.GetValue<long>()==CharStore.ExileDisconnectTicket &&
    letters[0]["Items"]![0]!["Count"]!.GetValue<long>()==1,
    "one exact native entry ticket in true mailbox, no extra reward");
Check(Tickets(saved)==0 && Parse(saved)[CharStore.WeeklyRetries]==null &&
    Parse(saved)["exile_entry_fatigue"]==null && Parse(saved)["exile_entry_prepaid"]!.GetValue<bool>() &&
    Parse(saved)["fatigue"]!.GetValue<int>()==126 && JsonNode.DeepEquals(Parse(saved)["inventory"],Parse(row)["inventory"]),
    "queue seal and existing once-only credit only; no bag/fatigue change");
Check(CommitMail(saved,due)==null && Letters(row).Length==1 && Durable(row)==saved,
    "committed compensation cannot replay");
var before=Fixture();
var stale=before;
var changed=Parse(before);changed["retry_mail_race"]="newer";
before=Save(before,changed);
Check(CommitMail(stale,due)==null && Durable(before)==before && Letters(before).Length==0 &&
    Parse(before)[CharStore.WeeklyRetries]!=null,
    "real stale character commit rolls back prepared mailbox and retains queue");
Check(CommitMail(before,due)!=null && Letters(before).Length==1,
    "after rollback new exact revision can retry");
var free=Fixture(full:false);
Check(CommitMail(free,due)==null && Durable(free)==free,"bag has capacity: no mail");
var direct=store.DeliverWeeklyRetry(free,due,out int bagSlot,out uint item);
Check(direct!=null && bagSlot>=3 && item==CharStore.ExileDisconnectTicket &&
    Tickets(Durable(free))==1 && Letters(free).Length==0,
    "unchanged native bag path grants one only");
var expired=Fixture();
Check(CommitMail(expired,deadline)==null && Letters(expired).Length==0 && Durable(expired)==expired,
    "exact Thursday boundary refuses expired compensation");
var replaced=Fixture();
var replacement=Parse(replaced);replacement["exile_entry_id"]=start.AddSeconds(1).UtcTicks;
replaced=Save(replaced,replacement);
Check(CommitMail(replaced,due)==null && Durable(replaced)==replaced && Letters(replaced).Length==0,
    "superseded entry identity cannot mail compensation");
var restored=Fixture(priorWeekly:1,restoreTicket:true);
Check(CharStore.PlanExileRetryMail(restored,due,out _)!=null &&
    Parse(restored)["exile_weekly"]!.GetValue<int>()==2,
    "unchanged exact queue-time weekly count allows original candidate");
var consumed=store.UseSpecialTicket(restored,3,CharStore.ExileDisconnectTicket,due)
    ?? throw new InvalidOperationException("native restore ticket failed");
var filled=Parse(consumed);
filled["inventory"]!.AsArray().Add(new JsonArray(3,8,1));
consumed=Save(consumed,filled);
Check(Parse(consumed)["exile_weekly"]!.GetValue<int>()==1 &&
    Parse(consumed)["exile_entry_id"]!.GetValue<long>()==start.UtcTicks &&
    CharStore.PlanExileRetryMail(consumed,due,out _)==null &&
    CommitMail(consumed,due)==null && Durable(consumed)==consumed && Letters(consumed).Length==0,
    "actual C44 restore retires new mail evidence even when original paid identity persists and bag is full");

var legacy=Fixture(full:false);
var legacyState=Parse(legacy);
legacyState[CharStore.WeeklyRetries]!.AsObject().Single().Value!.AsObject().Remove("paid_weekly");
legacy=Save(legacy,legacyState);
Check(CommitMail(legacy,due)==null && Durable(legacy)==legacy &&
    store.DeliverWeeklyRetry(legacy,due,out _,out uint legacyItem)!=null &&
    legacyItem==CharStore.ExileDisconnectTicket && Tickets(Durable(legacy))==1,
    "old unstamped queue retains existing bag path without enabling new mail fallback");
var legacyFull=Fixture();
var legacyFullState=Parse(legacyFull);
legacyFullState[CharStore.WeeklyRetries]!.AsObject().Single().Value!.AsObject().Remove("paid_weekly");
legacyFull=Save(legacyFull,legacyFullState);
Check(CommitMail(legacyFull,due)==null && Durable(legacyFull)==legacyFull && Letters(legacyFull).Length==0,
    "full bag legacy queue without exact count proof stays pending");

var locked=Fixture();
var locks=Parse(locked);
locks["inventory"]!.AsArray().RemoveAt(0);
locks["inventory_locks"]=new JsonObject{["3"]=true};
locked=Save(locked,locks);
Check(CommitMail(locked,due)==null && Durable(locked)==locked && Letters(locked).Length==0,
    "locked empty slot is not a proven full physical bag");
var other=Fixture(mode:ExileRun.ModeGuide);
var tampered=Parse(other);
var q=tampered[CharStore.WeeklyRetries]!.AsObject().First();
q.Value!["kind"]=11;
other=Save(other,tampered);
Check(CommitMail(other,due)==null && Durable(other)==other && Letters(other).Length==0,
    "unknown/other raid queue cannot award Exile ticket");
var fullInbox=Fixture();
var queueMethod=typeof(GameServer).GetMethod("QueueAuctionMail",BindingFlags.Static|BindingFlags.NonPublic)!;
var writeMailbox=typeof(GameServer).GetMethod("SaveAuctionState",instance)!;
gate.Wait();
try
{
    for(int i=0;i<100;i++)
    {
        var letter=queueMethod.Invoke(null,[state,fullInbox.Id,fullInbox.AccountId,"synthetic","capacity fixture",
            "synthetic",0L,0L,null,null])!;
        letter.GetType().GetProperty("CreatedAt")!.SetValue(letter,due.ToUnixTimeSeconds());
        letter.GetType().GetProperty("ExpiresAt")!.SetValue(letter,deadline.ToUnixTimeSeconds());
    }
    Check(writeMailbox.Invoke(game,[state]) is true,"actual isolated mailbox capacity fixture durable");
}
finally{gate.Release();}
Check(Letters(fullInbox).Length==100 && CommitMail(fullInbox,due)==null &&
    Durable(fullInbox)==fullInbox && Letters(fullInbox).Length==100,
    "full inbox preserves compensation queue and sends no extra letter");
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "actual isolated MySQL storage, no local fallback");
Console.WriteLine($"Exile retry mail MySQL: {checks} assertions passed; actual charged/queued source + transactional mail and roster, no original game client.");
