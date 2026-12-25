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
string output=Path.GetFullPath(Path.Combine("artifacts","native-pet-food-position-audit",db.Database));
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




const uint food=24;
const int wrongSlot=9,petFoodSlot=216;
const string legal="petfoodlegalqa",native="petfoodnativeqa",locked="petfoodlockqa",wrong="petfoodwrongqa";
var forms=(Dictionary<uint,PetProgress.Form>)typeof(PetProgress).GetField("Forms",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
uint petId=forms.Where(p=>!p.Value.Egg&&p.Value.Start>0&&!ModCatalog.Data.Pets.ContainsKey(p.Key)).OrderBy(p=>p.Key).First().Key;
PetItem Battle(int id)=>PetProgress.New(1000,petId,(uint)(10000+id)) with{Name="合成宠物",Satiety=40};
CharRow Old(int id,string account,bool misplaced,bool nativeFood)
{
    var root=JsonNode.Parse(CharStore.NewState(0,1,0))!.AsObject();
    root["tutorial_finished"]=true;root["gold"]=1000;
    root["inventory"]=misplaced?new JsonArray(new JsonArray(wrongSlot,food,2)):new JsonArray();
    var pets=new List<PetItem>{Battle(id)};
    if(nativeFood)pets.Add(new PetItem(petFoodSlot,food,2));
    return new CharRow(id,account,0,"宠物食物审"+id,1,0,PetInventory.Write(root.ToJsonString(),pets));
}
var rows=new[]{Old(1,legal,false,false),Old(2,native,false,true),Old(3,locked,false,false),Old(4,wrong,true,false)};
Check(PetProgress.Definition(petId) is {Egg:false,Start:>0}&&PetInventory.IsFoodSlot(petFoodSlot)&&
    !CharStore.AllowedBagPosition(rows[3],food,wrongSlot)&&CharStore.CategoryRange(food).Start==65,
    "actual original mature pet and native pet-food range; historical list0 category and wrong gear cell");
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=rows.Select(r=>new AccountRow(r.AccountId,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-native-pet-food-"+r.Id))).ToArray(),
    Characters=rows,NextCharId=5
}));
CharStore Reload()=>new(cfg,log,output);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
long At(CharRow row,int slot)=>CharStore.GetInventory(row).Where(i=>i.ItemId==food&&i.Slot==slot).Sum(i=>i.Count);
long NativeCount(CharRow row)=>PetInventory.Read(row).Where(i=>i.Item==food&&PetInventory.IsFoodSlot(i.Slot)).Sum(i=>(long)i.Serial);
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
Check(store.Counts()==(4,4)&&rows.All(r=>PetProgress.Equipped(Durable(r.Id))==Battle(r.Id))&&
    At(Durable(4),wrongSlot)==2&&Durable(4).StateJson==rows[3].StateJson&&NativeCount(Durable(2))==2&&store.ValidateDb().Ok,
    "actual legacy native import preserves pet identity, native food stack and original misplaced physical food");
var first=store.AddInventoryItem(legal,1,food,2);var third=store.AddInventoryItem(locked,3,food,2);
Check(first.Row!=null&&third.Row!=null&&first.Slot==third.Slot&&first.Slot!=wrongSlot&&
    CharStore.AllowedBagPosition(Durable(1),food,first.Slot)&&CharStore.AllowedBagPosition(Durable(3),food,third.Slot)&&
    At(Durable(1),first.Slot)==2&&At(Durable(3),third.Slot)==2,
    "actual list0 compatibility inventory grant uses valid native supply cell");
Console.WriteLine($"OBS food24 currentCategory={CharStore.CategoryRange(food)} legalSlot={first.Slot} wrongSlot={wrongSlot} nativePetSlot={petFoodSlot} nativePetTemplate={petId}");
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
var lockedRow=store.FindCharacter(3)!;var state=JsonNode.Parse(lockedRow.StateJson)!.AsObject();
state["inventory_locks"]=new JsonObject{[third.Slot.ToString()]=true};
Check(commit.Invoke(store,[lockedRow,state.ToJsonString()])!=null&&CharStore.LockedInBag(Durable(3),third.Slot),
    "native persistence retains actual old bag food lock");
