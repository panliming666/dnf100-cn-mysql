using System.Reflection;
using System.Text;
using System.Text.Json;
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
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var assembly=Assembly.GetExecutingAssembly();
using var gearInput=assembly.GetManifestResourceStream("CreationAudit.gear.tsv") ??
    throw new InvalidOperationException("Missing original creation equipment table");
using var gearReader=new StreamReader(gearInput,Encoding.UTF8,true);
var header=gearReader.ReadLine();
Check(header!=null&&header.Split('\t').Length==8&&header.Contains("初始耐久"),
    "tracked original CN100 creation-kit TSV is the fixture source");
var gearTable=new Dictionary<(int Job,int Branch),Dictionary<int,uint>>();
int gearRows=0;
while(gearReader.ReadLine() is {} line)
{
    if(string.IsNullOrWhiteSpace(line))continue;
    string[] fields=line.Split('\t');
    if(fields.Length!=8||!int.TryParse(fields[0],out int job)||!int.TryParse(fields[1],out int branch)||
        !int.TryParse(fields[4],out int slot)||!uint.TryParse(fields[5],out uint item)||
        !int.TryParse(fields[6],out int durability)||durability<=0||
        !new Dictionary<string,int>{{"weapon",11},{"shoulder",12},{"coat",13},{"waist",14},{"pants",15},{"shoes",16}}
            .TryGetValue(fields[3],out int expectedSlot)||slot!=expectedSlot)
        throw new InvalidOperationException("Invalid original creation-kit row");
    if(!gearTable.TryGetValue((job,branch),out var items))gearTable[(job,branch)]=items=new();
    if(!items.TryAdd(slot,item))throw new InvalidOperationException("Duplicate original creation-kit slot");
    gearRows++;
}
Check(gearRows==378&&gearTable.Count==63&&gearTable.Values.All(x=>x.Keys.Order().SequenceEqual(Enumerable.Range(11,6))),
    "independent native six-piece table has 63 profiles and 378 rows, correct waist14 and pants15");
using var skillsInput=assembly.GetManifestResourceStream("CreationAudit.initial-skills.json")??
    throw new InvalidOperationException("Missing original initial-job-skills resource");
var initial=JsonSerializer.Deserialize<Dictionary<int,Dictionary<int,int[][]>>>(skillsInput)!;
int[] branchCounts=[6,5,6,6,5,5,5,5,6,1,1,6,5,5,5,5];
var profiles=branchCounts.SelectMany((count,job)=>Enumerable.Range(0,count).Select(branch=>(Job:job,Branch:branch))).ToArray();
Check(profiles.Length==77&&Enumerable.Range(0,16).All(job=>Enumerable.Range(0,6).All(branch=>
    SkillBranches.HasBranch(job,branch)==profiles.Contains((job,branch))))&&
    gearTable.Keys.All(p=>profiles.Contains(p))&&profiles.Where(p=>!gearTable.ContainsKey(p)).All(p=>p.Branch==0&&p.Job is not (9 or 10)),
    "actual native branch qualification matches 77 canonical profiles, only 14 base-career legacy kits");
Check(CharStore.NormalizeCareer(9,1)==0&&CharStore.NormalizeCareer(10,1)==0&&
    !SkillBranches.HasBranch(9,1)&&!SkillBranches.HasBranch(10,1),
    "raw single-career aliases normalize to their canonical branch zero, not extra careers");
uint[] baseWeapons=[101030782,102040571,104010559,106020596,108000525,104010559,109000493,102040571,
    106020596,101030782,106040493,101030782,101030782,114000248,108000525,116000011];
Dictionary<int,uint> ExpectedGear(int job,int branch)=>gearTable.TryGetValue((job,branch),out var exact)?exact:
    new(){{11,baseWeapons[job]},{12,14400},{13,10400},{14,16400},{15,12400},{16,18400}};
