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
string output=Path.GetFullPath(Path.Combine("artifacts","native-fixed-material-disassembly-audit",db.Database));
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


const string account="fixedearnedqa", capped="fixedcappedqa";
const long gear=100050921,cube=3037,epicSoul=10158124;
long[] ids=[3033,3034,3035,3036,3037,3262,10100115,10100116,10099773,10099774,10099775,10158124];
Check(EquipmentMetadata.Rarity(gear)==4&&EquipmentMetadata.WornSlot(gear)>=0&&
    CharStore.CategoryRange(gear)==(9,64)&&CharStore.FixedCubeSlot(cube)==367&&CharStore.FixedCubeSlot(epicSoul)==374,
    "actual original epic template and canonical crystal / soul layout");
CharRow Old(int id,string owner,int slot,bool equipment,long cubes,long souls)
{
    var root=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    root["tutorial_finished"]=true;root["gold"]=id*10000;
    var inv=new JsonArray();
    if(equipment)inv.Add(new JsonArray(9,gear,1));
    if(cubes>0)inv.Add(new JsonArray(367,cube,cubes));
    if(souls>0)inv.Add(new JsonArray(374,epicSoul,souls));
    root["inventory"]=inv;
    return new CharRow(id,owner,slot,"分解审"+id,100,0,root.ToJsonString());
}
var rows=new[]{Old(1,account,0,true,2,0),Old(2,account,1,false,3,1),
    Old(3,capped,0,true,int.MaxValue,0),Old(4,capped,1,false,0,0)};
store.ImportNativeSave(JsonSerializer.SerializeToUtf8Bytes(new{
    Accounts=new[]{account,capped}.Select(a=>new AccountRow(a,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        CharStore.HashPassword("synthetic-fixed-disassembly-"+a))).ToArray(),Characters=rows,NextCharId=5}));
CharStore Reload()=>new(cfg,log,output);
CharRow Durable(int id)=>Reload().FindCharacter(id)!;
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
string Fingerprint()=>JsonSerializer.Serialize(new{Revision=Revision(),World=RawWorld(),Roles=rows.Select(x=>RawRole(x.Id)).ToArray()});
bool RawNoMirror(int id)
{
    var row=JsonSerializer.Deserialize<CharRow>(RawRole(id))!;
    var root=JsonNode.Parse(row.StateJson)!.AsObject();
    return root["inventory"] is JsonArray inv&&inv.All(n=>n is JsonArray a&&a.Count>=3&&
        !ids.Contains(a[1]!.GetValue<long>())&&a[0]!.GetValue<int>() is not (>=363 and <=374));
}
Check(store.Counts()==(2,4)&&Held(Durable(1),cube)==5&&Held(Durable(2),cube)==5&&
    Held(Durable(1),epicSoul)==1&&Held(Durable(2),epicSoul)==1&&
    Held(Durable(3),cube)==int.MaxValue&&Held(Durable(4),cube)==int.MaxValue&&rows.All(r=>RawNoMirror(r.Id)),
    "actual shared canonical source and full-capacity control imported without role mirrors");
