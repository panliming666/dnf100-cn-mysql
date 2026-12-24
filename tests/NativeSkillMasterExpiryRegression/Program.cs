using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

int checks=0;
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
const int Job=0;
const byte Grow=2;
const int SpSkill=8,TpSkill=161,FreeSkill=18,TpDependent=143;
var sp=SkillBranches.Get(Job,SpSkill,Grow);
var tp=SkillBranches.Get(Job,TpSkill,Grow);
var dependent=SkillBranches.Get(Job,TpDependent,Grow);
Check(sp!=null && !sp.UsesTp && sp.Prereq.Length==0 &&
    SkillCatalog.Cap(sp,20)==3 && SkillCatalog.Cap(sp,25)==6,"native skill8 Lv20 caps 3 and 6");
Check(Enumerable.Range(1,6).All(rank=>SkillCatalog.Cost(sp!,rank)==15),
    "six actual skill8 ranks cost 15 SP each");
Check(!SkillBranches.Initial(Grow,20,Job).Any(x=>x[0]==SpSkill) &&
    SkillBranches.Initial(Grow,20,Job).Any(x=>x[0]==FreeSkill&&x[1]==1),
    "native branch floor for skill18 only, no free skill8 ranks");
Check(tp!=null && tp.UsesTp && tp.Prereq.Length==0 &&
    SkillCatalog.Cap(tp,50)==1 && SkillCatalog.Cap(tp,55)==2 &&
    SkillCatalog.Cap(tp,54)==1 && SkillCatalog.Cap(tp,59)==2 &&
    SkillCatalog.Cost(tp,2)==1,"native skill161 TP cap 1 and 2 at Lv50 and Lv54");
Check(dependent!=null && dependent.UsesTp && dependent.Prereq.SequenceEqual(new[]{SpSkill,1}),
    "native learned skill143 needs actual skill8 rank one");
Check(PremiumContracts.Rules.TryGetValue(43,out var rule)&&rule.Type==27&&rule.Seconds==86400,
    "already recognized type27 contract source, not an unknown item");
