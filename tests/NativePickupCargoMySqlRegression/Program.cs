using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

string connection=Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")??
    throw new InvalidOperationException("Synthetic CI DSN required.");
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1"||db.Port!=33360||db.UserID!="cn100_audit"||string.IsNullOrEmpty(db.Password)||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_[0-9]{8}_[0-9]{6}$"))
    throw new InvalidOperationException("Only a fresh local synthetic audit schema is permitted.");
using(var sql=new MySqlConnection(connection))
{
    sql.Open();using var cmd=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",sql);
    if(Convert.ToInt32(cmd.ExecuteScalar())!=0)throw new InvalidOperationException("Synthetic schema must start with zero tables.");
}
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
const BindingFlags instance=BindingFlags.NonPublic|BindingFlags.Instance;
const long material=3221,accountMaterial=3300;
var cfg=new AppConfig();
string output=Path.Combine(Path.GetTempPath(),"cn100-pickup-cargo-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(output);
int checks=0;
void Check(bool ok,string message){if(!ok)throw new InvalidOperationException("FAIL "+message);checks++;Console.WriteLine("PASS "+message);}
string Fingerprint()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var tx=sql.BeginTransaction(IsolationLevel.RepeatableRead);
    var data=new StringBuilder();
    foreach(string statement in new[]{
        "SELECT singleton,version FROM cn100_schema ORDER BY singleton",
        "SELECT singleton,revision,globals_json FROM cn100_world ORDER BY singleton",
        "SELECT account_id,ordinal_value,snapshot_json FROM cn100_accounts ORDER BY account_id",
        "SELECT character_id,account_id,slot_value,character_name,ordinal_value,snapshot_json FROM cn100_characters ORDER BY character_id",
        "SELECT document_key,revision,payload FROM cn100_documents ORDER BY document_key"})
    {
        data.Append(statement).Append(';');
        using var cmd=new MySqlCommand(statement,sql,tx);
        using var rows=cmd.ExecuteReader();
        while(rows.Read())for(int i=0;i<rows.FieldCount;i++)
        {
            string value=Convert.ToString(rows.GetValue(i),CultureInfo.InvariantCulture)??"";
            data.Append(value.Length).Append(':').Append(value).Append(';');
        }
    }
    tx.Commit();return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
}
long WorldRevision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(v=>v.ItemId==item).Sum(v=>v.Count);
bool Paid(CharRow row,string receipt)
{
    using var state=JsonDocument.Parse(row.StateJson);
    return state.RootElement.TryGetProperty("dungeon_reward_receipts",out var receipts)&&
      receipts.TryGetProperty(receipt,out var paid)&&paid.ValueKind==JsonValueKind.True;
}
try
{
    CharStore.InitializeMySql(cfg);
    var log=new FileLog(output);
    CharStore Open()=>new(cfg,log,output);
    var store=Open();Check(store.Counts()==(0,0),"empty initialized synthetic MySQL schema");
    Check(store.CreateAccount("auditpickup_a","synthetic-pickup-only")&&store.CreateAccount("auditpickup_b","synthetic-pickup-other"),
        "only two fresh synthetic accounts created");
    var charA=store.CreateCharacter("auditpickup_a","材料甲",0,0,0)!;
    var sibling=store.CreateCharacter("auditpickup_a","材料乙",0,1,0)!;
    var foreign=store.CreateCharacter("auditpickup_b","材料丙",0,0,0)!;
    charA=store.SetLevel(charA.AccountId,charA.Id,60)!;
    charA=store.SetGold(charA.AccountId,charA.Id,1000000)!;
    charA=store.CreateAccountCargo(charA)!;
    Check(store.AccountCargoCapacity(charA.AccountId)==1,"existing real account-cargo creation prepared owner only");
    charA=store.AddInventoryItem(charA.AccountId,charA.Id,material,804).Row!;
    charA=store.AddInventoryItem(charA.AccountId,charA.Id,accountMaterial,10).Row!;
    // Pre-normalize using the established store helper, as ordinary C19
    // would do, so the observation isolates rejected transfer effects.
    var normalize=typeof(CharStore).GetMethod("NormalizeAvatarOptions",BindingFlags.Public|instance);
    if(normalize!=null)charA=(CharRow?)normalize.Invoke(store,[charA])??charA;
    Check(Held(charA,material)==804&&Held(charA,accountMaterial)==10,"known material stacks prepared in native bag");
    var game=new GameServer(cfg,store,log);
    var active=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
    GameSession Session(CharRow row,string phase)=>new(){Account=row.AccountId,Authed=true,Selected=row,
        Stream=new MemoryStream(),Roster=store.ListCharacters(row.AccountId),Phase=phase,Town=38,Area=1,GamePort=10019};
    var s=Session(charA,"Dungeon");var peer=Session(sibling,"Town");var outsider=Session(foreign,"Town");
    active.TryAdd(charA.Id,s);active.TryAdd(sibling.Id,peer);active.TryAdd(foreign.Id,outsider);
    s.DungeonId=53;s.MapId=16408;s.DungeonEnteredAt=DateTimeOffset.UtcNow;
    var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
    void Send(GameSession actor,ushort op,byte[] body)
    {
        ((MemoryStream)actor.Stream!).SetLength(0);
        try{((Task)dispatch.Invoke(game,[actor.Stream,actor,"synthetic-pickup-audit",op,body,null,null])!).GetAwaiter().GetResult();}
        catch(TargetInvocationException e)when(e.InnerException!=null){ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}
    }
    List<(byte Class,ushort Op,byte[] Body)> Frames(GameSession actor)
    {
        var memory=(MemoryStream)actor.Stream!;memory.Position=0;
        var result=new List<(byte,ushort,byte[])>();
        while(memory.Position<memory.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
            result.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
        }
        return result;
    }
    bool Success(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op)=>
        frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==1);
    bool Failed(List<(byte Class,ushort Op,byte[] Body)> frames,ushort op)=>
        frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==0);
    bool List13(List<(byte Class,ushort Op,byte[] Body)> frames,byte list)=>
        frames.Any(f=>f.Class==0&&f.Op==13&&f.Body.Length>0&&f.Body[0]==list);
    byte[] Move(byte source,ushort slot,long item,uint count,byte target,ushort targetSlot=ushort.MaxValue)
    {
        var bytes=new byte[28];bytes[0]=source;
        BitConverter.GetBytes(slot).CopyTo(bytes,1);
        BitConverter.GetBytes(checked((uint)item)).CopyTo(bytes,3);
        BitConverter.GetBytes(count).CopyTo(bytes,7);
        bytes[11]=target;BitConverter.GetBytes(targetSlot).CopyTo(bytes,12);
        return bytes;
    }

    const uint dropKey=770001;
    s.GroundDrops[dropKey]=new(dropKey,500,material,1,s.MapId);
    long initialRevision=WorldRevision();
    Send(s,43,BitConverter.GetBytes(dropKey));var picked=Frames(s);
    var current=s.Selected!;
    Check(Success(picked,43)&&s.GroundDrops[dropKey].Picked&&Held(current,material)==805,"ordinary actual C43 paid 3221 once");
    int slot=CharStore.GetInventory(current).Single(i=>i.ItemId==material).Slot;
    var exact14=Packets.UpdateItem14(slot,material,805,CharStore.GetUnsealed(current),CharStore.GetDurability(current));
    int ack=picked.FindIndex(f=>f.Class==1&&f.Op==43&&f.Body[0]==1);
    int remove=picked.FindIndex(f=>f.Class==0&&f.Op==39&&BitConverter.ToUInt32(f.Body,0)==dropKey);
    int update=picked.FindIndex(f=>f.Class==0&&f.Op==14&&f.Body.SequenceEqual(exact14));
    Check(ack>=0&&remove>ack&&update>remove,"ordinary ground pickup sends ACK43, N39, then exact committed N14 count805");
    Check(s.GroundDrops[dropKey].Slot==slot&&WorldRevision()>initialRevision,"saved drop retains existing actual recipient slot and durable revision");
    string receipt=$"pickup:{s.DungeonEnteredAt.UtcTicks}:{dropKey}";
    var reopened=Open().FindCharacter(charA.Id)!;
    Check(Paid(reopened,receipt)&&reopened.StateJson==current.StateJson&&Held(reopened,material)==805,"real MySQL reopened inventory and paid pickup receipt agree");
    string paid=Fingerprint();
    Send(s,43,BitConverter.GetBytes(dropKey));var replay=Frames(s);
    Check(Success(replay,43)&&Held(s.Selected!,material)==805&&Fingerprint()==paid,
        "replayed C43 does not grant another item, change receipt or database revision");
    Check(!replay.Any(f=>f.Op==14&&f.Body.SequenceEqual(exact14)),"receipt replay has no new committed item delta");

    const uint goldKey=770002;
    long oldGold=CharStore.GetGold(s.Selected!);
    s.GroundDrops[goldKey]=new(goldKey,501,0,5,s.MapId);
    Send(s,43,BitConverter.GetBytes(goldKey));var gold=Frames(s);
    int ga=gold.FindIndex(f=>f.Class==1&&f.Op==43&&f.Body[0]==1);
    int gr=gold.FindIndex(f=>f.Class==0&&f.Op==39&&BitConverter.ToUInt32(f.Body,0)==goldKey);
    int gu=gold.FindIndex(f=>f.Class==0&&f.Op==14&&f.Body.SequenceEqual(Packets.GoldWallet14((uint)(oldGold+5))));
    Check(ga>=0&&gr>ga&&gu>gr&&CharStore.GetGold(s.Selected!)==oldGold+5&&
        CharStore.GetGold(Open().FindCharacter(charA.Id)!)==oldGold+5,"existing gold pickup ACK43 N39 wallet14 order and real durability unchanged");

    // Fixture simulates an already-returned, valid current Town session.
    // The actual C42 transition is not modified or reimplemented by this test.
    s.Phase="Town";
    ushort source=(ushort)slot;
    string before=Fingerprint();
    Send(s,19,Move(0,source,material,806,2));var reject=Frames(s);
    Check(Failed(reject,19)&&List13(reject,0)&&List13(reject,2)&&!List13(reject,12),
        "overcount C19 into personal cargo fails and resyncs only this bag and personal cargo");
    Check(Held(s.Selected!,material)==805&&CharStore.GetPersonalCargo(s.Selected!).All(i=>i.ItemId!=material)&&
        Fingerprint()==before,"personal resync neither transfers nor changes durable state or versions");
    Check(!List13(Frames(peer),2)&&!List13(Frames(outsider),2),"personal reject never exposes data to another character");
    // Malformed source identity, unavailable destination and wrong phase
    // remain failures with no added resync or mutation.
    Send(s,19,Move(0,source,3301,806,2));Check(!List13(Frames(s),0),"wrong source template does not earn a resync");
    Send(s,19,Move(0,source,material,806,2,65534));Check(!List13(Frames(s),0),"illegal destination does not earn a resync");
    Send(s,19,new byte[27]);Check(!List13(Frames(s),0),"short malformed C19 is not interpreted as an owned resync");
    s.Phase="Dungeon";Send(s,19,Move(0,source,material,806,2));Check(!List13(Frames(s),0),"non-Town request has no cargo resync");s.Phase="Town";
    var stale=Session(s.Selected!,"Town");Send(stale,19,Move(0,source,material,806,2));
    Check(!List13(Frames(stale),0),"replaced session cannot receive current player's bag");
    Check(Fingerprint()==before,"all invalid and stale requests keep real durable data unchanged");

    Send(s,19,Move(0,source,material,805,2));
    var exact=Open().FindCharacter(charA.Id)!;
    Check(Success(Frames(s),19)&&Held(exact,material)==0&&CharStore.GetPersonalCargo(exact).Single(i=>i.ItemId==material).Count==805&&
        Paid(exact,receipt)&&exact.StateJson==s.Selected!.StateJson,"correct C19 retry transfers exactly805 to personal warehouse atomically with pickup receipt intact");

    ushort accSource=(ushort)CharStore.GetInventory(s.Selected!).Single(i=>i.ItemId==accountMaterial).Slot;
    string accBefore=Fingerprint();
    Send(s,19,Move(0,accSource,accountMaterial,11,12));var ar=Frames(s);
    Check(Failed(ar,19)&&List13(ar,0)&&List13(ar,12)&&!List13(ar,2),"account cargo overcount gets same-role bag and same-account cargo refresh only");
    Check(Held(s.Selected!,accountMaterial)==10&&store.AccountCargoSnapshot(charA.AccountId)["Items"]!.AsArray().Count==0&&
        Fingerprint()==accBefore,"account cargo rejection and resync never change native assets or revisions");
    Check(!List13(Frames(peer),12)&&!List13(Frames(outsider),12),"account cargo rejection is not broadcast even to sibling role");
    Send(s,19,Move(0,accSource,accountMaterial,10,12));
    var end=Open();var final=end.FindCharacter(charA.Id)!;
    Check(Success(Frames(s),19)&&Held(final,accountMaterial)==0&&
        end.AccountCargoSnapshot(charA.AccountId)["Items"]![0]![2]!.GetValue<long>()==10,"correct existing account-cargo retry commits one transfer of ten units");
    Check(end.AccountCargoSnapshot(foreign.AccountId)["Items"]!.AsArray().Count==0&&
        end.FindCharacter(foreign.Id)!.StateJson==foreign.StateJson&&!List13(Frames(outsider),12),
        "foreign account assets and wire view not expanded by this change");
    Check(!File.Exists(Path.Combine(output,"state","store.json")),"no local fallback save");
    Console.WriteLine($"NATIVE_PICKUP_CARGO_MYSQL_REGRESSION_PASS {checks} assertions");
}
finally
{
    MySqlConnection.ClearAllPools();
    Directory.Delete(output,recursive:true);
}
