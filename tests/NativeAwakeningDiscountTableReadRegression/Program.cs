using System.Reflection;
using System.Text.Json;
using FreshRoot;

// Native per-skill SP discount metadata only. Read the fixed reduction
// lookup, never Enabled, Cost, Reprice, learning, grants, or a role ledger.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
(int First,int Later,(int Job,int Skill)[] Ids)[] expected=[
    (15,15,[(0,89),(0,90),(0,91),(0,92),(0,296),(1,65),(1,66),(1,70),(1,72),(2,65),(2,66),(2,68),(2,69),(2,373),(3,73),(3,75),(3,84),(3,110),(3,342),(4,86),(4,87),(4,89),(4,122),(5,93),(5,94),(5,95),(5,99),(6,56),(6,58),(6,98),(6,117),(7,65),(7,114),(7,115),(7,116),(8,50),(8,51),(8,83),(8,107),(8,126),(9,256),(10,273),(11,42),(11,52),(11,72),(11,75),(11,290),(12,43),(12,87),(12,120),(12,143),(13,25),(13,55),(13,68),(13,102),(14,34),(14,50),(14,65),(14,83),(15,33),(15,49),(15,71),(15,93)]),
    (35,35,[(0,230),(0,233),(0,239),(0,244),(0,300),(1,23),(1,27),(1,53),(1,93),(2,117),(2,119),(2,126),(2,129),(2,377),(3,32),(3,71),(3,124),(3,126),(3,347),(4,240),(4,243),(4,247),(4,251),(5,235),(5,242),(5,246),(5,251),(6,67),(6,69),(6,118),(6,125),(7,223),(7,228),(7,235),(7,241),(8,53),(8,67),(8,134),(8,137),(8,141),(10,274),(11,103),(11,107),(11,111),(11,115),(11,294),(12,98),(12,102),(12,149),(12,153),(13,59),(13,65),(13,107),(13,111),(14,90),(14,94),(14,98),(14,102),(15,10),(15,37),(15,75),(15,97)]),
    (200,100,[(0,238),(0,242),(0,243),(0,245),(0,303),(1,26),(1,48),(1,59),(1,96),(2,116),(2,122),(2,125),(2,130),(2,381),(3,70),(3,96),(3,245),(3,350),(3,406),(4,238),(4,245),(4,249),(4,254),(5,165),(5,239),(5,245),(5,250),(6,68),(6,72),(6,121),(6,128),(7,226),(7,230),(7,238),(7,243),(8,57),(8,70),(8,136),(8,140),(8,144),(11,100),(11,104),(11,108),(11,112),(11,297),(12,101),(12,105),(12,152),(12,156),(13,62),(13,66),(13,110),(13,114),(14,93),(14,97),(14,101),(14,105),(15,17),(15,40),(15,78),(15,100)]),
    (150,100,[(9,255),(10,262)]),
    (5,5,[(9,257)])
];
var map=expected.SelectMany(g=>g.Ids.Select(id=>(Id:id,Value:(First:g.First,Later:g.Later))))
    .ToDictionary(x=>x.Id,x=>x.Value);
Check(expected.Select(g=>g.Ids.Length).SequenceEqual(new[]{63,62,61,2,1})&&map.Count==189,
    "original 189 per-skill discount metadata rows and five exact numeric groups");
var method=typeof(AwakeningSp).GetMethod("Reduction",BindingFlags.NonPublic|BindingFlags.Static)
    ??throw new InvalidOperationException("original static metadata lookup absent");
int Reduction(int job,int skill,int rank)=>(int)method.Invoke(null,new object[]{job,skill,rank})!;
using var input=typeof(SkillBranches).Assembly.GetManifestResourceStream(
    typeof(SkillBranches).Assembly.GetManifestResourceNames().Single(n=>n.EndsWith(".all-job-skills.json")||n=="all-job-skills.json"))!;
using var source=JsonDocument.Parse(input);
int[] jobCounts=[277,228,279,320,256,231,251,241,269,119,86,290,260,214,222,212];
int[] discountCounts=[15,12,15,15,12,12,12,12,15,3,3,15,12,12,12,12];
int all=0;
for(int job=0;job<16;job++)
{
    var skills=source.RootElement.GetProperty(job.ToString());
    var rows=skills.EnumerateObject().ToArray();
    all+=rows.Length;
    var expectedIds=map.Keys.Where(k=>k.Job==job).Select(k=>k.Skill).ToHashSet();
    Check(rows.Length==jobCounts[job]&&expectedIds.Count==discountCounts[job]&&
        expectedIds.All(id=>skills.TryGetProperty(id.ToString(),out _)),
        "original complete embedded skill catalogue and mapped metadata count "+job);
    var actual=rows.Select(s=>int.Parse(s.Name)).Where(id=>
        Reduction(job,id,1)!=0||Reduction(job,id,2)!=0||Reduction(job,id,6)!=0).ToHashSet();
    Check(actual.SetEquals(expectedIds),"only source-listed static discount metadata in job "+job);
    foreach(int id in expectedIds.Order())
    {
        var value=map[(job,id)];
        var row=skills.GetProperty(id.ToString());
        Check(Reduction(job,id,1)==value.First&&Reduction(job,id,2)==value.Later&&
            Reduction(job,id,6)==value.Later&&row.GetProperty("Tp").GetArrayLength()==0&&
            row.GetProperty("Cost").GetArrayLength()>0,
            "exact original fixed rank discount metadata, not a paid rank "+job+"/"+id);
    }
}
Check(all==3755,"complete original 3755 skill definitions scanned without selecting any role");
var destroyer=source.RootElement.GetProperty("2").GetProperty("125");
Check(destroyer.GetProperty("Cost").EnumerateArray().Select(v=>v.GetInt32()).SequenceEqual(new[]{200,100})&&
    destroyer.GetProperty("Required")[0].GetInt32()==85&&destroyer.GetProperty("Interval")[0].GetInt32()==5&&
    Reduction(2,125,1)==200&&Reduction(2,125,6)==100,
    "source-confirmed Destroyer skill125 numeric metadata only");
Check(Reduction(-1,125,1)==0&&Reduction(16,125,1)==0&&
    Reduction(2,174,1)==0&&Reduction(2,999999,1)==0,
    "unknown job/skill and ordinary basic attack carry no invented discount metadata");
Console.WriteLine($"Native awakening discount table read: {checks} assertions passed; original metadata only, no qualification or SP operations.");
