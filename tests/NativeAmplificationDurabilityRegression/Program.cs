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
const uint Weapon=101040585, Necklace=100300079;
const uint Crystal=3242, Machine=490023466, Ticket=8233;
const int Bag=9, StartingGold=1000000, PaidPrice=739200, AccessoryPrice=138600;
Check(RepairCatalog.MaxDurability((int)Weapon)==48 &&
    EquipmentMetadata.WornSlot(Weapon)==11 && EquipmentMetadata.Level(Weapon)==100 &&
    EquipmentMetadata.Rarity(Weapon)==6,"actual native light sword and durability48");
Check(RepairCatalog.Rule((int)Necklace)==null && WeaponCraftCN.UpgradeGrade(Necklace)==90 &&
    EquipmentMetadata.Level(Necklace)==85 && EquipmentMetadata.Rarity(Necklace)==6,
    "previous actual repairless necklace grade90");
var rules=EquipmentCraftCatalog.Data.Value;
int Round(float f)=>(int)(f+0.5f);
Check(rules.Cost100[4]==92400 &&
    Round(Round(rules.Cost100[4]*rules.Type[0])*rules.Rarity100[6])==PaidPrice,
    "actual level100 rarity6 ordinary amplification gold 739200");
Check(rules.Rows[0][14]==Crystal && rules.Rows[0][15]==1 && rules.Rows[0][8]==0,
    "actual first ordinary/portable weapon rank costs one crystal and failure zero");
Check(CharStore.PortableAmplifier(Machine) && !rules.Tickets.ContainsKey(Machine) &&
    FestivalSupplies.EventOf(Machine)==0,
    "actual non-event portable amplifier kept separate from fixed tickets");
Check(rules.Tickets[Ticket].SequenceEqual(new[]{3,100,1,100}),
    "actual fixed +3 ticket separate deterministic qualification");
var plain=new CharRow(1,"synthetic-amplification",0,"增幅审",100,0,"{}");
Check(CharStore.ForgeDurabilityReady(plain,Necklace,Bag) &&
    Round(Round(rules.Cost[90]*rules.Type[7])*rules.Rarity[6])==AccessoryPrice,
    "repairless grade fallback and price preserved");
Console.WriteLine($"Native amplification durability: {checks} pure assertions.");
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
string output=Path.GetFullPath(Path.Combine("artifacts","native-amplification-durability-mysql",db.Database));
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
    body[0]=1; // ordinary amplification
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
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-amplification-durability",(ushort)80,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
const string account="amplifydurqa";
Check(store.CreateAccount(account,"synthetic-amplification-durability-only"),"synthetic account");
var row=store.CreateCharacter(account,"增幅审",0,0,1) ??
    throw new InvalidOperationException("Synthetic role creation failed.");
row=store.SetLevel(account,row.Id,100)!;
row=store.SetTutorialFinished(account,row.Id)!;
var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=41,Area=1,X=789,Y=105,
    Stream=new MemoryStream(),GamePort=10019};
