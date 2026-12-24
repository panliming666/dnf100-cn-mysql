using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Reflection;
using System.Text;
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
string output=Path.GetFullPath(Path.Combine("artifacts","native-starter-wear-mysql",db.Database));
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
Check(store.Backend=="mysql" && store.Counts()==(0,0),"fresh original MySQL world");

// Independent values from the current CN100 .chr and wear/repair resources.
// The client's pants actor 16 is internal 15; waist actor 18 is internal 14.
var starter=new (int Internal,ushort Actor,int Item,int Max)[]
{
    (11,12,401040091,48),(12,15,400170168,30),(13,14,400070174,38),
    (14,18,400220168,25),(15,16,400120169,32),(16,17,400270172,25)
};
Check(starter.All(v=>EquipmentMetadata.WornSlot(v.Item)==v.Internal &&
    EquipmentMetadata.Rarity(v.Item)==0 && EquipmentMetadata.Level(v.Item)==1 &&
    RepairCatalog.MaxDurability(v.Item)==v.Max &&
    CharStore.ActorSlotForEquipSlot(v.Internal)==v.Actor &&
    CharStore.InternalSlotForActorSlot(v.Actor)==v.Internal),
    "six actual starter template slot, actor, level, rarity and durability oracles");

const string account="starterwearaudit";
Check(store.CreateAccount(account,"synthetic-starter-wear-audit-only"),"dedicated synthetic account");
var row=store.CreateCharacter(account,"初装审",0,0,1) ??
    throw new InvalidOperationException("Original branch character creation failed.");
Check(row.Level==1 && row.Job==0 && CharStore.GetGrowType(row)==1 &&
    CharStore.GetSkills(row).GetValueOrDefault(33).Level>0 &&
    CharStore.GetInventory(row).Count==0 &&
    CharStore.GetEquipment(row).OrderBy(v=>v.EquipSlot).SequenceEqual(
        starter.Select(v=>(v.Internal,(uint)v.Item))) &&
    CharStore.GetDurability(row).Count==0 &&
    starter.All(v=>CharStore.GetDurabilityFor(row,v.Item,65536+v.Internal)==v.Max),
    "fresh original level-one Sword Soul six worn rows, learned light-sword skill, no invented durable records");
