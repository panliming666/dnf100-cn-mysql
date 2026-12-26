using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    private readonly FreeDuel _duels=new();
    private bool DuelChannel(GameSession s)=>LoginChannelType(s) is 13 or 8;
    private bool DuelLobby(GameSession s)=>DuelChannel(s)&&CurrentPlayer(s)&&s.Phase=="Town"&&s.Town==10&&s.Area==0;
    private async Task PublishDuelNoticesAsync(GameSession source,System.Collections.Generic.List<FreeDuel.Notice> notices)
    {
        foreach(var n in notices)
        {
            var targets=n.Targets??_online.Values.Where(p=>p.GamePort==source.GamePort&&DuelLobby(p)).ToArray();
            foreach(var p in targets.Where(p=>p.Stream!=null&&CurrentPlayer(p)))
                await SendToSessionAsync(p,n.Ack?(byte)1:(byte)0,n.Op,n.Body,"free-duel-"+n.Op);
        }
    }
    private async Task SendDuelEndpointsAsync(GameSession s)
    {
        var players=_duels.Members(s);if(players.Length<2)return;
        foreach(var p in players)
        {
            var rows=players.Where(x=>x!=p&&x.UdpEndpoint!=null&&x.Peer>0&&CurrentPlayer(x))
                .Select(x=>(checked((ushort)x.Selected!.Id),x.UdpEndpoint!,(uint)x.Peer,(byte)100)).ToArray();
            if(rows.Length>0)await SendToSessionAsync(p,0,11,PartyUdp.BuildPeers11(rows),"duel-routes11");
        }
    }
    private async Task LeaveFreeDuelAsync(GameSession s)
    {await PublishDuelNoticesAsync(s,_duels.Apply(s,0,[],Environment.TickCount64,true));s.DuelRoomActive=false;s.PracticeRoom=0;s.PracticeRequest=null;}
    private async Task<bool> TryFreeDuelAsync(Stream stream,GameSession s,ushort op,byte[] body)
    {
        bool inside=_duels.Find(s)!=null;
        if(op is 4 or 7 or 469){if(inside)await LeaveFreeDuelAsync(s);return false;}
        if(!DuelChannel(s)||!CurrentPlayer(s)||s.Phase!="Town"||s.Town!=10||s.Area is not (0 or 4))return false;
        if(op==1715){await PublishDuelNoticesAsync(s,_duels.Apply(s,op,body,Environment.TickCount64));return false;}
        if(await TryNativePracticeAsync(stream,s,op,body))return true;
        if(op is >=50 and <=59)
        {
            if(!DuelLobby(s)||LoginChannelType(s)!=13){await SendAsync(stream,s,1,op,Packets.Fail(19),"free-duel-lobby-required");return true;}
            if(op==53&&body is [1]&&_duels.Find(s) is {} pending&&pending.Seats[pending.Owner].Player==s&&
                pending.Players.Any(p=>!CurrentPlayer(p)||p.UdpEndpoint is not {PortWord:>0}||p.Peer<=0))
            {await SendAsync(stream,s,1,op,Packets.Fail(14),"duel-network-not-ready");return true;}
            var before=_duels.Members(s);
            await PublishDuelNoticesAsync(s,_duels.Apply(s,op,body,Environment.TickCount64));
            var after=_duels.Members(s);
            foreach(var p in before.Concat(after).Append(s).Distinct())p.DuelRoomActive=_duels.Find(p)!=null;
            if(op is 50 or 51 && !inside && _duels.Find(s)!=null)
            {
                foreach(var p in after.Where(p=>p!=s))
                {
                    await SendToSessionAsync(s,0,2,UserInfo637For(p,2),"duel-peer-appearance2");
                    await SendToSessionAsync(p,0,2,UserInfo637For(s,2),"duel-peer-appearance2");
                }
                await SendAsync(stream,s,0,23,Packets.UserArea((uint)s.Selected.Id,10,254,s.X,s.Y,s.Dir),"duel-room-area23");
            }
            foreach(var p in before.Append(s).Distinct().Where(p=>p.Stream!=null&&!p.DuelRoomActive))
                if(p!=s||inside)await RestoreDuelLobbyAsync(p.Stream!,p);
            if(op is 51 or 53)await SendDuelEndpointsAsync(s);
            return true;
        }
        if(inside&&op is 36 or 38 or 42 or 115 or 116)
        {await SendAsync(stream,s,1,op,Packets.Fail(19),"duel-room-other-admission");return true;}
        return false;
    }
    private async Task RestoreDuelLobbyAsync(Stream stream,GameSession s)
    {
        await SendAsync(stream,s,0,23,Packets.UserArea((uint)s.Selected!.Id,s.Town,s.Area,s.X,s.Y,s.Dir),"duel-return-area23");
        await SendAsync(stream,s,0,24,Packets.AreaUsersSelf(s.Town,s.Area,(uint)s.Selected.Id,s.X,s.Y,s.Dir),"duel-return-users24");
    }
    private async Task<bool> TryNativePracticeAsync(Stream stream,GameSession s,ushort op,byte[] body)
    {
        if(op==50 && body.Length>=10 && body[^2] is 1 or 3)
        {
            int length=BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(1));byte kind=body[^2],difficulty=body[^1];
            bool valid=body[0]==0&&length is >=0 and <=128&&length+10==body.Length&&
                body[5+length]==0&&body[6+length]==0&&body[7+length]==0&&
                (kind==1&&difficulty==0||kind==3&&difficulty is >=1 and <=3&&s.Area==4)&&
                s.Selected!.Level>=50&&s.PartyId==0&&_duels.Find(s)==null;
            if(!valid||s.PracticeRoom!=0&&!body.AsSpan().SequenceEqual(s.PracticeRequest))
            {await SendAsync(stream,s,1,op,Packets.Fail(19),"practice-create-rejected");return true;}
            s.PracticeRoom=s.PracticeRoom==0?(ushort)50000:s.PracticeRoom;s.PracticeMode=kind==1?(byte)6:(byte)10;
            s.PracticeRequest=(byte[])body.Clone();s.DuelRoomActive=true;
            var r=new FreeDuel.Room(s.PracticeRoom,s.GamePort,0,[],[],50036){Mode=s.PracticeMode};r.Seats[0].Player=s;r.Seats[0].Team=1;
            await SendAsync(stream,s,1,50,[1],"practice-create50");
            await SendAsync(stream,s,0,41,FreeDuel.List([r]),"practice-room41");return true;
        }
        if(s.PracticeRoom==0)return false;
        if(op==52&&body is [0,254])
        {
            var r=new FreeDuel.Room(s.PracticeRoom,s.GamePort,0,[],[],50036){Mode=s.PracticeMode};
            await SendAsync(stream,s,0,42,FreeDuel.Changed(r,1),"practice-wait42");
            await SendAsync(stream,s,0,43,FreeDuel.Pack(w=>{w.Write(r.Id);w.Write(r.Mode);w.Write((byte)1);w.Write((byte)0);w.Write((byte)255);w.Write(ushort.MaxValue);}),"practice-leave43");
            await SendAsync(stream,s,0,42,FreeDuel.Changed(r,0),"practice-removed42");
            s.PracticeRoom=0;s.PracticeRequest=null;s.DuelRoomActive=false;await RestoreDuelLobbyAsync(stream,s);return true;
        }
        // These local APC callbacks carry no authoritative award. Do not turn
        // a client-reported win into quest, rank, money or item progression.
        if(op==1279)return true;
        if(op is >=50 and <=59){await SendAsync(stream,s,1,op,Packets.Fail(19),"practice-exclusive-room");return true;}
        return false;
    }
    private byte[] CompletedForChannel(GameSession s,byte[] ordinary)
    {
        if(!DuelChannel(s)||!CurrentPlayer(s)||s.Town!=10||s.Area is not (0 or 4)||s.Selected==null)return ordinary;
        var active=CharStore.GetAcceptedQuests(s.Selected).ToHashSet();
        byte[] raw=Wire.ZlibDecompress(ordinary);
        foreach(int id in Enumerable.Range(2670,9))if(!active.Contains((uint)id))raw[4+id]=1;
        return Wire.ZlibCompress(raw);
    }
}
