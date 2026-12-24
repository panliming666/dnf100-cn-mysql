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
GameSession Role(uint town,uint area,int level,bool quest,int money,int input,
    int source=3030,int output=3134,int firstStack=0)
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
    bag.RemoveAll(i=>i.Slot is 121 or 122 || (firstStack>0 && i.Slot==123) ||
        i.ItemId==source || i.ItemId==output);
    if(firstStack>0)
    {
        if(firstStack>=input)throw new InvalidOperationException("fixture split");
        bag.Add((121,source,firstStack));
        bag.Add((123,source,input-firstStack));
    }
    else if(input>0)bag.Add((121,source,input));
    bag.Add((122,output,7));
    string fixture=(string)inventoryMethod.Invoke(null,[state.ToJsonString(),bag])!;
    row=(CharRow?)commit.Invoke(store,[row,fixture])??throw new InvalidOperationException("fixture commit");
    var endpoint=table.Endpoints.First(e=>e.Def.Type==22);
    var s=new GameSession{Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),
        AcceptedQuests=CharStore.GetAcceptedQuests(row),Phase="Town",Town=town,Area=area,
        Stream=new MemoryStream(),GamePort=endpoint.Port,X=500,Y=230,Dir=5};
    if(!online.TryAdd(row.Id,s))throw new InvalidOperationException("fixture session");
    Check(Durable(s)==row && Count(row,source)==input && Count(row,output)==7 &&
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
// The current embedded product20 export is the oracle for these independent
// vectors. Do not generate expected fees/products by calling the planner.
var vectors=new List<(uint Recipe,int Source,int Required,int Price,int Output)>();
int[] sources=[3030,3028,3142,3027,3151,3156],outputs=[3134,3138,3143,3147,3152,3157],
    prices=[50,200,1000,1400];
for(int g=0;g<6;g++)
    for(int j=0;j<4;j++)
        vectors.Add(((uint)(5057+4*g+j),sources[g],1,prices[j],outputs[g]+j));
vectors.AddRange(new (uint,int,int,int,int)[]{(5081,3021,1,1000,3168),(5082,3022,1,1000,3169),
    (5083,3023,1,1000,3172),(5084,3020,1,1000,3173),(5085,3019,1,1000,3174),
    (5101,3228,10,1500,3241),(5102,3241,10,2500,3240)});
const BindingFlags staticMethods=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
var shops=typeof(CharStore).Assembly.GetType("FreshRoot.LevelShops",true)!;
var catalog=shops.GetMethod("RogerProduct",staticMethods)!;
var capacity=typeof(CharStore).GetMethod("StackCapacity",staticMethods)!;
var separate=typeof(CharStore).GetMethod("SeparateCopies",staticMethods)!;
var allIds=vectors.SelectMany(v=>new[]{v.Source,v.Output}).Distinct().ToArray();
Check(vectors.Count==31 && allIds.Length==43 && vectors.All(v=>
{
    var rule=catalog.Invoke(null,[v.Recipe]);
    return rule!=null && (int)rule.GetType().GetProperty("Ingredient")!.GetValue(rule)! == v.Source &&
        (int)rule.GetType().GetProperty("Required")!.GetValue(rule)! == v.Required &&
        (int)rule.GetType().GetProperty("Gold")!.GetValue(rule)! == v.Price &&
        (int)rule.GetType().GetProperty("Result")!.GetValue(rule)! == v.Output;
}),"31 independent original recipe vectors agree with production catalog");
Check(allIds.All(id=>CharStore.CategoryRange(id).Start==121 &&
    Convert.ToInt64(capacity.Invoke(null,[Convert.ChangeType(id,capacity.GetParameters()[0].ParameterType)]))==int.MaxValue &&
    !(bool)separate.Invoke(null,[(long)id])!),"43 actual product20 material classes and stack capacities");

// MySQL has a single world CAS revision rather than a CharRow revision.
long Revision()
{
    using var sql=new MySqlConnection(connection);
    sql.Open();
    using var q=new MySqlCommand("SELECT revision FROM cn100_world WHERE singleton=1",sql);
    return Convert.ToInt64(q.ExecuteScalar());
}
byte[] RecipeBody(uint recipe,ushort qty)
{
    byte[] body=Body(qty);
    BinaryPrimitives.WriteUInt32LittleEndian(body,recipe);
    return body;
}
bool VectorAck(byte[] ack,ushort qty,int output,List<(int Slot,long Debit)> debits)
{
    if(ack.Length!=2+7*debits.Count+3+153 || ack[0]!=1 || ack[1]!=debits.Count)return false;
    int at=2;
    foreach(var d in debits)
    {
        if(ack[at]!=0 || BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(at+1))!=d.Slot ||
            BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(at+3))!=d.Debit)return false;
        at+=7;
    }
    if(!ack.AsSpan(at,3).SequenceEqual(new byte[]{0,1,0}))return false;
    at+=3;
    return BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(at))==122 &&
        BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(at+2))==output &&
        BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(at+6))==qty;
}
void RejectUnchanged(GameSession session,byte[] body,string label)
{
    var old=Durable(session);
    long revision=Revision();
    byte[] ack=Send(session,body);
    Check(ack.Length>0 && ack[0]==0 && Durable(session)==old &&
        store.FindCharacter(old.Id)==old && Revision()==revision,label+" rejected with no world write");
}
var requestReader=typeof(CharStore).Assembly.GetType("FreshRoot.RogerProduction",true)!
    .GetMethod("Read",staticMethods)!;
