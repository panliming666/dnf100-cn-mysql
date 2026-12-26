using System.Buffers.Binary;
using FreshRoot;

internal static class UpstreamFollowupCases
{
    internal static byte[] Death(ushort actor,ushort player,int rows=2)
    {
        var body=new byte[74+14*rows];BinaryPrimitives.WriteUInt32LittleEndian(body,actor);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(4),player);body[30]=(byte)rows;
        for(int i=0;i<rows;i++)
        {
            var r=body.AsSpan(31+14*i,14);
            BinaryPrimitives.WriteUInt16LittleEndian(r,(ushort)(rows==2 && i==0?0x0211:0x0111));
            BinaryPrimitives.WriteUInt16LittleEndian(r[2..],rows==2 && i==0?actor:player);
            BinaryPrimitives.WriteUInt64LittleEndian(r[4..],12);BinaryPrimitives.WriteUInt16LittleEndian(r[12..],1);
        }
        return body;
    }
    internal static void Rules(Action<bool,string> check)
    {
        var weights=EmblemRecipesCN.CompoundWeights([50,38,12],[false,true,true],5);
        check(weights.Sum()==10000&&weights[0]==4500&&weights[1]+weights[2]==5500,"guild emblem bonus transfers five percentage points only from same-grade to existing upgraded outcomes");
        check(EmblemRecipesCN.CompoundWeights([21,79],[true,true],10).SequenceEqual(new[]{2100,7900}),"already certain emblem upgrades preserve their native outcome ratio");
        check(StormCleanup.Report(Death(621,17),17,false),"storm dummy accepts its native self-damage plus player-credit report");
        var wrong=Death(621,17);BinaryPrimitives.WriteUInt16LittleEndian(wrong.AsSpan(47),18);
        check(!StormCleanup.Report(wrong,17,false),"another player's credited report cannot clean this character's dummy");
        check(!StormCleanup.Report(Death(621,17)[..^1],17,false) && !StormCleanup.Report(Death(621,17),17,true),
            "truncated cleanup and player-attributed Prion arrival are rejected");
        var unowned=Death(621,ushort.MaxValue,0);
        check(StormCleanup.Report(unowned,17,false) && StormCleanup.Report(unowned,17,true),"bound native no-owner destruction needs no invented damage credit");
        var s=new GameSession{DungeonId=100000066,MapId=100000118,Phase="Dungeon"};
        var dummy=Packets.BaseRoomMonsters(s.MapId).Single(m=>StormCleanup.Dummy(s,m.Item1)).Item1;
        check(!StormCleanup.Loaded(s) && !StormCleanup.BossConfirmed(s,dummy),"a loading dummy cannot confirm a dungeon clear");
        s.LoadedRooms[(0,0)]=s.MapId;
        check(StormCleanup.Loaded(s) && !StormCleanup.BossConfirmed(s,dummy),"even a loaded dummy is distinct from the route's final boss");
        var route=StormLane.Find(s.DungeonId)!;s.MapId=route.Boss;
        check(Packets.BaseRoomMonsters(s.MapId).All(m=>!StormCleanup.Dummy(s,m.Item1)),"matching template numbers in the real boss room are never classified as dummy cleanup");
    }
}
