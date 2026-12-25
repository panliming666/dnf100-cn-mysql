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
string output=Path.GetFullPath(Path.Combine("artifacts","native-high-level-exp-audit",db.Database));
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

const string account="nativehighxpqa";
const ulong threshold86=821159015UL,threshold90=1732686583UL,threshold95=3320457250UL,threshold100=5317313722UL;
var thresholds=new[]{(86,threshold86),(90,threshold90),(95,threshold95),(100,threshold100)};
var sp=new Dictionary<int,long>{{1,0},{85,10770},{86,11010},{89,11730},{90,11970},
    {94,13050},{95,13320},{99,14400},{100,14670}};
Check(thresholds.All(x=>CharStore.TotalExpForLevel(x.Item1)==x.Item2 &&
    CharStore.LevelForTotalExp(x.Item2-1)==x.Item1-1 &&
    CharStore.LevelForTotalExp(x.Item2)==x.Item1) &&
    sp.All(x=>CharStore.TotalSpForLevel(x.Key)==x.Value),
    "exact native XP and SP threshold table for levels 86/90/95/100");

// initial-job-skills.json (ed772037) has only required-Lv1 grants for
// native jobs 9 and 10 raw branch 0. all-job-skills.json (88fc139f)
// supplies the active flag, and SkillCatalog.AllocateSlot assigns 0..13
// or 102..254. Awakening profiles for these jobs are stage 1/2/3 only.
// These exact rows therefore retain rank and allocated slot during AddExp.
int[][] expected9=JsonSerializer.Deserialize<int[][]>("[[5,1,8],[8,1,9],[33,1,107],[46,1,7],[108,1,10],[118,1,0],[119,1,1],[120,1,2],[121,1,3],[122,1,4],[123,1,5],[169,1,6],[170,1,106],[172,1,102],[173,1,103],[174,1,108],[187,1,104],[190,1,11],[196,1,105],[197,1,109],[501,1,111],[511,1,110]]")!;
int[][] expected10=JsonSerializer.Deserialize<int[][]>("[[91,1,108],[131,1,106],[133,1,107],[169,1,0],[174,1,102],[190,1,2],[196,1,104],[250,1,1],[501,1,103],[511,1,105]]")!;
string SkillRows(IEnumerable<int[]> rows)=>JsonSerializer.Serialize(rows.OrderBy(x=>x[0]).ToArray());
bool SameRows(IEnumerable<int[]> actual,int[][] expected)=>SkillRows(actual)==SkillRows(expected);
Check(SkillBranches.HasBranch(9,0) && SkillBranches.HasBranch(10,0) &&
    SameRows(SkillBranches.Initial(0,1,9),expected9) && SameRows(SkillBranches.Initial(0,100,9),expected9) &&
    SameRows(SkillBranches.Initial(0,1,10),expected10) &&
    !AwakeningProfiles.SkillFloors(9,0).Any() && !AwakeningProfiles.SkillFloors(10,0).Any() &&
    expected9.All(row=>SkillBranches.Get(9,row[0],0) is {UsesTp:false}) &&
    expected10.All(row=>SkillBranches.Get(10,row[0],0) is {UsesTp:false}),
    "same-version raw career-zero skills preserve exact free-floor ranks and hotbar/list slots");

long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
string GlobalSnapshot()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT globals_json FROM cn100_world WHERE singleton=1",sql);
    return (string)cmd.ExecuteScalar()!;
}
string AccountSnapshot()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT snapshot_json FROM cn100_accounts WHERE account_id=@account",sql);
    cmd.Parameters.AddWithValue("account",account);
    return (string)cmd.ExecuteScalar()!;
}
string RoleSnapshot(int id)
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT snapshot_json FROM cn100_characters WHERE character_id=@id",sql);
    cmd.Parameters.AddWithValue("id",id);
    return (string)cmd.ExecuteScalar()!;
}
CharRow RawRole(int id)=>JsonSerializer.Deserialize<CharRow>(RoleSnapshot(id))!;
CharRow Durable(int id)=>new CharStore(cfg,log,output).FindCharacter(id)!;
ulong RawExp(CharRow row)=>JsonNode.Parse(row.StateJson)!["exp"]!.GetValue<ulong>();
int RawLevel(CharRow row)=>JsonNode.Parse(row.StateJson)!["level"]!.GetValue<int>();
int[][] RawSkills(CharRow row)=>JsonNode.Parse(row.StateJson)!["skills"]!.Deserialize<int[][]>()!;
JsonObject StableState(CharRow row)
{
    var root=JsonNode.Parse(row.StateJson)!.AsObject();
    root.Remove("exp");root.Remove("level");root.Remove("skills");
    return root;
}
bool OriginalRole(CharRow row,int level,ulong exp,int[][] expected)
{
    int[][] rawSkills=RawSkills(row);
    int[][] projection=CharStore.GetSkills(row).Select(x=>new[]{x.Key,x.Value.Level,x.Value.Slot}).ToArray();
    return row.Level==level && RawLevel(row)==level && RawExp(row)==exp && CharStore.GetExp(row)==exp &&
        JsonNode.Parse(row.StateJson)!["grow_type"]!.GetValue<byte>()==0 &&
        CharStore.GetGrowType(row)==0 && rawSkills.All(x=>x.Length==3) &&
        rawSkills.Select(x=>x[0]).Distinct().Count()==rawSkills.Length &&
        SameRows(rawSkills,expected) && SameRows(projection,expected) &&
        JsonNode.Parse(row.StateJson)!["sp_spent"]!.GetValue<long>()==0 &&
        CharStore.GetSpSpent(row)==0 && CharStore.AvailableSp(row)==sp[level] &&
        CharStore.AvailableTp(row)==Math.Max(0,level-49) &&
        ExpertJobs.State(row)==null && ExpertJobs.Current(row)==0;
}

