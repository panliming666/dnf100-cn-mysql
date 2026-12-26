#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

internal sealed record AltarRewardPlan(OperatingItem[] Cards)
{
    internal OperatingReward Reward => new(Cards.Where(c=>c.Item==0).Sum(c=>c.Count),0,Cards.Where(c=>c.Item!=0).ToArray());

    internal static AltarRewardPlan Draw(bool ultimate,int weightedKills,Random random,Func<int,Random,uint> item)
    {
        // Read through AradForge from the active Script.pvf:
        // bloodclearreward: 50/47/100; gold weight 7.
        // itemdropinfo_common level 60:872/13, level 65:977/11.
        int level=ultimate?65:60, progress=ultimate?7:10;
        uint Gold()
        {
            int amount=ultimate?977:872,variance=ultimate?11:13;
            long piece=(long)amount*175/1000*Math.Max(1,weightedKills)/2/2;
            return (uint)Math.Clamp(piece*(100+random.Next(-variance,variance+1))/100*7,1,100000000);
        }
        var cards=new List<OperatingItem>();
        for(int i=0;i<10;i++)
        {
            int roll=random.Next(1000);
            if(roll<50*progress)cards.Add(new(0,Gold()));
            else if(roll<97*progress && item(level,random) is var id && id!=0)cards.Add(new(id,1));
        }
        if(cards.Count==0)cards.Add(new(0,Gold()));
        return new(cards.ToArray());
    }

    internal byte[] Packet(int rounds)
    {
        if(Cards.Length is <1 or >10)throw new InvalidDataException("Altar requires one to ten rewards");
        var body=new List<byte>{(byte)rounds,(byte)rounds,(byte)Cards.Length};
        foreach(var item in Cards){Wire.PutU32(body,checked((uint)item.Item));Wire.PutU32(body,checked((uint)item.Count));}
        body.AddRange(new byte[3]);return body.ToArray();
    }
}

public static partial class DungeonRewards
{
    internal static uint AltarCard(int level,Random random)
    {
        // togclearreward: cumulative rarity 500000,1000000; level window -7/+3.
        int rarity=random.Next(1000000)<500000?0:1;
        var pool=CardGear.Value.Where(g=>g.Rarity==rarity && g.Level>=level-7 && g.Level<level+3 && g.Weight>0).ToArray();
        long total=pool.Sum(g=>(long)g.Weight);
        if(total==0)return 0;
        long pick=random.NextInt64(total);
        foreach(var gear in pool){if(pick<gear.Weight)return checked((uint)gear.Id);pick-=gear.Weight;}
        return 0;
    }
}

internal sealed partial class BloodAltar
{
    internal int WeightedKills;
    internal uint ElapsedMs;
    internal AltarRewardPlan? Prizes;
    internal long CompletedAt;
    internal bool PrizePublished;
    internal bool ReturnPublished;
}

public sealed partial class CharStore
{
    internal CharRow? CommitAltarClear(GameSession s,AltarRewardPlan prizes)
    {
        var row=s.Selected;
        if(row==null || s.Altar is not {Won:true} || s.DungeonId is not (11006 or 11007))return null;
        string key=$"altar:{s.DungeonId}:{s.DungeonEnteredAt.UtcTicks}";
        var old=JsonNode.Parse(row.StateJson)?["operating_receipts"] as JsonObject;
        if(old?.ContainsKey(key)==true)return FindCharacter(row.Id);
        string state=PlanQuestAndTitleClear(row,s.DungeonId,s.DungeonDifficulty,EpicQuests.RaidResult.From(s),
            s.RaidTitles?.Finish(s),s.EntryPetSerial);
        state=PetProgress.Grow(row,state,s.EntryPetSerial,s.PetFatiguePaid);
        var root=JsonNode.Parse(state)!.AsObject();
        var best=(root["altar_best_ms"]??=new JsonObject()).AsObject();
        string dungeon=s.DungeonId.ToString();
        best[dungeon]=Math.Min(best[dungeon]?.GetValue<uint>()??uint.MaxValue,s.Altar.ElapsedMs);
        state=root.ToJsonString();
        var rewarded=PlanOperatingReward(row,state,key,prizes.Reward,false,"祭坛通关奖励");
        return rewarded==null?null:CommitDungeonGold(row,rewarded,checked((int)prizes.Reward.Gold));
    }
}

public sealed partial class GameServer
{
    private async Task PublishAltarResultAsync(Stream stream,GameSession s,long now)
    {
        if(s.Altar is not {CompletedAt:>0,Prizes:{} prizes} run || !run.InRoom(s) || !s.SettlementPublished)return;
        if(!run.PrizePublished && now-run.CompletedAt>=8000)
        {
            await SendAsync(stream,s,0,209,prizes.Packet(run.MaxRounds),"altar-prize209");run.PrizePublished=true;
        }
        if(!run.ReturnPublished && now-run.CompletedAt>=22000)
        {
            await SendAsync(stream,s,0,261,[1],"altar-return261");run.ReturnPublished=true;
        }
    }
}