Apply(s,row);
if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("Synthetic session registration failed.");
try
{
    var slots=new Dictionary<uint,ushort>();
    foreach(uint material in new[]{Crystal,Machine,Ticket})
    {
        ushort source=(ushort)Enumerable.Range(65,304).First(i=>CharStore.AllowedBagPosition(s.Selected!,material,i));
        slots[material]=source;
        Check(CharStore.AllowedBagPosition(s.Selected!,material,source),"actual material slot "+material);
    }
    void Run(uint item,uint material,bool worn,int? durability,int type,bool allow,
        byte rank,int cost,string label)
    {
        int part=EquipmentMetadata.WornSlot(item),key=worn?65536+part:Bag;
        byte list=worn?(byte)3:(byte)0;
        ushort position=worn?(ushort)CharStore.ActorSlotForEquipSlot(part):(ushort)Bag;
        ushort source=slots[material];
        int stock=material==Crystal?10:1;
        Apply(s,Set(s.Selected!,r=>{
            var bag=new JsonArray();
            if(!worn)bag.Add(new JsonArray(Bag,item,1));
            bag.Add(new JsonArray(source,material,stock));
            r["inventory"]=bag;
            r["equipment"]=worn?new JsonArray(new JsonArray(part,item)):new JsonArray();
            r["completed_quests"]=new JsonArray(3223);
            r["gold"]=StartingGold;
            r["durability"]=durability.HasValue?new JsonObject{[key.ToString()]=durability.Value}:new JsonObject();
            r["equipment_craft"]=new JsonObject{[key.ToString()]=System.Text.Json.JsonSerializer.SerializeToNode(
                new CharStore.CraftState(item,Type:type,Value:type==0?0:17))};
        }));
        var before=Reload().FindCharacter(row.Id)!;
        long rev=Revision();
        var originalWear=CharStore.GetDurabilityFor(before,(int)item,key);
        Check(CharStore.GetCraftState(before).GetValueOrDefault(key) is {Upgrade:0} &&
            CharStore.GetInventory(before).Any(i=>i.Slot==source&&i.ItemId==material&&i.Count==stock) &&
            originalWear==(durability??RepairCatalog.MaxDurability((int)item)),label+" actual durable fixture");
        var frames=Send(s,Frame(list,position,item,source));
        var after=Reload().FindCharacter(row.Id)!;
        if(!allow)
        {
            Check(frames.Any(x=>x.Class==1&&x.Op==80&&x.Body.SequenceEqual(Packets.Fail(19))) &&
                after==before && Revision()==rev && s.Selected==before,label+" rejected without write");
            return;
        }
        var ack=new List<byte>{1,1};
        Wire.PutU16(ack,source);
        Wire.PutU32(ack,(uint)(stock-1));
        Wire.PutU16(ack,ushort.MaxValue);
        ack.AddRange(new byte[]{0,0,0,rank,list});
        Wire.PutU16(ack,position);
        Wire.PutU16(ack,ushort.MaxValue);
        Wire.PutU16(ack,ushort.MaxValue);
        Wire.PutU32(ack,0);
        ack.AddRange(new byte[2]);
        var craft=CharStore.GetCraftState(after).GetValueOrDefault(key);
        Check(frames.Any(x=>x.Class==1&&x.Op==80&&x.Body.SequenceEqual(ack)) &&
            craft is not null && craft.Item==item && craft.Type==type && craft.Value==17 && craft.Upgrade==rank &&
            (stock==1 ? !CharStore.GetInventory(after).Any(i=>i.Slot==source):
                CharStore.GetInventory(after).Any(i=>i.Slot==source&&i.ItemId==material&&i.Count==stock-1)) &&
            CharStore.GetGold(after)==StartingGold-cost && CharStore.GetDurabilityFor(after,(int)item,key)==originalWear &&
            (worn?CharStore.GetEquipment(after).Any(i=>i.EquipSlot==part&&i.ItemId==item):
                CharStore.GetInventory(after).Any(i=>i.Slot==Bag&&i.ItemId==item&&i.Count==1)) &&
            Revision()==rev+1,label+" actual original ACK/attribute/material/coin commit");
    }
    foreach(uint material in new[]{Crystal,Machine})
    foreach(bool worn in new[]{false,true})
    {
        string label=(material==Crystal?"ordinary":"portable")+(worn?" worn":" bag");
        int cost=material==Crystal?PaidPrice:0;
        Run(Weapon,material,worn,47,1,false,0,0,label+" damaged");
        Run(Weapon,material,worn,0,1,false,0,0,label+" broken");
        Run(Weapon,material,worn,48,1,true,1,cost,label+" full");
        Run(Weapon,material,worn,null,1,true,1,cost,label+" old missing durability");
    }
    Run(Weapon,Crystal,false,48,0,false,0,0,"original unamplified Type0 rejected");
    Run(Weapon,Machine,true,48,0,false,0,0,"portable original unamplified Type0 rejected");
    Run(Weapon,Ticket,false,47,1,true,3,0,"fixed ticket old damaged eligibility unchanged");
    Run(Necklace,Crystal,false,null,1,true,1,AccessoryPrice,"repairless standard grade fallback unchanged");
}
finally
{
    online.TryRemove(row.Id,out _);
    s.Stream!.Dispose();
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "real MySQL-only world validates");
Console.WriteLine($"Native amplification durability pure + real C80/MySQL: {checks} assertions passed (no original client/listener).");
