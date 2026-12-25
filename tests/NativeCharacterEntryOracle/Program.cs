using System.Reflection;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

if(args is not ["--mysql"] and not ["--mysql","--emit-chunks"])
    throw new InvalidOperationException("Use --mysql [--emit-chunks] with isolated temporary MySQL only.");
bool emitChunks=args.Length==2;
int checks=0;
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
string connection=Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")??
    throw new InvalidOperationException("Explicit disposable CN100_MYSQL_CONNECTION is required.");
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1"||db.Port!=33360||db.UserID!="cn100_audit"||string.IsNullOrEmpty(db.Password)||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$"))
    throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
using(var preflight=new MySqlConnection(connection))
{
    preflight.Open();
    using var version=new MySqlCommand("SELECT VERSION()",preflight);
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"", @"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("This integration requires MySQL 8.4.13.");
    using var emptySchema=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(emptySchema.ExecuteScalar())!=0)
        throw new InvalidOperationException("Audit schema must be freshly created and empty.");
}
string output=Path.GetFullPath(Path.Combine("artifacts","native-character-entry-oracle",db.Database));
Directory.CreateDirectory(output);
var cfg=new AppConfig();var log=new FileLog(output);CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
CharStore Reload()=>new(cfg,log,output);
Check(store.Backend=="mysql"&&store.Counts()==(0,0)&&!store.ActivitySwitches.Read().MasterEnabled,
    "fresh native MySQL world with unchanged original disabled activity master");
var channels=new ChannelTable(ChannelTable.DefaultScript());
Check(channels.Endpoints.Any(e=>e.Port==10019&&e.Def.Type==22),"production default ordinary channel type22/port10019");
Check(SoloPerks.Read(store.StateDir)==SoloPerks.Legacy&&SoloPerks.Legacy.Epic&&!SoloPerks.Legacy.BlackDiamond,
    "original absent-file Legacy epic PC room perks, not a forced no-perk fixture");
const string documentKey="auction-mailbox";
Check(store.PeekNativeDocument(documentKey)==null,
    "normal new world starts with no persisted shared mailbox/auction document; no fabricated document");
