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
string output=Path.GetFullPath(Path.Combine("artifacts","native-pet-bead-extra-material-audit",db.Database));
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


const long bead=490025635,material=490025620;
const uint target=400990669,card=490025636;
const int misplaced=9;
string[] accounts=["petcostlegalqa","petcostlockedqa","petcostwrongqa","petcostmixedshortqa","petcostmixedfullqa"];
int defects=0;
void Expect(bool value,string label)
{
    if(value){checks++;Console.WriteLine("PASS "+label);}
    else{defects++;Console.WriteLine("RED "+label);}
}
CharRow Old(int id,string owner,bool wrong)
{
    var root=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    root["tutorial_finished"]=true;root["gold"]=id*1000;
    root["inventory"]=wrong?new JsonArray(new JsonArray(misplaced,material,10)):new JsonArray();
    root["pet_inventory"]=JsonSerializer.SerializeToNode(new[]{
        PetProgress.New(0,target,(uint)(id*100+1)) with {Name="验证宠物"},
        PetProgress.New(1,target,(uint)(id*100+2)) with {Name="保留宠物"}
    });
    return new CharRow(id,owner,0,"宠附审"+id,100,0,root.ToJsonString());
}
var rows=accounts.Select((owner,i)=>Old(i+1,owner,i>=2)).ToArray();
var rule=PetBeads.Rules.Value.GetValueOrDefault(bead);
Check(rule is {Card:card,MinimumLevel:1}&&rule.Targets.SequenceEqual(new long[]{target})&&
    rule.Materials.SequenceEqual(new[]{new PetBeads.Cost(material,10)})&&
    PetProgress.Definition(target) is {Egg:false,Kind:10602}&&
    !CharStore.AllowedBagPosition(rows[2],material,misplaced)&&CharStore.FixedCubeSlot(material)<0,
    "actual original pet bead 490025635, card/creature and ten extra materials; proved wrong ordinary bag cell not legal");
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=accounts.Select(owner=>new AccountRow(owner,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-pet-extra-cost-"+owner))).ToArray(),
    Characters=rows,NextCharId=6
}));
CharStore Reload()=>new(cfg,log,output);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
long At(CharRow row,int slot,long item)=>CharStore.GetInventory(row).Where(i=>i.Slot==slot&&i.ItemId==item).Sum(i=>i.Count);
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
string Fingerprint()
{
    using var sql=new MySqlConnection(connection);sql.Open();using var tx=sql.BeginTransaction();
    var all=new List<string[]>();
    foreach(var query in new[]{
        "SELECT revision,globals_json FROM cn100_world WHERE singleton=1",
        "SELECT account_id,snapshot_json FROM cn100_accounts ORDER BY account_id",
        "SELECT character_id,snapshot_json FROM cn100_characters ORDER BY character_id",
        "SELECT document_key,revision,payload FROM cn100_documents ORDER BY document_key"})
    {
        using var cmd=new MySqlCommand(query,sql,tx);using var reader=cmd.ExecuteReader();
        while(reader.Read())all.Add(Enumerable.Range(0,reader.FieldCount).Select(i=>Convert.ToString(reader.GetValue(i))??"").ToArray());
    }
    tx.Commit();return JsonSerializer.Serialize(all);
}
Check(store.Counts()==(5,5)&&rows.Skip(2).All(row=>Durable(row.Id).StateJson==row.StateJson&&
    At(Durable(row.Id),misplaced,material)==10)&&store.ValidateDb().Ok,
    "supported legacy native import preserves all three misplaced additional material stacks exactly");
int[] beads=new int[5],validSlots=Enumerable.Repeat(-1,5).ToArray();
int[] legalQuantities=[10,10,0,9,10];
for(int i=0;i<rows.Length;i++)
{
    int id=i+1;var addBead=store.AddInventoryItem(accounts[i],id,bead,2);
    Check(addBead.Row!=null&&At(Durable(id),addBead.Slot,bead)==2&&
        CharStore.AllowedBagPosition(Durable(id),bead,addBead.Slot),"actual original legal bead grant "+id);
    beads[i]=addBead.Slot;
    if(legalQuantities[i]==0)continue;
    var add=store.AddInventoryItem(accounts[i],id,material,legalQuantities[i]);
    Check(add.Row!=null&&At(Durable(id),add.Slot,material)==legalQuantities[i]&&
        add.Slot!=misplaced&&add.Slot!=beads[i]&&CharStore.AllowedBagPosition(Durable(id),material,add.Slot),
        "actual original extra material grant occupies legal position, not old wrong gear cell "+id);
    validSlots[i]=add.Slot;
}
Console.WriteLine($"OBS native extra material category={CharStore.CategoryRange(material)} legalSlots=[{string.Join(",",validSlots)}] wrong={misplaced}");
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
var lockRow=store.FindCharacter(2)!;var state=JsonNode.Parse(lockRow.StateJson)!.AsObject();
state["inventory_locks"]=new JsonObject{[validSlots[1].ToString()]=true};
Check(commit.Invoke(store,[lockRow,state.ToJsonString()])!=null&&CharStore.LockedInBag(Durable(2),validSlots[1]),
    "original character persistence preserves explicit legal extra material lock");
var game=new GameServer(cfg,store,log);var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
var sessions=accounts.Select(owner=>new GameSession{Authed=true,Account=owner,Roster=store.ListCharacters(owner),
    Phase="Roster",Stream=new MemoryStream(),GamePort=10019}).ToArray();
