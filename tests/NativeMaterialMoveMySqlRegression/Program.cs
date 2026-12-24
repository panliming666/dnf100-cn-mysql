using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    sql.Open();using var count=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",sql);
    if(Convert.ToInt32(count.ExecuteScalar())!=0)throw new InvalidOperationException("Synthetic schema must start with zero tables.");
}
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
string marker=(Environment.GetEnvironmentVariable("GITHUB_RUN_ID")??"")+"-"+(Environment.GetEnvironmentVariable("GITHUB_RUN_ATTEMPT")??"");
if(!Regex.IsMatch(marker,@"^[0-9]+-[0-9]+$"))throw new InvalidOperationException("Fault test requires this run's isolated CI container.");
const BindingFlags instance=BindingFlags.NonPublic|BindingFlags.Instance;
const BindingFlags stat=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static;
const long item=3300;
var cfg=new AppConfig();
string output=Path.Combine(Path.GetTempPath(),"cn100-material-move-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(output);
int checks=0;
void Check(bool ok,string label){if(!ok)throw new InvalidOperationException("FAIL "+label);checks++;Console.WriteLine("PASS "+label);}
long Revision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
string Fingerprint()
{
    using var sql=new MySqlConnection(connection);sql.Open();using var tx=sql.BeginTransaction(IsolationLevel.RepeatableRead);
    var text=new StringBuilder();
    foreach(var query in new[]{
        "SELECT singleton,version FROM cn100_schema ORDER BY singleton",
        "SELECT singleton,revision,globals_json FROM cn100_world ORDER BY singleton",
        "SELECT account_id,ordinal_value,snapshot_json FROM cn100_accounts ORDER BY account_id",
        "SELECT character_id,account_id,slot_value,character_name,ordinal_value,snapshot_json FROM cn100_characters ORDER BY character_id",
        "SELECT document_key,revision,payload FROM cn100_documents ORDER BY document_key"})
    {
        text.Append(query).Append(';');
        using var cmd=new MySqlCommand(query,sql,tx);using var rows=cmd.ExecuteReader();
        while(rows.Read())for(int i=0;i<rows.FieldCount;i++)
        {
            string value=Convert.ToString(rows.GetValue(i),CultureInfo.InvariantCulture)??"";
            text.Append(value.Length).Append(':').Append(value).Append(';');
        }
    }
    tx.Commit();return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
}
string Docker(string[] args,string? input=null)
{
    var info=new ProcessStartInfo("docker"){RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false};
    foreach(string arg in args)info.ArgumentList.Add(arg);
    using var child=Process.Start(info)??throw new InvalidOperationException("Docker CLI unavailable.");
    if(input!=null)child.StandardInput.WriteLine(input);
    child.StandardInput.Close();
    var result=child.StandardOutput.ReadToEndAsync();var error=child.StandardError.ReadToEndAsync();
    if(!child.WaitForExit(20000)){child.Kill(entireProcessTree:true);throw new InvalidOperationException("Isolated fault setup timed out.");}
    if(child.ExitCode!=0)throw new InvalidOperationException("Isolated fault setup failed.");
    return result.GetAwaiter().GetResult();
}
const string container="dnf100-stage1-mysql";
void Fault(string sql)
{
    string actual=Docker(["inspect","--format","{{index .Config.Labels \"cn100-audit\"}}",container]).Trim();
    if(actual!=marker)throw new InvalidOperationException("Owned ephemeral CI container marker mismatch.");
    Docker(["exec","-i",container,"sh","-c","MYSQL_PWD=\"$MYSQL_ROOT_PASSWORD\" exec mysql -uroot "+db.Database],sql);
}
try
{
    CharStore.InitializeMySql(cfg);var log=new FileLog(output);
    CharStore Open()=>new(cfg,log,output);
    var store=Open();Check(store.Counts()==(0,0),"zero-role synthetic database");
    Check(store.CreateAccount("auditsort_a","synthetic-material-sort")&&store.CreateAccount("auditsort_b","synthetic-material-sort-other"),"two disposable accounts");
    var a=store.CreateCharacter("auditsort_a","整理甲",0,0,1)!;
    var other=store.CreateCharacter("auditsort_b","整理乙",0,0,0)!;
    a=store.SetLevel(a.AccountId,a.Id,100)!;
    var commit=typeof(CharStore).GetMethod("CommitCharacterState",instance,null,[typeof(CharRow),typeof(string)],null)!;
    CharRow Seed(CharRow row,Action<JsonObject> edit)
    {
        var root=JsonNode.Parse(row.StateJson)!.AsObject();edit(root);
        return (CharRow?)commit.Invoke(store,[row,root.ToJsonString()])??throw new InvalidOperationException("Synthetic fixture commit rejected.");
    }
    long Cap(long template)=>Convert.ToInt64(typeof(CharStore).GetMethod("StackCapacity",stat)!.Invoke(null,[template]));
    bool Plain(long template)=>(bool)typeof(CharStore).GetMethod("PlainSortMaterial",stat)!.Invoke(null,[template])!;
    var cap=Cap(item);
    Check(Plain(item)&&cap>5&&CharStore.CategoryRange(item).Start==121,
        "fixture uses actual catalog-backed stackable ordinary material");
    // Use only an existing collection definition whose real template is
    // allowed by the production policy and whose quest is eligible for the
    // synthetic role; do not invent a quest or change its requirements.
    uint questId=0;long questItem=0;uint[] active=[];
    foreach(uint candidate in new uint[]{3346,156,159,903,906,909,912,914,917,919,922,925,928,930,933})
    {
        var quest=QuestCollectionDrops.Get(candidate);if(quest==null)continue;
        uint parent=EpicQuests.ParentOf(candidate);
        uint[] selected=parent==0?[candidate]:[parent,candidate];
        if(!QuestCatalog.EffectiveAccepted(a,selected).Contains(candidate))continue;
        var template=QuestCollectionDrops.Required(quest).Keys.FirstOrDefault(x=>x>0&&Plain(x)&&
            CharStore.CategoryRange(x).Start==121&&Cap(x)>=30);
        if(template==0)continue;
        questId=candidate;questItem=template;active=selected;break;
    }
    Check(questId!=0&&questItem>0,"real eligible collection definition includes a known plain material");
    a=store.SetAcceptedQuests(a.AccountId,a.Id,active)!;
    active=CharStore.GetAcceptedQuests(a).ToArray();
    Check(QuestCatalog.EffectiveAccepted(a,active).Contains(questId),"same synthetic role has the actual accepted material quest");
    a=Seed(a,r=>r["inventory"]=new JsonArray(new JsonArray(121,questItem,6),new JsonArray(122,questItem,24)));
    var game=new GameServer(cfg,store,log);
    var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(game)!;
    var s=new GameSession{Authed=true,Account=a.AccountId,Selected=a,Roster=store.ListCharacters(a.AccountId),
        Stream=new MemoryStream(),Phase="Town",Town=38,Area=1,GamePort=10019};
    s.AcceptedQuests.AddRange(active);online.TryAdd(a.Id,s);
    var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",instance)!;
    // Use native C19 body and compare its complete ACK to the existing encoder.
    byte[] Move(byte source,ushort slot,long id,uint count,byte destination,ushort target,long dstId=0)
    {
        var bytes=new byte[28];bytes[0]=source;
        BitConverter.GetBytes(slot).CopyTo(bytes,1);
        BitConverter.GetBytes(checked((uint)id)).CopyTo(bytes,3);
        BitConverter.GetBytes(count).CopyTo(bytes,7);
        bytes[11]=destination;BitConverter.GetBytes(target).CopyTo(bytes,12);
        BitConverter.GetBytes(checked((uint)dstId)).CopyTo(bytes,14);
        return bytes;
    }
    void Send(byte source,ushort slot,long id,uint count,byte destination,ushort target,long dstId=0,GameSession? actor=null)
    {
        actor??=s;((MemoryStream)actor.Stream!).SetLength(0);
        try{((Task)dispatch.Invoke(game,[actor.Stream,actor,"synthetic-material-move",(ushort)19,Move(source,slot,id,count,destination,target,dstId),null,null])!).GetAwaiter().GetResult();}
        catch(TargetInvocationException e)when(e.InnerException!=null){ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}
    }
    List<(byte Class,ushort Op,byte[] Body)> Frames(GameSession? actor=null)
    {
        var stream=(MemoryStream)(actor??s).Stream!;stream.Position=0;var frames=new List<(byte,ushort,byte[])>();
        while(stream.Position<stream.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
        }
        return frames;
    }
    bool Ack(byte source,ushort slot,uint count,byte destination,ushort target)=>
        Frames().Any(x=>x.Class==1&&x.Op==19&&x.Body.SequenceEqual(Packets.MoveItemspaceAck(source,slot,count,destination,target)));
    bool Rejected(GameSession? actor=null)=>Frames(actor).Any(x=>x.Class==1&&x.Op==19&&x.Body[0]==0);
    bool Notify(byte list)=>Frames().Any(x=>x.Class==0&&x.Op==13&&x.Body[0]==list);
    bool Quest561()=>Frames().Any(x=>x.Class==0&&x.Op==561&&x.Body.SequenceEqual(
        Packets.ActiveQuestList(QuestCatalog.EffectiveAccepted(s.Selected!,s.AcceptedQuests),s.Selected!)));
    (int Slot,long ItemId,long Count)[] Rows(long template,bool cargo=false)=>
        (cargo?CharStore.GetPersonalCargo(s.Selected!):CharStore.GetInventory(s.Selected!)).Where(x=>x.ItemId==template).OrderBy(x=>x.Slot).ToArray();
    long Quantity(long template,int slot,bool cargo=false)=>Rows(template,cargo).FirstOrDefault(x=>x.Slot==slot).Count;
    void Replace(Action<JsonObject> edit)
    {
        s.Selected=Seed(s.Selected!,edit);
        var normalize=typeof(CharStore).GetMethod("NormalizeAvatarOptions",BindingFlags.Public|instance);
        if(normalize!=null)s.Selected=(CharRow?)normalize.Invoke(store,[s.Selected])??s.Selected;
        s.Roster=store.ListCharacters(a.AccountId);
    }
    // Normalize before the first fingerprint, matching the established C19 prelude.
    Replace(_=>{});
    long revision=Revision();
    Send(0,121,questItem,0,0,122,questItem);
    Check(Ack(0,121,6,0,122)&&Rows(questItem).Length==1&&Quantity(questItem,122)==30&&Notify(0)&&Quest561(),
        "same bag count-zero drag moves actual source quantity and refreshes real active task");
    Check(Revision()==revision+1&&Open().FindCharacter(a.Id)!.StateJson==s.Selected!.StateJson,
        "same bag merge commits one durable change");
    string replay=Fingerprint();Send(0,121,questItem,0,0,122,questItem);
    Check(Rejected()&&Fingerprint()==replay&&!Quest561(),"stale source cannot merge or notify twice");

    Replace(r=>r["inventory"]=new JsonArray(new JsonArray(121,item,5),new JsonArray(122,item,cap-2)));
    Send(0,121,item,0,0,122,item);
    Check(Ack(0,121,2,0,122)&&Quantity(item,121)==3&&Quantity(item,122)==cap&&Rows(item).Sum(x=>x.Count)==cap+3,
        "partial count-zero drag ACKs actual two-unit transfer, conserving remainder and cap");
    Replace(r=>r["inventory"]=new JsonArray(new JsonArray(121,item,5),new JsonArray(122,item,cap)));
    Send(0,121,item,0,0,122,item);
    Check(Ack(0,121,0,0,122)&&Quantity(item,121)==cap&&Quantity(item,122)==5,
        "full target retains original legal swap, not over-cap merge");

    Replace(r=>{
        r["inventory"]=new JsonArray(new JsonArray(121,item,6),new JsonArray(122,item,24));
        r["inventory_locks"]=new JsonObject{["121"]=true};
    });
    string locked=Fingerprint();Send(0,121,item,0,0,122,item);
    Check(Rejected()&&Fingerprint()==locked&&!Quest561(),"locked main source remains unchanged");
    Replace(r=>{
        r.Remove("inventory_locks");r["unknown_slot_data"]=new JsonObject{["121"]="opaque-fixture"};
    });
    Send(0,121,item,0,0,122,item);
    Check(Ack(0,121,0,0,122)&&Rows(item).Length==2&&Quantity(item,121)==24&&Quantity(item,122)==6,
        "opaque slot metadata prevents new merge and preserves previous swap route");

    Replace(r=>{
        r.Remove("unknown_slot_data");
        r["inventory"]=new JsonArray(new JsonArray(121,item,6));
        r["personal_cargo_items"]=new JsonArray(new JsonArray(0,item,24));
    });
    revision=Revision();Send(2,0,item,20,0,122);
    Check(Ack(2,0,20,0,121)&&Quantity(item,121)==26&&Quantity(item,122)==0&&Quantity(item,0,true)==4&&
        Notify(0)&&Notify(2)&&Quest561(),"personal warehouse explicit vacant destination redirects complete amount to compatible stack");
    Check(Revision()==revision+1&&Open().FindCharacter(a.Id)!.StateJson==s.Selected!.StateJson,"one persisted personal withdrawal");
    Replace(r=>{r["inventory"]=new JsonArray(new JsonArray(121,item,cap-1));r["personal_cargo_items"]=new JsonArray(new JsonArray(0,item,4));});
    Send(2,0,item,4,0,122);
    Check(Ack(2,0,4,0,122)&&Quantity(item,121)==cap-1&&Quantity(item,122)==4&&Rows(item,true).Length==0,
        "whole transfer cannot fit; retain explicitly requested slot without multi-slot ACK");
    Replace(r=>{
        r["inventory"]=new JsonArray(new JsonArray(121,item,6));
        r["personal_cargo_items"]=new JsonArray(new JsonArray(0,item,24));
        r["durability"]=new JsonObject{["121"]=5};
    });
    Send(2,0,item,24,0,122);
    Check(Ack(2,0,24,0,122)&&Quantity(item,121)==6&&Quantity(item,122)==24,
        "metadata-bearing destination cannot be chosen for implicit redirection");
    Replace(r=>{
        r.Remove("durability");r["inventory"]=new JsonArray(new JsonArray(121,item,6));
        r["personal_cargo_items"]=new JsonArray(new JsonArray(0,item,24));
        r["inventory_locks"]=new JsonObject{["122"]=true};
    });
    string prohibited=Fingerprint();Send(2,0,item,24,0,122);
    Check(Rejected()&&Fingerprint()==prohibited&&!Quest561(),"illegal explicit destination is not rescued by redirect");

    Replace(r=>{
        r.Remove("inventory_locks");r["inventory"]=new JsonArray(new JsonArray(121,item,30));
        r.Remove("personal_cargo_items");
    });
    s.Selected=store.SetGold(a.AccountId,a.Id,1000000)!;
    s.Selected=store.CreateAccountCargo(s.Selected)!;s.Roster=store.ListCharacters(a.AccountId);
    Check(store.AccountCargoCapacity(a.AccountId)==1&&store.AccountCargoCapacity(other.AccountId)==0,
        "actual owner account warehouse created with no foreign warehouse");
    Send(0,121,item,24,12,0);
    Check(Ack(0,121,24,12,0)&&Quantity(item,121)==6&&
        store.AccountCargoSnapshot(a.AccountId)["Items"]![0]![2]!.GetValue<long>()==24,
        "ordinary owner deposit seeds true account warehouse");
    revision=Revision();Send(12,0,item,20,0,122);
    Check(Ack(12,0,20,0,121)&&Quantity(item,121)==26&&Quantity(item,122)==0&&Notify(0)&&Notify(12)&&
        store.AccountCargoSnapshot(a.AccountId)["Items"]![0]![2]!.GetValue<long>()==4,
        "shared account planner redirects whole fit and reports actual destination");
    Check(Revision()>revision&&Open().FindCharacter(a.Id)!.StateJson==s.Selected!.StateJson&&
        Open().AccountCargoSnapshot(a.AccountId)["Items"]![0]![2]!.GetValue<long>()==4,
        "real account warehouse and main bag persist together");
    var outside=new GameSession{Authed=true,Account=other.AccountId,Selected=other,Roster=store.ListCharacters(other.AccountId),
        Stream=new MemoryStream(),Phase="Town",Town=38,Area=1,GamePort=10019};
    var normalizeOther=typeof(CharStore).GetMethod("NormalizeAvatarOptions",BindingFlags.Public|instance);
    if(normalizeOther!=null)outside.Selected=(CharRow?)normalizeOther.Invoke(store,[other])??other;
    outside.Roster=store.ListCharacters(other.AccountId);
    online.TryAdd(other.Id,outside);
    string foreign=Fingerprint();Send(12,0,item,4,0,122,actor:outside);
    Check(Rejected(outside)&&Fingerprint()==foreign,"foreign owner cannot redirect another account stock");

    Replace(r=>r["inventory"]=new JsonArray(new JsonArray(121,item,6),new JsonArray(122,item,24)));
    string fault=Fingerprint();
    Fault("CREATE TRIGGER audit_move_reject BEFORE UPDATE ON cn100_characters FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='synthetic material move failure';");
    try
    {
        try{Send(0,121,item,0,0,122,item);}catch(MySqlException){}
        Check(!Ack(0,121,6,0,122)&&!Quest561()&&Quantity(item,121)==6&&Quantity(item,122)==24&&Fingerprint()==fault,
            "actual SQL rejection preserves both stacks and sends no success or task refresh");
    }
    finally{Fault("DROP TRIGGER IF EXISTS audit_move_reject;");}
    Send(0,121,item,0,0,122,item);
    Check(Ack(0,121,6,0,122)&&Quantity(item,122)==30&&Rows(item).Length==1,"same drag succeeds after synthetic fault removed");
    Check(Open().FindCharacter(other.Id)!.StateJson==outside.Selected!.StateJson&&
        !File.Exists(Path.Combine(output,"state","store.json")),"foreign role and real MySQL-only mode preserved");
    Console.WriteLine($"NATIVE_MATERIAL_MOVE_MYSQL_REGRESSION_PASS {checks} assertions");
}
finally
{
    MySqlConnection.ClearAllPools();
    Directory.Delete(output,recursive:true);
}
