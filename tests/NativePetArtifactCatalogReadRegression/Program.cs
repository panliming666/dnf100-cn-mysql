using FreshRoot;

// Original artifact data verification only. No pet or role instance,
// eligibility evaluation, wearing, movement, packet, state or reward.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
// Fingerprints independently transcribed from PetArtifacts.Pvf.cs
// blob 348f90d1: ascending item ID; seven uint32 fields in fixed order
// (id, owner Lv, pet Lv, fame, XP rate, species1, species2), little-endian.
// The per-color source digest covers every original numeric field.
ulong Fingerprint(IEnumerable<KeyValuePair<uint,PetArtifacts.Rule>> table)
{
    ulong hash=14695981039346656037UL;
    foreach(var entry in table.OrderBy(k=>k.Key))
    {
        var r=entry.Value;
        uint[] fields=[entry.Key,(uint)r.OwnerLevel,(uint)r.PetLevel,(uint)r.Fame,
            (uint)r.ExperienceRate,(uint)r.First,(uint)r.Second];
        foreach(uint field in fields)
        for(int shift=0;shift<32;shift+=8)
            hash=unchecked((hash^(byte)(field>>shift))*1099511628211UL);
    }
    return hash;
}
var items=PetArtifacts.Items;
Check(items.Count==236,"all original 236 artifact templates");
foreach(var (color,count,hash) in new[]{
    (PetArtifacts.Color.Red,98,0x56918c4eed397805UL),
    (PetArtifacts.Color.Blue,78,0xdbbdc6c6021a82d8UL),
    (PetArtifacts.Color.Green,60,0x1c5338f608c71cdfUL)})
{
    var table=items.Where(x=>x.Value.Group==color).ToArray();
    Check(table.Length==count&&Fingerprint(table)==hash,
        "original full numeric metadata per color "+color);
}
var restricted=items.Where(x=>x.Value.First!=0||x.Value.Second!=0).OrderBy(x=>x.Key).ToArray();
Check(restricted.Length==13&&restricted.Take(12).Select(x=>x.Key)
        .SequenceEqual(Enumerable.Range(10006750,12).Select(x=>(uint)x))&&
    restricted.Take(12).All(x=>x.Value==new PetArtifacts.Rule(PetArtifacts.Color.Red,0,0,69,0,10027,10028))&&
    restricted[12].Key==10006789&&
    restricted[12].Value==new PetArtifacts.Rule(PetArtifacts.Color.Blue,0,0,21,0,10192,0),
    "13 exact species metadata restrictions and no inferred neighboring ones");
var experience=items.Where(x=>x.Value.ExperienceRate!=0).OrderBy(x=>x.Key).ToArray();
Check(experience.Select(x=>x.Key).SequenceEqual(new uint[]{63500,64000,64500})&&
    experience.All(x=>x.Value.ExperienceRate==10),
    "original three nonzero static artifact experience-rate descriptions");
foreach(var (item,kind) in new[]{(400990054u,10027),(400990055u,10028),(400990228u,10192)})
    Check(PetProgress.Definition(item) is {Egg:false,Start:1,Max:50} form&&form.Kind==kind,
        "exact original referenced pet species metadata "+item);
Check(items[2747155].Group==PetArtifacts.Color.Red&&items[2747156].Group==PetArtifacts.Color.Red&&
    items[2747170].Group==PetArtifacts.Color.Blue&&items[2747185].Group==PetArtifacts.Color.Green,
    "original replacement examples identify same red category and separate blue/green");
Check(Enumerable.Range(0,40).Where(PetArtifacts.Wire).SequenceEqual(new[]{27,28,29})&&
    Enumerable.Range(1000,40).Where(PetArtifacts.Worn).SequenceEqual(new[]{1027,1028,1029}),
    "original generic worn slot classes only; no color-to-slot assignment invented");
Check(Enumerable.Range(0,272).Where(PetInventory.IsArtifactSlot).SequenceEqual(Enumerable.Range(160,56)),
    "original independent pet artifact bag range 160 through 215");
Check(items.Keys.All(item=>GiftCatalog.IsCreatureArtifact(item)),
    "original known catalog templates consistently classified as creature artifacts");
Console.WriteLine($"Native pet artifact catalog read: {checks} assertions passed; all original static metadata, no equipping.");
