using FreshRoot;

// Original card-mask and formula catalogue read only. No real equipment,
// profession, qualification, payment, application, random success or state.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
(int Recipe,int Learn,int Guaranteed,int[] Materials,int Cards,int Zero,ulong Hash)[] expected=[
    (10015129,1,1,[3227,5,3166,20],82,17,0x2c94986e8852dc66UL),
    (10015130,4,4,[3227,10,3167,10],96,13,0xca7fe95c87e3a35fUL),
    (10015131,7,7,[3227,20,3167,20],327,129,0xeb154ca2e8f56742UL),
    (10015132,9,10,[3227,30,3167,40,3262,10],573,173,0xacda1edbc85f6f51UL),
    (10015151,11,11,[3227,40,3167,60,3262,20],11,0,0x0d600db80efe970ebUL),
    (10159564,10,11,[3227,35,3167,50,3262,15],150,53,0xdd82967898b97e5dUL)
];
// Source-derived expected full per-recipe fingerprints of each ascending
// [itemID, slotMask], fixed little-endian u32. This checks all original rows.
ulong Hash(IEnumerable<KeyValuePair<long,EnchantCards.Card>> rows)
{
    ulong h=14695981039346656037UL;
    foreach(var entry in rows.OrderBy(r=>r.Key))
    foreach(uint field in new[]{checked((uint)entry.Key),checked((uint)entry.Value.Slots)})
    for(int shift=0;shift<32;shift+=8)
        h=unchecked((h^(byte)(field>>shift))*1099511628211UL);
    return h;
}
var cards=EnchantCards.Items;
var formulas=EnchantCards.Formulas;
Check(cards.Count==1239&&formulas.Count==6&&cards.Values.All(c=>formulas.ContainsKey(c.Recipe)),
    "all original 1239 monster-card definitions and six original formula references");
foreach(var e in expected)
{
    var f=formulas[e.Recipe];
    Check(f.Learn==e.Learn&&f.Guaranteed==e.Guaranteed&&f.Costs.SequenceEqual(e.Materials),
        "original recipe rank and material description "+e.Recipe);
    var group=cards.Where(c=>c.Value.Recipe==e.Recipe).ToArray();
    Check(group.Length==e.Cards&&group.Count(c=>c.Value.Slots==0)==e.Zero&&Hash(group)==e.Hash,
        "exact full original ID/mask metadata fingerprint, including material-only rows "+e.Recipe);
}
Check(cards.Values.Count(c=>c.Slots==0)==385&&cards.Values.All(c=>(c.Slots&~0xFFF800)==0),
    "385 material-only cards and no invented bits beyond original internal equipment slots 11 through 23");
long[] title=[3697,3698,3699,3700,3701,3755,3756,3757,3760,10008001,10008002,10008003,10008004,10008005,10159422];
Check(cards.Where(c=>(c.Value.Slots&(1<<17))!=0).Select(c=>c.Key).Order().SequenceEqual(title)&&
    title.All(id=>cards[id].Slots==(1<<17)),
    "exact 15 title-slot-only native card description IDs");
Check(cards.Values.Count(c=>(c.Slots&(1<<11))!=0)==271&&
    cards[3600]==new EnchantCards.Card(10015132,1<<11)&&
    cards[3631]==new EnchantCards.Card(10015129,0)&&
    cards[2683521]==new EnchantCards.Card(10015132,2146304),
    "exact weapon count, material-only and original multibit source examples");
Check(EnchantCards.Experience.SequenceEqual(new[]{
    (3,6),(3,6),(3,6),(6,9),(6,9),(6,9),(9,12),(9,12),(9,12),(12,15),(15,18)}),
    "original eleven static profession experience intervals");
Console.WriteLine($"Native enchant card catalog read: {checks} assertions passed; complete native static catalogue only, no application.");
