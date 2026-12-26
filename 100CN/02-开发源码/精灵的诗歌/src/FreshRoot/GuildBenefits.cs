using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FreshRoot;

internal sealed record GuildBenefitSpec(uint Id,uint Npc,int Level,bool Common,int Funds,int Coins,int Gold,int Minutes,int Value,uint Item=0,int Count=0)
{internal bool Craft=>Item!=0;}
internal static class GuildBenefits
{
    internal static readonly IReadOnlyDictionary<uint,GuildBenefitSpec> All=Build();
    private static Dictionary<uint,GuildBenefitSpec> Build()
    {
        var result=new Dictionary<uint,GuildBenefitSpec>();void Add(GuildBenefitSpec s)=>result.Add(s.Id,s);
        int[] funds=[30000,60000,100000,150000,200000],coins=[200,400,600,800,1000];
        int[] crystals=[10000,30000,50000,100000,200000],crystalYield=[1,3,5,7,10],teranium=[4,6,8,12,16];
        for(int i=0;i<5;i++)
        {
            Add(new((uint)(1004+i*5),400001060,i+1,true,crystals[i],0,0,1440,crystalYield[i],490013121,crystalYield[i]));
            Add(new((uint)(2001+i*2),400001061,i+1,false,0,400,0,1440,1,10158964,teranium[i]));
            for(int category=3;category<=4;category++)
            {
                Add(new((uint)(category*1000+1+i*2),(uint)(400001059+category),i+1,true,funds[i],0,0,180,i+1));
                Add(new((uint)(category*1000+2+i*2),(uint)(400001059+category),i+1,false,0,coins[i],0,30,i+1));
            }
        }
        int[] highFunds=[60000,100000,150000,200000],highCoins=[400,600,800,1000],trainCoins=[200,400,600,1000],trainGold=[300000,500000,800000,1500000];
        for(int level=0;level<4;level++)
        {
            for(int category=0;category<4;category++)Add(new((uint)(5001+category*4+level),400001064,level+1,false,0,trainCoins[level],trainGold[level],0,1));
            foreach(int category in new[]{6,8})
            {
                uint npc=category==6?400001066u:400001067u;int value=category==6?5:level+2;
                Add(new((uint)(category*1000+1+level*2),npc,level+1,true,highFunds[level],0,0,180,value));
                Add(new((uint)(category*1000+2+level*2),npc,level+1,false,0,highCoins[level],0,30,value));
            }
        }
        int[] alLevel=[1,1,2,3,4],alCoins=[200,200,300,400,500],alGold=[100000,100000,150000,300000,500000];
        for(int i=0;i<5;i++)Add(new((uint)(7001+i),400001065,alLevel[i],false,0,alCoins[i],alGold[i],1440,30,(uint)(490013242+i),30));
        return result;
    }
}

