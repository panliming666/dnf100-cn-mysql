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
string output=Path.GetFullPath(Path.Combine("artifacts","native-pet-rename-position-audit",db.Database));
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




const uint card=25;
const int wrongSlot=9,petCardSlot=216;
const string legal="petcardlegalqa",native="petcardnativeqa",locked="petcardlockqa",wrong="petcardwrongqa";
var forms=(Dictionary<uint,PetProgress.Form>)typeof(PetProgress).GetField("Forms",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
uint petId=forms.Where(p=>!p.Value.Egg&&p.Value.Start>0&&!ModCatalog.Data.Pets.ContainsKey(p.Key)).OrderBy(p=>p.Key).First().Key;
PetItem Battle(int id)=>PetProgress.New(1000,petId,(uint)(10000+id)) with{Name="合成宠物",Satiety=40};
CharRow Old(int id,string account,bool misplaced,bool nativeCard)
{
    var root=JsonNode.Parse(CharStore.NewState(0,1,0))!.AsObject();
    root["tutorial_finished"]=true;root["gold"]=1000;
    root["inventory"]=misplaced?new JsonArray(new JsonArray(wrongSlot,card,2)):new JsonArray();
    var pets=new List<PetItem>{Battle(id)};
    if(nativeCard)pets.Add(new PetItem(petCardSlot,card,2));
    return new CharRow(id,account,0,"宠物改名审"+id,1,0,PetInventory.Write(root.ToJsonString(),pets));
}
var rows=new[]{Old(1,legal,false,false),Old(2,native,false,true),Old(3,locked,false,false),Old(4,wrong,true,false)};
Check(PetProgress.Definition(petId) is {Egg:false,Start:>0}&&PetInventory.IsFoodSlot(petCardSlot)&&
    !CharStore.AllowedBagPosition(rows[3],card,wrongSlot)&&CharStore.CategoryRange(card).Start==65,
    "actual original mature pet and native pet-rename range; historical list0 category and wrong gear cell");
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=rows.Select(r=>new AccountRow(r.AccountId,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-native-pet-rename-"+r.Id))).ToArray(),
    Characters=rows,NextCharId=5
}));
CharStore Reload()=>new(cfg,log,output);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
long At(CharRow row,int slot)=>CharStore.GetInventory(row).Where(i=>i.ItemId==card&&i.Slot==slot).Sum(i=>i.Count);
long NativeCount(CharRow row)=>PetInventory.Read(row).Where(i=>i.Item==card&&PetInventory.IsFoodSlot(i.Slot)).Sum(i=>(long)i.Serial);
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
    "actual legacy native import preserves pet identity, native card stack and original misplaced physical card");
var first=store.AddInventoryItem(legal,1,card,2);var third=store.AddInventoryItem(locked,3,card,2);
Check(first.Row!=null&&third.Row!=null&&first.Slot==third.Slot&&first.Slot!=wrongSlot&&
    CharStore.AllowedBagPosition(Durable(1),card,first.Slot)&&CharStore.AllowedBagPosition(Durable(3),card,third.Slot)&&
    At(Durable(1),first.Slot)==2&&At(Durable(3),third.Slot)==2,
    "actual list0 compatibility inventory grant uses valid native supply cell");
Console.WriteLine($"OBS card25 currentCategory={CharStore.CategoryRange(card)} legalSlot={first.Slot} wrongSlot={wrongSlot} nativePetSlot={petCardSlot} nativePetTemplate={petId}");
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
var lockedRow=store.FindCharacter(3)!;var state=JsonNode.Parse(lockedRow.StateJson)!.AsObject();
state["inventory_locks"]=new JsonObject{[third.Slot.ToString()]=true};
Check(commit.Invoke(store,[lockedRow,state.ToJsonString()])!=null&&CharStore.LockedInBag(Durable(3),third.Slot),
    "native persistence retains actual old bag card lock");

