using FreshRoot;
using X=FreshRoot.GiteeNamedExperienceContract;

int checks=0;
void Check(bool condition,string name)
{
    if(!condition)throw new InvalidOperationException("FAIL "+name);
    checks++;Console.WriteLine("PASS "+name);
}
bool Invalid(Action action)
{
    try{action();return false;}catch(InvalidDataException){return true;}
}
bool BadEvent(Action action)
{
    try{action();return false;}catch(ArgumentOutOfRangeException){return true;}
}
var rates=new X.OrdinaryRates(1m,new decimal[]{1.3m,2m,2.5m,3m,4m},null);
var ordinary=new X.Context(true,1m,0,null,rates);
var story=ordinary with{Rates=rates with{StoryBonusPercents=new uint[]{100}}};
var actor=new X.Actor(61191,10,0,false,null);
X.Result Calc(X.Context context,X.Actor m,uint basis=256,uint player=10,uint max=100,decimal? capped=null,int @event=1)
    =>X.Calculate(context,m,basis,player,max,capped,@event);

var sample0=Calc(story,actor);
var sample3=Calc(story,actor with{Type=3});
Check(sample0.EffectiveMultiplier==2.6m&&sample0.BeforeEvent==665&&sample3.BeforeEvent==2660,
    "original synthetic story example basis256 x2.6, type0=665/type3=2660");
Check(Enumerable.Range(0,4).Select(t=>Calc(ordinary,actor with{Type=(uint)t}).BeforeEvent)
    .SequenceEqual(new uint[]{332,664,996,1328}),"exact base truncate then type0-3 multiply 1-4");
Check(Calc(story with{DungeonMultiplier=2m},actor).EffectiveMultiplier==5.2m&&
      Calc(ordinary with{Difficulty=1},actor).EffectiveMultiplier==2m,
    "actual ordinary story, dungeon and selected difficulty factors remain distinct");

uint[] boundaries=[49999,50000,51000,51001,55999,56000,60000,60001];
Check(boundaries.Select(code=>X.IsNamed(ordinary,actor with{Code=code}))
    .SequenceEqual(new[]{false,true,true,false,false,true,true,false}),
    "exact inclusive native named code intervals and outside boundaries");
var listed=ordinary with{NamedMonsterCodes=new HashSet<uint>{61191}};
Check(X.IsNamed(listed,actor)&&!X.IsNamed(ordinary,actor),
    "only supplied authoritative named code list can classify outside intervals");
var named=actor with{Code=56139};
Check(new uint[]{0,1,2}.All(t=>Calc(story,named with{Type=t}).EffectiveType==2&&
      Calc(story,named with{Type=t}).BeforeEvent==1995),
    "named type0/1/2 promotes only to type2 and multiplier three");
Check(!X.IsNamed(story,named with{Type=3})&&Calc(story,named with{Type=3}).BeforeEvent==2660,
    "type3 keeps ordinary boss type and multiplier four");
Check(!X.IsNamed(ordinary,named with{Dummy=true})&&!X.IsNamed(ordinary,named with{AiScriptIndex=0})&&
      !X.IsNamed(listed,actor with{AiScriptIndex=17})&&Calc(ordinary,named with{Dummy=true}).EffectiveType==0,
    "dummy or real scripted actor never receives named promotion, not a claim of kill eligibility");
Check(new uint[]{56139,56137,56010}.All(code=>X.IsNamed(ordinary,actor with{Code=code}))&&
      new uint[]{61191,61220,62106}.All(code=>!X.IsNamed(ordinary,actor with{Code=code})),
    "current three named-map candidates versus normal companions use individual code, not whole-room classification");

var special=new X.Context(false,2m,9,new HashSet<uint>{56139},null);
Check(!X.IsNamed(special,named)&&Calc(special,named).EffectiveMultiplier==2m&&Calc(special,named).BeforeEvent==512,
    "special owner keeps supplied own multiplier, not ordinary or named promotion");
Check(Calc(special with{Rates=rates},named).BeforeEvent==512,
    "unused ordinary rates do not affect special owner");
