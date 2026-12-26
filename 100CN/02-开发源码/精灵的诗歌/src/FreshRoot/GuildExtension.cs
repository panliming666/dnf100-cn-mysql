using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FreshRoot;

internal sealed record GuildFacility(uint Npc,byte Level=1,long Upgrade=0,long Contract=0);
internal sealed record GuildCircle(uint Id,string Name,string Description,string Password,int Leader,int[] Members);
internal sealed record GuildEnvelopeTake(string Account,string Name,int Amount,long At);
internal sealed record GuildEnvelope(uint Id,uint Item,string Sender,int Shares,int Total,long Ends,GuildEnvelopeTake[] Takes);
internal sealed record GuildBenefit(uint Id,int Character,long Ends,int Value,bool Craft=false);
internal sealed record GuildReceipt(string Input,string Message,int Value);
internal sealed record GuildExtension
{
    public long Revision {get;init;}
    public Dictionary<int,uint> Permissions {get;init;}=[];
    public Dictionary<int,string> GradeNames {get;init;}=[];
    public Dictionary<int,byte> Grades {get;init;}=[];
    public Dictionary<uint,GuildFacility> Facilities {get;init;}=[];
    public Dictionary<uint,GuildCircle> Circles {get;init;}=[];
    public List<GuildEnvelope> Envelopes {get;init;}=[];
    public List<GuildBenefit> Benefits {get;init;}=[];
    public Dictionary<string,GuildReceipt> Receipts {get;init;}=[];
    public uint NextCircle {get;init;}=1;
    public uint NextEnvelope {get;init;}=1;
    public long RankMonth {get;init;}
    public uint[] LastRank {get;init;}=new uint[6];
    public uint[] MonthScores {get;init;}=new uint[6];
    public uint PreviousRank {get;init;}
    public Dictionary<int,byte[]> Trainer {get;init;}=[];
}
internal static class GuildExtensionRules
{
    internal const uint All=0x1FFFFE,Editable=0x1FDCB2,Notice=1<<4,Invite=1<<5,Approve=1<<7,Kick=1<<10,Appoint=1<<11,CreateGroup=1<<14,ManageFacility=1<<18;
    internal static readonly uint[] Npcs=Enumerable.Range(400001060,8).Select(n=>(uint)n).ToArray();
    internal static byte Grade(GuildGroup g,int actor)=>g.Leader==actor?(byte)1:g.Extension.Grades.GetValueOrDefault(actor,(byte)4);
    internal static uint DefaultPermissions(int grade)=>grade switch
    {1=>All,2=>CreateGroup|Kick|Notice|Invite|Approve|(1u<<15)|ManageFacility,3=>CreateGroup|Invite|(1u<<15),4=>CreateGroup|(1u<<15),5=>CreateGroup,_=>0};
    internal static uint Permissions(GuildGroup g,int grade)=>grade==1?All:g.Extension.Permissions.GetValueOrDefault(grade,DefaultPermissions(grade));
    internal static bool Can(GuildGroup g,int actor,uint permission)=>(Permissions(g,Grade(g,actor))&permission)==permission;
    internal static string GradeName(GuildGroup g,int grade)=>g.Extension.GradeNames.GetValueOrDefault(grade,grade switch {1=>"会长",2=>"副会长",3=>"优秀会员",4=>"普通会员",5=>"新进会员",_=>"临时会员"});
    internal static GuildFacility Facility(GuildGroup g,uint npc)=>Npcs.Contains(npc)?g.Extension.Facilities.GetValueOrDefault(npc,new(npc,npc==400001060?(byte)g.Tier:(byte)1)):throw new InvalidDataException("设施编号无效。");
    internal static int MaxLevel(uint npc)=>npc>=400001064?4:5;
    internal static bool Text(string s,int bytes)=>!string.IsNullOrWhiteSpace(s)&&!s.Any(char.IsControl)&&System.Text.Encoding.GetEncoding(54936).GetByteCount(s)<=bytes;
    internal static int Group(GuildGroup g,int actor)=>g.Extension.Circles.Values.FirstOrDefault(c=>c.Members.Contains(actor)) is {} circle?(int)circle.Id:0;
    internal static GuildGroup Advance(GuildGroup group,long now)
    {
        var e=group.Extension;
        var fs=e.Facilities.ToDictionary(p=>p.Key,p=>p.Value.Upgrade>0 && p.Value.Upgrade<=now?
            p.Value with {Level=(byte)Math.Min(MaxLevel(p.Key),p.Value.Level+1),Upgrade=0}:p.Value);
        if(fs.TryGetValue(400001060,out var old))fs[400001060]=old with{Level=(byte)Math.Max(old.Level,group.Tier)};
        return group with{Tier=fs.TryGetValue(400001060,out var guardian)?guardian.Level:group.Tier,Extension=e with{Facilities=fs}};
    }
    internal static uint[] Scores(GuildGroup group,GuildMember[] members,DateTimeOffset now)
    {
        var period=GuildCN.Period(now);
        int weekStart=period.Day-(period.Day-new DateOnly(1970,1,1).DayNumber)%7;
        return [(uint)Math.Min(100,members.Length),(uint)Math.Min(90,members.Count(m=>m.Login>=weekStart)),
            (uint)Math.Min(1000,members.Sum(m=>m.Month==period.Month?(long)m.Monthly:0)),0,0,0];
    }
}
internal sealed record GuildExtensionResult(bool Ok,CharRow Row,string Message,int Value=0,bool Replayed=false);

