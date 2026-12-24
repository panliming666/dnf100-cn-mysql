using FreshRoot;

internal static class StoryElevatorRegressionData
{
    internal static void Run(Action<bool,string> check)
    {
        const uint quest=3352, room=76384, ordinaryRoom=16408, cyclops=56716;
        const ushort guard=423, finalActor=441;
        var route=SirocoQuestChain.ForQuest(quest);
        check(route is {Quest:3352,Dungeon:53,Maze:2,First:76380,Boss:76387},
            "original elevator story route is unchanged");
        var baseRoom=route!.Rooms.Single(r=>r.Id==76383);
        var layerRoom=route.Rooms.Single(r=>r.Id==room);
        check(!baseRoom.Layer && layerRoom.Layer && baseRoom.X==1 && baseRoom.Y==2 &&
            layerRoom.X==1 && layerRoom.Y==2 && SirocoQuestChain.NextLayer(route,baseRoom)==layerRoom,
            "elevator is a native story layer of its original tile");
        var originalActors=route.Rooms.SelectMany(r=>Packets.BaseRoomMonsters(r.Id))
            .Where(a=>a.Item1!=finalActor).Select(a=>(int)a.Item1).OrderBy(a=>a).ToArray();
        check(originalActors.SequenceEqual(Enumerable.Range(402,39)) &&
            originalActors.Max()+1==finalActor,
            "final actor identity can be allocated beyond all unique original route actors");
        check(SirocoQuestChain.Layouts.Value.Count(r=>r.Rooms.Any(m=>m.Id==room))==1,
            "elevator room belongs only to the targeted original layout");

        static (uint Placement,ushort Actor,uint Code,byte Level,byte Type,byte Special,byte Param,byte Friendly)[] Actors(uint map)
        {
            var body=Packets.StartMap(map,123u);
            if(body.Length<23 || body[13]!=1 || BitConverter.ToUInt32(body,14)!=map ||
                body.Length!=23+22*body[18])
                throw new InvalidOperationException("unexpected original N29 frame shape");
            var actors=new List<(uint,ushort,uint,byte,byte,byte,byte,byte)>();
            for(int i=0,at=19;i<body[18];i++,at+=22)
                actors.Add((BitConverter.ToUInt32(body,at+2),BitConverter.ToUInt16(body,at+6),
                    BitConverter.ToUInt32(body,at+8),body[at+12],body[at+13],body[at+15],body[at+16],body[at+21]));
            return actors.ToArray();
        }
        var normal=Actors(ordinaryRoom);
        check(normal.Length==1 && normal[0]==(0u,(ushort)402,cyclops,(byte)50,(byte)0,(byte)1,(byte)0,(byte)0),
            "ordinary elevator retains original Cyclops special flags and placement");
        var story=Actors(room);
        check(story.Contains((0u,guard,1u,(byte)50,(byte)0,(byte)0,(byte)255,(byte)0)),
            "original guard keeps its native placement and flags");
        check(story.Length==2 && story.Contains((0u,finalActor,cyclops,(byte)50,(byte)0,(byte)1,(byte)0,(byte)0)),
            "story N29 contains one final Cyclops special actor without inventing wave spawns");
        check(Packets.RoomMonsterCount(room)==2 && Packets.ClearedEnemyCount(room,new(){guard})==1 &&
            Packets.ClearedEnemyCount(room,new(){guard,finalActor})==2,
            "real enemy accounting retains guard and final actor");
    }
}
