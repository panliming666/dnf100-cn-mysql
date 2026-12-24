using FreshRoot;
using System.Text.Json.Nodes;
using System.Runtime.CompilerServices;

int checks=0;
void Check(bool ok,string name)
{
    if(!ok)throw new Exception(name);
    checks++;
    Console.WriteLine("PASS "+name);
}
var now=new DateTimeOffset(2026,12,26,9,0,0,TimeSpan.FromHours(8));
const uint dungeon=530;
const long material=10161610, extraTicket=10306646, freePass=10306648;
var empty=new CharRow(1,"daybreak_clock_test",0,"test",95,0,"{}");
var usedSlots=new HashSet<int>();
int Slot(long item)
{
    var range=CharStore.BagRange(empty,item);
    int slot=Enumerable.Range(range.Start,range.End-range.Start+1).First(usedSlots.Add);
    return slot;
}
int materialSlot=Slot(material),ticketSlot=Slot(extraTicket),ticket2Slot=Slot(extraTicket),passSlot=Slot(freePass);
var rule=EpicQuests.DungeonEntry(dungeon);
Check(rule!=null && rule.Dungeon==530 && rule.Min==95 && rule.Difficulty==3 &&
    rule.Fatigue==8 && rule.Cost.SequenceEqual(new[]{10161610,20}) &&
    rule.Mazes.Any(m=>m.Quest==0),"real 530 entry rule");
