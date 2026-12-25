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
string output=Path.GetFullPath(Path.Combine("artifacts","native-role-options-reopen-audit",db.Database));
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





const string owner="nativeroleoptionsqa", foreign="nativeforeignoptsqa";
const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
Check(store.CreateAccount(owner,"synthetic-role-options-only")&&store.CreateAccount(foreign,"synthetic-foreign-options-only"),
    "fresh synthetic owners");
var ordinary=store.CreateCharacter(owner,"设置甲审",0,0,0)!;
var creator=store.CreateCharacter(owner,"设置乙审",10,1,0)!;
var outsider=store.CreateCharacter(foreign,"设置丙审",0,0,0)!;
Check(ordinary!=null&&creator!=null&&outsider!=null&&ordinary.Job==0&&creator.Job==10&&
    ordinary.Id!=creator.Id&&ordinary.AccountId==creator.AccountId&&outsider.AccountId!=ordinary.AccountId,
    "actual source-backed distinct ordinary/Creator character profiles");
CharStore Reload()=>new(cfg,log,output);
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
string Options(string account)=>JsonSerializer.Serialize(Reload().ReadNativeOptions(account));
string Roles()=>JsonSerializer.Serialize(Reload().ListCharacters(owner).Concat(Reload().ListCharacters(foreign)).OrderBy(r=>r.Id));
string initialRoles=Roles();
byte[] bindingsA=Encoding.ASCII.GetBytes("ATTACK\t45\nJUMP\t46\n");
byte[] bindingsB=Encoding.ASCII.GetBytes("ATTACK\t11\nJUMP\t12\n");
byte[] bindingsC=Encoding.ASCII.GetBytes("ATTACK\t47\nJUMP\t48\n");
byte[] valuesA=new byte[512],valuesB=new byte[512],valuesC=new byte[512];
BinaryPrimitives.WriteUInt16LittleEndian(valuesA.AsSpan(2),13);
BinaryPrimitives.WriteUInt16LittleEndian(valuesB.AsSpan(2),27);
BinaryPrimitives.WriteUInt16LittleEndian(valuesC.AsSpan(2),39);
byte[] Counted(byte[] data)
{
    byte[] result=new byte[4+data.Length];BinaryPrimitives.WriteInt32LittleEndian(result,data.Length);
    data.CopyTo(result,4);return result;
}
byte[] BindingNotice(byte[] text,byte map)=>[map,..Counted(text)];
// Only ordinary already-selected synthetic gameplay fixtures, one at a
// time. No authentication, real login, C4, sockets, or simultaneous roles.
void WithRole(CharRow role,Action<GameSession,Func<ushort,byte[],(byte Class,ushort Op,byte[] Body)[]>,Func<(byte Class,ushort Op,byte[] Body)[]>> test)
{
    var read=Reload();
    var actual=read.FindCharacter(role.Id)!;
    var game=new GameServer(cfg,read,log);
    var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
    var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",flags)!;
    var publish=typeof(GameServer).GetMethod("SendCharacterOptionsAsync",flags)!;
    using var memory=new MemoryStream();
    var session=new GameSession{Authed=true,Account=actual.AccountId,Selected=actual,Phase="Town",Town=38,Area=0,
        Roster=read.ListCharacters(actual.AccountId),AcceptedQuests=CharStore.GetAcceptedQuests(actual),Stream=memory,GamePort=10019};
    if(!online.TryAdd(actual.Id,session))throw new InvalidOperationException("single selected synthetic role");
    (byte Class,ushort Op,byte[] Body)[] Frames()
    {
        memory.Position=0;var frames=new List<(byte,ushort,byte[])>();
        while(memory.Position<memory.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
            frames.Add((raw[0],BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),raw[16..]));
        }
        return frames.ToArray();
    }
    (byte Class,ushort Op,byte[] Body)[] Send(ushort op,byte[] body)
    {
        memory.SetLength(0);memory.Position=0;
        ((Task)dispatch.Invoke(game,[memory,session,"synthetic-native-role-options",op,body,null,null])!).GetAwaiter().GetResult();
        return Frames();
    }
    (byte Class,ushort Op,byte[] Body)[] Publish()
    {
        memory.SetLength(0);memory.Position=0;
        ((Task)publish.Invoke(game,[memory,session])!).GetAwaiter().GetResult();
        return Frames();
    }
    try{test(session,Send,Publish);}
    finally{online.TryRemove(actual.Id,out _);}
}
byte[] Single((byte Class,ushort Op,byte[] Body)[] frames,ushort op)=>
    frames.Single(f=>f.Class==0&&f.Op==op).Body;
bool Notice((byte Class,ushort Op,byte[] Body)[] frames,ushort op)=>
    frames.Any(f=>f.Class==0&&f.Op==op);
