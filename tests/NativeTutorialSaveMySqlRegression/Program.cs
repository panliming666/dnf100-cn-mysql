using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
Console.OutputEncoding=new UTF8Encoding(false);
string connection=Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")??
    throw new InvalidOperationException("Synthetic CI DSN required.");
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1"||db.Port!=33360||db.UserID!="cn100_audit"||string.IsNullOrEmpty(db.Password)||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_[0-9]{8}_[0-9]{6}$"))
    throw new InvalidOperationException("Only a fresh local synthetic audit schema is permitted.");
using(var sql=new MySqlConnection(connection))
{
    sql.Open();
    using var version=new MySqlCommand("SELECT VERSION()",sql);
    if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"",@"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("MySQL 8.4.13 audit instance required.");
    using var count=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",sql);
    if(Convert.ToInt32(count.ExecuteScalar())!=0)throw new InvalidOperationException("Synthetic schema must start with zero tables.");
}
string marker=(Environment.GetEnvironmentVariable("GITHUB_RUN_ID")??"")+"-"+(Environment.GetEnvironmentVariable("GITHUB_RUN_ATTEMPT")??"");
if(!Regex.IsMatch(marker,@"^[0-9]+-[0-9]+$"))
    throw new InvalidOperationException("Fault test requires this run's isolated CI container.");
const string container="dnf100-stage1-mysql";
const string rejection="synthetic native tutorial flag rollback";
string Docker(string[] args,string? input=null)
{
    var info=new ProcessStartInfo("docker"){RedirectStandardInput=true,RedirectStandardOutput=true,
        RedirectStandardError=true,UseShellExecute=false};
    foreach(string arg in args)info.ArgumentList.Add(arg);
    using var child=Process.Start(info)??throw new InvalidOperationException("Docker CLI unavailable.");
    if(input!=null)child.StandardInput.WriteLine(input);
    child.StandardInput.Close();
    var result=child.StandardOutput.ReadToEndAsync();var error=child.StandardError.ReadToEndAsync();
    if(!child.WaitForExit(20000)){child.Kill(entireProcessTree:true);throw new InvalidOperationException("Isolated fault setup timed out.");}
    if(child.ExitCode!=0)throw new InvalidOperationException("Isolated fault setup failed: "+error.GetAwaiter().GetResult().Trim());
    return result.GetAwaiter().GetResult();
}
void Fault(string sql)
{
    string actual=Docker(["inspect","--format","{{index .Config.Labels \"cn100-audit\"}}",container]).Trim();
    if(actual!=marker)throw new InvalidOperationException("Owned ephemeral CI container marker mismatch.");
    Docker(["exec","-i",container,"sh","-c","MYSQL_PWD=\"$MYSQL_ROOT_PASSWORD\" exec mysql -uroot "+db.Database],sql);
}
var cfg=new AppConfig();
string root=Path.GetFullPath(Path.Combine("artifacts","native-tutorial-save-mysql",db.Database));
Directory.CreateDirectory(root);
CharStore.InitializeMySql(cfg);var log=new FileLog(root);var store=new CharStore(cfg,log,root);
var game=new GameServer(cfg,store,log);
const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",flags)!;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
var failures=new List<string>();int passed=0;
void Check(bool ok,string label)
{
    if(ok){passed++;Console.WriteLine("PASS "+label);}
    else{failures.Add(label);Console.WriteLine("FAIL "+label);}
}
void Require(bool ok,string label)
{
    Check(ok,label);if(!ok)throw new InvalidOperationException("Fixture failed: "+label);
}
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
CharRow Durable(int id)=>new CharStore(cfg,log,root).FindCharacter(id)!;
string? TutorialFlag(int id)
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("""
        SELECT JSON_UNQUOTE(JSON_EXTRACT(JSON_UNQUOTE(JSON_EXTRACT(snapshot_json,'$.StateJson')),'$.tutorial_finished'))
        FROM cn100_characters WHERE character_id=@id
        """,sql);
    cmd.Parameters.AddWithValue("@id",id);
    return Convert.ToString(cmd.ExecuteScalar());
}
Require(store.Backend=="mysql"&&store.Counts()==(0,0),"fresh isolated MySQL");
const string account="audit_tutorial_save";
Require(store.CreateAccount(account,"synthetic-tutorial-save-only"),"create disposable account");
var role=store.CreateCharacter(account,"教程审",3,0,0)!;
Require(role!=null&&role.Job==3&&TutorialFlag(role.Id)=="false","real persisted new job3 and exact nested SQL flag");
using var stream=new MemoryStream();
var session=new GameSession{Authed=true,Account=account,Roster=store.ListCharacters(account),
    Stream=stream,Phase="Roster",GamePort=10019};
