using System.Text.Json;
using FreshRoot;

// Original fixed-level skill catalogue and standalone display arithmetic.
// No role, skill grant/training, entitlement, account, message or save.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
int[][] expected=[
    [0,86,87,85,88,297],
    [0,67,71,64,63,0],
    [0,64,54,67,70,374],
    [0,74,82,305,109,343],
    [0,84,90,93,119,0],
    [0,233,97,96,98,0],
    [0,57,59,97,114,0],
    [0,67,41,105,63,0],
    [0,49,48,127,82,108],
    [0,0,0,0,0,0],
    [0,0,0,0,0,0],
    [0,54,74,19,73,291],
    [0,51,76,121,144,0],
    [0,52,24,86,103,0],
    [0,33,51,64,77,0],
    [0,72,12,34,94,0]
];
using var input=typeof(SkillBranches).Assembly.GetManifestResourceStream(
    typeof(SkillBranches).Assembly.GetManifestResourceNames().Single(n=>n.EndsWith(".all-job-skills.json")||n=="all-job-skills.json"))!;
using var raw=JsonDocument.Parse(input);
int[] Ints(JsonElement row,string key)=>row.GetProperty(key).EnumerateArray().Select(v=>v.GetInt32()).ToArray();
Check(expected.Length==16&&expected.Sum(job=>job.Count(v=>v!=0))==61&&
    FixedSkillLevels.FirstAwakening.Length==16&&FixedSkillLevels.BasicAttack==174,
    "original 16 careers with 61 mapped fixed first-awakening skills");
for(int job=0;job<16;job++)
{
    var skills=raw.RootElement.GetProperty(job.ToString());
    Check(FixedSkillLevels.FirstAwakening[job].SequenceEqual(expected[job])&&
        Enumerable.Range(0,6).All(branch=>
            FixedSkillLevels.Awakening(job,(byte)branch)==0&&
            Enumerable.Range(1,3).All(stage=>
                FixedSkillLevels.Awakening(job,(byte)((stage<<4)|branch))==expected[job][branch])&&
            FixedSkillLevels.Awakening(job,(byte)(0x40|branch))==0)&&
        Enumerable.Range(6,10).All(branch=>FixedSkillLevels.Awakening(job,(byte)(0x10|branch))==0),
        "original first awakening map and unsupported-stage/branch zeros "+job);
    var basic=skills.GetProperty("174");
    var def=SkillBranches.Get(job,174,0);
    Check(Ints(basic,"Growth").SequenceEqual(new[]{1,1,1,1,1,1})&&
        Ints(basic,"Max").SequenceEqual(new[]{200})&&Ints(basic,"Cost").SequenceEqual(new[]{0})&&
        Ints(basic,"Required").SequenceEqual(new[]{1})&&Ints(basic,"Interval").SequenceEqual(new[]{1})&&
        Ints(basic,"Prereq").Length==0&&Ints(basic,"Tp").Length==0&&!basic.GetProperty("Active").GetBoolean()&&
        def is {RequiredLevel:1,Interval:1,UsesTp:false,Active:false}&&def.Costs.SequenceEqual(new[]{0}),
        "actual embedded original basic attack definition "+job);
    for(int branch=0;branch<6;branch++)
    {
        int id=expected[job][branch];if(id==0)continue;
        var item=skills.GetProperty(id.ToString());
        var actual=SkillBranches.Get(job,id,(byte)(0x10|branch));
        Check(Ints(item,"Max").SequenceEqual(new[]{40})&&Ints(item,"Cost").SequenceEqual(new[]{0})&&
            Ints(item,"Required").SequenceEqual(new[]{50})&&Ints(item,"Interval").SequenceEqual(new[]{5})&&
            Ints(item,"Tp").Length==0&&item.GetProperty("Active").GetBoolean()&&
            actual is {RequiredLevel:50,Interval:5,UsesTp:false,Active:true}&&actual.Costs.SequenceEqual(new[]{0}),
            "actual original fixed awakening skill metadata "+job+"/"+branch+"/"+id);
        int[] levels=[49,50,54,55,95,99,100];
        int[] ranks=[1,1,1,2,10,10,11],contract=[1,2,2,3,11,11,12];
        Check(levels.Select(l=>FixedSkillLevels.Rank(id,1,id,l,false)).SequenceEqual(ranks)&&
            levels.Select(l=>FixedSkillLevels.Rank(id,1,id,l,true)).SequenceEqual(contract)&&
            levels.All(l=>FixedSkillLevels.Rank(id,0,id,l,true)==0)&&
            FixedSkillLevels.Rank(id,7,0,100,true)==7&&
            FixedSkillLevels.Rank(id,7,id+10000,100,true)==7,
            "pure fixed display rank from already-known scalar only, unknown/no rank not invented "+job+"/"+branch+"/"+id);
    }
}
Check(FixedSkillLevels.Awakening(-1,0x11)==0&&FixedSkillLevels.Awakening(16,0x11)==0&&
    FixedSkillLevels.FirstAwakening[9].All(id=>id==0)&&FixedSkillLevels.FirstAwakening[10].All(id=>id==0),
    "independent careers and invalid job do not invent awakening IDs");
Check(new[]{0,1,25,50,100,101}.Select(l=>FixedSkillLevels.Rank(174,1,0,l,false))
        .SequenceEqual(new[]{1,1,25,50,100,100})&&
    FixedSkillLevels.Rank(174,0,0,100,true)==0&&FixedSkillLevels.Rank(174,1,0,100,true)==100,
    "original basic-attack scalar display follows clamped character level only");
Console.WriteLine($"Native fixed skill read: {checks} assertions passed; original definition and scalar display only.");
