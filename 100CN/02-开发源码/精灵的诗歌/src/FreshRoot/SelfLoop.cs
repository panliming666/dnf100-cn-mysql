#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

internal sealed record LoopExchangeResult(long Offer,long Version,int Times,int Successes,long At=0,bool Replayed=false);
internal static class LoopExchange
{
    internal static int Roll(int chance,int times,Random random)
    {
        if(chance is <1 or >10000 || times is <1 or >100)throw new ArgumentOutOfRangeException();
        int successes=0;for(int i=0;i<times;i++)if(random.Next(10000)<chance)successes++;return successes;
    }
    internal static string Window(string limit,DateTimeOffset time)
    {
        var date=time.ToOffset(TimeSpan.FromHours(8)).AddHours(-6).Date;
        return limit switch
        {
            "daily"=>date.ToString("yyyyMMdd"),
            "weekly"=>date.AddDays(-((int)date.DayOfWeek+6)%7).ToString("yyyyMMdd"),
            "monthly"=>date.ToString("yyyyMM"),
            "lifetime"=>"all",_=>"none"
        };
    }
}

public sealed partial class CharStore
{
    internal (CharRow? Row,LoopExchangeResult? Result,string Error) ExchangeLoop(CharRow row,long id,long version,
        int times,string requestKey,int successes,DateTimeOffset now)
    {
        lock(_gate)
        {
            if(times is <1 or >100 || successes<0 || successes>times || requestKey.Length>160 ||
                !_file.Characters.Contains(row))return (null,null,"角色状态已变化，请重新打开商店。");
            var root=JsonNode.Parse(row.StateJson)!.AsObject();
            if(root["selfloop_receipts"]?[requestKey] is {} previous)
            {
                var replay=previous.Deserialize<LoopExchangeResult>()!;
                return replay.Offer==id && replay.Version==version && replay.Times==times
                    ? (row,replay with {Replayed=true},""):(null,null,"该操作编号对应另一笔兑换。");
            }
            var offer=OperatingRules().Offers.SingleOrDefault(o=>o.Id==id);
            if(offer==null || !offer.Enabled || offer.Version!=version || row.Job is <0 or >15 ||
                (offer.Jobs&(1<<row.Job))==0)return (null,null,"商品已变更、下架或不适合当前职业，请重新查看。");
            if(offer.Chance==10000 && successes!=times)return(null,null,"确定性商品缺少完整成功结果。");
            string counter=$"{row.AccountId}/{id}/{offer.Limit}/{LoopExchange.Window(offer.Limit,now)}";
            long used=_file.OperatingLimits.GetValueOrDefault(counter);
            if(offer.Limit!="none" && used+times>offer.LimitCount)return (null,null,"本账号已达到这件商品的限购次数。");
            var bag=GetInventory(row);long gold=GetGold(row),cera=GetCera(row);
            foreach(var cost in offer.Costs)
            {
                long count=checked(cost.Count*times);
                if(count>int.MaxValue)return (null,null,"单次兑换数量过大。");
                if(cost.Kind=="gold"){gold-=count;if(gold<0)return(null,null,"金币不足。");continue;}
                if(cost.Kind=="cera"){cera-=count;if(cera<0)return(null,null,"点券不足。");continue;}
                foreach(var entry in bag.OrderBy(i=>i.Slot).ToArray())
                {
                    if(count==0)break;
                    if(LockedInBag(row,entry.Slot))continue;
                    bool gear=DungeonRewards.IsEquipment(entry.ItemId);
                    if(cost.Kind=="item" ? entry.ItemId!=cost.Item : !gear || EquipmentMetadata.Rarity(entry.ItemId)!=cost.Rarity ||
                        cost.Item!=0 && entry.ItemId!=cost.Item)continue;
                    if(gear)
                    {
                        if(PcRoomRental.IsRental(entry.ItemId) || PrivilegeRentals.Contains(entry.ItemId))continue;
                        var option=GetCraftState(row).GetValueOrDefault(entry.Slot);
                        if(option!=null && (option.Upgrade!=0 || option.Forge!=0 || option.Value!=0 || option.EnchantCard!=0 ||
                            option.NoDisassembly || option.NoEpicExchange || option.GrowthUntil!=0 ||
                            !string.IsNullOrEmpty(option.Myth) || !string.IsNullOrEmpty(option.Gems) || option.Emblems is {Length:>0}))continue;
                    }
                    int take=checked((int)Math.Min(count,entry.Count));
                    if(!ConsumeCraft(bag,entry.Slot,entry.ItemId,take))return(null,null,"材料发生变化，请刷新背包。");
                    count-=take;
                }
                if(count!=0)return(null,null,"可用材料不足；锁定或带打造属性的装备不参与回收。");
            }
            long prizeGold=checked(offer.Reward.Gold*successes),prizeCera=checked((long)offer.Reward.Cera*successes);
            if(prizeCera>int.MaxValue)return(null,null,"奖励点券超过单次上限，请减少次数。");
            var items=offer.Reward.Items.Select(i=>new OperatingItem(i.Item,checked(i.Count*successes))).Where(i=>i.Count>0).ToArray();
            var paid=WithCera(WithGold(WithInventory(row.StateJson,bag),checked((int)gold)),checked((int)cera));
            paid=ForgetMissingCraft(paid,bag);
            var rewarded=PlanOperatingReward(row,paid,"selfloop:"+requestKey,new(prizeGold,(int)prizeCera,items),false,"循环商店兑换奖励");
            if(rewarded==null)return(null,null,"奖励容量或余额超过上限，未扣材料。");
            root=JsonNode.Parse(rewarded)!.AsObject();
            var result=new LoopExchangeResult(id,version,times,successes,now.ToUnixTimeSeconds());
            (root["selfloop_receipts"]??=new JsonObject()).AsObject()[requestKey]=JsonSerializer.SerializeToNode(result);
            var next=_file.StageRoster();
            next.Characters[next.Characters.FindIndex(c=>c.Id==row.Id)]=row with {StateJson=root.ToJsonString()};
            next.OperatingLimits=new(_file.OperatingLimits.Where(p=>
            {
                var parts=p.Key.Split('/');
                return parts.Length!=4 || parts[2] is not ("daily" or "weekly" or "monthly") ||
                    parts[3]==LoopExchange.Window(parts[2],now);
            }).ToDictionary(p=>p.Key,p=>p.Value));
            if(offer.Limit!="none")next.OperatingLimits[counter]=checked(used+times);
            try{SaveFile(next);}
            catch(Exception ex)when(ex is IOException or System.Data.Common.DbException or InvalidOperationException)
            {return(null,null,"本次兑换未提交，请沿用本次操作重试。");}
            return(FindCharacter(row.Id),result,"");
        }
    }
}

