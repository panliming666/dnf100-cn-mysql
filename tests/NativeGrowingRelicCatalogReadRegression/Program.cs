using FreshRoot;

// Original 30-day growing relic gift descriptions only. Do not open or
// plan any gift, produce equipment, change a role, or exercise stateful paths.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
(int Forge,long[] Boxes)[] groups=[
    (0,[10314744,10314745,10314778,10314812,10314997,10315301,10315914,10316401,10317058,10318021,10318676,10319551,10319762,10320013,10321168,490014410,490014475,490016919,490017199,490017761,490018068,490018835,490019488,490020051,490020580,490020814,490021472,490021854,490022519,490022568,490023082,490023257,490024759,490025809,490706914,490709714]),
    (3,[10314743,10314811,10314996,10315300,10315913,10316400,10317057,10318020,10318675,10319550,10319761,10320012,10321167]),
    (5,[490014409,490014474,490017194,490018067,490018834,490019487,490020050,490020129,490020579,490020813,490021473,490021855,490022518,490022567,490023081,490023256,490024758,490025808,490706966,490706967,490706968,490706969,490709713])
];
long[] onlyFemaleFighter=[490706914,490706966,490706967,490706968,490706969];
(long Parent,long Child)[] links=[
    (10314744,10314743),
    (10314745,10314743),
    (10314778,10314743),
    (10314778,10314744),
    (10314778,10314745),
    (490706914,490706966),
    (490706914,490706967),
    (490706914,490706968),
    (490706914,490706969)
];
long[] equipment=[100050949,100060813,100070750,100080776,100090572,100100832,100110780,100120723,100130737,100140548,100150796,100160714,100170693,100180699,100190514,100200770,100210739,100220693,100230702,100240520,100250793,100260761,100270695,100280699,100290540,101000878,101011043,101020822,101030909,101040605,102000643,102010698,102020600,102030592,102040650,104000673,104010656,104020642,104030658,104040666,106000620,106010644,106020689,106030721,106040595,108000616,108010604,108020516,108030629,108040579,109000581,109010533,109030508,109040389,114000320,114010301,114020203,114030203,116000219,116010196,116020198,116030233,400300501,400310499,400320501,402000047,402020047,402030045,402040047];
var boxes=groups.SelectMany(g=>g.Boxes).ToHashSet();
Check(boxes.Count==72&&groups.Select(g=>g.Boxes.Length).SequenceEqual(new[]{36,13,23}),
    "original 72 distinct support gift sources in three forge metadata groups");
foreach(var group in groups)
foreach(long box in group.Boxes)
{
    Check(GrowingRelic.Box(box)&&GrowingRelic.Forge(box)==group.Forge,
        "original native gift source and forge description "+box);
    bool restricted=onlyFemaleFighter.Contains(box);
    Check(Enumerable.Range(0,16).All(job=>GrowingRelic.Allowed(box,job)==(!restricted||job==1)),
        "original 16-job classification, female-fighter restriction only on five exact sources "+box);
}
Check(onlyFemaleFighter.All(box=>boxes.Contains(box)),
    "all five restricted gift descriptions exist in native source");
foreach(long item in new long[]{0,10314742,490706915,490706965,490706970,490025810,777})
    Check(!GrowingRelic.Box(item)&&GrowingRelic.Forge(item)==-1,
        "unrelated source not classified as growing relic gift "+item);
foreach(long parent in links.Select(p=>p.Parent).Distinct())
foreach(long child in links.Select(p=>p.Child).Distinct())
    Check(GrowingRelic.Child(parent,child)==links.Contains((parent,child)),
        "exact original nested source classification "+parent+"/"+child);
Check(links.All(p=>boxes.Contains(p.Parent)&&boxes.Contains(p.Child))&&
    !GrowingRelic.Child(490706914,10314743)&&!GrowingRelic.Child(10314743,10314743),
    "nested descriptions stay inside original gift list and no self/unrelated links");
Check(equipment.Length==69&&equipment.Distinct().Count()==69,
    "original 69 distinct selectable-equipment IDs");
foreach(long item in equipment)
    Check(GrowingRelic.Equipment(item),"original static equipment selection membership "+item);
Check(boxes.All(item=>!GrowingRelic.Equipment(item))&&
    !GrowingRelic.Equipment(0)&&!GrowingRelic.Equipment(777)&&
    !GrowingRelic.Equipment(100050948)&&!GrowingRelic.Equipment(400300502),
    "unrelated gear or gift source does not acquire original selection membership");
Console.WriteLine($"Native growing relic catalog read: {checks} assertions passed; static original descriptions only, no gift operation.");
