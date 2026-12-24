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
const uint Known=100300079, Unknown=24178;
const uint Crystal=3242;
const int Bag=9, Worn=65536+21;
const int StartingGold=1000000, PaidPrice=138600;
CharRow Fixture()=>new CharRow(1,"synthetic-amplification",0,"增幅审",85,0,"{}");
Check(EquipmentMetadata.WornSlot(Known)==21 && EquipmentMetadata.Level(Known)==85 &&
    EquipmentMetadata.Rarity(Known)==6 && RepairCatalog.Rule((int)Known)==null &&
    WeaponCraftCN.UpgradeGrade(Known)==90 && WeaponCraftCN.AllowAmp(Fixture(),Known),
    "actual native 85-level rarity6 necklace has no repair row but grade90 and no amplification prohibition");
Check(EquipmentMetadata.WornSlot(Unknown)==23 && EquipmentMetadata.Level(Unknown)==68 &&
    RepairCatalog.Rule((int)Unknown)==null && WeaponCraftCN.UpgradeGrade(Unknown)==-1,
    "known ring fixture genuinely lacks both native grade sources");
var cfgRules=EquipmentCraftCatalog.Data.Value;
int actor=CharStore.ActorSlotForEquipSlot(21), kind=actor-(actor>24?13:12);
int Round(float f)=>(int)(f+.5f);
Check(actor==19 && cfgRules.Cost[90]==66000 &&
    Round(Round(cfgRules.Cost[90]*cfgRules.Type[kind])*cfgRules.Rarity[6])==PaidPrice,
    "actual below96 accessory grade90 price using existing table: 138600");
Check(cfgRules.Rows[0][14]==3242 && cfgRules.Rows[0][15]==1 &&
    cfgRules.Rows[0][9]==0,"actual first-rank crystal cost and certain success");
Check(RepairCatalog.Rule(101040585)?.Grade==105 && EquipmentMetadata.Level(101040585)==100,
    "existing high-level and repair-grade equipment metadata unchanged");
Console.WriteLine($"Native amplification grade: {checks} pure assertions.");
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
string output=Path.GetFullPath(Path.Combine("artifacts","native-amplification-grade-mysql",db.Database));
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
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-amplification-audit",(ushort)80,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames.ToArray();
}
const string account="amplificationqa";
Check(store.CreateAccount(account,"synthetic-amplification-audit-only"),"synthetic account");
var row=store.CreateCharacter(account,"增幅审",0,0,1) ??
    throw new InvalidOperationException("Synthetic role creation failed.");
row=store.SetLevel(account,row.Id,85)!;
row=store.SetTutorialFinished(account,row.Id)!;
var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
    AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=41,Area=1,X=789,Y=105,
    Stream=new MemoryStream(),GamePort=10019};
Apply(s,row);
if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("Synthetic session registration failed.");
try
{
    ushort source=(ushort)Enumerable.Range(65,304).First(i=>CharStore.AllowedBagPosition(s.Selected!,Crystal,i));
    Check(CharStore.AllowedBagPosition(s.Selected!,Crystal,source),"actual native crystal slot");
    CharRow Reset(uint item,bool worn,int gold,int count)
    {
        int part=EquipmentMetadata.WornSlot(item);
        int key=worn?65536+part:Bag;
        return Set(s.Selected!,r=>{
            var bag=new JsonArray();
            if(!worn)bag.Add(new JsonArray(Bag,item,1));
            if(count>0)bag.Add(new JsonArray(source,Crystal,count));
            r["inventory"]=bag;
            r["equipment"]=worn?new JsonArray(new JsonArray(part,item)):new JsonArray();
            r["completed_quests"]=new JsonArray(3223);
            r["gold"]=gold;
            r.Remove("durability");
            r["equipment_craft"]=new JsonObject{[key.ToString()]=System.Text.Json.JsonSerializer.SerializeToNode(
                new CharStore.CraftState(item,Type:1,Value:17))};
        });
    }
    void Reject(uint item,bool worn,int gold,int count,string label)
    {
        Apply(s,Reset(item,worn,gold,count));
        var before=Reload().FindCharacter(row.Id)!;
        long rev=Revision();
        ushort target=worn?(ushort)CharStore.ActorSlotForEquipSlot(EquipmentMetadata.WornSlot(item)):(ushort)Bag;
        var bytes=Frame(worn?(byte)3:(byte)0,target,item,source);
        if(count==0)BitConverter.GetBytes(ushort.MaxValue).CopyTo(bytes,8); // actual default material request
        var result=Send(s,bytes);
        Check(result.Any(x=>x.Class==1&&x.Op==80&&x.Body.SequenceEqual(Packets.Fail(19))) &&
            Reload().FindCharacter(row.Id)==before && Revision()==rev && s.Selected==before,
            label+" real C80 rejection leaves whole role and world unchanged");
    }
    Reject(Unknown,false,StartingGold,10,"no native grade source");
    Reject(Known,false,PaidPrice-1,10,"insufficient gold");
    Reject(Known,false,StartingGold,0,"insufficient crystal");
    foreach(bool worn in new[]{false,true})
    {
        int key=worn?Worn:Bag;
        byte list=worn?(byte)3:(byte)0;
        ushort position=worn?(ushort)19:(ushort)Bag;
        Apply(s,Reset(Known,worn,StartingGold,10));
        long rev=Revision();
        var accepted=Send(s,Frame(list,position,Known,source));
        var after=Reload().FindCharacter(row.Id)!;
        var ack=new List<byte>{1,1};
        Wire.PutU16(ack,source);
        Wire.PutU32(ack,9);
        Wire.PutU16(ack,ushort.MaxValue);
        ack.AddRange(new byte[]{0,0,0,1,list});
        Wire.PutU16(ack,position);
        Wire.PutU16(ack,ushort.MaxValue);
        Wire.PutU16(ack,ushort.MaxValue);
        Wire.PutU32(ack,0);
        ack.AddRange(new byte[2]);
        var craft=CharStore.GetCraftState(after).GetValueOrDefault(key);
        Check(accepted.Any(x=>x.Class==1&&x.Op==80&&x.Body.SequenceEqual(ack)) &&
            craft is {Item:Known,Type:1,Value:17,Upgrade:1} &&
            CharStore.GetInventory(after).Any(i=>i.Slot==source&&i.ItemId==Crystal&&i.Count==9) &&
            CharStore.GetGold(after)==StartingGold-PaidPrice &&
            (worn ? CharStore.GetEquipment(after).Any(i=>i.EquipSlot==21&&i.ItemId==Known) :
                CharStore.GetInventory(after).Any(i=>i.Slot==Bag&&i.ItemId==Known&&i.Count==1)) &&
            Revision()==rev+1,
            (worn?"worn":"bag")+" repairless native grade pays exactly 138600 gold and one crystal in one C80 commit");
    }
}
finally
{
    online.TryRemove(row.Id,out _);
    s.Stream!.Dispose();
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(output,"state","store.json")),
    "real MySQL-only world validates");
Console.WriteLine($"Native amplification grade pure + real C80/MySQL: {checks} assertions passed (no original client/listener).");