List<Frame> Send(GameSession session,ushort op,byte[] body)
{
    var stream=(MemoryStream)session.Stream!;stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,session,"synthetic-original-pet-extra-material",op,body])!).GetAwaiter().GetResult();
    stream.Position=0;var result=new List<Frame>();
    while(stream.Position<stream.Length)
    {
        var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        result.Add(new(raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return result;
}
byte[] Request(int slot)=>[0,..BitConverter.GetBytes((ushort)slot),7,0,0,0,0,0,0];
bool Ack(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==1);
bool Denied(List<Frame> frames)=>frames.Any(f=>f.Class==1&&f.Op==272&&f.Body.SequenceEqual(Packets.Fail(20)));
void Select(int index)
{
    var s=sessions[index];int id=index+1;var selected=Send(s,4,[0,0]);var row=Durable(id);
    Check(Ack(selected,4)&&s.Selected==row&&s.Phase=="Town"&&At(row,beads[index],bead)==2&&
        PetInventory.Read(row).Count==2&&PetInventory.Read(row).All(p=>p.Item==target&&p.EnchantCard==0)&&
        (index<2||At(row,misplaced,material)==10&&!CharStore.AllowedBagPosition(row,material,misplaced)),
        "actual native selected pet, legal original bead and unchanged migrated ordinary material placement "+id);
}
bool PetProjection(List<Frame> frames,CharRow row)
{
    var petBag=frames.Where(f=>f.Class==0&&f.Op==13&&f.Body.Length>=3&&f.Body[0]==7&&
        f.Body.Length==3+153*BitConverter.ToUInt16(f.Body,1)).LastOrDefault();
    if(petBag==null)return false;
    var body=petBag.Body;var entries=Enumerable.Range(0,BitConverter.ToUInt16(body,1)).
        Select(i=>body.AsSpan(3+153*i,153).ToArray()).ToArray();
    return PetInventory.Read(row).All(p=>entries.Count(e=>e.SequenceEqual(PetInventory.Core(p)))==1);
}
bool ChangedOnlyTarget(CharRow before,CharRow after)
{
    var oldPets=PetInventory.Read(before);var newPets=PetInventory.Read(after);
    return newPets.Count==2&&newPets.Single(p=>p.Slot==0)==(oldPets.Single(p=>p.Slot==0) with {EnchantCard=card,EnchantStage=0})&&
        newPets.Single(p=>p.Slot==1)==oldPets.Single(p=>p.Slot==1)&&
        CharStore.GetGold(before)==CharStore.GetGold(after)&&CharStore.GetExp(before)==CharStore.GetExp(after)&&
        CharStore.GetEquipment(before).SequenceEqual(CharStore.GetEquipment(after));
}
string AckHex(List<Frame> f)=>string.Join(",",f.Where(x=>x.Class==1&&x.Op==272).Select(x=>Convert.ToHexString(x.Body)));
void Reject(int index,string label,bool oldInvalid=false)
{
    var s=sessions[index];int id=index+1;var before=Durable(id);var fingerprint=Fingerprint();long rev=Revision();
    var f=Send(s,272,Request(beads[index]));var after=Durable(id);
    Console.WriteLine($"OBS {label} ack={AckHex(f)} bead={Held(before,bead)}->{Held(after,bead)} material={Held(before,material)}->{Held(after,material)} card={PetInventory.Read(after).Single(p=>p.Slot==0).EnchantCard} world={rev}->{Revision()}");
    bool ok=Denied(f)&&Fingerprint()==fingerprint&&s.Selected==before&&after==before;
    if(oldInvalid)Expect(ok,label+" original C272 denial and complete database no-write");
    else Check(ok,label+" original C272 denial and complete database no-write");
}
try
{
    Select(0);var before=Durable(1);long rev=Revision();
    var paid=Send(sessions[0],272,Request(beads[0]));var after=Durable(1);
    Check(paid.Any(f=>f.Class==1&&f.Op==272&&f.Body.SequenceEqual(new byte[]{1,7,0,0}))&&
        ChangedOnlyTarget(before,after)&&At(after,beads[0],bead)==1&&Held(after,material)==0&&
        after==sessions[0].Selected&&Revision()>rev&&PetProjection(paid,after),
        "actual legal C272 original card, exactly one bead and ten legal materials, unchanged other pet and exact original N13 pet rows");
    Reject(0,"repeated same original enchant");
    Select(1);Reject(1,"locked legal additional material");
    Select(2);Reject(2,"only extra material in wrong existing old cell",true);
    Select(3);Reject(3,"mixed stock but insufficient legal extra materials",true);
    Select(4);var mixedBefore=Durable(5);var mixed=Send(sessions[4],272,Request(beads[4]));var mixedAfter=Durable(5);
    Console.WriteLine($"OBS mixed sufficient ack={AckHex(mixed)} wrong={At(mixedAfter,misplaced,material)} legal={At(mixedAfter,validSlots[4],material)}");
    Expect(Ack(mixed,272)&&ChangedOnlyTarget(mixedBefore,mixedAfter)&&At(mixedAfter,beads[4],bead)==1&&
        At(mixedAfter,misplaced,material)==10&&At(mixedAfter,validSlots[4],material)==0&&
        Held(mixedAfter,material)==10&&mixedAfter==sessions[4].Selected&&PetProjection(mixed,mixedAfter),
        "mixed sufficient stock consumes only legitimate extra materials, preserves the old misplaced stack and original card receipt");
    Check(PetInventory.Read(Durable(1)).Single(p=>p.Slot==0).EnchantCard==card&&
        store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
        "real fresh MySQL reread retains legal enchant; no file fallback");
}
finally{foreach(var s in sessions)s.Stream?.Dispose();}
Console.WriteLine($"Native pet bead extra material MySQL: {checks} passed; {defects} failed expectations.");
if(defects!=0)throw new InvalidOperationException("FAIL original pet bead extra-material position contract");
internal sealed record Frame(byte Class,ushort Op,byte[] Body);