List<(byte Class,ushort Op,byte[] Body)> ReadFrames()
{
    stream.Position=0;var frames=new List<(byte,ushort,byte[])>();
    while(stream.Position<stream.Length)
    {
        var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
    }
    return frames;
}
void Dispatch(ushort op,byte[] body)
{
    stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,session,"synthetic-native-tutorial-save",op,body,null,null])!).GetAwaiter().GetResult();
}
List<(byte Class,ushort Op,byte[] Body)> Send(ushort op,byte[] body){Dispatch(op,body);return ReadFrames();}
bool Ack(List<(byte Class,ushort Op,byte[] Body)> fs,ushort op)=>fs.Any(f=>f.Class==1&&f.Op==op&&f.Body.Length>0&&f.Body[0]==1);
int Noti(List<(byte Class,ushort Op,byte[] Body)> fs,ushort op)=>fs.Count(f=>f.Class==0&&f.Op==op);
byte[] Death(uint actor){var body=new byte[38];BitConverter.GetBytes(actor).CopyTo(body,0);return body;}
void Load(uint map)
{
    var loaded=Send(37,[]);
    Require(Ack(loaded,37)&&Noti(loaded,30)>0&&session.Phase=="Dungeon"&&session.MapId==map,
        "actual native loaded room "+map);
}
try
{
    var selected=Send(4,[0,0]);
    Require(Ack(selected,4)&&session.Selected?.Id==role.Id&&session.Phase=="Town"&&
        !CharStore.IsTutorialFinished(session.Selected),"actual native C4 fresh role not pre-completed");
    int fatigue=CharStore.GetFatigue(session.Selected!);
    var route=TutorialCatalog.For(session.Selected!);
    Require(route.Job==3&&!route.EventOnly&&route.Dungeon==7111,"current actual normal job3 tutorial route");
    Send(120,[]);
    Require(session.Phase=="DungeonSelect"&&session.DungeonId==7111&&session.MapId==76020,
        "actual C120 starts native tutorial at original initial room");
    for(byte x=0;x<3;x++)
    {
        uint map=76020u+x;Load(map);
        foreach(var actor in Packets.BaseRoomMonsters(map).Where(m=>m.Item5!=1&&!Packets.IsExtendedFriend(map,m.Item1)))
        {
            var hit=Send(39,Death(actor.Item1));
            Require(Noti(hit,38)>0&&Noti(hit,31)==0&&session.KilledByMap.TryGetValue(map,out var dead)&&dead.Contains(actor.Item1),
                "synthetic placed actor report in actual prior room "+map+"/"+actor.Item1);
        }
        var move=new byte[64];move[0]=(byte)(x+1);move[1]=0;
        var moved=Send(45,move);
        // Native ordinary tutorial C45 keeps Dungeon phase; the next C37 confirms the loaded room.
        Require(Ack(moved,45)&&Noti(moved,29)>0&&session.MapId==map+1&&session.Phase=="Dungeon",
            "actual native adjacent tutorial door "+(map+1));
    }
    Load(76023);
    Require(TutorialCatalog.IsBoss(76023)&&TutorialCatalog.Map(76023)!.Enemies.SequenceEqual(new[]{401})&&
        Packets.BaseRoomMonsters(76023).Any(m=>m.Item1==401&&m.Item2==75027&&m.Item4==3)&&
        !session.Op31Sent&&!session.SettlementStarted&&TutorialFlag(role.Id)=="false",
        "actual loaded final boss actor and pending durable tutorial");
    var before=Durable(role.Id);int killsBefore=session.Kills;long revisionBefore=Revision();
    // Fault only the exact false-to-true tutorial flag in this one disposable role.
    // The preceding EXP / wear / ordinary state commits must remain permitted.
    Fault($"""
        DELIMITER //
        CREATE TRIGGER audit_tutorial_flag_reject BEFORE UPDATE ON cn100_characters FOR EACH ROW
        BEGIN
          IF NEW.character_id={role.Id} AND
             JSON_UNQUOTE(JSON_EXTRACT(JSON_UNQUOTE(JSON_EXTRACT(OLD.snapshot_json,'$.StateJson')),'$.tutorial_finished'))='false'
             AND JSON_UNQUOTE(JSON_EXTRACT(JSON_UNQUOTE(JSON_EXTRACT(NEW.snapshot_json,'$.StateJson')),'$.tutorial_finished'))='true'
          THEN SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='{rejection}';
          END IF;
        END//
        DELIMITER ;
        """);
    bool threw=false;
    CharRow after;
    try
    {
        try{Dispatch(39,Death(401));}
        catch(MySqlException e) when(e.SqlState=="45000"&&e.Message.Contains(rejection,StringComparison.Ordinal))
        {threw=true;Console.WriteLine("OBS expected synthetic SQL trigger rejected tutorial commit");}
        var failed=ReadFrames();
        after=Durable(role.Id);
        Check(TutorialFlag(role.Id)=="false"&&!CharStore.IsTutorialFinished(after)&&!CharStore.IsTutorialFinished(session.Selected!),
            "conditional trigger leaves durable and selected tutorial incomplete");
        Check(session.KilledByMap.TryGetValue(76023,out var dead)&&dead.Contains(401)&&session.RoomKills.Contains(401)&&session.Kills==killsBefore+1,
            "prior native enemy death is recorded exactly once despite tutorial write failure");
        Check(Noti(failed,38)>0&&Noti(failed,31)==0&&CharStore.GetExp(after)>=CharStore.GetExp(before)&&Revision()>revisionBefore,
            "ordinary kill publication and real state write survive, no clear publication");
        Console.WriteLine($"OBS flags={session.Op31Sent}/{session.SettlementStarted} exception={threw} exp={CharStore.GetExp(before)}->{CharStore.GetExp(after)}");
        Check(!session.Op31Sent&&!session.SettlementStarted,
            "intended invariant: failed tutorial write leaves clear flags unset");
        var replay=Send(39,Death(401));
        Check(Noti(replay,38)>0&&Noti(replay,31)==0&&session.Kills==killsBefore+1&&
            CharStore.GetExp(Durable(role.Id))==CharStore.GetExp(after)&&TutorialFlag(role.Id)=="false",
            "same native enemy report does not re-award EXP during failed tutorial commit");
    }
    finally{Fault("DROP TRIGGER IF EXISTS audit_tutorial_flag_reject;");}
    // Current native non-7115 C191 calls the same completion helper; do not
    // finish via C42, which retains its existing permissive behavior.
    var retry=Send(191,[1,0]);var completed=Durable(role.Id);
    Check(Noti(retry,170)>0&&Noti(retry,31)==1&&session.Op31Sent&&session.SettlementStarted&&
        TutorialFlag(role.Id)=="true"&&CharStore.IsTutorialFinished(completed)&&
        CharStore.IsTutorialFinished(session.Selected!),
        "intended regression: actual existing C191 retry publishes clear once after durable success");
    Check(CharStore.GetExp(completed)==CharStore.GetExp(after)&&session.Kills==killsBefore+1&&
        CharStore.GetFatigue(completed)==fatigue,"completion retry never re-awards kill EXP or spends fatigue");
    var repeat=Send(191,[1,0]);
    Check(Noti(repeat,31)==0&&Durable(role.Id)==completed,"repeat completion notification cannot write or publish a second clear");
}
finally{online.TryRemove(role.Id,out _);}
Console.WriteLine($"Tutorial save retry contract: {passed} passed, {failures.Count} failed.");
if(failures.Count!=0)throw new InvalidOperationException("Tutorial save retry regression failed: "+string.Join("; ",failures));
