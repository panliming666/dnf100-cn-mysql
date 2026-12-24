#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json.Nodes;

namespace FreshRoot;

internal static class RogerProduction
{
    internal sealed record Request(uint Recipe, ushort Quantity);

    // Native 1.1 C25 mode1: a recipe, rather than a bag drawing slot.
    // Only the documented nine-byte shape is accepted.
    internal static Request? Read(byte[] body)
    {
        if (body.Length != 9 || body[4] != 1 || body[7] != 0 || body[8] != 1) return null;
        uint recipe = BinaryPrimitives.ReadUInt32LittleEndian(body);
        ushort quantity = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(5));
        if (quantity == 0 || LevelShops.RogerProduct(recipe) == null) return null;
        return new Request(recipe, quantity);
    }

    // NPC59 is Melvin (quests 5928/5929); original NPC MAP phases place
    // him in Gent_Workshop 6/0. v5 identifies both NPCs as product20.
    // The native C25 payload has no NPC ID, so do not infer a broader area.
    internal static bool AtMaterialProducer(CharRow row,uint town,uint area) =>
        LevelShops.AtRoger(town,area) ||
        (NpcFavorCN.OwnerAt(59,town,area)==59 && TownResume.RegionAccessAllowed(row,town,area));

    internal static bool AtProduction(CharRow row,bool owner, string phase, bool dead, byte run, uint party,
        bool raid, uint town, uint area) =>
        owner && phase == "Town" && !dead && run == 0 && party == 0 && !raid &&
        AtMaterialProducer(row,town,area);
}

public sealed partial class CharStore
{
    internal sealed record RogerProductPlan(string State, byte[] Ack, int Slot, uint Item, ushort Quantity, long GoldCost);

    // Use the current embedded NPC29/product20 recipes and the existing
    // unlocked-material planner. No NPC or inventory changes are published
    // until all inputs, payment and the output row can be planned together.
    internal static RogerProductPlan? PlanRogerProduct(CharRow row, uint town, uint area, uint recipe,
        ushort quantity, out string reason)
    {
        reason = "请在罗杰或梅尔文的生产窗口确认有效配方与数量。";
        if (row == null || row.Level < 1 || row.Job is <0 or >=16 ||
            !RogerProduction.AtMaterialProducer(row,town,area) || quantity == 0 ||
            LevelShops.RogerProduct(recipe) is not {} rule ||
            rule.Gold < 0 || rule.Required <= 0 ||
            !LevelShops.ProductionMaterial(rule.Ingredient) ||
            !LevelShops.ProductionMaterial(rule.Result) || CategoryRange(rule.Result).Start != 121)
            return null;
        long goldCost = (long)rule.Gold * quantity;
        long required = (long)rule.Required * quantity;
        int gold = GetGold(row);
        if (goldCost > gold || goldCost > int.MaxValue)
        {
            reason = "金币不足，未进行生产。";
            return null;
        }
        if (required > int.MaxValue || quantity > StackCapacity(rule.Result)) return null;
        var original = GetInventory(row);
        if (original.Select(i=>i.Slot).Distinct().Count()!=original.Count) return null;
        var costs = new List<(uint Reason,int Slot,long TemplateId,long Count)>();
        reason = "配方材料数量不足，或所在格位已锁定。";
        if (!PlanLandMaterial(row, rule.Ingredient, required, costs)) return null;
        int entryCount = costs.Count + (goldCost > 0 ? 1 : 0);
        if (entryCount is <=0 or >byte.MaxValue) return null;
        var root = PrepareBagRemoval(row, costs, out var inventory);
        if (root == null) return null;
        reason = "请为成品留出可用的材料栏空间。";
        if (!PlaceInBag(row, inventory, rule.Result, quantity, out var output) ||
            output.Slot < 121 || output.Slot > 152 + GetExpansionExtraSlots(row) ||
            LockedInBag(row, output.Slot)) return null;
        if (goldCost != 0) root["gold"] = gold-(int)goldCost;
        reason = "背包已变化，请重新打开生产窗口。";
        string? state = WriteReceivedItems(row, root.ToJsonString(), inventory);
        if (state == null) return null;
        var next = row with { StateJson = state };
        if (GetGold(next) != gold-goldCost ||
            !GetInventory(next).Any(i=>i.Slot==output.Slot && i.ItemId==rule.Result && i.Count==output.Count))
            return null;

        // C25 native success uses *consumed deltas* followed by the
        // ordinary 153-byte reward row. Gold is a debit in slot0; unlike
        // a C21 purchase the reward count is the newly granted quantity.
        var ack = new List<byte> {1, checked((byte)entryCount)};
        void Debit(int slot, long amount)
        {
            ack.Add(0);
            Wire.PutU16(ack, checked((ushort)slot));
            Wire.PutU32(ack, checked((uint)amount));
        }
        foreach (var cost in costs) Debit(cost.Slot, cost.Count);
        if (goldCost != 0) Debit(0, goldCost);
        ack.AddRange(new byte[]{0,1,0}); // ordinary panel, one reward, bag container
        var core = Packets.UpdateItem14(output.Slot, rule.Result, quantity,
            GetUnsealed(next), GetDurability(next)).AsSpan(3).ToArray();
        if (core.Length != 153) return null;
        ack.AddRange(core);
        reason = string.Empty;
        return new RogerProductPlan(state, ack.ToArray(), output.Slot, (uint)rule.Result, quantity, goldCost);
    }

    internal RogerProductPlan? CommitRogerProduct(CharRow row, uint town, uint area, RogerProduction.Request request,
        out CharRow? saved, out string reason)
    {
        saved = null;
        var plan = PlanRogerProduct(row, town, area, request.Recipe, request.Quantity, out reason);
        if (plan == null) return null;
        reason = "生产未保存，请重新确认材料和金币。";
        saved = CommitCharacterState(row, plan.State);
        return saved == null ? null : plan;
    }
}

public sealed partial class GameServer
{
    private async Task HandleRogerProductionAsync(Stream stream, GameSession s, byte[] body)
    {
        string reason = "请回到城镇的罗杰或梅尔文生产窗口。";
        if (s.Selected is not {} row ||
            !RogerProduction.AtProduction(row,CurrentPlayer(s),s.Phase,s.PlayerDead,s.SpecialRunKind,
                s.SpecialRunPartyId,IsAnyRaidChannel(s),s.Town,s.Area) ||
            RogerProduction.Read(body) is not {} request)
        {
            await SendAsync(stream,s,1,25,Packets.Fail(1),"roger-production-invalid25");
            if (CurrentPlayer(s)) await ActivityFeedbackAsync(stream,s,reason+"未扣材料或金币。");
            return;
        }
        var plan = _store.CommitRogerProduct(row,s.Town,s.Area,request,out var saved,out reason);
        if (plan == null || saved == null)
        {
            await SendAsync(stream,s,1,25,Packets.Fail(1),"roger-production-rejected25");
            await ActivityFeedbackAsync(stream,s,reason+"未扣材料或金币。");
            return;
        }
        ApplyTicketRow(s,saved);
        await SendAsync(stream,s,1,25,plan.Ack,"roger-production25");
        if (s.AcceptedQuests.Count > 0)
            await SendAsync(stream,s,0,561,Packets.ActiveQuestList(
                QuestCatalog.EffectiveAccepted(saved,s.AcceptedQuests),saved),"roger-production561");
        await ActivityFeedbackAsync(stream,s,$"材料生产完成，成品 ×{plan.Quantity} 已放入材料栏。");
    }
}
