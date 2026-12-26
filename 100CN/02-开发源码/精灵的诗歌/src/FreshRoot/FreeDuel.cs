using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.Text;

namespace FreshRoot;

// Ephemeral PvP rooms have no party ID, quest progression or asset settlement.
// All transitions are serialized, including disconnect and relay membership reads.
internal sealed class FreeDuel
{
    internal sealed class Seat(int index)
    {
        internal readonly byte Index=(byte)index;
        internal GameSession? Player;
        internal byte Team=index<4?(byte)255:(byte)254;
        internal bool Ready,Alive,Reported;
        internal uint Kills;
    }
    internal sealed class Room(ushort id,int port,byte preset,byte[] title,byte[] password,ushort map)
    {
        internal readonly ushort Id=id;
        internal readonly int Port=port;
        internal readonly byte Preset=preset;
        internal readonly byte[] Title=title,Password=password;
        internal readonly Seat[] Seats=Enumerable.Range(0,8).Select(i=>new Seat(i)).ToArray();
        internal IEnumerable<Seat> Members=>Seats.Where(x=>x.Player!=null);
        internal GameSession[] Players=>Members.Select(x=>x.Player!).ToArray();
        internal ushort Map=map==ushort.MaxValue?(ushort)0:map;
        internal byte Owner,Mode=2,Winner=255;
        internal int Phase;
        internal long Deadline;
    }
    internal sealed record Notice(GameSession[]? Targets,ushort Op,byte[] Body,bool Ack=false);
    private readonly object gate=new();
    private readonly Dictionary<ushort,Room> rooms=[];
    private ushort serial=1000;
    internal Room? Find(GameSession s){lock(gate)return rooms.Values.FirstOrDefault(r=>r.Members.Any(x=>x.Player==s));}
    internal GameSession[] Members(GameSession s){lock(gate)return Find(s)?.Players??[];}
    internal int SourceSlot(GameSession s){lock(gate){var seat=Find(s)?.Members.FirstOrDefault(x=>x.Player==s);return seat==null?-1:seat.Index;}}
    internal bool MayRelay(GameSession a,GameSession b)
    {lock(gate)return a!=b&&Find(a) is {Phase:1} r&&r.Players.Contains(b)&&r.Port==a.GamePort&&r.Port==b.GamePort;}
    internal static bool ValidMap(ushort n)=>n<=7||n==ushort.MaxValue;
    internal static byte[] Pack(Action<BinaryWriter> action)
    {using var m=new MemoryStream();using(var w=new BinaryWriter(m,Encoding.UTF8,true))action(w);return m.ToArray();}
    private static void State(BinaryWriter w,Room r,byte? state=null)
    {w.Write(state??(r.Phase==0?(byte)1:(byte)2));w.Write(r.Owner);w.Write(r.Map);w.Write(r.Mode);}
    internal static byte[] List(IEnumerable<Room> source)=>Pack(w=>
    {
        var all=source.ToArray();w.Write((ushort)all.Length);
        foreach(var r in all){w.Write(r.Id);w.Write(r.Preset);if(r.Preset==0){w.Write(r.Title.Length);w.Write(r.Title);}State(w,r);
            foreach(var s in r.Seats){w.Write(s.Team);w.Write(s.Player?.Selected is {} row?checked((ushort)row.Id):ushort.MaxValue);}w.Write((byte)(r.Password.Length>0?1:0));w.Write(0u);}
    });
    internal static byte[] Changed(Room r,byte? state=null)=>Pack(w=>{w.Write(r.Id);State(w,r,state);w.Write(0u);});
    internal static byte[] Seats(Room r)=>Pack(w=>{w.Write(r.Id);w.Write(r.Mode);w.Write((byte)8);foreach(var s in r.Seats){w.Write(s.Index);w.Write(s.Team);w.Write(s.Player?.Selected is {} row?checked((ushort)row.Id):ushort.MaxValue);}});
    internal static byte[] Results(Room r)=>Pack(w=>
    {
        var all=r.Members.OrderByDescending(s=>s.Index==r.Winner).ThenByDescending(s=>r.Mode==2&&r.Winner!=255&&s.Team==r.Seats[r.Winner].Team).ThenByDescending(s=>s.Kills).ToArray();
        w.Write(r.Winner);w.Write(0u);w.Write((byte)0);w.Write(0u);w.Write((byte)all.Length);
        foreach(var s in all){w.Write(checked((ushort)s.Player!.Selected!.Id));w.Write(0u);w.Write((byte)0);w.Write(0u);w.Write(0u);w.Write(0u);w.Write(s.Kills);}
        w.Write((ushort)0);w.Write(ushort.MaxValue);w.Write(0u);w.Write((byte)(r.Winner==255?1:0));w.Write((byte)0);w.Write(0u);w.Write((byte)0);
    });
    private static byte[] Block(BinaryReader r,int limit)
    {int n=r.ReadInt32();if(n<0||n>limit||n>r.BaseStream.Length-r.BaseStream.Position)throw new InvalidDataException();return r.ReadBytes(n);}
    private static byte[] Password(BinaryReader r)=>r.ReadByte() switch {0=>[],1=>Block(r,8) is {Length:>0} b?b:throw new InvalidDataException(),_=>throw new InvalidDataException()};
    internal List<Notice> Apply(GameSession s,ushort op,byte[] body,long now,bool leave=false)
    {
        lock(gate)
        {
            var output=new List<Notice>();var room=Find(s);
            void Broadcast(ushort n,byte[] b)=>output.Add(new(null,n,b));
            void To(Room r,ushort n,byte[] b)=>output.Add(new(r.Players,n,b));
            void Ack(byte error=0){if(op is 50 or 51 or 53)output.Add(new([s],op,error==0?[1]:Packets.Fail(error),true));}
            void Reset(Room r){foreach(var x in r.Members){x.Ready=false;x.Reported=false;To(r,44,[x.Index,0]);}}
            void Advance(Room r)
            {
                foreach(var x in r.Members)x.Reported=false;
                if(r.Phase==1){r.Phase=2;r.Deadline=now+5000;To(r,49,[]);}
                else if(r.Phase==2){r.Phase=3;r.Deadline=now+10000;To(r,47,Results(r));}
                else if(r.Phase==3){r.Phase=0;Reset(r);Broadcast(42,Changed(r));}
            }
            void Winner(Room r)
            {
                var alive=r.Members.Where(x=>x.Alive).ToArray();
                if(alive.Length>1&&(r.Mode==1||alive.Select(x=>x.Team).Distinct().Count()>1))return;
                r.Winner=alive.FirstOrDefault()?.Index??255;Advance(r);
            }
            void Leave(Room r,GameSession player)
            {
                var seat=r.Members.Single(x=>x.Player==player);bool fighting=r.Phase==1;
                output.Add(new([player],42,Changed(r,1)));
                output.Add(new([player],43,Pack(w=>{w.Write(r.Id);w.Write(r.Mode);w.Write((byte)1);w.Write(seat.Index);w.Write((byte)255);w.Write(ushort.MaxValue);})));
                if(fighting&&seat.Alive)To(r,46,[seat.Index,255]);
                r.Seats[seat.Index]=new(seat.Index);
                if(r.Winner==seat.Index)r.Winner=255;
                if(!r.Members.Any()){rooms.Remove(r.Id);Broadcast(42,Changed(r,0));return;}
                if(r.Owner==seat.Index)r.Owner=r.Members.First().Index;
                Broadcast(43,Seats(r));Broadcast(42,Changed(r));
                if(fighting)Winner(r);else if(r.Phase==0)Reset(r);else if(r.Members.All(x=>x.Reported))Advance(r);
            }
            if(leave){if(room!=null)Leave(room,s);return output;}
            foreach(var r in rooms.Values.Where(r=>r.Port==s.GamePort&&r.Phase!=0&&now>=r.Deadline).ToArray())Advance(r);
            if(op==1715)return output;
            if(op is 4 or 7 or 469){if(room!=null)Leave(room,s);return output;}
            if(op==8){output.Add(new([s],41,List(rooms.Values.Where(r=>r.Port==s.GamePort))));return output;}
            try
            {
                using var m=new MemoryStream(body);using var reader=new BinaryReader(m);
                if(op==50)
                {
                    byte preset=reader.ReadByte();var title=preset==0?Block(reader,29):[];ushort map=reader.ReadUInt16();var password=Password(reader);
                    byte kind=reader.ReadByte(),difficulty=reader.ReadByte();
                    if(room!=null||s.PartyId!=0||preset>16||title.Contains((byte)0)||!ValidMap(map)||kind!=0||difficulty!=0||m.Position!=m.Length||rooms.Count>=128){Ack(19);return output;}
                    do{serial=serial>=1128?(ushort)1001:(ushort)(serial+1);}while(rooms.ContainsKey(serial));
                    room=new(serial,s.GamePort,preset,title,password,map);room.Seats[0].Player=s;room.Seats[0].Team=1;rooms.Add(serial,room);
                    Ack();Broadcast(41,List([room]));Broadcast(43,Seats(room));return output;
                }
                if(op==51)
                {
                    ushort id=reader.ReadUInt16();var password=Password(reader);
                    if(room!=null||s.PartyId!=0||m.Position!=m.Length||!rooms.TryGetValue(id,out var r)||r.Port!=s.GamePort||r.Phase!=0||!password.AsSpan().SequenceEqual(r.Password)||r.Seats.FirstOrDefault(x=>x.Team==255) is not {} empty){Ack(20);return output;}
                    if(s.Peer<=0||r.Members.Any(x=>x.Player!.Peer==s.Peer||x.Player.Account==s.Account)){Ack(19);return output;}
                    empty.Player=s;empty.Team=r.Mode==1?(byte)0:r.Members.Count(x=>x.Team==1)>r.Members.Count(x=>x.Team==2)?(byte)2:(byte)1;
                    output.Add(new([s],51,Pack(w=>{w.Write((byte)1);foreach(var x in r.Seats){w.Write((byte)(x.Ready?1:0));w.Write((byte)100);}}),true));
                    Broadcast(43,Seats(r));return output;
                }
                if(room==null){Ack(19);return output;}
                var own=room.Members.Single(x=>x.Player==s);bool owner=own.Index==room.Owner;
                switch(op)
                {
                    case 52 when body.Length==2:
                        if(body[0]==own.Index&&body[1]==254){Leave(room,s);Ack();break;}
                        if(room.Phase!=0||body[0]>=4)break;
                        var target=room.Seats[body[0]];
                        if(target==own&&room.Mode==2&&body[1] is 1 or 2){target.Team=body[1];Reset(room);}
                        else if(owner&&target!=own&&body[1] is 254 or 255)
                        {if(target.Player!=null){if(body[1]==254)Leave(room,target.Player);break;}target.Team=body[1];}
                        Broadcast(43,Seats(room));break;
                    case 54 when body.Length==1&&owner&&room.Phase==0&&body[0] is 1 or 2:
                        room.Mode=body[0];int team=0;foreach(var x in room.Members)x.Team=room.Mode==1?(byte)0:(byte)(1+team++%2);Reset(room);Broadcast(43,Seats(room));Broadcast(42,Changed(room));break;
                    case 59 when body.Length==2&&owner&&room.Phase==0&&ValidMap(BinaryPrimitives.ReadUInt16LittleEndian(body)):
                        ushort selected=BinaryPrimitives.ReadUInt16LittleEndian(body);room.Map=selected==ushort.MaxValue?(ushort)0:selected;Reset(room);Broadcast(42,Changed(room));break;
                    case 53 when body.Length==1&&body[0]<=1&&room.Phase==0:
                        if(!owner){own.Ready=body[0]==1;To(room,44,[own.Index,body[0]]);break;}
                        if(body[0]==0)break;
                        if(room.Members.Count()<2||room.Members.Any(x=>x!=own&&!x.Ready)||room.Mode==2&&room.Members.Count(x=>x.Team==1)!=room.Members.Count(x=>x.Team==2)){Ack(14);break;}
                        room.Phase=1;room.Deadline=now+300000;room.Winner=255;
                        own.Ready=true;To(room,44,[own.Index,1]);
                        foreach(var x in room.Members){x.Alive=true;x.Reported=false;x.Kills=0;}
                        To(room,45,[room.Map==0?(byte)Random.Shared.Next(1,8):(byte)room.Map,room.Mode]);Broadcast(42,Changed(room));break;
                    case 55 when body.Length is 12 or 26&&room.Phase==1&&own.Alive&&BinaryPrimitives.ReadUInt16LittleEndian(body)==s.Selected!.Id:
                        ushort killerId=BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(2));var killer=room.Members.FirstOrDefault(x=>x!=own&&x.Player!.Selected!.Id==killerId&&(room.Mode==1||x.Team!=own.Team));
                        if(killer==null&&killerId!=ushort.MaxValue)break;
                        own.Alive=false;if(killer!=null)killer.Kills++;To(room,46,[own.Index,killer?.Index??255]);Winner(room);break;
                    case 56 when body.Length==32&&room.Phase==1&&now>=room.Deadline:Advance(room);break;
                    case 58 when body.Length==78&&room.Phase==2:
                    case 57 when body.Length==0&&room.Phase==3:
                        own.Reported=true;if(room.Members.All(x=>x.Reported))Advance(room);break;
                    default:Ack(19);break;
                }
            }
            catch(Exception ex) when(ex is EndOfStreamException or InvalidDataException or OverflowException){Ack(19);}
            return output;
        }
    }
}
