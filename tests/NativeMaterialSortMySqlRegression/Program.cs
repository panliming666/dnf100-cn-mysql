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
string output=Path.Combine(Path.GetTempPath(),"cn100-material-sort-"+Guid.NewGuid().ToString("N"));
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
    // Exact native Seria gift materials, not a new classification or
    // capacity rule. Exercise the actual aggregate production predicate,
    // which includes binding, expiry, separate copies, fixed slots,
    // equipment, event and MOD exclusions.
    foreach(long template in new long[]{2680313,2680314,2680328,2680329})
    {
        bool plain=Plain(template);
        long capacity=Cap(template);
        var range=CharStore.CategoryRange(template);
        var binding=(string?)typeof(AccountCargoPolicy).GetMethod("Binding",stat,null,[typeof(long)],null)!
            .Invoke(null,[template]);
        Check(plain&&capacity==1000&&range.Start==121&&binding=="[free]",
            $"native Seria {template} plain={plain} cap={capacity} tab={range.Start} binding={binding}");
    }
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
    byte[] Sort(byte list,byte category,byte order=0)
    {
        var b=new byte[10];BitConverter.GetBytes(6u).CopyTo(b,0);
        b[4]=16;b[5]=list;b[6]=24;b[7]=category;b[8]=32;b[9]=order;return b;
    }
    void Send(byte list,byte category,byte order=0)
    {
        ((MemoryStream)s.Stream!).SetLength(0);
        try{((Task)dispatch.Invoke(game,[s.Stream,s,"synthetic-material-sort",(ushort)20,Sort(list,category,order),null,null])!).GetAwaiter().GetResult();}
        catch(TargetInvocationException e)when(e.InnerException!=null){ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}
    }
    List<(byte Class,ushort Op,byte[] Body)> Frames()
    {
        var stream=(MemoryStream)s.Stream!;stream.Position=0;var frames=new List<(byte,ushort,byte[])>();
        while(stream.Position<stream.Length)
        {
            byte[] raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
            frames.Add((raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
        }
        return frames;
    }
    bool Succeeded(List<(byte Class,ushort Op,byte[] Body)> frames)=>
        frames.Any(x=>x.Class==1&&x.Op==20&&x.Body[0]==1);
    bool Rejected(List<(byte Class,ushort Op,byte[] Body)> frames)=>
        frames.Any(x=>x.Class==1&&x.Op==20&&x.Body[0]==0);
    bool List13(List<(byte Class,ushort Op,byte[] Body)> f,byte list)=>f.Any(x=>x.Class==0&&x.Op==13&&x.Body[0]==list);
    bool Quest561(List<(byte Class,ushort Op,byte[] Body)> f)=>f.Any(x=>x.Class==0&&x.Op==561);
    (int Slot,long ItemId,long Count)[] Material(CharRow row,long template,bool cargo=false)=>
        (cargo?CharStore.GetPersonalCargo(row):CharStore.GetInventory(row)).Where(x=>x.ItemId==template).OrderBy(x=>x.Slot).ToArray();
    void Replace(Action<JsonObject> edit){s.Selected=Seed(s.Selected!,edit);s.Roster=store.ListCharacters(a.AccountId);}

    long before=Revision();long taskBefore=QuestCollectionDrops.Held(a,questItem);int gold=CharStore.GetGold(a);
    Send(0,3);var f=Frames();
    var rows=Material(s.Selected!,questItem);
    Check(Succeeded(f)&&List13(f,0)&&rows.Length==1&&rows[0].Slot==121&&rows[0].Count==30,
        "C20 ordinary material sort coalesces both old stacks to one real row");
    int bag=f.FindIndex(x=>x.Class==0&&x.Op==13&&x.Body[0]==0);
    int ack=f.FindIndex(x=>x.Class==1&&x.Op==20&&x.Body[0]==1);
    int questPacket=f.FindIndex(x=>x.Class==0&&x.Op==561);
    Check(bag>=0&&ack>bag&&questPacket>ack&&
        f[questPacket].Body.SequenceEqual(Packets.ActiveQuestList(QuestCatalog.EffectiveAccepted(s.Selected!,s.AcceptedQuests),s.Selected!)),
        "only committed merge publishes existing N13 ACK20 then genuine active quest N561");
    var reloaded=Open().FindCharacter(a.Id)!;
    Check(reloaded.StateJson==s.Selected!.StateJson&&Revision()==before+1&&QuestCollectionDrops.Held(reloaded,questItem)==taskBefore&&
        taskBefore==30&&CharStore.GetGold(reloaded)==gold&&CharStore.GetAcceptedQuests(reloaded).SequenceEqual(active),
        "one actual MySQL commit conserves quantities, wallet and current task progress");
    string settled=Fingerprint();Send(0,3);
    Check(Succeeded(Frames())&&!Quest561(Frames())&&Fingerprint()==settled,"repeat already compacted sort causes no new quest message or commit");

    // Explicit cap: fill one stack, retain the real remainder.
    Replace(r=>r["inventory"]=new JsonArray(new JsonArray(121,item,cap-2),new JsonArray(122,item,5)));
    // ApplyTicketRow reloads session acceptance from the authoritative persisted row.
    // Exercise a truly quest-free role, not just an emptied session cache.
    s.Selected=store.SetAcceptedQuests(s.Selected!.AccountId,s.Selected.Id,Array.Empty<uint>())
        ??throw new InvalidOperationException("Synthetic acceptance reset rejected.");
    s.Roster=store.ListCharacters(a.AccountId);
    s.AcceptedQuests.Clear();
    if(CharStore.GetAcceptedQuests(s.Selected).Count!=0)
        throw new InvalidOperationException("Synthetic role still has persisted active quests.");
    Send(0,3);rows=Material(s.Selected!,item);
    Check(Succeeded(Frames())&&rows.Length==2&&rows[0].Count==cap&&rows[1].Count==3&&rows.Sum(x=>x.Count)==cap+3&&
        !Quest561(Frames()),"partial merge uses real stack capacity and retains remainder without inventing quests");
    Check(Material(Open().FindCharacter(a.Id)!,item).SequenceEqual(rows),"partial real stack quantities survive MySQL reopening");

    // Already ordered locked/metadata-bearing slots must not be combined.
    Replace(r=>{
        r["inventory"]=new JsonArray(new JsonArray(121,item,6),new JsonArray(122,item,24));
        r["inventory_locks"]=new JsonObject{["121"]=true};
    });
    string locked=Fingerprint();Send(0,3);
    Check(Succeeded(Frames())&&Material(s.Selected!,item).Length==2&&Fingerprint()==locked&&!Quest561(Frames()),
        "locked stack and original positions remain independent, no hidden commit");
    Replace(r=>{
        r.Remove("inventory_locks");
        r["inventory"]=new JsonArray(new JsonArray(121,item,6),new JsonArray(122,item,24));
        r["unknown_slot_data"]=new JsonObject{["121"]="opaque-fixture"};
    });
    string unknown=Fingerprint();Send(0,3);
    Check(Succeeded(Frames())&&Material(s.Selected!,item).Length==2&&Fingerprint()==unknown,
        "unknown per-slot metadata fails closed, normal no-op sorting preserved");
    Replace(r=>{
        r.Remove("unknown_slot_data");
        r["inventory"]=new JsonArray(new JsonArray(121,item,6,"opaque-extra-cell"),new JsonArray(122,item,24));
    });
    string extra=Fingerprint();Send(0,3);
    Check(Succeeded(Frames())&&Material(s.Selected!,item).Length==2&&Fingerprint()==extra,
        "extended raw tuple cannot be treated as a plain mergeable instance");
    Replace(r=>{
        r["inventory"]=new JsonArray(new JsonArray(121,item,6),new JsonArray(122,item,24));
        r["durability"]=new JsonObject{["121"]=5};
    });
    string meta=Fingerprint();Send(0,3);
    Check(Succeeded(Frames())&&Material(s.Selected!,item).Length==2&&Fingerprint()==meta,
        "known slot metadata prohibits implicit instance loss");

    Replace(r=>{
        r.Remove("durability");r["inventory"]=new JsonArray();
        r["personal_cargo_items"]=new JsonArray(new JsonArray(0,item,6),new JsonArray(1,item,24));
    });
    long cargoRevision=Revision();Send(2,3);rows=Material(s.Selected!,item,true);
    Check(Succeeded(Frames())&&List13(Frames(),2)&&rows.Length==1&&rows[0].Count==30&&rows[0].Slot==0,
        "existing C20 list2 personal warehouse sort coalesces safe material");
    Check(Revision()==cargoRevision+1&&Material(Open().FindCharacter(a.Id)!,item,true).SequenceEqual(rows)&&
        Material(s.Selected!,item).Length==0&&!Quest561(Frames()),"warehouse merge is one commit and cannot affect bag task count");
    Replace(r=>{
        r["personal_cargo_items"]=new JsonArray(new JsonArray(0,item,6),new JsonArray(1,item,24),
            new JsonArray(2,101011020,1),new JsonArray(3,101011020,1));
        r["inventory_locks"]=new JsonObject{["131072"]=true};
        r["equipment_craft"]=new JsonObject{["131074"]=JsonSerializer.SerializeToNode(new CharStore.CraftState(101011020,Upgrade:9))};
    });
    string cargoProtected=Fingerprint();Send(2,3);
    Check(Succeeded(Frames())&&Material(s.Selected!,item,true).Length==2&&Material(s.Selected!,101011020,true).Length==2&&
        Fingerprint()==cargoProtected,"personal locked stack and independently crafted equipment remain exact original instances");
    Send(12,3);
    Check(Rejected(Frames())&&!Quest561(Frames())&&Fingerprint()==cargoProtected,"unknown account warehouse sort route is not added");

    Replace(r=>{
        r.Remove("inventory_locks");r.Remove("equipment_craft");r.Remove("personal_cargo_items");
        r["inventory"]=new JsonArray(new JsonArray(121,questItem,6),new JsonArray(122,questItem,24));
    });
    s.Selected=store.SetAcceptedQuests(s.Selected!.AccountId,s.Selected.Id,active)!;
    s.Roster=store.ListCharacters(a.AccountId);
    s.AcceptedQuests.Clear();
    s.AcceptedQuests.AddRange(CharStore.GetAcceptedQuests(s.Selected));
    if(!CharStore.GetAcceptedQuests(Open().FindCharacter(a.Id)!).SequenceEqual(active))throw new InvalidOperationException("fixture accepted quests were not persisted");
    string fault=Fingerprint();
    Fault("CREATE TRIGGER audit_sort_reject BEFORE UPDATE ON cn100_characters FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='synthetic inventory sort failure';");
    try
    {
        // Existing storage may reject as null or throw. Never accept a success
        // frame or changed authoritative row after actual SQL rejection.
        try{Send(0,3);}catch(MySqlException){}
        Check(!Succeeded(Frames())&&!Quest561(Frames())&&Material(s.Selected!,questItem).Length==2&&Fingerprint()==fault,
            "real MySQL write failure leaves old stacks, receipt, versions and notices unchanged");
    }
    finally{Fault("DROP TRIGGER IF EXISTS audit_sort_reject;");}
    long retry=Revision();Send(0,3);
    Check(Succeeded(Frames())&&Quest561(Frames())&&Material(s.Selected!,questItem).Single().Count==30&&
        Revision()==retry+1,"correct unchanged sort commits once after fault removed");
    var final=Open();
    Check(final.FindCharacter(other.Id)!.StateJson==other.StateJson&&final.FindCharacter(a.Id)!.StateJson==s.Selected!.StateJson&&
        !File.Exists(Path.Combine(output,"state","store.json")),"other account unaffected, real state durable with no local fallback");
    Console.WriteLine($"NATIVE_MATERIAL_SORT_MYSQL_REGRESSION_PASS {checks} assertions");
}
finally
{
    MySqlConnection.ClearAllPools();
    Directory.Delete(output,recursive:true);
}
