using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using P=FreshRoot.GiteeLoginGiftPlanner;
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
string output=Path.Combine(Path.GetTempPath(),"cn100-login-gift-"+Guid.NewGuid().ToString("N"));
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
    var store=Open();
    Check(store.Counts()==(0,0),"empty isolated native database");
    Check(store.CreateAccount("gift_a","synthetic-gift-secret")&&store.CreateAccount("gift_b","synthetic-gift-other"),"two synthetic accounts");
    var a=store.CreateCharacter("gift_a","赠礼甲",0,0,0)!;
    var sibling=store.CreateCharacter("gift_a","赠礼乙",0,1,0)!;
    var foreign=store.CreateCharacter("gift_b","赠礼丙",0,0,0)!;
    var start=DateTimeOffset.FromUnixTimeSeconds(CharStore.GetCreated(a)-60);
    var now=DateTimeOffset.UtcNow;
    GameServer NewGame(CharStore st)=>new(cfg,st,log);
    GameSession Session(GameServer g,CharStore st,CharRow role,string phase="Town",string? account=null)
    {
        var session=new GameSession{Authed=true,Account=account??role.AccountId,Selected=role,Roster=st.ListCharacters(role.AccountId),
            Stream=new MemoryStream(),Phase=phase,Town=38,Area=1,GamePort=10019};
        var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(g)!;
        online.TryAdd(role.Id,session);return session;
    }
    var game=NewGame(store);var s=Session(game,store,a);var peer=Session(game,store,sibling);var outsider=Session(game,store,foreign);
    var read=typeof(GameServer).GetMethod("ReadGiteeLoginGiftLedger",instance)!;
    var save=typeof(GameServer).GetMethod("SaveGiteeLoginGiftCampaignAsync",instance)!;
    var reserve=typeof(GameServer).GetMethod("ReserveGiteeLoginGiftAsync",instance)!;
    var commit=typeof(GameServer).GetMethod("CommitGiteeLoginGiftAsync",instance)!;
    JsonElement Read(GameServer g)=>(JsonElement)read.Invoke(g,null)!;
    Task<JsonElement> Invoke(GameServer g,MethodInfo method,params object?[] args)
    {
        try{return (Task<JsonElement>)method.Invoke(g,args)!;}
        catch(TargetInvocationException e)when(e.InnerException!=null){ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}
    }
    long LedgerRevision(GameServer g)=>Read(g).GetProperty("Revision").GetInt64();
    Task<JsonElement> Save(GameServer g,P.Activity activity,bool confirm=false,long? revision=null)=>
        Invoke(g,save,revision??LedgerRevision(g),activity,confirm);
    Task<JsonElement> Reserve(GameServer g,GameSession recipient,long id)=>Invoke(g,reserve,recipient,id,now);
    Task<JsonElement> Deliver(GameServer g,GameSession recipient,long id)=>Invoke(g,commit,recipient,id,now);
    static string Status(JsonElement value)=>value.GetProperty("status").GetString()!;
    async Task<bool> Reject(Func<Task<JsonElement>> action)
    {
        try{await action();return false;}catch(InvalidDataException){return true;}catch(IOException){return true;}
    }
    JsonObject? Mailbox()
    {
        using var sql=new MySqlConnection(connection);sql.Open();
        using var cmd=new MySqlCommand("SELECT payload FROM cn100_documents WHERE document_key='auction-mailbox'",sql);
        return cmd.ExecuteScalar() is string json?JsonNode.Parse(json)!.AsObject():null;
    }
    int MailCount()=>Mailbox()?["Mails"]?.AsArray().Count??0;
    JsonObject Mail(ulong id)=>Mailbox()!["Mails"]!.AsArray().Select(n=>n!.AsObject()).Single(m=>m["Id"]!.GetValue<ulong>()==id);
    JsonElement[] Receipts(GameServer g)=>Read(g).GetProperty("Reservations").EnumerateArray().ToArray();
    JsonElement Campaign(GameServer g,long id)=>Read(g).GetProperty("Campaigns").EnumerateArray().Single(c=>c.GetProperty("Id").GetInt64()==id);
    var nativeCap=typeof(CharStore).GetMethod("LoginGiftNativeStackCapacity",stat)!;
    var chunk=typeof(CharStore).GetMethod("GmMailChunk",stat)!;
    long stack=Convert.ToInt64(nativeCap.Invoke(null,[item]));
    long mailChunk=Convert.ToInt64(chunk.Invoke(null,[a,item]));
    long part=Math.Min(stack,mailChunk);
    Console.WriteLine($"Fixture ordinary material stack={stack} mailChunk={mailChunk} part={part}");
    Check(part>0&&part<=int.MaxValue,"actual eligible material has valid native stack and mail capacity");
    // Some known ordinary templates have int.MaxValue capacity. No legal
    // single scalar attachment can exceed that bound; in that case exercise
    // multiple independently supplied small attachments instead.
    P.Attachment[] nativeItems=part<=int.MaxValue-3?[new(item,part+3)]:[new(item,7),new(item,3)];
    long count=nativeItems.Sum(x=>x.Count);
    var original=new P.Gift(true,"原始活动邮件","冻结的合成正文",123,nativeItems);
    var oldGift=new P.Gift(true,"老角色邮件","合成老角色正文",0,[]);
    var draft=new P.Activity(0,"合成赠送",false,start,null,P.Scope.PerAccount,original,oldGift);
    string empty=Fingerprint();
    Check(Read(game).GetProperty("Campaigns").GetArrayLength()==0&&Mailbox()==null&&Fingerprint()==empty,
        "missing campaign ledger reads default disabled without creating mailbox data");
    Check(Status(await Reserve(game,s,999))=="Disabled"&&Mailbox()==null&&Fingerprint()==empty,
        "default world explicit evaluation never writes or sends mail");
    var heartbeat=typeof(GameServer).GetMethod("MaybeGiteeLoginGiftAfterHeartbeatAsync",instance)!;
    Task Pulse(GameServer g,GameSession recipient)=>(Task)heartbeat.Invoke(g,[recipient])!;
    var auctionGate=(SemaphoreSlim)typeof(GameServer).GetField("_auctionLock",instance)!.GetValue(game)!;
    // With the default empty hint an otherwise ready heartbeat cannot
    // wait on the already-held native mailbox lock or create a record.
    s.BackpackInitSent=true;
    await auctionGate.WaitAsync();
    try{await Pulse(game,s).WaitAsync(TimeSpan.FromSeconds(1));}
    finally{auctionGate.Release();}
    Check(Fingerprint()==empty&&Mailbox()==null&&s.Stream!.Length==0,
        "default ready heartbeat adds no mailbox lock, read/write mutation or alarm");
    s.BackpackInitSent=false;
    Check(await Reject(()=>Save(game,draft with{Enabled=true},true))&&Fingerprint()==empty,
        "cannot create enabled campaign directly");
    var saved=await Save(game,draft);
    long id=saved.GetProperty("Campaigns")[0].GetProperty("Id").GetInt64();
    var stored=draft with{Id=id};
    Check(id==1&&LedgerRevision(game)==1&&!Campaign(game,id).GetProperty("Enabled").GetBoolean()&&MailCount()==0,"new configuration durably starts disabled");
    Check(Receipts(game).Length==0,"config alone creates no reservation");
    string disabled=Fingerprint();
    Check(await Reject(()=>Save(game,stored with{Enabled=true}))&&Fingerprint()==disabled,"explicit confirmation required to enable existing draft");
    await Save(game,stored with{Enabled=true},true);
    Check(Campaign(game,id).GetProperty("Enabled").GetBoolean()&&LedgerRevision(game)==2&&MailCount()==0,"explicit enable persisted no automatic gift");
    string enabled=Fingerprint();
    Check(await Reject(()=>Save(game,stored with{Enabled=true,Name="过期版本"},revision:1))&&Fingerprint()==enabled,
        "stale configuration revision rejected without write");
    var bad=await Save(game,draft with{Name="未验证装备",NewCharacterGift=original with{Attachments=[new(101011020,1)]}});
    long badId=bad.GetProperty("Campaigns").EnumerateArray().Max(c=>c.GetProperty("Id").GetInt64());
    string badBefore=Fingerprint();
    Check(await Reject(()=>Save(game,draft with{Id=badId,Name="未验证装备",Enabled=true,NewCharacterGift=original with{Attachments=[new(101011020,1)]}},true))&&Fingerprint()==badBefore,
        "unsupported equipment draft cannot become active");
    Check(await Reject(()=>Save(game,draft with{Id=badId,Enabled=true,NewCharacterGift=original with{Attachments=Enumerable.Repeat(new P.Attachment(item,1),31).ToArray()}},true))&&Fingerprint()==badBefore,
        "actual split attachment limit rejects over thirty rows");
    Check(await Reject(()=>Save(game,draft with{Id=badId,Enabled=true,NewCharacterGift=original with{Body=new string('文',300)}},true))&&Fingerprint()==badBefore,
        "current native mailbox body byte limit rejects truncation");
    // Warm an independent writer before a real reservation updates mailbox CAS.
    var staleStore=Open();var staleGame=NewGame(staleStore);var staleSession=Session(staleGame,staleStore,staleStore.FindCharacter(a.Id)!);
    Check(Status(await Reserve(staleGame,staleSession,999))=="Disabled","second store loads independent prior document CAS revision");
    s.Phase="Dungeon";string phaseBefore=Fingerprint();
    Check(await Reject(()=>Reserve(game,s,id))&&Fingerprint()==phaseBefore,"non-Town cannot reserve");s.Phase="Town";
    outsider.Account=a.AccountId;
    Check(await Reject(()=>Reserve(game,outsider,id))&&Fingerprint()==phaseBefore,"mismatched session owner cannot reserve");outsider.Account=foreign.AccountId;
    string reserveFault=Fingerprint();
    Fault("CREATE TRIGGER audit_gift_reject BEFORE UPDATE ON cn100_documents FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='synthetic gift reserve rejection';");
    try{Check(await Reject(()=>Reserve(game,s,id))&&Fingerprint()==reserveFault&&Receipts(game).Length==0&&MailCount()==0,
        "actual SQL failure during reservation leaves mailbox and claim unchanged");}
    finally{Fault("DROP TRIGGER IF EXISTS audit_gift_reject;");}
    var pending=await Reserve(game,s,id);
    Check(Status(pending)=="Pending"&&Receipts(game).Length==1&&MailCount()==0,"real reservation commits pending only");
    var held=Receipts(game).Single();Check(held.GetProperty("FrozenPlan").GetProperty("CharacterId").GetInt32()==a.Id&&held.GetProperty("Receipt").GetProperty("RecipientCharacterId").GetInt32()==a.Id,"durable reserved recipient is exact synthetic owner");
    string heldBefore=Fingerprint();
    Check(Status(await Reserve(game,peer,id))=="PendingOtherRecipient"&&Fingerprint()==heldBefore,"same account sibling cannot steal pending recipient");
    Check(Status(await Reserve(game,s,id))=="ResumePendingForFurtherValidation"&&Fingerprint()==heldBefore,"same owner pending recheck is read-only");
    Check(await Reject(()=>Reserve(staleGame,staleSession,id))&&Fingerprint()==heldBefore,
        "stale independently loaded mailbox CAS cannot duplicate reservation");
    Check(Receipts(staleGame).Length==1&&await Reject(()=>Reserve(staleGame,staleSession,id))&&Fingerprint()==heldBefore,
        "read-only ledger peek does not hand stale writer a newer mailbox CAS revision");
    // Updating content does not rewrite pending plan; scope change refused.
    var changed=stored with{Enabled=true,NewCharacterGift=original with{Title="修改后内容",Body="修改后正文",Gold=777,Attachments=[]}};
    await Save(game,changed);
    Check(Receipts(game).Single().GetProperty("FrozenPlan").GetProperty("Gift").GetProperty("Title").GetString()==original.Title,
        "pending reservation retains exact frozen original content despite config change");
    string scopeBefore=Fingerprint();
    Check(await Reject(()=>Save(game,changed with{ClaimScope=P.Scope.PerCharacter}))&&Fingerprint()==scopeBefore,
        "existing account claim blocks scope migration");
    Check(Status(await Deliver(game,peer,id))=="PendingOtherRecipient"&&MailCount()==0&&Fingerprint()==scopeBefore,
        "different sibling cannot complete original reservation");
    string deliveryFault=Fingerprint();long worldBefore=Revision();string roleBefore=store.FindCharacter(a.Id)!.StateJson;
    Fault("CREATE TRIGGER audit_gift_reject BEFORE UPDATE ON cn100_documents FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='synthetic gift mail rejection';");
    try{Check(await Reject(()=>Deliver(game,s,id))&&Fingerprint()==deliveryFault&&MailCount()==0&&
        Receipts(game).Single().GetProperty("Receipt").GetProperty("State").GetInt32()==(int)P.ReceiptState.Pending,
        "actual SQL delivery rejection preserves pending, no visible letter, no durable mutation");}
    finally{Fault("DROP TRIGGER IF EXISTS audit_gift_reject;");}
    var delivered=await Deliver(game,s,id);ulong mailId=ulong.Parse(delivered.GetProperty("mailId").GetString()!,CultureInfo.InvariantCulture);
    var mail=Mail(mailId);var receipt=Receipts(game).Single();
    Check(Status(delivered)=="Delivered"&&MailCount()==1&&receipt.GetProperty("Receipt").GetProperty("State").GetInt32()==(int)P.ReceiptState.Delivered&&
        receipt.GetProperty("MailId").GetUInt64()==mailId,"one mailbox CAS persisted actual letter with matching delivered receipt");
    Check(mail["ToCharId"]!.GetValue<int>()==a.Id&&mail["ToAccount"]!.GetValue<string>()==a.AccountId&&mail["Title"]!.GetValue<string>()==original.Title&&
        mail["Body"]!.GetValue<string>()==original.Body&&mail["Gold"]!.GetValue<long>()==123,"actual mail uses frozen exact recipient, text and gold");
    var attachments=mail["Items"]!.AsArray();
    Check(attachments.Count>=1&&attachments.Count<=30&&attachments.All(i=>i!["ItemId"]!.GetValue<long>()==item&&i["Count"]!.GetValue<long>()<=part)&&
        attachments.Sum(i=>i!["Count"]!.GetValue<long>())==count,"confirmed native material attachment cap and exact total preserved");
    Check(Revision()==worldBefore&&store.FindCharacter(a.Id)!.StateJson==roleBefore,
        "delivery queues mail only, does not credit real character inventory or wallet directly");
    string deliveredBefore=Fingerprint();
    Check(Status(await Reserve(game,s,id))=="AlreadyReceived"&&Status(await Deliver(game,s,id))=="AlreadyReceived"&&
        Status(await Reserve(game,peer,id))=="AlreadyReceived"&&Fingerprint()==deliveredBefore,"receipt survives same account replay without writes");
    // Synthetic-only change emulates an archived/removed letter. Preserve
    // ledger and advance real document CAS exactly as another process would.
    using(var sql=new MySqlConnection(connection))
    {
        sql.Open();using var cmd=new MySqlCommand("UPDATE cn100_documents SET payload=JSON_REMOVE(payload,'$.Mails[0]'),revision=revision+1 WHERE document_key='auction-mailbox'",sql);
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException("Synthetic letter archival fixture failed.");
    }
    var reopened=Open();var renewed=NewGame(reopened);var current=Session(renewed,reopened,reopened.FindCharacter(a.Id)!);
    string archived=Fingerprint();
    Check(MailCount()==0&&Receipts(renewed).Single().GetProperty("MailId").GetUInt64()==mailId&&
        Status(await Reserve(renewed,current,id))=="AlreadyReceived"&&Fingerprint()==archived,
        "same durable receipt prevents reissue after synthetic archived letter and real storage reopen");
    // Independent campaigns: text and gold-only known existing native forms.
    async Task<long> Activate(string name,P.Gift gift)
    {
        var template=new P.Activity(0,name,false,start,null,P.Scope.PerCharacter,gift,oldGift);
        var v=await Save(renewed,template);long n=v.GetProperty("Campaigns").EnumerateArray().Max(c=>c.GetProperty("Id").GetInt64());
        await Save(renewed,template with{Id=n,Enabled=true},true);
        return n;
    }
    long textId=await Activate("文字邮件",new(true,"文字","仅合成文字",0,[]));
    Check(Status(await Reserve(renewed,current,textId))=="Pending","text-only scope reserves normally");
    ulong tid=ulong.Parse((await Deliver(renewed,current,textId)).GetProperty("mailId").GetString()!,CultureInfo.InvariantCulture);
    Check(Mail(tid)["Items"]!.AsArray().Count==0&&Mail(tid)["Gold"]!.GetValue<long>()==0,"native text-only queued without invented attachments");
    long goldId=await Activate("金币邮件",new(true,"金币","仅合成金币",50,[]));
    Check(Status(await Reserve(renewed,current,goldId))=="Pending","gold-only scope reserves normally");
    ulong gid=ulong.Parse((await Deliver(renewed,current,goldId)).GetProperty("mailId").GetString()!,CultureInfo.InvariantCulture);
    Check(Mail(gid)["Items"]!.AsArray().Count==0&&Mail(gid)["Gold"]!.GetValue<long>()==50,"native gold-only queued without invented attachments");
    Check(reopened.FindCharacter(foreign.Id)!.StateJson==foreign.StateJson&&reopened.FindCharacter(a.Id)!.StateJson==roleBefore&&
        !File.Exists(Path.Combine(output,"state","store.json")),"unrelated account and player assets unchanged; database only");
    // Gift-specific world guard must detect other-process world mutation
    // even when the mailbox document revision is completely unchanged.
    long DocRevision()
    {
        using var sql=new MySqlConnection(connection);sql.Open();
        using var cmd=new MySqlCommand("SELECT revision FROM cn100_documents WHERE document_key='auction-mailbox'",sql);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
    async Task<long> ActivateOn(GameServer g,string name)
    {
        var template=new P.Activity(0,name,false,start,null,P.Scope.PerCharacter,new(true,"守卫","合成文字",0,[]),oldGift);
        var view=await Save(g,template);
        long n=view.GetProperty("Campaigns").EnumerateArray().Max(c=>c.GetProperty("Id").GetInt64());
        await Save(g,template with{Id=n,Enabled=true},true);return n;
    }
    long guardId=await ActivateOn(renewed,"世界版本守卫");
    var worldStaleStore=Open();var worldStale=NewGame(worldStaleStore);
    var worldStaleSession=Session(worldStale,worldStaleStore,worldStaleStore.FindCharacter(a.Id)!);
    Check(Status(await Reserve(worldStale,worldStaleSession,999999))=="Disabled","independent world-stale writer warmed prior mailbox CAS");
    long unchangedDoc=DocRevision(),priorWorld=Revision();
    var changer=Open();Check(changer.SetGold(foreign.AccountId,foreign.Id,55)!=null&&Revision()>priorWorld&&DocRevision()==unchangedDoc,
        "another live store changed only authoritative world revision");
    string afterWorldChange=Fingerprint();
    Check(await Reject(()=>Reserve(worldStale,worldStaleSession,guardId))&&Fingerprint()==afterWorldChange,
        "old world snapshot rejected even with unchanged mailbox revision");
    var freshWorldStore=Open();var freshWorldGame=NewGame(freshWorldStore);var freshWorldSession=Session(freshWorldGame,freshWorldStore,freshWorldStore.FindCharacter(a.Id)!);
    Check(Status(await Reserve(freshWorldGame,freshWorldSession,guardId))=="Pending","fresh authoritative roster can reserve original campaign");
    unchangedDoc=DocRevision();priorWorld=Revision();
    var anotherChanger=Open();Check(anotherChanger.SetGold(foreign.AccountId,foreign.Id,66)!=null&&Revision()>priorWorld&&DocRevision()==unchangedDoc,
        "independent world update after reservation leaves business document revision unchanged");
    string staleCommit=Fingerprint();
    Check(await Reject(()=>Deliver(freshWorldGame,freshWorldSession,guardId))&&Fingerprint()==staleCommit&&
        Receipts(freshWorldGame).Any(r=>r.GetProperty("Receipt").GetProperty("Key").GetProperty("CampaignId").GetInt64()==guardId&&
        r.GetProperty("Receipt").GetProperty("State").GetInt32()==(int)P.ReceiptState.Pending),
        "old world cannot commit pending mail; durable reservation remains untouched");
    var freshCommitStore=Open();var freshCommitGame=NewGame(freshCommitStore);var freshCommitSession=Session(freshCommitGame,freshCommitStore,freshCommitStore.FindCharacter(a.Id)!);
    Check(Status(await Deliver(freshCommitGame,freshCommitSession,guardId))=="Delivered","fresh world retries same pending grant exactly once");

    // Guard mail ID reuse even after all original letters were archived.
    long collisionId=await ActivateOn(freshCommitGame,"历史邮件编号守卫");
    Check(Status(await Reserve(freshCommitGame,freshCommitSession,collisionId))=="Pending","new campaign has valid pending plan before simulated stale id");
    void RewriteMailbox(string sqlText,params (string Name,object Value)[] parameters)
    {
        using var sql=new MySqlConnection(connection);sql.Open();using var cmd=new MySqlCommand(sqlText,sql);
        foreach(var (name,value) in parameters)cmd.Parameters.AddWithValue(name,value);
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException("Synthetic mailbox fixture rejected.");
    }
    RewriteMailbox("UPDATE cn100_documents SET payload=JSON_SET(payload,'$.Mails',JSON_ARRAY(),'$.NextId',@id),revision=revision+1 WHERE document_key='auction-mailbox'",("@id",mailId));
    var collidedStore=Open();var collidedGame=NewGame(collidedStore);var collidedSession=Session(collidedGame,collidedStore,collidedStore.FindCharacter(a.Id)!);
    string collided=Fingerprint();
    Check(MailCount()==0&&await Reject(()=>Deliver(collidedGame,collidedSession,collisionId))&&Fingerprint()==collided,
        "archived delivered receipt ID blocks reused NextId despite empty live mailbox");
    RewriteMailbox("UPDATE cn100_documents SET payload=JSON_SET(payload,'$.NextId',1000000),revision=revision+1 WHERE document_key='auction-mailbox'");
    var cleanStore=Open();var cleanGame=NewGame(cleanStore);var cleanSession=Session(cleanGame,cleanStore,cleanStore.FindCharacter(a.Id)!);
    Check(Status(await Deliver(cleanGame,cleanSession,collisionId))=="Delivered","valid unique mail id completes same frozen reservation");


    // Stage3: only a trusted explicit enable and ready heartbeat may deliver.
    // Isolate this scenario from previously verified enabled Stage2 campaigns.
    foreach(var c in Read(cleanGame).GetProperty("Campaigns").EnumerateArray().ToArray())
    {
        var configured=c.Deserialize<P.Activity>()!;
        if(configured.Enabled)await Save(cleanGame,configured with{Enabled=false});
    }
    async Task<long> AutoCampaign(GameServer g,string name,DateTimeOffset from,DateTimeOffset? until)
    {
        var template=new P.Activity(0,name,false,from,until,P.Scope.PerAccount,
            new(true,"合成登录赠送","测试文字",0,[]),new(true,"合成旧角色赠送","测试文字",0,[]));
        var view=await Save(g,template);
        long n=view.GetProperty("Campaigns").EnumerateArray().Max(c=>c.GetProperty("Id").GetInt64());
        await Save(g,template with{Id=n,Enabled=true},true);return n;
    }
    long automaticId=await AutoCampaign(cleanGame,"已确认合成自动活动",start,null);
    long futureId=await AutoCampaign(cleanGame,"未来活动",DateTimeOffset.UtcNow.AddDays(1),null);
    long expiredId=await AutoCampaign(cleanGame,"过期活动",start,DateTimeOffset.UtcNow.AddSeconds(-1));
    // Same production ready helper invoked by case1715 after entry sync;
    // actual protocol client remains a separate acceptance item.
    var ready=cleanSession;
    string staged=Fingerprint();long beforeAlarm=ready.Stream!.Length;
    await Pulse(cleanGame,ready);
    Check(Fingerprint()==staged&&ready.Stream.Length==beforeAlarm,
        "no automatic delivery before ordinary backpack initialization");
    ready.BackpackInitSent=true;ready.EntryQuestSyncPending=true;
    await Pulse(cleanGame,ready);
    ready.EntryQuestSyncPending=false;ready.TownAvatarRefreshPending=true;
    await Pulse(cleanGame,ready);
    ready.TownAvatarRefreshPending=false;ready.NeedTownAvatarResend=true;
    await Pulse(cleanGame,ready);
    ready.NeedTownAvatarResend=false;ready.ChannelEntryAreaPending=true;
    await Pulse(cleanGame,ready);
    ready.ChannelEntryAreaPending=false;ready.Phase="Dungeon";
    await Pulse(cleanGame,ready);
    ready.Phase="Town";ready.SpecialRunKind=8;
    await Pulse(cleanGame,ready);ready.SpecialRunKind=0;
    Check(Fingerprint()==staged&&ready.Stream.Length==beforeAlarm,
        "entry quest, avatar, reconnect, dungeon and special run readiness all fail closed");
    var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",instance)!.GetValue(cleanGame)!;
    var replacement=Session(cleanGame,cleanStore,cleanStore.FindCharacter(a.Id)!);
    replacement.BackpackInitSent=true;online[a.Id]=replacement;
    await Pulse(cleanGame,ready);
    Check(Fingerprint()==staged&&ready.Stream.Length==beforeAlarm,
        "replaced otherwise-ready socket cannot reserve or deliver");
    bool ReceiptFor(GameServer g,long campaign,int who)=>Receipts(g).Any(r=>
        r.GetProperty("Receipt").GetProperty("Key").GetProperty("CampaignId").GetInt64()==campaign&&
        r.GetProperty("Receipt").GetProperty("RecipientCharacterId").GetInt32()==who&&
        r.GetProperty("Receipt").GetProperty("State").GetInt32()==(int)P.ReceiptState.Delivered);
    int beforeAuto=MailCount();long beforeAutoWorld=Revision();long newAlarm=replacement.Stream!.Length;
    Fault("CREATE TRIGGER audit_gift_heartbeat_reject BEFORE UPDATE ON cn100_documents FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='synthetic heartbeat gift rejection';");
    try
    {
        await Pulse(cleanGame,replacement);
        Check(Fingerprint()==staged&&MailCount()==beforeAuto&&replacement.Stream.Length==newAlarm,
            "automatic reservation SQL refusal creates no receipt, letter or notification");
    }
    finally{Fault("DROP TRIGGER IF EXISTS audit_gift_heartbeat_reject;");}
    // Retry is only offered after the real monotonic two-second throttle.
    await Task.Delay(2100);
    await Task.WhenAll(Pulse(cleanGame,replacement),Pulse(cleanGame,replacement));
    Check(MailCount()==beforeAuto+1&&ReceiptFor(cleanGame,automaticId,a.Id)&&
        !ReceiptFor(cleanGame,futureId,a.Id)&&!ReceiptFor(cleanGame,expiredId,a.Id)&&Revision()==beforeAutoWorld,
        "true native MySQL readiness delivers one active campaign only, not future or expired");
    Check(replacement.Stream.Length>newAlarm&&ready.Stream.Length==beforeAlarm,
        "confirmed persisted automatic mail publishes existing alarm to current session only");
    string autoDone=Fingerprint();long deliveredAlarm=replacement.Stream.Length;
    await Pulse(cleanGame,replacement);
    Check(Fingerprint()==autoDone&&replacement.Stream.Length==deliveredAlarm,
        "rapid repeat heartbeat adds neither duplicate mailbox transaction nor second alert");
    var siblingReady=Session(cleanGame,cleanStore,cleanStore.FindCharacter(sibling.Id)!);
    siblingReady.BackpackInitSent=true;
    await Pulse(cleanGame,siblingReady);
    Check(Fingerprint()==autoDone&&!ReceiptFor(cleanGame,automaticId,sibling.Id),
        "same-account sibling cannot receive an already-delivered account campaign");
    // New server instance loads its hint as part of the existing select
    // mailbox read. Role selection itself never delivers anything.
    var coldStore=Open();var coldGame=NewGame(coldStore);
    var coldSession=Session(coldGame,coldStore,coldStore.FindCharacter(foreign.Id)!);
    coldSession.BackpackInitSent=true;
    await Pulse(coldGame,coldSession);
    Check(Fingerprint()==autoDone,"cold uninitialized automation never opens an extra native document");
    var selectAlarm=typeof(GameServer).GetMethod("SelectMailboxAlarmAsync",instance)!;
    await (Task)selectAlarm.Invoke(coldGame,[coldSession.Stream!,coldSession])!;
    Check(MailCount()==beforeAuto+1&&!ReceiptFor(coldGame,automaticId,foreign.Id),
        "existing mailbox selection initializes hint but does not deliver");
    long coldAlarm=coldSession.Stream!.Length;
    await Pulse(coldGame,coldSession);
    Check(MailCount()==beforeAuto+2&&ReceiptFor(coldGame,automaticId,foreign.Id)&&coldSession.Stream.Length>coldAlarm,
        "cold-reopened other authorized account receives once after ready heartbeat");
    var reopenedAuto=NewGame(Open());string reopenedAutoFingerprint=Fingerprint();
    Check(ReceiptFor(reopenedAuto,automaticId,a.Id)&&ReceiptFor(reopenedAuto,automaticId,foreign.Id)&&
        Fingerprint()==reopenedAutoFingerprint,"both automatic receipts survive independent database reopen");
    int mailWithAuto=MailCount();
    Check(mailWithAuto==3,"one existing letter plus exactly two automatic account letters");


    // Stage4: actual HTTPS host on an ephemeral IPv4 loopback port with a
    // generated certificate pinned by exact SHA256 and an isolated fixture
    // operator. No deployed gateway, live users, or external connections.
    using var key=RSA.Create(2048);
    var certificateRequest=new CertificateRequest("CN=cn100-audit-loopback",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
    using var certificate=certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddHours(1));
    string certFile=Path.Combine(output,"audit-cert.pem"),keyFile=Path.Combine(output,"audit-key.pem"),credentialFile=Path.Combine(output,"audit-gm.json");
    File.WriteAllText(certFile,certificate.ExportCertificatePem());
    File.WriteAllText(keyFile,key.ExportPkcs8PrivateKeyPem());
    const string gmUser="syntheticgm",gmPassword="synthetic-https-only-password";
    File.WriteAllText(credentialFile,JsonSerializer.Serialize(new{username=gmUser,passwordHash=CharStore.HashPassword(gmPassword)}));
    string pin=certificate.GetCertHashString(HashAlgorithmName.SHA256);
    var webType=typeof(GameServer).Assembly.GetType("FreshRoot.RemoteGmWebHost")!;
    var runWeb=webType.GetMethod("RunAsync",instance)!;
    bool Okay(JsonElement response)=>response.GetProperty("ok").GetBoolean();
    static JsonElement Empty()=>JsonSerializer.SerializeToElement(new{});
    async Task<(int Status,JsonElement Body)> Post(HttpClient client,string path,string json,string? csrf=null,string? origin=null)
    {
        using var request=new HttpRequestMessage(HttpMethod.Post,path)
        {
            Version=HttpVersion.Version11,VersionPolicy=HttpVersionPolicy.RequestVersionExact,
            Content=new StringContent(json,Encoding.UTF8,"application/json")
        };
        request.Headers.TryAddWithoutValidation("Origin",origin??client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        if(csrf!=null)request.Headers.TryAddWithoutValidation("X-CSRF-Token",csrf);
        using var response=await client.SendAsync(request);
        using var parsed=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return ((int)response.StatusCode,parsed.RootElement.Clone());
    }
    async Task<string> WebLogin(HttpClient client,bool giftEnabled)
    {
        using(var anonymous=await client.GetAsync("api/session"))
        using(var anonBody=JsonDocument.Parse(await anonymous.Content.ReadAsStringAsync()))
            Check((int)anonymous.StatusCode==401&&!anonBody.RootElement.TryGetProperty("giftCampaignsEnabled",out _),
                "unauthenticated real HTTPS session reveals no gift capability");
        var reply=await Post(client,"api/session",JsonSerializer.Serialize(new{username=gmUser,password=gmPassword}));
        Check(reply.Status==200&&Okay(reply.Body),"actual loopback synthetic GM HTTPS login succeeds");
        Check(reply.Body.GetProperty("giftCampaignsEnabled").GetBoolean()==giftEnabled,
            "authenticated login returns exact server host-only gift capability");
        string csrf=reply.Body.GetProperty("csrf").GetString()!;
        using(var authenticated=await client.GetAsync("api/session"))
        using(var authBody=JsonDocument.Parse(await authenticated.Content.ReadAsStringAsync()))
            Check((int)authenticated.StatusCode==200&&Okay(authBody.RootElement)&&
                authBody.RootElement.GetProperty("giftCampaignsEnabled").GetBoolean()==giftEnabled&&
                authBody.RootElement.GetProperty("csrf").GetString()==csrf,
                "authenticated real HTTPS session refresh returns same capability and CSRF");
        return csrf;
    }
    Task<(int Status,JsonElement Body)> Command(HttpClient client,string op,JsonElement payload,string? csrf=null,Guid? requestId=null,string? origin=null)
        =>Post(client,"api/command",JsonSerializer.Serialize(new{operation=op,payload,requestId=requestId?.ToString()}),csrf,origin);
    const string readOp="gift-campaigns-read",saveOp="gift-campaigns-save";
    JsonElement Payload(long revision,long id,bool enabled,bool confirm,string name="合成网页赠送")
        =>JsonSerializer.SerializeToElement(new
        {
            revision,confirmActive=confirm,campaign=new
            {
                id,name,enabled,claimScope=1,
                newCharacterGift=new{enabled=true,title="合成新角色",body="合成配置文字",gold=0,attachments=Array.Empty<object>()},
                existingCharacterGift=new{enabled=true,title="合成旧角色",body="合成配置文字",gold=0,attachments=Array.Empty<object>()}
            }
        });
    string? MailboxJson()=>Mailbox()?.ToJsonString();
    int ReceiptRows(Guid id)
    {
        using var sql=new MySqlConnection(connection);sql.Open();
        using var cmd=new MySqlCommand("SELECT COUNT(*) FROM cn100_documents WHERE document_key=@key",sql);
        cmd.Parameters.AddWithValue("@key","remote-gm-"+id.ToString("N"));
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
    async Task WithWeb(bool enabled,Func<HttpClient,GameServer,Task> action)
    {
        int port;
        var reservation=new TcpListener(IPAddress.Loopback,0);
        reservation.Start();port=((IPEndPoint)reservation.LocalEndpoint).Port;reservation.Stop();
        var localConfig=new RemoteServerConfig
        {
            Enabled=true,GmEnabled=true,GmGiftCampaignsEnabled=enabled,
            BindAddress="127.0.0.1",GmWebPort=port,
            CertificatePath=certFile,PrivateKeyPath=keyFile,GmCredentialPath=credentialFile
        };
        var storeForWeb=Open();var gameForWeb=NewGame(storeForWeb);
        using var host=(IDisposable)Activator.CreateInstance(webType,instance,null,
            [localConfig,new GmApplication(storeForWeb,gameForWeb,log,output),storeForWeb,log],null)!;
        using var stopped=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var running=(Task)runWeb.Invoke(host,[stopped.Token])!;
        using var handler=new HttpClientHandler
        {
            UseProxy=false,AllowAutoRedirect=false,UseCookies=true,
            ServerCertificateCustomValidationCallback=(request,cert,_,_)=>
                request.RequestUri!.Host=="127.0.0.1"&&cert?.GetCertHashString(HashAlgorithmName.SHA256)==pin
        };
        using var client=new HttpClient(handler)
        {BaseAddress=new Uri($"https://127.0.0.1:{port}/"),Timeout=TimeSpan.FromSeconds(20)};
        try{await action(client,gameForWeb);}
        finally{stopped.Cancel();await running;}
    }
    var oldRemoteConfig=JsonSerializer.Deserialize<RemoteServerConfig>("{\"Enabled\":true,\"GmEnabled\":true}")!;
    Check(!oldRemoteConfig.GmGiftCampaignsEnabled,"existing config missing gift capability remains disabled");
    await WithWeb(false,async(client,_)=>
    {
        string before=Fingerprint();var request=Guid.NewGuid();
        var denied=await Command(client,readOp,Empty());
        Check(denied.Status==401&&!Okay(denied.Body),"unauthenticated actual HTTPS gift read is rejected");
        string csrf=await WebLogin(client,false);
        var rd=await Command(client,readOp,Empty(),csrf);
        var wr=await Command(client,saveOp,Payload(0,0,false,false),csrf,request);
        Check(!Okay(rd.Body)&&!Okay(wr.Body)&&ReceiptRows(request)==0&&Fingerprint()==before,
            "default-off actual HTTPS denies both gift routes before receipts or native reads/writes");
        using(var page=await client.GetAsync("/"))
        using(var script=await client.GetAsync("/management.js"))
            Check((int)page.StatusCode==200&&(int)script.StatusCode==200&&
                (await page.Content.ReadAsStringAsync()).Contains("id=\"gift-campaign-panel\" hidden")&&
                (await script.Content.ReadAsStringAsync()).Contains("gift-campaigns-save"),
                "actual embedded production GM UI is served and campaign panel defaults hidden");
        var existing=await Command(client,"events-status",Empty(),csrf);
        Check(Okay(existing.Body),"ordinary existing event status remains accessible under unchanged GM permission");
    });
    await WithWeb(true,async(client,webGame)=>
    {
        string csrf=await WebLogin(client,true);string before=Fingerprint();var invalid=Guid.NewGuid();
        var wrongCsrf=await Command(client,saveOp,Payload(0,0,false,false),"wrong-synthetic-csrf",invalid);
        var wrongOrigin=await Command(client,saveOp,Payload(0,0,false,false),csrf,invalid, "https://invalid.example");
        Check(wrongCsrf.Status==403&&wrongOrigin.Status==403&&ReceiptRows(invalid)==0&&Fingerprint()==before,
            "actual configured HTTPS route still rejects invalid CSRF and cross origin before receipt");
        var readReply=await Command(client,readOp,Empty(),csrf);
        var webView=readReply.Body.GetProperty("data");
        long version=webView.GetProperty("revision").GetInt64();
        Check(Okay(readReply.Body)&&webView.GetProperty("campaigns").GetArrayLength()>0&&
            webView.GetProperty("counts").GetArrayLength()==webView.GetProperty("campaigns").GetArrayLength()&&
            !webView.TryGetProperty("reservations",out _)&&!webView.GetRawText().Contains("\"accountId\"")&&
            !webView.GetRawText().Contains("\"characterId\"")&&!webView.GetRawText().Contains("\"scopeKey\"")&&Fingerprint()==before,
            "enabled actual read projects config and only aggregate receipt counts, and is read-only");
        var unexpected=JsonNode.Parse(Payload(version,0,false,false).GetRawText())!.AsObject();
        unexpected["roleId"]=a.Id;
        var malformed=await Command(client,saveOp,JsonSerializer.SerializeToElement(unexpected),csrf,invalid);
        var noGuid=await Command(client,saveOp,Payload(version,0,false,false),csrf);
        Check(!Okay(malformed.Body)&&!Okay(noGuid.Body)&&ReceiptRows(invalid)==0&&Fingerprint()==before,
            "unsupported role field and missing operation GUID are rejected before receipt");
        var invalidRead=await Command(client,readOp,JsonSerializer.SerializeToElement(new{charId=a.Id}),csrf);
        Check(!Okay(invalidRead.Body)&&Fingerprint()==before,"gift read does not accept role selectors");
        string? ledgerBefore=MailboxJson();int countBefore=MailCount();
        var illicit=await Command(client,saveOp,Payload(version,0,true,true),csrf,Guid.NewGuid());
        Check(!Okay(illicit.Body)&&MailboxJson()==ledgerBefore&&MailCount()==countBefore,
            "even opt-in GM cannot create an already enabled campaign");
        var request=Guid.NewGuid();var draftPayload=Payload(version,0,false,false);
        var startBefore=DateTimeOffset.UtcNow;
        var webDraft=await Command(client,saveOp,draftPayload,csrf,request);
        var newView=webDraft.Body.GetProperty("data");
        var created=newView.GetProperty("campaigns").EnumerateArray().OrderBy(x=>x.GetProperty("id").GetInt64()).Last();
        long idWeb=created.GetProperty("id").GetInt64(),savedVersion=newView.GetProperty("revision").GetInt64();
        var defaultStart=created.GetProperty("startUtc").GetDateTimeOffset();
        Check(Okay(webDraft.Body)&&!created.GetProperty("enabled").GetBoolean()&&savedVersion==version+1&&
            defaultStart>=startBefore.AddMilliseconds(-2)&&defaultStart<=DateTimeOffset.UtcNow&&
            ReceiptRows(request)==1&&MailCount()==countBefore&&!newView.TryGetProperty("reservations",out _),
            "actual cold configured HTTPS creates a disabled draft, trusted default start, receipt and safe projection");
        string afterDraft=Fingerprint();
        var replay=await Command(client,saveOp,draftPayload,csrf,request);
        var different=await Command(client,saveOp,Payload(version,0,false,false,"不同请求"),csrf,request);
        Check(Okay(replay.Body)&&JsonElement.DeepEquals(replay.Body,webDraft.Body)&&!Okay(different.Body)&&Fingerprint()==afterDraft,
            "real durable web GUID replay is idempotent and different operation content refuses");
        string? unchangedMailbox=MailboxJson();
        var stale=await Command(client,saveOp,Payload(version,idWeb,true,true),csrf,Guid.NewGuid());
        var noConfirm=await Command(client,saveOp,Payload(savedVersion,idWeb,true,false),csrf,Guid.NewGuid());
        Check(!Okay(stale.Body)&&!Okay(noConfirm.Body)&&MailboxJson()==unchangedMailbox&&MailCount()==countBefore,
            "actual stale ledger revision and unconfirmed enable cannot change campaign or deliver");
        var enable=await Command(client,saveOp,Payload(savedVersion,idWeb,true,true),csrf,Guid.NewGuid());
        long enabledVersion=enable.Body.GetProperty("data").GetProperty("revision").GetInt64();
        Check(Okay(enable.Body)&&enabledVersion==savedVersion+1&&MailCount()==countBefore,
            "explicit synthetic configuration confirmation activates only config without automatic mail");
        unchangedMailbox=MailboxJson();
        var editActive=await Command(client,saveOp,Payload(enabledVersion,idWeb,true,false,"未确认编辑"),csrf,Guid.NewGuid());
        var disableActive=await Command(client,saveOp,Payload(enabledVersion,idWeb,false,false),csrf,Guid.NewGuid());
        Check(!Okay(editActive.Body)&&!Okay(disableActive.Body)&&MailboxJson()==unchangedMailbox,
            "any edit of an already active activity requires separate explicit confirmation");
        var disable=await Command(client,saveOp,Payload(enabledVersion,idWeb,false,true),csrf,Guid.NewGuid());
        Check(Okay(disable.Body)&&MailCount()==countBefore,"explicit synthetic activity disable does not delete or deliver mail");
        // Establish the normal service's loaded auction state, then emulate an
        // unrelated writer advancing its mailbox revision in this audit DB.
        _=await webGame.GmListInboxAsync(a.Id);
        long lastVersion=disable.Body.GetProperty("data").GetProperty("revision").GetInt64();
        RewriteMailbox("UPDATE cn100_documents SET revision=revision+1 WHERE document_key='auction-mailbox'");
        long foreignRevision=DocRevision();string? foreignJson=MailboxJson();
        var cas=await Command(client,saveOp,Payload(lastVersion,idWeb,false,false,"旧缓存测试"),csrf,Guid.NewGuid());
        Check(!Okay(cas.Body)&&DocRevision()==foreignRevision&&MailboxJson()==foreignJson,
            "existing cached management writer cannot acquire a foreign document revision through peek");
    });
    RewriteMailbox("UPDATE cn100_documents SET payload=JSON_SET(payload,'$.Pending',JSON_OBJECT()),revision=revision+1 WHERE document_key='auction-mailbox'");
    await WithWeb(true,async(client,_)=>
    {
        string csrf=await WebLogin(client,true);string before=Fingerprint();string? pendingJson=MailboxJson();
        var pendingRead=await Command(client,readOp,Empty(),csrf);
        Check(!Okay(pendingRead.Body)&&Fingerprint()==before,
            "cold actual HTTPS management read refuses durable pending trade with no recovery or write");
        var badSave=await Command(client,saveOp,Payload(0,0,false,false),csrf,Guid.NewGuid());
        Check(!Okay(badSave.Body)&&MailboxJson()==pendingJson,
            "cold actual HTTPS management write refuses durable pending trade without recovery");
    });
    RewriteMailbox("UPDATE cn100_documents SET payload=JSON_SET(payload,'$.Pending',CAST('null' AS JSON)),revision=revision+1 WHERE document_key='auction-mailbox'");

    // A corrupt optional gift field must not break the ordinary mailbox nor
    // be silently replaced or erased by an unrelated existing mail action.
    RewriteMailbox("UPDATE cn100_documents SET payload=JSON_SET(payload,'$.LoginGiftLedger',CAST(@opaque AS JSON)),revision=revision+1 WHERE document_key='auction-mailbox'",
        ("@opaque","[{\"future\":\"保留\"}]"));
    var malformedStore=Open();var malformedGame=NewGame(malformedStore);
    string opaque=Mailbox()!["LoginGiftLedger"]!.ToJsonString(),malformed=Fingerprint();
    _=await malformedGame.GmListInboxAsync(a.Id);
    Check(Fingerprint()==malformed&&MailCount()==mailWithAuto,"ordinary inbox can read with unknown opaque gift ledger");
    bool badRead=false;
    try{_=Read(malformedGame);}catch(TargetInvocationException ex)when(ex.InnerException is InvalidDataException){badRead=true;}
    Check(badRead&&await Reject(()=>Save(malformedGame,draft,revision:0))&&Fingerprint()==malformed,
        "gift read and write reject present malformed opaque ledger rather than replacing it");
    var ordinary=typeof(GameServer).GetMethod("GmSendMailBatchAsync",instance)!;
    var oldIds=await (Task<ulong[]>)ordinary.Invoke(malformedGame,[a.Id,a.AccountId,item,1L,0L,"普通合成信","已有普通邮件原路"])!;
    Check(oldIds.Length==1&&MailCount()==mailWithAuto+1&&Mailbox()!["LoginGiftLedger"]!.ToJsonString()==opaque,
        "ordinary existing GM mail writes successfully and preserves opaque malformed gift value");
    RewriteMailbox("UPDATE cn100_documents SET payload=JSON_SET(payload,'$.LoginGiftLedger',CAST('null' AS JSON)),revision=revision+1 WHERE document_key='auction-mailbox'");
    var nullStore=Open();var nullGame=NewGame(nullStore);string nullBefore=Fingerprint();
    _=await nullGame.GmListInboxAsync(a.Id);
    Check(Mailbox()!.ContainsKey("LoginGiftLedger")&&Mailbox()!["LoginGiftLedger"]==null&&Fingerprint()==nullBefore,
        "explicit JSON null is preserved and ordinary inbox still works");
    bool nullRead=false;try{_=Read(nullGame);}catch(TargetInvocationException ex)when(ex.InnerException is InvalidDataException){nullRead=true;}
    Check(nullRead&&await Reject(()=>Save(nullGame,draft,revision:0))&&Fingerprint()==nullBefore,
        "explicit null gift state never becomes empty on an explicit save");
    var oldNullIds=await (Task<ulong[]>)ordinary.Invoke(nullGame,[a.Id,a.AccountId,item,1L,0L,"旧流程合成信","已有普通邮件原路"])!;
    Check(oldNullIds.Length==1&&Mailbox()!.ContainsKey("LoginGiftLedger")&&Mailbox()!["LoginGiftLedger"]==null,
        "ordinary existing write preserves present null rather than erasing it");
    await WithWeb(true,async(client,_)=>
    {
        string csrf=await WebLogin(client,true);string before=Fingerprint();
        var invalid=await Command(client,readOp,Empty(),csrf);
        Check(!Okay(invalid.Body)&&Fingerprint()==before,
            "cold actual HTTPS management read rejects malformed optional gift data without recovery");
    });
    Console.WriteLine($"GM_LOGIN_GIFT_MYSQL_REGRESSION_PASS {checks} assertions");
}
finally
{
    MySqlConnection.ClearAllPools();
    Directory.Delete(output,recursive:true);
}
