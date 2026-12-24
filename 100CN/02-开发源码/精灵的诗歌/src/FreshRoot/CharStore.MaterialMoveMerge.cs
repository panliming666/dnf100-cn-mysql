#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using Bag=System.Collections.Generic.List<(int Slot,long ItemId,long Count)>;

namespace FreshRoot;

public sealed partial class CharStore
{
    private static bool PlainMoveRow(CharRow row,JsonObject root,bool cargo,(int Slot,long ItemId,long Count) item)
    {
        int key=cargo?131072+item.Slot:item.Slot;
        return item.Count>0&&PlainSortMaterial(item.ItemId)&&item.Count<=StackCapacity(item.ItemId)&&
            (cargo||AllowedBagPosition(row,item.ItemId,item.Slot)&&!LockedInBag(row,item.Slot))&&
            !UnmappedSortContainerField(root,cargo)&&!LockedForCraft(root,key)&&
            ExactSortTriple(root,cargo,item)&&!SortSlotEvidence(root,key);
    }

    // Count=0 is the client drag gesture. Only two genuinely plain rows
    // may change that gesture from the existing swap to a bounded transfer.
    internal static bool TryPlainBagDragMerge(CharRow row,Bag bag,
        (int Slot,long ItemId,long Count) source,(int Slot,long ItemId,long Count) target,out uint moved)
    {
        moved=0;
        if(source.ItemId<=0||source.ItemId!=target.ItemId||source.Slot==target.Slot)return false;
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        if(!PlainMoveRow(row,root,false,source)||!PlainMoveRow(row,root,false,target))return false;
        long amount=Math.Min(source.Count,StackCapacity(source.ItemId)-target.Count);
        if(amount<=0||amount>uint.MaxValue)return false;
        bag.Remove(source);bag.Remove(target);
        if(source.Count>amount)bag.Add((source.Slot,source.ItemId,source.Count-amount));
        bag.Add((target.Slot,target.ItemId,target.Count+amount));
        moved=(uint)amount;
        return true;
    }

    private static int PreferPlainWithdrawStack(CharRow row,JsonObject root,
        (int Slot,long ItemId,long Count) from,Bag bag,uint count,int requested,
        Func<int,bool> allowed,Func<int,bool> canStackAt)
    {
        if(!allowed(requested)||bag.Any(i=>i.Slot==requested)||
            !PlainMoveRow(row,root,true,from)||UnmappedSortContainerField(root,false)||
            SortSlotEvidence(root,requested)||LockedForCraft(root,requested))return requested;
        // The projected bag can hide an expired or special row. A visible
        // empty slot is not sufficient if its raw slot is occupied.
        if(root["inventory"] is not JsonArray raw||raw.Any(n=>n is JsonArray a&&a.Count>0&&
            a[0] is JsonValue v&&v.TryGetValue<int>(out int slot)&&slot==requested))return requested;
        long cap=StackCapacity(from.ItemId);
        foreach(var candidate in bag.OrderBy(i=>i.Slot))
            if(candidate.ItemId==from.ItemId&&candidate.Count<=cap-count&&allowed(candidate.Slot)&&
                canStackAt(candidate.Slot)&&PlainMoveRow(row,root,false,candidate))return candidate.Slot;
        return requested;
    }

    // The virtual personal-cargo representation only imports the known
    // account warehouse fields. Do not infer metadata absence when a
    // snapshot contains fields/attribute domains it cannot project.
    private static bool PlainAccountCargoProjection(JsonObject snapshot)
    {
        if(snapshot.Any(p=>p.Key is not ("Capacity" or "Gold" or "Items" or "Attributes")&&
            p.Key!=SpiritCargoWeek&&p.Key!=RaidCargoWeek&&p.Key!=PcCargoDay&&
            p.Key!=SpecialCargoWeek&&p.Key!=MondayCargoWeek&&p.Key!=MonthCargoKey))return false;
        return snapshot["Attributes"]==null||
            snapshot["Attributes"] is JsonObject attrs&&attrs.All(p=>CargoAttributes.Contains(p.Key)&&p.Value is JsonObject);
    }
    internal static bool IsPlainMoveMaterial(long item)=>PlainSortMaterial(item);
}

public sealed partial class GameServer
{
    private async Task RefreshPlainMaterialMoveQuestsAsync(Stream stream,GameSession s,long item,int roleId)
    {
        if(!CharStore.IsPlainMoveMaterial(item)||!CurrentPlayer(s)||s.Phase!="Town"||
            s.Selected is not {} current||current.Id!=roleId)return;
        var active=QuestCatalog.EffectiveAccepted(current,s.AcceptedQuests);
        if(active.Count!=0)await SendAsync(stream,s,0,561,Packets.ActiveQuestList(active,current),"material-move-quest561");
    }
}
