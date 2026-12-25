using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

const uint dungeon=10001;
const int job=9;
const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
int passed=0;
void Check(bool valid,string message)
{
    if(!valid)throw new InvalidOperationException("FAIL "+message);
    passed++;Console.WriteLine("PASS "+message);
}
if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")))
    throw new InvalidOperationException("Explicit disposable local audit connection required.");
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var cfg=new AppConfig();
string connection=MySqlNativeStorage.Connection(cfg);
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1" || db.Port!=33360 ||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") ||
    db.UserID!="cn100_audit" || string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Only dedicated synthetic local audit schema allowed.");
using(var preflight=new MySqlConnection(connection))
{
    preflight.Open();
    using var version=new MySqlCommand("SELECT VERSION()",preflight);
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"", @"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("Audit needs MySQL 8.4.13.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)throw new InvalidOperationException("Audit schema must be empty.");
}
var output=Path.GetFullPath(Path.Combine("artifacts","native-job9-starter-disassembly-oracle",db.Database));
Directory.CreateDirectory(output);
var log=new FileLog(output);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
Check(store.Backend=="mysql"&&store.Counts()==(0,0)&&!GmPanelRates.FreeFatigue,
    "fresh empty isolated MySQL ordinary game policy");
var route=TutorialCatalog.Routes.Single(x=>x.Job==job&&!x.EventOnly);
var layout=TutorialCatalog.Find(dungeon)!;
uint[] maps=[61007,61008,61009,61010,61011,61012,61013];
int[][] enemies=[[],[401,402],[401,402],[401,402,403],[401,402,403,404],[401,402,403,404],[401]];
Check(route.Dungeon==dungeon&&route.Grow==0&&route.Town.SequenceEqual(new[]{38,0})&&
    route.Position.SequenceEqual(new[]{1677,222})&&layout.Maze==0&&layout.BossX==6&&layout.BossY==0&&
    layout.Rooms.Select(r=>r.Id).SequenceEqual(maps)&&layout.Rooms.Select(r=>(r.X,r.Y)).SequenceEqual(
        Enumerable.Range(0,7).Select(x=>((byte)x,(byte)0))),
    "source-exact seven native room layout and normal return point");
for(int i=0;i<maps.Length;i++)
{
    var room=TutorialCatalog.Map(maps[i])!;
    Check(room.Enemies.SequenceEqual(enemies[i])&&Packets.BaseRoomMonsters(maps[i]).Where(a=>a.Item5!=1&&!Packets.IsExtendedFriend(maps[i],a.Item1))
        .Select(a=>(int)a.Item1).SequenceEqual(enemies[i]),"source catalog and actual monster projection match room "+maps[i]);
}
Check(TutorialCatalog.Map(maps[^1])!.Monsters is [[401,1,1,0,0,255]],"last native room has a single actual actor401 code1");

const string account="job9tutorialqa", name="教程审计九";
Check(store.CreateAccount(account,"synthetic-native-tutorial-only"),"synthetic account");
var game=new GameServer(cfg,store,log);
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",Flags)!;
using var memory=new MemoryStream();
var player=new GameSession{Authed=true,Account=account,Roster=store.ListCharacters(account),
    Stream=memory,Phase="Roster",GamePort=10019};
var trace=new List<object>();
var mainBagObservations=new List<object>();
int character=0;
CharRow? Durable()=>character==0?null:new CharStore(cfg,log,output).FindCharacter(character);
object? Projection(CharRow? row)=>row==null?null:new
{
    row.Id,row.Job,row.Level,Exp=CharStore.GetExp(row),Fatigue=CharStore.GetFatigue(row),
    Tutorial=CharStore.IsTutorialFinished(row),Gold=CharStore.GetGold(row),Grow=CharStore.GetGrowType(row),
    Inventory=CharStore.GetInventory(row).Select(i=>new{ i.Slot,i.ItemId,i.Count }).OrderBy(i=>i.Slot).ToArray(),
    Completed=CharStore.GetCompletedQuests(row).Order().ToArray(),Accepted=CharStore.GetAcceptedQuests(row).Order().ToArray()
};
void WriteTrace(bool complete=false)=>File.WriteAllText(Path.Combine(output,"job9-starter-disassembly-server-oracle.json"),
    JsonSerializer.Serialize(new{source="f8e95f8ed7b6433d11daa195adfbbd146ee72c89",synthetic=true,completed=complete,
        job,dungeon,frames=trace,mainBagObservations,assertions=passed},new JsonSerializerOptions{WriteIndented=true}));
