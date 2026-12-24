#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace FreshRoot;

public sealed partial class CharStore
{
    internal sealed record FullRepairTarget(int Key, uint Item, int Previous, int Maximum, long Cost);
    internal sealed record FullRepairPlan(IReadOnlyList<FullRepairTarget> Targets, long Total, string ProposedState);

    // Candidate for the Gitee C217 full-repair behavior. No handler or write
    // path calls this yet: current-client C217 and merchant qualification
    // must be established separately. Keep native C23 and its prices intact.
    internal static FullRepairPlan? PlanGiteeFullRepair(CharRow row)
    {
        if (row == null) return null;
        JsonObject? root;
        try { root = JsonNode.Parse(row.StateJson) as JsonObject; }
        catch (System.Text.Json.JsonException) { return null; }
        if (root == null || root["inventory"] is not (null or JsonArray) ||
            root["equipment"] is not (null or JsonArray) ||
            root["durability"] is not (null or JsonObject)) return null;

        // The authoritative readers intentionally omit expired sources.
        // Validate persisted row shape/uniqueness before using those readers,
        // without moving or accounting for unrelated hidden/expired assets.
        static bool Number(JsonNode? node, out long n)
        {
            n = 0;
            return node is JsonValue value && value.TryGetValue<long>(out n);
        }
        static bool Repairable(long item) =>
            item is >0 and <=int.MaxValue && RepairCatalog.IsRepairable((int)item);
        bool BagSource(int slot, long item, long count) =>
            count == 1 && CategoryRange(item).Start == 9 &&
            AllowedBagPosition(row, item, slot);
        bool WornSource(int slot, long item)
        {
            if ((slot is <11 or >23) && slot != OffHandSlot) return false;
            if (InternalSlotForActorSlot(ActorSlotForEquipSlot(slot)) != slot) return false;
            int part = WornSlotForEquipment(item);
            return slot == OffHandSlot ? part == 11 && FitsOffHand(row, item) : part == slot;
        }

        if (root["inventory"] is JsonArray rawBag)
        {
            var seen = new HashSet<int>();
            foreach (var node in rawBag)
            {
                if (node is not JsonArray {Count: >=3} item ||
                    !Number(item[0], out long slot) || slot is <0 or >ushort.MaxValue ||
                    !Number(item[1], out long id) || id is <=0 or >=uint.MaxValue ||
                    !Number(item[2], out long count) || count <=0 ||
                    !seen.Add((int)slot)) return null;
                if (Repairable(id) && !BagSource((int)slot, id, count)) return null;
            }
        }
        if (root["equipment"] is JsonArray rawWorn)
        {
            var seen = new HashSet<int>();
            foreach (var node in rawWorn)
            {
                if (node is not JsonArray {Count: 2} item ||
                    !Number(item[0], out long slot) || slot is <0 or >ushort.MaxValue ||
                    !Number(item[1], out long id) || id is <=0 or >=uint.MaxValue ||
                    !seen.Add((int)slot)) return null;
                if (Repairable(id) && !WornSource((int)slot, id)) return null;
            }
        }

        int gold = GetGold(row);
        if (root["gold"] is { } rawGold && (!Number(rawGold, out long amount) ||
            amount != gold)) return null;
        var bag = GetInventory(row);
        var equipment = GetEquipment(row);
        if (bag.Select(i=>i.Slot).Distinct().Count()!=bag.Count ||
            equipment.Select(i=>i.EquipSlot).Distinct().Count()!=equipment.Count) return null;

        var targets = new List<FullRepairTarget>();
        var durability = root["durability"] as JsonObject;
        var crafting = GetCraftState(row);
        long total = 0;
        bool Add(int key, int item)
        {
            if (RepairCatalog.Rule(item) is not {} rule) return true;
            int maximum = rule.Maximum;
            if (maximum <= 0) return false;
            // A missing recorded durability is the existing full-durability
            // convention. A malformed/out-of-range stored value is not full.
            if (durability == null || !durability.TryGetPropertyValue(key.ToString(), out var raw))
                return true;
            if (!Number(raw, out long prior) || prior < 0 || prior > maximum) return false;
            if (prior == maximum) return true;
            byte upgrade = crafting.TryGetValue(key, out var details) && details.Item == item
                ? (byte)Math.Clamp(details.Upgrade, 0, byte.MaxValue) : (byte)0;
            long cost = RepairCatalog.Cost(item, (int)prior, upgrade, quick: false);
            if (cost < 0 || cost > gold-total) return false;
            total += cost;
            targets.Add(new FullRepairTarget(key, (uint)item, (int)prior, maximum, cost));
            return true;
        }
        // Locks are deliberately preserved, not bypassed: repairing a
        // locked item changes only the durability of that same instance.
        foreach (var item in bag.OrderBy(i=>i.Slot))
            if (Repairable(item.ItemId) &&
                (!BagSource(item.Slot, item.ItemId, item.Count) || !Add(item.Slot, (int)item.ItemId)))
                return null;
        foreach (var item in equipment.OrderBy(i=>i.EquipSlot))
            if (Repairable(item.ItemId) &&
                (!WornSource(item.EquipSlot, item.ItemId) || !Add(65536 + item.EquipSlot, (int)item.ItemId)))
                return null;
        if (targets.Count == 0) return new FullRepairPlan(Array.Empty<FullRepairTarget>(), 0, row.StateJson);
        if (targets.Select(t=>t.Key).Distinct().Count()!=targets.Count || durability == null) return null;
        foreach (var target in targets) durability[target.Key.ToString()] = target.Maximum;
        if (total > 0) root["gold"] = gold-(int)total;
        var next = row with { StateJson = root.ToJsonString() };
        if (GetGold(next) != gold-total ||
            !GetInventory(next).SequenceEqual(bag) ||
            !GetEquipment(next).SequenceEqual(equipment) ||
            targets.Any(t=>GetDurabilityFor(next,(int)t.Item,t.Key)!=t.Maximum)) return null;
        return new FullRepairPlan(targets.AsReadOnly(), total, next.StateJson);
    }
}