var game=new GameServer(cfg,store,log);
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
using var memory=new MemoryStream();using var capMemory=new MemoryStream();
var s=new GameSession{Authed=true,Account=account,Roster=store.ListCharacters(account),Phase="Roster",Stream=memory,GamePort=10019};
var c=new GameSession{Authed=true,Account=capped,Roster=store.ListCharacters(capped),Phase="Roster",Stream=capMemory,GamePort=10019};
List<Frame> Send(GameSession session,ushort op,byte[] body)
{
    var stream=(MemoryStream)session.Stream!;stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,session,"synthetic-original-fixed-disassembly",op,body])!).GetAwaiter().GetResult();
    stream.Position=0;var result=new List<Frame>();
    while(stream.Position<stream.Length)
    {
        var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        result.Add(new(raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return result;
}
bool Ack(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==1);
bool Denied(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==0);
List<Frame> Select(GameSession session,int id)
{
    session.Roster=store.ListCharacters(session.Account);
    int index=session.Roster.FindIndex(x=>x.Id==id);
    if(index<0)throw new InvalidOperationException("Synthetic role absent.");
    var result=Send(session,4,BitConverter.GetBytes((ushort)index));
    Check(Ack(result,4)&&session.Selected?.Id==id&&session.Phase=="Town","actual C4 synthetic role "+id);
    return result;
}
void DisassemblyRoom(GameSession session)
{
    // Same original NPC11 town context as the existing early campaign
    // native-disassembly route. C36 is a synthetic native area report,
    // not a graphical path or a direct session state mutation.
    var body=new byte[10];BitConverter.GetBytes(40u).CopyTo(body,0);body[4]=1;
    BitConverter.GetBytes(checked((ushort)session.X)).CopyTo(body,5);
    BitConverter.GetBytes(checked((ushort)session.Y)).CopyTo(body,7);body[9]=session.Dir;
    Send(session,36,body);
    Check(session.Town==40&&session.Area==1&&session.Phase=="Town","actual C36 enters original NPC11 area40/1");
}
byte[] Frame26(ushort slot)
{
    var body=new byte[10];body[1]=body[2]=255;
    BitConverter.GetBytes(11u).CopyTo(body,3);body[7]=1;
    BitConverter.GetBytes(slot).CopyTo(body,8);return body;
}
bool WirePool(List<Frame> frames,CharRow row)
{
    var main=frames.Where(f=>f.Class==0&&f.Op==13&&f.Body.Length>=5&&f.Body[0]==0&&
        f.Body.Length==5+153*BitConverter.ToUInt16(f.Body,3)).LastOrDefault();
    if(main==null)return false;
    var b=main.Body;
    var wireRows=Enumerable.Range(0,BitConverter.ToUInt16(b,3)).Select(i=>b.AsSpan(5+153*i,153).ToArray()).ToArray();
    foreach(var id in ids)
    {
        int slot=CharStore.FixedCubeSlot(id);long count=Held(row,id);
        var found=wireRows.Where(x=>BitConverter.ToUInt16(x,0)==slot).ToArray();
        if(count==0){if(found.Length!=0)return false;}
        else if(found.Length!=1||!found[0].AsSpan().SequenceEqual(Packets.UpdateItem14(slot,id,count).AsSpan(3)))return false;
    }
    return true;
}
List<(ushort Slot,uint Item,uint Quantity)> Grants(List<Frame> frames)
{
    var ack=frames.Single(f=>f.Class==1&&f.Op==26&&f.Body[0]==1).Body;
    if(ack.Length<8||ack[1]!=1||BitConverter.ToUInt16(ack,2)!=9||ack[4]!=0||
        BitConverter.ToUInt16(ack,5)!=ushort.MaxValue||ack.Length!=8+10*ack[7])
        throw new InvalidOperationException("Original C26 receipt format differs.");
    return Enumerable.Range(0,ack[7]).Select(i=>(BitConverter.ToUInt16(ack,8+10*i),
        BitConverter.ToUInt32(ack,10+10*i),BitConverter.ToUInt32(ack,14+10*i))).ToList();
}
Select(s,1);DisassemblyRoom(s);
var before=Durable(1);
var siblingBefore=Durable(2);
uint piece=EpicPieceCN.Material(gear);
long pieceBefore=Reload().EpicPieceBalance(account,piece);
var paid=Send(s,26,Frame26(9));
Check(Ack(paid,26),"actual original NPC C26 disassembles one known epic instance");
var granted=Grants(paid);var after=Durable(1);var sibling=Durable(2);
Console.WriteLine("OBS C26 original actual rewards="+JsonSerializer.Serialize(granted.Select(g=>new{g.Slot,g.Item,g.Quantity}))+
    $" pieceTemplate={piece} pieceCount={pieceBefore}->{Reload().EpicPieceBalance(account,piece)}");
Check(granted.Where(x=>x.Item==cube).Sum(x=>(long)x.Quantity) is >=5 and <=10&&
    granted.Where(x=>x.Item==epicSoul).Sum(x=>(long)x.Quantity)==1,
    "actual same original NPC random 5–10 clear crystals and one original epic soul, not invented quantity");
Check(ids.All(id=>Held(after,id)==Held(before,id)+granted.Where(x=>x.Item==id).Sum(x=>(long)x.Quantity))&&
    ids.All(id=>Held(sibling,id)==Held(siblingBefore,id)+granted.Where(x=>x.Item==id).Sum(x=>(long)x.Quantity))&&
    ids.All(id=>Held(after,id)==Held(sibling,id))&&granted.Where(x=>ids.Contains(x.Item)).All(x=>x.Slot==CharStore.FixedCubeSlot(x.Item))&&
    Held(after,gear)==0&&Held(sibling,gear)==0&&RawNoMirror(1)&&RawNoMirror(2)&&WirePool(paid,after),
    "actual gear deletion and all fixed receipt credits commit exactly once to shared authority; N13 exact full rows, no raw mirrors");
if(piece!=0)Check(Reload().EpicPieceBalance(account,piece)-pieceBefore is >=90 and <=110,
    "native epic-piece account material included in the same actual successful transaction");
else Check(Reload().EpicPieceBalance(account,piece)==pieceBefore,
    "no epic-piece award invented for template absent from original epicpiece table");
string afterOnce=Fingerprint();
var replay=Send(s,26,Frame26(9));
Check(Denied(replay,26)&&Fingerprint()==afterOnce,"replayed disassembly of the consumed original slot does not duplicate any reward or account update");
Send(s,7,[]);
var switched=Select(s,2);
Check(WirePool(switched,Durable(2))&&ids.All(id=>Held(Durable(2),id)==Held(after,id)),
    "actual C4 switch to sibling projects all original earned crystals and souls");
Select(c,3);DisassemblyRoom(c);
var fullBefore=Durable(3);
long fullPieces=Reload().EpicPieceBalance(capped,piece);
string capBefore=Fingerprint();
var refused=Send(c,26,Frame26(9));
Check(Denied(refused,26)&&Fingerprint()==capBefore&&Durable(3)==fullBefore&&Held(Durable(3),gear)==1&&
    Held(Durable(3),cube)==int.MaxValue&&Held(Durable(4),cube)==int.MaxValue&&
    Reload().EpicPieceBalance(capped,piece)==fullPieces&&RawNoMirror(3)&&RawNoMirror(4),
    "full native shared crystal capacity rejects entire original C26 before equipment/any reward/account fragment mutation");
Check(ids.All(id=>Held(Durable(1),id)==Held(after,id))&&WirePool(switched,Durable(2))&&
    store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "foreign failed disassembly leaves first account untouched and real MySQL validates");
Console.WriteLine($"Native fixed account earned disassembly MySQL: {checks} actual assertions.");
internal sealed record Frame(byte Class,ushort Op,byte[] Body);