var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
var sessions=new Dictionary<int,GameSession>();
byte[] OpenBody(int slot,byte list)
{
    var body=new byte[15];BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(0),(ushort)slot);
    body[2]=list;BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(7),card);
    return body;
}
byte[] RenameBody(int slot,byte list,string name)
{
    var bytes=Encoding.GetEncoding(54936).GetBytes(name);
    var body=new byte[7+bytes.Length];BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(0),(ushort)slot);
    body[2]=list;BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(3),bytes.Length);bytes.CopyTo(body,7);
    return body;
}
(byte Class,ushort Op,byte[] Body)[] Send(CharRow row,ushort op,byte[] body)
{
    using var memory=new MemoryStream();
    if(!sessions.TryGetValue(row.Id,out var player))
    {
        player=new GameSession{Authed=true,Account=row.AccountId,Selected=row,Roster=store.ListCharacters(row.AccountId),
            AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=38,Area=1,Stream=memory,GamePort=10019};
        sessions.Add(row.Id,player);
    }
    player.Stream=memory;
    if(!online.TryAdd(row.Id,player))throw new InvalidOperationException("synthetic original pet rename fixture");
    try
    {
        ((Task)dispatch.Invoke(game,[memory,player,"synthetic-native-pet-rename",op,body,null,null])!).GetAwaiter().GetResult();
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
string AckHex((byte Class,ushort Op,byte[] Body)[] frames,ushort op)=>string.Join(",",frames.Where(f=>f.Class==1&&f.Op==op).Select(f=>Convert.ToHexString(f.Body)));
bool Denied((byte Class,ushort Op,byte[] Body)[] frames,ushort op,byte list)
{
    byte[] expected=Packets.Fail(20);
    if(op==44){Array.Resize(ref expected,12);expected[3]=list;BinaryPrimitives.WriteUInt32LittleEndian(expected.AsSpan(8),card);}
    return frames.Count(f=>f.Class==1&&f.Op==op)==1&&frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.SequenceEqual(expected));
}
long Cooldown(CharRow row)=>JsonNode.Parse(row.StateJson)?["pet_supply_until"]?[card.ToString()]?.GetValue<long>()??0;
var failed=new List<string>();
void ObserveDenial(string label,(byte Class,ushort Op,byte[] Body)[] frames,ushort op,byte list,bool unchanged,bool roleUnchanged)
{
    bool denied=Denied(frames,op,list);
    Console.WriteLine($"OBS {label} C{op} ack={AckHex(frames,op)} denied={denied} databaseSame={unchanged} roleSame={roleUnchanged}");
    if(denied&&unchanged&&roleUnchanged){checks++;Console.WriteLine("PASS "+label);}
    else{failed.Add(label);Console.WriteLine("FAIL "+label);}
}
void Rename(int id,int slot,byte list)
{
    var before=Durable(id);long rev=Revision();var original=PetProgress.Equipped(before)!;
    string noChange=Fingerprint();
    var same=Send(before,100,RenameBody(slot,list,original.Name));
    ObserveDenial("same original pet name cannot consume a card",same,100,list,Fingerprint()==noChange,Durable(id)==before);
    var open=Send(before,44,OpenBody(slot,list));
    var openAck=new List<byte>{1};Wire.PutU16(openAck,(ushort)slot);openAck.Add(list);Wire.PutU32(openAck,0);Wire.PutU32(openAck,card);
    Console.WriteLine($"OBS legal C44 rename dialog list={list} ack={AckHex(open,44)} world={rev}->{Revision()}");
    Check(open.Any(f=>f.Class==1&&f.Op==44&&f.Body.SequenceEqual(openAck))&&Fingerprint()==noChange&&Durable(id)==before&&Cooldown(before)==0,
        "actual original C44 opens rename dialog without consuming card or changing persistent state");
    const string renamed="新名字";
    byte[] request=RenameBody(slot,list,renamed);long started=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    var frames=Send(before,100,request);var after=Durable(id);long finished=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    var nameNotice=new List<byte>();Wire.PutU16(nameNotice,(ushort)id);var nameBytes=Encoding.GetEncoding(54936).GetBytes(renamed);
    Wire.PutU32(nameNotice,(uint)nameBytes.Length);nameNotice.AddRange(nameBytes);
    var oldBag=CharStore.GetInventory(before).Select(i=>list==0&&i.Slot==slot?(i.Slot,i.ItemId,i.Count-1):i).OrderBy(i=>i.Slot);
    var oldPets=PetInventory.Read(before).Select(p=>p.Slot==1000?p with{Name=renamed}:
        list==7&&p.Slot==slot?p with{Serial=p.Serial-1}:p).OrderBy(p=>p.Slot);
    Console.WriteLine($"OBS legal pet rename list={list} slot={slot} C100 ack={AckHex(frames,100)} pet={original.Name}->{PetProgress.Equipped(after)?.Name} bag={At(before,slot)}->{At(after,slot)} native={NativeCount(before)}->{NativeCount(after)} world={rev}->{Revision()}");
    Check(frames.Any(f=>f.Class==1&&f.Op==100&&f.Body.SequenceEqual(Packets.Ack(request[..3])))&&
        frames.Any(f=>f.Class==0&&f.Op==101&&f.Body.SequenceEqual(nameNotice))&&
        CharStore.GetInventory(after).OrderBy(i=>i.Slot).SequenceEqual(oldBag)&&
        PetInventory.Read(after).OrderBy(p=>p.Slot).SequenceEqual(oldPets)&&
        CharStore.GetGold(after)==CharStore.GetGold(before)&&CharStore.GetExp(after)==CharStore.GetExp(before)&&
        CharStore.GetEquipment(after).SequenceEqual(CharStore.GetEquipment(before))&&
        CharStore.GetPersonalCargo(after).SequenceEqual(CharStore.GetPersonalCargo(before))&&
        Cooldown(after)>=started+10_000&&Cooldown(after)<=finished+10_000&&Revision()==rev+1&&store.FindCharacter(id)==after,
        "actual native C100 confirms original rename, spends exactly one card, preserves serial and all other pet/asset fields");
    string fingerprint=Fingerprint();
    Check(Cooldown(after)>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),"actual persisted rename cooldown remains active");
    var retry=Send(after,100,RenameBody(slot,list,"再改名"));
    ObserveDenial("actual duplicate rename within original cooldown",retry,100,list,Fingerprint()==fingerprint,Durable(id)==after);
}
Rename(1,first.Slot,0);
Rename(2,petCardSlot,7);
void CheckRejectedSource(int id,int slot,string label)
{
    var before=Durable(id);string fingerprint=Fingerprint();long rev=Revision();
    var open=Send(before,44,OpenBody(slot,0));
    ObserveDenial(label+" dialog",open,44,0,Fingerprint()==fingerprint,Durable(id)==before);
    var confirmed=Send(before,100,RenameBody(slot,0,"非法来源"));
    var after=Durable(id);
    Console.WriteLine($"OBS {label} C100 ack={AckHex(confirmed,100)} count={At(before,slot)}->{At(after,slot)} name={PetProgress.Equipped(before)?.Name}->{PetProgress.Equipped(after)?.Name} world={rev}->{Revision()}");
    ObserveDenial(label+" confirmation",confirmed,100,0,Fingerprint()==fingerprint,after==before);
}
CheckRejectedSource(3,third.Slot,"locked original ordinary rename card");
var invalid=Durable(4);
Check(!CharStore.AllowedBagPosition(invalid,card,wrongSlot)&&At(invalid,wrongSlot)==2&&PetProgress.Equipped(invalid)==Battle(4),
    "actual old saved rename card remains in forbidden equipment cell with untouched pet");
CheckRejectedSource(4,wrongSlot,"wrong original ordinary rename card cell");
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"fresh dedicated MySQL validates, no file fallback");
if(failed.Count!=0)throw new InvalidOperationException("Failed pet rename cases: "+string.Join("; ",failed));
Console.WriteLine($"Native pet rename position MySQL: {checks} actual assertions.");
