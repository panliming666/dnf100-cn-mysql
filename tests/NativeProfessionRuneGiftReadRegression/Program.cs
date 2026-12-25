using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

// Read-only production catalog audit for original profession-restricted
// rune gifts. No draw, random choice, opening, issuance, equip, payment,
// database, actual account or game operation.
int checks=0;
void Check(bool valid,string label)
{
    if(!valid)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
CharRow Sample(int job,int grow=0,int level=95)
{
    var root=JsonNode.Parse(CharStore.NewState(job,level,0))!.AsObject();
    root["grow_type"]=grow;
    return new CharRow(1,"synthetic_original_rune_catalog",0,"职业礼包审",level,job,root.ToJsonString());
}
using var raw=typeof(RuneGifts).Assembly.GetManifestResourceStream("FreshRoot.rune-gifts.json.gz")!;
using var gz=new GZipStream(raw,CompressionMode.Decompress);
using var document=JsonDocument.Parse(gz);
var boxes=document.RootElement.GetProperty("Boxes");var pools=document.RootElement.GetProperty("Pools");
Check(boxes.EnumerateObject().Count()==1602&&pools.GetArrayLength()==1339,
    "actual original native fixed rune-gift catalog and pool counts");
int[] thiefCounts=[50,13,13,12,12],gunnerCounts=[44,11,12,9,12];
int[] gunnerBases=[925,1000,1075,1150,1225];
void VerifyRestricted(long box,int job,int groupCount,int expectedBase,int[] counts,int camp)
{
    var rule=RuneGifts.Box(box)!;
    Check(rule is {Delay:0,Own:false,Count:1}&&rule.Mask==(1<<job)&&rule.Groups.Count==groupCount&&rule.Pools.Length==0&&
        !RuneGifts.Daily(box),
        "actual original restricted gift metadata "+box);
    for(int candidate=0;candidate<16;candidate++)
        Check(rule.Allowed(Sample(candidate))==(candidate==job),
            "actual original gift profession filter "+box+" job "+candidate);
    // The original grouped key uses the base branch, not awakening stage.
    for(int branch=0;branch<=4;branch++)
    {
        var normal=Sample(job,branch);var awakened=Sample(job,branch|32);
        Check(RuneBook.Branch(normal)==branch&&RuneBook.Branch(awakened)==branch&&
            rule.Groups.TryGetValue(job*16+RuneBook.Branch(awakened),out int persisted)&&persisted==expectedBase+branch,
            "actual original base-branch group and no awakening-index drift "+box+"/"+branch);
        int[] entries=pools[expectedBase+branch].EnumerateArray().Select(v=>v.GetInt32()).ToArray();
        Check(entries.Length==2*counts[branch]&&entries[^1]==100*counts[branch]&&
            Enumerable.Range(0,counts[branch]).All(i=>entries[2*i+1]==100*(i+1))&&
            Enumerable.Range(0,counts[branch]).Select(i=>entries[2*i]).Distinct().Count()==counts[branch],
            "actual native original pool member count and cumulative weights "+box+"/"+branch);
        var typed=Enumerable.Range(0,counts[branch]).Select(i=>RuneBook.Find(entries[2*i])).ToArray();
        Check(typed.All(item=>item is {Family:0,Level:95}&&item.Job==job&&
             (branch==0?item.Grow is >=1 and <=4:item.Grow==branch)),
             "actual pool contains only its original profession and mapped branch "+box+"/"+branch);
        if(branch==0)
        {
            Check(typed.Select(item=>item!.Grow).Distinct().Order().SequenceEqual(new[]{1,2,3,4}),
                "original unassigned branch zero explicitly spans this profession's four pools");
        }
        else
        {
            Check(typed.All(item=>item!.Camp==camp&&item.Rarity==(job==6?1:2)&&item.Own(awakened)&&
                item.CanWear(awakened)&&!item.CanWear(Sample(job,branch,94))&&
                !item.Own(Sample(job==6?5:6,branch))),
                "actual branch-specific rune metadata, native profession and level read checks");
        }
        // Preserve the actual unusual entry in the source rather than
        // falsely normalize an original pool on the strength of its name.
        if(box==490707614&&branch==0)
            Check(typed.Where(item=>item!.Rarity!=1||item.Camp!=camp).Select(item=>item!.Item).SequenceEqual(new uint[]{10606070}),
                "source's one native mixed rarity/camp entry is reported, not replaced");
        else
            Check(typed.All(item=>item!.Camp==camp&&item.Rarity==(job==6?1:2)),
                "actual original pool native camp/rarity classification");
    }
}
for(int color=0;color<5;color++)
{
    VerifyRestricted(490707612+color,6,5,1274+5*color,thiefCounts,color+1);
    VerifyRestricted(490708231+color,5,75,gunnerBases[color],gunnerCounts,color+1);
}
var old=RuneGifts.Box(490705525)!;var later=RuneGifts.Box(490708187)!;
Check(old is {Mask:65535,Delay:0,Count:1}&&later is {Mask:65535,Delay:0,Count:1}&&
    old.Groups.Count==75&&later.Groups.Count==77&&!RuneGifts.Daily(490705525)&&RuneGifts.Daily(490708187),
    "actual ordinary all-profession gift and later daily grouped gift remain distinct");
Check(!old.Groups.ContainsKey(37)&&later.Groups[37]==1304&&
    !old.Groups.ContainsKey(181)&&later.Groups[181]==1300&&
    old.Groups[32]==835&&later.Groups[32]==1303,
    "original newer data has exact extra branch keys, no assumed fallback to branch zero");
foreach(int special in new[]{9,10})
{
    var row=Sample(special,0);
    Check(RuneBook.Branch(row)==0&&old.Allowed(row)&&later.Allowed(row)&&
        old.Groups.ContainsKey(special*16)&&later.Groups.ContainsKey(special*16),
        "actual native special profession branch-zero group exists "+special);
}
Console.WriteLine($"Native profession rune-gift reading: {checks} assertions passed; pure original grouped metadata and eligibility only, no draw or reward.");
