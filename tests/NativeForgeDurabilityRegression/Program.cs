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
const uint Energy=3326;
const uint Furnace=490021327;
const int Bag=9, Worn=65536+11;
CharRow Fixture(int key,int? durability)
{
    var state=new JsonObject();
    if(durability.HasValue)state["durability"]=new JsonObject{[key.ToString()]=durability.Value};
    return new CharRow(1,"synthetic-forge",0,"锻造审",100,0,state.ToJsonString());
}
Check(RepairCatalog.MaxDurability((int)Weapon)==48 &&
    EquipmentMetadata.WornSlot(Weapon)==11 && EquipmentMetadata.Level(Weapon)==100 &&
    EquipmentMetadata.Rarity(Weapon)==6,"real level100 light sword metadata and 48 durability");
foreach(int key in new[]{Bag,Worn})
{
    Check(CharStore.ForgeDurabilityReady(Fixture(key,48),Weapon,key),"full durability key "+key);
    Check(!CharStore.ForgeDurabilityReady(Fixture(key,47),Weapon,key),"damaged durability key "+key);
    Check(!CharStore.ForgeDurabilityReady(Fixture(key,0),Weapon,key),"zero durability key "+key);
    Check(CharStore.GetDurabilityFor(Fixture(key,null),(int)Weapon,key)==48 &&
        CharStore.ForgeDurabilityReady(Fixture(key,null),Weapon,key),"legacy missing record remains full key "+key);
    Check(CharStore.GetDurabilityFor(Fixture(key,49),(int)Weapon,key)==48 &&
        CharStore.ForgeDurabilityReady(Fixture(key,49),Weapon,key),"existing bounded read semantics key "+key);
}
Check(RepairCatalog.MaxDurability(400330435)==0 && CharStore.ForgeDurabilityReady(Fixture(Bag,0),400330435,Bag),
    "new gate leaves existing no-repair metadata policy alone");
Check(WeaponCraftCN.Energy==Energy && WeaponCraftCN.Furnace(Furnace),
    "actual ordinary energy and portable furnace templates");
int ordinaryCost=WeaponCraftCN.Cost(Fixture(Bag,48),Weapon,0,false);
Check(ordinaryCost==71,"actual level100 rarity6 ordinary first-rank cost (51 x 1.4, truncated): "+ordinaryCost);
int portableCost=WeaponCraftCN.Cost(Fixture(Bag,48),Weapon,0,true);
Check(portableCost==1,"actual portable first-rank cost: "+portableCost);
Check(WeaponCraftCN.Success[0]==10000,"deterministic first rank");
Console.WriteLine($"Native forge durability: {checks} pure assertions.");
if(args.Length==0)return;
if(args is not ["--mysql"])throw new InvalidOperationException("Use no argument for pure checks or --mysql for the isolated real C430 regression.");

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
string output=Path.GetFullPath(Path.Combine("artifacts","native-forge-durability-mysql",db.Database));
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
byte[] Frame(byte list,ushort slot,uint weapon,ushort source,bool portable)
{
    var body=new byte[14];
    body[0]=list;
    BitConverter.GetBytes(slot).CopyTo(body,1);
    BitConverter.GetBytes(weapon).CopyTo(body,3);
    BitConverter.GetBytes(source).CopyTo(body,7);
    body[^1]=portable?(byte)1:(byte)0; // no display name
    return body;
}
(byte Class,ushort Op,byte[] Body)[] Send(GameSession s,byte[] body)
{
    var stream=(MemoryStream)s.Stream!;
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-forge-audit",(ushort)430,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
const string account="forgeqa";
Check(store.CreateAccount(account,"synthetic-forge-audit-only"),"synthetic account");
var row=store.CreateCharacter(account,"锻造审",0,0,1) ??
    throw new InvalidOperationException("Synthetic role creation failed.");
row=store.SetLevel(account,row.Id,100)!;
row=store.SetTutorialFinished(account,row.Id)!;
var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=11,Area=1,X=1233,Y=198,
    Stream=new MemoryStream(),GamePort=10019};
