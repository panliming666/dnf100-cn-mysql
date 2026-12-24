using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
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
const int Job=8,Level=65,Parent=7,Child=217;
const byte Branch=2,Grow=0x12;
var profile=AwakeningProfiles.Get(Job,Branch,1);
var floor=SkillBranches.Initial(Grow,Level,Job);
var parent=SkillBranches.Get(Job,Parent,Grow);
var child=SkillBranches.Get(Job,Child,Grow);
Check(profile!=null&&profile.MinLevel==50&&profile.Skills.Any(x=>x[0]==48)&&
    profile.Skills.Any(x=>x[0]==50),"actual native first-awakening profile, not a fabricated career");
Check(parent!=null&&!parent.UsesTp&&parent.Prereq.Length==0&&
    SkillCatalog.Cap(parent,Level)==9&&SkillCatalog.Cap(parent,Level+5)==10&&
    Enumerable.Range(1,10).All(x=>SkillCatalog.Cost(parent,x)==30),
    "original skill7 ordinary cap9 / contract cap10 and 30SP per rank");
Check(child!=null&&child.UsesTp&&child.Prereq.SequenceEqual(new[]{Parent,10})&&
    SkillCatalog.Cap(child,Level)==3&&Enumerable.Range(1,3).All(x=>SkillCatalog.Cost(child,x)==2),
    "original skill217 needs skill7 rank10; own normal cap3 and 2TP per rank");
Check(!floor.Any(x=>x[0]==Parent||x[0]==Child)&&floor.Any(x=>x[0]==48&&x[1]==1)&&floor.Any(x=>x[0]==50&&x[1]==1),
    "real learned prerequisite/dependent are paid ranks, preserve free profile floor48/50");
