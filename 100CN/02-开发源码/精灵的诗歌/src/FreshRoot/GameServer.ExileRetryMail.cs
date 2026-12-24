#nullable enable
using System;
using System.Globalization;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class CharStore
{
    internal const uint ExileDisconnectTicket = 10318001;

    // Current CN100 persists both the charged admission and the server-only
    // disconnect queue. Accept only their exact matching, unsettled source.
    // Do not convert a stale, refunded or replaced admission into a letter.
    internal static AuctionEdit? PlanExileRetryMail(CharRow row,DateTimeOffset now,out long expires)
    {
        try{return TryPlanExileRetryMail(row,now,out expires);}
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or FormatException or ArgumentException or OverflowException)
        {
            expires=0;
            return null;
        }
    }

    private static AuctionEdit? TryPlanExileRetryMail(CharRow row,DateTimeOffset now,out long expires)
    {
        expires=0;
        if(row.Level<100 || now.Year is <2000 or >9998 || !SpecialWeekly(ExileDisconnectTicket) ||
           !SpecialSingle(ExileDisconnectTicket) || JsonNode.Parse(row.StateJson) is not JsonObject root ||
           root[WeeklyRetries] is not JsonObject queue || root["exile_entry_unlimited"]!=null ||
           root["exile_entry_prepaid"]!=null) return null;
        if(root["exile_entry_id"] is not JsonValue id ||
           !id.TryGetValue<long>(out long ticks) || ticks<=0 ||
           ticks>DateTime.MaxValue.Ticks-TimeSpan.FromSeconds(ExileRun.PlaySeconds+300).Ticks ||
           root["exile_entry_mode"] is not JsonValue modeValue ||
           !modeValue.TryGetValue<int>(out int mode) || mode is not (0 or 2 or 6) ||
           ReadCount(root,"exile_entry_fatigue")!=ExileRun.FatigueCost ||
           ReadCount(root,"exile_weekly")<=0) return null;
        string key=$"7/{ticks}",week=DungeonCountsWeek(now);
        var started=new DateTimeOffset(ticks,TimeSpan.Zero);
        if(root["exile_entry_week"] is not JsonValue recordedWeek ||
           !recordedWeek.TryGetValue<string>(out var entryWeek) || entryWeek!=week ||
           root["exile_entry_day"] is not JsonValue recordedDay ||
           !recordedDay.TryGetValue<string>(out var entryDay) || entryDay!=DungeonCountsDay(started) ||
           DungeonCountsWeek(started)!=week ||
           root["dungeon_counts_week"] is not JsonValue countsWeek ||
           !countsWeek.TryGetValue<string>(out var currentWeek) || currentWeek!=week ||
           queue[key] is not JsonObject pending || ReadCount(pending,"kind")!=7 ||
           pending["paid_weekly"] is not JsonValue paidCount ||
           !paidCount.TryGetValue<int>(out int paid) || paid is <1 or >ExileRun.WeeklyCap ||
           ReadCount(root,"exile_weekly")!=paid ||
           pending["week"] is not JsonValue pendingWeek ||
           !pendingWeek.TryGetValue<string>(out var savedWeek) || savedWeek!=week ||
           pending["entry"] is not JsonValue pendingId || !pendingId.TryGetValue<long>(out var savedTicks) ||
           savedTicks!=ticks || pending["due"] is not JsonValue dueValue ||
           !dueValue.TryGetValue<long>(out var due) || due<ticks+TimeSpan.FromSeconds(300).Ticks ||
           due>now.UtcTicks || due>ticks+TimeSpan.FromSeconds(ExileRun.PlaySeconds+300).Ticks)
            return null;

        // PlaceInBag can fail for malformed inventory or locked empty slots.
        // Do not mail on those failures; require every actual native slot to
        // be occupied, including the quickbar if applicable. Only this proven
        // capacity fallback is in scope (the ordinary bag path stays first).
        var inventory=GetInventory(row);
        if(root["inventory"] is not JsonArray raw || raw.Count!=inventory.Count ||
           inventory.Select(i=>i.Slot).Distinct().Count()!=inventory.Count) return null;
        var range=BagRange(row,ExileDisconnectTicket);
        var occupied=inventory.Select(i=>i.Slot).ToHashSet();
        if(range.Start!=65 || range.End<range.Start || range.End>120 ||
           Enumerable.Range(range.Start,range.End-range.Start+1).Any(i=>!occupied.Contains(i)) ||
           Enumerable.Range(3,6).Any(i=>!occupied.Contains(i)) ||
           PlaceInBag(row,inventory,ExileDisconnectTicket,1,out _)) return null;

        if(!DateTime.TryParseExact(week,"yyyyMMdd",CultureInfo.InvariantCulture,
           DateTimeStyles.None,out var thursday)) return null;
        var deadline=new DateTimeOffset(thursday.AddDays(7).AddHours(6),TimeSpan.FromHours(8));
        if(deadline<=now)return null;
        expires=deadline.ToUnixTimeSeconds();
        // Exact same debit sealing and once-only fatigue credit as the
        // existing successful bag delivery. This is only a proposed edit.
        root.Remove("exile_entry_fatigue");
        root["exile_entry_prepaid"]=true;
        queue.Remove(key);
        if(queue.Count==0)root.Remove(WeeklyRetries);
        return new AuctionEdit(row,row with {StateJson=root.ToJsonString()});
    }
}

