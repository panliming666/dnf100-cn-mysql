#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FreshRoot;

/// <summary>
/// Pure planning contract for Gitee GM create/login gift activities.
/// Not registered with GM API, town dispatch, storage or mailbox.
/// A plan is only a candidate, never a completed grant.
/// </summary>
public static class GiteeLoginGiftPlanner
{
    public enum Scope { PerCharacter, PerAccount }
    public enum Cohort { NewCharacter, ExistingCharacter }
    public enum ReceiptState { Pending, Delivered, Failed }
    public enum Status
    {
        Disabled, InvalidConfiguration, OutsideWindow, UnknownRecipient,
        UnknownCreationTime, CohortDisabled, ReceiptConflict, AlreadyReceived,
        PendingOtherRecipient, ResumePendingForFurtherValidation, ReadyForFurtherValidation
    }

    public sealed record Attachment(long ItemId,long Count);
    public sealed record Gift(bool Enabled,string Title,string Body,long Gold,IReadOnlyList<Attachment> Attachments);
    public sealed record Window(DateTimeOffset StartUtc,DateTimeOffset? EndUtc);
    // The original stored campaign has a positive long identity. Zero is
    // reserved for configuration creation, not a campaign eligible to grant.
    public sealed record Activity(long Id,string Name,bool Enabled,DateTimeOffset StartUtc,DateTimeOffset? EndUtc,
        Scope ClaimScope,Gift? NewCharacterGift,Gift? ExistingCharacterGift)
    {
        public static Activity Disabled => new(0,"",false,DateTimeOffset.UnixEpoch,null,Scope.PerCharacter,null,null);
    }

    // Gitee's durable uniqueness is (campaign, scope); the scope string
    // is account:<account> or character:<id>. Creation time authenticates
    // the recipient snapshot but is not a different claim key.
    public sealed record ClaimKey(long CampaignId,string ScopeKey);
    public sealed record Receipt(ClaimKey Key,int RecipientCharacterId,ReceiptState State);
    public sealed record DeliveryPlan(ClaimKey Claim,int CharacterId,string AccountId,long Created,
        Cohort Cohort,Gift Gift);
    public sealed record Decision(Status Status,DeliveryPlan? Plan=null);

    // The reference web operation defaults an unspecified start to server
    // time. Its storage records Unix milliseconds. No clock is read here;
    // the caller explicitly supplies the same trusted time.
    public static Window? PrepareWindow(DateTimeOffset? requestedStart,DateTimeOffset? requestedEnd,DateTimeOffset now)
    {
        var start=DateTimeOffset.FromUnixTimeMilliseconds((requestedStart??now).ToUnixTimeMilliseconds());
        var end=requestedEnd is {} e?DateTimeOffset.FromUnixTimeMilliseconds(e.ToUnixTimeMilliseconds()):(DateTimeOffset?)null;
        return end is {} stop&&stop<=start?null:new(start,end);
    }

    private static bool ValidGift(Gift? gift)
    {
        if(gift==null||gift.Title==null||gift.Title.Length>60||gift.Title.Any(char.IsControl)||
           gift.Body==null||gift.Body.Length>480||gift.Gold is <0 or >2_000_000_000L||
           gift.Attachments==null||gift.Enabled&&(string.IsNullOrWhiteSpace(gift.Title)||string.IsNullOrWhiteSpace(gift.Body)))
            return false;
        foreach(var item in gift.Attachments)
        {
            // Structural scalars only. The current core's temporary combat
            // identifiers cannot be granted. Template existence, supported
            // instances, real stack capacity and the reference 30-grid
            // attachment limit require later catalog-aware validation.
            if(item==null||item.ItemId<=0||item.ItemId>=uint.MaxValue||
               item.ItemId is >=490840000 and <=490851474||
               item.Count is <1 or >int.MaxValue)return false;
        }
        return true;
    }

    internal static bool ValidateStoredActivity(Activity a)=>
        a.Id>0&&!string.IsNullOrWhiteSpace(a.Name)&&a.Name.Length<=60&&
        a.ClaimScope is (Scope.PerCharacter or Scope.PerAccount)&&
        (a.EndUtc==null||a.EndUtc.Value>a.StartUtc)&&
        ValidGift(a.NewCharacterGift)&&ValidGift(a.ExistingCharacterGift)&&
        (!a.Enabled||a.NewCharacterGift!.Enabled||a.ExistingCharacterGift!.Enabled);

    private static string RoleScope(int role)=>"character:"+role.ToString(CultureInfo.InvariantCulture);
    private static string AccountScope(string account)=>"account:"+account;

