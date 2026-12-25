using System.Reflection;
using System.Text.Json.Nodes;
using FreshRoot;

// Original extractor metadata and existing eligibility reads only.
// Never invoke Recover, practice, production, a game handler or write.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
var tools=(Dictionary<long,ExpertJobs.Tool>)typeof(ExpertJobs).GetField("Tools",
    BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
var extraction=(Dictionary<(int Item,int Rarity),(uint Product,decimal Scale)>)typeof(ExpertJobs).GetField("Extraction",
    BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
(byte Job,int[] Tools,int[] Recipes,int FirstMaterial,int LastColour)[] groups=[
    (1,[2600482,2600483,2600484,2600485,2600486,2600550],[2600512,2600513,2600514,2600515,2600516,2600653],3167,3036),
    (2,[2600463,2600464,2600465,2600466,2600467,2600547],[2600492,2600493,2600494,2600495,2600496,2600576],3166,3034),
    (4,[2600474,2600475,2600476,2600477,2600478,2600549],[2600502,2600503,2600504,2600505,2600506,2600620],3166,3035)
];
int[] levels=[1,35,45,55,65,75],rarities=[0,1,2,3,5,6];
decimal[][] baseRates=[
    [0.011m,0.022m,0.033m,0.044m,0.04m,0.044m],
    [0.023m,0.0345m,0.046m,0.0575m,0.05m,0.0575m],
    [0.024m,0.036m,0.048m,0.072m,0.06m,0.072m],
    [0.0375m,0.05m,0.075m,0.1m,0.08m,0.1m],
    [0.0375m,0.05m,0.075m,0.125m,0.1m,0.125m],
    [0.052m,0.065m,0.104m,0.26m,0.15m,0.195m]
];
uint[] soulProducts=[2610042,2610043,2610044,2610048,3262,3262];
decimal[] soulRates=[0.01m,0.01m,0.01m,0.01m,0.05m,0.065m];
CharRow Fixture(int level,int profession,int rank)
{
    var root=JsonNode.Parse(CharStore.NewState(0,level,0))!.AsObject();
    if(profession!=0)root["expert_job"]=new JsonObject{["id"]=profession,["level"]=rank};
    else root.Remove("expert_job");
    return new CharRow(1,"synthetic_extractor_read",0,"提取器审",level,0,root.ToJsonString());
}
Check(tools.Count==18&&extraction.Count==108,"original 18 extractor templates, 108 exact supported rarity rows");
foreach(var (job,ids,recipes,firstMaterial,lastColour) in groups)
{
    for(int tier=0;tier<6;tier++)
    {
        int id=ids[tier],rank=1+2*tier;
        Check(ExpertJobs.IsTool(id)&&tools.TryGetValue(id,out var tool)&&
            tool==new ExpertJobs.Tool(job,levels[tier],rank,0,1),
            "native extractor profession/level/rank/experience metadata "+id);
        int legalLevel=Math.Max(20,levels[tier]);var valid=Fixture(legalLevel,job,rank);
        string before=valid.StateJson;
        Check(ExpertJobs.CanExtract(valid,id)&&
            !ExpertJobs.CanExtract(Fixture(100,0,11),id)&&
            !ExpertJobs.CanExtract(Fixture(100,job==1?2:1,11),id)&&
            !ExpertJobs.CanExtract(Fixture(100,3,11),id)&&
            !ExpertJobs.CanExtract(Fixture(100,job,rank-1),id)&&valid.StateJson==before,
            "native local profession eligibility read only "+id);
        if(tier>0)
            Check(!ExpertJobs.CanExtract(Fixture(levels[tier]-1,job,rank),id),
                "native character level requirement "+id);
        int[] required=tier==0?[firstMaterial,10,3037,300]:
            [ids[tier-1],1,3037,300+tier*100,tier switch{1=>3034,2=>3033,3=>3036,4=>3035,_=>lastColour},200];
        // Final alchemist soul-extractor recipe stores colour before colourless;
        // preserve exact source order rather than apply a guessed normalization.
        if(job==4&&tier==5)required=[ids[tier-1],1,3035,200,3037,800];
        Check(ExpertJobs.IsRecipe(recipes[tier])&&ExpertJobs.Recipes.TryGetValue(recipes[tier],out var recipe)&&
            recipe.Job==job&&recipe.Rank==rank&&recipe.Product==id&&recipe.Count==1&&recipe.Inputs.SequenceEqual(required),
            "native extractor recipe material description only "+recipes[tier]);
        for(int index=0;index<rarities.Length;index++)
        {
            uint product=job==1?3227u:job==2?2610024u:soulProducts[index];
            decimal scale=job==4?soulRates[index]:baseRates[tier][index];
            Check(extraction.TryGetValue((id,rarities[index]),out var pair)&&pair==(product,scale),
                "native static extraction product/scale "+id+"/"+rarities[index]);
        }
        Check(!extraction.ContainsKey((id,4))&&!extraction.ContainsKey((id,7)),
            "native unsupported rarity not invented "+id);
    }
}
Check(!ExpertJobs.IsTool(2600481)&&!ExpertJobs.IsTool(2600487)&&
    !ExpertJobs.IsTool(2600141),"unrelated templates not classified extractors");
Console.WriteLine($"Native extractor metadata: {checks} assertions passed; static descriptions and pure eligibility only.");