List<Frame> Send(ushort op,byte[] body)
{
    var before=Durable();
    var beforePhase=player.Phase;
    var beforeMap=player.MapId;
    memory.SetLength(0);memory.Position=0;
    ((Task)dispatch.Invoke(game,[memory,player,"synthetic-job9-tutorial",op,body])!).GetAwaiter().GetResult();
    memory.Position=0;
    var frames=new List<Frame>();
    while(memory.Position<memory.Length)
    {
        var raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add(new(raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    if(character==0&&op==5&&store.ListCharacters(account) is {Count:1} roster)character=roster[0].Id;
    var after=Durable();
    trace.Add(new{command=op,request=Convert.ToHexString(body),beforePhase,beforeMap,
        before=Projection(before),phase=player.Phase,player.DungeonId,player.MapId,
        player.Town,player.Area,player.X,player.Y,player.Dir,player.Op31Sent,player.SettlementStarted,player.SettlementPublished,
        after=Projection(after),frames=frames.Select(f=>new {f.Class,f.Op,length=f.Body.Length,
            body=f.Op is 15 or 16 or 28 or 29 or 30 or 31 or 37 or 38 or 42 or 475?Convert.ToHexString(f.Body):null}).ToArray()});
    WriteTrace();
    return frames;
}
bool Reply(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==1);
bool Has(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==0&&f.Op==op);
int Count(List<Frame> frames,ushort op)=>frames.Count(f=>f.Class==0&&f.Op==op);
bool ExpNotice(List<Frame> frames,CharRow row)=>frames.Any(f=>f.Class==0&&f.Op==37&&f.Body.Length>=9&&
    f.Body[0]==row.Level&&BitConverter.ToUInt64(f.Body,1)==Packets.ClientExperience(row.Level,CharStore.GetExp(row)));

// Same C5 ordinary request shape already exercised by native creation regression.
byte[] nameBytes=Encoding.GetEncoding(54936).GetBytes(name);
byte[] create=new byte[5+nameBytes.Length+4+4];
create[0]=job;BitConverter.GetBytes((uint)nameBytes.Length).CopyTo(create,1);nameBytes.CopyTo(create,5);
create[5+nameBytes.Length+2]=255;
var creation=Send(5,create);
var born=Durable()!;
Check(Reply(creation,5)&&born.Id==character&&born.Job==job&&born.Level==1&&CharStore.GetExp(born)==0&&
    CharStore.GetFatigue(born)==156&&!CharStore.IsTutorialFinished(born)&&player.Selected==null,
    "actual C5 creates durable unselected level1 job9 role");
var selected=Send(4,[0,0]);
Check(Reply(selected,4)&&player.Selected?.Id==character&&player.Phase=="Town"&&!CharStore.IsTutorialFinished(player.Selected!),
    "actual C4 selects correct native role");
var begin=Send(120,[]);
Check(Reply(begin,15)&&Reply(begin,16)&&Has(begin,27)&&Has(begin,28)&&Has(begin,29)&&
    player.Phase=="DungeonSelect"&&player.DungeonId==dungeon&&player.MapId==maps[0]&&
    CharStore.GetFatigue(Durable()!)==156,"C120 uses actual internal selector C15/C16 and original first map, no fatigue");
int kills=0,clearNotices=0;
for(int i=0;i<maps.Length;i++)
{
    Check(player.MapId==maps[i]&&player.Phase==(i==0?"DungeonSelect":"Dungeon"),"native arrival at "+maps[i]);
    var loaded=Send(37,[]);
    Check(Reply(loaded,37)&&Has(loaded,30)&&player.Phase=="Dungeon"&&Count(loaded,31)==0,
        "actual C37 loads native room, not a terminal clear "+maps[i]);
    foreach(int actor in enemies[i])
    {
        var placement=Packets.BaseRoomMonsters(maps[i]).Single(a=>a.Item1==actor);
        var before=Durable()!;
        uint baseExp=Packets.MonsterKillExp(placement.Item3,before.Level,1.0,player.DungeonDifficulty);
        uint expected=checked(baseExp*2);
        byte[] body=new byte[38];BitConverter.GetBytes((uint)actor).CopyTo(body,0);
        var death=Send(39,body);kills++;clearNotices+=Count(death,31);
        var after=Durable()!;
        Check(Has(death,38)&&player.KilledByMap.TryGetValue(maps[i],out var dead)&&dead.Contains((uint)actor)&&
            CharStore.GetExp(after)==CharStore.GetExp(before)+expected&&ExpNotice(death,after)&&
            player.Selected==after&&CharStore.GetFatigue(after)==156,"actual C39 and exact original-table EXP "+expected+" actor "+actor+" in "+maps[i]);
        bool terminal=i==maps.Length-1;
        Check(Count(death,31)==(terminal?1:0)&&CharStore.IsTutorialFinished(after)==terminal,
            terminal?"actual terminal enemy completes native tutorial before notification":"intermediate enemy has no completion");
        // A subsequent genuine duplicate report is a replay, not another kill.
        if(i==1&&actor==401)
        {
            var duplicate=Send(39,body);
            Check(Durable()==after&&!Has(duplicate,31)&&player.Kills==kills,
                "same native room actor replay cannot award EXP or complete again");
        }
    }
    if(i==maps.Length-1)break;
    var move=new byte[64];move[0]=(byte)(i+1);
    var moved=Send(45,move);
    Check(Reply(moved,45)&&Has(moved,29)&&player.MapId==maps[i+1],
        "actual C45 native adjacent route into "+maps[i+1]);
}
Check(kills==16&&clearNotices==1&&player.Op31Sent&&player.SettlementStarted&&CharStore.IsTutorialFinished(Durable()!),
    "original seven-room job9 completed through sixteen source actors and one N31");
var completed=Durable()!;
var settled=Send(46,new byte[16]);
Check(!Has(settled,34)&&!Has(settled,35)&&!Reply(settled,46)&&CharStore.IsTutorialFinished(Durable()!)&&
    CharStore.GetExp(Durable()!)==CharStore.GetExp(completed),"current native tutorial C46 saves completion without ordinary card settlement");
var before475=Durable()!;
var expected475=before475.Level<2?Math.Max(CharStore.GetExp(before475),CharStore.TotalExpForLevel(2)):CharStore.GetExp(before475);
var catchup=Send(475,[]);
var after475=Durable()!;
Check(Reply(catchup,475)&&ExpNotice(catchup,after475)&&Has(catchup,21)&&after475.Level>=2&&
    CharStore.GetExp(after475)==expected475,"actual post-tutorial C475 exact remaining level2 EXP if any, N37 and N21");
var exit=Send(42,[]);
var afterExit=Durable()!;
Check(Reply(exit,42)&&player.Phase=="Town"&&player.Town==38&&player.Area==0&&player.X==1677&&player.Y==222&&
    player.Dir==5&&CharStore.IsTutorialFinished(afterExit)&&CharStore.GetFatigue(afterExit)==156&&
    CharStore.GetExp(afterExit)==CharStore.GetExp(after475),"actual C42 normal original return location without ordinary fatigue or extra EXP");
Send(7,[]);
player.Roster=store.ListCharacters(account);
var reselection=Send(4,[0,0]);
Check(Reply(reselection,4)&&player.Phase=="Town"&&player.Selected!.Id==character&&CharStore.IsTutorialFinished(Durable()!),
    "re-selection from real durable role preserves tutorial completion");
var noRestart=Send(120,[]);
Check(!Reply(noRestart,16)&&player.Phase=="Town"&&CharStore.IsTutorialFinished(Durable()!)&&
    CharStore.GetExp(Durable()!)==CharStore.GetExp(afterExit),"actual ready event cannot start finished tutorial again");
// Real earned-source oracle: the actual fresh role's original starter
// shoulder, not a GM grant or synthetic equipment row.
const uint shoulder=400180181,cube=3037,soul=10100115;
const int internalShoulder=12,actorShoulder=15,bagSlot=9;
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(i=>i.ItemId==item).Sum(i=>i.Count);
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
string RawRole(int id)
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT snapshot_json FROM cn100_characters WHERE character_id=@id",sql);
    cmd.Parameters.AddWithValue("@id",id);return (string)cmd.ExecuteScalar()!;
}
string RawWorld()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT globals_json FROM cn100_world WHERE singleton=1",sql);
    return (string)cmd.ExecuteScalar()!;
}
var prior=Durable()!;
Check(prior.Level==2&&CharStore.GetGrowType(prior)==0&&CharStore.IsTutorialFinished(prior)&&
    CharStore.GetInventory(prior).Count==0&&CharStore.GetEquipment(prior).Count==6&&
    CharStore.GetEquipment(prior).Any(w=>w.EquipSlot==internalShoulder&&w.ItemId==shoulder)&&
    EquipmentMetadata.Rarity(shoulder)==0&&EquipmentMetadata.Level(shoulder)==1&&EquipmentMetadata.WornSlot(shoulder)==internalShoulder&&
    RepairCatalog.MaxDurability((int)shoulder)==32&&DisassemblyMaterials.SoulOf(shoulder,0)==soul&&
    !CharStore.LockedInBag(prior,65536+internalShoulder),
    "actual original job9 starter shoulder Lv1 white/max32, initial real worn ownership and empty bag");
byte[] moveGear=new byte[28];
moveGear[0]=3;BitConverter.GetBytes((ushort)actorShoulder).CopyTo(moveGear,1);
BitConverter.GetBytes(shoulder).CopyTo(moveGear,3);BitConverter.GetBytes(1u).CopyTo(moveGear,7);
moveGear[11]=0;BitConverter.GetBytes(ushort.MaxValue).CopyTo(moveGear,12);
var movedGear=Send(19,moveGear);var afterMove=Durable()!;
Check(movedGear.Single(f=>f.Class==1&&f.Op==19).Body.SequenceEqual(Packets.MoveItemspaceAck(3,actorShoulder,1,0,bagSlot))&&
    CharStore.GetEquipment(afterMove).Count==5&&CharStore.GetInventory(afterMove).Contains((bagSlot,(long)shoulder,1L))&&
    CharStore.GetDurabilityFor(afterMove,(int)shoulder,bagSlot)==32,
    "actual original C19 auto removes only starter shoulder into first empty equipment bag slot9");
byte[] area=new byte[10];BitConverter.GetBytes(40u).CopyTo(area,0);area[4]=1;
BitConverter.GetBytes(checked((ushort)player.X)).CopyTo(area,5);
BitConverter.GetBytes(checked((ushort)player.Y)).CopyTo(area,7);area[9]=player.Dir;
Send(36,area);
Check(player.Phase=="Town"&&player.Town==40&&player.Area==1,
    "actual original C36 synthetic map report enters NPC11 disassembly area40/1");
byte[] disassembly=new byte[10];disassembly[1]=disassembly[2]=255;
BitConverter.GetBytes(11u).CopyTo(disassembly,3);disassembly[7]=1;BitConverter.GetBytes((ushort)bagSlot).CopyTo(disassembly,8);
var beforeDis=Durable()!;long rev=Revision();string beforeWorld=RawWorld(),beforeRaw=RawRole(character);
var result=Send(26,disassembly);var afterDis=Durable()!;
bool accepted=Reply(result,26);
Console.WriteLine($"OBS starter C26 accepted={accepted} playerLevel={afterDis.Level} rev={rev}->{Revision()} ack="+
    string.Join(",",result.Where(f=>f.Class==1&&f.Op==26).Select(f=>Convert.ToHexString(f.Body))));
if(!accepted)
{
    Check(result.Any(f=>f.Class==1&&f.Op==26&&f.Body.Length>0&&f.Body[0]==0)&&
        RawWorld()==beforeWorld&&RawRole(character)==beforeRaw&&Revision()==rev,
        "actual original starter disassembly refusal observed without any state mutation");
    WriteTrace(true);
    Console.WriteLine("JOB9_NATIVE_STARTER_DISASSEMBLY_OBSERVED_REFUSAL; original rules retained");
    return;
}
var ack=result.Single(f=>f.Class==1&&f.Op==26&&f.Body[0]==1).Body;
Check(ack.Length>=8&&ack[1]==1&&BitConverter.ToUInt16(ack,2)==bagSlot&&ack[4]==0&&
    BitConverter.ToUInt16(ack,5)==ushort.MaxValue&&ack.Length==8+10*ack[7],"actual original C26 receipt shape");
var grants=Enumerable.Range(0,ack[7]).Select(i=>new{Slot=BitConverter.ToUInt16(ack,8+10*i),
    Item=BitConverter.ToUInt32(ack,10+10*i),Quantity=BitConverter.ToUInt32(ack,14+10*i)}).ToArray();
Console.WriteLine("OBS starter C26 actual earned grants="+JsonSerializer.Serialize(grants));
Check(grants.Length==2&&grants.Where(g=>g.Item==cube&&g.Slot==367).Sum(g=>(long)g.Quantity) is >=5 and <=10&&
    grants.Where(g=>g.Item==soul&&g.Slot==369).Sum(g=>(long)g.Quantity)==1,
    "actual source-backed rarity0 C26 reward 5–10 clear crystals plus one ordinary soul");
long earned=grants.Where(g=>g.Item==cube).Sum(g=>(long)g.Quantity);
bool NoMirror(int id)
{
    var raw=JsonSerializer.Deserialize<CharRow>(RawRole(id))!;
    return CharStore.GetInventory(raw).All(i=>CharStore.FixedCubeSlot(i.ItemId)<0);
}

 // Observe actual N13 only, without constructing any new game response.
 // Packets.ItemMain13 has the container0, extra slots, row count header
 // and 153-byte rows: wallet, item1 total, then physical/projected items
 // sorted by slot. These fields are independently decoded from the received body.
 void ObserveMainBag(string label,List<Frame> frames,CharRow row)
 {
     var actualInventory=CharStore.GetInventory(row);
     var rawPhysical=JsonSerializer.Deserialize<CharRow>(RawRole(row.Id))!;
     var expected=new List<(int Slot,long ItemId,long Count)>{
         (0,0,CharStore.GetGold(row)),(1,1,actualInventory.Where(i=>i.ItemId==1).Sum(i=>i.Count))};
     expected.AddRange(actualInventory.Where(i=>i.ItemId!=1).OrderBy(i=>i.Slot));
     var packets=frames.Select((frame,index)=>(frame,index)).Where(x=>x.frame.Class==0&&x.frame.Op==13&&
         x.frame.Body.Length>=5&&x.frame.Body[0]==0&&
         x.frame.Body.Length==5+153*BitConverter.ToUInt16(x.frame.Body,3)).ToArray();
     foreach(var (packet,index) in packets)
     {
         var raw=packet.Body;ushort count=BitConverter.ToUInt16(raw,3);
         var rows=Enumerable.Range(0,count).Select(i=>{
             var bytes=raw.AsSpan(5+153*i,153).ToArray();
             int slot=BitConverter.ToUInt16(bytes,0);
             long item=BitConverter.ToUInt32(bytes,2),quantity=BitConverter.ToUInt32(bytes,6);
             int canonical=CharStore.FixedCubeSlot(item);
             return new{Index=i,Slot=slot,ItemId=item,Count=quantity,Durability=BitConverter.ToUInt16(bytes,11),
                 UnsealedCount=bytes[71],SharedMaterial=canonical>=0,CanonicalSharedSlot=canonical,
                 LegalSharedPosition=canonical<0?(bool?)null:canonical==slot&&CharStore.AllowedBagPosition(row,item,slot),
                 RowHex=raw.Length<=2048?Convert.ToHexString(bytes):null};
         }).ToArray();
         var observation=new{label,index,roleId=row.Id,container=raw[0],extraSlots=BitConverter.ToUInt16(raw,1),
             length=raw.Length,rowCount=count,BodyHex=raw.Length<=2048?Convert.ToHexString(raw):null,
             Sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(raw)),
             Gold=CharStore.GetGold(row),Item1=expected[1].Count,
             nonsharedBag=actualInventory.Where(i=>CharStore.FixedCubeSlot(i.ItemId)<0).OrderBy(i=>i.Slot).Select(i=>new{i.Slot,i.ItemId,i.Count}).ToArray(),
             physicalBag=CharStore.GetInventory(rawPhysical).OrderBy(i=>i.Slot).Select(i=>new{i.Slot,i.ItemId,i.Count}).ToArray(),
             matchesOrderedSourceRows=rows.Select(x=>(x.Slot,x.ItemId,x.Count)).SequenceEqual(expected),rows};
         mainBagObservations.Add(observation);
         Console.WriteLine("OBS native main bag "+JsonSerializer.Serialize(observation));
     }
     if(packets.Length==0)Console.WriteLine("OBS native main bag missing for "+label);
 }

