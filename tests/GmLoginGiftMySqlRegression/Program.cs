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
    long part=Math.Min(stack,Convert.ToInt64(chunk.Invoke(null,[a,item])));
    Check(part>0&&part<int.MaxValue-3,"actual eligible material has bounded native stack and mail capacity");
    long count=part+3;
    var original=new P.Gift(true,"原始活动邮件","冻结的合成正文",123,[new(item,count)]);
    var oldGift=new P.Gift(true,"老角色邮件","合成老角色正文",0,[]);
    var draft=new P.Activity(0,"合成赠送",false,start,null,P.Scope.PerAccount,original,oldGift);
    string empty=Fingerprint();
    Check(Read(game).GetProperty("Campaigns").GetArrayLength()==0&&Mailbox()==null&&Fingerprint()==empty,
        "missing campaign ledger reads default disabled without creating mailbox data");
    Check(Status(await Reserve(game,s,999))=="Disabled"&&Mailbox()==null&&Fingerprint()==empty,
        "default world explicit evaluation never writes or sends mail");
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
    Console.WriteLine($"GM_LOGIN_GIFT_MYSQL_REGRESSION_PASS {checks} assertions");
}
finally
{
    MySqlConnection.ClearAllPools();
    Directory.Delete(output,recursive:true);
}
