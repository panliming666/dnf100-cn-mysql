using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

// Use only a fresh, disposable local schema; never modify player saves.
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
if(args is ["--conditions-only"])
{
    const uint parentId=3729, childId=3763;
    int conditions=0;
    void Assert(bool ok,string name)
    {
        if(!ok)throw new InvalidOperationException("FAIL "+name);
        conditions++;
        Console.WriteLine("PASS "+name);
    }
    CharRow Fixture(bool met=true,int shortage=-1,bool previous=true,bool activated=true,bool finished=false)
    {
        var inventory=new JsonArray();
        for(int i=0;i<4;i++)inventory.Add(new JsonArray(363+i,3033+i,i==shortage?199:200));
        var completed=new JsonArray(3710);
        if(previous)completed.Add(3762);
        if(finished)completed.Add(3763);
        var active=new JsonArray((int)parentId);
        if(activated)active.Add((int)childId);
        var state=new JsonObject
        {
            ["inventory"]=inventory,
            ["completed_quests"]=completed,
            ["accepted_quests"]=active,
            ["npc_quest_ready"]=new JsonObject {["3763"]=met}
        };
        return new CharRow(1,"fixture",0,"fixture",81,0,state.ToJsonString());
    }
    var ready=Fixture();
    Assert(LevelStory.EventStep(childId)&&NpcQuests.Eligible(ready,childId)&&CharStore.QuestRemaining(ready,childId)==0,
        "真实生产事件分类、顺序与NPC材料目标全部满足");
    for(int i=0;i<4;i++)
        Assert(CharStore.QuestRemaining(Fixture(shortage:i),childId)>0,"分别缺少第"+(i+1)+"种晶块时不能完成");
    Assert(CharStore.QuestRemaining(Fixture(met:false),childId)>0,"四种晶块足量但未对话仍不能完成");
    Assert(!NpcQuests.Eligible(Fixture(previous:false),childId),"未完成3762时拒绝越序对话");
    Assert(!NpcQuests.Eligible(Fixture(activated:false),childId),"未激活3763时拒绝对话");
    Assert(!NpcQuests.Eligible(Fixture(finished:true),childId),"重复触发已完成3763时拒绝");
    Assert(!EpicQuests.QuestClearReady(ready,parentId)&&EpicQuests.QuestClearReady(Fixture(finished:true),parentId),
        "真实父任务完成条件只认两个已提交的子步骤");
    Console.WriteLine($"PASS {conditions} 项真实生产条件断言（无数据库、无客户端）");
    return;
}
var cfg=new AppConfig();
var db=new MySqlConnectionStringBuilder(MySqlNativeStorage.Connection(cfg));
if(db.Server!="127.0.0.1"||db.Port!=33360||!Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$"))
    throw new InvalidOperationException("Only a dedicated fresh local audit schema is allowed.");
string output=Path.Combine("artifacts","quest-event-regression",db.Database);
Directory.CreateDirectory(output);
var log=new FileLog(output);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,output);
if(store.Counts()!=(0,0))throw new InvalidOperationException("Fresh empty schema required.");
var game=new GameServer(cfg,store,log);
var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(game)!;
var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",BindingFlags.Instance|BindingFlags.NonPublic)!;
var commit=typeof(CharStore).GetMethod("CommitCharacterState",BindingFlags.Instance|BindingFlags.NonPublic,null,[typeof(CharRow),typeof(string)],null)!;
var withInventory=typeof(CharStore).GetMethod("WithInventory",BindingFlags.Static|BindingFlags.NonPublic)!;
int checks=0;
void Check(bool ok,string reason)
{
    if(!ok)throw new InvalidOperationException("FAIL "+reason);
    checks++;
    Console.WriteLine("PASS "+reason);
}
const uint parent=3729, first=3762, child=3763;
const long reward=10164775;
long Qty(CharRow row,long id)=>CharStore.GetInventory(row).Where(i=>i.ItemId==id).Sum(i=>i.Count);
CharRow Reload(GameSession s)=>new CharStore(cfg,log,output).FindCharacter(s.Selected!.Id)!;
void Save(GameSession s,string state)
{
    s.Selected=(CharRow?)commit.Invoke(store,[s.Selected,state])??throw new InvalidOperationException("fixture commit rejected");
    s.AcceptedQuests.Clear();
    s.AcceptedQuests.AddRange(CharStore.GetAcceptedQuests(s.Selected));
    s.Roster=store.ListCharacters(s.Account!);
}
void Cubes(GameSession s,int last)
{
    var inventory=CharStore.GetInventory(s.Selected!).Where(i=>i.ItemId is <3033 or >3036).ToList();
    for(int i=0;i<4;i++)inventory.Add((363+i,3033+i,i==3?last:203));
    Save(s,(string)withInventory.Invoke(null,[s.Selected!.StateJson,inventory])!);
}
GameSession Role(string label)
{
    string account="event"+label;
    if(!store.CreateAccount(account,"fixture-only"))throw new InvalidOperationException("fixture account");
    var row=store.CreateCharacter(account,"事件"+label,0,0,0)!;
    row=store.SetLevel(account,row.Id,81)!;
    var s=new GameSession {Authed=true,Account=account,Selected=row,Roster=store.ListCharacters(account),Stream=new MemoryStream(),Phase="Town",Town=14,Area=0,GamePort=10019};
    online.TryAdd(row.Id,s);
    var state=JsonNode.Parse(row.StateJson)!.AsObject();
    state["completed_quests"]=new JsonArray(3710);
    state["accepted_quests"]=new JsonArray((int)parent,(int)first);
    Save(s,state.ToJsonString());
    return s;
}
async Task<bool> Send(GameSession s,ushort op,uint quest)
{
    byte[] body=new byte[6];
    body[0]=(byte)op;
    BitConverter.GetBytes((ushort)quest).CopyTo(body,2);
    if(op==34)BitConverter.GetBytes(ushort.MaxValue).CopyTo(body,4);
    var memory=(MemoryStream)s.Stream!;
    memory.SetLength(0);
    memory.Position=0;
    await (Task)dispatch.Invoke(game,[s.Stream,s,"synthetic-event",op,body,null,null])!;
    memory.Position=0;
    var replies=new List<byte[]>();
    while(memory.Position<memory.Length)
    {
        var raw=await Wire.ReadServerFrameAsync(memory,CancellationToken.None);
        if(raw[0]==1&&BitConverter.ToUInt16(raw,1)==op)replies.Add(raw[16..]);
    }
    return replies.Count>0&&replies.Last()[0]==1;
}
var player=Role("a");
Cubes(player,199);
var original=player.Selected!;
Check(!await Send(player,33,child)&&Reload(player).StateJson==original.StateJson,"未轮到3763不能对话或扣款");
Check(await Send(player,33,first)&&!CharStore.GetCompletedQuests(player.Selected!).Contains(first),"3762仍不自动交付");
Check(await Send(player,34,first)&&EpicQuests.NextStep(parent,CharStore.GetCompletedQuests(player.Selected!))==child,"正常交付3762后才进入3763");
player.Town=1;player.Area=1;
var beforeWrong=player.Selected!;
Check(!await Send(player,33,child)&&Reload(player).StateJson==beforeWrong.StateJson,"错误城镇NPC对话无效");
player.Town=14;player.Area=0;
Check(await Send(player,33,child)&&!CharStore.GetCompletedQuests(player.Selected!).Contains(child),"有效对话但缺一种晶块仍不能完成");
Check(Qty(player.Selected!,3033)==203&&Qty(player.Selected!,3036)==199&&Qty(player.Selected!,reward)==0,"不足不扣其他三种、不发父任务奖励");
Cubes(player,203);
Check(await Send(player,33,child)&&CharStore.GetCompletedQuests(player.Selected!).Contains(child),"合法对话和四色材料自动完成3763");
Check(Enumerable.Range(3033,4).All(i=>Qty(Reload(player),i)==3),"真实保存扣除每种200");
Check(!CharStore.GetCompletedQuests(Reload(player)).Contains(parent)&&Qty(Reload(player),reward)==0,"父任务仍需正常交付");
var afterChild=Reload(player);
Check(!await Send(player,33,child)&&Reload(player).StateJson==afterChild.StateJson,"重复触发子步骤不会再次扣晶块");
Check(await Send(player,34,parent)&&CharStore.GetCompletedQuests(Reload(player)).Contains(parent)&&Qty(Reload(player),reward)==1,"正常父任务交付只发一次原奖励");
var afterParent=Reload(player);
Check(!await Send(player,34,parent)&&Reload(player).StateJson==afterParent.StateJson,"重复交父任务不再扣材料或发奖励");
Console.WriteLine($"PASS {checks} 项实际 C33/C34 服务端及隔离MySQL回归");