Check(Invalid(()=>Calc(ordinary with{Rates=null},actor))&&
      Invalid(()=>Calc(ordinary with{Difficulty=5},actor))&&Invalid(()=>Calc(story with{Difficulty=1},actor)),
    "ordinary missing or out-of-range difficulty/story rate refuses rather than guessing");
Check(Invalid(()=>Calc(ordinary with{Rates=rates with{Monster=-1}},actor))&&
      Invalid(()=>Calc(ordinary with{Rates=rates with{Difficulties=Array.Empty<decimal>()}},actor))&&
      Invalid(()=>Calc(ordinary with{Rates=rates with{Difficulties=new decimal[]{1001}}},actor)),
    "native resource invalid rates and widths refused");

Check(Calc(ordinary,actor with{Level=11},basis:101).BeforeEvent==147,
    "single decimal truncation after all factors, not old intermediate-stage truncation");
var penalties=new (uint Monster,decimal Rate)[]{(3,0.05m),(4,0.20m),(5,0.50m),(6,0.75m),(7,1m),(10,1m),
    (11,1.12m),(13,1.12m),(14,1m),(15,1m),(16,0.75m),(17,0.70m),(18,0.60m),(19,0.50m),(20,0.05m)};
Check(penalties.All(p=>Calc(ordinary,actor with{Level=p.Monster}).LevelPenalty==p.Rate),
    "exact original nonmaximum level penalty transition table");
Check(Invalid(()=>Calc(ordinary,actor,player:100))&&Invalid(()=>Calc(ordinary,actor,player:100,capped:0))&&
      Invalid(()=>Calc(ordinary,actor,player:100,capped:1.01m)),
    "actual maximum level requires supplied verified positive capped table value");
var capped=Calc(ordinary,named with{Level=74},basis:1000,player:100,capped:0.20m);
Check(capped.LevelPenalty==0.20m&&capped.BeforeEvent==780,
    "explicit synthetic maximum-level penalty applied before type, not guessed from current level difference");
Check(Calc(ordinary,actor,capped:0.20m).LevelPenalty==1m,
    "maximum-level table is not applied to nonmaximum characters");
var tiny=Calc(new X.Context(false,0.01m,0,null,null),actor with{Level=1,Type=3},basis:1);
Check(tiny.BeforeEvent==4,"nonzero true award truncates and clamps normal to one before type multiplier");
var zero=Calc(ordinary with{DungeonMultiplier=0m},named,@event:100);
Check(zero.BeforeEvent==0&&zero.AfterEvent==0,"zero effective multiplier produces no grant even with explicit event");
var saturated=Calc(special,actor with{Type=3},basis:uint.MaxValue,@event:100);
Check(saturated.BeforeEvent==uint.MaxValue&&saturated.AfterEvent==uint.MaxValue,
    "base, type and event products saturate unsigned range without wrap");
Check(Invalid(()=>Calc(ordinary with{DungeonMultiplier=decimal.MaxValue},actor))&&
      Invalid(()=>Calc(special with{DungeonMultiplier=-1m},actor)),
    "decimal overflow and negative multiplier fail closed");
var event2=Calc(story,named,@event:2);
Check(event2.BeforeEvent==1995&&event2.AfterEvent==3990&&Calc(story,named).AfterEvent==1995,
    "explicit event factor applied once after named type calculation, neutral one keeps original award");
Check(BadEvent(()=>Calc(ordinary,actor,@event:0))&&BadEvent(()=>Calc(ordinary,actor,@event:101)),
    "actual original event policy only allows explicit integer 1 through100");
Check(Invalid(()=>Calc(ordinary,actor with{Code=0}))&&Invalid(()=>Calc(ordinary,actor with{Level=0}))&&
      Invalid(()=>Calc(ordinary,actor with{Type=4}))&&Invalid(()=>Calc(ordinary,actor,basis:0))&&
      Invalid(()=>Calc(ordinary,actor,player:256)),
    "unqualified actor, unsupported type/level or absent native table basis refused");
Console.WriteLine($"GITEE_NAMED_EXPERIENCE_CONTRACT_PASS {checks} assertions");
