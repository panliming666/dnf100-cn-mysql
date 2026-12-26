#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

internal sealed record OperatingItem(long Item,long Count);
internal sealed record OperatingReward(long Gold,int Cera,OperatingItem[] Items);
internal sealed record OperatingMail(string Title,OperatingItem[] Items);

public sealed partial class CharStore
{
    internal const string OperatingMailQueue="pending_operating_mail";

    // Pure planner. Currency, receipt, inventory and durable mail outbox are
    // committed together through the existing MySQL snapshot transaction.
    private static string? PlanOperatingReward(CharRow row,string state,string key,OperatingReward reward,
        bool mailAlways,string title)
    {
        var root=JsonNode.Parse(state)!.AsObject();
        var receipts=(root["operating_receipts"]??=new JsonObject()).AsObject();
        if (receipts.ContainsKey(key)) return state;
        var current=row with {StateJson=state};
        long gold=(long)GetGold(current)+reward.Gold, cera=(long)GetCera(current)+reward.Cera;
        if (gold is <0 or >int.MaxValue || cera is <0 or >int.MaxValue ||
            reward.Items.Length>50 || reward.Items.Any(i=>i.Item<=0 || i.Count is <=0 or >int.MaxValue)) return null;
        string? withItems=state;
        if (!mailAlways && reward.Items.Length>0)
        {
            var inventory=GetInventory(current);
            foreach (var item in reward.Items)
                if (!PlaceInBag(current,inventory,item.Item,item.Count,out _,gear:DungeonRewards.IsEquipment(item.Item)))
                { withItems=null; break; }
            if (withItems!=null) withItems=WriteReceivedItems(current,state,inventory);
        }
        if (withItems!=null && !mailAlways) root=JsonNode.Parse(withItems)!.AsObject();
        else if (reward.Items.Length>0)
            (root[OperatingMailQueue]??=new JsonObject()).AsObject()[key]=
                JsonSerializer.SerializeToNode(new OperatingMail(title,reward.Items));
        root["gold"]=(int)gold;
        root["cera"]=(int)cera;
        (root["operating_receipts"]??=new JsonObject()).AsObject()[key]=JsonSerializer.SerializeToNode(reward);
        return root.ToJsonString();
    }

    internal CharRow? GrantOperatingReward(CharRow row,string key,OperatingReward reward,bool mailAlways,string title)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length>180) return null;
        var plan=PlanOperatingReward(row,row.StateJson,key,reward,mailAlways,title);
        return plan==null ? null : plan==row.StateJson ? FindCharacter(row.Id) : CommitCharacterState(row,plan);
    }

    internal CharRow? ConfirmOperatingMail(CharRow row,IEnumerable<string> keys)
    {
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        if (root[OperatingMailQueue] is not JsonObject pending) return row;
        foreach (string key in keys) pending.Remove(key);
        if (pending.Count==0) root.Remove(OperatingMailQueue);
        return CommitCharacterState(row,root.ToJsonString());
    }
}

public sealed partial class GameServer
{
    private async Task DeliverOperatingMailAsync(GameSession s)
    {
        var row=s.Selected;
        if (row==null || !CurrentPlayer(s) || !row.StateJson.Contains(CharStore.OperatingMailQueue,StringComparison.Ordinal)) return;
        var auction=await EnsureAuctionStateAsync();
        bool sent=false;
        await _auctionLock.WaitAsync();
        try
        {
            if (_store.FindCharacter(row.Id)!=row || s.Selected!=row) return;
            var pending=JsonNode.Parse(row.StateJson)?[CharStore.OperatingMailQueue] as JsonObject;
            if (pending==null) return;
            var completed=new List<string>();
            foreach (var (key,value) in pending)
            {
                var delivery=value?.Deserialize<OperatingMail>()??throw new InvalidDataException("Invalid operating mail outbox");
                var added=new List<AuctionMail>();var markers=new List<string>();
                int before=auction.Mails.Count;ulong next=auction.NextId;
                try
                {
                    for (int i=0;i<delivery.Items.Length;i++)
                    {
                        string marker=$"operating/{row.AccountId}/{row.Id}/{key}/{i}";
                        if (!auction.StoryCardDeliveries.Add(marker)) continue;
                        markers.Add(marker);
                        var item=delivery.Items[i];
                        added.Add(AppendAuctionMail(auction,row.Id,row.AccountId,"系统奖励",delivery.Title,
                            "奖励已保存，请领取附件。",0,0,[(item.Item,item.Count)],deferSave:true));
                    }
                    if (added.Count>0 && !SaveAuctionState(auction)) throw new IOException("Operating mail not committed");
                }
                catch
                {
                    if (auction.Mails.Count>before) auction.Mails.RemoveRange(before,auction.Mails.Count-before);
                    auction.NextId=next;
                    foreach(string marker in markers)auction.StoryCardDeliveries.Remove(marker);
                    throw;
                }
                sent|=added.Count>0;completed.Add(key);
            }
            if (completed.Count>0 && _store.ConfirmOperatingMail(row,completed) is {} saved) ApplyTicketRow(s,saved);
        }
        finally { _auctionLock.Release(); }
        if(sent) await AlarmMailboxAsync(row.Id);
    }
}
