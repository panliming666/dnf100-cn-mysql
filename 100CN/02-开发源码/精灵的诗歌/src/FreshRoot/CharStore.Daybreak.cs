#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace FreshRoot;

public sealed partial class CharStore
{
    // etc/crackofdaybreak.etc and the independent actions of 10306646/48.
    // Count admission, not successful clears. A ticket can replace materials
    // without increasing the daily limit. The box contains two distinct items.
    private const uint DaybreakDungeon = 530;
    private const int DaybreakBase = 2;
    private const long DaybreakExtra = 10306646;

    private static bool HarlemDaily(long item) =>
        item is >=10306646 and <=10306648 or 490703078 or 490704555 or 490704554;

    private static bool HarlemPass(long item) =>
        item is 10306648 or 490703078 or 490704555 or 490013703 or 490013878 or 490704554 or 490013877;

    // Admission and extra-count tickets use the same server day. Missing or
    // older stamps migrate normally, but a future stamp is never a reset.
    private static bool TryDaybreakUsage(JsonObject root,string day,out int spent,out int extra)
    {
        int comparison=string.CompareOrdinal(root["daybreak_day"]?.GetValue<string>(),day);
        spent=comparison>=0?ReadCount(root,"daybreak_spent"):0;
        extra=comparison>=0?ReadCount(root,"daybreak_extra"):0;
        return comparison<=0;
    }

    // Work on an uncommitted state. If route, fatigue or inventory checks
    // reject the request, the caller discards the counter together with costs.
    private static string? SpendDaybreakEntry(string state, DateTimeOffset now)
    {
        var root = JsonNode.Parse(state)!.AsObject();
        var day = DungeonCountsDay(now);
        if(!TryDaybreakUsage(root,day,out int spent,out int extra))return null;
        if (spent == int.MaxValue || spent >= DaybreakBase + (long)extra) return null;
        root["daybreak_day"] = day;
        root["daybreak_spent"] = spent + 1;
        root["daybreak_extra"] = extra;
        return root.ToJsonString();
    }

    private CharRow? AddDaybreakEntry(CharRow row, ushort slot, DateTimeOffset now)
    {
        var state=PlanAddDaybreakEntry(row,slot,now);
        return state==null?null:CommitCharacterState(row,state);
    }

    internal static string? PlanAddDaybreakEntry(CharRow row,ushort slot,DateTimeOffset now)
    {
        // [minimum level] 1, [cool time] 10000, [add crackofdaybreak dungeon enter count] 1.
        if (row.Level < 1) return null;
        var root = PrepareBagRemoval(row,[(0u,slot,DaybreakExtra,1L)],out var remaining);
        if (root == null || (root["daybreak_ticket_after"]?.GetValue<long>() ?? 0) >
                now.ToUnixTimeMilliseconds()) return null;
        var day = DungeonCountsDay(now);
        if(!TryDaybreakUsage(root,day,out int spent,out int extra))return null;
        if (extra >= int.MaxValue - DaybreakBase) return null;
        root["daybreak_spent"] = spent;
        root["daybreak_day"] = day;
        root["daybreak_extra"] = extra + 1;
        root["daybreak_ticket_after"] = now.AddMilliseconds(10000).ToUnixTimeMilliseconds();
        return WithInventory(root.ToJsonString(),remaining);
    }

    // etc/freepassitem.etc, WDM 49. Keep the script ordering within
    // the same ticket family. 490013703 expired on 2020-01-14 06:00.
    private static readonly int[] DaybreakPasses = [10306648,490703078,490704555,490013878];
    private static readonly int[] AssaultPasses = [490704554,490013877];

    private static int[] HarlemEntryCost(CharRow row, uint dungeon,
        List<(int Slot,long ItemId,long Count)> inventory, int[] regular)
    {
        int[] passes = dungeon switch
        {
            DaybreakDungeon => DaybreakPasses,
            7320 or 7321 or >= 7323 and <= 7327 => AssaultPasses,
            _ => Array.Empty<int>()
        };
        foreach (int pass in passes)
            if (inventory.Any(v => v.ItemId == pass && v.Count > 0 && !LockedInBag(row,v.Slot)))
                return [pass,1];
        return regular;
    }
}
