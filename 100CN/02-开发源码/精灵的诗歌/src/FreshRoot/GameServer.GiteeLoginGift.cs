#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.Runtime.CompilerServices;
using System.Data.Common;
using P=FreshRoot.GiteeLoginGiftPlanner;

namespace FreshRoot;

public sealed partial class GameServer
{
    // The ledger is optional in the existing auction/mailbox document. A
    // default world contains no campaign or gift data and is not migrated.
    // Trusted internal administration only; no GM dispatch or remote endpoint.
    private sealed record GmLoginGiftReservation(P.Receipt Receipt,P.DeliveryPlan FrozenPlan,ulong? MailId=null);
    private sealed record GmLoginGiftLedger(long Revision,long NextCampaignId,
        P.Activity[] Campaigns,GmLoginGiftReservation[] Reservations)
    {
        internal static GmLoginGiftLedger Empty()=>new(0,1,[],[]);
    }

    private static void ValidateLoginGiftLedger(GmLoginGiftLedger ledger)
    {
        if(ledger==null||ledger.Revision<0||ledger.NextCampaignId<=0||
           ledger.Campaigns==null||ledger.Reservations==null||
           ledger.Campaigns.Any(a=>a==null||!P.ValidateStoredActivity(a)||a.Id>=ledger.NextCampaignId)||
           ledger.Campaigns.Select(a=>a.Id).Distinct().Count()!=ledger.Campaigns.Length)
            throw new InvalidDataException("创号赠送配置账本损坏，未覆盖。");
        var campaigns=ledger.Campaigns.ToDictionary(a=>a.Id);
        var seen=new HashSet<P.ClaimKey>();
        foreach(var reserve in ledger.Reservations)
        {
            if(reserve==null||reserve.Receipt==null||reserve.FrozenPlan==null)
                throw new InvalidDataException("创号赠送领取记录损坏。");
            var receipt=reserve.Receipt;var plan=reserve.FrozenPlan;
            if(receipt.Key==null||plan.Claim!=receipt.Key||!seen.Add(receipt.Key)||
               !campaigns.TryGetValue(receipt.Key.CampaignId,out var campaign)||
               receipt.State is not(P.ReceiptState.Pending or P.ReceiptState.Delivered or P.ReceiptState.Failed)||
               (receipt.State==P.ReceiptState.Delivered?reserve.MailId is null or 0:reserve.MailId!=null)||
               plan.CharacterId is <1 or >65535||receipt.RecipientCharacterId!=plan.CharacterId||
               string.IsNullOrWhiteSpace(plan.AccountId)||plan.Created<=0||
               plan.Cohort is not(P.Cohort.NewCharacter or P.Cohort.ExistingCharacter)||plan.Gift==null||!plan.Gift.Enabled)
                throw new InvalidDataException("创号赠送领取记录无效。");
            string scope=campaign.ClaimScope==P.Scope.PerAccount?"account:"+plan.AccountId:
                "character:"+plan.CharacterId.ToString(CultureInfo.InvariantCulture);
            // A frozen receipt retains the old content when the activity is
            // edited. Use the same confirmed structural validation, without
            // rewriting the stored plan or forcing it to current content.
            var frozen=campaign with{Enabled=true,NewCharacterGift=plan.Gift,ExistingCharacterGift=plan.Gift};
            if(receipt.Key.ScopeKey!=scope||!P.ValidateStoredActivity(frozen))
                throw new InvalidDataException("创号赠送领取范围或内容损坏。");
        }
    }

    private static P.Gift CopyLoginGift(P.Gift gift)=>gift with{
        Attachments=Array.AsReadOnly(gift.Attachments.ToArray())};
    private static P.Activity CopyLoginCampaign(P.Activity campaign)=>campaign with{
        NewCharacterGift=CopyLoginGift(campaign.NewCharacterGift!),ExistingCharacterGift=CopyLoginGift(campaign.ExistingCharacterGift!)};

