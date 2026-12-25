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
string output=Path.GetFullPath(Path.Combine("artifacts","native-fixed-material-migration-audit",db.Database));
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


const string clean="fixedcleanqa", alias="fixedaliasqa", wrong="fixedwrongqa", locked="fixedlockqa",
    attributes="fixedattrsqa", overflow="fixedoverflowqa", duplicate="fixedduplicateqa", conflict="fixedconflictqa",
    equipmentLock="fixedequiplockqa", sortLock="fixedsortlockqa";
const long cube=3037, color=3033, goldCube=3262;
long[] ids=[3033,3034,3035,3036,3037,3262,10100115,10100116,10099773,10099774,10099775,10158124];
bool Fixed(long item)=>ids.Contains(item);
CharRow Old(int id,string account,int slot,Action<JsonObject,JsonArray> build)
{
    var root=JsonNode.Parse(CharStore.NewState(0,1,0))!.AsObject();
    root["tutorial_finished"]=true;
    var inv=new JsonArray();build(root,inv);root["inventory"]=inv;
    return new CharRow(id,account,slot,"迁移审"+id,1,0,root.ToJsonString());
}
var rows=new[]{
    Old(1,clean,0,(_,inv)=>inv.Add(new JsonArray(367,cube,6))),
    Old(2,clean,1,(_,inv)=>inv.Add(new JsonArray(367,cube,4))),
    Old(3,alias,0,(_,inv)=>{inv.Add(new JsonArray(367,cube,10));inv.Add(new JsonArray(121,goldCube,7));}),
    Old(4,alias,1,(_,inv)=>inv.Add(new JsonArray(367,cube,2))),
    Old(5,wrong,0,(_,inv)=>inv.Add(new JsonArray(10,cube,5))),
    Old(6,locked,0,(root,inv)=>{inv.Add(new JsonArray(367,cube,5));
        root["inventory_locks"]=new JsonObject{["367"]=true};}),
    Old(7,attributes,0,(root,inv)=>{inv.Add(new JsonArray(367,cube,5));
        root["equipment_craft"]=new JsonObject{["367"]=JsonSerializer.SerializeToNode(new CharStore.CraftState(cube,Upgrade:1))};}),
    Old(8,overflow,0,(_,inv)=>inv.Add(new JsonArray(367,cube,int.MaxValue))),
    Old(9,overflow,1,(_,inv)=>inv.Add(new JsonArray(367,cube,1))),
    Old(10,duplicate,0,(_,inv)=>{inv.Add(new JsonArray(367,cube,3));inv.Add(new JsonArray(367,cube,2));}),
    Old(11,conflict,0,(_,inv)=>inv.Add(new JsonArray(367,cube,5))),
    Old(12,equipmentLock,0,(root,inv)=>{inv.Add(new JsonArray(367,cube,5));root["equipment_lock"]=new JsonObject{["367"]=true};}),
    Old(13,sortLock,0,(root,inv)=>{inv.Add(new JsonArray(367,cube,5));root["sort_lock"]=new JsonObject{["367"]=true};})
};
string[] blocked=[alias,wrong,locked,attributes,overflow,duplicate,conflict,equipmentLock,sortLock];
var source=new
{
    Accounts=rows.Select(r=>r.AccountId).Distinct().Select(a=>new AccountRow(a,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-fixed-migration-"+a))).ToArray(),
    Characters=rows,NextCharId=14,
    // Deliberately contradictory synthetic marker: preserve both raw claims,
    // never allow either copy to become a second legitimate spend.
    AccountFixedMaterials=new Dictionary<string,object>{[conflict]=new{Version=1,Revision=7L,
        Counts=new long[]{0,0,0,0,5,0,0,0,0,0,0,0}}}
};
Check(CharStore.LegacyGoldCube(goldCube,121)&&CharStore.AllowedBagPosition(rows[2],goldCube,121)&&
    !CharStore.AllowedBagPosition(rows[4],cube,10)&&CharStore.LockedInBag(rows[5],367)&&
    CharStore.LockedInBag(rows[11],367)&&CharStore.LockedInBag(rows[12],367),
    "actual original legacy gold alias, wrong cube position and explicit lock source contracts");
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(source));
CharStore Reopen()=>new(cfg,log,output);
CharRow Durable(int id)=>Reopen().FindCharacter(id)!;
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
JsonObject Globals()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT globals_json FROM cn100_world WHERE singleton=1",sql);
    return JsonNode.Parse((string)cmd.ExecuteScalar()!)!.AsObject();
}
CharRow RawRole(int id)
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT snapshot_json FROM cn100_characters WHERE character_id=@id",sql);
    cmd.Parameters.AddWithValue("@id",id);
    return JsonSerializer.Deserialize<CharRow>((string)cmd.ExecuteScalar()!)!;
}
bool NoFixedRows(int id)
{
    var root=JsonNode.Parse(RawRole(id).StateJson)!.AsObject();
    return root["inventory"] is JsonArray inv&&
        inv.All(n=>n is JsonArray row&&row.Count>=3&&!Fixed(row[1]!.GetValue<long>())&&
            row[0]!.GetValue<int>() is not (>=363 and <=374));
}
JsonObject Pool(string account)=>Globals()["AccountFixedMaterials"]![account]!.AsObject();
long Amount(string account,int at)=>Pool(account)["Counts"]![at]!.GetValue<long>();
long PoolRevision(string account)=>Pool(account)["Revision"]!.GetValue<long>();
Check(store.Counts()==(10,13)&&Revision()==1&&store.ValidateDb().Ok,
    "valid plus ambiguous independent accounts persist in one supported import transaction");
