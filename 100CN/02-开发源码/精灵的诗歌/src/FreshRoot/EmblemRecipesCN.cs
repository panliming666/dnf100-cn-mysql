#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace FreshRoot;

// CN100 emblemcompound_chn.etc uses [grade], not [rarity]. Grade 4 is
// platinum and grade 7 is luminous, although both have rarity 6.
internal static partial class EmblemRecipesCN
{
    internal const uint Fragments=490706607;
    private const int PlatinumBooster=490701271;
    private sealed record Pick(int Booster,int Weight);
    private sealed record Booster(int Draws,Pick[] Picks);
    private sealed record Rules(Dictionary<int,int[]> Recipes,Dictionary<uint,int> Grades,
        Dictionary<int,Booster> Weighted,Dictionary<int,uint[]> Pools,uint[][] Platinum,
        Dictionary<int,int> Extra,Dictionary<uint,string> Names);
    private static readonly Lazy<Rules> Source=new(()=>
    {
        using var data=new MemoryStream(Convert.FromBase64String(Data));
        using var input=new GZipStream(data,CompressionMode.Decompress);
        return JsonSerializer.Deserialize<Rules>(input)!;
    });

    internal static string Name(uint id) => id==Fragments ? "劣化的徽章碎片" :
        Source.Value.Names.GetValueOrDefault(id) ?? $"徽章 {id}";

    internal static bool Compound(int job,uint[] materials,Dictionary<uint,int> results,int guildBonus=0)
    {
        var rules=Source.Value;
        if (materials.Length is <2 or >5 ||
            !rules.Grades.TryGetValue(materials[0],out int grade) ||
            !materials.All(i=>rules.Grades.GetValueOrDefault(i)==grade) ||
            !rules.Recipes.TryGetValue(grade,out var formulas) ||
            materials.Length>formulas.Length+1) return false;
        return Roll(job,formulas[materials.Length-2],results,0,grade,guildBonus);
    }

    // Add percentage points only to outcomes above the input grade. Existing
    // higher-grade outcomes keep their relative weights; no new pool is invented.
    internal static int[] CompoundWeights(int[] weights,bool[] improved,int bonus)
    {
        if(weights.Length!=improved.Length||weights.Any(w=>w<0))throw new ArgumentException("Invalid emblem weights");
        var output=weights.Select(w=>checked(w*100)).ToArray();long good=0,bad=0;
        for(int i=0;i<output.Length;i++){if(improved[i])good+=output[i];else bad+=output[i];}
        if(good==0||bad==0)return output;
        long transfer=Math.Min(bad,(good+bad)*Math.Clamp(bonus,0,10)/100),goodAt=0,badAt=0;
        for(int i=0;i<output.Length;i++)
        {
            if(improved[i]){long at=goodAt;goodAt+=output[i];output[i]+=(int)(goodAt*transfer/good-at*transfer/good);}
            else{long at=badAt;badAt+=output[i];output[i]-=(int)(badAt*transfer/bad-at*transfer/bad);}
        }
        return output;
    }
    private static int LowestGrade(int booster,int depth=0)
    {
        var rules=Source.Value;if(depth>3)return 0;if(booster==PlatinumBooster)return 4;
        if(rules.Pools.TryGetValue(booster,out var pool))return pool.Select(id=>rules.Grades.GetValueOrDefault(id)).DefaultIfEmpty(0).Min();
        return rules.Weighted.TryGetValue(booster,out var group)?group.Picks.Select(p=>LowestGrade(p.Booster,depth+1)).DefaultIfEmpty(0).Min():0;
    }

    // avatardisjointinfo_chn.etc: 10, 20 or 120 base points. Apply each
    // listed result booster once. Individual draw counts live in the stk.
    internal static bool Disjoint(int job,int grade,int socketPoints,Dictionary<uint,int> results)
    {
        int baseline=grade switch {1=>10,2=>20,3=>120,_=>0};
        if (baseline==0 || socketPoints<0) return false;
        int[] tables=(baseline+socketPoints) switch
        {
            <20=>[490701272],
            <50=>[490701272,490701273],
            <70=>[490701272,490701274],
            <120=>[490701275,490701276,490701277],
            _=>[490701275,490706412,490701277]
        };
        foreach(int id in tables)
            if (!Roll(job,id,results)) return false;
        return true;
    }

    // Outer booster chooses a pool. [stackable] and [charactor] rows in
    // these CN tables have equal weights of 100 and give one emblem.
    internal static bool Roll(int job,int booster,Dictionary<uint,int> results,int depth=0,int inputGrade=-1,int bonus=0)
    {
        var rules=Source.Value;
        if (depth>3 || job<0 || job>=rules.Platinum.Length) return false;
        if (rules.Weighted.TryGetValue(booster,out var group))
        {
            for(int k=0;k<group.Draws;k++)
            {
                int[] weights=bonus>0&&inputGrade>=0?CompoundWeights(group.Picks.Select(p=>p.Weight).ToArray(),group.Picks.Select(p=>LowestGrade(p.Booster)>inputGrade).ToArray(),bonus):group.Picks.Select(p=>p.Weight).ToArray();
                int ticket=RandomNumberGenerator.GetInt32(weights.Sum()),index=0;
                while((ticket-=weights[index])>=0)index++;
                var chosen=group.Picks[index];
                if (!Roll(job,chosen.Booster,results,depth+1)) return false;
            }
            return true;
        }
        uint[]? pool=booster==PlatinumBooster ? rules.Platinum[job] : rules.Pools.GetValueOrDefault(booster);
        if (pool==null || pool.Length==0) return false;
        uint id=pool[RandomNumberGenerator.GetInt32(pool.Length)];
        if (!MedalDaphne.Data.Value.Emblems.ContainsKey(id)) return false;
        results[id]=results.GetValueOrDefault(id)+1;
        // Seven same-grade pools also have a guaranteed [etc] row.
        if (rules.Extra.TryGetValue(booster,out int count))
            results[Fragments]=results.GetValueOrDefault(Fragments)+count;
        return true;
    }
}