Dictionary<int,int> ExpectedSkills(int job,int branch)
{
    var common=initial[job][0];
    var extra=branch==0?Array.Empty<int[]>():initial[job][branch];
    var cancelled=extra.Where(x=>x.Length==3&&x[1]==0&&x[2]<=1).Select(x=>x[0]).ToHashSet();
    return common.Where(x=>!cancelled.Contains(x[0])).Concat(extra)
        .Where(x=>x.Length==3&&x[0]>0&&x[1]>0&&x[2]<=1&&SkillBranches.Get(job,x[0],(byte)branch)!=null)
        .GroupBy(x=>x[0]).ToDictionary(x=>x.Key,x=>x.Max(y=>y[1]));
}
bool ExactGear(CharRow row,int branch)
{
    var expected=ExpectedGear(row.Job,branch);
    var actual=CharStore.GetEquipment(row);
    return actual.Count==6&&actual.Select(x=>x.EquipSlot).Distinct().Count()==6&&
        actual.All(x=>expected.TryGetValue(x.EquipSlot,out var item)&&item==x.ItemId&&
            CharStore.WornSlotForEquipment(x.ItemId)==x.EquipSlot&&
            (EquipmentMetadata.WornSlot(x.ItemId)<0||EquipmentMetadata.WornSlot(x.ItemId)==x.EquipSlot));
}
bool ExactSkills(CharRow row,int branch)
{
    var expected=ExpectedSkills(row.Job,branch);var actual=CharStore.GetSkills(row);
    using var doc=JsonDocument.Parse(row.StateJson);
    var raw=doc.RootElement.GetProperty("skills");
    return expected.Count>0&&actual.Count==expected.Count&&actual.Values.Select(x=>x.Slot).Distinct().Count()==actual.Count&&
        raw.ValueKind==JsonValueKind.Array&&raw.GetArrayLength()==actual.Count&&
        raw.EnumerateArray().All(x=>x.ValueKind==JsonValueKind.Array&&x.GetArrayLength()==3)&&
        actual.All(x=>expected.TryGetValue(x.Key,out int rank)&&rank==x.Value.Level)&&CharStore.GetSpSpent(row)==0;
}
bool InitialFacts(CharRow row,int branch)
{
    using var doc=JsonDocument.Parse(row.StateJson);var q=doc.RootElement;
    return row.Level==1&&CharStore.GetGrowType(row)==branch&&q.GetProperty("job").GetInt32()==row.Job&&
        q.GetProperty("grow_type").GetInt32()==branch&&q.GetProperty("level").GetInt32()==1&&
        q.GetProperty("exp").GetUInt64()==0&&CharStore.GetExp(row)==0&&q.GetProperty("fatigue").GetInt32()==156&&
        q.GetProperty("gold").GetInt64()==0&&q.GetProperty("cera").GetInt64()==0&&
        !q.GetProperty("tutorial_finished").GetBoolean()&&
        new[]{"accepted_quests","completed_quests","inventory","avatar_inventory"}.All(key=>
            q.GetProperty(key).ValueKind==JsonValueKind.Array&&q.GetProperty(key).GetArrayLength()==0)&&
        q.GetProperty("inventory_expansion_stage").GetInt32()==0&&q.GetProperty("personal_cargo_expansion_stage").GetInt32()==0&&
        q.GetProperty("town_id").GetInt32()==38&&q.GetProperty("area_id").GetInt32()==0&&
        q.GetProperty("pos_x").GetInt32()==1677&&q.GetProperty("pos_y").GetInt32()==222&&q.GetProperty("created").GetInt64()>0;
}
// The fixed actual table is independent of NewState's current gear switch.
// Check all 77 profiles as source-only projections before touching a database.
var pureFailures=new List<string>();
foreach(var p in profiles)
{
    var row=new CharRow(1,"synthetic_creation",0,"建角审",1,p.Job,CharStore.NewState(p.Job,growType:(byte)p.Branch));
    if(!InitialFacts(row,p.Branch))pureFailures.Add($"facts {p.Job}/{p.Branch}");
    if(!ExactGear(row,p.Branch))pureFailures.Add($"gear {p.Job}/{p.Branch}");
    if(!ExactSkills(row,p.Branch))pureFailures.Add($"skills {p.Job}/{p.Branch}");
}
Check(pureFailures.Count==0,"all 77 Lv1 NewState states match original initial facts / actual template slots / source skill grants"+
    (pureFailures.Count==0?"":": "+string.Join(",",pureFailures)));