bool WirePool(List<Frame> frames,CharRow row)
{
    var packet=frames.Where(f=>f.Class==0&&f.Op==13&&f.Body.Length>=5&&f.Body[0]==0&&
        f.Body.Length==5+153*BitConverter.ToUInt16(f.Body,3)).LastOrDefault();
    if(packet==null)return false;
    var raw=packet.Body;
    var items=Enumerable.Range(0,BitConverter.ToUInt16(raw,3)).Select(i=>raw.AsSpan(5+153*i,153).ToArray()).ToArray();
    return new[]{cube,soul}.All(item=>items.Count(r=>BitConverter.ToUInt16(r,0)==CharStore.FixedCubeSlot(item)&&
        r.AsSpan().SequenceEqual(Packets.UpdateItem14(CharStore.FixedCubeSlot(item),item,Held(row,item)).AsSpan(3)))==1);
}
Check(Held(afterDis,shoulder)==0&&CharStore.GetEquipment(afterDis).SequenceEqual(CharStore.GetEquipment(beforeDis))&&
    Held(afterDis,cube)==earned&&Held(afterDis,soul)==1&&NoMirror(character)&&WirePool(result,afterDis)&&
    CharStore.GetGold(afterDis)==CharStore.GetGold(beforeDis)&&CharStore.GetExp(afterDis)==CharStore.GetExp(beforeDis)&&
    Revision()>rev,"actual original earned C26 removes shoulder once, real two fixed receipt credits, exact N13 and no SQL role mirror");