public sealed partial class CharStore
{
    internal int GuildCraftBonus(CharRow row,int category)
    {
        lock(_gate)
        {
            var view=GuildFor(row,DateTimeOffset.UtcNow);if(view==null)return 0;
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return view.Group.Extension.Benefits.Where(b=>!b.Craft&&b.Ends>now&&(b.Character==0||b.Character==row.Id)&&b.Id/1000==category)
                .Where(b=>GuildBenefits.All.TryGetValue(b.Id,out var spec)&&
                    (spec.Npc<400001064||GuildExtensionRules.Facility(view.Group,spec.Npc).Contract>now))
                .GroupBy(b=>b.Character).Sum(g=>g.Max(b=>b.Value));
        }
    }
    internal int GuildCraftFailure(CharRow row,int category,int failure)=>Math.Max(0,failure-GuildCraftBonus(row,category)*1000);
    internal GuildExtensionResult GuildBenefitAction(CharRow row,string receipt,string input,uint action,uint npc,uint benefit,uint[]? slots=null)
        =>ChangeGuild(row,receipt,input,(g,b,r)=>
        {
            var e=g.Extension;long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if(action==6)
            {
                var trainer=GuildExtensionRules.Facility(g,400001064);
                var active=(slots??[]).Where(x=>x!=0).Distinct().ToArray();
                var states=e.Trainer.GetValueOrDefault(r.Id,new byte[16]);
                if(trainer.Contract<=now||active.Length>12||active.Any(id=>id is <5001 or >5016||GuildBenefits.All[id].Level>trainer.Level||states[id-5001]<2))
                    throw new InvalidDataException("训练官契约、已购项目或槽位不符合要求。");
                e.Trainer[r.Id]=states.Select((v,i)=>v<2?v:active.Contains((uint)(5001+i))?(byte)3:(byte)2).ToArray();
                return(g,r,"训练官槽位已保存。",0);
            }
            if(!GuildBenefits.All.TryGetValue(benefit,out var spec)||npc!=0&&npc!=spec.Npc)throw new InvalidDataException("福利编号无效。");
            int owner=spec.Common?0:r.Id;var facility=GuildExtensionRules.Facility(g,spec.Npc);
            if(spec.Common&&!GuildExtensionRules.Can(g,r.Id,GuildExtensionRules.ManageFacility))throw new InvalidDataException("没有公共福利管理权限。");
            if(action==5)
            {
                if(!spec.Craft||e.Benefits.RemoveAll(v=>v.Id==benefit&&v.Character==owner&&v.Craft)==0)throw new InvalidDataException("没有进行中的该项生产。");
                return(g,r,"生产已取消，费用不返还。",0);
            }
            if(action is not (3 or 4)||spec.Craft!=(action==4)||facility.Level<spec.Level||spec.Npc>=400001064&&facility.Contract<=now||facility.Upgrade>0)
                throw new InvalidDataException("设施等级、契约或福利操作不符合要求。");
            if(spec.Npc==400001060&&g.Crystals>=5000)throw new InvalidDataException("公会结晶体已满。");
            e.Benefits.RemoveAll(v=>!v.Craft&&v.Ends>0&&v.Ends<=now);
            if(e.Benefits.Any(v=>v.Character==owner&&(v.Id==benefit||v.Craft==spec.Craft&&GuildBenefits.All[v.Id].Npc==spec.Npc)))
                throw new InvalidDataException("已拥有该福利或该设施正在生产。");
            if(spec.Npc==400001061&&spec.Craft)
            {
                int week=GuildCN.Period(DateTimeOffset.UtcNow).Week;
                var member=b.People[r.Id];var timed=member.Timed==null?new Dictionary<int,GuildExpiry>():new(member.Timed);
                // This personal ledger survives leaving or joining another guild.
                if(timed.GetValueOrDefault(2000) is {} prior&&prior.Week>=week)throw new InvalidDataException("本周已安排精炼时空石制作。");
                timed[2000]=new(week,1);b.People[r.Id]=member with{Timed=timed};
            }
            if(g.Funds<spec.Funds||GetGold(r)<spec.Gold)throw new InvalidDataException("资金或金币不足。");
            if(spec.Coins>0)r=GuildTake(r,GuildCN.Coin,spec.Coins)??throw new InvalidDataException("公会硬币不足。");
            r=r with{StateJson=WithGold(r.StateJson,GetGold(r)-spec.Gold)};g=g with{Funds=g.Funds-spec.Funds};
            if(benefit is >=5001 and <=5016)
            {
                var states=e.Trainer.GetValueOrDefault(r.Id,new byte[16]);
                if(states[benefit-5001]>=2)throw new InvalidDataException("已购买该训练官项目。");
                states=(byte[])states.Clone();states[benefit-5001]=2;e.Trainer[r.Id]=states;
            }
            else e.Benefits.Add(new(benefit,owner,now+spec.Minutes*60L,spec.Value,spec.Craft));
            return(g,r,"福利状态已保存。",0);
        });

    internal GuildExtensionResult CompleteGuildCrafts(CharRow row,string receipt)
        =>ChangeGuild(row,receipt,"craft-completion",(g,b,r)=>
        {
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach(var work in g.Extension.Benefits.Where(x=>x.Craft&&x.Ends<=now&&(x.Character==0||x.Character==r.Id)).ToArray())
            {
                var spec=GuildBenefits.All[work.Id];
                if(work.Character==0)g=g with{Crystals=Math.Min(5000,checked(g.Crystals+spec.Count))};
                else
                {
                    string key=$"guild-craft:{g.Id}:{work.Character}:{work.Id}:{work.Ends}";
                    string state=PlanOperatingReward(r,r.StateJson,key,new(0,0,[new(spec.Item,spec.Count)]),true,"公会设施制作")??throw new InvalidDataException("制作奖励暂未保存。");
                    r=r with{StateJson=state};
                }
                g.Extension.Benefits.Remove(work);
            }
            return(g,r,"已保存完成的设施生产。",0);
        });
}