    // The native mailbox CAS revision still guards all writes. This
    // separate ledger revision additionally rejects stale config/claim UI
    // snapshots without reading or advancing any document CAS cache.
    private static readonly JsonSerializerOptions LoginGiftJsonOptions=new()
    {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters=true
    };
    private static GmLoginGiftLedger ParseLoginGiftLedger(JsonElement value)
    {
        try
        {
            void ValidateNames(JsonElement element)
            {
                if(element.ValueKind==JsonValueKind.Object)
                {
                    var seen=new HashSet<string>(StringComparer.Ordinal);
                    foreach(var property in element.EnumerateObject())
                    {
                        if(!seen.Add(property.Name))throw new InvalidDataException("创号赠送账本字段重复。");
                        ValidateNames(property.Value);
                    }
                }
                else if(element.ValueKind==JsonValueKind.Array)
                    foreach(var child in element.EnumerateArray())ValidateNames(child);
            }
            ValidateNames(value);
            var ledger=value.Deserialize<GmLoginGiftLedger>(LoginGiftJsonOptions)
                ??throw new InvalidDataException("创号赠送账本为空。");
            ValidateLoginGiftLedger(ledger);return ledger;
        }
        catch(JsonException ex){throw new InvalidDataException("创号赠送账本无法验证，保留原值。",ex);}
    }

    private static GmLoginGiftLedger CurrentGiftLedger(AuctionState state)
    {
        // Undefined means the older document did not contain this domain.
        // A present null or malformed shape is not an empty ledger.
        if(state.LoginGiftLedger.ValueKind==JsonValueKind.Undefined)return GmLoginGiftLedger.Empty();
        return ParseLoginGiftLedger(state.LoginGiftLedger);
    }

    internal JsonElement ReadGiteeLoginGiftLedger()
    {
        var saved=_store.PeekNativeDocument("auction-mailbox");
        if(saved==null)return JsonSerializer.SerializeToElement(GmLoginGiftLedger.Empty());
        using var wrapper=JsonDocument.Parse(saved);
        if(wrapper.RootElement.ValueKind!=JsonValueKind.Object)
            throw new InvalidDataException("邮箱配置无法读取。");
        if(!wrapper.RootElement.TryGetProperty("LoginGiftLedger",out var value))
            return JsonSerializer.SerializeToElement(GmLoginGiftLedger.Empty());
        return JsonSerializer.SerializeToElement(ParseLoginGiftLedger(value));
    }

    // Dedicated management projection; never serialize frozen recipient plans,
    // scope keys, account IDs, role IDs or historical mail IDs to the web.
    private static JsonElement GiftManagementView(GmLoginGiftLedger ledger)
        =>JsonSerializer.SerializeToElement(new
        {
            revision=ledger.Revision,campaigns=ledger.Campaigns,
            counts=ledger.Campaigns.Select(c=>new
            {
                campaignId=c.Id,
                pending=ledger.Reservations.Count(r=>r.Receipt.Key.CampaignId==c.Id&&r.Receipt.State==P.ReceiptState.Pending),
                delivered=ledger.Reservations.Count(r=>r.Receipt.Key.CampaignId==c.Id&&r.Receipt.State==P.ReceiptState.Delivered),
                failed=ledger.Reservations.Count(r=>r.Receipt.Key.CampaignId==c.Id&&r.Receipt.State==P.ReceiptState.Failed)
            }).ToArray()
        },GmGiftManagementWire.Json);

    // Unlike the ordinary auction initialization, management never recovers
    // prior pending trades, alters mailbox IDs, migrates files or writes on read.
    private AuctionState GiftManagementMailbox(byte[]? saved)
    {
        if(saved==null)
        {
            if(File.Exists(AuctionFilePath()))throw new InvalidDataException("检测到旧邮箱文件，需先明确完成已有 MySQL 导入。");
            return new AuctionState();
        }
        AuctionState state;
        try{state=JsonSerializer.Deserialize<AuctionState>(saved)??throw new InvalidDataException("邮箱内容为空。");}
        catch(JsonException ex){throw new InvalidDataException("邮箱配置无法读取，未覆盖。",ex);}
        if(state.Mails==null||state.Listings==null||state.Bids==null||state.History==null||state.GmDeliveries==null)
            throw new InvalidDataException("邮箱或拍卖记录不完整。");
        if(state.Pending!=null)throw new InvalidDataException("邮箱存在未确认交易，暂不管理赠送活动。");
        _=CurrentGiftLedger(state);
        return state;
    }

