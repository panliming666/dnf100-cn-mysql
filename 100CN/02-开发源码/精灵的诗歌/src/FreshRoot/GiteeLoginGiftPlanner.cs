#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace FreshRoot;

/// <summary>
/// Pure planning contract for the Gitee GM create/login gift activity.
/// This is deliberately not registered with the GM API, town dispatch,
/// persistence, or mailbox. A plan is not a receipt or a completed grant.
/// </summary>
public static class GiteeLoginGiftPlanner
{
    public enum Scope { PerCharacter, PerAccount }
    public enum Cohort { NewCharacter, ExistingCharacter }
    public enum Status
    {
        Disabled, InvalidConfiguration, OutsideWindow, UnknownRecipient,
        UnknownCreationTime, CreationBoundaryUnconfirmed, ReceiptConflict,
        AlreadyReceived, ReadyForFurtherValidation
    }

    public sealed record Attachment(long ItemId,long Count);
    public sealed record Gift(string Title,string Body,long Gold,IReadOnlyList<Attachment> Attachments);
    public sealed record Activity(Guid Id,bool Enabled,DateTimeOffset StartUtc,DateTimeOffset? EndUtc,
        Scope ClaimScope,Gift? NewCharacterGift,Gift? ExistingCharacterGift)
    {
        public static Activity Disabled => new(Guid.Empty,false,DateTimeOffset.UnixEpoch,null,Scope.PerCharacter,null,null);
    }

    // Stable activity identity is independent of editable text, reward contents
    // and dates. An account claim has no character-scoped identity. A role
    // claim includes its actual recorded creation marker to detect stale rows.
    // This is a candidate internal identity, not a Gitee database schema.
    public sealed record ClaimKey(Guid ActivityId,Scope Scope,string AccountId,int CharacterId,long Created);
    public sealed record DeliveryPlan(ClaimKey Claim,int CharacterId,string AccountId,long Created,
        Cohort Cohort,Gift Gift);
    public sealed record Decision(Status Status,DeliveryPlan? Plan=null);

    private static bool ValidGift(Gift? gift)
    {
        if(gift==null||string.IsNullOrWhiteSpace(gift.Title)||gift.Title.Length>40||gift.Title.Any(char.IsControl)||
           gift.Body==null||gift.Gold is <0 or >int.MaxValue||gift.Attachments==null)return false;
        if(gift.Gold==0&&gift.Attachments.Count==0&&string.IsNullOrWhiteSpace(gift.Body))return false;
        var templates=new HashSet<long>();
        foreach(var item in gift.Attachments)
        {
            // Match the current original GM grant scalar constraints; this is
            // not a catalog/stack/instance validity check or a grant.
            if(item==null||item.ItemId<=0||item.ItemId>=uint.MaxValue||
               item.ItemId is >=490840000 and <=490851474||
               item.Count is <1 or >int.MaxValue||!templates.Add(item.ItemId))return false;
        }
        return true;
    }

    private static bool WholeSecond(DateTimeOffset time)=>time.UtcTicks%TimeSpan.TicksPerSecond==0;

    private static bool ValidActivity(Activity a)=>
        a.Id!=Guid.Empty&&a.ClaimScope is (Scope.PerCharacter or Scope.PerAccount)&&
        a.StartUtc> DateTimeOffset.UnixEpoch&&WholeSecond(a.StartUtc)&&
        (a.EndUtc==null||a.EndUtc.Value>a.StartUtc&&WholeSecond(a.EndUtc.Value))&&
        ValidGift(a.NewCharacterGift)&&ValidGift(a.ExistingCharacterGift);

    private static bool ValidReceipt(ClaimKey claim)=>
        claim.Scope switch
        {
            Scope.PerAccount=>claim.CharacterId==0&&claim.Created==0,
            Scope.PerCharacter=>claim.CharacterId is >=1 and <=65535&&claim.Created>0,
            _=>false
        };