void Verify(CharRow role,byte[] text,byte[] values)
{
    WithRole(role,(s,send,publish)=>{
        var before=Revision();string own=Options(owner),other=Options(foreign),roles=Roles();
        var frames=publish();
        Check(Single(frames,440).SequenceEqual(BindingNotice(text,role.Job==10?(byte)1:(byte)0))&&
            Single(frames,376).SequenceEqual(Counted(values)),
            "fresh CharStore and original selected-role publication restores exact N440/N376 for "+role.Id);
        Check(Revision()==before&&Options(owner)==own&&Options(foreign)==other&&Roles()==roles,
            "read-only original settings publication changes no persisted options or role state");
    });
}
void Save(CharRow role,byte[] text,byte[] values,CharRow? otherRole,byte[]? expectedOther,byte[]? otherValues)
{
    WithRole(role,(s,send,publish)=>{
        var source=Reload().ReadNativeOptions(role.AccountId).Character(role.Id);
        Check(source.Values==null&&source.Bindings==null,"new character has no inherited settings "+role.Id);
        var defaultFrames=publish();
        Check(Single(defaultFrames,440).SequenceEqual(new NativeCharacterOptions().BindingMessage(role.Job))&&
            Single(defaultFrames,376).SequenceEqual(new NativeCharacterOptions().CharacterMessage()),
            "original absent profile emits existing defaults and correct map "+role.Job);
        string independent=Options(role.AccountId==owner?foreign:owner);
        long before=Revision();var saved=send(198,Counted(text));
        Check(Single(saved,440).SequenceEqual(BindingNotice(text,role.Job==10?(byte)1:(byte)0))&&Revision()==before+1&&
            Reload().ReadNativeOptions(role.AccountId).Character(role.Id).Bindings!.SequenceEqual(text),
            "actual C198 saves once and publishes exact role-local map "+role.Id);
        before=Revision();var opt=send(439,Counted(values));
        var reopened=Reload().ReadNativeOptions(role.AccountId).Character(role.Id);
        Check(!Notice(opt,440)&&Revision()==before+1&&reopened.Values!.SequenceEqual(values)&&reopened.Bindings!.SequenceEqual(text),
            "actual C439 durable role-local options do not reset the saved binding map "+role.Id);
        var options=Reload().ReadNativeOptions(role.AccountId);
        Check(options.Main==null&&options.FirstPage==null&&options.SecondPage==null&&options.Flags==0&&
            Roles()==initialRoles&&Options(role.AccountId==owner?foreign:owner)==independent,
            "role-local options do not replace unrelated account settings or gameplay rows");
        if(otherRole!=null)
        {
            var preserved=options.Character(otherRole.Id);
            Check(preserved.Bindings!.SequenceEqual(expectedOther!)&&preserved.Values!.SequenceEqual(otherValues!),
                "same owner previous role profile preserved when later role saves");
        }
        else if(role.AccountId==owner)
        {
            Check(options.Character(creator.Id).Bindings==null&&options.Character(creator.Id).Values==null,
                "same owner other unsaved role retains absent profile, not inherited bindings");
        }
        string snapshot=Options(role.AccountId);before=Revision();
        var duplicate=send(198,Counted(text));var duplicateOpt=send(439,Counted(values));
        Check(!Notice(duplicate,440)&&!Notice(duplicateOpt,440)&&Revision()==before&&Options(role.AccountId)==snapshot,
            "duplicate complete bindings/options neither reset nor persist twice");
        var truncated=send(198,Counted(Encoding.ASCII.GetBytes("ATTACK\t99\nJUMP\t12")));
        Check(!Notice(truncated,440)&&Notice(truncated,488)&&Revision()==before&&Options(role.AccountId)==snapshot&&Roles()==initialRoles,
            "truncated C198 preserves last profile with original UI feedback and no write");
        var invalid=send(439,Counted(values[..511]));
        Check(!Notice(invalid,440)&&Revision()==before&&Options(role.AccountId)==snapshot&&Roles()==initialRoles,
            "invalid C439 length preserves committed profile without changing the binding map");
    });
}
Save(ordinary,bindingsA,valuesA,null,null,null);
Save(creator,bindingsB,valuesB,ordinary,bindingsA,valuesA);
Save(outsider,bindingsC,valuesC,null,null,null);
Verify(ordinary,bindingsA,valuesA);
Verify(creator,bindingsB,valuesB);
Verify(outsider,bindingsC,valuesC);
Check(Roles()==initialRoles&&store.ValidateDb().Ok&&!File.Exists(Path.Combine(output,"state","store.json")),
    "isolated MySQL original gameplay rows unchanged and no local fallback");
Console.WriteLine($"Native sequential role options MySQL: {checks} actual assertions; synthetic existing gameplay handler and publication, no real client/login.");
