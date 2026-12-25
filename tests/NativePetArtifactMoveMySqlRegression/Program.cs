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
string output=Path.GetFullPath(Path.Combine("artifacts","native-pet-artifact-move-audit",db.Database));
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





const uint creature=63000,redA=2747155,redB=2747156,blue=2747170;
const string owner="nativepetartifactqa";
const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
Check(PetProgress.Definition(creature) is {Kind:1,Egg:false,Start:1} &&
    PetArtifacts.Items[redA] is {Group:PetArtifacts.Color.Red,OwnerLevel:10,PetLevel:0} &&
    PetArtifacts.Items[redB] is {Group:PetArtifacts.Color.Red,OwnerLevel:10,PetLevel:0} &&
    PetArtifacts.Items[blue] is {Group:PetArtifacts.Color.Blue,OwnerLevel:10,PetLevel:0},
    "exact original creature and two red plus one blue artifact definitions");
Check(store.CreateAccount(owner,"synthetic-pet-artifact-move-only"),"fresh synthetic fixture");
var row=store.CreateCharacter(owner,"宠装替换审",0,0,0)!;
row=store.SetLevel(owner,row.Id,27)!;
var pet=PetProgress.New(1000,creature,90101);
var first=new PetItem(160,redA,1);
var second=new PetItem(161,redB,1);
var third=new PetItem(162,blue,1);
// Synthetic storage baseline only, not a grant or reward operation.
row=store.CommitPets(row,[pet,first,second,third])!;
var normalize=typeof(CharStore).GetMethod("NormalizeAvatarOptions",BindingFlags.Public|flags);
if(normalize!=null)row=(CharRow?)normalize.Invoke(store,[row])??row;
CharStore Reload()=>new(cfg,log,output);
CharRow Durable()=>Reload().FindCharacter(row.Id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
string Snapshot()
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
Check(row==Durable()&&PetInventory.Read(row).SequenceEqual(new[]{pet,first,second,third})&&
    PetArtifacts.Items[redA].Allows(row,pet)&&PetArtifacts.Items[redB].Allows(row,pet)&&PetArtifacts.Items[blue].Allows(row,pet),
    "actual legal stored fixture, pet and artifact requirements satisfied");
bool SameOtherState(CharRow a,CharRow b)
{
    var x=JsonNode.Parse(a.StateJson)!.AsObject();var y=JsonNode.Parse(b.StateJson)!.AsObject();
    x.Remove("pet_inventory");y.Remove("pet_inventory");
    return a==(b with{StateJson=a.StateJson})&&JsonNode.DeepEquals(x,y);
}
var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",flags)!;
var s=new GameSession{Authed=true,Account=owner,Selected=row,Phase="Town",Town=38,Area=0,
    Roster=store.ListCharacters(owner),AcceptedQuests=CharStore.GetAcceptedQuests(row),GamePort=10019,Stream=new MemoryStream()};
online.TryAdd(row.Id,s);
(byte Class,ushort Op,byte[] Body)[] Move(byte src,ushort from,uint item,byte dst,ushort target,uint other)
{
    var body=new byte[28];body[0]=src;BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1),from);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(3),item);BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(7),1);
    body[11]=dst;BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12),target);BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(14),other);
    using var stream=new MemoryStream();s.Stream=stream;
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-native-pet-artifact-move",(ushort)19,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
    }
    return frames.ToArray();
}
Dictionary<ushort,(uint Item,uint Count)> Rows(byte[] body,byte container)
{
    if(body.Length<3||body[0]!=container)throw new InvalidOperationException("original N13 container");
    int n=BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(1));
    if(body.Length!=3+153*n)throw new InvalidOperationException("original N13 row size");
    var result=new Dictionary<ushort,(uint,uint)>();
    for(int i=0;i<n;i++)
    {
        var core=body.AsSpan(3+i*153,153);
        result.Add(BinaryPrimitives.ReadUInt16LittleEndian(core),
            (BinaryPrimitives.ReadUInt32LittleEndian(core[2..]),BinaryPrimitives.ReadUInt32LittleEndian(core[6..])));
    }
    return result;
}
void VerifyFrames((byte Class,ushort Op,byte[] Body)[] frames,CharRow current,string label)
{
    var bag=frames.Single(f=>f.Class==0&&f.Op==13&&f.Body[0]==7).Body;
    var worn=frames.Single(f=>f.Class==0&&f.Op==13&&f.Body[0]==3).Body;
    var bagRows=Rows(bag,7);var wornRows=Rows(worn,3);
    var currentPets=PetInventory.Read(current);
    var expectedBag=currentPets.Where(p=>PetInventory.IsArtifactSlot(p.Slot)).ToDictionary(p=>(ushort)p.Slot,p=>(p.Item,1u));
    var expectedWorn=currentPets.Where(p=>PetArtifacts.Worn(p.Slot)).ToDictionary(p=>(ushort)(p.Slot-1000),p=>(p.Item,1u));
    Check(bagRows.Count==expectedBag.Count&&expectedBag.All(p=>bagRows.TryGetValue(p.Key,out var found)&&found==p.Value)&&
        wornRows.TryGetValue(26,out var equipped)&&equipped==(pet.Item,pet.Serial)&&
        wornRows.Where(p=>PetArtifacts.Wire(p.Key)).Count()==expectedWorn.Count&&
        expectedWorn.All(p=>wornRows.TryGetValue(p.Key,out var found)&&found==p.Value),
        label+" actual N13 pet bag and complete worn snapshot reflect exact artifact positions");
    Check(frames.Any(f=>f.Class==0&&f.Op==105&&f.Body.SequenceEqual(PetInventory.Details(currentPets))),
        label+" original pet detail publication still reflects the same creature");
}
void Good(byte src,ushort from,uint item,byte dst,ushort target,uint other,ushort actualDestination,
    PetItem[] expected,string label)
{
    var before=Durable();long rev=Revision();
    var frames=Move(src,from,item,dst,target,other);var after=Durable();
    Console.WriteLine($"OBS {label}: ack="+string.Join(",",frames.Where(f=>f.Class==1&&f.Op==19).Select(f=>Convert.ToHexString(f.Body)))+
        $" world={rev}->{Revision()} pets="+string.Join(",",PetInventory.Read(after).OrderBy(p=>p.Slot).Select(p=>$"{p.Slot}:{p.Item}:{p.Serial}")));
    Check(frames.Any(f=>f.Class==1&&f.Op==19&&f.Body.SequenceEqual(Packets.MoveItemspaceAck(src,from,1,dst,actualDestination)))&&
        PetInventory.Read(after).OrderBy(p=>p.Slot).SequenceEqual(expected.OrderBy(p=>p.Slot))&&
        SameOtherState(before,after)&&s.Selected==after&&Revision()==rev+1,
        label+" exact original C19 ACK, persisted identities and only pet position changes");
    VerifyFrames(frames,after,label);
}
void Reject(byte src,ushort from,uint item,byte dst,ushort target,uint other,string label)
{
    string snapshot=Snapshot();var before=Durable();var frames=Move(src,from,item,dst,target,other);
    Check(frames.Any(f=>f.Class==1&&f.Op==19&&f.Body.SequenceEqual(Packets.MoveItemspaceFail(2,src,dst,item)))&&
        Snapshot()==snapshot&&Durable()==before,label+" exact original rejection and zero writes");
}
Good(7,160,redA,3,27,0,27,[pet,first with{Slot=1027},second,third],"explicit first red equip");
Reject(7,162,blue,3,27,redA,"blue cannot replace red");
Reject(7,161,redB,3,28,0,"second red cannot occupy a different worn slot");
Good(7,161,redB,3,ushort.MaxValue,0,27,[pet,first with{Slot=161},second with{Slot=1027},third],
    "native automatic same-color replacement");
Good(7,162,blue,3,28,0,28,[pet,first with{Slot=161},second with{Slot=1027},third with{Slot=1028}],
    "explicit blue equip alongside red");
Good(3,27,redB,7,ushort.MaxValue,0,160,[pet,first with{Slot=161},second with{Slot=160},third with{Slot=1028}],
    "native red unequip to first legal empty artifact bag slot");
Reject(3,27,redB,7,ushort.MaxValue,0,"stale already empty worn slot");
Check(PetInventory.Read(Durable()).OrderBy(p=>p.Slot).SequenceEqual(new[]{pet,first with{Slot=161},second with{Slot=160},third with{Slot=1028}}.OrderBy(p=>p.Slot))&&
    SameOtherState(row,Durable())&&store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "real isolated MySQL reopen preserves exact artifacts and unaffected creature/role state");
online.TryRemove(row.Id,out _);
Console.WriteLine($"Native pet artifact move MySQL: {checks} actual assertions; real original C19 server fixture, no graphical client.");
