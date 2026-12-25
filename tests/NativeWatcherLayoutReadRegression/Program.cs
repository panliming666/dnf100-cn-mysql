using FreshRoot;

// Original watcher/end dungeon layout descriptions only. No dungeon entry,
// account, movement command, combat report, ticket payment or reward action.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
(uint Dungeon,byte Maze,int Weight,uint First,uint Boss,(uint Id,byte X,byte Y)[] Rooms)[] expected=[
    (100002511,0,303704,100003442,100003443,[(100003442,0,0),(100003443,1,0)]),
    (100002511,1,303704,100003442,100003444,[(100003442,0,0),(100003444,1,0)]),
    (100002511,2,303703,100003442,100003445,[(100003442,0,0),(100003445,1,0)]),
    (100002511,3,88889,100003449,100003452,[(100003449,0,0),(100003450,0,1),(100003451,0,2),(100003452,0,3)]),
    (100002512,0,5000,100003454,100003473,[(100003454,0,1),(100003464,1,0),(100003456,2,0),(100003457,3,0),(100003458,1,1),(100003459,2,1),(100003460,3,1),(100003461,1,2),(100003462,2,2),(100003472,3,2),(100003473,4,1)]),
    (100002512,1,5000,100003454,100003473,[(100003454,0,1),(100003455,1,0),(100003456,2,0),(100003466,3,0),(100003458,1,1),(100003459,2,1),(100003460,3,1),(100003470,1,2),(100003462,2,2),(100003463,3,2),(100003473,4,1)]),
    (100002512,2,5000,100003454,100003473,[(100003454,0,1),(100003455,1,0),(100003465,2,0),(100003457,3,0),(100003458,1,1),(100003459,2,1),(100003460,3,1),(100003461,1,2),(100003471,2,2),(100003463,3,2),(100003473,4,1)]),
    (100002512,3,5000,100003454,100003473,[(100003454,0,1),(100003455,1,0),(100003456,2,0),(100003457,3,0),(100003467,1,1),(100003459,2,1),(100003469,3,1),(100003461,1,2),(100003462,2,2),(100003463,3,2),(100003473,4,1)]),
    (100002512,4,5000,100003474,100003503,[(100003474,1,0),(100003494,0,1),(100003476,1,1),(100003487,2,1),(100003488,0,2),(100003489,1,2),(100003490,2,2),(100003491,0,3),(100003492,1,3),(100003502,2,3),(100003503,1,4)]),
    (100002512,5,5000,100003474,100003503,[(100003474,1,0),(100003475,0,1),(100003476,1,1),(100003496,2,1),(100003488,0,2),(100003489,1,2),(100003490,2,2),(100003500,0,3),(100003492,1,3),(100003493,2,3),(100003503,1,4)]),
    (100002512,6,5000,100003474,100003503,[(100003474,1,0),(100003475,0,1),(100003476,1,1),(100003487,2,1),(100003497,0,2),(100003489,1,2),(100003499,2,2),(100003491,0,3),(100003492,1,3),(100003493,2,3),(100003503,1,4)]),
    (100002512,7,5000,100003474,100003503,[(100003474,1,0),(100003475,0,1),(100003495,1,1),(100003487,2,1),(100003488,0,2),(100003489,1,2),(100003490,2,2),(100003491,0,3),(100003501,1,3),(100003493,2,3),(100003503,1,4)])
];
Check(CharStore.WatcherDungeon==100002511&&CharStore.EndDungeon==100002512&&
    WatcherDungeons.Handles(100002511)&&WatcherDungeons.Handles(100002512)&&
    !WatcherDungeons.Handles(100002510)&&!WatcherDungeons.Handles(100002513),
    "original two watcher/end dungeon identifiers");
var routes=WatcherDungeons.Routes;
Check(routes.Length==12&&routes.Select(r=>(r.Layout.Dungeon,r.Layout.Maze)).Distinct().Count()==12,
    "twelve original route records");
Check(routes.Where(r=>r.Layout.Dungeon==100002511).Sum(r=>r.Weight)==1000000&&
    routes.Where(r=>r.Layout.Dungeon==100002512).Sum(r=>r.Weight)==40000,
    "original static route-weight totals, not a random draw");
foreach(var e in expected)
{
    var route=routes.Single(r=>r.Layout.Dungeon==e.Dungeon&&r.Layout.Maze==e.Maze);
    var layout=route.Layout;
    Check(route.Weight==e.Weight&&layout.First==e.First&&layout.Boss==e.Boss&&
        layout.Quest==0&&layout.Target==0&&!layout.Secondary&&layout.Rooms.All(r=>!r.Layer)&&
        layout.Rooms.Select(r=>(r.Id,r.X,r.Y)).SequenceEqual(e.Rooms),
        "actual exact layout rooms/order and endpoints "+e.Dungeon+"/"+e.Maze);
    Check(layout.Rooms.Select(r=>r.Id).Distinct().Count()==layout.Rooms.Length&&
        layout.Rooms.Select(r=>(r.X,r.Y)).Distinct().Count()==layout.Rooms.Length&&
        layout.Rooms.All(r=>Packets.IsExtendedQuestMap(r.Id))&&Packets.RoomMonsterCount(e.First)==0,
        "actual complete map metadata and empty entrance "+e.Dungeon+"/"+e.Maze);
    // Pure geometry consistency only, not an actual movement validator.
    var connected=new HashSet<uint>{e.First};
    while(true)
    {
        var next=layout.Rooms.Where(r=>!connected.Contains(r.Id)&&layout.Rooms.Any(q=>
            connected.Contains(q.Id)&&Math.Abs(q.X-r.X)+Math.Abs(q.Y-r.Y)==1)).Select(r=>r.Id).ToArray();
        if(next.Length==0)break;
        connected.UnionWith(next);
    }
    Check(connected.Contains(e.Boss)&&connected.Count==layout.Rooms.Length,
        "all original cells connected orthogonally "+e.Dungeon+"/"+e.Maze);
}
(uint Map,ushort Guardian,uint Code,ushort Marker,uint MarkerCode,int Enemies)[] bosses=[
    (100003443,420,109013264,403,109013272,18),
    (100003444,420,109013264,419,109013272,18),
    (100003445,420,109013264,419,109013272,18),
    (100003452,403,109013263,402,109013272,1),
    (100003473,402,109013262,403,109013275,1),
    (100003503,402,109013262,403,109013275,1)
];
foreach(var b in bosses)
{
    Check(Packets.TryGetRoomMonster(b.Map,b.Guardian,out uint guardian,out byte level,out _)&&
        guardian==b.Code&&level==135&&!Packets.IsExtendedFriend(b.Map,b.Guardian)&&
        Packets.TryGetRoomMonster(b.Map,b.Marker,out uint marker,out byte markerLevel,out _)&&
        marker==b.MarkerCode&&markerLevel==135&&Packets.IsExtendedFriend(b.Map,b.Marker)&&
        Packets.RoomMonsterCount(b.Map)==b.Enemies,
        "actual static guardian versus non-enemy placement and enemy count "+b.Map);
}
Console.WriteLine($"Native watcher layout read: {checks} assertions passed; source description only, no dungeon entry or combat.");
