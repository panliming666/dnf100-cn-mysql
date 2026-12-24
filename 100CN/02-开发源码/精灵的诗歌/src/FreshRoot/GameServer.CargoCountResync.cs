#nullable enable
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class CharStore
{
    // The known stale-client case is a normal stack deposited from the bag
    // with a count above the saved quantity. This is observation only:
    // check that the smaller, real quantity would be a legal transfer using
    // the existing planner, but do NOT apply that hypothetical plan.
    internal bool IsRejectedDepositCountMismatch(CharRow row,bool personal,int source,int target,uint count,long item)
    {
        if(count==0||item<=0||item>=uint.MaxValue||source<3||source>288||
           CategoryRange(item).Start is not (65 or 121 or 233)||
           SeparateCopies(item)||StackCapacity(item)<=1||VoucherDays(item)>0||SharedStone(item)||
           !AllowedBagPosition(row,item,source)||LockedInBag(row,source))return false;
        var bag=GetInventory(row);
        if(bag.Count(x=>x.Slot==source)!=1)return false;
        var stack=bag.Single(x=>x.Slot==source);
        if(stack.ItemId!=item||stack.Count<=0||stack.Count>=count||stack.Count>uint.MaxValue)return false;
        uint actual=(uint)stack.Count;
        if(personal)return PlanPersonalCargo(row,true,source,target,actual,item).State!=null;

        // Use this character's own account, never client-supplied owner
        // identifiers. Preserve the existing account cargo binding checks.
        var snapshot=AccountCargoSnapshot(row.AccountId);
        int capacity=snapshot["Capacity"]?.GetValue<int>()??0;
        if(capacity<=0||!AccountCargoPolicy.Allows(item,GetUnsealed(row).ContainsKey(source)))return false;
        if(GetCraftState(row).GetValueOrDefault(source) is {} craft&&craft.Item==item&&
            (craft.PurifiedSoul||craft.Inherited||craft.Fusion!=null||craft.BoundByWear))return false;
        return PlanPersonalCargo(AccountCargoVirtual(row,snapshot),true,source,target,actual,item,capacity).State!=null;
    }
}

public sealed partial class GameServer
{
    private async Task RefreshRejectedDepositCountAsync(Stream stream,GameSession s,byte source,ushort sourceSlot,
        byte destination,ushort target,uint count,uint item,bool personal)
    {
        // Restrict this resync to the known, legally routed deposit mismatch.
        // Not a retry, not a new grant, and no other account/character gets a
        // packet. Invalid routes, phases, items or slots remain ordinary fails.
        if(source!=0||destination!=(personal?2:12)||s.Phase!="Town"||!CurrentPlayer(s)||s.Selected is not {} selected)
            return;
        var fresh=_store.FindCharacter(selected.Id);
        if(fresh==null||fresh.AccountId!=selected.AccountId||fresh.AccountId!=s.Account||
           !_store.IsRejectedDepositCountMismatch(fresh,personal,sourceSlot,target,count,item))return;
        if(!CurrentPlayer(s)||s.Phase!="Town"||s.Selected?.Id!=fresh.Id||s.Account!=fresh.AccountId)return;
        ApplyTicketRow(s,fresh);
        await SendItemMain13Async(stream,s);
        if(!CurrentPlayer(s)||s.Phase!="Town"||s.Selected!=fresh||s.Account!=fresh.AccountId||_store.FindCharacter(fresh.Id)!=fresh)return;
        await SendAsync(stream,s,0,13,personal?Packets.PersonalCargo13(fresh):AccountCargo13(s),
            personal?"personal-cargo-count-resync13":"account-cargo-count-resync13");
    }
}
