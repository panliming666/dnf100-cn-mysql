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
const uint Item=401040099;
const int OffHand=CharStore.OffHandSlot;
CharRow Fixture(int job,byte branch,int level,int? light,int? offhand)
{
    var skills=new JsonArray(new JsonArray(174,1,0));
    if(light.HasValue)skills.Add(new JsonArray(95,light.Value,1));
    if(offhand.HasValue)skills.Add(new JsonArray(251,offhand.Value,2));
    var state=new JsonObject{["grow_type"]=branch,["skills"]=skills};
    return new CharRow(1,"synthetic-offhand",0,"副武器审",level,job,state.ToJsonString());
}
Check(EquipmentMetadata.WornSlot(Item)==11 && EquipmentMetadata.Level(Item)==100 &&
    CharStore.ActorSlotForEquipSlot(OffHand)==24 && CharStore.InternalSlotForActorSlot(24)==OffHand,
    "actual original level100 light sword and independent wire24 slot");
Check(CharStore.FitsOffHand(Fixture(11,4,100,1,1),Item),"both learned skills qualify");
Check(!CharStore.FitsOffHand(Fixture(11,4,100,1,null),Item),"missing offhand skill rejected");
Check(!CharStore.FitsOffHand(Fixture(11,4,100,1,0),Item),"zero offhand rank rejected");
Check(!CharStore.FitsOffHand(Fixture(11,4,100,null,1),Item),"missing light sword skill rejected");
Check(!CharStore.FitsOffHand(Fixture(11,4,100,0,1),Item),"zero light sword rank rejected");
Check(!CharStore.FitsOffHand(Fixture(11,3,100,1,1),Item) &&
    !CharStore.FitsOffHand(Fixture(0,4,100,1,1),Item),"unrelated branch and job rejected");
Check(CharStore.FitsOffHand(Fixture(11,0x14,100,1,1),Item),"awakened branch uses old low-nibble rule");
Check(!CharStore.FitsOffHand(Fixture(11,4,100,1,1),400330062),"non-light sword rejected");
Check(!CharStore.CanUseOffHand(Fixture(11,4,99,1,1),Item) &&
    CharStore.CanUseOffHand(Fixture(11,4,100,1,1),Item),"existing minimum level retained");
var initial=SkillBranches.Initial(4,100,11);
Check(initial.Any(x=>x[0]==95&&x[1]>0) && initial.Any(x=>x[0]==251&&x[1]>0),
    "both actual prerequisite skills granted by normal branch progression");
Check(WeaponRules.CanWear(Fixture(11,4,100,1,null),Item,11,out var minimum) && minimum==100,
    "main hand does not require secondary weapon skill");
Console.WriteLine($"Native offhand qualification: {checks} pure assertions.");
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
string output=Path.GetFullPath(Path.Combine("artifacts","native-offhand-skill-mysql",db.Database));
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
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-offhand-audit",(ushort)19,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
const string account="offhandqa";
Check(store.CreateAccount(account,"synthetic-offhand-audit-only"),"synthetic account");
var row=store.CreateCharacter(account,"副武器审",11,0,4) ??
    throw new InvalidOperationException("Synthetic role creation failed.");
row=store.SetLevel(account,row.Id,100)!;
row=store.SetTutorialFinished(account,row.Id)!;
JsonArray Skills(int? light,int? offhand)
{
    var result=new JsonArray(initial.Where(a=>a[0]!=95&&a[0]!=251)
        .Select(a=>(JsonNode)new JsonArray(a[0],a[1],a[2])).ToArray());
    if(light.HasValue)result.Add(new JsonArray(95,light.Value,1));
    if(offhand.HasValue)result.Add(new JsonArray(251,offhand.Value,2));
    return result;
}
row=Set(row,r=>{
    r["inventory"]=new JsonArray(new JsonArray(9,Item,1));
    r["equipment"]=new JsonArray();
    r["durability"]=new JsonObject{["9"]=20};
    r["skills"]=Skills(1,null);
    r.Remove("equipment_craft");
});
var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,
    Stream=new MemoryStream(),GamePort=10019};
Apply(s,row);
if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("Synthetic session registration failed.");
try
{
    foreach(var v in new (int? Light,int? Offhand,string Label)[]{
        (1,null,"missing 251"),(1,0,"zero 251"),(null,1,"missing 95"),(0,1,"zero 95")})
    {
        Apply(s,Set(s.Selected!,r=>r["skills"]=Skills(v.Light,v.Offhand)));
        var before=Reload().FindCharacter(row.Id)!;
        long rev=Revision();
        Check(!CharStore.FitsOffHand(before,Item),v.Label+" fixture genuinely ineligible");
        var denied=Send(s,Frame(0,9,Item,3,24));
        Check(denied.Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceFail(2,0,3,Item))) &&
            Reload().FindCharacter(row.Id)==before && Revision()==rev && s.Selected==before,
            v.Label+": actual C19 rejects with no durable write");
    }
    Apply(s,Set(s.Selected!,r=>r["skills"]=Skills(1,null)));
    long mainRev=Revision();
    var main=Send(s,Frame(0,9,Item,3,12));
    var mainRow=Reload().FindCharacter(row.Id)!;
    Check(main.Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceAck(0,9,1,3,12))) &&
        CharStore.GetEquipment(mainRow).Any(i=>i.EquipSlot==11&&i.ItemId==Item) &&
        Revision()==mainRev+1,"actual mainhand equip does not require skill251");
    var mainUndo=Send(s,Frame(3,12,Item,0,9));
    Check(mainUndo.Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceAck(3,12,1,0,9))),
        "actual mainhand unequip unchanged");
    Apply(s,Set(s.Selected!,r=>r["skills"]=Skills(1,1)));
    var ready=s.Selected!;
    long next=Revision();
    var accepted=Send(s,Frame(0,9,Item,3,24));
    var worn=Reload().FindCharacter(row.Id)!;
    Check(accepted.Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceAck(0,9,1,3,24))) &&
        CharStore.GetEquipment(worn).Any(i=>i.EquipSlot==OffHand&&i.ItemId==Item) &&
        !CharStore.GetEquipment(worn).Any(i=>i.EquipSlot==11) &&
        !CharStore.GetInventory(worn).Any(i=>i.Slot==9) &&
        CharStore.GetDurabilityFor(worn,(int)Item,65536+OffHand)==20 &&
        CharStore.GetGold(worn)==CharStore.GetGold(ready) && Revision()==next+1,
        "real C19 equips actual offhand instance once without creating mainhand");
    Apply(s,Set(worn,r=>r["skills"]=Skills(null,null)));
    long undoRev=Revision();
    var unequipped=Send(s,Frame(3,24,Item,0,9));
    var removed=Reload().FindCharacter(row.Id)!;
    Check(unequipped.Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceAck(3,24,1,0,9))) &&
        !CharStore.GetEquipment(removed).Any(i=>i.EquipSlot==OffHand) &&
        CharStore.GetInventory(removed).Any(i=>i.Slot==9&&i.ItemId==Item&&i.Count==1) &&
        CharStore.GetDurabilityFor(removed,(int)Item,9)==20 && Revision()==undoRev+1,
        "legacy worn item can still be removed after both skills are missing");
}
finally
{
    online.TryRemove(row.Id,out _);
    s.Stream!.Dispose();
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "real MySQL-only world validates");
Console.WriteLine($"Native offhand qualification pure + real C19/MySQL: {checks} assertions passed (no original client/listener).");