public sealed partial class GameServer
{
    private async Task<bool> TryLoopChatAsync(Stream stream,GameSession s,NativeChat.Request request)
    {
        if(request.Mode!=0 || s.Selected is not {} row)return false;
        var words=request.Text.Trim().Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(words.Length==0 || words[0] is not ("循环商店" or "兑换" or "回收"))return false;
        if(s.Phase!="Town"){await ActivityFeedbackAsync(stream,s,"请在城镇使用循环商店。");return true;}
        var settings=_store.OperatingRules();
        if(words[0]=="循环商店")
        {
            int page=words.Length>1 && int.TryParse(words[1],out var requested)?Math.Max(1,requested):1;
            var offers=settings.Offers.Where(o=>o.Enabled && row.Job is >=0 and <=15 && (o.Jobs&(1<<row.Job))!=0).OrderBy(o=>o.Tag).ThenBy(o=>o.Id).ToArray();
            await ActivityTextAsync(stream,s,$"循环商店 {page}/{Math.Max(1,(offers.Length+7)/8)}：输入“兑换 编号 次数”或“回收 编号 次数”。");
            foreach(var offer in offers.Skip((page-1)*8).Take(8))
            {
                s.LoopViewed[offer.Id]=offer.Version;
                string costs=string.Join("＋",offer.Costs.Select(c=>$"{(c.Kind=="gold"?"金币":c.Kind=="cera"?"点券":c.Kind=="gear"?$"品质{c.Rarity}装备":$"物品{c.Item}")}×{c.Count}"));
                await ActivityTextAsync(stream,s,$"{offer.Id} {offer.Name}｜{costs}｜成功率 {offer.Chance/100m}%｜{offer.Limit} {offer.LimitCount}");
            }
            if(offers.Length==0)await ActivityTextAsync(stream,s,"当前没有已上架商品，管理员可在运营配置中上架。");
            return true;
        }
        if(words.Length is <2 or >3 || !long.TryParse(words[1],out long id) ||
            words.Length==3 && !int.TryParse(words[2],out _) || !s.LoopViewed.TryGetValue(id,out long version))
        {await ActivityFeedbackAsync(stream,s,"请先输入“循环商店”查看商品，再输入“兑换 编号 次数”。");return true;}
        int times=words.Length==3?int.Parse(words[2]):1;
        var chosen=settings.Offers.SingleOrDefault(o=>o.Id==id);
        if(chosen==null || chosen.Recipe!=(words[0]=="回收") || times is <1 or >100)
        {await ActivityFeedbackAsync(stream,s,"商品类型或次数有误；每次允许 1～100 次。");return true;}
        string key=$"{s.OperatingSession:N}/{s.OperatingEpoch}/{s.OperatingSequence}";
        if(!s.LoopRolls.TryGetValue(key,out var roll))
        {
            roll=(id,version,times,LoopExchange.Roll(chosen.Chance,times,Random.Shared));
            if(s.LoopRolls.Count>=256)s.LoopRolls.Remove(s.LoopRolls.Keys.First());
            s.LoopRolls[key]=roll;
        }
        if(roll.Id!=id || roll.Version!=version || roll.Times!=times)
        {await ActivityFeedbackAsync(stream,s,"该请求序号已用于另一笔兑换。");return true;}
        var result=_store.ExchangeLoop(row,id,version,times,key,roll.Successes,DateTimeOffset.UtcNow);
        if(result.Row==null){await ActivityFeedbackAsync(stream,s,result.Error);return true;}
        ApplyTicketRow(s,result.Row);
        await SendQuestInventoryChangesAsync(stream,s,row,result.Row);
        await SendAsync(stream,s,0,14,Packets.GoldWallet14((uint)CharStore.GetGold(result.Row)),"loop-gold14");
        await SendAsync(stream,s,0,53,Packets.CeraWallet53(CharStore.GetCera(s.Selected)),"loop-wallet53");
        await DeliverOperatingMailAsync(s);
        await ActivityTextAsync(stream,s,$"{chosen.Name}：已提交 {times} 次，成功 {result.Result!.Successes} 次。奖励已保存。"+
            (result.Result.Replayed?"（沿用本次已提交结果）":""));return true;
    }
}
