using System.Collections.Concurrent;
using System.Reflection;
using System.Buffers.Binary;
using System.Text.Json.Nodes;
using System.Text;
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
if(db.Server!="127.0.0.1" || db.Port!=33360 ||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") ||
    db.UserID!="cn100_audit" ||
    string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
using(var preflight=new MySqlConnection(connection))
{
    preflight.Open();
    using var version=new MySqlCommand("SELECT VERSION()",preflight);
    string server=Convert.ToString(version.ExecuteScalar())??"";
    if(!Regex.IsMatch(server,@"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("This integration requires MySQL 8.4.13.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)
        throw new InvalidOperationException("The audit schema must be newly created and empty; no reset or reuse is permitted.");
}
string root=Path.GetFullPath(Path.Combine("artifacts","native-production-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0) ||
   GmPanelRates.FreeTickets || GmPanelRates.UnlimitedEntries || GmPanelRates.FreeFatigue)
    throw new InvalidOperationException("Expected fresh MySQL storage and unmodified entry rules.");

int checks=0;
void Check(bool ok,string label)
{
    if(!ok) throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}

var table=new ChannelTable(ChannelTable.DefaultScript());
var game=new GameServer(cfg,store,log,table:table);
const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",flags)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",flags)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",flags,null,[typeof(CharRow),typeof(string)],null)!;
var inventoryMethod=typeof(CharStore).GetMethod("WithInventory",BindingFlags.Static|BindingFlags.NonPublic,null,[typeof(string),typeof(List<(int,long,long)>)],null)!;
int sequence=0;
CharStore Reload()=>new(cfg,log,root);
CharRow Durable(GameSession s)=>Reload().FindCharacter(s.Selected!.Id)!;
long Count(CharRow row,long id)=>CharStore.GetInventory(row).Where(i=>i.ItemId==id).Sum(i=>i.Count);
GameSession Role(uint town,uint area,int level,bool quest,int money,int input)
{
    string account="prodaudit"+(++sequence);
    if(!store.CreateAccount(account,"synthetic-production-audit-only"))throw new InvalidOperationException("fixture account");
    var row=store.CreateCharacter(account,"生产审"+sequence,0,0,0)
        ?? throw new InvalidOperationException("fixture character");
    row=store.SetLevel(account,row.Id,level)!;
    row=store.SetTutorialFinished(account,row.Id)!;
    // Seed only the synthetic source and preexisting output stack, in real
    // material cells. Keep the character's original independent state fields.
    var state=JsonNode.Parse(row.StateJson)!.AsObject();
    state["gold"]=money;
    state["completed_quests"]=quest?new JsonArray(3515):new JsonArray();
    var bag=CharStore.GetInventory(row);
    bag.RemoveAll(i=>i.Slot is 121 or 122 || i.ItemId is 3030 or 3134);
    if(input>0)bag.Add((121,3030L,input));
    bag.Add((122,3134L,7));
    string fixture=(string)inventoryMethod.Invoke(null,[state.ToJsonString(),bag])!;
    row=(CharRow?)commit.Invoke(store,[row,fixture])??throw new InvalidOperationException("fixture commit");
    var endpoint=table.Endpoints.First(e=>e.Def.Type==22);
    var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=town,Area=area,
        Stream=new MemoryStream(),GamePort=endpoint.Port,X=500,Y=230,Dir=5};
    if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("fixture session");
    Check(Durable(s)==row && Count(row,3030)==input && Count(row,3134)==7 &&
        CharStore.GetGold(row)==money,"fixture persisted in fresh MySQL: "+account);
    return s;
}
void Cleanup(GameSession s){online.TryRemove(s.Selected!.Id,out _);s.Stream!.Dispose();}
byte[] Body(ushort quantity)=>[0xc1,0x13,0x00,0x00,0x01,(byte)quantity,(byte)(quantity>>8),0,1];
byte[] Send(GameSession s,byte[] body)
{
    var stream=(MemoryStream)s.Stream!;stream.SetLength(0);stream.Position=0;
    ((Task)dispatch.Invoke(game,[stream,s,"synthetic-production-mysql",(ushort)25,body,null,null])!).GetAwaiter().GetResult();
    stream.Position=0;
    var replies=new List<byte[]>();
    while(stream.Position<stream.Length)
    {
        var raw=Wire.ReadServerFrameAsync(stream,CancellationToken.None).GetAwaiter().GetResult();
        if(raw[0]==1 && BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1))==25)
            replies.Add(raw[16..]);
    }
    return replies.Single();
}
bool ExactAck(byte[] ack,ushort qty)
{
    // 2 debit rows, ordinary panel + one reward container, 153-byte item:
    // the reward count must be this purchase delta rather than the stack total.
    return ack.Length==2+14+3+153 && ack[0]==1 && ack[1]==2 &&
        ack[2]==0 && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(3))==121 &&
        BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(5))==qty &&
        ack[9]==0 && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(10))==0 &&
        BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(12))==50u*qty &&
        ack.AsSpan(16,3).SequenceEqual(new byte[]{0,1,0}) &&
        BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(19))==122 &&
        BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(21))==3134 &&
        BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(25))==qty;
}
void Reject(GameSession s,byte[] body,string label)
{
    var before=Durable(s);
    var ack=Send(s,body);
    Check(ack.Length>0 && ack[0]==0 && Durable(s)==before &&
        store.FindCharacter(before.Id)==before,label+" no successful ACK or durable mutation");
}
void Positive(uint town,uint area,ushort qty,string name)
{
    var s=Role(town,area,63,town==6,1000,2*qty);
    try
    {
        var original=Durable(s);
        byte[] request=Body(qty);
        for(int n=1;n<=2;n++)
        {
            var ack=Send(s,request);
            var saved=Durable(s);
            Check(ExactAck(ack,qty),name+" exact C25 debit rows and output delta "+n);
            Check(saved==s.Selected && store.FindCharacter(saved.Id)==saved &&
                CharStore.GetGold(saved)==1000-50*qty*n && Count(saved,3030)==qty*(2-n) &&
                Count(saved,3134)==7+qty*n && saved.Id==original.Id,
                name+" durable single/batch output and cost "+n);
        }
        // C25 has no request nonce: a repeated valid purchase spends again.
        // Once its material is exhausted, the same bytes must be rejected.
        Reject(s,request,name+" repeated request after material exhausted");
        var winner=Durable(s);
        s.Selected=original; // stale in-flight snapshot, same registered session
        Reject(s,request,name+" stale snapshot cannot republish spent material");
        s.Selected=winner;
    }
    finally{Cleanup(s);}
}
Positive(40,0,1,"Roger single");
Positive(40,3,3,"Roger batch");
Positive(6,0,1,"Melvin single");
Positive(6,0,3,"Melvin batch");
foreach(var item in new (uint Town,uint Area,int Level,bool Quest,int Gold,int Input,string Label)[]
{
    (40,1,100,true,1000,3,"Roger wrong area"),
    (6,1,100,true,1000,3,"Melvin wrong Gent phase"),
    (6,0,62,true,1000,3,"Melvin below area level"),
    (6,0,100,false,1000,3,"Melvin missing region quest"),
    (6,0,63,true,1000,2,"Melvin insufficient materials"),
    (40,0,100,true,149,3,"Roger insufficient gold"),
})
{
    var s=Role(item.Town,item.Area,item.Level,item.Quest,item.Gold,item.Input);
    try{Reject(s,Body(3),item.Label);}finally{Cleanup(s);}
}
var malformed=Role(6,0,63,true,1000,3);
try
{
    var bad=Body(3);bad[8]=0;
    Reject(malformed,bad,"invalid mode1 tail");
    Reject(malformed,Body(0),"zero quantity");
}
finally{Cleanup(malformed);}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "isolated MySQL world validates, no local persistence fallback");
Console.WriteLine($"Native material production MySQL: {checks} assertions passed (C25 dispatch and real MySQL; no original client or listener).");
