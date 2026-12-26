using System.Buffers.Binary;
using FreshRoot;

internal static class FreeDuelCases
{
    internal static void Rules(Action<bool,string> check)
    {
        GameSession Player(int id,int port=20200)=>new(){Peer=100+id,Account="duel"+id,GamePort=port,
            Selected=new(id,"duel"+id,0,"Role"+id,100,0,"{}"),Phase="Town",Town=10,Area=0};
        var a=Player(11);var b=Player(12);var c=Player(13,20201);var world=new FreeDuel();
        byte[] create=[1,0,0,0,0,0];
        var notices=world.Apply(a,50,create,1000);var room=world.Find(a)!;
        check(room!=null&&notices.Any(n=>n.Ack&&n.Body is [1])&&FreeDuel.List([room!]).Length==39,
            "native free-room creation keeps the eight-seat directory layout and own acknowledgement");
        ushort id=room!.Id;byte[] join=[..BitConverter.GetBytes(id),0];
        check(world.Apply(c,51,join,1001).Any(n=>n.Ack&&n.Body[0]==0)&&world.Find(c)==null,
            "a different game channel cannot join an existing duel room");
        check(world.Apply(b,51,join,1002).Any(n=>n.Op==51&&n.Body.Length==17)&&world.Members(a).Length==2,
            "same-channel joining publishes a complete sixteen-byte readiness snapshot");
        check(world.Apply(a,53,[1],1003).Any(n=>n.Ack&&n.Body[0]==0)&&room.Phase==0,
            "the room owner cannot start against an unready member");
        world.Apply(b,53,[1],1004);notices=world.Apply(a,53,[1],1005);
        check(room.Phase==1&&notices.Any(n=>n.Op==45)&&world.MayRelay(a,b)&&!world.MayRelay(a,c),
            "balanced ready fighters enter their own battle and only that battle admits relay peers");
        byte[] death=new byte[12];BinaryPrimitives.WriteUInt16LittleEndian(death,11);BinaryPrimitives.WriteUInt16LittleEndian(death.AsSpan(2),12);
        world.Apply(b,55,death,1006);
        check(room.Phase==1&&room.Seats[0].Alive,"a player cannot report another participant's death");
        world.Apply(a,55,death,1007);world.Apply(a,55,death,1008);
        check(room.Phase==2&&room.Seats[1].Kills==1&&!world.MayRelay(a,b),"repeated death reports produce one kill and close battle relay immediately");
        world.Apply(a,58,new byte[78],1009);notices=world.Apply(b,58,new byte[78],1010);
        check(room.Phase==3&&notices.Any(n=>n.Op==47)&&notices.All(n=>n.Op is not (26 or 53 or 14)),
            "duel result reports publish a native result without ordinary leadership or asset rewards");
        world.Apply(a,57,[],1011);world.Apply(b,57,[],1012);
        check(room.Phase==0&&room.Members.All(s=>!s.Ready),"both result acknowledgements return the room to unready waiting state");
        world.Apply(a,0,[],1013,true);
        check(world.Find(a)==null&&world.Find(b)==room&&room.Owner==1,"disconnect transfers only the duel owner and releases the departed player's seat");
        world.Apply(b,0,[],1014,true);
        check(world.Find(b)==null&&world.Apply(b,8,[],1015).Single().Body is [0,0],"the last disconnect removes its room from the next native list");
        foreach(byte[] bad in new[]{Array.Empty<byte>(),new byte[3],new byte[]{0,255,255,255,127}})
            check(world.Apply(a,50,bad,1020).Any(n=>n.Ack&&n.Body[0]==0)&&world.Find(a)==null,"incomplete or oversized native room fields leave no allocated room");
        world.Apply(a,50,create,2000);room=world.Find(a)!;world.Apply(b,51,[..BitConverter.GetBytes(room.Id),0],2001);
        world.Apply(b,53,[1],2002);world.Apply(a,53,[1],2003);world.Apply(a,56,new byte[32],2004);
        check(room.Phase==1,"an early timeout request cannot force an immediate result");
        world.Apply(a,1715,[],302004);world.Apply(b,1715,[],307005);world.Apply(a,1715,[],317006);
        check(room.Phase==0,"heartbeat deadlines recover absent battle reports and a forgotten result page");
        var table=new ChannelTable(File.ReadAllText("tests/fixtures/channel_info.etc"));
        check(table.Endpoints.Count(e=>e.Def.Type==13)==1&&table.Endpoints.Count(e=>e.Def.Type==8)==1&&
            table.Endpoints.Where(e=>e.Def.Type is 13 or 8).All(e=>e.Port>table.Endpoints.Where(e=>e.Def.Type is not (13 or 8)).Max(e=>e.Port)),
            "duel endpoints append after existing native ports instead of moving previous bindings");
    }
}
