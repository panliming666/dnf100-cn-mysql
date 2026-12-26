#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FreshRoot;

internal sealed record PickupRule(long Id,bool Enabled,long Item,int MinRarity,long MinimumCount,int Cera,
    OperatingItem[] Items,bool Announce,bool ItemLink,string Name,string Message,uint Dungeon=0);
internal sealed record ExchangeCost(string Kind,long Item,long Count,int Rarity=-1);
internal sealed record LoopOffer(long Id,long Version,bool Enabled,string Name,string Tag,ushort Jobs,
    ExchangeCost[] Costs,OperatingReward Reward,int Chance,string Limit,int LimitCount,bool Recipe);
internal sealed record OperatingSettings(long Revision,PickupRule[] Pickup,LoopOffer[] Offers)
{
    internal static readonly OperatingSettings Empty=new(0,[],[]);
    internal static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    internal static void Validate(OperatingSettings value)
    {
        if(value.Revision<0 || value.Pickup==null || value.Offers==null || value.Pickup.Length>100 || value.Offers.Length>300 ||
            value.Pickup.Select(p=>p.Id).Distinct().Count()!=value.Pickup.Length || value.Offers.Select(p=>p.Id).Distinct().Count()!=value.Offers.Length)
            throw new InvalidDataException("运营规则数量或编号重复。");
        bool Text(string? text,int max)=>text!=null && text.Length<=max && !text.Any(char.IsControl);
        void Item(OperatingItem i)
        {
            if(i==null || i.Count is <=0 or >1000000 || !GameServer.KnownOperatingItem(i.Item))throw new InvalidDataException("奖励物品编号或数量未通过目录校验。");
        }
        void Reward(OperatingReward reward)
        {
            if(reward==null || reward.Gold is <0 or >100000000 || reward.Cera is <0 or >100000000 || reward.Items==null || reward.Items.Length>10)
                throw new InvalidDataException("奖励数量超过单次配置上限。");
            foreach(var i in reward.Items)Item(i);
        }
        foreach(var rule in value.Pickup)
        {
            if(rule.Id<=0 || rule.Item<0 || rule.Item!=0 && !GameServer.KnownOperatingItem(rule.Item) || rule.MinRarity is <0 or >7 ||
                rule.MinimumCount is <1 or >1000000 || rule.Cera is <0 or >100000000 || rule.Items==null || rule.Items.Length>10 ||
                !Text(rule.Name,60) || !Text(rule.Message,160))throw new InvalidDataException("拾取规则的编号、范围或播报文字无效。");
            foreach(var i in rule.Items)Item(i);
        }
        foreach(var offer in value.Offers)
        {
            if(offer.Id<=0 || offer.Version<0 || !Text(offer.Name,50) || string.IsNullOrWhiteSpace(offer.Name) || !Text(offer.Tag,20) ||
                offer.Jobs==0 || offer.Costs==null || offer.Costs.Length is <1 or >10 || offer.Chance is <1 or >10000 ||
                !offer.Recipe && (offer.Chance!=10000 || offer.Costs.Length!=1) ||
                offer.Limit is not ("none" or "daily" or "weekly" or "monthly" or "lifetime") || offer.LimitCount<0 || offer.Limit!="none" && offer.LimitCount==0)
                throw new InvalidDataException("商店的价格、概率或限购配置无效。");
            foreach(var cost in offer.Costs)
            {
                if(cost.Count is <1 or >100000000 || cost.Kind is not ("item" or "gold" or "cera" or "gear") ||
                    cost.Kind=="item" && !GameServer.KnownOperatingItem(cost.Item) ||
                    cost.Kind=="gear" && (cost.Rarity is <0 or >7 || cost.Item!=0 && !DungeonRewards.IsEquipment(cost.Item)))
                    throw new InvalidDataException("回收材料或货币价格无效。");
            }
            Reward(offer.Reward);
        }
    }
}

public sealed partial class CharStore
{
    internal object OperatingHistory()
    {
        lock(_gate)
            return _file.Characters.SelectMany(row=>
                (JsonNode.Parse(row.StateJson)?["selfloop_receipts"] as JsonObject??new JsonObject())
                    .Select(p=>new {Character=row.Id,Name=row.Name,RequestId=p.Key,Result=p.Value!.Deserialize<LoopExchangeResult>()!}))
                .OrderByDescending(p=>p.Result.At).Take(100).ToArray();
    }
    private OperatingSettings? operatingSettings;
    private readonly object operatingConfigGate=new();
    internal OperatingSettings OperatingRules(bool refresh=false)
    {
        lock(operatingConfigGate)
        {
            if(!refresh && operatingSettings!=null)return operatingSettings;
            byte[]? saved=ReadNativeDocument("operating-settings-v1");
            var value=saved==null?OperatingSettings.Empty:JsonSerializer.Deserialize<OperatingSettings>(saved,OperatingSettings.Json)
                ??throw new InvalidDataException("运营配置读取失败。");
            OperatingSettings.Validate(value);return operatingSettings=value;
        }
    }

    internal OperatingSettings SaveOperatingRules(OperatingSettings requested)
    {
        lock(operatingConfigGate)
        {
            var current=OperatingRules(true);
            if(requested.Revision!=current.Revision)throw new InvalidDataException("运营配置已更新，请重新读取后修改。");
            OperatingSettings.Validate(requested);
            var offers=requested.Offers.Select(offer=>offer with
            { Version=checked(current.Revision+1) }).ToArray();
            var next=requested with {Revision=checked(current.Revision+1),Offers=offers};
            SaveNativeDocument("operating-settings-v1",JsonSerializer.SerializeToUtf8Bytes(next,OperatingSettings.Json));
            return operatingSettings=next;
        }
    }

    private string? PlanPickupRules(CharRow row,string state,string pickupKey,long item,long count,uint dungeon)
    {
        var rules=OperatingRules().Pickup.Where(r=>r.Enabled && count>=r.MinimumCount &&
            (r.Dungeon==0 || r.Dungeon==dungeon) &&
            (r.Item==item || r.Item==0 && EquipmentMetadata.WornSlot(item)>=0 && EquipmentMetadata.Rarity(item)>=r.MinRarity));
        foreach(var rule in rules)
        {
            string key=$"{pickupKey}/rule:{rule.Id}";
            var rewarded=PlanOperatingReward(row,state,key,new(0,rule.Cera,rule.Items),true,"拾取额外奖励");
            if(rewarded==null)return null;
            state=rewarded;
            if(rule.Announce)
            {
                var root=JsonNode.Parse(state)!.AsObject();
                (root["pending_pickup_announcements"]??=new JsonObject()).AsObject()[key]=JsonSerializer.SerializeToNode(
                    new PickupAnnouncement(row.Name,item,count,rule.Name,rule.Message,rule.ItemLink));
                state=root.ToJsonString();
            }
        }
        return state;
    }
}

public sealed partial class GameServer
{
    internal static bool KnownOperatingItem(long item)=>item is >0 and <=int.MaxValue &&
        (AuctionBotPool.Any(i=>i.ItemId==item) || EquipmentMetadata.WornSlot(item)>=0 || CashShopCatalog.Offers.Values.Any(o=>o.Item==item)) &&
        GiftCatalog.AvatarSlot(item)<0 && !GiftCatalog.IsCreature(item) && !GiftCatalog.IsCreatureArtifact(item);
}
