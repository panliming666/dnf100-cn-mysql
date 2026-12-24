using FreshRoot;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

int checks=0;
void Check(bool ok,string name)
{
    if(!ok)throw new Exception(name);
    checks++;
    Console.WriteLine("PASS "+name);
}
// Exercise the exact private production planners without a real account,
// character repository or database; leave all original visibility unchanged.
const BindingFlags Static=BindingFlags.Static|BindingFlags.NonPublic;
MethodInfo Method(string name)=>typeof(CharStore).GetMethod(name,Static)!;
Type accountType=typeof(CharStore).GetNestedType("AdventureAccount",BindingFlags.NonPublic)!;
var ctor=accountType.GetConstructors(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
    .Single(c=>c.GetParameters().Any(p=>p.Name=="SongWeek"));
object Account(string week,int earned)=>ctor.Invoke(ctor.GetParameters().Select(p=>
    p.Name=="SongWeek"?(object?)week:p.Name=="SongEarned"?earned:
    p.HasDefaultValue?p.DefaultValue:p.ParameterType.IsValueType?Activator.CreateInstance(p.ParameterType):null).ToArray());
string WeekOf(object a)=>(string)accountType.GetProperty("SongWeek")!.GetValue(a)!;
int EarnedOf(object a)=>(int)accountType.GetProperty("SongEarned")!.GetValue(a)!;
JsonObject Role(string week,int earned)=>new(){["raid_song_week"]=week,["raid_song_earned"]=earned};
(int Account,int Character) Counts(object a,JsonObject r,string week)=>
    ((int,int))Method("ReadSongCounts").Invoke(null,[a,r,week])!;
int Quota((int Account,int Character) counts,int amount)=>(int)Method("SongQuota").Invoke(null,[counts,amount])!;
object Book(object a,JsonObject r,string week,int count)=>Method("BookSongs").Invoke(null,[a,r,week,count])!;
(uint Item,uint Count)[] Filter((uint Item,uint Count)[] items,int count)=>
    ((uint,uint)[])Method("LimitSongs").Invoke(null,[items,count])!;

var now=new DateTimeOffset(2026,12,24,6,0,0,TimeSpan.FromHours(8));
string current=CharStore.DungeonCountsWeek(now),prior=CharStore.DungeonCountsWeek(now.AddSeconds(-1)),
    future=CharStore.DungeonCountsWeek(now.AddDays(7));
Check(current=="20261224" && prior=="20261217" && future=="20261231","Thursday 06:00 China boundary");
const uint song=CharStore.SongId;
(uint Item,uint Count)[] card=[(10306750,9),(song,150),(10309041,9),(song,40)];
var bareStore=(CharStore)RuntimeHelpers.GetUninitializedObject(typeof(CharStore));
var row=new CharRow(1,"synthetic",0,"test",100,0,"{}");
MethodInfo amount=typeof(CharStore).GetMethod("SongAmount",BindingFlags.Instance|BindingFlags.NonPublic)!;
foreach(var (a,r) in new[]{(Account(future,100),Role(current,75)),
    (Account(current,100),Role(future,75)),(Account(future,100),Role(future,75))})
{
    string before=r.ToJsonString(), accountWeek=WeekOf(a);int accountEarned=EarnedOf(a);
    var counts=Counts(a,r,current);
    Check(counts==(4000,650),"future account or role anchor exhausts both native views");
    Check(Quota(counts,190)==0,"future anchor grants no new weekly income");
    Check((int)amount.Invoke(bareStore,[row,r,a,current,190])! ==0,
        "actual award planner blocks before consulting holding storage");
    Check(Filter(card,0).SequenceEqual(new (uint,uint)[]{(10306750,9),(10309041,9)}),
        "future filter keeps every other card reward");
    var same=Book(a,r,current,0);
    Check(ReferenceEquals(same,a) && r.ToJsonString()==before &&
        WeekOf(a)==accountWeek && EarnedOf(a)==accountEarned,"zero new accrual does not rewrite either future anchor");
}
var exhausted=Account(current,4000);var exhaustedRole=Role(current,650);
Check(Counts(exhausted,exhaustedRole,current)==(4000,650) &&
    Quota(Counts(exhausted,exhaustedRole,current),200)==0,"original same-week cap");
Check(Quota(Counts(Account(current,3995),Role(current,10),current),100)==5,"original account cap");
Check(Quota(Counts(Account(current,100),Role(current,647),current),100)==3,"original role cap");
Check(Quota(Counts(Account(current,100),Role(current,20),current),10)==10,"original actual requested amount");
Check(Quota(Counts(Account(current,100),Role(current,20),current),0)==0,"no negative or zero earning");
Check(Counts(Account(prior,4000),Role(prior,650),current)==(0,0),"genuine next week resets both");
Check(Counts(Account(current,200),Role(prior,650),current)==(200,0),"old role preserves current account usage");
Check(Counts(Account(prior,4000),Role(current,50),current)==(0,50),"old account preserves current role usage");
Check(Counts(Account("",0),new JsonObject(),current)==(0,0),"undated initial state unchanged");
Check(Counts(Account(future,100),Role(future,75),future)==(100,75),"clock restored reads real saved usage");
var realAccount=Account(current,3995);var realRole=Role(current,120);
int grant=Quota(Counts(realAccount,realRole,current),190);
var booked=Book(realAccount,realRole,current,grant);
Check(EarnedOf(booked)==4000 && WeekOf(booked)==current && EarnedOf(realAccount)==3995 &&
    realRole["raid_song_earned"]!.GetValue<int>()==125,"normal booking increments exact private candidate");
Check(Filter(card,5).SequenceEqual(new (uint,uint)[]{(10306750,9),(song,5),(10309041,9)}),
    "partial income clamp preserves reward order and no extra rows");

// Original already-booked card remains an exact receipt even when the
// current week is in the past. Wrong payout cannot consume its receipt.
var pending=Role(future,150);string key=CharStore.RaidCardKey(now);
pending[CharStore.RaidQueue]=new JsonObject {
    [key]=JsonSerializer.SerializeToNode(new {Dungeon=5003u,Gold=0,
        Items=new uint[][]{[song,150],[10306750,9]},ReservedSongs=150,MissionWeek=0,PrivilegeSource=0})
};
var consume=Method("ConsumeRaidCard");
Check(!(bool)consume.Invoke(null,[pending,key,new List<(long,long)>{(song,149),(10306750,9)},0])!,
    "wrong reserved payout fails");
Check(pending[CharStore.RaidQueue]![key]!=null,"wrong payout retains existing receipt");
Check((bool)consume.Invoke(null,[pending,key,new List<(long,long)>{(song,150),(10306750,9)},0])!,
    "already reserved exact payout receipt remains consumable");
Check(pending[CharStore.RaidQueue]==null && pending["raid_song_week"]!.GetValue<string>()==future &&
    pending["raid_song_earned"]!.GetValue<int>()==150,"existing receipt closes without rebooking future income");
Console.WriteLine($"原版团本材料每周收入时间边界回归通过: {checks}");
