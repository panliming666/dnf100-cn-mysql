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
const uint Cube=3037;
const uint Machine=490021325;
const int Bag=9, Worn=65536+11;
const int StartingGold=1000000, PaidPrice=354600;
CharRow Fixture(int key,int? durability)
{
    var state=new JsonObject();
    if(durability.HasValue)state["durability"]=new JsonObject{[key.ToString()]=durability.Value};
    return new CharRow(1,"synthetic-reinforce",0,"强化审",100,0,state.ToJsonString());
}
Check(RepairCatalog.MaxDurability((int)Weapon)==48 &&
    EquipmentMetadata.WornSlot(Weapon)==11 && EquipmentMetadata.Level(Weapon)==100 &&
    EquipmentMetadata.Rarity(Weapon)==6,"actual level100 light sword metadata and 48 durability");
Check(KiriUpgrade.ClearCube==Cube && KiriUpgrade.Cubes[0]==10,"actual ordinary +0 material quantity");
Check(KiriUpgrade.Price(Weapon,0,false)==PaidPrice,
    "actual level100 rarity6 ordinary first-rank price: "+KiriUpgrade.Price(Weapon,0,false));
Check(PortableReinforcement.Machine(Machine),"actual portable reinforcement machine");
Check(PortableReinforcement.Steps[0].WeaponFail==0,"deterministic first rank");
foreach(int key in new[]{Bag,Worn})
{
    Check(CharStore.ForgeDurabilityReady(Fixture(key,48),Weapon,key),"shared full durability key "+key);
    Check(!CharStore.ForgeDurabilityReady(Fixture(key,47),Weapon,key),"shared damaged durability key "+key);
    Check(!CharStore.ForgeDurabilityReady(Fixture(key,0),Weapon,key),"shared zero durability key "+key);
    Check(CharStore.ForgeDurabilityReady(Fixture(key,null),Weapon,key),"shared legacy default key "+key);
}
Check(RepairCatalog.MaxDurability(400330435)==0 && CharStore.ForgeDurabilityReady(Fixture(Bag,0),400330435,Bag),
    "shared gate leaves old no-repair metadata policy alone");
Console.WriteLine($"Native reinforcement durability: {checks} pure assertions.");
if(args.Length==0)return;
if(args is not ["--mysql"])throw new InvalidOperationException("Use no argument for pure checks or --mysql for the isolated real C80 regression.");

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
string output=Path.GetFullPath(Path.Combine("artifacts","native-reinforce-durability-mysql",db.Database));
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
byte[] Frame(byte list,ushort slot,uint weapon,ushort source)
{
    var body=new byte[20];
    body[0]=0; // ordinary method
    body[1]=list;
    BitConverter.GetBytes(slot).CopyTo(body,2);
    BitConverter.GetBytes(weapon).CopyTo(body,4);
    BitConverter.GetBytes(source).CopyTo(body,8);
    BitConverter.GetBytes(ushort.MaxValue).CopyTo(body,10); // no protection
    // display-name size and remaining four protocol bytes are zero
    return body;
}
(byte Class,ushort Op,byte[] Body)[] Send(GameSession s,byte[] body)
{
    var stream=(MemoryStream)s.Stream!;
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-reinforce-audit",(ushort)80,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
const string account="reinforceqa";
Check(store.CreateAccount(account,"synthetic-reinforce-audit-only"),"synthetic account");
var row=store.CreateCharacter(account,"强化审",0,0,1) ??
    throw new InvalidOperationException("Synthetic role creation failed.");
row=store.SetLevel(account,row.Id,100)!;
row=store.SetTutorialFinished(account,row.Id)!;
var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=39,Area=0,X=2701,Y=156,
    Stream=new MemoryStream(),GamePort=10019};
