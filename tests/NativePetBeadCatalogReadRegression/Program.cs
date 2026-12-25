using FreshRoot;

// Native pet-bead catalogue read only. No pet instance, equipment operation,
// eligibility evaluation, material consumption, reward, message or state.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
var rules=PetBeads.Rules.Value;
// Independent source fingerprints from pet-beads.json afd2d625, ascending
// bead ID; u32 fields [ID,Card,MinLevel,target count,ordered target IDs,
// material count,ordered item/count pairs]. Include original empty lists.
ulong Fingerprint(IEnumerable<KeyValuePair<long,PetBeads.Rule>> rows)
{
    ulong hash=14695981039346656037UL;
    foreach(var entry in rows.OrderBy(r=>r.Key))
    {
        var r=entry.Value;
        var fields=new uint[]{checked((uint)entry.Key),r.Card,checked((uint)r.MinimumLevel),checked((uint)r.Targets.Length)}
            .Concat(r.Targets.Select(x=>checked((uint)x)))
            .Append(checked((uint)r.Materials.Length))
            .Concat(r.Materials.SelectMany(m=>new[]{checked((uint)m.Item),checked((uint)m.Count)}));
        foreach(uint field in fields)
        for(int shift=0;shift<32;shift+=8)
            hash=unchecked((hash^(byte)(field>>shift))*1099511628211UL);
    }
    return hash;
}
Check(rules.Count==312&&rules.Values.Select(r=>r.Card).Distinct().Count()==113&&
    rules.Values.All(r=>r.Card>0&&r.MinimumLevel==1),
    "original all 312 pet-bead descriptions and 113 card IDs");
var unrestricted=rules.Where(r=>r.Value.Targets.Length==0).ToArray();
var restricted=rules.Where(r=>r.Value.Targets.Length>0).ToArray();
Check(unrestricted.Length==148&&Fingerprint(unrestricted)==0x960bc532bcd48dacUL,
    "original complete descriptions with no explicit target list");
Check(restricted.Length==164&&Fingerprint(restricted)==0x2da80f14d09f6246UL,
    "original complete descriptions with explicit targets and material order");
var targets=rules.Values.SelectMany(r=>r.Targets).ToArray();
Check(targets.Length==1608&&targets.Distinct().Count()==77&&
    rules.Values.All(r=>r.Targets.Length==r.Targets.Distinct().Count())&&
    targets.Distinct().All(id=>PetProgress.Definition(checked((uint)id)) is {Egg:false}),
    "all 77 referenced native pet templates exist and are non-egg forms in static pet catalogue");
(long Bead,uint Card,long Material,int Count,long[] Targets)[] extra=[
    (10315583,10315584,10315557,200,[100990481]),
    (490017259,490017260,490017252,150,[400990501]),
    (490019184,490019186,490017252,150,[400990548]),
    (490025635,490025636,490025620,10,[400990669]),
    (490710214,490710219,490710196,10,[400990633,400990634,400990635,400990636,400990637,400990638,400990639,400990640,400990641,400990642,400990643,400990644,400990645,400990646])
];
Check(rules.Where(p=>p.Value.Materials.Length>0).Select(p=>p.Key).Order()
        .SequenceEqual(extra.Select(e=>e.Bead).Order()),
    "exact original five additional-material definitions");
foreach(var e in extra)
    Check(rules[e.Bead].Card==e.Card&&rules[e.Bead].Targets.SequenceEqual(e.Targets)&&
        rules[e.Bead].Materials.SequenceEqual(new[]{new PetBeads.Cost(e.Material,e.Count)}),
        "original additional material and target description "+e.Bead);
Check(rules[10006118].Card==10006119&&rules[10006118].Targets.Length==0&&rules[10006118].Materials.Length==0&&
    !rules.ContainsKey(0)&&!rules.ContainsKey(10006119),
    "original empty target/material list and no promotion of a card ID to bead");
Console.WriteLine($"Native pet bead catalog read: {checks} assertions passed; complete original static descriptions only.");
