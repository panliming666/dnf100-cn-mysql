using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FreshRoot;

public sealed partial class CharStore
{
    private GuildGroup RollGuildStatistics(GuildGroup g,GuildBook book,DateTimeOffset now)
    {
        var e=g.Extension;int month=GuildCN.Period(now).Month;
        var members=book.People.Values.Where(m=>m.Guild==g.Id).ToArray();
        uint previous=e.PreviousRank;
        if(e.RankMonth!=0&&month>e.RankMonth)
        {
            var ranked=book.Groups.Values.Where(x=>x.Extension.LastRank.Any(v=>v>0)).OrderByDescending(x=>x.Extension.LastRank.Sum(v=>(double)v)).ThenBy(x=>x.Id).ToArray();
            previous=(uint)(Array.FindIndex(ranked,x=>x.Id==g.Id)+1);
        }
        return g with{Extension=e with
        {
            RankMonth=month,LastRank=e.RankMonth!=0&&month>e.RankMonth?(uint[])e.MonthScores.Clone():e.LastRank,
            MonthScores=GuildScores(g,members,now,book),PreviousRank=previous
        }};
    }
    private uint[] GuildScores(GuildGroup g,GuildMember[] members,DateTimeOffset now,GuildBook book)
    {
        var scores=GuildExtensionRules.Scores(g,members,now);
        var ids=book.People.Where(p=>p.Value.Guild==g.Id).Select(p=>p.Key).ToHashSet();
        scores[4]=(uint)Math.Min(9450,_file.Characters.Where(r=>ids.Contains(r.Id)).Select(r=>r.AccountId).Distinct().Sum(a=>AdventureFor(a).Level));
        return scores;
    }
    private void NormalizeGuildExtensions(GuildBook book,DateTimeOffset now)
    {
        var previousRanks=book.Groups.Values.Where(g=>g.Extension.LastRank.Any(v=>v>0))
            .OrderByDescending(g=>g.Extension.LastRank.Sum(v=>(double)v)).ThenBy(g=>g.Id).Select((g,i)=>(g.Id,Rank:(uint)(i+1))).ToDictionary(x=>x.Id,x=>x.Rank);
        foreach(var (id,group) in book.Groups.ToArray())
        {
            var circles=new Dictionary<uint,GuildCircle>();
            foreach(var c in group.Extension.Circles.Values)
            {
                var members=c.Members.Where(actor=>book.People.GetValueOrDefault(actor)?.Guild==id).Distinct().ToArray();
                if(members.Contains(c.Leader))circles[c.Id]=c with{Members=members};
            }
            book.Groups[id]=RollGuildStatistics(GuildExtensionRules.Advance(group with{Extension=group.Extension with{Circles=circles}},now.ToUnixTimeSeconds()),book,now);
            if(group.Extension.RankMonth!=0&&GuildCN.Period(now).Month>group.Extension.RankMonth)
                book.Groups[id]=book.Groups[id] with{Extension=book.Groups[id].Extension with{PreviousRank=previousRanks.GetValueOrDefault(id)}};
        }
    }
    internal int GuildTakenToday(string account)
    {
        lock(_gate)
        {
            var now=DateTimeOffset.UtcNow;var day=GuildCN.Period(now).Day;
            long start=new DateTimeOffset(DateOnly.FromDayNumber(day).ToDateTime(new TimeOnly(6,0)),TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            int historical=(_file.Guilds?.Groups.Values??Enumerable.Empty<GuildGroup>()).SelectMany(g=>g.Extension.Envelopes).SelectMany(e=>e.Takes).Count(t=>t.Account==account&&t.At>=start);
            var daily=_file.Guilds?.EnvelopeAccounts.GetValueOrDefault(account);
            return Math.Max(historical,daily?.Day==day?daily.Taken:0);
        }
    }
    internal (GuildGroup G,string Leader,int Members,uint Score)[] GuildRankingRows(bool previous=false)
    {
        lock(_gate)
        {
            if(_file.Guilds is not {} b)return [];
            return b.Groups.Values.Select(original=>
            {
                var g=RollGuildStatistics(original,b,DateTimeOffset.UtcNow);
                var members=b.People.Values.Where(m=>m.Guild==g.Id).ToArray();
                var leader=_file.Characters.FirstOrDefault(r=>r.Id==g.Leader)?.Name??"";
                uint score=(uint)(previous?g.Extension.LastRank:g.Extension.MonthScores).Sum(x=>(double)x);
                return(G:g,Leader:leader,Members:members.Length,Score:score);
            }).Where(r=>!previous||r.Score>0).OrderByDescending(r=>r.Score).ThenBy(r=>r.G.Id).ToArray();
        }
    }
    internal GuildExtensionResult GuildCircleAction(CharRow row,string receipt,string input,uint id,uint action,string name,string text,string password,int target,bool secret)
        =>ChangeGuild(row,receipt,input,(g,b,r)=>
        {
            bool Member(int actor)=>b.People.GetValueOrDefault(actor)?.Guild==g.Id;
            var e=g.Extension;var own=e.Circles.Values.FirstOrDefault(c=>c.Members.Contains(r.Id));
            GuildCircle? circle=e.Circles.GetValueOrDefault(id);
            if(action==1)
            {
                if(!GuildExtensionRules.Can(g,r.Id,GuildExtensionRules.CreateGroup)||own!=null||e.Circles.Count>=10 ||
                    !GuildExtensionRules.Text(name,29)||e.Circles.Values.Any(c=>c.Name==name)||text.Any(char.IsControl)||Encoding.GetEncoding(54936).GetByteCount(text)>50||
                    secret&&(password.Length is <1 or >4 || !password.All(char.IsAsciiLetterOrDigit)))throw new InvalidDataException("小组名称、人数或权限不符合要求。");
                id=e.NextCircle;circle=new(id,name,text,secret?password:"",r.Id,[r.Id]);
                e.Circles.Add(id,circle);g=g with{Extension=e with{NextCircle=checked(id+1)}};
            }
            else if(circle==null)throw new InvalidDataException("小组已不存在。");
            else if(action==7 || action==9)
            {
                int actor=action==7?r.Id:target;
                if(!Member(actor)||e.Circles.Values.Any(c=>c.Members.Contains(actor))||circle.Members.Length>=GuildCN.MemberLimit ||
                    action==7&&circle.Password!=password || action==9&&circle.Leader!=r.Id&&g.Leader!=r.Id)throw new InvalidDataException("成员、小组口令或邀请权限不符合要求。");
                e.Circles[id]=circle with{Members=[..circle.Members,actor]};
            }
            else if(action==8 || action==10)
            {
                int actor=action==8?r.Id:target;
                if(!circle.Members.Contains(actor)||action==10&&(circle.Leader!=r.Id&&g.Leader!=r.Id||actor==circle.Leader)||action==8&&actor==circle.Leader&&circle.Members.Length>1)throw new InvalidDataException("请先委任组长，或确认成员移除权限。");
                var members=circle.Members.Where(x=>x!=actor&&Member(x)).ToArray();
                if(members.Length==0)e.Circles.Remove(id);
                else e.Circles[id]=circle with{Members=members,Leader=actor==circle.Leader?members[0]:circle.Leader};
            }
            else
            {
                if(circle.Leader!=r.Id&&g.Leader!=r.Id)throw new InvalidDataException("仅小组组长或会长可操作。");
                switch(action)
                {
                    case 2:e.Circles.Remove(id);break;
                    case 3:
                        if(!circle.Members.Contains(target)||!Member(target))throw new InvalidDataException("新组长不在小组中。");
                        e.Circles[id]=circle with{Leader=target};break;
                    case 4:
                        if(!GuildExtensionRules.Text(name,29)||e.Circles.Values.Any(c=>c.Id!=id&&c.Name==name))throw new InvalidDataException("小组名称无效或重复。");
                        e.Circles[id]=circle with{Name=name};break;
                    case 5:
                        if(text.Any(char.IsControl)||Encoding.GetEncoding(54936).GetByteCount(text)>50)throw new InvalidDataException("小组说明过长。");
                        e.Circles[id]=circle with{Description=text};break;
                    case 6:
                        if(secret&&(password.Length is <1 or >4||!password.All(char.IsAsciiLetterOrDigit)))throw new InvalidDataException("小组口令无效。");
                        e.Circles[id]=circle with{Password=secret?password:""};break;
                    default:throw new InvalidDataException("小组操作无效。");
                }
            }
            return(g,r,"小组状态已保存。",checked((int)id));
        });

    private static readonly Dictionary<uint,(int Cera,int Percent)> GuildEnvelopes=new()
        {[490003263]=(50000,100),[490003264]=(20000,95),[490003265]=(10000,90),[490003266]=(5000,80)};
    internal GuildExtensionResult GuildEnvelopeAction(CharRow row,string receipt,string input,bool give,uint value,int shares=0)
        =>ChangeGuild(row,receipt,input,(g,b,r)=>
        {
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var e=g.Extension;
            var day=GuildCN.Period(DateTimeOffset.UtcNow).Day;
            long dayUnix=new DateTimeOffset(DateOnly.FromDayNumber(day).ToDateTime(new TimeOnly(6,0)),TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            if(give)
            {
                if(!GuildEnvelopes.TryGetValue(value,out var price)||shares is <5 or >30 || e.Envelopes.Count(h=>h.Ends>now&&h.Takes.Length<h.Shares)>=500)
                    throw new InvalidDataException("红包档位、份数或列表空间不符合要求。");
                // Existing inventory items are consumed, never silently charged again.
                var removed=GuildTake(r,checked((int)value),1)??throw new InvalidDataException("背包里没有该公会红包。");
                uint id=e.NextEnvelope;
                e.Envelopes.Add(new(id,value,r.Name,shares,price.Cera*price.Percent/100,now+86400,[]));
                g=g with{Extension=e with{NextEnvelope=checked(id+1)}};
                return(g,removed,"公会红包已发送。",checked((int)id));
            }
            var ledger=b.EnvelopeAccounts.GetValueOrDefault(r.AccountId);
            var daily=ledger?.Day==day?ledger:new GuildAccountDay(day);
            int taken=Math.Max(daily.Taken,b.Groups.Values.SelectMany(x=>x.Extension.Envelopes).SelectMany(x=>x.Takes).Count(t=>t.Account==r.AccountId&&t.At>=dayUnix));
            if(taken>=5)
                throw new InvalidDataException("本账号今日已领取 5 份公会红包。");
            var h=e.Envelopes.SingleOrDefault(x=>x.Id==value)??throw new InvalidDataException("公会红包已不存在。");
            if(h.Ends<=now||h.Takes.Length>=h.Shares||h.Takes.Any(t=>t.Account==r.AccountId))throw new InvalidDataException("该红包已领取、过期或领完。");
            int left=h.Total-h.Takes.Sum(t=>t.Amount),remaining=h.Shares-h.Takes.Length;
            int amount=remaining==1?left:Random.Shared.Next(1,Math.Min(left-remaining+2,Math.Max(2,2*left/remaining)));
            int balance=checked(GetCera(r)+amount);
            e.Envelopes[e.Envelopes.IndexOf(h)]=h with{Takes=[..h.Takes,new(r.AccountId,r.Name,amount,now)]};
            b.EnvelopeAccounts[r.AccountId]=daily with{Taken=taken+1};
            return(g,r with{StateJson=WithCera(r.StateJson,balance)},"红包奖励已保存到账号点券。",amount);
        });

    internal int GuildEnvelopeSpent(string account)
    {
        lock(_gate){var d=_file.Guilds?.EnvelopeAccounts.GetValueOrDefault(account);return d?.Day==GuildCN.Period(DateTimeOffset.UtcNow).Day?d.Spent:0;}
    }

    internal string GuildStamp(GuildGroup g)
    {
        // Ordinary optimistic-concurrency token, covering both guild values and member contributions.
        var members=_file.Guilds!.People.Where(p=>p.Value.Guild==g.Id).OrderBy(p=>p.Key).ToArray();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{g,members}))));
    }
    internal object GuildManagement()
    {
        lock(_gate)return new{guilds=(_file.Guilds?.Groups.Values??Enumerable.Empty<GuildGroup>()).Select(g=>new
        {
            guild=g,stamp=GuildStamp(g),facilities=GuildExtensionRules.Npcs.Select(n=>GuildExtensionRules.Facility(GuildExtensionRules.Advance(g,DateTimeOffset.UtcNow.ToUnixTimeSeconds()),n)).ToArray(),
            members=_file.Characters.Where(r=>_file.Guilds!.People.GetValueOrDefault(r.Id)?.Guild==g.Id).Select(r=>new{r.Id,r.Name,grade=GuildExtensionRules.Grade(g,r.Id),contribution=_file.Guilds!.People[r.Id]}).ToArray()
        }).ToArray()};
    }
    internal object EditGuildManagement(JsonElement edit,string request)
    {
        lock(_gate)
        {
            int id=edit.GetProperty("guild").GetInt32();
            if(_file.Guilds?.Groups.GetValueOrDefault(id) is not {} group||_file.Characters.FirstOrDefault(r=>r.Id==group.Leader) is not {} row)
                throw new InvalidDataException("公会已不存在。");
            if(request.Length is <1 or >100)throw new InvalidDataException("管理请求编号无效。");
            bool replay=group.Extension.Receipts.TryGetValue("gm:"+request,out var prior);
            if(replay&&prior!.Input!=edit.GetRawText())throw new InvalidDataException("请求编号已用于其他操作。");
            if(!replay&&edit.GetProperty("stamp").GetString()!=GuildStamp(group))throw new InvalidDataException("公会数据已更新，请重新读取。");
            var result=ChangeGuild(row,"gm:"+request,edit.GetRawText(),(g,b,r)=>
            {
                long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                switch(edit.GetProperty("action").GetString())
                {
                    case "facility":
                        uint npc=edit.GetProperty("npc").GetUInt32();var f=GuildExtensionRules.Facility(g,npc);
                        int level=edit.GetProperty("level").GetInt32();
                        if(level<1||level>GuildExtensionRules.MaxLevel(npc))throw new InvalidDataException("设施等级超出范围。");
                        if(f.Upgrade>0&&level!=f.Level)throw new InvalidDataException("请先完成进行中的升级。");
                        long end=f.Contract;
                        if(edit.TryGetProperty("days",out var days))
                        {
                            int count=days.GetInt32();if(npc<400001064||count is <0 or >90)throw new InvalidDataException("契约天数应为 0 至 90。");
                            end=count==0?0:now+count*86400L;
                        }
                        g.Extension.Facilities[npc]=f with{Level=(byte)level,Contract=end};
                        if(npc==400001060)g=g with{Tier=level};break;
                    case "hurry":
                        uint selected=edit.GetProperty("npc").GetUInt32();
                        foreach(var (npcId,f0) in g.Extension.Facilities.ToArray())
                            if((selected==0||selected==npcId)&&f0.Upgrade>0)g.Extension.Facilities[npcId]=f0 with{Level=(byte)Math.Min(GuildExtensionRules.MaxLevel(npcId),f0.Level+1),Upgrade=0};
                        for(int i=0;i<g.Extension.Benefits.Count;i++)
                        {
                            var work=g.Extension.Benefits[i];
                            if(work.Craft&&(selected==0||GuildBenefits.All[work.Id].Npc==selected))g.Extension.Benefits[i]=work with{Ends=now};
                        }
                        break;
                    case "contribution":
                        int actor=edit.GetProperty("character").GetInt32();
                        if(b.People.GetValueOrDefault(actor) is not {} m||m.Guild!=g.Id)throw new InvalidDataException("成员已离开公会。");
                        int weekly=edit.GetProperty("weekly").GetInt32(),monthly=edit.GetProperty("monthly").GetInt32();long total=edit.GetProperty("total").GetInt64();
                        if(weekly<0||monthly<0||total<Math.Max(weekly,monthly)||total>int.MaxValue)throw new InvalidDataException("累计贡献应不小于周/月贡献，且数值应为非负整数。");
                        var period=GuildCN.Period(DateTimeOffset.UtcNow);
                        b.People[actor]=m with{Points=weekly,Monthly=monthly,Total=total,Week=period.Week,Month=period.Month};break;
                    default:throw new InvalidDataException("管理操作无效。");
                }
                return(g,r,"公会管理修改已保存。",0);
            });
            if(!result.Ok)throw new InvalidDataException(result.Message);
            return GuildManagement();
        }
    }
}
