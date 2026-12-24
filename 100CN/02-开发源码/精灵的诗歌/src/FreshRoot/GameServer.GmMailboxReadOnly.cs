#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    private const int MailHistoryMaxPage=100;
    private readonly record struct GmMailboxHistoryQuery(int Limit,ulong? BeforeId);
    private sealed record GmMailboxHistoryItem(long ItemId,long Count,bool Claimed);
    private sealed record GmMailboxHistoryEntry(string Id,string Title,string Sender,long CreatedAt,long ExpiresAt,
        bool Read,bool Saved,bool Claimed,bool Pending,bool Expired,long Gold,long Cera,GmMailboxHistoryItem[] Items);

    private static GmMailboxHistoryQuery ParseGmMailboxHistoryQuery(JsonElement request,int characterId)
    {
        if(request.ValueKind!=JsonValueKind.Object || characterId<=0)
            throw new InvalidDataException("邮件历史请求无效。");
        var names=new HashSet<string>(StringComparer.Ordinal);
        int limit=50;
        ulong? before=null;
        bool owner=false,panel=false;
        foreach(var field in request.EnumerateObject())
        {
            if(!names.Add(field.Name))throw new InvalidDataException("邮件历史请求含重复字段。");
            switch(field.Name)
            {
                case "panel":
                    panel=field.Value.ValueKind==JsonValueKind.String&&field.Value.GetString()=="post-history";
                    break;
                case "characterId":
                    owner=field.Value.ValueKind==JsonValueKind.Number&&field.Value.TryGetInt32(out int id)&&id==characterId;
                    break;
                case "limit":
                    if(field.Value.ValueKind!=JsonValueKind.Number||!field.Value.TryGetInt32(out limit)||limit is <1 or >MailHistoryMaxPage)
                        throw new InvalidDataException("每页邮件数应为 1 至 100。");
                    break;
                case "beforeId":
                    if(field.Value.ValueKind!=JsonValueKind.String||field.Value.GetString() is not {} value||
                        value.Length is <1 or >20||!ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out ulong parsed)||parsed==0)
                        throw new InvalidDataException("邮件分页编号应为有效的十进制字符串。");
                    before=parsed;
                    break;
                default:
                    throw new InvalidDataException("邮件历史请求含未知字段。");
            }
        }
        if(!owner||!panel)throw new InvalidDataException("邮件历史角色与请求不符。");
        return new(limit,before);
    }

    // Caller holds _auctionLock. Project only the selected account/character's
    // retained mail metadata, never references to any mutable stored object.
    private static object BuildGmMailboxHistoryPage(AuctionState? state,CharRow row,int limit,ulong? before,long now)
    {
        if(state==null||state.Pending!=null||state.Mails==null||state.Mails.Any(m=>m==null))
            throw new InvalidDataException("邮箱尚未就绪或存在未确认事务；历史暂不可查看。");
        if(row.Id<=0||string.IsNullOrWhiteSpace(row.AccountId)||limit is <1 or >MailHistoryMaxPage||before==0)
            throw new InvalidDataException("邮件历史范围无效。");
        var owned=state.Mails.Where(m=>m.ToCharId==row.Id&&
            string.Equals(m.ToAccount,row.AccountId,StringComparison.Ordinal)).ToArray();
        // Legacy owner-less records cannot prove this account's identity.
        // Reject ambiguous IDs rather than silently skip or duplicate records.
        if(owned.Any(m=>m.Id==0||m.Items==null||m.Items.Any(i=>i==null))||owned.Select(m=>m.Id).Distinct().Count()!=owned.Length)
            throw new InvalidDataException("邮箱记录不完整，无法安全分页。");
        var matches=owned.Where(m=>!before.HasValue||m.Id<before.Value)
            .OrderByDescending(m=>m.Id).Take(limit+1).ToArray();
        var entries=matches.Take(limit).Select(m=>new GmMailboxHistoryEntry(
            m.Id.ToString(CultureInfo.InvariantCulture),m.Title,m.Sender,m.CreatedAt,m.ExpiresAt,
            m.Read,m.Saved,m.Claimed,MailHasValue(m),m.ExpiresAt<=now,m.Gold,m.Cera,
            m.Items.Select(i=>new GmMailboxHistoryItem(i.ItemId,i.Count,i.Claimed)).ToArray())).ToArray();
        return new{panel="post-history",readOnly=true,data=new{
            characterId=row.Id,total=owned.Length,messages=entries,
            nextBeforeId=matches.Length>limit?entries[^1].Id:null}};
    }


    private static InvalidDataException UnconfirmedMailbox() =>
        new("邮箱持久快照无法确认或存在未确认事务；请刷新后再查看。");

    // Verify only the scalar mail data which this authorized role can read.
    // Never deserialize raw attachments, message bodies or delivery proofs.
    private static AuctionState VerifyGmMailboxHistoryDocument(byte[]? saved,AuctionState live,CharRow row)
    {
        if(saved==null||live.Pending!=null||live.NextId==0||live.Mails==null||live.Mails.Any(m=>m==null))
            throw UnconfirmedMailbox();
        try
        {
            using var doc=JsonDocument.Parse(saved);
            var root=doc.RootElement;
            static void Unique(JsonElement value)
            {
                if(value.ValueKind!=JsonValueKind.Object)throw UnconfirmedMailbox();
                var names=new HashSet<string>(StringComparer.Ordinal);
                foreach(var field in value.EnumerateObject())
                    if(!names.Add(field.Name))throw UnconfirmedMailbox();
            }
            Unique(root);
            // The native writer omits null Pending. Any non-null marker
            // denies the read even if the live field has already been cleared.
            if(root.TryGetProperty("Pending",out var pending)&&pending.ValueKind!=JsonValueKind.Null)
                throw UnconfirmedMailbox();
            ulong next=root.GetProperty("NextId").GetUInt64();
            if(next!=live.NextId||next==0)throw UnconfirmedMailbox();
            foreach(string name in new[]{"Listings","Bids","History","Mails"})
                if(root.GetProperty(name).ValueKind!=JsonValueKind.Array)throw UnconfirmedMailbox();
            string RequiredString(JsonElement value,string name)=>
                value.GetProperty(name).GetString()??throw UnconfirmedMailbox();
            var durable=new AuctionState{NextId=next};
            foreach(var m in root.GetProperty("Mails").EnumerateArray())
            {
                Unique(m);
                int character=m.GetProperty("ToCharId").GetInt32();
                string account=RequiredString(m,"ToAccount");
                if(character!=row.Id||!string.Equals(account,row.AccountId,StringComparison.Ordinal))
                    continue;
                var letter=new AuctionMail{
                    Id=m.GetProperty("Id").GetUInt64(),ToCharId=character,ToAccount=account,
                    Title=RequiredString(m,"Title"),Sender=RequiredString(m,"Sender"),
                    CreatedAt=m.GetProperty("CreatedAt").GetInt64(),ExpiresAt=m.GetProperty("ExpiresAt").GetInt64(),
                    Read=m.GetProperty("Read").GetBoolean(),Saved=m.GetProperty("Saved").GetBoolean(),
                    Claimed=m.GetProperty("Claimed").GetBoolean(),GoldClaimed=m.GetProperty("GoldClaimed").GetBoolean(),
                    Gold=m.GetProperty("Gold").GetInt64(),Cera=m.GetProperty("Cera").GetInt64()
                };
                foreach(var i in m.GetProperty("Items").EnumerateArray())
                {
                    Unique(i);
                    letter.Items.Add(new AuctionMailItem{ItemId=i.GetProperty("ItemId").GetInt64(),
                        Count=i.GetProperty("Count").GetInt64(),Claimed=i.GetProperty("Claimed").GetBoolean()});
                }
                durable.Mails.Add(letter);
            }
            // Compare the entire authorized role's retained scalar history,
            // including rows outside this page and the claim flag for currency.
            // Neither the comparison nor the returned snapshot holds live references.
            var owned=live.Mails.Where(m=>m.ToCharId==row.Id&&string.Equals(m.ToAccount,row.AccountId,StringComparison.Ordinal))
                .OrderBy(m=>m.Id).ToArray();
            var persisted=durable.Mails.OrderBy(m=>m.Id).ToArray();
            if(owned.Length!=persisted.Length)throw UnconfirmedMailbox();
            for(int n=0;n<owned.Length;n++)
            {
                var a=owned[n];var b=persisted[n];
                if(a.Id!=b.Id||a.Title!=b.Title||a.Sender!=b.Sender||a.CreatedAt!=b.CreatedAt||
                    a.ExpiresAt!=b.ExpiresAt||a.Read!=b.Read||a.Saved!=b.Saved||a.Claimed!=b.Claimed||
                    a.GoldClaimed!=b.GoldClaimed||a.Gold!=b.Gold||a.Cera!=b.Cera||
                    a.Items==null||a.Items.Count!=b.Items.Count)throw UnconfirmedMailbox();
                for(int k=0;k<a.Items.Count;k++)
                {
                    var x=a.Items[k];var y=b.Items[k];
                    if(x==null||x.ItemId!=y.ItemId||x.Count!=y.Count||x.Claimed!=y.Claimed)
                        throw UnconfirmedMailbox();
                }
                if(MailHasValue(a)!=MailHasValue(b))throw UnconfirmedMailbox();
            }
            return durable;
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {throw UnconfirmedMailbox();}
    }

    private async Task<object> GmMailboxHistoryAsync(CharRow row,JsonElement request)
    {
        // The public remote GM endpoint already supports other panels. Do
        // not silently grant this local-only diagnostic to that endpoint.
        if(_cfg.Remote.Enabled||RemotePeers!=null)
            throw new InvalidDataException("邮件历史当前仅允许本机 GM 查看。");
        var query=ParseGmMailboxHistoryQuery(request,row.Id);
        await _auctionLock.WaitAsync();
        try
        {
            // EnsureAuctionStateAsync can recover outstanding transactions and
            // save the mailbox. This view must never invoke that path.
            var state=_auctionState;
            if(state==null||state.Pending!=null||state.Mails==null||state.Mails.Any(m=>m==null))
                throw new InvalidDataException("邮箱尚未就绪或存在未确认事务；历史暂不可查看。");
            if(_store.FindCharacter(row.Id)!=row)
                throw new InvalidDataException("角色状态已改变，请刷新后再查看。");
            // A failed final write may leave the DB pending while memory is
            // already cleared. Peek does not alter the writer's CAS revision.
            var durable=VerifyGmMailboxHistoryDocument(_store.PeekNativeDocument("auction-mailbox"),state,row);
            if(_store.FindCharacter(row.Id)!=row)
                throw new InvalidDataException("角色状态已改变，请刷新后再查看。");
            return BuildGmMailboxHistoryPage(durable,row,query.Limit,query.BeforeId,AuctionNow());
        }
        finally{_auctionLock.Release();}
    }
}
