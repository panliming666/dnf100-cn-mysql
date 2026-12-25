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
string output=Path.GetFullPath(Path.Combine("artifacts","native-fixed-gift-position-audit",db.Database));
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



const long gift=490710857;
const int wrongSlot=9;
const string legal="fixedgiftlegalqa",locked="fixedgiftlockqa",wrong="fixedgiftwrongqa";
CharRow Old(int id,string account,bool misplaced)
{
    var root=JsonNode.Parse(CharStore.NewState(0,1,0))!.AsObject();
    root["tutorial_finished"]=true;root["gold"]=1000;
    root["inventory"]=misplaced?new JsonArray(new JsonArray(wrongSlot,gift,1)):new JsonArray();
    return new CharRow(id,account,0,"固定包审"+id,1,0,root.ToJsonString());
}
var rows=new[]{Old(1,legal,false),Old(2,locked,false),Old(3,wrong,true)};
Check(GiftCatalog.Contains(gift)&&!CharStore.AllowedBagPosition(rows[2],gift,wrongSlot),
    "actual native fixed package template and genuinely forbidden equipment cell");
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=rows.Select(r=>new AccountRow(r.AccountId,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-native-fixed-package-"+r.Id))).ToArray(),
    Characters=rows,NextCharId=4
}));
CharStore Reload()=>new(cfg,log,output);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
long At(CharRow row,int slot)=>CharStore.GetInventory(row).Where(i=>i.ItemId==gift&&i.Slot==slot).Sum(i=>i.Count);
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
Check(store.Counts()==(3,3)&&At(Durable(3),wrongSlot)==1&&Durable(3).StateJson==rows[2].StateJson&&store.ValidateDb().Ok,
    "supported legacy native import preserves misplaced original fixed package exactly");
foreach(var row in rows)Check(store.SetLevel(row.AccountId,row.Id,100)!=null&&Durable(row.Id).Level==100,
    "native synthetic original level100 fixture "+row.Id);
Check(At(Durable(3),wrongSlot)==1&&!CharStore.AllowedBagPosition(Durable(3),gift,wrongSlot),
    "native level fixture retains exact misplaced original asset");
var first=store.AddInventoryItem(legal,1,gift,1);var second=store.AddInventoryItem(locked,2,gift,1);
Check(first.Row!=null&&second.Row!=null&&first.Slot==second.Slot&&first.Slot!=wrongSlot&&
    CharStore.AllowedBagPosition(Durable(1),gift,first.Slot)&&CharStore.AllowedBagPosition(Durable(2),gift,second.Slot)&&
    At(Durable(1),first.Slot)==1&&At(Durable(2),second.Slot)==1,
    "native inventory grant places both fixed packages in an actual legal cell");
Console.WriteLine($"OBS fixed gift {gift} category={CharStore.CategoryRange(gift)} legalSlot={first.Slot} wrongSlot={wrongSlot}");
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
var lockedRow=store.FindCharacter(2)!;var state=JsonNode.Parse(lockedRow.StateJson)!.AsObject();
state["inventory_locks"]=new JsonObject{[second.Slot.ToString()]=true};
Check(commit.Invoke(store,[lockedRow,state.ToJsonString()])!=null&&CharStore.LockedInBag(Durable(2),second.Slot),
    "native persistence retains actual fixed gift cell lock");
var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
byte[] Body(int slot)=>[(byte)slot,(byte)(slot>>8),0];
(byte Class,ushort Op,byte[] Body)[] Send(CharRow row,int slot)
{
    using var memory=new MemoryStream();
    var player=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Roster=store.ListCharacters(row.AccountId),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,Stream=memory,GamePort=10019};
    if(!online.TryAdd(row.Id,player))throw new InvalidOperationException("synthetic fixed gift fixture");
    try
    {
        // Original GiftAuditCases C510 fixed package has just U16 slot + byte0.
        ((Task)dispatch.Invoke(game,[memory,player,"synthetic-native-fixed-package",(ushort)510,Body(slot),null,null])!).GetAwaiter().GetResult();
        memory.Position=0;var result=new List<(byte,ushort,byte[])>();
        while(memory.Position<memory.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
            result.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
        }
        return result.ToArray();
    }
    finally{online.TryRemove(row.Id,out _);}
}
string AckHex((byte Class,ushort Op,byte[] Body)[] frames)=>string.Join(",",frames.Where(f=>f.Class==1&&f.Op==510).Select(f=>Convert.ToHexString(f.Body)));
bool Denied((byte Class,ushort Op,byte[] Body)[] frames)=>frames.Count(f=>f.Class==1&&f.Op==510)==1&&
    frames.Any(f=>f.Class==1&&f.Op==510&&f.Body.SequenceEqual(Packets.CeraPackageFailed510(4)));