var activities=new ActivityControl(Path.Combine(Path.GetTempPath(),"daybreak-clock-"+Guid.NewGuid().ToString("N")));
// Only call the production pure planner. No connection, account storage or
// initialized repository is used by its ordinary dungeon planning branch.
var store=(CharStore)RuntimeHelpers.GetUninitializedObject(typeof(CharStore));
CharRow Role(DateTimeOffset stamp,int spent,int extra,bool pass=false,int materialCount=100,int fatigue=56)
{
    var bag=new JsonArray(new JsonArray(ticketSlot,extraTicket,1),new JsonArray(ticket2Slot,extraTicket,1));
    if(materialCount>0)bag.Add(new JsonArray(materialSlot,material,materialCount));
    if(pass)bag.Add(new JsonArray(passSlot,freePass,1));
    var root=new JsonObject {
        ["daybreak_day"]=CharStore.DungeonCountsDay(stamp),
        ["daybreak_spent"]=spent,["daybreak_extra"]=extra,
        ["daybreak_ticket_after"]=now.AddSeconds(-20).ToUnixTimeMilliseconds(),
        ["fatigue_day"]=CharStore.FatigueDay(now),["fatigue"]=fatigue,
        ["inventory"]=bag
    };
    return empty with {StateJson=root.ToJsonString()};
}
CharRow? Plan(CharRow row,DateTimeOffset at)=>store.PlanQuestDungeon(row,dungeon,3,rule,activities,at);
long Held(CharRow row,long item)=>CharStore.GetInventory(row).Where(x=>x.ItemId==item).Sum(x=>x.Count);
int Int(CharRow row,string key)=>JsonNode.Parse(row.StateJson)![key]!.GetValue<int>();
string Stamp(CharRow row)=>JsonNode.Parse(row.StateJson)!["daybreak_day"]!.GetValue<string>();
long Cooldown(CharRow row)=>JsonNode.Parse(row.StateJson)!["daybreak_ticket_after"]!.GetValue<long>();
using(var normal=new GmPanelRates.Scope(new GmPanelRates.Rules()))
{
    var future=Role(now.AddDays(1),2,0,pass:true);
    string before=future.StateJson;
    Check(Plan(future,now)==null,"future stamp denies real dungeon admission");
    Check(CharStore.PlanAddDaybreakEntry(future,(ushort)ticketSlot,now)==null,"future stamp denies extra ticket");
    Check(future.StateJson==before && Held(future,material)==100 && Held(future,freePass)==1 &&
        Held(future,extraTicket)==2 && Int(future,"fatigue")==56 && Cooldown(future)<now.ToUnixTimeMilliseconds(),
        "future rejection leaves material/pass/ticket/fatigue/cooldown");
    Check(Plan(future,now.AddDays(1))==null,"restored clock preserves original spent cap");

    var baseRole=Role(now,0,0);
    var first=Plan(baseRole,now)??throw new Exception("first admission rejected");
    Check(Int(first,"daybreak_spent")==1 && Held(first,material)==80 && Int(first,"fatigue")==48,
        "first normal use charges exactly material and fatigue");
    var second=Plan(first,now)??throw new Exception("second admission rejected");
    Check(Int(second,"daybreak_spent")==2 && Held(second,material)==60 && Int(second,"fatigue")==40,
        "second normal use");
    Check(Plan(second,now)==null,"third normal admission fails");
    var ticket=CharStore.PlanAddDaybreakEntry(second,(ushort)ticketSlot,now);
    Check(ticket!=null,"legitimate additional use plan");
    var withExtra=second with {StateJson=ticket!};
    Check(Int(withExtra,"daybreak_spent")==2 && Int(withExtra,"daybreak_extra")==1 &&
        Held(withExtra,extraTicket)==1 && Cooldown(withExtra)==now.AddSeconds(10).ToUnixTimeMilliseconds(),
        "legitimate extra ticket increments allowance without resetting spent count");
    Check(CharStore.PlanAddDaybreakEntry(withExtra,(ushort)ticket2Slot,now.AddSeconds(9))==null,"existing cooldown remains");
    Check(CharStore.PlanAddDaybreakEntry(withExtra,(ushort)ticket2Slot,now.AddSeconds(10))!=null,"existing cooldown expires at 10s");
    var third=Plan(withExtra,now)??throw new Exception("paid extra admission rejected");
    Check(Int(third,"daybreak_spent")==3 && Int(third,"daybreak_extra")==1 &&
        Held(third,material)==40 && Int(third,"fatigue")==32,"paid extra admission");
    Check(Plan(third,now)==null,"extra count cannot be reused");

    var previous=Role(now.AddDays(-1),4,2);
    var reset=Plan(previous,now)??throw new Exception("next day rejected");
    Check(Stamp(reset)==CharStore.DungeonCountsDay(now) && Int(reset,"daybreak_spent")==1 &&
        Int(reset,"daybreak_extra")==0,"normal next day resets previous paid allowance");
    var resetTicket=CharStore.PlanAddDaybreakEntry(previous,(ushort)ticketSlot,now);
    Check(resetTicket!=null && Int(previous with {StateJson=resetTicket!},"daybreak_spent")==0 &&
        Int(previous with {StateJson=resetTicket!},"daybreak_extra")==1,"normal next day ticket reset");

    var pass=Role(now,0,0,pass:true);
    var paidPass=Plan(pass,now)??throw new Exception("valid pass rejected");
    Check(Held(paidPass,freePass)==0 && Held(paidPass,material)==100 && Int(paidPass,"daybreak_spent")==1 &&
        Int(paidPass,"fatigue")==48,"existing pass substitutes materials only");
    Check(Plan(Role(now,2,0,pass:true),now)==null,"pass does not add a third admission");
    Check(Plan(Role(now,0,0,materialCount:19),now)==null,"insufficient material cannot commit count");
    Check(Plan(Role(now,0,0,fatigue:7),now)==null,"insufficient fatigue cannot commit count");
    Check(Plan(baseRole with {Level=94},now)==null,"original entry level enforced");
    var boundary=new DateTimeOffset(2026,12,26,6,0,0,TimeSpan.FromHours(8));
    var oldDay=Role(boundary.AddSeconds(-1),2,0);
    Check(Plan(oldDay,boundary.AddSeconds(-1))==null && Plan(oldDay,boundary)!=null,
        "06:00 China daily reset retained");
}
Console.WriteLine($"原版黎明裂缝时间边界回归通过: {checks}");