ObserveMainBag("earned starter C26",result,afterDis);
string onceWorld=RawWorld(),onceRaw=RawRole(character);long onceRev=Revision();
var replay=Send(26,disassembly);
Check(!Reply(replay,26)&&RawWorld()==onceWorld&&RawRole(character)==onceRaw&&Revision()==onceRev,
    "actual same consumed original instance replay cannot create a second reward");
var releasedStarter=Send(7,[]);
Check(Reply(releasedStarter,7)&&player.Selected==null&&!game.IsOnline(character),
    "actual C7 releases original starter character before any same-account sibling creation or selection");
byte[] otherName=Encoding.GetEncoding(54936).GetBytes("教程兄弟九");
byte[] other=new byte[5+otherName.Length+4+4];other[0]=job;
BitConverter.GetBytes((uint)otherName.Length).CopyTo(other,1);otherName.CopyTo(other,5);
other[5+otherName.Length+2]=255;
var secondCreate=Send(5,other);
var sibling=store.ListCharacters(account).Single(r=>r.Id!=character);
Check(Reply(secondCreate,5)&&sibling.Level==1&&!CharStore.IsTutorialFinished(sibling)&&
    Held(sibling,cube)==earned&&Held(sibling,soul)==1&&Held(sibling,shoulder)==0&&NoMirror(sibling.Id),
    "actual new same-account sibling sees original earned pool but no mirrored physical inventory");