var before=Durable(1);long rev=Revision();
var plan=GiftCatalog.Build(before,Body(first.Slot),510,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),0);
Console.WriteLine("OBS original fixed plan rewards="+JsonSerializer.Serialize(plan.Rewards.Select(r=>new{r.Item,r.Count,r.Kind}).ToArray()));
Check(plan.Source==gift&&plan.OpenCount==1&&plan.Slot==first.Slot&&plan.Rewards.Count==11&&
    plan.Rewards.All(r=>r.Item>0&&r.Count>0),"actual source fixed package resolves original eleven reward entries");
var frames=Send(before,first.Slot);var after=Durable(1);
Console.WriteLine($"OBS legal C510 ack={AckHex(frames)} gift={Held(before,gift)}->{Held(after,gift)} world={rev}->{Revision()}");
var inventory=CharStore.GetInventory(after).OrderBy(i=>i.Slot).ToArray();
Check(frames.Any(f=>f.Class==1&&f.Op==510&&f.Body.SequenceEqual(Packets.CeraPackageOpened510((ushort)first.Slot)))&&
    inventory.SequenceEqual(plan.Inventory.OrderBy(i=>i.Slot))&&
    CharStore.GetAvatarInventory(after).OrderBy(i=>i.Slot).SequenceEqual(plan.Avatars.OrderBy(i=>i.Slot))&&
    PetInventory.Read(after).OrderBy(i=>i.Slot).SequenceEqual(plan.Pets.OrderBy(i=>i.Slot))&&
    Held(after,gift)==0&&CharStore.GetGold(after)==CharStore.GetGold(before)&&CharStore.GetExp(after)==CharStore.GetExp(before)&&
    CharStore.GetEquipment(after).SequenceEqual(CharStore.GetEquipment(before))&&
    CharStore.GetPersonalCargo(after).SequenceEqual(CharStore.GetPersonalCargo(before))&&Revision()==rev+1&&store.FindCharacter(1)==after,
    "actual legal C510 consumes fixed package once and persists exact native reward plan with original ACK");
string already=Fingerprint();
Check(store.CommitGift(before,plan)==null&&Fingerprint()==already,"stale original fixed reward candidate cannot commit twice");
var failed=new List<string>();
void ObserveDenial(string label,(byte Class,ushort Op,byte[] Body)[] frames,bool unchanged,bool roleUnchanged)
{
    bool denied=Denied(frames);
    Console.WriteLine($"OBS {label} C510 ack={AckHex(frames)} denied={denied} databaseSame={unchanged} roleSame={roleUnchanged}");
    if(denied&&unchanged&&roleUnchanged){checks++;Console.WriteLine("PASS "+label);}
    else{failed.Add(label);Console.WriteLine("FAIL "+label);}
}
var lockBefore=Durable(2);string lockFingerprint=Fingerprint();var lockFrames=Send(lockBefore,second.Slot);
ObserveDenial("actual locked fixed package refuses with all durable data intact",
    lockFrames,Fingerprint()==lockFingerprint,Durable(2)==lockBefore&&CharStore.LockedInBag(Durable(2),second.Slot));
var invalid=Durable(3);
Check(!CharStore.AllowedBagPosition(invalid,gift,wrongSlot)&&At(invalid,wrongSlot)==1,
    "old saved fixed package remains in genuinely forbidden equipment cell");
string invalidFingerprint=Fingerprint();long invalidRev=Revision();var invalidFrames=Send(invalid,wrongSlot);var invalidAfter=Durable(3);
Console.WriteLine($"OBS old wrong C510 ack={AckHex(invalidFrames)} gift={Held(invalid,gift)}->{Held(invalidAfter,gift)} world={invalidRev}->{Revision()}");
ObserveDenial("wrong original fixed gift position must refuse without consuming or granting any assets",
    invalidFrames,Fingerprint()==invalidFingerprint,invalidAfter==invalid&&At(invalidAfter,wrongSlot)==1);
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"fresh dedicated MySQL validates, no file fallback");
if(failed.Count!=0)throw new InvalidOperationException("Failed fixed gift cases: "+string.Join("; ",failed));
Console.WriteLine($"Native fixed gift position MySQL: {checks} actual assertions.");