Console.WriteLine($"Native skill-master expiry: {checks} pure assertions.");
if(args.Length==0)return;
if(args is not ["--mysql"])throw new InvalidOperationException("Use no argument or --mysql with isolated temporary MySQL.");

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
string connection=Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")??
    throw new InvalidOperationException("Explicit disposable CN100_MYSQL_CONNECTION is required.");
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1" || db.Port!=33360 || db.UserID!="cn100_audit" || string.IsNullOrEmpty(db.Password) ||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$"))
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
string output=Path.GetFullPath(Path.Combine("artifacts","native-skill-master-expiry-mysql",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();
var log=new FileLog(output);
CharStore.InitializeMySql(cfg);
CharStore Reload()=>new(cfg,log,output);
var store=Reload();
Check(store.Backend=="mysql" && store.Counts()==(0,0),"fresh isolated native MySQL world");
const string SpAccount="masterexpiryspqa",TpAccount="masterexpirytpqa";
long Now()=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
// The only direct SQL write is fixture setup of the already-known account
// deadline, never skill ranks, points, or real player state. Advance world CAS
// and reopen the production store so no stale in-memory fixture is granted.
void SeedDeadline(string account,long? deadline)
{
    if(account!=SpAccount && account!=TpAccount)throw new InvalidOperationException("Non-fixture account");
    using var sql=new MySqlConnection(connection);sql.Open();
    using var tx=sql.BeginTransaction();
    string json;long revision;
    using(var cmd=new MySqlCommand("SELECT revision,globals_json FROM cn100_world WHERE singleton=1 FOR UPDATE",sql,tx))
    using(var reader=cmd.ExecuteReader())
    {
        if(!reader.Read())throw new InvalidOperationException("Missing synthetic world");
        revision=reader.GetInt64(0);json=reader.GetString(1);
    }
    var globals=JsonNode.Parse(json)!.AsObject();
    if(globals["PremiumExpirations"] is not JsonObject premiums)
    {
        premiums=new JsonObject();globals["PremiumExpirations"]=premiums;
    }
    if(premiums[account] is not JsonObject entries)
    {
        entries=new JsonObject();premiums[account]=entries;
    }
    if(deadline.HasValue)entries["27"]=deadline.Value;
    else {entries.Remove("27");if(entries.Count==0)premiums.Remove(account);}
    using(var update=new MySqlCommand("UPDATE cn100_world SET revision=revision+1,globals_json=@json WHERE singleton=1 AND revision=@revision",sql,tx))
    {
        update.Parameters.AddWithValue("@json",globals.ToJsonString());
        update.Parameters.AddWithValue("@revision",revision);
        if(update.ExecuteNonQuery()!=1)throw new InvalidOperationException("Synthetic expiry fixture CAS failed");
    }
    tx.Commit();
    store=Reload();
    if(store.PremiumExpirations(account).GetValueOrDefault((byte)27)!=(deadline??0))
        throw new InvalidOperationException("Fixture deadline does not match the production account reader");
}
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
var reconcile=typeof(CharStore).GetMethod("ReconcileGrowthAtSelection",instance)!;
CharRow Selected(CharRow row)=>store.FindCharacter(row.Id)!;
CharRow Reconcile(CharRow row)=>(CharRow)reconcile.Invoke(store,[Selected(row)])!;
int Rank(CharRow r,int id)=>CharStore.GetSkills(r).GetValueOrDefault(id).Level;
CharRow NewRole(string account,string name,int level)
{
    if(!store.CreateAccount(account,"synthetic-skill-master-audit-only"))throw new InvalidOperationException("Synthetic account");
    var row=store.CreateCharacter(account,name,Job,2,Grow) ?? throw new InvalidOperationException("Synthetic character");
    row=store.SetLevel(account,row.Id,level)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    return Reconcile(row);
}
(bool Accepted,CharRow Row) Train(CharRow row,int skill,byte count)
{
    var game=new GameServer(cfg,store,log);
    var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
    var stream=new MemoryStream();
    var session=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Roster=store.ListCharacters(row.AccountId),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,GamePort=10019,Stream=stream};
    if(!online.TryAdd(row.Id,session))throw new InvalidOperationException("Synthetic owner registration");
    try
    {
        byte[] body=new byte[7];body[1]=1;
        BitConverter.GetBytes((ushort)skill).CopyTo(body,2);body[5]=count;
        ((Task)dispatch.Invoke(game,[stream,session,"synthetic-master-expiry",(ushort)29,body,null,null])!).GetAwaiter().GetResult();
        stream.Position=0;
        bool? accepted=null;
        while(stream.Position<stream.Length)
        {
            var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            if(raw[0]==1&&BitConverter.ToUInt16(raw,1)==29)accepted=raw[16]==1;
        }
        return (accepted??throw new InvalidOperationException("Missing original C29 response"),session.Selected!);
    }
    finally{online.TryRemove(row.Id,out _);stream.Dispose();}
}
var row=NewRole(SpAccount,"契约甲",20);
Check(CharStore.GetGrowType(row)==Grow&&row.Level==20&&Rank(row,SpSkill)==0&&Rank(row,FreeSkill)==1,
    "ordinary original job branch and actual free skill");
long initialSpent=CharStore.GetSpSpent(row);
var result=Train(row,SpSkill,3);row=result.Row;
Check(result.Accepted&&Rank(row,SpSkill)==3&&CharStore.GetSpSpent(row)==initialSpent+45&&Reload().FindCharacter(row.Id)==row,
    "actual C29 buys three ordinary paid ranks for 45SP");
long rev=Revision();
result=Train(row,SpSkill,1);
Check(!result.Accepted&&Reload().FindCharacter(row.Id)==row&&Revision()==rev,
    "ordinary fourth rank rejected without durable writes");
long active=Now()+86400;SeedDeadline(SpAccount,active);row=Selected(row);
result=Train(row,SpSkill,3);row=result.Row;
Check(result.Accepted&&Rank(row,SpSkill)==6&&CharStore.GetSpSpent(row)==initialSpent+90&&Reload().FindCharacter(row.Id)==row,
    "actual active known type27 permits three additional paid ranks");
rev=Revision();var activeRow=Reconcile(row);
Check(activeRow==row&&Revision()==rev,"active contract selection does not refund ranks or write");
SeedDeadline(SpAccount,null);row=Selected(row);rev=Revision();
Check(Reconcile(row)==row&&Revision()==rev,"legacy over-cap rank with no contract record is not automatically refunded");
// Re-establish an explicit actual deadline near the trusted wall clock. Wait
// for that second, not for a client timestamp or fabricated production clock.
long deadline=Now()+3;SeedDeadline(SpAccount,deadline);row=Selected(row);
while(Now()<deadline)Thread.Sleep(5);
Check(Now()==deadline,"selection initiated in the exact native expiry UTC second");
rev=Revision();var expired=Reconcile(row);
Check(Rank(expired,SpSkill)==3&&CharStore.GetSpSpent(expired)==initialSpent+45&&
    CharStore.AvailableSp(expired)==CharStore.AvailableSp(row)+45&&Rank(expired,FreeSkill)==1,
    "expired selection returns exactly three extra ranks and 45SP and preserves free rank");
Check(Revision()==rev+1&&Reload().FindCharacter(row.Id)==expired&&
    Reload().PremiumExpirations(SpAccount).GetValueOrDefault((byte)27)==deadline,
    "one actual durable character commit preserves account deadline");
rev=Revision();store=Reload();
Check(Reconcile(expired)==expired&&Revision()==rev,"repeated expired selection cannot refund a second time");

// Lv54 uses the same cap pair as Lv50 and has ordinary earned TP available;
// this exercises the existing TP ledger without granting synthetic bonus TP.
var tr=NewRole(TpAccount,"契约乙",54);
Check(tr.Level==54&&Rank(tr,TpSkill)==0&&Rank(tr,TpDependent)==0&&CharStore.AvailableTp(tr)>=4,
    "actual Lv54 role has naturally earned TP, no extra grant");
rev=Revision();result=Train(tr,TpDependent,1);
Check(!result.Accepted&&Reload().FindCharacter(tr.Id)==tr&&Revision()==rev,"actual native TP prerequisite is enforced");
result=Train(tr,SpSkill,1);tr=result.Row;
Check(result.Accepted&&Rank(tr,SpSkill)==1,"ordinary actual prerequisite rank learned");
result=Train(tr,TpDependent,1);tr=result.Row;
Check(result.Accepted&&Rank(tr,TpDependent)==1,"actual dependent learns with its valid prerequisite");
SeedDeadline(TpAccount,Now()+86400);tr=Selected(tr);
result=Train(tr,TpSkill,2);tr=result.Row;
Check(result.Accepted&&Rank(tr,TpSkill)==2,"actual contract permits two native TP ranks");
int beforeTp=CharStore.AvailableTp(tr);long beforeSp=CharStore.GetSpSpent(tr);
SeedDeadline(TpAccount,Now()-1);tr=Selected(tr);rev=Revision();
var returned=Reconcile(tr);
Check(Rank(returned,TpSkill)==1&&CharStore.AvailableTp(returned)==beforeTp+1&&
    CharStore.GetSpSpent(returned)==beforeSp&&Rank(returned,SpSkill)==1&&Rank(returned,TpDependent)==1&&
    Rank(returned,FreeSkill)==1,"actual past deadline returns one TP but preserves SP, prerequisites and free floor");
Check(Reload().FindCharacter(tr.Id)==returned&&Revision()==rev+1,"TP return commits exactly once in real MySQL");
store=Reload();rev=Revision();
Check(Reconcile(returned)==returned&&Revision()==rev,"reopened TP selection is idempotent");
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "real MySQL-only world validates");
Console.WriteLine($"Native skill-master expiry pure + actual MySQL: {checks} assertions passed (no listener or original client).");
