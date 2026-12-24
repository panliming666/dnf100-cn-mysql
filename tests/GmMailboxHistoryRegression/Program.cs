using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using FreshRoot;

const BindingFlags stat=BindingFlags.Static|BindingFlags.NonPublic;
const BindingFlags instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
const ulong first=9007199254740993;
const long now=1000;
int assertions=0;
void Check(bool condition,string name)
{
    if(!condition)throw new InvalidOperationException(name);
    assertions++;
}
var row=new CharRow(17,"synthetic-owner",0,"Synthetic",40,0,"{}");
var stateType=typeof(GameServer).GetNestedType("AuctionState",BindingFlags.NonPublic)!;
var projection=typeof(GameServer).GetMethod("BuildGmMailboxHistoryPage",stat)!;
var verify=typeof(GameServer).GetMethod("VerifyGmMailboxHistoryDocument",stat)!;
object Verify(byte[]? saved,object live)=>verify.Invoke(null,[saved,live,row])!;
var parser=typeof(GameServer).GetMethod("ParseGmMailboxHistoryQuery",stat)!;
var panel=typeof(GameServer).GetMethod("GmPanelAsync",instance)!;
var json=new JsonSerializerOptions(JsonSerializerDefaults.Web);
object Mail(ulong id,int charId,string account,bool expired=false)=>new{
    Id=id,ToCharId=charId,ToAccount=account,Title="original-title",Sender="synthetic-system",
    Body="PRIVATE BODY MUST NOT LEAK",Gold=50,Cera=3,CreatedAt=1L,ExpiresAt=expired?500L:2000L,
    Read=false,Saved=false,Claimed=false,GoldClaimed=false,
    Items=new[]{new{ItemId=3300L,Count=2L,Claimed=false,RawItem=new byte[]{1,2,3}}}
};
var letters=Enumerable.Range(0,205).Select(i=>Mail(first+(ulong)i,row.Id,row.AccountId,i==0)).ToList();
letters.Add(Mail(first+1000,row.Id,"other-account"));
letters.Add(Mail(first+1001,99,row.AccountId));
letters.Add(Mail(first+1002,row.Id,""));
var state=JsonSerializer.Deserialize(JsonSerializer.Serialize(new{Mails=letters}),stateType)!;
object Page(object? snapshot,CharRow owner,int limit,ulong? cursor)
    =>projection.Invoke(null,[snapshot,owner,limit,cursor,now])!;
JsonElement View(object page)=>JsonSerializer.SerializeToElement(page,json);
JsonElement Data(object page)=>View(page).GetProperty("data");
bool Denied(Action action,string message)
{
    try{action();return false;}
    catch(TargetInvocationException e) when(e.InnerException is InvalidDataException why)
    {return why.Message.Contains(message,StringComparison.Ordinal);}
    catch(InvalidDataException e){return e.Message.Contains(message,StringComparison.Ordinal);}
}
object Query(string input)=>parser.Invoke(null,[JsonSerializer.Deserialize<JsonElement>(input),row.Id])!;
Check(Query("""{"panel":"post-history","characterId":17}""")!=null,"default page query");
Check(Query("""{"panel":"post-history","characterId":17,"limit":100,"beforeId":"9007199254740993"}""")!=null,
    "explicit bounded string cursor");
foreach(string invalid in new[]{
    """{"panel":"post-history","characterId":17,"limit":0}""",
    """{"panel":"post-history","characterId":17,"limit":101}""",
    """{"panel":"post-history","characterId":17,"beforeId":9007199254740993}""",
    """{"panel":"post-history","characterId":17,"beforeId":"0"}""",
    """{"panel":"post-history","characterId":17,"beforeId":"18446744073709551616"}""",
    """{"panel":"post-history","characterId":17,"beforeId":"+12"}""",
    """{"panel":"post-history","characterId":17,"limit":1,"limit":2}""",
    """{"panel":"post-history","characterId":17,"token":"edit"}""",
    """{"panel":"post-history","characterId":18}""",
    """{"panel":"post-history"}"""
})Check(Denied(()=>Query(invalid),""),"invalid or ambiguous query denied");

string prior=JsonSerializer.Serialize(state,stateType);
var page1=Page(state,row,100,null);
Check(JsonSerializer.Serialize(state,stateType)==prior,"read projection changes no authoritative mail fields or collections");
var d1=Data(page1);
Check(View(page1).GetProperty("readOnly").GetBoolean()&&!View(page1).TryGetProperty("token",out _),
    "no delete or edit token");
Check(d1.GetProperty("characterId").GetInt32()==row.Id&&d1.GetProperty("total").GetInt32()==205,
    "exact character and account scope excludes both mismatched identities and ambiguous legacy records");
var m1=d1.GetProperty("messages").EnumerateArray().ToArray();
Check(m1.Length==100&&m1[0].GetProperty("id").GetString()==(first+204).ToString(),
    "first page is bounded and ordered by exact decimal string ID");
Check(!m1[0].TryGetProperty("body",out _)&&!m1[0].TryGetProperty("toAccount",out _)&&
    !m1[0].GetProperty("items")[0].TryGetProperty("rawItem",out _),"body, account and raw instances are absent");
string cursor1=d1.GetProperty("nextBeforeId").GetString()!;
var d2=Data(Page(state,row,100,ulong.Parse(cursor1)));
var d3=Data(Page(state,row,100,ulong.Parse(d2.GetProperty("nextBeforeId").GetString()!)));
var ids=m1.Concat(d2.GetProperty("messages").EnumerateArray()).Concat(d3.GetProperty("messages").EnumerateArray())
    .Select(m=>ulong.Parse(m.GetProperty("id").GetString()!)).ToArray();