player.Roster=store.ListCharacters(account);
var siblingSelect=Send(4,BitConverter.GetBytes((ushort)player.Roster.FindIndex(r=>r.Id==sibling.Id)));
var reopened=new CharStore(cfg,log,output);
var siblingAfter=reopened.FindCharacter(sibling.Id)!;
Check(Reply(siblingSelect,4)&&player.Selected!.Id==sibling.Id&&!game.IsOnline(character)&&game.IsOnline(sibling.Id)&&
    WirePool(siblingSelect,siblingAfter)&&
    Held(siblingAfter,cube)==earned&&Held(siblingAfter,soul)==1&&
    Held(reopened.FindCharacter(character)!,cube)==earned&&Held(reopened.FindCharacter(character)!,soul)==1&&
    NoMirror(character)&&NoMirror(sibling.Id),
    "actual sibling C4 original N13 plus fresh persistent store sees exact earned pool without duplicate grants");
ObserveMainBag("same-account sibling C4 after original C7",siblingSelect,siblingAfter);
Check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),"isolated MySQL validates with no local fallback");
WriteTrace(true);
Console.WriteLine($"JOB9_NATIVE_STARTER_DISASSEMBLY_ORACLE {passed} actual assertions; trace={Path.Combine(output,"job9-tutorial-server-oracle.json")}");
internal sealed record Frame(byte Class,ushort Op,byte[] Body);