var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
(byte Class,ushort Op,byte[] Body)[] Send(CharRow row,int slot,byte list)
{
    using var memory=new MemoryStream();
    var player=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Roster=store.ListCharacters(row.AccountId),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,Stream=memory,GamePort=10019};
    if(!online.TryAdd(row.Id,player))throw new InvalidOperationException("synthetic ordinary pet food fixture");
    try
    {
        var body=new byte[15];BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(0),(ushort)slot);
        body[2]=list;BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(7),food);
        ((Task)dispatch.Invoke(game,[memory,player,"synthetic-native-pet-food",(ushort)44,body,null,null])!).GetAwaiter().GetResult();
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
string AckHex((byte Class,ushort Op,byte[] Body)[] frames)=>string.Join(",",frames.Where(f=>f.Class==1&&f.Op==44).Select(f=>Convert.ToHexString(f.Body)));
byte[] expectedFail=new byte[12];Packets.Fail(20).CopyTo(expectedFail,0);BinaryPrimitives.WriteUInt32LittleEndian(expectedFail.AsSpan(8),food);
bool Denied((byte Class,ushort Op,byte[] Body)[] frames,byte list)
{
    // Original C44 native error envelope echoes the requested inventory list.
    byte[] expected=expectedFail.ToArray();expected[3]=list;
    return frames.Count(f=>f.Class==1&&f.Op==44)==1&&
        frames.Any(f=>f.Class==1&&f.Op==44&&f.Body.SequenceEqual(expected));
}
long Cooldown(CharRow row)=>JsonNode.Parse(row.StateJson)?["pet_supply_until"]?[food.ToString()]?.GetValue<long>()??0;
var failed=new List<string>();
void ObserveDenial(string label,(byte Class,ushort Op,byte[] Body)[] frames,bool unchanged,bool roleUnchanged,byte list=0)
{
    bool denied=Denied(frames,list);
    Console.WriteLine($"OBS {label} C44 ack={AckHex(frames)} denied={denied} databaseSame={unchanged} roleSame={roleUnchanged}");
    if(denied&&unchanged&&roleUnchanged){checks++;Console.WriteLine("PASS "+label);}
    else{failed.Add(label);Console.WriteLine("FAIL "+label);}
}
void Feed(int id,int slot,byte list)
{
    var before=Durable(id);long rev=Revision();var original=PetProgress.Equipped(before)!;
    long started=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    var frames=Send(before,slot,list);var after=Durable(id);long finished=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    var ack=new List<byte>{1};Wire.PutU16(ack,(ushort)slot);ack.Add(list);Wire.PutU32(ack,0);Wire.PutU32(ack,food);
    var satiety=new List<byte>();Wire.PutU32(satiety,original.Serial);Wire.PutU32(satiety,70);
    var oldBag=CharStore.GetInventory(before).Select(i=>list==0&&i.Slot==slot?(i.Slot,i.ItemId,i.Count-1):i).OrderBy(i=>i.Slot);
    var oldPets=PetInventory.Read(before).Select(p=>p.Slot==1000?p with{Satiety=70}:
        list==7&&p.Slot==slot?p with{Serial=p.Serial-1}:p).OrderBy(p=>p.Slot);
    Console.WriteLine($"OBS legal pet food list={list} slot={slot} C44 ack={AckHex(frames)} pet={original.Satiety}->{PetProgress.Equipped(after)?.Satiety} bag={At(before,slot)}->{At(after,slot)} native={NativeCount(before)}->{NativeCount(after)} world={rev}->{Revision()}");
    Check(frames.Any(f=>f.Class==1&&f.Op==44&&f.Body.SequenceEqual(ack))&&
        frames.Any(f=>f.Class==0&&f.Op==103&&f.Body.SequenceEqual(satiety))&&
        CharStore.GetInventory(after).OrderBy(i=>i.Slot).SequenceEqual(oldBag)&&
        PetInventory.Read(after).OrderBy(p=>p.Slot).SequenceEqual(oldPets)&&
        CharStore.GetGold(after)==CharStore.GetGold(before)&&CharStore.GetExp(after)==CharStore.GetExp(before)&&
        CharStore.GetEquipment(after).SequenceEqual(CharStore.GetEquipment(before))&&
        CharStore.GetPersonalCargo(after).SequenceEqual(CharStore.GetPersonalCargo(before))&&
        Cooldown(after)>=started+10_000&&Cooldown(after)<=finished+10_000&&Revision()==rev+1&&store.FindCharacter(id)==after,
        "actual legal C44 original food consumption, preserved pet serial and attributes, satiety +30 and recorded cooldown in one commit");
    string fingerprint=Fingerprint();
    Check(Cooldown(after)>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),"actual persisted cooldown still active for immediate repeated action");
    var retry=Send(after,slot,list);
    ObserveDenial("actual repeated feed during original ten-second cooldown",retry,Fingerprint()==fingerprint,Durable(id)==after,list);
}
Feed(1,first.Slot,0);
Feed(2,petFoodSlot,7);
var lockBefore=Durable(3);string lockFingerprint=Fingerprint();var lockFrames=Send(lockBefore,third.Slot,0);
ObserveDenial("actual locked ordinary bag food refuses with all durable data intact",
    lockFrames,Fingerprint()==lockFingerprint,Durable(3)==lockBefore&&CharStore.LockedInBag(Durable(3),third.Slot));
var invalid=Durable(4);
Check(!CharStore.AllowedBagPosition(invalid,food,wrongSlot)&&At(invalid,wrongSlot)==2&&PetProgress.Equipped(invalid)==Battle(4),
    "actual old saved ordinary food remains in forbidden gear cell with untouched mature pet");
string invalidFingerprint=Fingerprint();long invalidRev=Revision();var invalidFrames=Send(invalid,wrongSlot,0);var invalidAfter=Durable(4);
Console.WriteLine($"OBS old wrong C44 ack={AckHex(invalidFrames)} feed={At(invalid,wrongSlot)}->{At(invalidAfter,wrongSlot)} satiety={PetProgress.Equipped(invalid)?.Satiety}->{PetProgress.Equipped(invalidAfter)?.Satiety} world={invalidRev}->{Revision()}");
ObserveDenial("wrong original pet food position must refuse consumption, satiety change and all durable writes",
    invalidFrames,Fingerprint()==invalidFingerprint,invalidAfter==invalid&&At(invalidAfter,wrongSlot)==2);
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"fresh dedicated MySQL validates, no file fallback");
if(failed.Count!=0)throw new InvalidOperationException("Failed pet food cases: "+string.Join("; ",failed));
Console.WriteLine($"Native pet food position MySQL: {checks} actual assertions.");