    /// <summary>
    /// caller must supply all current roles of the selected account from an
    /// authoritative roster and all durable claims relevant to this activity.
    /// It must recheck the authoritative roster, activity revision, receipts
    /// and inventory/mail constraints before any future commit. No persistence
    /// or game-session state is consulted by this method.
    /// </summary>
    public static Decision Evaluate(Activity? activity,CharRow? selected,
        IReadOnlyList<CharRow>? authoritativeAccountRoster,IReadOnlyCollection<ClaimKey>? existingClaims,
        DateTimeOffset now)
    {
        if(activity==null||!activity.Enabled)return new(Status.Disabled);
        if(!ValidActivity(activity))return new(Status.InvalidConfiguration);
        // README describes roles created before or after the start and
        // an activity window. Exact equality/endpoint ordering is not
        // independently verified; stage one grants nothing at those edges.
        if(now<=activity.StartUtc||activity.EndUtc is {} ends&&now>=ends)
            return new(Status.OutsideWindow);
        if(selected==null||selected.Id is <1 or >65535||string.IsNullOrEmpty(selected.AccountId)||
           authoritativeAccountRoster==null||authoritativeAccountRoster.Count==0)
            return new(Status.UnknownRecipient);
        var roster=authoritativeAccountRoster;
        if(roster.Any(r=>r==null||r.Id is <1 or >65535||
            !string.Equals(r.AccountId,selected.AccountId,StringComparison.Ordinal))||
           roster.Select(r=>r.Id).Distinct().Count()!=roster.Count)
            return new(Status.UnknownRecipient);
        var authoritative=roster.SingleOrDefault(r=>r.Id==selected.Id);
        if(authoritative==null||!string.Equals(authoritative.AccountId,selected.AccountId,StringComparison.Ordinal))
            return new(Status.UnknownRecipient);
        long created=CharStore.GetCreated(authoritative);
        long nowSecond=now.ToUnixTimeSeconds();
        if(created<=0||created>nowSecond||CharStore.GetCreated(selected)!=created)
            return new(Status.UnknownCreationTime);
        long classified=created;
        if(activity.ClaimScope==Scope.PerAccount)
        {
            // Every currently known role is needed to establish the first
            // character's creation time. Unknown/bad rows are not assumed old.
            var dates=roster.Select(CharStore.GetCreated).ToArray();
            if(dates.Any(d=>d<=0||d>nowSecond))return new(Status.UnknownCreationTime);
            classified=dates.Min();
        }
        long boundary=activity.StartUtc.ToUnixTimeSeconds();
        if(classified==boundary)return new(Status.CreationBoundaryUnconfirmed);
        var cohort=classified>boundary?Cohort.NewCharacter:Cohort.ExistingCharacter;
        if(existingClaims==null)return new(Status.ReceiptConflict);
        // A changed claim scope is not a new activity. Until scope migration is
        // explicitly defined, do not let a prior claim be bypassed by changing
        // mode or a stale/reused character identity.
        var key=activity.ClaimScope==Scope.PerAccount
            ?new ClaimKey(activity.Id,Scope.PerAccount,selected.AccountId,0,0)
            :new ClaimKey(activity.Id,Scope.PerCharacter,selected.AccountId,selected.Id,created);
        if(existingClaims.Any(c=>c==null))return new(Status.ReceiptConflict);
        foreach(var claim in existingClaims.Where(c=>c.ActivityId==activity.Id&&c.AccountId==selected.AccountId))
        {
            if(!ValidReceipt(claim)||claim.Scope!=key.Scope||
               key.Scope==Scope.PerCharacter&&claim.CharacterId==key.CharacterId&&claim.Created!=created)
                return new(Status.ReceiptConflict);
        }
        if(existingClaims.Contains(key))return new(Status.AlreadyReceived);
        var source=cohort==Cohort.NewCharacter?activity.NewCharacterGift!:activity.ExistingCharacterGift!;
        var copy=source with{Attachments=Array.AsReadOnly(source.Attachments.ToArray())};
        return new(Status.ReadyForFurtherValidation,new(key,selected.Id,selected.AccountId,created,cohort,copy));
    }
}
