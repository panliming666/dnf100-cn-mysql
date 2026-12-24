using FreshRoot;
using System.Text.Json.Nodes;
using System.Buffers.Binary;

int checks = 0;
void Check(bool ok,string name)
{
    if(!ok)throw new Exception(name);
    checks++;
    Console.WriteLine("PASS "+name);
}
var now = new DateTimeOffset(2026,12,26,9,0,0,TimeSpan.FromHours(8));
const long ticketItem = 10158125;
var empty = new CharRow(1,"hope_clock_test",0,"test",95,0,"{}");
ushort slot = checked((ushort)CharStore.BagRange(empty,ticketItem).Start);
CharRow Role(int dayCount,int weekCount,DateTimeOffset day,DateTimeOffset week)
{
    var root = new JsonObject {
        ["completed_quests"] = new JsonArray(JsonValue.Create(6170)),
        ["hope_day"] = CharStore.DungeonCountsDay(day),
        ["hope_week"] = CharStore.DungeonCountsWeek(week),
        ["hope_daily"] = dayCount, ["hope_weekly"] = weekCount,
        ["fatigue_day"] = CharStore.FatigueDay(now), ["fatigue"] = 16,
        ["inventory"] = new JsonArray(new JsonArray(slot,ticketItem,2))
    };
    return empty with {StateJson=root.ToJsonString()};
}
(byte Day,byte Week) Left(CharRow row,DateTimeOffset at)
{
    byte[] wire=CharStore.HopeEntryCounts(row,at);
    if(wire.Length!=6 || BinaryPrimitives.ReadUInt32LittleEndian(wire)!=CharStore.HopeDungeon)
        throw new Exception("original N537 shape");
    return(wire[4],wire[5]);
}
CharRow Enter(CharRow row,Guid token,DateTimeOffset at) =>
    row with { StateJson = CharStore.PlanHopeEntry(row,token,0,at) ?? throw new Exception("entry rejected") };
var same=Role(5,29,now,now);
var futureDay=Role(6,30,now.AddDays(1),now);
var futureWeek=Role(5,20,now,now.AddDays(7));
var bothFuture=Role(6,30,now.AddDays(7),now.AddDays(7));
using(var scope=new GmPanelRates.Scope(new GmPanelRates.Rules()))
{
    foreach(var invalid in new[]{futureDay,futureWeek,bothFuture})
    {
        string original=invalid.StateJson;
        Check(CharStore.PlanHopeEntry(invalid,Guid.NewGuid(),0,now)==null,"future anchor denies new entry");
        Check(Left(invalid,now)==(0,0),"future anchor publishes no entry");
        Check(CharStore.PlanHopeRestore(invalid,slot,ticketItem,now)==null,"future anchor denies restore");
        Check(invalid.StateJson==original && CharStore.GetInventory(invalid).Single(x=>x.ItemId==ticketItem).Count==2,
            "rejected plan keeps both ticket copies");
    }
    Check(CharStore.HopeSpent(futureDay,now)==(6,30),"future anchor preserves saved counts");
    Check(CharStore.HopeSpent(futureWeek,now)==(5,20),"future week preserves genuine saved use");
    Check(CharStore.PlanHopeEntry(Role(6,30,now,now),Guid.NewGuid(),0,now)==null,"same-period cap");
    var paid=Enter(same,Guid.NewGuid(),now);
    Check(CharStore.HopeSpent(paid,now)==(6,30) && Left(paid,now)==(0,0),"same-period new entry");
    var newDay=Role(6,20,now.AddDays(-1),now);
    Check(CharStore.HopeSpent(newDay,now)==(0,20) && Left(newDay,now)==(6,10),"new day retains weekly use");
    Check(CharStore.HopeSpent(Enter(newDay,Guid.NewGuid(),now),now)==(1,21),"new day increments both");
    var newWeek=Role(6,30,now.AddDays(-7),now.AddDays(-7));
    Check(CharStore.HopeSpent(newWeek,now)==(0,0) && Left(newWeek,now)==(6,30),"new week opens both limits");
    Check(CharStore.HopeSpent(Enter(newWeek,Guid.NewGuid(),now),now)==(1,1),"new week admission");
    var token=Guid.NewGuid();
    var active=Enter(same,token,now);
    var rewind=now.AddDays(-1);
    Check(CharStore.HopePaid(active,token,0),"paid ticket remains valid");
    var stage=CharStore.PlanHopeArea(active,token,0,0,rewind);
    Check(stage!=null && JsonNode.Parse(stage)!["fatigue"]!.GetValue<int>()==12,
        "already paid run may finish area during rollback");
    Check(CharStore.HopeSpent(active,rewind)==(6,30),"rollback does not reopen actual run counts");
    Check(CharStore.PlanHopeEntry(active,Guid.NewGuid(),0,rewind)==null,"active ticket cannot open new run on rollback");
    var restore=CharStore.PlanHopeRestore(same,slot,ticketItem,now);
    Check(restore!=null,"same-period legitimate restore plan");
    var restored=same with {StateJson=restore!};
    Check(CharStore.HopeSpent(restored,now)==(4,28) &&
        CharStore.GetInventory(restored).Single(x=>x.ItemId==ticketItem).Count==1,
        "legitimate restore changes exactly one ticket and one daily/weekly count");
    Check(CharStore.PlanHopeRestore(restored,slot,ticketItem,now.AddSeconds(1))==null,"existing restore cooldown");
    Check(Left(futureDay,now.AddDays(1))==(0,0),"restored clock retains actual exhausted counts");
    var boundary=new DateTimeOffset(2026,12,24,6,0,0,TimeSpan.FromHours(8));
    var prev=Role(6,30,boundary.AddSeconds(-1),boundary.AddSeconds(-1));
    Check(Left(prev,boundary.AddSeconds(-1))==(0,0) && Left(prev,boundary)==(6,30),
        "original Thursday 06:00 boundary");
}
using(var scope=new GmPanelRates.Scope(new GmPanelRates.Rules(enabled:true,unlimitedEntries:true)))
{
    Check(Left(same,now)==(6,30) && CharStore.HopeSpent(Enter(same,Guid.NewGuid(),now),now)==(5,29),
        "GM unlimited normal-period behavior unchanged");
    foreach(var invalid in new[]{futureDay,futureWeek,bothFuture})
    {
        Check(Left(invalid,now)==(0,0),"GM unlimited does not override future clock");
        Check(CharStore.PlanHopeEntry(invalid,Guid.NewGuid(),0,now)==null,"GM cannot create new rollback receipt");
        Check(CharStore.PlanHopeRestore(invalid,slot,ticketItem,now)==null,"GM cannot rewind restore counters");
    }
}
Console.WriteLine($"原版代号希望时间边界回归通过: {checks}");