var commitProduct=typeof(CharStore).GetMethod("CommitRogerProduct",flags)!;
foreach(var v in vectors.Where(v=>v.Recipe!=5057))
{
    // Four transactions per role: each NPC single and batch. The two
    // ten-material recipes start with split stacks to exercise debit rows.
    var s=Role(40,0,63,true,8*v.Price+17,8*v.Required,v.Source,v.Output,
        v.Required==10?5:0);
    try
    {
        var original=Durable(s);
        foreach(var entry in new (uint Town,uint Area,ushort Quantity,string Npc)[]
            {(40,0,1,"Roger"),(40,3,3,"Roger"),(6,0,1,"Melvin"),(6,0,3,"Melvin")})
        {
            s.Town=entry.Town;s.Area=entry.Area;
            var before=Durable(s);
            long revision=Revision();
            long remaining=entry.Quantity*v.Required;
            var debits=new List<(int Slot,long Debit)>();
            foreach(var i in CharStore.GetInventory(before).Where(i=>i.ItemId==v.Source).OrderBy(i=>i.Slot))
            {
                long take=Math.Min(i.Count,remaining);
                if(take>0)debits.Add((i.Slot,take));
                remaining-=take;
            }
            if(remaining!=0)throw new InvalidOperationException("test input shortage");
            debits.Add((0,entry.Quantity*v.Price));
            byte[] ack=Send(s,RecipeBody(v.Recipe,entry.Quantity));
            var after=Durable(s);
            var beforeOthers=CharStore.GetInventory(before).Where(i=>i.ItemId!=v.Source && i.ItemId!=v.Output).OrderBy(i=>i.Slot);
            var afterOthers=CharStore.GetInventory(after).Where(i=>i.ItemId!=v.Source && i.ItemId!=v.Output).OrderBy(i=>i.Slot);
            Check(VectorAck(ack,entry.Quantity,v.Output,debits) && after==s.Selected &&
                after==store.FindCharacter(before.Id) && after.Id==original.Id &&
                Revision()==revision+1 && CharStore.GetGold(after)==CharStore.GetGold(before)-entry.Quantity*v.Price &&
                Count(after,v.Source)==Count(before,v.Source)-entry.Quantity*v.Required &&
                Count(after,v.Output)==Count(before,v.Output)+entry.Quantity &&
                CharStore.GetInventory(after).Single(i=>i.ItemId==v.Output).Slot==122 &&
                beforeOthers.SequenceEqual(afterOthers),
                $"recipe {v.Recipe} {entry.Npc} qty {entry.Quantity}: exact debit/ACK/stack and one durable CAS");
        }
        RejectUnchanged(s,RecipeBody(v.Recipe,1),$"recipe {v.Recipe} exhausted input");
        if(v.Required==10)
        {
            var winner=Durable(s);
            long revision=Revision();
            var request=requestReader.Invoke(null,[RecipeBody(v.Recipe,1)])!;
            object?[] invokeArgs=[original,6u,0u,request,null,string.Empty];
            var stale=commitProduct.Invoke(store,invokeArgs);
            Check(stale==null && invokeArgs[4]==null && Durable(s)==winner &&
                store.FindCharacter(winner.Id)==winner && Revision()==revision,
                $"recipe {v.Recipe} stale native transaction cannot commit");
        }
    }
    finally{Cleanup(s);}
    if(v.Required==10)
    {
        var shortInput=Role(40,0,63,true,v.Price,v.Required-1,v.Source,v.Output);
        try{RejectUnchanged(shortInput,RecipeBody(v.Recipe,1),$"recipe {v.Recipe} nine of ten input");}
        finally{Cleanup(shortInput);}
        var shortGold=Role(6,0,63,true,v.Price-1,v.Required,v.Source,v.Output);
        try{RejectUnchanged(shortGold,RecipeBody(v.Recipe,1),$"recipe {v.Recipe} gold short by one");}
        finally{Cleanup(shortGold);}
    }
}
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "isolated MySQL world validates, no local persistence fallback");
Console.WriteLine($"Native material production MySQL: {checks} assertions passed (C25 dispatch and real MySQL; no original client or listener).");
