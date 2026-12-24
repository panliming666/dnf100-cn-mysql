#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FreshRoot;

// Original Gitee ordinary/named EXP arithmetic as an isolated contract.
// Callers must establish real reward eligibility, native actor facts and
// exact-version resource values separately. No live game path calls this.
public static class GiteeNamedExperienceContract
{
    public sealed record Actor(uint Code,uint Level,uint Type,bool Dummy,int? AiScriptIndex);
    public sealed record OrdinaryRates(decimal Monster,IReadOnlyList<decimal> Difficulties,
        IReadOnlyList<uint>? StoryBonusPercents);
    public sealed record Context(bool UsesOrdinaryRewards,decimal DungeonMultiplier,uint Difficulty,
        IReadOnlySet<uint>? NamedMonsterCodes,OrdinaryRates? Rates);
    public sealed record Result(bool Named,uint EffectiveType,decimal EffectiveMultiplier,decimal LevelPenalty,
        uint BeforeEvent,uint AfterEvent);

    public static bool IsNamed(Context context,Actor actor)
        =>context.UsesOrdinaryRewards&&actor.Type<3&&!actor.Dummy&&actor.AiScriptIndex==null&&
          (actor.Code is >=50000 and <=51000 or >=56000 and <=60000||
           context.NamedMonsterCodes?.Contains(actor.Code)==true);

    // The caller supplies actual resource-derived rates; special dungeons
    // preserve their own multiplier rather than inheriting ordinary profiles.
    private static decimal Multiplier(Context context)
    {
        if(context.DungeonMultiplier<0)throw new InvalidDataException("Negative dungeon experience multiplier.");
        if(!context.UsesOrdinaryRewards)return context.DungeonMultiplier;
        var rates=context.Rates??throw new InvalidDataException("Missing verified ordinary experience rates.");
        if(rates.Monster is <0 or >1000||rates.Difficulties==null||rates.Difficulties.Count is <1 or >16||
           rates.Difficulties.Any(x=>x<0||x>1000)||context.Difficulty>=(uint)rates.Difficulties.Count)
            throw new InvalidDataException("Missing or invalid verified difficulty/monster experience rates.");
        decimal story=1m;
        if(rates.StoryBonusPercents is {} bonus)
        {
            if(context.Difficulty>=(uint)bonus.Count)
                throw new InvalidDataException("Missing verified story difficulty experience rate.");
            story+=bonus[(int)context.Difficulty]/100m;
        }
        try{return checked(context.DungeonMultiplier*rates.Monster*rates.Difficulties[(int)context.Difficulty]*story);}
        catch(OverflowException ex){throw new InvalidDataException("Dungeon experience multiplier exceeds decimal capacity.",ex);}
    }

    private static decimal Penalty(uint monsterLevel,uint playerLevel,uint maximumLevel,decimal? cappedPenalty)
    {
        // At the actual maximum level, the original uses a resource-derived
        // penalty table. A missing table value is explicitly unsupported here.
        if(playerLevel==maximumLevel)
        {
            if(cappedPenalty is not decimal capped||capped<=0m||capped>1m)
                throw new InvalidDataException("Missing or invalid verified maximum-level experience penalty.");
            return capped;
        }
        long difference=(long)monsterLevel-playerLevel;
        return difference switch
        {
            <=-7=>0.05m,-6=>0.20m,-5=>0.50m,-4=>0.75m,
            -3 or -2 or -1 or 0=>1m,1 or 2 or 3=>1.12m,4 or 5=>1m,
            6=>0.75m,7=>0.70m,8=>0.60m,9=>0.50m,_=>0.05m
        };
    }

    // basis is the actual monster-level table lookup, not the monster code;
    // eventMultiplier is explicit and never inherited from current CN100 x2.
    public static Result Calculate(Context context,Actor actor,uint basis,uint playerLevel,
        uint maximumLevel,decimal? verifiedMaximumLevelPenalty,int eventMultiplier)
    {
        ArgumentNullException.ThrowIfNull(context);ArgumentNullException.ThrowIfNull(actor);
        if(actor.Code==0||actor.Level is 0 or >255||playerLevel is 0 or >255||
           maximumLevel is 0 or >255||actor.Type>3||basis==0)
            throw new InvalidDataException("Missing or unsupported native actor/experience inputs.");
        if(eventMultiplier is <1 or >100)
            throw new ArgumentOutOfRangeException(nameof(eventMultiplier),"Experience event multiplier must be between 1 and 100.");
        decimal multiplier=Multiplier(context);
        decimal penalty=Penalty(actor.Level,playerLevel,maximumLevel,verifiedMaximumLevelPenalty);
        bool named=IsNamed(context,actor);
        uint type=named?2u:actor.Type;
        if(multiplier==0m)return new(named,type,multiplier,penalty,0,0);
        decimal raw;
        try{raw=decimal.Truncate(checked(basis*multiplier*penalty));}
        catch(OverflowException ex){throw new InvalidDataException("Monster experience exceeds decimal capacity.",ex);}
        uint normal=(uint)Math.Clamp(raw,1m,(decimal)uint.MaxValue);
        uint before=(uint)Math.Min((ulong)normal*(type+1u),(ulong)uint.MaxValue);
        uint after=(uint)Math.Min((ulong)before*(uint)eventMultiplier,(ulong)uint.MaxValue);
        return new(named,type,multiplier,penalty,before,after);
    }
}