Check(ids.SequenceEqual(Enumerable.Range(0,205).Reverse().Select(i=>first+(ulong)i))&&
    d3.GetProperty("nextBeforeId").ValueKind==JsonValueKind.Null,"all 205 rows are reachable exactly once across keyset pages");
Check(d3.GetProperty("messages")[4].GetProperty("expired").GetBoolean(),"retained expired record is marked, not presented as a live claim");
Check(Data(Page(state,row,10,first)).GetProperty("messages").GetArrayLength()==0,"end cursor is empty without repeating older records");

// Mutate the authoritative objects after projection (equivalent to release
// of _auctionLock and another command). Previously returned DTOs are frozen.
var stored=(IList)stateType.GetProperty("Mails")!.GetValue(state)!;
var last=stored[204]!;
var mailType=last.GetType();
mailType.GetProperty("Title")!.SetValue(last,"changed-after-snapshot");
var items=(IList)mailType.GetProperty("Items")!.GetValue(last)!;
var item=items[0]!;
item.GetType().GetProperty("Claimed")!.SetValue(item,true);
var frozen=Data(page1).GetProperty("messages")[0];
Check(frozen.GetProperty("title").GetString()=="original-title"&&
    !frozen.GetProperty("items")[0].GetProperty("claimed").GetBoolean(),"headers and nested items are frozen before serialization");
Check(Denied(()=>Page(null,row,100,null),"尚未就绪"),"unloaded state is refused, not reconstructed");
// Simulate a successful durable write and a failed final write which
// cleared only live Pending. The real verifier must never install or repair it.
byte[] saved=JsonSerializer.SerializeToUtf8Bytes(state,stateType);
var verified=Verify(saved,state);
Check(Data(Page(verified,row,100,null)).GetProperty("total").GetInt32()==205,
    "confirmed durable owned history is available");
Check(Denied(()=>Verify(null,state),"持久快照"),"missing native document refuses stale in-memory data");
Check(Denied(()=>Verify(System.Text.Encoding.UTF8.GetBytes("{"),state),"持久快照"),
    "malformed native document refuses stale in-memory data");
string savedText=System.Text.Encoding.UTF8.GetString(saved);
byte[] Changed(string text)=>System.Text.Encoding.UTF8.GetBytes(text);
Check(Denied(()=>Verify(Changed(savedText.Insert(1,"\"Pending\":{},")),state),"未确认事务"),
    "durable pending marker refuses even when live Pending is null");
Check(Denied(()=>Verify(Changed(savedText.Insert(1,"\"NextId\":1,")),state),"持久快照"),
    "duplicate envelope field refuses ambiguous durable state");
Check(Denied(()=>Verify(Changed(savedText.Replace("changed-after-snapshot","durable-only-change")),state),"持久快照"),
    "durable title differs from in-memory snapshot");
Check(Denied(()=>Verify(Changed(savedText.Replace("\"GoldClaimed\":false","\"GoldClaimed\":true")),state),"持久快照"),
    "durable currency claim mismatch refuses the entire retained history");
Check(Denied(()=>Verify(Changed(savedText.Replace("\"Count\":2","\"Count\":3")),state),"持久快照"),
    "durable attachment count differs");
Check(Denied(()=>Verify(Changed(savedText.Replace("synthetic-owner","different-account")),state),"持久快照"),
    "durable recipient differs, refuses rather than showing partial data");
Check(JsonSerializer.Serialize(state,stateType)==savedText,"all rejected durable reads preserve live state");
var pendingField=stateType.GetProperty("Pending")!;
pendingField.SetValue(state,RuntimeHelpers.GetUninitializedObject(pendingField.PropertyType));
Check(Denied(()=>Page(state,row,100,null),"未确认事务")&&pendingField.GetValue(state)!=null,
    "pending transaction is refused and not recovered");
pendingField.SetValue(state,null);
Check(Denied(()=>Page(state,row with {AccountId=""},100,null),"范围无效"),"unproven owner is refused");
stored.Add(JsonSerializer.Deserialize(JsonSerializer.Serialize(Mail(first,row.Id,row.AccountId)),mailType)!);
Check(Denied(()=>Page(state,row,100,null),"无法安全分页"),"ambiguous duplicate IDs are refused");

var folder=Path.Combine(Path.GetTempPath(),"cn100-gm-mail-history-"+Guid.NewGuid().ToString("N"));
try
{
    var queryArgs=JsonSerializer.Deserialize<JsonElement>("""{"panel":"post-history","characterId":17}""");
    var local=new GameServer(new AppConfig(),null!,new FileLog(folder));
    object Dispatch(GameServer game,bool write)=>((Task<object>)panel.Invoke(game,[row,queryArgs,write])!).GetAwaiter().GetResult();
    Check(Denied(()=>Dispatch(local,true),"仅供查看"),"write route refuses before edit/token or storage");
    Check(Denied(()=>Dispatch(local,false),"尚未就绪"),"real local panel with no loaded state refuses without store");
    var remote=new GameServer(new AppConfig{Remote=new RemoteServerConfig{Enabled=true}},null!,new FileLog(folder));
    Check(Denied(()=>Dispatch(remote,false),"仅允许本机"),"real remote host refuses without touching state");
    var peersType=typeof(GameServer).Assembly.GetType("FreshRoot.RemotePeerRegistry")!;
    typeof(GameServer).GetProperty("RemotePeers",instance)!.SetValue(local,Activator.CreateInstance(peersType,nonPublic:true));
    Check(Denied(()=>Dispatch(local,false),"仅允许本机"),"remote peer registry is not treated as local authority");

}
finally{Directory.Delete(folder,recursive:true);}
Console.WriteLine($"GM_MAILBOX_HISTORY_REGRESSION_PASS {assertions} assertions");