row=store.SetTutorialFinished(account,row.Id)??throw new InvalidOperationException("fixture tutorial");
row=store.NormalizeAvatarOptions(row)??row;
var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
var session=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,Stream=new MemoryStream(),GamePort=10019};
Check(online.TryAdd(row.Id,session),"register exact synthetic own-role session");
CharRow Durable()=>new CharStore(cfg,log,output).FindCharacter(row.Id)!;
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
void Apply(CharRow saved)
{
    session.Selected=saved;
    session.Roster=store.ListCharacters(account);
}
void Seed(Action<JsonObject> edit)
{
    var before=Durable();
    var value=JsonNode.Parse(before.StateJson)!.AsObject();
    edit(value);
    Apply((CharRow?)commit.Invoke(store,[before,value.ToJsonString()])??
        throw new InvalidOperationException("synthetic fixture save failed"));
}
byte[] Frame(byte source,ushort slot,uint item,byte destination,ushort target,uint targetItem=0)
{
    var body=new byte[28];
    body[0]=source;
    BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1),slot);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(3),item);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(7),1);
    body[11]=destination;
    BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12),target);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(14),targetItem);
    return body;
}
(byte Class,ushort Op,byte[] Body)[] Send(byte[] body)
{
    var stream=(MemoryStream)session.Stream!;
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,session,"synthetic-starter-wear-mysql",(ushort)19,body,null,null])!)
        .GetAwaiter().GetResult();
    stream.Position=0;
    var replies=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        replies.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
    }
    return replies.ToArray();
}
void Reject(byte[] body,string label)
{
    var before=Durable();
    long revision=Revision();
    var frames=Send(body);
    var ack=frames.Single(f=>f.Class==1 && f.Op==19);
    Check(ack.Body.SequenceEqual(Packets.MoveItemspaceFail(2,body[0],body[11],
            BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(3)))) &&
        Durable()==before && store.FindCharacter(before.Id)==before && Revision()==revision,
        label+" no durable mutation");
}
bool SameOtherState(CharRow before,CharRow after)
{
    var a=JsonNode.Parse(before.StateJson)!.AsObject();
    var b=JsonNode.Parse(after.StateJson)!.AsObject();
    foreach(string change in new[]{"equipment","inventory","durability"})
    {
        a.Remove(change);b.Remove(change);
    }
    return JsonNode.DeepEquals(a,b);
}
bool AllCopies(CharRow after,HashSet<int> removed)
{
    var bag=CharStore.GetInventory(after);
    var worn=CharStore.GetEquipment(after);
    return bag.Count==removed.Count && worn.Count==6-removed.Count &&
        starter.Select((v,i)=>(v,i)).All(e=>
            removed.Contains(e.v.Internal)?
                bag.Any(b=>b.Slot==9+e.i && b.ItemId==e.v.Item && b.Count==1):
                worn.Any(w=>w.EquipSlot==e.v.Internal && w.ItemId==e.v.Item));
}
try
{
    // An explicit zero durability is a valid persisted combat-loss state;
    // exercise real SetDurability instead of fabricating an item attribute.
    var damaged=store.SetDurability(account,row.Id,65536+11,0)??
        throw new InvalidOperationException("synthetic combat durability update");
    Apply(damaged);
    Check(Durable()==damaged && CharStore.GetDurability(damaged).Count==1 &&
        CharStore.GetDurability(damaged).GetValueOrDefault(65536+11,-1)==0 &&
        CharStore.GetDurabilityFor(damaged,401040091,65536+11)==0,
        "explicit zero written through original durability API");

    Seed(r=>r["equipment_lock"]=new JsonObject{[(65536+14).ToString()]=true});
    Reject(Frame(3,18,400220168,0,ushort.MaxValue),"locked actual waist cannot automatically leave");
    Seed(r=>r.Remove("equipment_lock"));

    var removed=new HashSet<int>();
    for(int i=0;i<starter.Length;i++)
    {
        var v=starter[i];
        var before=Durable();
        long revision=Revision();
        byte[] request=Frame(3,v.Actor,(uint)v.Item,0,ushort.MaxValue);
        var frames=Send(request);
        var after=Durable();
        removed.Add(v.Internal);
        var map=CharStore.GetDurability(after);
        int expectedDurability=v.Internal==11?0:v.Max;
        Check(frames.Single(f=>f.Class==1 && f.Op==19).Body.SequenceEqual(
                Packets.MoveItemspaceAck(3,v.Actor,1,0,(ushort)(9+i))) &&
            frames.Any(f=>f.Class==0 && f.Op==13) &&
            after==session.Selected && store.FindCharacter(row.Id)==after &&
            after.AccountId==account && after.Id==row.Id && Revision()==revision+1 &&
            AllCopies(after,removed) && SameOtherState(before,after) &&
            CharStore.GetDurabilityFor(after,v.Item,9+i)==expectedDurability &&
            (v.Internal==11?map.GetValueOrDefault(9+i,-1)==0 && !map.ContainsKey(65536+11):
                !map.ContainsKey(9+i) && !map.ContainsKey(65536+v.Internal)),
            $"actual starter {v.Item} actor {v.Actor}: auto-unequip into first free cell {9+i}, exact copy and one CAS");
        if(i==0)Reject(request,"stale repeated auto-unequip source code");
    }
    Check(CharStore.GetEquipment(Durable()).Count==0 && CharStore.GetInventory(Durable()).Count==6,
        "all starter equipment removed, no read-time recreation");
    // Both positions are empty/valid respectively; only exact metadata rejects
    // pants in the waist position, not a coincidental occupied destination.
    Reject(Frame(0,13,400120169,3,18),"actual pants cannot wear in waist actor");
    Seed(r=>r["inventory_locks"]=new JsonObject{["12"]=true});
    Reject(Frame(0,12,400220168,3,ushort.MaxValue),"locked actual waist bag cell cannot rewear");
    Seed(r=>r.Remove("inventory_locks"));

    for(int i=0;i<starter.Length;i++)
    {
        var v=starter[i];
        var before=Durable();
        long revision=Revision();
        byte[] request=Frame(0,(ushort)(9+i),(uint)v.Item,3,ushort.MaxValue);
        var frames=Send(request);
        var after=Durable();
        removed.Remove(v.Internal);
        var map=CharStore.GetDurability(after);
        int expectedDurability=v.Internal==11?0:v.Max;
        Check(frames.Single(f=>f.Class==1 && f.Op==19).Body.SequenceEqual(
                Packets.MoveItemspaceAck(0,(ushort)(9+i),1,3,v.Actor)) &&
            frames.Any(f=>f.Class==0 && f.Op==13) && frames.Any(f=>f.Class==0 && f.Op==14) &&
            after==session.Selected && store.FindCharacter(row.Id)==after &&
            after.AccountId==account && after.Id==row.Id && Revision()==revision+1 &&
            AllCopies(after,removed) && SameOtherState(before,after) &&
            CharStore.GetDurabilityFor(after,v.Item,65536+v.Internal)==expectedDurability &&
            !map.ContainsKey(9+i) && (v.Internal==11?map.GetValueOrDefault(65536+11,-1)==0:
                !map.ContainsKey(65536+v.Internal)),
            $"actual starter {v.Item} cell {9+i}: auto-wear actor {v.Actor}, exact copy and one CAS");
        if(i==0)Reject(request,"stale repeated auto-wear source code");
    }
    var final=Durable();
    Check(AllCopies(final,removed) && removed.Count==0 &&
        CharStore.GetDurability(final).Count==1 && CharStore.GetDurability(final).GetValueOrDefault(65536+11,-1)==0 &&
        JsonNode.Parse(final.StateJson)?["equipment_craft"]==null &&
        JsonNode.Parse(final.StateJson)?["unsealed"]==null &&
        JsonNode.Parse(final.StateJson)?["change_ability"]==null &&
        store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
        "six original worn items restored after MySQL reopen; no invented attributes or local fallback");
}
finally
{
    online.TryRemove(row.Id,out _);
    session.Stream!.Dispose();
}
Console.WriteLine($"Native starter wear MySQL: {checks} assertions passed (C19 dispatch and real MySQL; no original client or listener).");