Console.WriteLine($"Native creation source baseline: {checks} pure assertions over 77 profiles.");
if(args.Length==0)return;
if(args is not ["--mysql"])throw new InvalidOperationException("Use no argument or --mysql with isolated temporary MySQL.");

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
string output=Path.GetFullPath(Path.Combine("artifacts","native-character-creation-mysql",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();var log=new FileLog(output);CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
CharStore Reload()=>new(cfg,log,output);
Check(store.Backend=="mysql"&&store.Counts()==(0,0)&&cfg.RosterSlots>=6,
    "fresh isolated native MySQL world with normal roster capacity");
var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
var encoding=Encoding.GetEncoding(54936);
byte[] Request(byte job,string name,byte rawBranch,bool extended)
{
    byte[] text=encoding.GetBytes(name);
    int prefix=extended?8:4;
    var body=new byte[5+text.Length+prefix+4];
    body[0]=job;BitConverter.GetBytes((uint)text.Length).CopyTo(body,1);text.CopyTo(body,5);
    int options=5+text.Length;body[options+prefix-2]=255;body[options+prefix]=rawBranch;
    return body;
}
(byte Class,ushort Op,byte[] Body)[] Send(GameSession s,byte[] body)
{
    var memory=(MemoryStream)s.Stream!;
    memory.SetLength(0);memory.Position=0;
    ((Task)dispatch.Invoke(game,[memory,s,"synthetic-native-create",(ushort)5,body])!).GetAwaiter().GetResult();
    memory.Position=0;
    var frames=new List<(byte Class,ushort Op,byte[] Body)>();
    while(memory.Position<memory.Length)
    {
        var raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
var ids=new HashSet<int>();
var accounts=new List<string>();
int total=0;
void Valid(GameSession s,int job,int branch,byte rawBranch,string name,bool extended)
{
    var before=store.ListCharacters(s.Account!);
    var response=Send(s,Request((byte)job,name,rawBranch,extended));
    var roster=Reload().ListCharacters(s.Account!);
    var ack=response.SingleOrDefault(x=>x.Class==1&&x.Op==5).Body;
    int index=before.Count;
    string label=$"profile {job}/{branch} raw{rawBranch}";
    Check(ack!=null&&ack.Length>=7&&ack[0]==1&&BitConverter.ToUInt16(ack,1)==index&&
        BitConverter.ToUInt32(ack,3)==(uint)(ack.Length-7)&&encoding.GetString(ack,7,ack.Length-7)==name&&
        roster.Count==before.Count+1&&s.Roster.SequenceEqual(roster)&&
        response.Any(x=>x.Class==0&&x.Op==2&&x.Body.SequenceEqual(Packets.Roster(roster,cfg.RosterSlots))),
        label+" actual C5 ACK name/index and original N2 durable roster");
    var row=roster[index];
    Check(row.AccountId==s.Account&&row.Job==job&&row.Name==name&&row.Slot==index&&
        row.Id>=1&&row.Id<=ushort.MaxValue&&ids.Add(row.Id)&&s.Selected==null&&row.Level==1&&
        roster.Take(index).SequenceEqual(before)&&roster.Select(x=>x.Slot).Distinct().Count()==roster.Count,
        label+" unique role identity and slot, other roles unchanged and no automatic selection");
    Check(InitialFacts(row,branch)&&ExactSkills(row,branch)&&ExactGear(row,branch),
        label+" persisted exact Lv1/EXP0/156 fatigue/empty task state/native skills/six proper slots");
    total++;
}
void Deny(GameSession s,byte[] body,string label)
{
    var before=Reload().ListCharacters(s.Account!);
    var response=Send(s,body);
    var denied=response.SingleOrDefault(x=>x.Class==1&&x.Op==5).Body;
    Check(denied!=null&&denied.Length>0&&denied[0]==0&&Reload().ListCharacters(s.Account!).SequenceEqual(before)&&
        store.ListCharacters(s.Account!).SequenceEqual(before),label+" rejected with unchanged roster");
}
foreach(int job in Enumerable.Range(0,16))
{
    string account="createqa"+job.ToString("x2");accounts.Add(account);
    if(!store.CreateAccount(account,"synthetic-character-creation-only"))throw new InvalidOperationException("Synthetic account creation");
    using var memory=new MemoryStream();
    var session=new GameSession{Authed=true,Account=account,Roster=store.ListCharacters(account),Stream=memory,
        Phase="Roster",GamePort=10019};
    foreach(var p in profiles.Where(x=>x.Job==job))
    {
        string name="建角J"+job.ToString("X2")+p.Branch;
        Valid(session,job,p.Branch,(byte)p.Branch,name,(job+p.Branch)%2==1);
    }
    if(job is 9 or 10)Valid(session,job,0,1,"建角A"+job.ToString("X2"),true);
    if(job==0)
    {
        Deny(session,Request(0,"建角J000",0,false),"exact same-account duplicate name");
        Deny(session,Request(16,"建角坏职业",0,false),"unsupported job16");
        var invalid=Request(0,"建角坏选项",0,false);invalid[^8]=1;
        Deny(session,invalid,"unsupported nonzero reserved option");
    }
    if(job==4)Deny(session,Request(4,"建角坏分支",5,true),"stray unavailable branch5");
    if(job==15)Deny(session,Request(15,"建角j000",0,true),"case-insensitive cross-account duplicate name");
}
var final=Reload();
Check(total==79&&ids.Count==79&&final.Counts()==(16,79)&&
    accounts.SelectMany(final.ListCharacters).Select(x=>x.Id).ToHashSet().SetEquals(ids),
    "all 77 canonical native profiles and 2 raw aliases, 79 distinct persisted role IDs across 16 isolated accounts");
Check(accounts.All(account=>final.ListCharacters(account).Select(r=>r.Slot).Distinct().Count()==final.ListCharacters(account).Count)&&
    final.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "all account-local slots unique after reopening; real MySQL-only world validates");
Console.WriteLine($"Native character creation source + real C5/MySQL: {checks} assertions passed across 77 profiles and 2 aliases (no listener or original client).");
