using System.Collections.Concurrent;
using System.Reflection;
using System.Buffers.Binary;
using System.Text.Json.Nodes;
using System.Text;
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
if(db.Server!="127.0.0.1" || db.Port!=33360 ||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") ||
    db.UserID!="cn100_audit" ||
    string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
using(var preflight=new MySqlConnection(connection))
{
    preflight.Open();
    using var version=new MySqlCommand("SELECT VERSION()",preflight);
    string server=Convert.ToString(version.ExecuteScalar())??"";
    if(!Regex.IsMatch(server,@"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("This integration requires MySQL 8.4.13.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)
        throw new InvalidOperationException("The audit schema must be newly created and empty; no reset or reuse is permitted.");
}
string root=Path.GetFullPath(Path.Combine("artifacts","native-roger21-legal-material-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0) ||
   GmPanelRates.FreeTickets || GmPanelRates.UnlimitedEntries || GmPanelRates.FreeFatigue)
    throw new InvalidOperationException("Expected fresh MySQL storage and unmodified entry rules.");

int checks=0;
void Check(bool ok,string label)
{
    if(!ok) throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}

var table=new ChannelTable(ChannelTable.DefaultScript());
var game=new GameServer(cfg,store,log,table:table);
const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",flags)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",flags,null,[typeof(CharRow),typeof(string)],null)!;
var inventoryMethod=typeof(CharStore).GetMethod("WithInventory",BindingFlags.Static|BindingFlags.NonPublic,null,[typeof(string),typeof(List<(int,long,long)>)],null)!;
const uint Recipe=5057, Ingredient=3030, Result=3134;
Check(LevelShops.RogerProduct(Recipe) is {Ingredient:3030,Required:1,Gold:50,Result:3134} &&
    CharStore.CategoryRange(Ingredient).Start==121 && CharStore.CategoryRange(Result).Start==121,
    "actual 31-recipe native table: 5057 consumes 3030 and 50 gold for 3134");
CharStore Reload()=>new(cfg,log,root);
long Revision()
{
    using var sql=new MySqlConnection(connection);
    sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
CharRow Set(CharRow row,Action<JsonObject> edit)
{
    var body=JsonNode.Parse(row.StateJson)!.AsObject();
    edit(body);
    return (CharRow?)commit.Invoke(store,[row,body.ToJsonString()])??
        throw new InvalidOperationException("Synthetic fixture save failed.");
}
const string account="roger21qa";
Check(store.CreateAccount(account,"synthetic-roger21-only"),"synthetic account");
var row=store.CreateCharacter(account,"生产审",0,0,0)??throw new InvalidOperationException("fixture character");
row=store.SetLevel(account,row.Id,63)!;
row=store.SetTutorialFinished(account,row.Id)!;
var endpoint=table.Endpoints.First(e=>e.Def.Type==22);
var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=40,Area=0,
    Stream=new MemoryStream(),GamePort=endpoint.Port,X=500,Y=230,Dir=5};
if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("fixture session");
void Apply(CharRow value)
{
    s.Selected=value;
    s.Roster=store.ListCharacters(value.AccountId);
    s.AcceptedQuests.Clear();s.AcceptedQuests.AddRange(CharStore.GetAcceptedQuests(value));
}
CharRow Reset(int misplaced,int first,int second)
{
    var value=Set(s.Selected!,r=>{
        var bag=CharStore.GetInventory(s.Selected!);
        bag.RemoveAll(i=>i.Slot is 9 or 121 or 122 or 123 || i.ItemId is Ingredient or Result);
        if(misplaced>0)bag.Add((9,Ingredient,misplaced));
        if(first>0)bag.Add((121,Ingredient,first));
        if(second>0)bag.Add((123,Ingredient,second));
        bag.Add((122,Result,7));
        var array=new JsonArray();
        foreach(var item in bag.OrderBy(x=>x.Slot))
            array.Add(new JsonArray(item.Slot,item.ItemId,item.Count));
        r["inventory"]=array;
        r["gold"]=1000;
        // No artificial slot metadata is created; source rows are ordinary
        // triples. Remove only synthetic test positions' starter wear records.
        foreach(string name in new[]{"unsealed","durability","equipment_craft","change_ability"})
            if(r[name] is JsonObject map)foreach(int key in new[]{9,121,122,123})map.Remove(key.ToString());
    });
    Apply(value);
    return Reload().FindCharacter(value.Id)!;
}
long At(CharRow value,int slot,uint item)=>CharStore.GetInventory(value)
    .Where(i=>i.Slot==slot&&i.ItemId==item).Sum(i=>i.Count);
byte[] Request21(uint quantity)
{
    byte[] body=new byte[17];
    BinaryPrimitives.WriteUInt32LittleEndian(body,Recipe);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4),quantity);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8),20);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(12),29);
    return body;
}
byte[] Send(ushort op,byte[] body)
{
    var stream=(MemoryStream)s.Stream!;stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-roger21",(ushort)op,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var replies=new List<byte[]>();
    while(stream.Position<stream.Length)
    {
        var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        if(raw[0]==1 && BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1))==op)replies.Add(raw[16..]);
    }
    return replies.Single();
}
try
{
    Check(!CharStore.AllowedBagPosition(row,Ingredient,9) &&
        CharStore.AllowedBagPosition(row,Ingredient,121) && CharStore.AllowedBagPosition(row,Ingredient,123),
        "actual source category rejects slot9 but permits 121/123");
    var before=Reset(5,0,0);
    Check(At(before,9,Ingredient)==5 && At(before,121,Ingredient)==0 &&
        before==s.Selected,"actual MySQL retains legacy misplaced material for regression");
    long rev=Revision();
    var refused=Send(21,Request21(1));
    Check(refused.SequenceEqual(new byte[]{0,4,0}) && Reload().FindCharacter(row.Id)==before &&
        s.Selected==before && Revision()==rev,"real C21 refuses misplaced-only stock without write");
    var c25=Send(25,new byte[]{0xc1,0x13,0,0,1,1,0,0,1});
    Check(c25.Length>0&&c25[0]==0&&Reload().FindCharacter(row.Id)==before&&Revision()==rev,
        "original C25 also refuses misplaced-only stock (unchanged)");

    before=Reset(5,1,0);
    rev=Revision();
    refused=Send(21,Request21(2));
    Check(refused.SequenceEqual(new byte[]{0,4,0}) && Reload().FindCharacter(row.Id)==before &&
        s.Selected==before && Revision()==rev,"insufficient legitimate stock cannot borrow misplaced stock");

    before=Reset(5,2,1);
    Check(At(before,9,Ingredient)==5 && At(before,121,Ingredient)==2 && At(before,123,Ingredient)==1,
        "mixed valid and invalid stock persisted");
    rev=Revision();
    var accepted=Send(21,Request21(2));
    var after=Reload().FindCharacter(row.Id)!;
    var ack=new List<byte>{1};
    Wire.PutU32(ack,900);Wire.PutU32(ack,0);Wire.PutU32(ack,0);
    Wire.PutU32(ack,(uint)CharStore.GetCera(before));
    ack.AddRange(Packets.UpdateItem14(122,Result,9,CharStore.GetUnsealed(after),CharStore.GetDurability(after)).AsSpan(3).ToArray());
    ack.Add(0);
    Check(accepted.SequenceEqual(ack.ToArray()) && after==s.Selected &&
        At(after,9,Ingredient)==5 && At(after,121,Ingredient)==1 && At(after,123,Ingredient)==0 &&
        At(after,122,Result)==9 && CharStore.GetGold(after)==900 && Revision()==rev+1,
        "real C21 uses reverse legitimate stack order, preserves misplaced stock and exact absolute product/gold ACK");

    before=Reset(0,1,0); // remove the isolated synthetic anomaly before DB validation
    rev=Revision();
    accepted=Send(21,Request21(1));
    after=Reload().FindCharacter(row.Id)!;
    ack=new List<byte>{1};
    Wire.PutU32(ack,950);Wire.PutU32(ack,0);Wire.PutU32(ack,0);
    Wire.PutU32(ack,(uint)CharStore.GetCera(before));
    ack.AddRange(Packets.UpdateItem14(122,Result,8,CharStore.GetUnsealed(after),CharStore.GetDurability(after)).AsSpan(3).ToArray());
    ack.Add(0);
    Check(accepted.SequenceEqual(ack.ToArray()) && At(after,121,Ingredient)==0 &&
        At(after,122,Result)==8 && CharStore.GetGold(after)==950 && Revision()==rev+1,
        "ordinary legal C21 single production unchanged");
}
finally{online.TryRemove(row.Id,out _);s.Stream!.Dispose();}
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(root,"state","store.json")),
    "isolated MySQL world validates, no local persistence fallback");
Console.WriteLine($"Native Roger C21 legal material: {checks} assertions passed (actual C21, C25 and MySQL; no original client or listener).");