var global=Globals();
Check(global["AccountFixedMaterialBlocks"] is JsonObject blocks&&
    blocked.All(a=>blocks[a] is JsonValue reason&&reason.TryGetValue<string>(out var text)&&!string.IsNullOrWhiteSpace(text)),
    "all ambiguous legacy accounts have explicit persisted migration block reasons");
Check(global["AccountFixedMaterials"] is JsonObject pools&&
    pools.Count==2&&pools.ContainsKey(clean)&&pools.ContainsKey(conflict)&&
    Pool(clean)["Version"]!.GetValue<int>()==1&&Amount(clean,4)==10&&PoolRevision(clean)==0,
    "only clean canonical roles gain one actual authoritative pool; existing contradictory marker retained untouched");
Check(NoFixedRows(1)&&NoFixedRows(2)&&Held(Durable(1),cube)==10&&Held(Durable(2),cube)==10&&
    Durable(1).FixedMaterialRevision==0&&Durable(2).FixedMaterialRevision==0,
    "direct MySQL roles store no mirrored fixed counts; both immutable views read same versioned pool");
Check(rows.Skip(2).All(r=>RawRole(r.Id).StateJson==r.StateJson),
    "blocked legacy raw roles including lock/metadata/duplicate/overflow/alias untouched byte-for-byte");
long rev=Revision();
Check(Held(Durable(1),cube)==10&&Held(Durable(2),cube)==10&&Amount(clean,4)==10&&Revision()==rev,
    "additional fresh-store reopens do not re-sum or rewrite migrated pool");
var conflictBefore=Globals().ToJsonString();var conflictRaw=RawRole(11).StateJson;
Check(store.BuySeriaShopItem(store.FindCharacter(11)!,3033,1)==null&&Revision()==rev&&
    Globals().ToJsonString()==conflictBefore&&RawRole(11).StateJson==conflictRaw,
    "contradictory existing account authority and physical copy cannot both be spent");
var lockBefore=RawRole(6).StateJson;
Check(store.BuySeriaShopItem(store.FindCharacter(6)!,3033,1)==null&&Revision()==rev&&RawRole(6).StateJson==lockBefore,
    "blocked legacy original locked source still declines without mutation");
foreach(var (id,key) in new[]{(12,"equipment_lock"),(13,"sort_lock")})
{
    var before=RawRole(id).StateJson;
    Check(store.BuySeriaShopItem(store.FindCharacter(id)!,3033,1)==null&&Revision()==rev&&
        RawRole(id).StateJson==before&&Globals()["AccountFixedMaterialBlocks"]![store.FindCharacter(id)!.AccountId]!
            .GetValue<string>().Contains(key,StringComparison.Ordinal),
        "blocked legacy original fixed material lock remains protected "+key);
}
var oldAlias=store.FindCharacter(3)!;
var aliasPaid=store.BuySeriaShopItem(oldAlias,3033,1);
Check(aliasPaid!=null&&Held(Durable(3),cube)==5&&Held(Durable(4),cube)==2&&
    CharStore.GetInventory(Durable(3)).Contains((121,goldCube,7L))&&
    Globals()["AccountFixedMaterials"]![alias]==null&&Globals()["AccountFixedMaterialBlocks"]![alias]!=null,
    "blocked valid legacy alias account preserves original isolated transaction and historical gold crystal position, not silently migrated");
