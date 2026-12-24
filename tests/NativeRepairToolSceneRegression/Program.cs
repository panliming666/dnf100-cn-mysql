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
const uint Weapon=101040585;
const uint Ordinary=10162253, LostLand=10093456;
const int Bag=9, Worn=65536+11, StartingGold=12345;
bool Scene(string phase,uint dungeon,uint map,bool dead)=>
    GameServer.RepairToolSceneReady(new GameSession{Phase=phase,DungeonId=dungeon,MapId=map,PlayerDead=dead});
Check(CharStore.RepairTool(Ordinary) && CharStore.RepairTool(LostLand) &&
    !CharStore.RepairTool(Ordinary+1),"exact original repair coupon IDs");
Check(RepairCatalog.MaxDurability((int)Weapon)==48 &&
    EquipmentMetadata.WornSlot(Weapon)==11,"actual repairable weapon template");
Check(Scene("Town",0,0,false),"existing town path");
Check(Scene("Town",4000,1,true),"town ignores stale dungeon scene fields, as before");
Check(Scene("Dungeon",4000,1,false),"loaded living dungeon");
Check(!Scene("Dungeon",4000,0,false),"unloaded map");
Check(!Scene("Dungeon",0,1,false),"no active dungeon");
Check(!Scene("Dungeon",4000,1,true),"dead player");
Check(!Scene("DungeonSelect",4000,1,false),"non-dungeon phase");
Console.WriteLine($"Native repair tool scene: {checks} pure assertions.");
if(args.Length==0)return;
if(args is not ["--mysql"])throw new InvalidOperationException("Use no argument for pure checks or --mysql for the isolated real C23 regression.");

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
string output=Path.GetFullPath(Path.Combine("artifacts","native-repair-tool-scene-mysql",db.Database));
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
byte[] Frame(byte list,ushort slot,ushort source)
{
    var body=new byte[8];
    body[0]=list;
    BitConverter.GetBytes(slot).CopyTo(body,1);
    BitConverter.GetBytes(source).CopyTo(body,3);
    // automatic=0, quick=0 (single selected voucher repair)
    return body;
}
(byte Class,ushort Op,byte[] Body)[] Send(GameSession s,byte[] body)
{
    var stream=(MemoryStream)s.Stream!;
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-repair-tool-audit",(ushort)23,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
const string account="repairtoolqa";
Check(store.CreateAccount(account,"synthetic-repair-tool-audit-only"),"synthetic account");
var row=store.CreateCharacter(account,"修理审",0,0,1) ??
    throw new InvalidOperationException("Synthetic role creation failed.");
row=store.SetLevel(account,row.Id,100)!;
row=store.SetTutorialFinished(account,row.Id)!;
var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,
    Stream=new MemoryStream(),GamePort=10019};
Apply(s,row);
if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("Synthetic session registration failed.");
try
{
    var positions=new Dictionary<uint,ushort>();
    foreach(uint item in new[]{Ordinary,LostLand})
    {
        ushort source=(ushort)Enumerable.Range(65,304).First(i=>CharStore.AllowedBagPosition(s.Selected!,item,i));
        positions[item]=source;
        Check(CharStore.AllowedBagPosition(s.Selected!,item,source),"native coupon slot "+item);
    }
    void Run(uint coupon,string phase,uint dungeon,uint map,bool dead,bool worn,bool allow,string label)
    {
        ushort source=positions[coupon];
        int key=worn?Worn:Bag;
        byte list=worn?(byte)3:(byte)0;
        ushort target=worn?(ushort)12:(ushort)Bag;
        Apply(s,Set(s.Selected!,r=>{
            r["inventory"]=worn?new JsonArray(new JsonArray(source,coupon,1)):
                new JsonArray(new JsonArray(Bag,Weapon,1),new JsonArray(source,coupon,1));
            r["equipment"]=worn?new JsonArray(new JsonArray(11,Weapon)):new JsonArray();
            r["durability"]=new JsonObject{[key.ToString()]=20};
            r["gold"]=StartingGold;
            r.Remove("equipment_craft");
        }));
        s.Phase=phase;s.DungeonId=dungeon;s.MapId=map;s.PlayerDead=dead;
        var before=Reload().FindCharacter(row.Id)!;
        long rev=Revision();
        Check(CharStore.GetDurabilityFor(before,(int)Weapon,key)==20 &&
            CharStore.GetInventory(before).Any(i=>i.Slot==source&&i.ItemId==coupon&&i.Count==1),
            label+" durable fixture");
        var frames=Send(s,Frame(list,target,source));
        var after=Reload().FindCharacter(row.Id)!;
        if(!allow)
        {
            Check(frames.Any(x=>x.Class==1&&x.Op==23&&x.Body.SequenceEqual(Packets.Fail(17))) &&
                after==before && Revision()==rev && s.Selected==before,
                label+" rejected no inventory, durability, gold or revision change");
            return;
        }
        Check(frames.Any(x=>x.Class==1&&x.Op==23&&x.Body.SequenceEqual(Packets.RepairSuccess(StartingGold,list,target))) &&
            !CharStore.GetInventory(after).Any(i=>i.Slot==source) &&
            CharStore.GetDurabilityFor(after,(int)Weapon,key)==48 &&
            CharStore.GetGold(after)==StartingGold &&
            (worn?CharStore.GetEquipment(after).Any(i=>i.EquipSlot==11&&i.ItemId==Weapon):
                CharStore.GetInventory(after).Any(i=>i.Slot==Bag&&i.ItemId==Weapon&&i.Count==1)) &&
            Revision()==rev+1,
            label+" success full durability and one committed consumed coupon");
    }
    Run(Ordinary,"Town",0,0,false,false,true,"ordinary town bag");
    Run(Ordinary,"Dungeon",4000,1,false,true,true,"ordinary loaded dungeon worn");
    Run(LostLand,"Dungeon",4000,1,false,false,true,"Lost Land loaded dungeon bag");
    Run(LostLand,"Dungeon",4000,1,false,true,true,"Lost Land loaded dungeon worn");
    foreach(uint item in new[]{Ordinary,LostLand})
    {
        Run(item,"Dungeon",4000,0,false,false,false,item+" map not loaded");
        Run(item,"Dungeon",4000,1,true,true,false,item+" dead in dungeon");
    }
    Run(Ordinary,"Dungeon",0,1,false,false,false,"ordinary no active dungeon");
    Run(LostLand,"Dungeon",1,1,false,false,false,"Lost Land wrong active dungeon");
    Run(LostLand,"Town",0,0,false,false,false,"Lost Land coupon in town");
    Run(Ordinary,"DungeonSelect",4000,1,false,false,false,"ordinary dungeon selection");
}
finally
{
    online.TryRemove(row.Id,out _);
    s.Stream!.Dispose();
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "real MySQL-only world validates");
Console.WriteLine($"Native repair tool scene pure + real C23/MySQL: {checks} assertions passed (no original client/listener).");
