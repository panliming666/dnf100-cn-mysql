#nullable enable
using System;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class CharStore
{
    // A native awakening tournament may fill its material tab between admission
    // and the fourth win. Only genuine physical capacity failure qualifies.
    // Keep the original inventory and readiness in the same existing mail CAS.
    internal static AuctionEdit? PlanTournamentRewardMail(CharRow row,SoulTournament run)
    {
        try
        {
            if(run.Practice || run.PublicMatch || !run.Crowned || run.Character!=row.Id ||
               !ReferenceEquals(SoulTournament.Find(run.Rules.Dungeon),run.Rules) ||
               run.Rules.Material is not (3329 or 3323) ||
               run.Quest==0 || SoulTournament.EligibleStep(row,run.Rules)!=run.Quest ||
               QuestRewards.IsEquipment(run.Rules.Material) ||
               EquipmentMetadata.WornSlot(run.Rules.Material)>=0 ||
               SeparateCopies(run.Rules.Material) || StackCapacity(run.Rules.Material)<1 ||
               JsonNode.Parse(row.StateJson) is not JsonObject root ||
               root["inventory"] is not JsonArray raw) return null;
            var inventory=GetInventory(row);
            if(raw.Count!=inventory.Count || inventory.Select(x=>x.Slot).Distinct().Count()!=inventory.Count)
                return null;
            foreach(var cell in raw)
            {
                if(cell is not JsonArray a || a.Count!=3 ||
                   a[0] is not JsonValue slot || !slot.TryGetValue<int>(out int s) ||
                   a[1] is not JsonValue item || !item.TryGetValue<long>(out long id) ||
                   a[2] is not JsonValue count || !count.TryGetValue<long>(out long n) ||
                   !inventory.Contains((s,id,n))) return null;
            }
            var range=BagRange(row,run.Rules.Material);
            if(range.Start!=121 || range.End<121 || range.End>176) return null;
            var occupants=inventory.Where(x=>x.Slot>=range.Start && x.Slot<=range.End).ToArray();
            if(occupants.Length!=range.End-range.Start+1 ||
               occupants.Any(x=>!AllowedBagPosition(row,x.ItemId,x.Slot) ||
                   x.Count>StackCapacity(x.ItemId)) ||
               occupants.Any(x=>x.ItemId==run.Rules.Material &&
                   x.Count<StackCapacity(run.Rules.Material)) ||
               PlaceInBag(row,inventory,run.Rules.Material,1,out _)) return null;

            if(root["wisdom_map_ready"] is null)
                root["wisdom_map_ready"]=new JsonObject();
            if(root["wisdom_map_ready"] is not JsonObject ready) return null;
            ready[run.Quest.ToString()]=true;
            return new AuctionEdit(row,row with {StateJson=root.ToJsonString()});
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or FormatException
            or ArgumentException or OverflowException)
        {
            return null;
        }
    }
}

public sealed partial class GameServer
{
    // Caller holds the auction lock; existing prepared change recovery handles
    // the roster revision and the mailbox receipt together.
    private CharRow? CommitTournamentRewardMail(AuctionState state,CharRow row,SoulTournament run)
    {
        if(CharStore.PlanTournamentRewardMail(row,run) is not {} edit)return null;
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var inbox=state.Mails.Where(m=>IsRecipient(m,row.Id,row.AccountId,now)).ToArray();
        if(inbox.Length>=100 || inbox.Sum(m=>Math.Max(1,m.Items.Count(i=>!i.Claimed)))>=255)
            return null;
        var change=BeginAuctionChange(state);
        QueueAuctionMail(change.Added,row.Id,row.AccountId,"素喃大会","大会奖励",
            "本次大会材料背包已满，获胜奖励已寄送。",0,0,[(run.Rules.Material,1)]);
        return CommitAuctionChange(state,change,edit)?edit.After:null;
    }

    private async Task<CharRow?> TryMailTournamentRewardAsync(GameSession s,SoulTournament run,CharRow row)
    {
        if(!CurrentPlayer(s) || s.Selected!=row || !run.Current(s) ||
           s.SoulTournament!=run || s.PlayerDead || s.SettlementPublished ||
           CharStore.PlanTournamentRewardMail(row,run) is null) return null;
        AuctionState state;
        try{state=await EnsureAuctionStateAsync();}
        catch(Exception ex) when(ex is DbException or IOException or JsonException
            or UnauthorizedAccessException or InvalidDataException)
        {
            _log.Write($"DIAG tournament-mail deferred char={row.Id} reason={ex.GetType().Name}");
            return null;
        }
        await _auctionLock.WaitAsync();
        try
        {
            if(!CurrentPlayer(s) || s.Selected!=row || !run.Current(s) ||
               s.SoulTournament!=run || s.PlayerDead || s.SettlementPublished ||
               _store.FindCharacter(row.Id)!=row) return null;
            return CommitTournamentRewardMail(state,row,run);
        }
        finally{_auctionLock.Release();}
    }
}
