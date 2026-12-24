#nullable enable
using System;
using System.Collections.Generic;

namespace FreshRoot;

public sealed partial class CharStore
{
    // 1.1 shop 15 (itemshop/(r)equipmentshop7.shp), ordinary offers only.
    // The source is the same-version shop report; retain the native binding,
    // fixed slots and original stack restrictions instead of copying save data.
    private const uint SeriaTitle = 400330062;
    internal static bool SeriaShopGift(long item) =>
        item is 2680313 or 2680314 or 2680328 or 2680329;

    internal static bool SeriaShopRoom(uint town,uint area,int specialRun,uint specialParty,bool raidChannel) =>
        town==38 && area==1 && specialRun==0 && specialParty==0 && !raidChannel;

    private static int SeriaGoldPrice(uint item) => item switch
    {
        1106 or 1112 => 100,
        1107 or 1113 => 200,
        1108 or 1114 => 400,
        _ when SeriaShopGift(item) => 100,
        SeriaTitle => 1,
        _ => 0
    };

    internal static bool SeriaShopOffered(uint item) => item is >=3033 and <=3036 || SeriaGoldPrice(item)>0;

    // Staging only: a failed source, capacity, lock, or quantity check cannot
    // mutate the original character or charge any part of an order.
    private static NpcBuyResult? PlanSeriaShopPurchase(CharRow row,uint item,uint quantity)
    {
        if (row.Level<1 || quantity is 0 or >ushort.MaxValue ||
            quantity>StackCapacity(item) || item==SeriaTitle && quantity!=1) return null;

        bool cube=item is >=3033 and <=3036;
        int price=SeriaGoldPrice(item);
        if (!cube && price==0) return null;

        long goldCost=(long)price*quantity;
        int wallet=GetGold(row);
        if (goldCost>wallet) return null;

        var state=row.StateJson;
        var bag=GetInventory(row);
        if (cube)
        {
            var prices=new List<(uint Reason,int Slot,long TemplateId,long Count)>();
            if (!PlanLandMaterial(row,3037,5L*quantity,prices) ||
                PrepareBagRemoval(row,prices,out bag) is not {} paid) return null;
            state=paid.ToJsonString();
        }

        // PlaceInBag enforces the native tab, stack cap, locked existing
        // stacks and locked empty positions, including all fixed cube slots.
        if (!PlaceInBag(row,bag,item,quantity,out var gain,gear:item==SeriaTitle)) return null;
        string? next=WriteReceivedItems(row,state,bag);
        if (next==null) return null;
        if (goldCost!=0) next=WithGold(next,wallet-(int)goldCost);
        return new(row with {StateJson=next},gain.Slot,item,gain.Count);
    }

    internal NpcBuyResult? BuySeriaShopItem(CharRow expected,uint item,uint quantity)
    {
        var plan=PlanSeriaShopPurchase(expected,item,quantity);
        if (plan==null || CommitCharacterState(expected,plan.Row.StateJson) is not {} saved) return null;
        return plan with {Row=saved};
    }
}