    private static bool TryReceiptScope(Receipt receipt,out Scope scope)
    {
        scope=Scope.PerCharacter;
        if(receipt==null||receipt.Key==null||receipt.Key.CampaignId<=0||receipt.Key.ScopeKey==null||
           receipt.RecipientCharacterId is <1 or >65535||
           receipt.State is not (ReceiptState.Pending or ReceiptState.Delivered or ReceiptState.Failed))return false;
        var key=receipt.Key.ScopeKey;
        if(key.StartsWith("account:",StringComparison.Ordinal)&&key.Length>8)
        {
            scope=Scope.PerAccount;return true;
        }
        return key==RoleScope(receipt.RecipientCharacterId);
    }

    /// <summary>
    /// Caller must supply all current roles from the same authoritative
    /// account and the complete durable receipt list for this campaign.
    /// Future execution must recheck ownership, current TownReady state,
    /// activity revision, receipt reservation and validated native
    /// mail/instance/stack limits in an atomic commit. No I/O occurs here.
    /// </summary>
    public static Decision Evaluate(Activity? activity,CharRow? selected,
        IReadOnlyList<CharRow>? authoritativeAccountRoster,IReadOnlyCollection<Receipt>? existingClaims,
        DateTimeOffset now)
    {
        if(activity==null||!activity.Enabled)return new(Status.Disabled);
        if(!ValidateStoredActivity(activity))return new(Status.InvalidConfiguration);
        // Verified reference: inclusive start, exclusive nullable end.
        if(now<activity.StartUtc||activity.EndUtc is {} ends&&now>=ends)
            return new(Status.OutsideWindow);
        if(selected==null||selected.Id is <1 or >65535||string.IsNullOrWhiteSpace(selected.AccountId)||
           authoritativeAccountRoster==null||authoritativeAccountRoster.Count==0)
            return new(Status.UnknownRecipient);
        var roster=authoritativeAccountRoster;
        if(roster.Any(r=>r==null||r.Id is <1 or >65535||
            !string.Equals(r.AccountId,selected.AccountId,StringComparison.Ordinal))||
           roster.Select(r=>r.Id).Distinct().Count()!=roster.Count)
            return new(Status.UnknownRecipient);
        var authoritative=roster.SingleOrDefault(r=>r.Id==selected.Id);
        if(authoritative==null)return new(Status.UnknownRecipient);
        long created=CharStore.GetCreated(authoritative),nowSecond=now.ToUnixTimeSeconds();
        if(created<=0||created>nowSecond||CharStore.GetCreated(selected)!=created)
            return new(Status.UnknownCreationTime);
        long classified=created;
        if(activity.ClaimScope==Scope.PerAccount)
        {
            // Exactly classify by the known oldest character of the account.
            // Missing or future creation times are not assumed old.
            var dates=roster.Select(CharStore.GetCreated).ToArray();
            if(dates.Any(d=>d<=0||d>nowSecond))return new(Status.UnknownCreationTime);
            classified=dates.Min();
        }
        var cohort=classified>=activity.StartUtc.ToUnixTimeSeconds()?Cohort.NewCharacter:Cohort.ExistingCharacter;
        var source=cohort==Cohort.NewCharacter?activity.NewCharacterGift!:activity.ExistingCharacterGift!;
        if(!source.Enabled)return new(Status.CohortDisabled);
        if(existingClaims==null||existingClaims.Any(c=>c==null||c.Key==null))
            return new(Status.ReceiptConflict);
        var key=new ClaimKey(activity.Id,activity.ClaimScope==Scope.PerAccount?AccountScope(selected.AccountId):RoleScope(selected.Id));
        var campaignClaims=existingClaims.Where(c=>c.Key.CampaignId==activity.Id).ToArray();
        // The reference allows scope changes without migrating old receipts.
        // We intentionally reject a changed scope after any reservation,
        // because otherwise the new key could issue assets a second time.
        var seen=new HashSet<ClaimKey>();
        foreach(var claim in campaignClaims)
        {
            if(!TryReceiptScope(claim,out var scope)||scope!=activity.ClaimScope||!seen.Add(claim.Key))
                return new(Status.ReceiptConflict);
        }
        var previous=campaignClaims.SingleOrDefault(c=>c.Key==key);
        if(previous!=null)
        {
            if(previous.State==ReceiptState.Delivered)return new(Status.AlreadyReceived);
            if(previous.State==ReceiptState.Pending)
            {
                // Same-owner pending reservation may resume its original
                // idempotent command, not build a new delivery from edited
                // contents. Another account sibling cannot take that seat.
                return new(previous.RecipientCharacterId==selected.Id
                    ?Status.ResumePendingForFurtherValidation:Status.PendingOtherRecipient);
            }
            // Only a recorded failed receipt can be reserved anew.
        }
        var copy=source with{Attachments=Array.AsReadOnly(source.Attachments.ToArray())};
        return new(Status.ReadyForFurtherValidation,new(key,selected.Id,selected.AccountId,created,cohort,copy));
    }
}
