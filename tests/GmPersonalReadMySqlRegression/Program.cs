using System.Data;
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

// Never point this test at an existing database: even a matching audit name
// must have *zero tables* and use the dedicated ephemeral CI account.
string connection=Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")
    ??throw new InvalidOperationException("Synthetic CI DSN required.");
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1"||db.Port!=33360||db.UserID!="cn100_audit"||string.IsNullOrEmpty(db.Password)||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_[0-9]{8}_[0-9]{6}$"))
    throw new InvalidOperationException("Only a fresh local synthetic audit schema and its dedicated user are permitted.");
using(var initial=new MySqlConnection(connection))
{
    initial.Open();
    using var count=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",initial);
    if(Convert.ToInt32(count.ExecuteScalar())!=0)throw new InvalidOperationException("Synthetic audit schema must contain zero tables.");
}
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
const string key="auction-mailbox";
const ulong mailFirst=9007199254740993UL,listingFirst=9007199254750993UL;
const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
var cfg=new AppConfig();
cfg.Market.Enabled=true; // test only: enable projection; never start any service or market worker
var output=Path.Combine(Path.GetTempPath(),"cn100-gm-mysql-read-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(output);
int assertions=0;
var json=new JsonSerializerOptions(JsonSerializerDefaults.Web);
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException("FAIL "+label);
    assertions++;
    Console.WriteLine("PASS "+label);
}
object? Invoke(object target,string name,params object?[] args)
{
    try{return target.GetType().GetMethod(name,instance)!.Invoke(target,args);}
    catch(TargetInvocationException e) when(e.InnerException!=null)
    {ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}
}
byte[]? Read(CharStore store)=>(byte[]?)Invoke(store,"ReadNativeDocument",key);
void Save(CharStore store,byte[] data)=>Invoke(store,"SaveNativeDocument",key,data);
bool Refused(Action action,string reason)
{
    try{action();return false;}
    catch(InvalidOperationException e){return e.Message.Contains(reason,StringComparison.Ordinal);}
    catch(InvalidDataException e){return e.Message.Contains(reason,StringComparison.Ordinal);}
}
JsonElement Call(GmApplication app,string op,object request)=>JsonSerializer.SerializeToElement(
    app.Dispatch(op,JsonSerializer.SerializeToElement(request)).GetAwaiter().GetResult(),json);
JsonElement Mail(GmApplication app,int role,int limit=100,string? before=null)
{
    object query=before==null?new{panel="post-history",characterId=role,limit}:
        new{panel="post-history",characterId=role,limit,beforeId=before};
    var result=Call(app,"gm-panel",query);
    Check(result.GetProperty("readOnly").GetBoolean()&&!result.TryGetProperty("token",out _),
        "history exposes read-only projection, not a write token");
    return result.GetProperty("data");
}
JsonElement Market(GmApplication app,CharRow row,int page=1,int pageSize=20)=>
    Call(app,"gm-auction-own",new{characterId=row.Id,accountId=row.AccountId,page,pageSize});
string[] Ids(JsonElement page,string field,string idName)=>
    page.GetProperty(field).EnumerateArray().Select(x=>x.GetProperty(idName).GetString()!).ToArray();