Apply(s,row);
if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("Synthetic session registration failed.");
try
{
    foreach(bool portable in new[]{false,true})
    foreach(bool worn in new[]{false,true})
    {
        uint material=portable?Furnace:Energy;
        ushort source=(ushort)Enumerable.Range(65,304).First(i=>CharStore.AllowedBagPosition(s.Selected!,material,i));
        int key=worn?Worn:Bag;
        byte list=worn?(byte)3:(byte)0;
        ushort position=worn?(ushort)12:(ushort)Bag;
        int cost=WeaponCraftCN.Cost(s.Selected!,Weapon,0,portable);
        int stock=portable?1:100;
        CharRow Reset(int? durability)
        {
            return Set(s.Selected!,r=>{
                r["inventory"]=worn ? new JsonArray(new JsonArray(source,material,stock)) :
                    new JsonArray(new JsonArray(Bag,Weapon,1),new JsonArray(source,material,stock));
                r["equipment"]=worn ? new JsonArray(new JsonArray(11,Weapon)) : new JsonArray();
                r["completed_quests"]=new JsonArray(3616);
                r["durability"]=durability.HasValue?new JsonObject{[key.ToString()]=durability.Value}:new JsonObject();
                r.Remove("equipment_craft");
            });
        }
        string label=(portable?"portable":"ordinary")+" "+(worn?"worn":"bag");
        Check(cost==(portable?1:71) && cost<=stock,label+" eligible target and matching source");
        foreach(int damaged in new[]{47,0})
        {
            Apply(s,Reset(damaged));
            var before=Reload().FindCharacter(row.Id)!;
            long rev=Revision();
            Check(CharStore.GetDurabilityFor(before,(int)Weapon,key)==damaged,label+" persisted damaged fixture "+damaged);
            var rejected=Send(s,Frame(list,position,Weapon,source,portable));
            Check(rejected.Any(x=>x.Class==1&&x.Op==430&&x.Body.SequenceEqual(Packets.Fail(20))) &&
                Reload().FindCharacter(row.Id)==before && Revision()==rev && s.Selected==before,
                label+" damaged "+damaged+" real C430 rejects without write");
        }
        foreach(int? durability in new int?[]{48,null})
        {
            Apply(s,Reset(durability));
            var ready=s.Selected!;
            long rev=Revision();
            var accepted=Send(s,Frame(list,position,Weapon,source,portable));
            var after=Reload().FindCharacter(row.Id)!;
            var ack=new List<byte>{1};
            Wire.PutU16(ack,source);
            Wire.PutU32(ack,(uint)(stock-cost));
            ack.AddRange(new byte[]{0,0,1,list});
            Wire.PutU16(ack,position);
            Check(accepted.Any(x=>x.Class==1&&x.Op==430&&x.Body.SequenceEqual(ack)) &&
                CharStore.GetCraftState(after).GetValueOrDefault(key) is {Item:Weapon,Forge:1} &&
                (stock==cost ? !CharStore.GetInventory(after).Any(i=>i.Slot==source) :
                    CharStore.GetInventory(after).Any(i=>i.Slot==source&&i.ItemId==material&&i.Count==stock-cost)) &&
                CharStore.GetDurabilityFor(after,(int)Weapon,key)==48 &&
                CharStore.GetGold(after)==CharStore.GetGold(ready) &&
                (worn ? CharStore.GetEquipment(after).Any(i=>i.EquipSlot==11&&i.ItemId==Weapon) :
                    CharStore.GetInventory(after).Any(i=>i.Slot==Bag&&i.ItemId==Weapon&&i.Count==1)) &&
                Revision()==rev+1,
                label+" "+(durability.HasValue?"full":"legacy default")+" succeeds with one real material commit");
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
Console.WriteLine($"Native forge durability pure + real C430/MySQL: {checks} assertions passed (no original client/listener).");
