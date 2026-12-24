using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using FreshRoot;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var catalog=BattlePassCatalog.Value;
long today=(DateTimeOffset.UtcNow.ToUnixTimeSeconds()+7200)/86400;
long week=today-today%7;
const string account="synthetic-pass-clock";
int checks=0, failures=0;
void Check(bool ok,string label)
{
    checks++;
    if(!ok) failures++;
    Console.WriteLine((ok?"PASS ":"FAIL ")+label);
}
static string Snapshot(CharStore.BattlePassState value)=>JsonSerializer.Serialize(value);
List<CharStore.BattlePassMissionRow> Rows(IEnumerable<int> ids)=>ids.Select(id=>new CharStore.BattlePassMissionRow{Id=id}).ToList();
CharStore.BattlePassState Fixture(long day,long lastLogin)
{
    long w=day-day%7;
    return new()
    {
        AccountId=account,Revision=5,Day=day,LastLoginDay=lastLogin,
        Week=w,AnchorDay=w,WeeklyAnchor=w,
        Daily=Rows(catalog.Daily[(int)((day-w)%catalog.Daily.Length)]),
        Weekly=Rows(catalog.Weekly[0]),Seasonal=Rows(catalog.Seasonal)
    };
}
CharStore.BattlePassMissionRow Win(CharStore.BattlePassState pass)=>pass.Daily.Single(m=>m.Id==1);
var role=new CharRow(1,account,0,"synthetic",100,0,"{\"inventory\":[],\"cera\":0}");
var session=new GameSession{Selected=role,Account=account,DungeonEnteredAt=DateTimeOffset.UtcNow,
    DungeonId=1,Phase="Dungeon",SpecialRunKind=0,SettlementStarted=true,SettlementPublished=true};
var store=(CharStore)RuntimeHelpers.GetUninitializedObject(typeof(CharStore));
if(store.PostgresUp || typeof(CharStore).GetField("_gate",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(store)!=null)
    throw new InvalidOperationException("Only the explicitly uninitialized no-database boundary is permitted.");
bool ReachesSaveBoundary(CharStore.BattlePassState pass,out bool rejected)
{
    rejected=false;
    try {rejected=store.SaveBattlePass(role,pass)==null;return false;}
    catch(ArgumentNullException e) when(e.StackTrace?.Contains("FreshRoot.CharStore.SaveBattlePass",StringComparison.Ordinal)==true)
    {return true;}
}

Check(catalog.Seasonal.Length==32 && catalog.WeeklyClaimLimit==3 &&
    BattlePassCatalog.MissionById(1) is {Type:0,Required:2,Exp:200},"保留当前赛季32项、真实周领取上限与通关任务规则");
foreach(var (day,lastLogin,label) in new[]{(today+2,today,"面板日期在未来"),(today,today+2,"登录日期在未来")})
{
    var pass=Fixture(day,lastLogin);
    string before=Snapshot(pass);
    Check(!GameServer.ApplyCommittedPassFact(pass,0,1,-1) && Snapshot(pass)==before,
        label+"：真实交易进度事实拒绝且完全不修改");
    pass=Fixture(day,lastLogin);before=Snapshot(pass);
    Check(!GameServer.ApplyPassClear(pass,session,0,proper:true) && Snapshot(pass)==before,
        label+"：真实通关事实拒绝且不写通关回执");
    pass=Fixture(day,lastLogin);before=Snapshot(pass);
    Check(!GameServer.PlanBattlePassPurchase(pass,false) && Snapshot(pass)==before,
        label+"：购买资格仍拒绝且不修改");
    // This is a synthetic proposed claim, not a live character or database.
    // An invalid period must never reach the original persistence lock.
    pass.Level=100;pass.Experience=10000;pass.Claimed[0]=1;
    before=Snapshot(pass);string roleBefore=role.StateJson;
    bool attempted=ReachesSaveBoundary(pass,out bool rejected);
    Check(!attempted && rejected && Snapshot(pass)==before && role.StateJson==roleBefore,
        label+"：含领取位与经验的提议状态在持久化之前被拒绝");
}
var current=Fixture(today,today);
var refresh=typeof(GameServer).GetMethod("BattlePassRefresh",BindingFlags.Static|BindingFlags.NonPublic)!;
string unchanged=Snapshot(current);
Check(refresh.Invoke(null,[current]) is false && Snapshot(current)==unchanged,"同日未变时原刷新返回false是合法状态");
Check(GameServer.ApplyCommittedPassFact(current,0,1,-1)&&Win(current).Count==1&&!Win(current).Ready,
    "合法同日仍可通过真实交易路径增加一次通关");
Check(GameServer.ApplyCommittedPassFact(current,0,1,-1)&&Win(current).Count==2&&Win(current).Ready,
    "合法同日仍可达到原任务上限");
Check(!GameServer.ApplyCommittedPassFact(current,0,1,-1)&&Win(current).Count==2,
    "同日达到上限不再增加");
var clear=Fixture(today,today);
Check(GameServer.ApplyPassClear(clear,session,0,proper:true)&&Win(clear).Count==1 &&
    clear.LastClearCharacter==role.Id&&clear.LastClearEntry==session.DungeonEnteredAt.UtcTicks,
    "同日原生结算仍增加通关并记录真实入场键");
Check(!GameServer.ApplyPassClear(clear,session,0,proper:true)&&Win(clear).Count==1,
    "原生结算同一入场回放仍不重复累加");
var purchase=Fixture(today,today);
Check(GameServer.PlanBattlePassPurchase(purchase,false)&&purchase.Premium,
    "合法同日仍允许原版高级资格购买");
Check(ReachesSaveBoundary(current,out _),"合法同日状态仍能达到既有存储提交边界");
var previous=Fixture(today-1,today-1);
Win(previous).Count=2;Win(previous).Ready=true;Win(previous).Claimed=true;
previous.Seasonal[0].Count=7;
Check(GameServer.ApplyCommittedPassFact(previous,0,1,-1)&&previous.Day==today &&
    previous.LastLoginDay==today&&Win(previous).Count==1&&!Win(previous).Claimed &&
    previous.Seasonal[0].Count==7,
    "跨越06:00正常刷新日常并保存首次事实，保留赛季进度");
Console.WriteLine($"{checks-failures}/{checks} 项生产战令条件与无数据库持久化边界断言；{failures}失败");
return failures==0?0:1;