Apply(s,row);
if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("Synthetic session registration failed.");
try
{
    foreach(bool portable in new[]{false,true})
    foreach(bool worn in new[]{false,true})
    {
        uint material=portable?Machine:Cube;
        ushort source=portable?
            (ushort)Enumerable.Range(65,304).First(i=>CharStore.AllowedBagPosition(s.Selected!,material,i)):(ushort)367;
        int key=worn?Worn:Bag;
        byte list=worn?(byte)3:(byte)0;
        ushort position=worn?(ushort)12:(ushort)Bag;
        int stock=portable?1:100;
        int cost=portable?1:10;
        CharRow Reset(int? durability)
        {
            return Set(s.Selected!,r=>{
                r["inventory"]=worn ? new JsonArray(new JsonArray(source,material,stock)) :
                    new JsonArray(new JsonArray(Bag,Weapon,1),new JsonArray(source,material,stock));
                r["equipment"]=worn ? new JsonArray(new JsonArray(11,Weapon)) : new JsonArray();
                r["completed_quests"]=new JsonArray(3156);
                r["durability"]=durability.HasValue?new JsonObject{[key.ToString()]=durability.Value}:new JsonObject();
                r["gold"]=StartingGold;
                r.Remove("equipment_craft");
            });
        }
        string label=(portable?"portable":"ordinary")+" "+(worn?"worn":"bag");
        Check(CharStore.AllowedBagPosition(s.Selected!,material,source),label+" existing valid material position");
        foreach(int damaged in new[]{47,0})
        {
            Apply(s,Reset(damaged));
            var before=Reload().FindCharacter(row.Id)!;
            long rev=Revision();
            Check(CharStore.GetDurabilityFor(before,(int)Weapon,key)==damaged,label+" persisted damaged fixture "+damaged);
            var rejected=Send(s,Frame(list,position,Weapon,source));
            Check(rejected.Any(x=>x.Class==1&&x.Op==80&&x.Body.SequenceEqual(Packets.Fail(19))) &&
                Reload().FindCharacter(row.Id)==before && Revision()==rev && s.Selected==before,
                label+" damaged "+damaged+" real C80 rejects without write");
        }
        foreach(int? durability in new int?[]{48,null})
        {
            Apply(s,Reset(durability));
            long rev=Revision();
            var accepted=Send(s,Frame(list,position,Weapon,source));
            var after=Reload().FindCharacter(row.Id)!;
            var ack=new List<byte>{1,0};
            Wire.PutU16(ack,source);
            Wire.PutU32(ack,(uint)(stock-cost));
            Wire.PutU16(ack,ushort.MaxValue);
            ack.AddRange(new byte[]{0,0,0,1,list});
            Wire.PutU16(ack,position);
            Wire.PutU16(ack,ushort.MaxValue);
            Wire.PutU16(ack,ushort.MaxValue);
            Wire.PutU32(ack,0);
            ack.AddRange(new byte[2]);
            Check(accepted.Any(x=>x.Class==1&&x.Op==80&&x.Body.SequenceEqual(ack)) &&
                CharStore.GetCraftState(after).GetValueOrDefault(key) is {Item:Weapon,Upgrade:1} &&
                (stock==cost ? !CharStore.GetInventory(after).Any(i=>i.Slot==source) :
                    CharStore.GetInventory(after).Any(i=>i.Slot==source&&i.ItemId==material&&i.Count==stock-cost)) &&
                CharStore.GetDurabilityFor(after,(int)Weapon,key)==48 &&
                CharStore.GetGold(after)==StartingGold-(portable?0:PaidPrice) &&
                (worn ? CharStore.GetEquipment(after).Any(i=>i.EquipSlot==11&&i.ItemId==Weapon) :
                    CharStore.GetInventory(after).Any(i=>i.Slot==Bag&&i.ItemId==Weapon&&i.Count==1)) &&
                Revision()==rev+1,
                label+" "+(durability.HasValue?"full":"legacy default")+" succeeds with one real payment commit");
        }
    }
}
finally
{
    online.TryRemove(row.Id,out _);
    s.Stream!.Dispose();
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "real MySQL-only world validates");
Console.WriteLine($"Native reinforcement durability pure + real C80/MySQL: {checks} assertions passed (no original client/listener).");