Check(Revision()==0 && store.CreateAccount(account,"synthetic-high-exp-oracle-only") && Revision()==1,
    "fresh synthetic account created through original production storage");
var subject=store.CreateCharacter(account,"高经审一",9,0,0) ?? throw new InvalidOperationException("native job9 fresh creation");
var control=store.CreateCharacter(account,"高经审二",10,1,0) ?? throw new InvalidOperationException("native job10 control creation");
var sibling=store.CreateCharacter(account,"高经审三",9,2,0) ?? throw new InvalidOperationException("native job9 cap sibling creation");
Check(store.Counts()==(1,3) && Revision()==4 &&
    new[]{subject,control,sibling}.All(r=>r==Durable(r.Id) && r==RawRole(r.Id)) &&
    OriginalRole(subject,1,0,expected9) && OriginalRole(control,1,0,expected10) && OriginalRole(sibling,1,0,expected9) &&
    new[]{subject,control,sibling}.All(r=>CharStore.GetGold(r)==0 && CharStore.GetCera(r)==0 &&
        CharStore.GetInventory(r).Count==0 && CharStore.GetAcceptedQuests(r).Count==0 &&
        CharStore.GetCompletedQuests(r).Count==0 && !CharStore.IsTutorialFinished(r)),
    "three fresh original roles start at actual raw Lv1/XP0 with independent wallets, skills, equipment and empty bag/quests");

string accountOriginal=AccountSnapshot(),globalsOriginal=GlobalSnapshot();
var lastRows=new Dictionary<int,CharRow>{{subject.Id,subject},{control.Id,control},{sibling.Id,sibling}};
var allRoles=lastRows.Keys.ToArray();
var rawRows=allRoles.ToDictionary(id=>id,RoleSnapshot);
ulong current=0;
void Award(CharRow initial,ulong amount,int expectedLevel,ulong expectedExp,string label)
{
    int id=initial.Id;
    var before=lastRows[id];long revision=Revision();string rawBefore=rawRows[id];
    if(before!=Durable(id)||before!=RawRole(id))throw new InvalidOperationException("prior durable role differs");
    // The single actual production XP award; no SetLevel, GM edits, raw
    // state writes, quest completion or artificial pre-levelled characters.
    var result=store.AddExp(account,id,amount);
    var after=Durable(id);var raw=RawRole(id);string now=RoleSnapshot(id);long nextRevision=Revision();
    bool changed=expectedLevel!=before.Level||expectedExp!=RawExp(before);
    bool peers=allRoles.Where(other=>other!=id).All(other=>
        RoleSnapshot(other)==rawRows[other] && RawRole(other)==lastRows[other] &&
        Durable(other)==lastRows[other] && store.FindCharacter(other)==lastRows[other]);
    bool stable=JsonNode.DeepEquals(StableState(initial),StableState(after));
    bool actual=OriginalRole(after,expectedLevel,expectedExp,expected9);
    Console.WriteLine($"OBS original AddExp label={label} id={id} amount={amount} result={result.Level}/{result.TotalExp} raw={raw.Level}/{RawExp(raw)} rawStateLevel={RawLevel(raw)} world={revision}->{nextRevision} spSpent={CharStore.GetSpSpent(after)} SP={CharStore.AvailableSp(after)} TP={CharStore.AvailableTp(after)} expert={ExpertJobs.Current(after)} grow={CharStore.GetGrowType(after)} peersSame={peers} stable={stable} skills={SkillRows(RawSkills(raw))}");
    Check(result==(expectedLevel,expectedExp) && after==raw && store.FindCharacter(id)==after &&
        actual && stable && peers && AccountSnapshot()==accountOriginal && GlobalSnapshot()==globalsOriginal &&
        (changed?now!=rawBefore:now==rawBefore && after==before) &&
        nextRevision==revision+(changed?1:0),label);
    lastRows[id]=after;rawRows[id]=now;
}
foreach(var (level,threshold) in thresholds)
{
    Award(subject,threshold-1-current,level-1,threshold-1,$"native Lv{level} boundary minus one EXP");
    Award(subject,1,level,threshold,$"native Lv{level} boundary exact transition");
    if(level<100)
    {
        Award(subject,1,level,threshold+1,$"native Lv{level} still advances original 100-level XP curve");
        current=threshold+1;
    }
    else
    {
        Award(subject,1,100,threshold,"already Lv100 accepts no additional EXP or durable mutation");
        current=threshold;
    }
}
Award(sibling,threshold100-1,99,threshold100-1,"independent Lv100 cap sibling reaches exact preceding XP");
Award(sibling,2,100,threshold100+1,"original Lv100 crossing preserves one excess EXP");
Award(sibling,1,100,threshold100+1,"already-over-cap native Lv100 retains excess without a new write");

Check(OriginalRole(Durable(subject.Id),100,threshold100,expected9) &&
    OriginalRole(Durable(sibling.Id),100,threshold100+1,expected9) &&
    Durable(control.Id)==control && RawRole(control.Id)==control &&
    store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "final exact-cap, excess-cap and untouched opposite-job control persist in dedicated MySQL");
Console.WriteLine($"Native high level EXP MySQL: {checks} assertions passed (actual fresh CreateCharacter/AddExp; raw snapshot + world revision, no real accounts or client gameplay).");
