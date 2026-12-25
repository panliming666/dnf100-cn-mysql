using System.Reflection;
using FreshRoot;

// Original static map/material-source descriptor only. No death report,
// battle, admission, RNG, drop, ticket/payment, reward or saved state.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
(uint Dungeon,uint Map,uint Code,uint Quest)[] expected=[
    (93,95177,61267,0),
    (70,95191,63024,0),
    (7152,311217,63024,0),
    (71,95206,63031,0),
    (7152,311224,63031,0),
    (72,95220,61277,0),
    (7152,311231,61277,0),
    (73,95234,61615,0),
    (74,91937,61742,3649),
    (74,95248,61742,0),
    (7152,311238,61742,0),
    (75,23391,61614,0),
    (7152,311252,61614,0),
    (76,95260,62112,0),
    (7152,311259,62112,0),
    (77,15269,62105,0),
    (77,15313,62105,0),
    (101,42111,63045,0),
    (7153,311268,63045,0),
    (102,42165,61632,0),
    (103,42060,64020,0),
    (7153,311282,64020,0),
    (104,42009,61295,0),
    (104,400302,61295,0),
    (190,38136,69711,0),
    (7154,311298,69711,0),
    (191,38154,69709,0),
    (7154,311305,69709,0),
    (192,38167,70034,0),
    (7154,311312,70034,0),
    (194,38200,70307,0),
    (193,38183,70300,0),
    (7154,311326,70300,0),
    (195,38214,69717,0)
];
var method=typeof(DungeonRewards).GetMethod("StoryInvitationSource",BindingFlags.Static|BindingFlags.NonPublic)
    ??throw new InvalidOperationException("original source metadata predicate missing");
bool Source(uint d,uint q,uint map,uint code)=>(bool)method.Invoke(null,new object[]{d,q,map,code})!;
Check(expected.Length==34&&expected.Select(r=>(r.Dungeon,r.Map,r.Code)).Distinct().Count()==34&&
    expected.Select(r=>r.Dungeon).Distinct().Count()==22&&expected.Count(r=>r.Quest!=0)==1,
    "original 34 map/material-source tuples including three loop dungeons");
foreach(var e in expected)
{
    Check(Source(e.Dungeon,e.Quest,e.Map,e.Code),
        "exact original static source association "+e.Dungeon+"/"+e.Map+"/"+e.Code);
    Check(e.Quest==0?
            Source(e.Dungeon,3649,e.Map,e.Code)&&Source(e.Dungeon,12345,e.Map,e.Code):
            !Source(e.Dungeon,0,e.Map,e.Code)&&!Source(e.Dungeon,e.Quest-1,e.Map,e.Code)&&
            !Source(e.Dungeon,e.Quest+1,e.Map,e.Code),
        "native source description's quest specificity "+e.Dungeon+"/"+e.Map);
    Check(!Source(e.Dungeon+10000000,e.Quest,e.Map,e.Code)&&
        !Source(e.Dungeon,e.Quest,e.Map+1,e.Code)&&
        !Source(e.Dungeon,e.Quest,e.Map,e.Code+1),
        "same source monster on unrelated dungeon/map or unknown code is not classified "+e.Dungeon+"/"+e.Map);
}
// Exact four records independently visible in the authorized embedded
// extended-quest-rooms.json overlay. Other static source rows are not
// declared runtime actor-verified by this test.
(uint Map,ushort Actor,uint Code)[] loopActors=[
    (311298,454,69711),(311305,451,69709),(311312,453,70034),(311326,457,70300)
];
foreach(var (map,actor,code) in loopActors)
    Check(Packets.IsExtendedQuestMap(map)&&
        Packets.TryGetRoomMonster(map,actor,out uint actual,out byte level,out byte passive)&&
        actual==code&&level==87&&passive==0&&!Packets.IsExtendedFriend(map,actor)&&
        Source(7154,0,map,code),
        "existing original overlay actor metadata matches same source map "+map);
Console.WriteLine($"Native story invitation source read: {checks} assertions passed; 34 static source associations, four independently verified placements, no reward execution.");
