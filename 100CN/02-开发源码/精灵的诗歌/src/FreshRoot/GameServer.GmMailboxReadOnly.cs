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
            return BuildGmMailboxHistoryPage(state,row,query.Limit,query.BeforeId,AuctionNow());
        }
        finally{_auctionLock.Release();}
    }
}
