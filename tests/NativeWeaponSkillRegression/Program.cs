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
var vectors=new (uint Item,int Level,int Skill,(int Job,byte Branch)[] Careers)[]
{
    (102030225,25,34,[(1,2),(7,2)]),
    (402030091,5,34,[(1,2),(7,2)]),
    (106040148,25,91,[(3,4),(8,5),(10,0)]),
    (106040494,5,91,[(3,4),(8,5),(10,0)]),
    (109040035,25,83,[(6,3)]),
    (409040106,5,83,[(6,3)]),
    (102030227,35,34,[(1,2),(7,2)]),
    (106040150,35,91,[(3,4),(8,5),(10,0)]),
    (109040037,35,83,[(6,3)])
};
CharRow Fixture(int job,byte branch,int level,int skill,int? rank)
{
    var skills=new JsonArray(new JsonArray(174,1,0));
    if(rank.HasValue)skills.Add(new JsonArray(skill,rank.Value,1));
    var state=new JsonObject{["grow_type"]=branch,["skills"]=skills};
    return new CharRow(1,"synthetic-weapon-skill",0,"技能回归",level,job,state.ToJsonString());
}
foreach(var v in vectors)
{
    Check(EquipmentMetadata.WornSlot(v.Item)==11 && EquipmentMetadata.Level(v.Item)==v.Level,
        $"actual original template {v.Item}: native weapon and level {v.Level}");
    foreach(var career in v.Careers)
    {
        var missing=Fixture(career.Job,career.Branch,v.Level,v.Skill,null);
        var zero=Fixture(career.Job,career.Branch,v.Level,v.Skill,0);
        var learned=Fixture(career.Job,career.Branch,v.Level,v.Skill,1);
        Check(!WeaponRules.CanWear(missing,v.Item,11,out int min) && min==v.Level &&
            !WeaponRules.CanWear(zero,v.Item,11,out _) &&
            WeaponRules.CanWear(learned,v.Item,11,out _),
            $"{v.Item} job {career.Job}: real skill {v.Skill} required at positive learned rank");
        var actual=SkillBranches.Initial(career.Branch,1,career.Job);
        var original=Fixture(career.Job,career.Branch,v.Level,v.Skill,null);
        var root=JsonNode.Parse(original.StateJson)!.AsObject();
        root["skills"]=new JsonArray(actual.Select(a=>(JsonNode)new JsonArray(a[0],a[1],a[2])).ToArray());
        original=original with {StateJson=root.ToJsonString()};
        Check(actual.Any(a=>a[0]==v.Skill&&a[1]>0) && WeaponRules.CanWear(original,v.Item,11,out _),
            $"{v.Item} job {career.Job}: correct original branch receives the actual prerequisite");
        Check(WeaponRules.CanWear(missing,v.Item-1,11,out _),
            $"{v.Item} job {career.Job}: adjacent template's old policy unchanged");
    }
    Check(!WeaponRules.CanWear(Fixture(2,1,v.Level,v.Skill,1),v.Item,11,out _),
        $"{v.Item}: unrelated job cannot equip merely by supplying a skill number");
}
foreach(var light in new (int Job,byte Branch,int Skill)[]{(0,1,33),(9,1,33),(11,4,95)})
{
    Check(!WeaponRules.CanWear(Fixture(light.Job,light.Branch,25,light.Skill,null),101040193,11,out _) &&
        WeaponRules.CanWear(Fixture(light.Job,light.Branch,25,light.Skill,1),101040193,11,out _),
        $"old light-sword skill gate preserved for job {light.Job}");
}
// Quest 3258 grants its original branch reward independently of whether
// the player can already wear it. These are the exact current PVF rows.
foreach(var reward in new (uint Item,int Job,byte Branch,int Skill)[]{
    (102030227,1,2,34),(102030227,7,2,34),
    (106040150,3,4,91),(106040150,3,5,91),
    (106040150,8,5,91),(106040150,10,0,91),
    (109040037,6,3,83)})
{
    var missing=Fixture(reward.Job,reward.Branch,36,reward.Skill,null);
    var learned=Fixture(reward.Job,reward.Branch,36,reward.Skill,1);
    var a=QuestRewards.Resolve(missing,3258,0);
    var b=QuestRewards.Resolve(learned,3258,0);
    Check(a.HasValue && b.HasValue &&
        a.Value.Items.Any(x=>x.Item==reward.Item && x.Count==1) &&
        a.Value.Items.SequenceEqual(b.Value.Items) &&
        a.Value.Exp==b.Value.Exp && a.Value.Gold==b.Value.Gold,
        $"3258 job {reward.Job} branch {reward.Branch}: original reward {reward.Item} independent of learned skill");
}
Console.WriteLine($"Native weapon prerequisite contract: {checks} pure assertions.");
if(args.Length==0)return;
if(args is not ["--mysql"])throw new InvalidOperationException("Use no argument for pure checks or --mysql for the isolated real C19 regression.");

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
string output=Path.GetFullPath(Path.Combine("artifacts","native-weapon-skill-mysql",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();
var log=new FileLog(output);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
Check(store.Backend=="mysql" && store.Counts()==(0,0),"fresh MySQL world");
CharStore Reload()=>new(cfg,log,output);
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
CharRow Set(CharRow row,Action<JsonObject> edit)
{
    var root=JsonNode.Parse(row.StateJson)!.AsObject();
    edit(root);
    return (CharRow?)commit.Invoke(store,[row,root.ToJsonString()])??
        throw new InvalidOperationException("Synthetic fixture save failed.");
}
void Apply(GameSession session,CharRow row)
{
    session.Selected=store.NormalizeAvatarOptions(row)??row;
    session.Roster=store.ListCharacters(row.AccountId);
    session.AcceptedQuests.Clear();
    session.AcceptedQuests.AddRange(CharStore.GetAcceptedQuests(session.Selected));
}
byte[] Frame(byte source,ushort slot,uint item,byte destination,ushort target)
{
    var body=new byte[28];
    body[0]=source;
    BitConverter.GetBytes(slot).CopyTo(body,1);
    BitConverter.GetBytes(item).CopyTo(body,3);
    BitConverter.GetBytes(1u).CopyTo(body,7);
    body[11]=destination;
    BitConverter.GetBytes(target).CopyTo(body,12);
    return body; // destination code=0 (empty), remaining original fields=0
}
(byte Class,ushort Op,byte[] Body)[] Send(GameSession s,byte[] body)
{
    var stream=(MemoryStream)s.Stream!;
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-weapon-audit",(ushort)19,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
int sequence=0;
foreach(var v in vectors)
{
    var career=v.Careers[0];
    string account="weaponqa"+(++sequence);
    Check(store.CreateAccount(account,"synthetic-weapon-audit-only"),"synthetic account "+account);
    var row=store.CreateCharacter(account,"武器审"+sequence,career.Job,0,career.Branch) ??
        throw new InvalidOperationException("Synthetic role creation failed.");
    row=store.SetLevel(account,row.Id,v.Level)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    var validSkills=SkillBranches.Initial(career.Branch,v.Level,career.Job);
    Check(validSkills.Any(a=>a[0]==v.Skill && a[1]>0),"actual branch prerequisite from current skill catalog");
    JsonArray Skills(bool include)=>new(validSkills.Where(a=>include||a[0]!=v.Skill)
        .Select(a=>(JsonNode)new JsonArray(a[0],a[1],a[2])).ToArray());
    row=Set(row,r=>{
        r["inventory"]=new JsonArray(new JsonArray(9,v.Item,1));
        r["equipment"]=new JsonArray();
        r["durability"]=new JsonObject{["9"]=20};
        r["skills"]=Skills(false);
        r.Remove("equipment_craft");
    });
    var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,
        Stream=new MemoryStream(),GamePort=10019};
    Apply(s,row);
    if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("Synthetic session registration failed.");
    try
    {
        var before=Reload().FindCharacter(row.Id)!;
        long revision=Revision();
        Check(!CharStore.GetSkills(before).ContainsKey(v.Skill),"fixture lacks prerequisite "+v.Item);
        var denied=Send(s,Frame(0,9,v.Item,3,12));
        Check(denied.Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceFail(2,0,3,v.Item))) &&
            Reload().FindCharacter(row.Id)==before && Revision()==revision && s.Selected==before,
            $"{v.Item}: actual C19 rejects missing skill, no durable write");
        Apply(s,Set(before,r=>r["skills"]=Skills(true)));
        var ready=s.Selected!;
        long nextRevision=Revision();
        var accepted=Send(s,Frame(0,9,v.Item,3,12));
        var worn=Reload().FindCharacter(row.Id)!;
        Check(accepted.Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceAck(0,9,1,3,12))) &&
            CharStore.GetEquipment(worn).Any(i=>i.EquipSlot==11&&i.ItemId==v.Item) &&
            !CharStore.GetInventory(worn).Any(i=>i.Slot==9) &&
            CharStore.GetDurabilityFor(worn,(int)v.Item,65536+11)==20 &&
            CharStore.GetGold(worn)==CharStore.GetGold(ready) &&
            Revision()==nextRevision+1,
            $"{v.Item}: correct native skill equips actual instance exactly once with durability preserved");
        Apply(s,Set(worn,r=>r["skills"]=Skills(false)));
        var unequip=Send(s,Frame(3,12,v.Item,0,9));
        var removed=Reload().FindCharacter(row.Id)!;
        Check(unequip.Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceAck(3,12,1,0,9))) &&
            !CharStore.GetEquipment(removed).Any(i=>i.EquipSlot==11) &&
            CharStore.GetInventory(removed).Any(i=>i.Slot==9&&i.ItemId==v.Item&&i.Count==1) &&
            CharStore.GetDurabilityFor(removed,(int)v.Item,9)==20,
            $"{v.Item}: no skill does not lock an existing instance on the character");
    }
    finally
    {
        online.TryRemove(row.Id,out _);
        s.Stream!.Dispose();
    }
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "real MySQL-only world validates");
Console.WriteLine($"Native weapon prerequisite pure + real C19/MySQL: {checks} assertions passed (no original client/listener).");