    internal JsonElement ReadGiteeLoginGiftManagement()
        =>GiftManagementView(CurrentGiftLedger(GiftManagementMailbox(_store.PeekNativeDocument("auction-mailbox"))));

    // Caller must already hold _auctionLock; a cold writer reads once to
    // establish its own document CAS. Existing cached state only peeks:
    // do not hand an old auction writer somebody else's newer CAS revision.
    private AuctionState GiftManagementStateLocked()
    {
        if(_auctionState==null)
            return GiftManagementMailbox(_store.ReadNativeDocument("auction-mailbox"));
        var durable=GiftManagementMailbox(_store.PeekNativeDocument("auction-mailbox"));
        var current=_auctionState;
        if(current.Pending!=null||
           !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(CurrentGiftLedger(current)),
                                   JsonSerializer.SerializeToElement(CurrentGiftLedger(durable))))
            throw new InvalidDataException("赠送账本或待核交易状态已变化，请先核对。");
        return current;
    }

    private void CommitLoginGiftLedger(AuctionState state,GmLoginGiftLedger next,long? expectedWorld=null)
    {
        ValidateLoginGiftLedger(next);
        if(state.Pending!=null)throw new InvalidDataException("邮箱仍有待核交易，暂不写入创号赠送账本。");
        var prior=state.LoginGiftLedger;
        try
        {
            state.LoginGiftLedger=JsonSerializer.SerializeToElement(next);
            if(expectedWorld is long guarded)
                _store.SaveLoginGiftDocumentAtWorldRevision(JsonSerializer.SerializeToUtf8Bytes(state),guarded);
            else if(!SaveAuctionState(state))
                throw new IOException("邮箱业务账本写入被拒绝。");
            PublishLoginGiftEnabledHint(next);
        }
        catch(Exception ex)
        {
            state.LoginGiftLedger=prior;
            _log.Write("DIAG login-gift-save-failed type="+ex.GetType().Name);
            throw new IOException("创号赠送账本未确认提交；未改变内存领取名额。",ex);
        }
    }

    // Published only from an already locked native state load or confirmed
    // gift ledger commit. An empty hint makes ordinary heartbeat work O(1)
    // with no extra native read, lock, or per-session allocation.
    private long[] _loginGiftEnabledCampaigns=Array.Empty<long>();
    private readonly ConditionalWeakTable<GameSession,LoginGiftHeartbeat> _loginGiftHeartbeats=new();
    private sealed class LoginGiftHeartbeat
    {
        internal int Role;
        internal string? Account;
        internal long Created,LastAttempt;
        internal bool Busy,Attempted;
    }

    private void PublishLoginGiftEnabledHint(GmLoginGiftLedger ledger)
        =>Volatile.Write(ref _loginGiftEnabledCampaigns,ledger.Campaigns.Where(c=>c.Enabled).Select(c=>c.Id).ToArray());

    // The existing SelectMailboxAlarmAsync already loaded and locked this
    // document. A corrupt optional domain cannot break normal inbox/login.
    private void LoadLoginGiftEnabledHint(AuctionState state)
    {
        try{PublishLoginGiftEnabledHint(CurrentGiftLedger(state));}
        catch(InvalidDataException)
        {
            Volatile.Write(ref _loginGiftEnabledCampaigns,Array.Empty<long>());
            _log.Write("DIAG login-gift-invalid-ledger");
        }
    }

    private bool IsGiteeLoginGiftTownReady(GameSession session,CharRow role)
        =>CurrentPlayer(session)&&session.Stream!=null&&!session.TransportFailed&&session.Account==role.AccountId&&
          session.Selected is {} selected&&selected.Id==role.Id&&selected.AccountId==role.AccountId&&
          CharStore.GetCreated(selected)==CharStore.GetCreated(role)&&session.Phase=="Town"&&
          session.BackpackInitSent&&!session.EntryQuestSyncPending&&!session.TownAvatarRefreshPending&&
          !session.NeedTownAvatarResend&&!session.ChannelEntryAreaPending&&session.SpecialRunKind==0&&
          session.SpecialRunPartyId==0&&!IsAnyRaidChannel(session)&&!IsOculusChannel(session);

    // This helper is only called from the actual, successful C1715 branch,
    // after entry synchronization. No user-chosen timestamps or campaign
    // identifiers enter the automatic path.
    private async Task MaybeGiteeLoginGiftAfterHeartbeatAsync(GameSession session)
    {
        long[] active=Volatile.Read(ref _loginGiftEnabledCampaigns);
        if(active.Length==0||session.Selected is not {} role||!IsGiteeLoginGiftTownReady(session,role))return;
        var gate=_loginGiftHeartbeats.GetValue(session,static _=>new LoginGiftHeartbeat());
        lock(gate)
        {
            if(gate.Busy)return;
            long tick=Environment.TickCount64;
            long created=CharStore.GetCreated(role);
            if(gate.Role!=role.Id||gate.Account!=role.AccountId||gate.Created!=created)
            {
                gate.Role=role.Id;gate.Account=role.AccountId;gate.Created=created;gate.Attempted=false;
            }
            if(gate.Attempted&&tick-gate.LastAttempt<2000)return;
            gate.Busy=true;gate.Attempted=true;gate.LastAttempt=tick;
        }
        bool delivered=false;
        try
        {
            foreach(long campaign in active)
            {
                if(!IsGiteeLoginGiftTownReady(session,role))break;
                // A durable pending receipt may already exist on reconnect.
                // Reuse the exact Stage2 reservation and commit paths; both
                // recheck owner, readiness, current time and SQL revisions.
                var reservation=await ReserveGiteeLoginGiftCoreAsync(session,campaign,null,role);
                string? status=reservation.GetProperty("status").GetString();
                if(status is not ("Pending" or "ResumePendingForFurtherValidation"))continue;
                if(!IsGiteeLoginGiftTownReady(session,role))break;
                var result=await CommitGiteeLoginGiftCoreAsync(session,campaign,null,role);
                delivered|=result.GetProperty("delivered").GetBoolean();
            }
        }
        catch(Exception ex)when(ex is InvalidDataException or IOException or DbException or JsonException or UnauthorizedAccessException)
        {
            // Never refresh the shared auction CAS cache or overwrite the
            // authoritative world on a stale/uncertain commit. A fresh
            // service snapshot must reload it through the existing path.
            _log.Write("DIAG login-gift-heartbeat-failed type="+ex.GetType().Name);
        }
        finally
        {
            lock(gate)gate.Busy=false;
        }
        if(delivered&&IsGiteeLoginGiftTownReady(session,role))
        {
            try
            {
                var st=await EnsureAuctionStateAsync();int unread;
                await _auctionLock.WaitAsync();
                try
                {
                    if(!IsGiteeLoginGiftTownReady(session,role))return;
                    unread=UnreadMailCount(st,role.Id,role.AccountId,AuctionNow());
                }
                finally{_auctionLock.Release();}
                if(IsGiteeLoginGiftTownReady(session,role)&&session.Stream is {} stream)
                    await SendMailboxAlarmAsync(stream,session,unread);
            }
            catch(Exception ex)when(ex is IOException or InvalidDataException or DbException or InvalidOperationException)
            {_log.Write("DIAG login-gift-alarm-failed type="+ex.GetType().Name);}
        }
    }

    // Explicit internal configuration operation. A new campaign can only
    // be saved disabled; enabling an existing config needs its own explicit
    // confirmation. No deletion/migration of claims is provided.
    internal Task<JsonElement> SaveGiteeLoginGiftCampaignAsync(long expectedRevision,P.Activity requested,bool enableConfirmed)
        =>SaveGiteeLoginGiftCampaignCoreAsync(expectedRevision,requested,enableConfirmed,false);

    internal Task<JsonElement> SaveGiteeLoginGiftManagementAsync(long expectedRevision,P.Activity requested,bool confirmActive)
        =>SaveGiteeLoginGiftCampaignCoreAsync(expectedRevision,requested,confirmActive,true);

    private async Task<JsonElement> SaveGiteeLoginGiftCampaignCoreAsync(long expectedRevision,P.Activity requested,bool enableConfirmed,bool management)
    {
        if(requested==null||requested.Id<0||requested.Id==0&&requested.Enabled)
            throw new InvalidDataException("新赠送活动须先保存为关闭状态。");
        var state=management?null:await EnsureAuctionStateAsync();
        await _auctionLock.WaitAsync();
        try
        {
            if(management)state=GiftManagementStateLocked();
            if(state==null)throw new InvalidDataException("邮箱状态不可用。");
            var ledger=CurrentGiftLedger(state);
            if(ledger.Revision!=expectedRevision)
                throw new InvalidDataException("创号赠送账本版本已变化，请重新读取。");
            var prior=requested.Id==0?null:ledger.Campaigns.SingleOrDefault(a=>a.Id==requested.Id);
            if(requested.Id!=0&&prior==null)throw new InvalidDataException("不存在待更新的赠送活动。");
            if(requested.Enabled&&prior?.Enabled!=true&&!enableConfirmed)
                throw new InvalidDataException("需要明确启用赠送活动。");
            if(management&&!enableConfirmed&&(requested.Enabled||prior?.Enabled==true))
                throw new InvalidDataException("启用或修改已启用的赠送活动需要独立明确确认。");
            if(prior!=null&&prior.ClaimScope!=requested.ClaimScope&&
               ledger.Reservations.Any(r=>r.Receipt.Key.CampaignId==prior.Id))
                throw new InvalidDataException("已有领取账本，不允许直接修改领取范围。");
            long id=requested.Id==0?ledger.NextCampaignId:requested.Id;
            var window=P.PrepareWindow(requested.StartUtc,requested.EndUtc,requested.StartUtc)
                ??throw new InvalidDataException("创号赠送活动时间无效。");
            var candidate=requested with{Id=id,StartUtc=window.StartUtc,EndUtc=window.EndUtc};
            if(!P.ValidateStoredActivity(candidate))throw new InvalidDataException("创号赠送活动字段无效。");
            candidate=CopyLoginCampaign(candidate);
            // Disabling/editing a draft remains possible even when its
            // attachment template is not supported by this first integration.
            if(management)
            {
                // Gitee validates supplied template values even in a disabled
                // draft. Unsupported instance/dated templates stay rejected.
                _=NativeLoginGiftItems(candidate.NewCharacterGift!,null);
                _=NativeLoginGiftItems(candidate.ExistingCharacterGift!,null);
            }
            else if(candidate.Enabled)
            {
                if(candidate.NewCharacterGift!.Enabled)_=NativeLoginGiftItems(candidate.NewCharacterGift,null);
                if(candidate.ExistingCharacterGift!.Enabled)_=NativeLoginGiftItems(candidate.ExistingCharacterGift,null);
            }
            var next=ledger with{
                Revision=checked(ledger.Revision+1),
                NextCampaignId=requested.Id==0?checked(id+1):ledger.NextCampaignId,
                Campaigns=ledger.Campaigns.Where(a=>a.Id!=id).Append(candidate).OrderBy(a=>a.Id).ToArray()
            };
            var result=management?GiftManagementView(next):JsonSerializer.SerializeToElement(next);
            CommitLoginGiftLedger(state,next);
            return result;
        }
        finally{_auctionLock.Release();}
    }

    // Explicit internal reservation only. No mail or wallet is granted.
    internal Task<JsonElement> ReserveGiteeLoginGiftAsync(GameSession session,long campaignId,DateTimeOffset now)
        =>ReserveGiteeLoginGiftCoreAsync(session,campaignId,now,null);

    private async Task<JsonElement> ReserveGiteeLoginGiftCoreAsync(GameSession session,long campaignId,DateTimeOffset? now,CharRow? readyRole)
    {
        if(!CurrentPlayer(session)||session.Phase!="Town"||session.Selected is not {} selected)
            throw new InvalidDataException("当前角色没有城镇领取资格。");
        var state=await EnsureAuctionStateAsync();
        await _auctionLock.WaitAsync();
        try
        {
            if(!CurrentPlayer(session)||session.Phase!="Town"||session.Selected?.Id!=selected.Id||
               session.Account!=selected.AccountId)
                throw new InvalidDataException("当前角色已变化。");
            var world=_store.LoginGiftWorldSnapshot(selected.Id,selected.AccountId);
            var current=world.Role;
            if(current==null||current.AccountId!=selected.AccountId||CharStore.GetCreated(current)!=CharStore.GetCreated(selected))
                throw new InvalidDataException("领取角色归属或创建身份已变化。");
            var ledger=CurrentGiftLedger(state);
            var activity=ledger.Campaigns.SingleOrDefault(a=>a.Id==campaignId);
            var roster=world.AccountRoles;
            if(readyRole!=null&&!IsGiteeLoginGiftTownReady(session,readyRole))return JsonSerializer.SerializeToElement(new{status="NotReady",reserved=false});
            var decision=P.Evaluate(activity,current,roster,ledger.Reservations.Select(r=>r.Receipt).ToArray(),now??DateTimeOffset.UtcNow);
            if(decision.Status!=P.Status.ReadyForFurtherValidation||decision.Plan is not {} plan)
                return JsonSerializer.SerializeToElement(new{status=decision.Status.ToString(),reserved=false});
            _=NativeLoginGiftItems(plan.Gift,current);
            var receipt=new P.Receipt(plan.Claim,plan.CharacterId,P.ReceiptState.Pending);
            var next=ledger with{Revision=checked(ledger.Revision+1),
                Reservations=ledger.Reservations.Where(r=>r.Receipt.Key!=receipt.Key).Append(new GmLoginGiftReservation(receipt,plan)).ToArray()};
            CommitLoginGiftLedger(state,next,world.Revision);
            return JsonSerializer.SerializeToElement(new{status="Pending",reserved=true,claim=receipt.Key});
        }
        finally{_auctionLock.Release();}
    }

    // Only verified ordinary material templates and the existing textual
    // or gold-only mailbox forms are supported by this stage. Never infer
    // an item definition from a numeric identifier, or silently degrade
    // an equipment/dated/instance-specific grant. One attachment is at
    // most its actual stack limit; at most 30 resulting grid entries.
    private static List<(long,long)> NativeLoginGiftItems(P.Gift gift,CharRow? recipient)
    {
        // N97's existing PutDStr encodes GB18030 and truncates at 511
        // bytes. Refuse an overlength body instead of truncating content.
        if(Encoding.GetEncoding(54936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback)
            .GetByteCount(gift.Body)>511)
            throw new InvalidDataException("邮件正文超过本版邮件显示字节上限。");
        var items=new List<(long,long)>();
        foreach(var item in gift.Attachments)
        {
            long cap=CharStore.LoginGiftNativeStackCapacity(item.ItemId);
            if(cap<=0)throw new InvalidDataException("该活动附件模板尚未验证为普通材料。");
            if(recipient!=null)cap=Math.Min(cap,CharStore.GmMailChunk(recipient,item.ItemId));
            if(cap<=0||item.Count<1)throw new InvalidDataException("该活动附件不能按本版背包规则领取。");
            long parts=(item.Count-1)/cap+1;
            if(parts>30-items.Count)throw new InvalidDataException("活动邮件附件拆分后超过三十格。");
            for(long left=item.Count;left>0;)
            {
                long take=Math.Min(left,cap);
                items.Add((item.ItemId,take));left-=take;
            }
        }
        return items;
    }

    // Explicit internal completion of a previously confirmed reservation.
    // One CAS transaction publishes the one recipient mailbox entry and the
    // delivered receipt together. Failed/ambiguous saves leave durable
    // state authoritative; a stale cached writer cannot overwrite it.
    internal Task<JsonElement> CommitGiteeLoginGiftAsync(GameSession session,long campaignId,DateTimeOffset now)
        =>CommitGiteeLoginGiftCoreAsync(session,campaignId,now,null);

    private async Task<JsonElement> CommitGiteeLoginGiftCoreAsync(GameSession session,long campaignId,DateTimeOffset? now,CharRow? readyRole)
    {
        if(!CurrentPlayer(session)||session.Phase!="Town"||session.Selected is not {} selected)
            throw new InvalidDataException("当前角色没有城镇发放资格。");
        var state=await EnsureAuctionStateAsync();
        await _auctionLock.WaitAsync();
        try
        {
            if(!CurrentPlayer(session)||session.Phase!="Town"||session.Selected?.Id!=selected.Id||
               session.Account!=selected.AccountId)
                throw new InvalidDataException("当前角色已变化。");
            var world=_store.LoginGiftWorldSnapshot(selected.Id,selected.AccountId);
            var current=world.Role;
            if(current==null||current.AccountId!=selected.AccountId||CharStore.GetCreated(current)!=CharStore.GetCreated(selected))
                throw new InvalidDataException("领取角色归属或创建身份已变化。");
            var ledger=CurrentGiftLedger(state);
            var activity=ledger.Campaigns.SingleOrDefault(a=>a.Id==campaignId);
            var roster=world.AccountRoles;
            if(readyRole!=null&&!IsGiteeLoginGiftTownReady(session,readyRole))return JsonSerializer.SerializeToElement(new{status="NotReady",delivered=false});
            var decision=P.Evaluate(activity,current,roster,ledger.Reservations.Select(r=>r.Receipt).ToArray(),now??DateTimeOffset.UtcNow);
            if(decision.Status!=P.Status.ResumePendingForFurtherValidation||activity==null)
                return JsonSerializer.SerializeToElement(new{status=decision.Status.ToString(),delivered=false});
            string scope=activity.ClaimScope==P.Scope.PerAccount?"account:"+current.AccountId:
                "character:"+current.Id.ToString(CultureInfo.InvariantCulture);
            var key=new P.ClaimKey(campaignId,scope);
            var reservation=ledger.Reservations.Single(r=>r.Receipt.Key==key);
            var frozen=reservation.FrozenPlan;
            if(reservation.Receipt.State!=P.ReceiptState.Pending||frozen.CharacterId!=current.Id||
               frozen.AccountId!=current.AccountId||frozen.Created!=CharStore.GetCreated(current))
                throw new InvalidDataException("领取名额与当前角色身份不一致。");
            var items=NativeLoginGiftItems(frozen.Gift,current);
            if(state.Pending!=null||state.NextId==0||state.NextId>(ulong.MaxValue-30)/1000||
               state.Mails.Any(m=>m.Id>=state.NextId)||state.Mails.Select(m=>m.Id).Distinct().Count()!=state.Mails.Count||
               ledger.Reservations.Any(r=>r.MailId is ulong historic&&historic>=state.NextId)||
               state.GmDeliveries==null||state.GmDeliveries.Values.Any(d=>d==null||d.Sent==null||d.Sent.Values.Any(id=>id>=state.NextId)))
                throw new InvalidDataException("邮箱存在待核记录、已用编号冲突或编号空间不足。");
            ulong beforeId=state.NextId;int beforeCount=state.Mails.Count;
            JsonElement result;
            try
            {
                var mail=QueueAuctionMail(state,current.Id,current.AccountId,"GM",frozen.Gift.Title,frozen.Gift.Body,
                    frozen.Gift.Gold,0,items);
                var delivered=reservation with{Receipt=reservation.Receipt with{State=P.ReceiptState.Delivered},MailId=mail.Id};
                var next=ledger with{Revision=checked(ledger.Revision+1),
                    Reservations=ledger.Reservations.Select(r=>r.Receipt.Key==key?delivered:r).ToArray()};
                result=JsonSerializer.SerializeToElement(new{status="Delivered",delivered=true,mailId=mail.Id.ToString(CultureInfo.InvariantCulture)});
                CommitLoginGiftLedger(state,next,world.Revision);
            }
            catch
            {
                if(state.Mails.Count>beforeCount)state.Mails.RemoveRange(beforeCount,state.Mails.Count-beforeCount);
                state.NextId=beforeId;throw;
            }
            return result;
        }
        finally{_auctionLock.Release();}
    }
}

public sealed partial class CharStore
{
    internal static long LoginGiftNativeStackCapacity(long item)=>
        PlainSortMaterial(item)?StackCapacity(item):0;
}