string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
string HashText(string value)=>Hash(Encoding.UTF8.GetBytes(value));
(long Revision,string GlobalsHash) World()
{
    using var conn=new MySqlConnection(connection);conn.Open();
    using var cmd=new MySqlCommand("SELECT revision,globals_json FROM cn100_world WHERE singleton=1",conn);
    using var read=cmd.ExecuteReader();
    if(!read.Read())throw new InvalidOperationException("missing world");
    return (read.GetInt64(0),HashText(read.GetString(1)));
}
object Document()
{
    byte[]? bytes=store.PeekNativeDocument(documentKey);
    return new {Present=bytes!=null,Size=bytes?.Length??0,Sha256=bytes==null?null:Hash(bytes)};
}
string? DocumentHash()
{
    byte[]? bytes=store.PeekNativeDocument(documentKey);
    return bytes==null?null:Hash(bytes);
}
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchAsync",instance)!;
var onlineField=typeof(GameServer).GetField("_online",instance)!;
var encoding=Encoding.GetEncoding(54936);
byte[] Creation(byte job,string name,byte rawBranch,bool extended)
{
    byte[] bytes=encoding.GetBytes(name);
    int prefix=extended?8:4;
    var body=new byte[5+bytes.Length+prefix+4];
    body[0]=job;BitConverter.GetBytes((uint)bytes.Length).CopyTo(body,1);bytes.CopyTo(body,5);
    int options=5+bytes.Length;body[options+prefix-2]=255;body[options+prefix]=rawBranch;
    return body;
}
async Task<WireFrame[]> Send(GameServer game,GameSession s,ushort op,byte[] body)
{
    var memory=(MemoryStream)s.Stream!;
    memory.SetLength(0);memory.Position=0;
    await ((Task)dispatch.Invoke(game,[memory,s,"synthetic-native-character-entry",op,body])!);
    memory.Position=0;
    var frames=new List<WireFrame>();
    while(memory.Position<memory.Length)
    {
        var raw=await Wire.ReadServerFrameAsync(memory,CancellationToken.None);
        if(raw.Length<16)throw new InvalidDataException("Invalid actual server frame.");
        frames.Add(new(frames.Count,raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
        if(frames.Count>512||frames.Sum(f=>(long)f.Body.Length)>2*1024*1024)
            throw new InvalidDataException("Bounded oracle frame set exceeded.");
    }
    return frames.ToArray();
}
object Snapshot(CharRow row)=>new{
    row.Id,row.Slot,row.AccountId,row.Name,row.Job,row.Level,
    GrowType=CharStore.GetGrowType(row),Exp=CharStore.GetExp(row),Gold=CharStore.GetGold(row),Cera=CharStore.GetCera(row),
    Fatigue=CharStore.GetFatigue(row),FatigueLimit=CharStore.GetFatigueLimit(row),
    Created=CharStore.GetCreated(row),TutorialFinished=CharStore.IsTutorialFinished(row),
    Gear=CharStore.GetEquipment(row).Select(x=>new{x.EquipSlot,x.ItemId}).OrderBy(x=>x.EquipSlot),
    Skills=CharStore.GetSkills(row).OrderBy(x=>x.Key).Select(x=>new{Id=x.Key,x.Value.Slot,x.Value.Level}),
    SpSpent=CharStore.GetSpSpent(row),Accepted=CharStore.GetAcceptedQuests(row).Order(),
    Completed=CharStore.GetCompletedQuests(row).Order(),
    Inventory=CharStore.GetInventory(row).OrderBy(x=>x.Slot).Select(x=>new{x.Slot,x.ItemId,x.Count}),
    StateHash=HashText(row.StateJson),row.StateJson
};
object Frames(WireFrame[] frames)=>frames.Select(f=>new{f.Index,f.Class,f.Op,Length=f.Body.Length,Sha256=Hash(f.Body),f.Body});
var subjects=new List<(GameServer Game,GameSession Session,MemoryStream Stream,CharRow Fresh,byte[] CreateRequest,WireFrame[] CreateFrames)>();
foreach(var job in new byte[]{9,10})
{
    string account="entry_oracle_"+job,name="选角"+job;
    Check(store.CreateAccount(account,"synthetic-entry-oracle-only"),$"job{job} disposable synthetic account");
    var memory=new MemoryStream();var game=new GameServer(cfg,store,log,table:channels);
    var s=new GameSession{Authed=true,Account=account,Roster=store.ListCharacters(account),Stream=memory,
        Phase="Roster",GamePort=10019};
    byte[] request=Creation(job,name,job==9?(byte)0:(byte)1,extended:job==10);
    var creation=await Send(game,s,5,request);
    var roster=Reload().ListCharacters(account);
    var ack=creation.Single(f=>f.Class==1&&f.Op==5).Body;
    Check(roster.Count==1&&s.Roster.SequenceEqual(roster)&&s.Selected==null&&
        ack.Length>=7&&ack[0]==1&&BitConverter.ToUInt16(ack,1)==0&&
        BitConverter.ToUInt32(ack,3)==(uint)(ack.Length-7)&&encoding.GetString(ack,7,ack.Length-7)==name&&
        creation.Any(f=>f.Class==0&&f.Op==2&&f.Body.SequenceEqual(Packets.Roster(roster,cfg.RosterSlots))),
        $"job{job} actual C5 and authoritative N2 roster");
    var fresh=roster.Single();
    Check(fresh.AccountId==account&&fresh.Name==name&&fresh.Level==1&&fresh.Job==job&&fresh.Slot==0&&
        CharStore.GetGrowType(fresh)==0&&CharStore.GetExp(fresh)==0&&CharStore.GetFatigue(fresh)==156&&
        CharStore.GetFatigueLimit(fresh)==156&&CharStore.GetEquipment(fresh).Count==6&&
        CharStore.GetSkills(fresh).Count>0&&CharStore.GetInventory(fresh).Count==0&&!CharStore.IsTutorialFinished(fresh),
        $"job{job} existing original fresh canonical profile");
    subjects.Add((game,s,memory,fresh,request,creation));
}
Check(subjects[0].Fresh.Id!=subjects[1].Fresh.Id,"two distinct authentic synthetic role identities");
foreach(var x in subjects)
{
    var (game,s,memory,fresh,createRequest,createFrames)=x;
    var foreign=Reload().FindCharacter(subjects.Single(t=>t.Fresh.Id!=fresh.Id).Fresh.Id)!;
    var online=(ConcurrentDictionary<int,GameSession>)onlineField.GetValue(game)!;
    int job=fresh.Job;
    var denied=new List<object>();
    async Task Deny(byte[] request,string label,bool foreignProjection=false)
    {
        var before=World();string? doc=DocumentHash();var prior=s.Selected;
        var originalRoster=s.Roster;
        var previousOwn=Reload().ListCharacters(fresh.AccountId);
        var previousForeign=Reload().FindCharacter(foreign.Id);
        if(foreignProjection)s.Roster=[foreign];
        WireFrame[] frames;
        try{frames=await Send(game,s,4,request);}
        finally{if(foreignProjection)s.Roster=originalRoster;}
        var failed=frames.Single(f=>f.Class==1&&f.Op==4);
        Check(failed.Body.SequenceEqual(Packets.Fail(20))&&s.Selected==prior&&World()==before&&
            DocumentHash()==doc&&Reload().ListCharacters(fresh.AccountId).SequenceEqual(previousOwn)&&
            Reload().FindCharacter(foreign.Id)==previousForeign,
            $"job{job} {label} rejects without owner/role/world/shared-state mutation");
        denied.Add(new{Label=label,Request=request,Frames=Frames(frames)});
    }
    Check(s.Selected==null&&s.Phase=="Roster"&&!online.ContainsKey(fresh.Id),"new ordinary roster session is not selected");
    await Deny([0],"truncated C4");
    await Deny([255,255],"out-of-range C4");
    // Only a synthetic server-side corrupted/stale roster projection tests
    // the existing account guard; the actual client cannot send a CharRow.
    await Deny([0,0],"foreign-role roster projection",foreignProjection:true);
    Check(s.Roster.Single()==fresh&&!online.ContainsKey(fresh.Id),"invalid fresh selection creates no online role");
    var oldRow=Reload().FindCharacter(fresh.Id)!;
    var worldBefore=World();
    var docBefore=Document();
    byte[] selectRequest=[0,0];
    var frames=await Send(game,s,4,selectRequest);
    var row=Reload().FindCharacter(fresh.Id)!;
    Check(s.Selected!=null&&s.Selected.Id==row.Id&&s.Selected.AccountId==row.AccountId&&
        s.Selected.StateJson==row.StateJson&&online.TryGetValue(row.Id,out var owner)&&ReferenceEquals(owner,s)&&
        s.Phase=="Town"&&s.BackpackInitSent&&s.EntryQuestSyncPending,
        $"job{job} actual C4 creates current online owner and ordinary Town initial publication");
    Check(row.Id==oldRow.Id&&row.Job==oldRow.Job&&row.AccountId==oldRow.AccountId&&row.Name==oldRow.Name&&
        row.Level==1&&CharStore.GetExp(row)==0&&CharStore.GetGold(row)==CharStore.GetGold(oldRow)&&
        CharStore.GetCera(row)==CharStore.GetCera(oldRow)&&CharStore.GetEquipment(row).SequenceEqual(CharStore.GetEquipment(oldRow))&&
        !CharStore.IsTutorialFinished(row),
        $"job{job} original identity and newborn gameplay state remain valid after entry");
    var ack=frames.Single(f=>f.Class==1&&f.Op==4);
    var body=ack.Body;
    // Current 230B ACK keeps exactly one native Legacy S-grade row.
    Check(body.Length==230&&body[0]==1&&BitConverter.ToUInt32(body,5)==CharStore.GetCreated(row)&&
        BitConverter.ToUInt16(body,9)==row.Id&&BitConverter.ToUInt16(body,11)==CharStore.GetFatigueLimit(row)-CharStore.GetFatigue(row)&&
        BitConverter.ToUInt16(body,13)==CharStore.GetFatigueLimit(row)&&
        body[17]==1&&body[18]==128&&BitConverter.ToUInt64(body,19)==uint.MaxValue&&
        BitConverter.ToUInt32(body,215)==s.Town&&body[225]==0,
        $"job{job} actual ACK4 created/id/fatigue/town/tutorial/perks fields");
    var area=frames.First(f=>f.Class==0&&f.Op==23);
    var users=frames.First(f=>f.Class==0&&f.Op==24);
    var complete=frames.First(f=>f.Class==0&&f.Op==124);
    Check(ack.Index<complete.Index&&complete.Index<area.Index&&area.Index<users.Index&&
        complete.Body.SequenceEqual(BitConverter.GetBytes((uint)row.Id))&&
        area.Body.SequenceEqual(Packets.UserArea((uint)row.Id,s.Town,s.Area,s.X,s.Y,s.Dir))&&
        users.Body.SequenceEqual(Packets.AreaUsersSelf(s.Town,s.Area,(uint)row.Id,s.X,s.Y,s.Dir)),
        $"job{job} actual select completion then N23/N24 agree with authoritative town identity");
    var expectedMain=Packets.ItemMain13Town((uint)CharStore.GetGold(row),CharStore.GetInventory(row),
        (ushort)CharStore.GetExpansionExtraSlots(row),CharStore.GetUnsealed(row),CharStore.GetDurability(row));
    Check(frames.Any(f=>f.Class==0&&f.Op==13&&f.Body.SequenceEqual(expectedMain))&&
        frames.Any(f=>f.Class==0&&f.Op==19)&&frames.Any(f=>f.Class==0&&f.Op==36)&&
        frames.Any(f=>f.Class==0&&f.Op==561)&&frames.Any(f=>f.Class==0&&f.Op==342)&&
        frames.Count(f=>f.Class==0&&f.Op==1)>=2,
        $"job{job} real initial inventory, skills, fatigue, quest snapshots and channel-ready notifications");
    var premium=frames.First(f=>f.Class==0&&f.Op==1755);
    Check(s.Perks==SoloPerks.Legacy&&premium.Body.SequenceEqual(new byte[]{1,128,255,255,255,255,0,0,0,0}),
        $"job{job} actual N1755 matches default ACK4 Legacy perk identity");
    var worldAfter=World();
    var docAfter=Document();
    // A successful C4 may initialize native per-account state as usual.
    // Report that exact durable delta, rather than assuming read-only selection.
    Check(Reload().FindCharacter(foreign.Id)==foreign&&Reload().ValidateDb().Ok,
        $"job{job} other fresh account untouched and native database valid");
    await Deny([255,255],"invalid selection after current Town entry");
    Check(online.TryGetValue(row.Id,out var still)&&ReferenceEquals(still,s),
        $"job{job} previous online owner remains after invalid active selection");
    var oracle=new{
        Schema=1,SourceBase="3b4505e087ee4715c392519210676c3f4cd7e224",
        Runtime=RuntimeInformation.FrameworkDescription,OS=RuntimeInformation.OSDescription,
        CapturedAtUtc=DateTimeOffset.UtcNow,Channel=new{Port=s.GamePort,Type=22},
        Perks=new{s.Perks.PcRoom,s.Perks.BlackDiamond},
        ActivityMaster=store.ActivitySwitches.Read().MasterEnabled,
        Creation=new{Request=createRequest,Frames=Frames(createFrames)},
        Selection=new{Request=selectRequest,Frames=Frames(frames),Before=Snapshot(oldRow),After=Snapshot(row),
            WorldBefore=new{worldBefore.Revision,worldBefore.GlobalsHash},WorldAfter=new{worldAfter.Revision,worldAfter.GlobalsHash},
            SharedDocumentBefore=docBefore,SharedDocumentAfter=docAfter,
            Town=new{s.Town,s.Area,s.X,s.Y,s.Dir,s.Phase,s.BackpackInitSent,s.EntryQuestSyncPending}},
        Negative=denied
    };
    byte[] oracleData=JsonSerializer.SerializeToUtf8Bytes(oracle);
    if(oracleData.Length>4*1024*1024)throw new InvalidDataException("Oracle artifact exceeded bounded JSON limit.");
    string file=$"job{job}-entry.json";
    File.WriteAllBytes(Path.Combine(output,file),oracleData);
    using var compressed=new MemoryStream();
    using(var gzip=new GZipStream(compressed,CompressionLevel.SmallestSize,true))gzip.Write(oracleData);
    byte[] packed=compressed.ToArray();
    File.WriteAllBytes(Path.Combine(output,file+".gz"),packed);
    Console.WriteLine($"ENTRY-ORACLE job={job} frames={frames.Length} json_bytes={oracleData.Length} json_sha256={Hash(oracleData)} gzip_bytes={packed.Length} gzip_sha256={Hash(packed)} before_rev={worldBefore.Revision} after_rev={worldAfter.Revision} town={s.Town}/{s.Area}/{s.X}/{s.Y} created={CharStore.GetCreated(row)}");
    Console.WriteLine("ENTRY-ORDER job="+job+" "+string.Join(",",frames.Select(f=>$"{f.Class}:{f.Op}:{f.Body.Length}")));
    Console.WriteLine("ENTRY-C4 job="+job+" "+Convert.ToHexString(body));
    Console.WriteLine("ENTRY-N23 job="+job+" "+Convert.ToHexString(area.Body));
    Console.WriteLine("ENTRY-N1755 job="+job+" "+Convert.ToHexString(premium.Body));
    if(emitChunks)
    {
        const int chunkChars=3072,maxCompressed=192*1024;
        if(packed.Length<=maxCompressed)
        {
            string b64=Convert.ToBase64String(packed);
            int count=(b64.Length+chunkChars-1)/chunkChars;
            for(int i=0;i<count;i++)
                Console.WriteLine($"ENTRY-CHUNK {file}.gz {i+1}/{count} {Hash(packed)} {b64.Substring(i*chunkChars,Math.Min(chunkChars,b64.Length-i*chunkChars))}");
        }
        else Console.WriteLine($"ENTRY-CHUNKS-BLOCKED {file}.gz: bounded log size exceeded; use generated artifact.");
    }
    online.TryRemove(row.Id,out _);
    memory.Dispose();
}
Check(!File.Exists(Path.Combine(output,"state","auction.json"))&&!File.Exists(Path.Combine(output,"state","store.json")),
    "real native MySQL entry used no legacy file database or manufactured mailbox");
Console.WriteLine($"Native ordinary character entry oracle: {checks} actual MySQL assertions; no listener or original client.");

sealed record WireFrame(int Index,byte Class,ushort Op,byte[] Body);