public sealed partial class GameServer
{
    // Must be called under the existing auction lock. Both character and
    // mailbox use the existing prepared-change receipt; rollback leaves the
    // original pending compensation, and recovery can only deliver it once.
    private CharRow? CommitExileRetryMail(AuctionState state,CharRow row,DateTimeOffset now)
    {
        if(CharStore.PlanExileRetryMail(row,now,out long deadline) is not {} edit)return null;
        long stamp=now.ToUnixTimeSeconds();
        var inbox=state.Mails.Where(m=>IsRecipient(m,row.Id,row.AccountId,stamp)).ToArray();
        if(inbox.Length>=100 || inbox.Sum(m=>Math.Max(1,m.Items.Count(i=>!i.Claimed)))>=255)
            return null;
        var change=BeginAuctionChange(state);
        var letter=QueueAuctionMail(change.Added,row.Id,row.AccountId,"冒险家公会",
            "地下城断线补偿","断线等待结束，背包空间不足。本次流放者山脉入场券已寄到邮箱，请在周四早上6点前领取并使用。",
            0,0,[(CharStore.ExileDisconnectTicket,1)]);
        letter.CreatedAt=stamp;
        letter.ExpiresAt=deadline;
        return CommitAuctionChange(state,change,edit)?edit.After:null;
    }

    private async Task MaybeDeliverExileRetryMailAsync(GameSession s,DateTimeOffset now)
    {
        if(s.Phase!="Town" || s.SpecialRunKind!=0 || s.Stream is not {} stream ||
           s.Selected is not {} row || s.Account!=row.AccountId || !CurrentPlayer(s) ||
           CharStore.PlanExileRetryMail(row,now,out _) is null)return;
        AuctionState state;
        try{state=await EnsureAuctionStateAsync();}
        catch(Exception ex) when(ex is DbException or IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
        {
            _log.Write($"DIAG exile-retry-mail deferred char={row.Id} reason={ex.GetType().Name}");
            return;
        }
        bool sent=false;
        await _auctionLock.WaitAsync();
        try
        {
            if(!CurrentPlayer(s) || s.Selected!=row || s.Account!=row.AccountId ||
               s.Phase!="Town" || s.SpecialRunKind!=0 || s.Stream!=stream ||
               _store.FindCharacter(row.Id)!=row)return;
            // The mailbox lock may be held across the weekly reset. Use
            // a fresh server timestamp before the final plan and write.
            if(CommitExileRetryMail(state,row,DateTimeOffset.UtcNow) is {} saved)
            {
                ApplyTicketRow(s,saved);
                sent=true;
            }
        }
        finally{_auctionLock.Release();}
        if(sent)
        {
            await AlarmMailboxAsync(row.Id);
            await ActivityFeedbackAsync(stream,s,"流放者山脉断线补偿已寄到邮箱，请在周四早上6点前领取并使用。");
        }
    }
}
