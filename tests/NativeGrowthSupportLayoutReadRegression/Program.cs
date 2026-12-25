using FreshRoot;

// Original growth-support dungeon description only. No entry, admission,
// ticket payment, movement, combat, rewards or saved-state operations.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
(uint Dungeon,int Fame,int Daily,byte Maze,(uint Map,byte X,byte Y,uint[] Actors)[] Rooms)[] expected=[
    (400002101,5000,10,0,[(400006463,0,0,[]),(400006462,1,0,[109012179,109012179,109012179,109012171,109012171,109012171]),(400006461,2,0,[407004380])]),
    (400002102,5000,10,0,[(400006460,0,0,[]),(400006459,1,0,[109012700,109012700,109012700,109012700,109012700,109012700,109012700,109012700,109012700]),(400006458,2,0,[407004381])]),
    (400002102,5000,10,1,[(400006457,0,0,[]),(400006456,1,0,[109012700,109012700,109012700,109012700,109012700,109012700,109012700,109012700]),(400006455,2,0,[407004382])]),
    (400002103,9300,5,0,[(400006454,0,0,[]),(400006453,0,1,[109012017,109012018,109012019,109012017,109012017,109012018]),(400006452,0,2,[407004383])]),
    (400002104,10000,5,0,[(400006451,2,0,[]),(400006450,1,0,[109013005,109013005,109013005,109013005,109013005]),(400006449,0,0,[407004384])])
];
Check(GrowthDungeons.Rules.Count==4&&GrowthDungeons.Rules.Values.Sum(r=>r.Routes.Length)==5,
    "native growth-support four dungeon/five route definitions");
foreach(var e in expected)
{
    var rule=GrowthDungeons.Rules[e.Dungeon];
    var route=rule.Routes.Single(r=>r.Maze==e.Maze);
    Check(rule.Fame==e.Fame&&rule.DailyLimit==e.Daily&&route.Dungeon==e.Dungeon,
        "original fixed fame and daily limit metadata "+e.Dungeon+"/"+e.Maze);
    Check(route.Rooms.Length==3&&route.Start==route.Rooms[0]&&route.Middle==route.Rooms[1]&&route.Boss==route.Rooms[2],
        "original ordered entrance/middle/boss descriptors");
    ushort actor=402;
    for(int i=0;i<3;i++)
    {
        var r=route.Rooms[i];var exp=e.Rooms[i];
        Check(r.Map==exp.Map&&r.X==exp.X&&r.Y==exp.Y&&r.Monsters.SequenceEqual(exp.Actors)&&
            Packets.RoomMonsterCount(r.Map)==exp.Actors.Length,
            "exact original room coordinates and ordered actor catalogue "+r.Map);
        ushort first=actor;
        foreach(uint code in exp.Actors)
        {
            Check(Packets.TryGetRoomMonster(r.Map,actor,out uint actual,out byte level,out _)&&
                actual==code&&level==135,
                "actual static actor placement and monster level "+r.Map+"/"+actor);
            actor++;
        }
        if(i>0)
        {
            Check(!Packets.TryGetRoomMonster(r.Map,actor,out _,out _,out _)&&
                (first==402||!Packets.TryGetRoomMonster(r.Map,(ushort)(first-1),out _,out _,out _)),
                "no previous or later room actor in static catalogue "+r.Map);
        }
    }
    // Invoke only the pure description encoder on a local dummy byte array.
    // This is not a dungeon selection message.
    byte[] original=Enumerable.Range(0,24).Select(i=>(byte)(100+i)).ToArray();
    byte[] info=(byte[])original.Clone();
    route.ApplyInfo(info);
    Check(info[7]==e.Maze&&info[8]==e.Rooms[2].X&&info[9]==e.Rooms[2].Y&&
        info.AsSpan(0,7).SequenceEqual(original.AsSpan(0,7))&&
        info.AsSpan(10).SequenceEqual(original.AsSpan(10)),
        "original maze/boss-position encoder modifies only three description fields "+e.Dungeon+"/"+e.Maze);
}
Console.WriteLine($"Native growth-support layout read: {checks} assertions passed; static original metadata, no admission or combat.");