public sealed partial class CharStore
{
    internal GuildExtensionResult ChangeGuild(CharRow expected,string receipt,string input,
        Func<GuildGroup,GuildBook,CharRow,(GuildGroup Guild,CharRow Row,string Message,int Value)> change)
    {
        lock(_gate)
        {
            if(!GuildActorCurrent(expected)||_file.Guilds is not {} existing ||
                !existing.Groups.TryGetValue(existing.People.GetValueOrDefault(expected.Id)?.Guild??0,out var original))
                return new(false,expected,"公会或角色资料已变化。");
            if(receipt.Length is <1 or >160 || input.Length>4096)return new(false,expected,"请求编号无效。");
            if(original.Extension.Receipts.TryGetValue(receipt,out var replay))
                return replay.Input==input?new(true,expected,replay.Message,replay.Value,true):new(false,expected,"请求编号已用于其他操作。");
            // Never mutate dictionaries owned by the last committed snapshot.
            var book=JsonSerializer.Deserialize<GuildBook>(JsonSerializer.Serialize(existing))!;
            var group=GuildExtensionRules.Advance(book.Groups[original.Id],DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            try
            {
                var planned=change(group,book,expected);
                var e=planned.Guild.Extension;
                e.Receipts.Add(receipt,new(input,planned.Message,planned.Value));
                book.Groups[group.Id]=planned.Guild with{Extension=e with{Revision=checked(original.Extension.Revision+1)}};
                NormalizeGuildExtensions(book,DateTimeOffset.UtcNow);
                var next=_file.StageRoster();next.Guilds=book;
                int at=next.Characters.FindIndex(c=>c.Id==expected.Id&&c.AccountId==expected.AccountId);
                next.Characters[at]=planned.Row;
                SaveFile(next);
                return new(true,planned.Row,planned.Message,planned.Value);
            }
            catch(Exception ex) when(ex is InvalidDataException or InvalidOperationException or IOException or OverflowException or MySqlConnector.MySqlException)
            {return new(false,expected,ex is InvalidDataException?ex.Message:"本次操作未保存，请刷新后重试。");}
        }
    }

    internal GuildExtensionResult GuildGrade(CharRow row,string receipt,string input,byte grade,uint? permissions,string? label,int target=0)
        =>ChangeGuild(row,receipt,input,(g,b,r)=>
        {
            if(grade is <2 or >5)throw new InvalidDataException("职位编号无效。");
            if(target!=0)
            {
                if(!GuildExtensionRules.Can(g,r.Id,GuildExtensionRules.Appoint) || b.People.GetValueOrDefault(target)?.Guild!=g.Id ||
                    target==g.Leader || target==r.Id || GuildExtensionRules.Grade(g,r.Id)>=grade ||
                    GuildExtensionRules.Grade(g,r.Id)>=GuildExtensionRules.Grade(g,target))throw new InvalidDataException("当前职位没有任命权限。");
                g.Extension.Grades[target]=grade;
                foreach(uint key in g.Extension.Circles.Values.Where(c=>c.Leader==target).Select(c=>c.Id).ToArray())g.Extension.Circles.Remove(key);
            }
            else
            {
                if(g.Leader!=r.Id)throw new InvalidDataException("仅会长可以修改职位设置。");
                if(permissions is {} mask)
                {
                    if(((mask^GuildExtensionRules.Permissions(g,grade))&~GuildExtensionRules.Editable)!=0)throw new InvalidDataException("包含不可编辑的权限。");
                    g.Extension.Permissions[grade]=mask;
                }
                if(label is {} name)
                {
                    if(!GuildExtensionRules.Text(name,23) || Enumerable.Range(1,5).Any(n=>n!=grade&&GuildExtensionRules.GradeName(g,n)==name))throw new InvalidDataException("职位名为空、过长或重复。");
                    g.Extension.GradeNames[grade]=name;
                }
            }
            return(g,r,"职位设置已保存。",0);
        });

    internal GuildExtensionResult GuildFacilityAction(CharRow row,string receipt,string input,uint npc,uint action,uint argument)
        =>ChangeGuild(row,receipt,input,(g,b,r)=>
        {
            var f=GuildExtensionRules.Facility(g,npc);long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if(!GuildExtensionRules.Can(g,r.Id,GuildExtensionRules.ManageFacility))throw new InvalidDataException("没有设施管理权限。");
            if(action==1)
            {
                if(f.Upgrade!=0 || f.Level>=GuildExtensionRules.MaxLevel(npc))throw new InvalidDataException("设施已满级或正在升级。");
                int[] funds=[0,100000,200000,300000,500000],crystals=[0,1,15,30,50],days=[0,5,7,10,15];
                if(npc>=400001064){funds=[0,200000,300000,500000];crystals=[0,15,30,50];days=[0,7,10,15];}
                int requiredClass=npc==400001060?f.Level-1:npc>=400001064?f.Level+1:f.Level;
                int requiredLevel=npc switch {400001060=>10,400001061 or 400001065=>1,400001062=>4,400001063=>f.Level==4?5:6,400001064=>2,400001066=>f.Level==3?9:10,_=>f.Level==3?7:8};
                int guildClass=g.Tier-1,localLevel=1+GuildCN.Goals.Skip(guildClass*10).Take(9).Count(x=>g.Xp>=x);
                if(guildClass<requiredClass || guildClass==requiredClass&&localLevel<requiredLevel || g.Funds<funds[f.Level] || g.Crystals<crystals[f.Level])throw new InvalidDataException("公会品阶、等级、资金或结晶体不足。");
                g=g with{Funds=g.Funds-funds[f.Level],Crystals=g.Crystals-crystals[f.Level]};
                f=f with{Upgrade=now+days[f.Level]*86400L};
            }
            else if(action==2)
            {
                int days=argument switch{0=>1,1=>7,2=>15,_=>0};
                if(npc<400001064 || days==0 || Math.Max(now,f.Contract)+days*86400L>now+90*86400L)throw new InvalidDataException("契约设施或期限无效。");
                int[] price=[0,3000,6000,10000,15000];int cost=checked(price[f.Level]*days);
                if(g.Funds<cost)throw new InvalidDataException("公会资金不足。");
                g=g with{Funds=g.Funds-cost};f=f with{Contract=Math.Max(now,f.Contract)+days*86400L};
            }
            else throw new InvalidDataException("设施操作无效。");
            g.Extension.Facilities[npc]=f;
            return(g,r,"设施状态已保存。",0);
        });
}
