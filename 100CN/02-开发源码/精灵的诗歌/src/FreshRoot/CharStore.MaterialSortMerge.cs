#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Bag=System.Collections.Generic.List<(int Slot,long ItemId,long Count)>;

namespace FreshRoot;

public sealed partial class CharStore
{
    // This first slice concerns only known, ordinary, instance-free
    // material templates. Equipment, event/dated/virtual materials and
    // ambiguous binding metadata retain the original slot-wise sort.
    private static bool PlainSortMaterial(long item)
    {
        if(item<=0||item>=uint.MaxValue||CategoryRange(item).Start is not (121 or 233)||
           StackCapacity(item)<=1||SeparateCopies(item)||SharedStone(item)||VoucherDays(item)>0||
           FixedCubeSlot(item)>=0||item==SpiritStone||item==SongId||DailyShopItem(item)||
           RaidWeeklyItem(item)||SpecialWeekly(item)||MondayCashItem(item)||MonthlyCashItem(item)||
           FestivalMaterials.Shared(item)||ModCatalog.Coin(item)!=null||ModCatalog.HiddenCollectionCoin(item)||
           IsRune(item)||IsTalisman(item)||WornSlotForEquipment(item)>=0)return false;
        // Need a known identical template binding, not a fallback stack
        // capacity for an unknown item, or a per-instance sealing state.
        return AccountCargoPolicy.Binding(item) is "[free]" or "[account]";
    }

    // A projected inventory row may come from a longer legacy tuple.
    // Only the exact native triple is eligible; do not discard extra bytes.
    private static bool ExactSortTriple(JsonObject root,bool cargo,(int Slot,long ItemId,long Count) row)
    {
        if(root[cargo?"personal_cargo_items":"inventory"] is not JsonArray source)return false;
        int matches=0;
        foreach(var node in source)
        {
            if(node is not JsonArray cells||cells.Count==0||
               cells[0] is not JsonValue s||!s.TryGetValue<int>(out int slot)||slot!=row.Slot)continue;
            if(++matches!=1||cells.Count!=3||cells[1] is not JsonValue template||
               !template.TryGetValue<long>(out long item)||item!=row.ItemId||
               cells[2] is not JsonValue count||!count.TryGetValue<long>(out long amount)||amount!=row.Count)return false;
        }
        return matches==1;
    }

    // Reject any canonical position evidence outside the two actual row
    // arrays, not just the currently known four gear maps. Unknown structured
    // slot metadata or opaque container-specific fields cannot be merged.
    private static bool SortSlotEvidence(JsonObject root,int key)
    {
        bool Same(string text)=>int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out int number)&&number==key;
        bool Contains(JsonNode? node)
        {
            if(node is JsonObject obj)return obj.Any(p=>Same(p.Key)||Contains(p.Value));
            if(node is JsonArray list)return list.Any(Contains);
            if(node is JsonValue value)
                return value.TryGetValue<long>(out long number)&&number==key||
                    value.TryGetValue<string>(out string? text)&&text!=null&&Same(text);
            return false;
        }
        // These are separate known protocol domains, not bare bag/cargo keys.
        // Skill-switch metadata is deliberately NOT excluded because it
        // actually references bag positions.
        return root.Any(p=>p.Key is not ("inventory" or "personal_cargo_items" or
            "skills" or "equipment" or "avatar_inventory" or "talisman_inventory" or "pet_inventory" or
            "accepted_quests" or "completed_quests")&&
            (Same(p.Key)||((p.Value is JsonObject or JsonArray)&&Contains(p.Value))));
    }

    private static bool UnmappedSortContainerField(JsonObject root,bool cargo)
    {
        foreach(string name in root.Select(p=>p.Key))
        {
            if(name is "inventory" or "inventory_expansion_stage" or "inventory_locks" or
               "personal_cargo_items" or "personal_cargo_expansion_stage" or
               "avatar_inventory" or "talisman_inventory" or "pet_inventory")continue;
            if(name==SpiritCargoWeek||name==RaidCargoWeek||name==PcCargoDay||name==SpecialCargoWeek||
                name==MondayCargoWeek||name==MonthCargoKey)continue;
            if(name.Contains("unknown_slot",StringComparison.OrdinalIgnoreCase)||
               name.EndsWith("_slot_metadata",StringComparison.OrdinalIgnoreCase)||
               cargo&&name.Contains("personal_cargo",StringComparison.OrdinalIgnoreCase)||
               !cargo&&(name.StartsWith("inventory_",StringComparison.OrdinalIgnoreCase)||
                   name.StartsWith("bag_",StringComparison.OrdinalIgnoreCase)))return true;
        }
        return false;
    }

    private static Bag CoalescePlainSortRows(CharRow row,JsonObject root,Bag ordered,bool cargo,int first,int last,
        out bool merged)
    {
        merged=false;
        if(UnmappedSortContainerField(root,cargo))return ordered;
        int Key(int slot)=>cargo?131072+slot:slot;
        var safe=ordered.Where(item=>item.Slot>=first&&item.Slot<=last&&item.Count>0&&
            PlainSortMaterial(item.ItemId)&&item.Count<=StackCapacity(item.ItemId)&&
            (cargo||CategoryRange(item.ItemId).Start==first&&AllowedBagPosition(row,item.ItemId,item.Slot))&&
            !LockedForCraft(root,Key(item.Slot))&&ExactSortTriple(root,cargo,item)&&
            !SortSlotEvidence(root,Key(item.Slot))).Select(item=>item.Slot).ToHashSet();
        if(safe.Count<2)return ordered;
        var compact=new Bag();
        foreach(var rowItem in ordered)
        {
            var item=rowItem;
            if(compact.Count!=0)
            {
                var previous=compact[^1];
                if(previous.ItemId==item.ItemId&&safe.Contains(previous.Slot)&&safe.Contains(item.Slot))
                {
                    long space=StackCapacity(item.ItemId)-previous.Count;
                    if(space>0)
                    {
                        long quantity=Math.Min(space,item.Count);
                        compact[^1]=(previous.Slot,previous.ItemId,previous.Count+quantity);
                        item=(item.Slot,item.ItemId,item.Count-quantity);
                        merged=true;
                    }
                }
            }
            if(item.Count>0)compact.Add(item);
        }
        return merged?compact:ordered;
    }

    // If compaction would move an unrelated slot differently from its prior
    // normal sorting destination despite slot metadata evidence, abandon
    // only the new coalescing plan. The prior attribute-preserving sort
    // remains available with exactly its previous mapping.
    private static bool SafeCompactedSortMapping(JsonObject root,Bag original,Bag compact,
        IReadOnlyDictionary<int,int> oldMap,IReadOnlyDictionary<int,int> newMap,int offset)
    {
        var oldRows=original.ToDictionary(i=>i.Slot);
        foreach(var item in compact)
        {
            int source=offset+item.Slot,destination=newMap[source];
            bool mergedCount=oldRows[item.Slot].Count!=item.Count;
            if((mergedCount||destination!=oldMap[source])&&
                (SortSlotEvidence(root,source)||SortSlotEvidence(root,destination)))return false;
        }
        return true;
    }
}
