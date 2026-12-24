#nullable enable
using System;
using System.Linq;
using System.Text.Json.Nodes;

namespace FreshRoot;

public sealed partial class CharStore
{
    // CN100 operationhopedungeoninfo.etc and dungeonincountinfo.etc.
    internal const uint HopeDungeon=8523;
    internal const int HopeDailyLimit=HopeEntryPolicy.DailyLimit,HopeWeekLimit=HopeEntryPolicy.WeeklyLimit,HopeCost=4;
    private const string HopeStamp="hope_admission";
    internal static bool HopeUnlocked(CharRow? row)=>row is {Level:>=95} && GetCompletedQuests(row).Contains(6170u);

    private static bool TryHopeUsage(JsonObject root,DateTimeOffset now,out (int Daily,int Weekly) usage)
    {
        int day=string.CompareOrdinal(root["hope_day"]?.GetValue<string>(),DungeonCountsDay(now));
        int week=string.CompareOrdinal(root["hope_week"]?.GetValue<string>(),DungeonCountsWeek(now));
        // Only an older anchor opens a new period. A future anchor means the
        // clock moved backwards; retain its real counts and refuse mutations.
        usage=(day>=0?ReadCount(root,"hope_daily"):0,week>=0?ReadCount(root,"hope_weekly"):0);
        return day<=0 && week<=0;
    }

    internal static (int Daily,int Weekly) HopeSpent(CharRow row,DateTimeOffset now)
    {
        TryHopeUsage(JsonNode.Parse(row.StateJson)!.AsObject(),now,out var used);
        return used;
    }

    private static void WriteHopeUsage(JsonObject root,int daily,int weekly,DateTimeOffset now)
    {
        root["hope_day"]=DungeonCountsDay(now);
        root["hope_week"]=DungeonCountsWeek(now);
        root["hope_daily"]=daily;
        root["hope_weekly"]=weekly;
    }

    internal static byte[] HopeEntryCounts(CharRow row,DateTimeOffset now)
    {
        var packet=new byte[6];
        BitConverter.GetBytes(HopeDungeon).CopyTo(packet,0);
        if(!TryHopeUsage(JsonNode.Parse(row.StateJson)!.AsObject(),now,out var used))return packet;
        var remaining=HopeEntryPolicy.Remaining(used.Daily,used.Weekly,GmPanelRates.UnlimitedEntries);
        packet[4]=remaining.Daily;
        packet[5]=remaining.Weekly;
        return packet;
    }

    internal CharRow? EnterHope(CharRow row,Guid ticket,int maze,DateTimeOffset now)
    {
        var state=PlanHopeEntry(row,ticket,maze,now);
        return state==null?null:CommitCharacterState(row,state);
    }

    internal static string? PlanHopeEntry(CharRow row,Guid ticket,int maze,DateTimeOffset now)
    {
        if(!HopeUnlocked(row) || ticket==Guid.Empty || maze is <0 or >4) return null;
        var root=JsonNode.Parse(NormalizeFatigueState(row.StateJson,now))!.AsObject();
        if(!TryHopeUsage(root,now,out var used))return null;
        bool unlimited=GmPanelRates.UnlimitedEntries;
        if(root.ContainsKey(HopeQueue) || root[HopeStamp]?.GetValue<string>()==ticket.ToString("N") ||
            !HopeEntryPolicy.TryEnter(used.Daily,used.Weekly,ReadCount(root,"fatigue"),
                GmPanelRates.Cost(HopeCost),unlimited,out var next))return null;
        // 无限次数仅豁免次数：仍校验疲劳、保存本局入场凭据，并保留真实日周计数。
        if(!unlimited)WriteHopeUsage(root,next.Daily,next.Weekly,now);
        root[HopeStamp]=ticket.ToString("N");
        root["hope_maze"]=maze;
        root["hope_area_paid"]=0;
        root.Remove("hope_settled");
        return root.ToJsonString();
    }

    internal static bool HopePaid(CharRow? row,Guid ticket,int maze)
    {
        if(row==null || ticket==Guid.Empty || maze is <0 or >4)return false;
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        return root[HopeStamp]?.GetValue<string>()==ticket.ToString("N") && root["hope_maze"]?.GetValue<int>()==maze;
    }

    // Every path has four different areas, with one [Use Fatigue] map
    // each. Do not charge the area twice on a repeated room transition.
    internal CharRow? ChargeHopeArea(CharRow row,Guid ticket,int maze,int area,DateTimeOffset now)
    {
        var state=PlanHopeArea(row,ticket,maze,area,now);
        return state==null?null:state==row.StateJson?row:CommitCharacterState(row,state);
    }

    internal static string? PlanHopeArea(CharRow row,Guid ticket,int maze,int area,DateTimeOffset now)
    {
        if(!HopePaid(row,ticket,maze) || area is <0 or >8)return null;
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        if(root.ContainsKey("hope_settled"))return null;
        int mask=ReadCount(root,"hope_area_paid");
        if((mask & (1<<area))!=0)return row.StateJson;
        int stage=area switch {0=>0,1 or 2=>1,3 or 4 or 5=>2,_=>3};
        if(System.Numerics.BitOperations.PopCount((uint)mask)!=stage)return null;
        root["hope_area_paid"]=mask | (1<<area);
        var charged=ChargeFatigueInState(root.ToJsonString(),HopeCost,now);
        return charged.State;
    }

    internal static bool HopeAreasPaid(CharRow row,int mask) =>
        System.Numerics.BitOperations.PopCount((uint)mask)==4 &&
        ReadCount(JsonNode.Parse(row.StateJson)!.AsObject(),"hope_area_paid")==mask;

    internal static bool HopeUseTicket(long item) =>
        item is 10158125 or 10158126 or 10158692 or 10314141 or 10316422;

    internal CharRow? RestoreHope(CharRow row,ushort slot,long item,DateTimeOffset now)
    {
        var state=PlanHopeRestore(row,slot,item,now);
        return state==null?null:CommitCharacterState(row,state);
    }

    internal static string? PlanHopeRestore(CharRow row,ushort slot,long item,DateTimeOffset now)
    {
        if((item!=10307551 && !HopeUseTicket(item)) || !AllowedBagPosition(row,item,slot) ||
            row.Level<(item==10307551?1:95))return null;
        var root=PrepareBagRemoval(row,[(0u,slot,item,1L)],out var remaining);
        if(root==null)return null;
        if(!TryHopeUsage(root,now,out var used) ||
            used.Daily is <=0 or >HopeDailyLimit || used.Weekly is <=0 or >HopeWeekLimit)return null;
        if(HopeUseTicket(item))
        {
            // Only the five [total usable count] 2 scripts carry a
            // ten-second cooldown, each recorded on the receiving character.
            string key="hope_ticket_"+item;
            int count=ReadCount(root,key);
            if(count>=2 || (root[key+"_after"]?.GetValue<long>()??0)>now.ToUnixTimeMilliseconds())return null;
            root[key]=count+1;
            root[key+"_after"]=now.AddSeconds(10).ToUnixTimeMilliseconds();
        }
        WriteHopeUsage(root,used.Daily-1,used.Weekly-1,now);
        var state=WithInventory(root.ToJsonString(),remaining);
        return GetInventory(row with {StateJson=state}).OrderBy(v=>v.Slot).SequenceEqual(remaining.OrderBy(v=>v.Slot))
            ? state : null;
    }
}