Console.WriteLine($"Native skill-master dependent expiry: {checks} pure assertions.");
if(args.Length==0)return;
if(args is not ["--mysql"])throw new InvalidOperationException("Use no argument or --mysql with a dedicated isolated temporary MySQL.");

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
string output=Path.GetFullPath(Path.Combine("artifacts","native-skill-master-cascade-mysql",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();var log=new FileLog(output);
CharStore.InitializeMySql(cfg);
CharStore Reload()=>new(cfg,log,output);
var store=Reload();
Check(store.Backend=="mysql" && store.Counts()==(0,0),"fresh isolated native MySQL world");
const string account="mastercascadeqa";
long Now()=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
// As in NativeSkillMasterExpiryRegression, only seed the existing account
// deadline in the dedicated new fixture DB. Do not insert any paid ranks,
// SP or TP, and reload production after advancing the world revision.
void SeedDeadline(long deadline)
{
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
    entries["27"]=deadline;
    using(var update=new MySqlCommand("UPDATE cn100_world SET revision=revision+1,globals_json=@json WHERE singleton=1 AND revision=@revision",sql,tx))
    {
        update.Parameters.AddWithValue("@json",globals.ToJsonString());
        update.Parameters.AddWithValue("@revision",revision);
        if(update.ExecuteNonQuery()!=1)throw new InvalidOperationException("Synthetic expiry fixture CAS failed");
    }
    tx.Commit();store=Reload();
    if(store.PremiumExpirations(account).GetValueOrDefault((byte)27)!=deadline)
        throw new InvalidOperationException("Fixture deadline does not match the production account reader");
}
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
var reconcile=typeof(CharStore).GetMethod("ReconcileGrowthAtSelection",instance)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
CharRow Selected(CharRow row)=>store.FindCharacter(row.Id)!;
CharRow Reconcile(CharRow row)=>(CharRow)reconcile.Invoke(store,[Selected(row)])!;
int Rank(CharRow row,int id)=>CharStore.GetSkills(row).GetValueOrDefault(id).Level;
(bool Accepted,CharRow Row) Train(CharRow row,int skill,byte count,bool refund=false)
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
        BitConverter.GetBytes((ushort)skill).CopyTo(body,2);body[4]=(byte)(refund?1:0);body[5]=count;
        ((Task)dispatch.Invoke(game,[stream,session,"synthetic-master-cascade",(ushort)29,body,null,null])!).GetAwaiter().GetResult();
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
JsonObject Unrelated(CharRow row)
{
    var state=JsonNode.Parse(row.StateJson)!.AsObject();
    state.Remove("skills");state.Remove("sp_spent");return state;
}
Check(store.CreateAccount(account,"synthetic-master-cascade-only"),"synthetic account");
var row=store.CreateCharacter(account,"契约丙",Job,0,Branch) ??
    throw new InvalidOperationException("Synthetic role creation failed");
row=store.SetLevel(account,row.Id,Level)!;
row=store.SetTutorialFinished(account,row.Id)!;
// Match the existing SkillRankCatalogAuditCases pre-initialized profile
// fixture. This is a freshly created synthetic starting snapshot, not a
// player career-change command, awakening ticket, or a gameplay reward.
// Only native free floors are present; all paid ranks below use real C29.
var initial=JsonNode.Parse(row.StateJson)!.AsObject();
initial["grow_type"]=Grow;initial["skills"]=JsonSerializer.SerializeToNode(floor);initial["sp_spent"]=0;
row=(CharRow?)commit.Invoke(store,[row,initial.ToJsonString()]) ??
    throw new InvalidOperationException("Native initialized profile fixture failed");
row=Reconcile(row);
Check(row.Job==Job&&row.Level==Level&&CharStore.GetGrowType(row)==Grow&&
    Rank(row,Parent)==0&&Rank(row,Child)==0&&CharStore.GetSpSpent(row)==0&&CharStore.AvailableTp(row)>=6&&
    floor.All(x=>Rank(row,x[0])==x[1]),"actual pre-initialized original profile, free floors and ordinary earned TP");
var free=CharStore.GetSkills(row);
var result=Train(row,Parent,9);row=result.Row;
Check(result.Accepted&&Rank(row,Parent)==9&&CharStore.GetSpSpent(row)==270&&Reload().FindCharacter(row.Id)==row,
    "actual native C29 buys nine ordinary parent ranks for 270SP");
long rev=Revision();var rejected=Train(row,Child,3);
Check(!rejected.Accepted&&Reload().FindCharacter(row.Id)==row&&Revision()==rev,
    "dependent rank3 within normal cap still rejects missing parent rank10");
SeedDeadline(Now()+86400);row=Selected(row);
result=Train(row,Parent,1);row=result.Row;
Check(result.Accepted&&Rank(row,Parent)==10&&CharStore.GetSpSpent(row)==300&&Reload().FindCharacter(row.Id)==row,
    "active real type27 permits final prerequisite rank for 30SP");
int availableTp=CharStore.AvailableTp(row);
result=Train(row,Child,3);row=result.Row;
Check(result.Accepted&&Rank(row,Child)==3&&CharStore.AvailableTp(row)==availableTp-6&&
    CharStore.GetSpSpent(row)==300&&Reload().FindCharacter(row.Id)==row,
    "C29 learns all three actual dependent ranks for 6TP; SP unchanged");
rev=Revision();rejected=Train(row,Parent,1,true);
Check(!rejected.Accepted&&Reload().FindCharacter(row.Id)==row&&Revision()==rev,
    "ordinary refund cannot invalidate actually learned dependent");
rev=Revision();Check(Reconcile(row)==row&&Revision()==rev,"active contract selection preserves paid parent and child");
var before=CharStore.GetSkills(row);int spentTp=CharStore.AvailableTp(row);
long expiry=Now()-1;SeedDeadline(expiry);row=Selected(row);rev=Revision();
var after=Reconcile(row);
Check(Rank(after,Parent)==9&&CharStore.GetSpSpent(after)==270&&CharStore.AvailableSp(after)==CharStore.AvailableSp(row)+30,
    "actual expired selection returns one paid parent rank and exactly 30SP");
Check(!CharStore.GetSkills(after).ContainsKey(Child)&&CharStore.AvailableTp(after)==spentTp+6,
    "dependent's own rank was within ordinary cap, but lost prerequisite removes all ranks and returns 6TP");
Check(CharStore.GetSkills(after)[Parent].Slot==before[Parent].Slot&&
    free.All(x=>CharStore.GetSkills(after).TryGetValue(x.Key,out var actual)&&actual==x.Value)&&
    JsonNode.DeepEquals(Unrelated(row),Unrelated(after)),
    "all native free ranks, slots and unrelated character fields unchanged");
Check(Revision()==rev+1&&Reload().FindCharacter(row.Id)==after&&
    Reload().PremiumExpirations(account).GetValueOrDefault((byte)27)==expiry,
    "actual SP and TP cascade persisted together once, retains original account deadline");
store=Reload();rev=Revision();
Check(Reconcile(after)==after&&Revision()==rev,"repeated selection after reopening cannot refund either points twice");
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "real MySQL-only world validates");
Console.WriteLine($"Native skill-master dependent expiry pure + actual MySQL: {checks} assertions passed (no listener or original client).");