// SQL observer deliberately does not use CharStore.ReadNativeDocument:
// test measurements cannot touch the writer CAS cache. Hash all 5 native
// tables (including world and per-document revisions), never print rows.
string Fingerprint()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var tx=sql.BeginTransaction(IsolationLevel.RepeatableRead);
    var buffer=new StringBuilder();
    foreach(var statement in new[]{
        "SELECT singleton,version FROM cn100_schema ORDER BY singleton",
        "SELECT singleton,revision,globals_json FROM cn100_world ORDER BY singleton",
        "SELECT account_id,ordinal_value,snapshot_json FROM cn100_accounts ORDER BY account_id",
        "SELECT character_id,account_id,slot_value,character_name,ordinal_value,snapshot_json FROM cn100_characters ORDER BY character_id",
        "SELECT document_key,revision,payload FROM cn100_documents ORDER BY document_key"})
    {
        buffer.Append(statement).Append(';');
        using var cmd=new MySqlCommand(statement,sql,tx);
        using var rows=cmd.ExecuteReader();
        while(rows.Read())for(int i=0;i<rows.FieldCount;i++)
        {
            string value=Convert.ToString(rows.GetValue(i),CultureInfo.InvariantCulture)??"";
            buffer.Append(value.Length).Append(':').Append(value).Append(';');
        }
    }
    tx.Commit();
    return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(buffer.ToString())));
}
long DocumentRevision()
{
    using var sql=new MySqlConnection(connection);sql.Open();
    using var cmd=new MySqlCommand("SELECT revision FROM cn100_documents WHERE document_key=@key",sql);
    cmd.Parameters.AddWithValue("@key",key);
    return Convert.ToInt64(cmd.ExecuteScalar());
}
try
{
    CharStore.InitializeMySql(cfg);
    var log=new FileLog(output);
    CharStore Reopen()=>new(cfg,log,output);
    GmApplication App(CharStore s,GameServer g)=>new(s,g,log,output);
    GameServer Game(CharStore s)=>new(cfg,s,log);
    var store=Reopen();
    Check(store.Counts()==(0,0),"fresh initialized MySQL schema has no accounts or roles");
    Check(store.CreateAccount("auditgmread_a","synthetic-db-gm-read-only-a")&&
        store.CreateAccount("auditgmread_b","synthetic-db-gm-read-only-b"),"created only the disposable audit accounts");
    var a=store.CreateCharacter("auditgmread_a","审查信甲",0,0,0)!;
    var same=store.CreateCharacter("auditgmread_a","审查信乙",0,1,0)!;
    var b=store.CreateCharacter("auditgmread_b","审查信丙",0,0,0)!;
    Check(a!=null&&same!=null&&b!=null&&a.Id!=same.Id&&a.AccountId==same.AccountId&&a.AccountId!=b.AccountId,
        "three synthetic characters distinguish same-account and foreign-account ownership");
    var game=Game(store);
    var app=App(store,game);
    string empty=Fingerprint();
    Check(Refused(()=>Market(app,a),"快照"),"missing actual durable market refuses to invent an empty state");
    Check(Refused(()=>Mail(app,a.Id),"尚未就绪"),"cold mailbox read refuses rather than initializes");
    Check(Fingerprint()==empty,"missing document reads create no database records");

    long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    object Letter(ulong id,int role,string account,bool expired=false)=>new{
        Id=id,ToCharId=role,ToAccount=account,Title="synthetic-title-"+id,Sender="synthetic-sender",
        Body="PRIVATE-FIXTURE-BODY",Gold=50L,Cera=3L,CreatedAt=now-100,ExpiresAt=expired?now-1:now+3600,
        Read=false,Saved=false,Claimed=false,GoldClaimed=false,
        Items=new[]{new{ItemId=3300L,Count=2L,Claimed=false,RawItem=new byte[]{1,2,3}}}};
    object Offer(ulong id,int seller,string account,bool expired=false,bool bot=false,bool consignment=false,long itemId=3300)=>new{
        Id=id,SellerCharId=seller,SellerAccount=account,SellerName="PRIVATE-FIXTURE-SELLER",
        ItemId=itemId,Count=2L,UnitPrice=12u,TotalPrice=24u,ListedAt=now-100,
        ExpiresAt=expired?now-1:now+3600,IsBot=bot,IsConsignment=consignment,RawItem=new byte[]{1,2,3}};
    var letters=Enumerable.Range(0,205).Select(i=>Letter(mailFirst+(ulong)i,a.Id,a.AccountId,i==0)).ToList();
    letters.Add(Letter(mailFirst+1000,same.Id,same.AccountId));
    letters.Add(Letter(mailFirst+1001,b.Id,b.AccountId));
    letters.Add(Letter(mailFirst+1002,a.Id,b.AccountId)); // impossible owner pair: exclude
    letters.Add(Letter(mailFirst+1003,a.Id,"")); // legacy ambiguous account: exclude
    var offers=Enumerable.Range(0,43).Select(i=>Offer(listingFirst+(ulong)i,a.Id,a.AccountId,itemId:i%2==0?3300L:3301L)).ToList();
    offers.Add(Offer(listingFirst+1000,same.Id,same.AccountId));
    offers.Add(Offer(listingFirst+1001,b.Id,b.AccountId));
    offers.Add(Offer(listingFirst+1002,a.Id,b.AccountId));
    offers.Add(Offer(listingFirst+1003,a.Id,a.AccountId,expired:true));
    offers.Add(Offer(listingFirst+1004,a.Id,a.AccountId,bot:true));
    offers.Add(Offer(listingFirst+1005,a.Id,a.AccountId,consignment:true));
    var stateType=typeof(GameServer).GetNestedType("AuctionState",BindingFlags.NonPublic)!;
    var serialized=JsonSerializer.SerializeToUtf8Bytes(new{NextId=listingFirst+2000,Mails=letters,Listings=offers});
    // Use the production native state model and real CAS writer to seed the
    // disposable document. No fake storage, network client, or server start.
    var native=JsonSerializer.Deserialize(serialized,stateType)!;
    byte[] original=JsonSerializer.SerializeToUtf8Bytes(native,stateType);
    Check(Read(store)==null,"fixture writer explicitly observes the absent original document");
    Save(store,original);
    Check(DocumentRevision()==1,"fixture established through actual native MySQL document writer");
    // Explicit fixture initialization, not performed by either diagnostic API.
    void Load(GameServer g)=>((Task)Invoke(g,"EnsureAuctionStateAsync")!).GetAwaiter().GetResult();
    Load(game);
    string baseline=Fingerprint();

    var first=Mail(app,a.Id);
    var second=Mail(app,a.Id,100,first.GetProperty("nextBeforeId").GetString());
    var third=Mail(app,a.Id,100,second.GetProperty("nextBeforeId").GetString());
    string[] mailIds=Ids(first,"messages","id").Concat(Ids(second,"messages","id")).Concat(Ids(third,"messages","id")).ToArray();
    Check(first.GetProperty("total").GetInt32()==205&&third.GetProperty("nextBeforeId").ValueKind==JsonValueKind.Null&&
        mailIds.SequenceEqual(Enumerable.Range(0,205).Reverse().Select(i=>(mailFirst+(ulong)i).ToString(CultureInfo.InvariantCulture))),
        "actual MySQL mailbox all 205 owned records paged once with exact decimal IDs");
    var expired=third.GetProperty("messages")[4];
    Check(expired.GetProperty("expired").GetBoolean(),"expired retained mail marked normally");
    Check(!first.GetRawText().Contains("PRIVATE-FIXTURE-BODY")&&!first.GetRawText().Contains("rawItem")&&
        !first.GetRawText().Contains("toAccount"),"mail DTO excludes body raw instance and account field");
    Check(Mail(app,same.Id).GetProperty("total").GetInt32()==1&&Mail(app,b.Id).GetProperty("total").GetInt32()==1,
        "same-account sibling and foreign role receive only their own actual retained mail");
    Check(Refused(()=>Call(app,"gm-panel",new{panel="post-history",characterId=a.Id,accountId=b.AccountId}),"未知字段"),
        "mail scope cannot be overridden by supplied account field");

    var p1=Market(app,a);var p2=Market(app,a,2);var p3=Market(app,a,3);
    string[] listingIds=Ids(p1,"rows","listingId").Concat(Ids(p2,"rows","listingId")).Concat(Ids(p3,"rows","listingId")).ToArray();
    Check(p1.GetProperty("marketEnabled").GetBoolean()&&p1.GetProperty("total").GetInt32()==43&&
        listingIds.SequenceEqual(Enumerable.Range(0,43).Reverse().Select(i=>(listingFirst+(ulong)i).ToString(CultureInfo.InvariantCulture))),
        "actual MySQL auction pages expose only 43 active genuine owner offers exactly once");
    Check(Market(app,a,4).GetProperty("rows").GetArrayLength()==0&&Market(app,same).GetProperty("total").GetInt32()==1&&
        Market(app,b).GetProperty("total").GetInt32()==1,"market end and separate authorized character scope");
    Check(Refused(()=>Call(app,"gm-auction-own",new{characterId=a.Id,accountId=b.AccountId}),"账号"),
        "auction account mismatch denied before any other role's data");
    Check(!p1.GetRawText().Contains("PRIVATE-FIXTURE-SELLER")&&!p1.GetRawText().Contains("rawItem")&&
        !p1.GetRawText().Contains("sellerAccount"),"auction DTO excludes seller private fields and raw instance");
    // Mixed-item fixture: numeric ID filter is applied before paging and
    // cannot admit any other account/role that lists the same item.
    JsonElement Filter(uint item,int page=1)=>Call(app,"gm-auction-own",new{characterId=a.Id,accountId=a.AccountId,itemId=item,page,pageSize=20});
    var f1=Filter(3300);var f2=Filter(3300,2);
    var filtered=Ids(f1,"rows","listingId").Concat(Ids(f2,"rows","listingId")).ToArray();
    Check(f1.GetProperty("total").GetInt32()==22&&f1.GetProperty("rows").GetArrayLength()==20&&
        f2.GetProperty("rows").GetArrayLength()==2&&filtered.SequenceEqual(Enumerable.Range(0,43).Reverse()
            .Where(i=>i%2==0).Select(i=>(listingFirst+(ulong)i).ToString(CultureInfo.InvariantCulture))),
        "actual mixed-item MySQL filter precedes paging and excludes other owners, special and expired offers");
    Check(f1.GetProperty("rows").EnumerateArray().Concat(f2.GetProperty("rows").EnumerateArray())
        .All(r=>r.GetProperty("itemId").GetUInt32()==3300)&&Filter(3301).GetProperty("total").GetInt32()==21,
        "different requested item IDs produce only their respective own eligible offers");
    Check(Filter(3300,3).GetProperty("rows").GetArrayLength()==0&&Filter(uint.MaxValue).GetProperty("total").GetInt32()==0,
        "filtered final page and maximum valid unsigned item ID with no matches");
    Check(Refused(()=>Call(app,"gm-auction-own",new{characterId=a.Id,accountId=a.AccountId,itemId=0}),"参数")&&
        Refused(()=>Call(app,"gm-auction-own",new{characterId=a.Id,accountId=a.AccountId,itemId=4294967296L}),"参数")&&
        Refused(()=>Call(app,"gm-auction-own",new{characterId=a.Id,accountId=b.AccountId,itemId=3300}),"账号"),
        "invalid and mismatched-owner item filters rejected on actual MySQL-backed command route");
    Check(Call(app,"gm-auction-own",new{characterId=a.Id,accountId=a.AccountId,itemId=(uint?)null,page=1,pageSize=20})
        .GetProperty("total").GetInt32()==43,"explicit empty filter restores complete own market");
    Check(Fingerprint()==baseline,"successful and denied real reads including filter leave all SQL tables and generations unchanged");

    var cold=Reopen();var coldGame=Game(cold);var coldApp=App(cold,coldGame);
    Check(Market(coldApp,a).GetProperty("total").GetInt32()==43,"cold market reads confirmed durable snapshot");
    Check(Refused(()=>Mail(coldApp,a.Id),"尚未就绪"),"cold mailbox does not load or recover shared state");
    Check(Refused(()=>Save(cold,original),"持久化前必须先读取"),"cold diagnostic never populates a writer CAS cache");
    Check(Fingerprint()==baseline,"cold read and forbidden write attempt leave all SQL state unchanged");

    // Independent writer advances only the shared document's revision with
    // byte-identical data. Existing live views should still match; read-only
    // observation must NOT make the previous writer's obsolete CAS valid.
    var external=Reopen();Check(Read(external)!.SequenceEqual(original),"independent fixture writer sees original durable bytes");
    Save(external,original);
    string advanced=Fingerprint();Check(DocumentRevision()==2&&advanced!=baseline,"independent writer really advanced durable document revision");
    Check(Market(app,a).GetProperty("total").GetInt32()==43&&Mail(app,a.Id).GetProperty("total").GetInt32()==205,
        "both live diagnostic queries accept unchanged durable scalar data at a newer revision");
    Check(Fingerprint()==advanced,"live queries do not change newer independent writer revision");
    Check(Refused(()=>Save(store,original),"拒绝旧回执覆盖"),"live reads cannot grant stale writer the newer CAS revision");
    Check(Fingerprint()==advanced,"stale writer rejection keeps complete independent revision intact");

    // Persist a real-shaped unresolved journal in the isolated DB while the
    // loaded game retains the old non-pending model. Neither query may clear
    // or recover the document by calling EnsureAuctionStateAsync.
    var pending=JsonNode.Parse(original)!.AsObject();
    pending["Pending"]=new JsonObject{["Key"]="synthetic-pending-read-check"};
    Save(external,Encoding.UTF8.GetBytes(pending.ToJsonString()));
    string journal=Fingerprint();
    Check(Refused(()=>Market(app,a),"快照")&&Refused(()=>Mail(app,a.Id),"未确认事务"),
        "both live APIs reject durable Pending even when memory has none");
    Check(Refused(()=>Market(coldApp,a),"快照"),"cold market also refuses durable unresolved journal");
    Check(Fingerprint()==journal,"durable Pending and all world data untouched after refused reads");

    var mismatch=JsonNode.Parse(original)!.AsObject();
    mismatch["Listings"]!.AsArray()[0]!["UnitPrice"]=13;
    mismatch["Mails"]!.AsArray()[0]!["Title"]="external synthetic title change";
    Save(external,Encoding.UTF8.GetBytes(mismatch.ToJsonString()));
    string changed=Fingerprint();
    Check(Refused(()=>Market(app,a),"快照")&&Refused(()=>Mail(app,a.Id),"持久快照"),
        "actual durable/live scalar mismatch outside first page rejects both queries");
    Check(Fingerprint()==changed,"mismatched snapshot denied without rebuilding or overwriting data");

    Save(external,original);string restored=Fingerprint();long restoredRevision=DocumentRevision();
    var reopened=Reopen();var reopenedGame=Game(reopened);var reopenedApp=App(reopened,reopenedGame);
    Check(reopened.FindCharacter(a.Id)!.StateJson==a.StateJson&&reopened.FindCharacter(same.Id)!.StateJson==same.StateJson&&
        reopened.FindCharacter(b.Id)!.StateJson==b.StateJson,"all synthetic characters' complete state survives actual DB reopening");
    Check(Market(reopenedApp,a).GetProperty("total").GetInt32()==43,"reopened market remains the original precise projection");
    Load(reopenedGame);
    Check(Mail(reopenedApp,a.Id).GetProperty("total").GetInt32()==205,"legitimately loaded reopened mailbox returns original history");
    Check(DocumentRevision()==restoredRevision&&Fingerprint()==restored,"reopen and both final queries preserve exact DB snapshots and revisions");
    Check(!File.Exists(Path.Combine(output,"state","store.json")),"no local save fallback created");
    Console.WriteLine($"GM_PERSONAL_READ_MYSQL_REGRESSION_PASS {assertions} assertions");
}
finally
{
    MySqlConnection.ClearAllPools();
    Directory.Delete(output,recursive:true);
}