var stale=store.FindCharacter(2)!;
var add=store.AddInventoryItem(clean,1,cube,1);
Check(add.Row!=null&&PoolRevision(clean)==1&&Amount(clean,4)==11&&
    Held(Durable(2),cube)==11&&NoFixedRows(1)&&NoFixedRows(2),
    "ordinary shared add persists only account authority, advances version and refreshes sibling projection");
var remove=store.RemoveInventoryItem(clean,1,cube,1);
Check(remove.Ok&&PoolRevision(clean)==2&&Amount(clean,4)==10&&Held(Durable(2),cube)==10&&NoFixedRows(1)&&NoFixedRows(2),
    "ordinary shared removal restores numeric balance at a new account version without role mirror");
var current=store.FindCharacter(2)!;
Check(stale.StateJson==current.StateJson&&stale.FixedMaterialRevision==0&&current.FixedMaterialRevision==2,
    "genuine ABA: role bytes and numeric pool equal but authority version differs");
rev=Revision();string beforeStale=Globals().ToJsonString();
Check(store.BuySeriaShopItem(stale,3033,1)==null&&Revision()==rev&&Globals().ToJsonString()==beforeStale&&
    Held(Durable(1),cube)==10&&Held(Durable(2),cube)==10,
    "stale expected view cannot spend after sibling changes the account pool and restores same amount");
var paid=store.BuySeriaShopItem(store.FindCharacter(2)!,3033,1);
Check(paid!=null&&PoolRevision(clean)==3&&Amount(clean,4)==5&&Amount(clean,0)==1&&
    Held(Durable(1),cube)==5&&Held(Durable(2),color)==1&&NoFixedRows(1)&&NoFixedRows(2),
    "current exact-version normal shared original purchase spends and grants once");
var live=store.FindCharacter(2)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",BindingFlags.Instance|BindingFlags.NonPublic,null,
    [typeof(CharRow),typeof(string)],null)!;
rev=Revision();
foreach(string key in new[]{"equipment_lock","inventory_locks","sort_lock"})
{
    var raw=JsonNode.Parse(live.StateJson)!.AsObject();
    raw[key]=new JsonObject{["367"]=true};
    Check(commit.Invoke(store,[live,raw.ToJsonString()])==null&&Revision()==rev&&
        !CharStore.LockedInBag(Durable(2),367)&&Amount(clean,4)==5,
        "unverified new fixed pool metadata mutation rejects rather than introduce per-role lock bypass "+key);
}
Check(store.DeleteCharacter(clean,1)&&Amount(clean,4)==5&&PoolRevision(clean)==3&&
    Held(Durable(2),cube)==5&&NoFixedRows(2),
    "removing one actual synthetic role preserves the shared account material balance independently");
Check(store.DeleteCharacter(clean,2)&&Amount(clean,4)==5&&Amount(clean,0)==1&&PoolRevision(clean)==3,
    "retiring the last synthetic role does not debit the account-owned pool");
var born=store.CreateCharacter(clean,"迁移新审",0,0,0);
Check(born!=null&&Held(born,cube)==5&&Held(born,color)==1&&born.FixedMaterialRevision==3&&
    NoFixedRows(born.Id)&&PoolRevision(clean)==3,
    "actual new role inherits shared balance after all old roles retire without copying authority");
Check(blocked.All(a=>Globals()["AccountFixedMaterialBlocks"]![a]!=null)&&
    Amount(conflict,4)==5&&PoolRevision(conflict)==7&&RawRole(11).StateJson==conflictRaw,
    "all unresolved migration blocks remain durable; contradictory account data retained without loss");
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"real isolated MySQL validates, no local fallback");
Console.WriteLine($"Native fixed material migration MySQL: {checks} actual assertions.");
