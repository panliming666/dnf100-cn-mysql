using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace FreshRoot;

internal static class StormCleanup
{
    // Dummy_Boss_Kill.act excludes these templates from its prerequisite scan.
    // Only the generated placement in a non-final room is a dummy: the same
    // template can be the real boss in another map in this very route.
    private static readonly HashSet<uint> Codes=[107000911,61150,61192,69037,109010780,70034,251,17,61143,61770,61750,61128];
    internal static bool Dummy(GameSession s,uint actor) => StormLane.Find(s.DungeonId) is {} route &&
        route.Rooms.Any(r=>r.Id==s.MapId) && route.Boss!=s.MapId &&
        Packets.BaseRoomMonsters(s.MapId).Any(m=>m.Item1==actor && m.Item4==3 && Codes.Contains(m.Item2));
    internal static bool Arrival(GameSession s,uint actor) => s.DungeonId is >=100000139 and <=100000150 &&
        s.MapId==100000218 && Packets.BaseRoomMonsters(s.MapId).Any(m=>m.Item1==actor && m.Item2 is 63035 or 63036 && m.Item4==0);
    internal static bool Loaded(GameSession s) => s.Phase=="Dungeon" && !s.PlayerDead &&
        !s.SettlementStarted && !s.SettlementPublished && s.PendingRoom==null && s.LoadedRooms.Values.Contains(s.MapId);
    internal static bool Report(byte[] body,ushort player,bool arrival)
    {
        if(body.Length<74 || body.Length!=74+14*body[30] || BinaryPrimitives.ReadUInt32LittleEndian(body)>ushort.MaxValue)return false;
        int rows=body[30],reason=body[68+14*rows];
        ushort owner=BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(4));
        if(owner==ushort.MaxValue && rows==0)return reason==0 || !arrival && reason==7;
        if(arrival || owner!=player || player is 0 or ushort.MaxValue || rows==0 || reason!=0)return false;
        uint actor=BinaryPrimitives.ReadUInt32LittleEndian(body);
        for(int i=0;i<rows;i++)
        {
            var row=body.AsSpan(31+14*i,14);
            ushort kind=BinaryPrimitives.ReadUInt16LittleEndian(row),id=BinaryPrimitives.ReadUInt16LittleEndian(row[2..]);
            bool self=i==0 && rows==2 && kind==0x0211 && id==actor;
            if(!self && (kind!=0x0111 || id!=player) || BinaryPrimitives.ReadUInt64LittleEndian(row[4..])==0 ||
                BinaryPrimitives.ReadUInt16LittleEndian(row[12..])==0)return false;
        }
        return true;
    }
    internal static bool Dependencies(GameSession s,uint actor) =>
        Packets.BaseRoomMonsters(s.MapId).Where(m=>m.Item1!=actor && !Packets.IsExtendedFriend(s.MapId,m.Item1))
            .All(m=>s.KilledByMap.TryGetValue(s.MapId,out var dead) && dead.Contains(m.Item1));
    internal static bool BossConfirmed(GameSession s,ushort actor) => Loaded(s) && StormLane.Find(s.DungeonId) is {} route &&
        route.Boss==s.MapId && Packets.BaseRoomMonsters(s.MapId).Any(m=>m.Item1==actor && m.Item4==3) &&
        GameServer.StoryRoomCleared(s,s.MapId);
}

public sealed partial class GameServer
{
    private sealed record StormPending(uint Dungeon,DateTimeOffset Entry,uint Map,uint Actor,byte[] Body);
    private readonly ConditionalWeakTable<GameSession,StormPending> _stormCleanup=new();
    private async Task<bool> HandleStormCleanupAsync(Stream stream,GameSession s,byte[] body)
    {
        if(body.Length<4 || !StormLane.Is(s.DungeonId))return false;
        uint actor=BinaryPrimitives.ReadUInt32LittleEndian(body);
        bool dummy=StormCleanup.Dummy(s,actor),arrival=StormCleanup.Arrival(s,actor);
        if(!dummy && !arrival)return false;
        if(!CurrentPlayer(s) || !StormCleanup.Loaded(s) || !StormCleanup.Report(body,(ushort)s.Selected.Id,arrival))return true;
        if(dummy && !StormCleanup.Dependencies(s,actor))
        {
            _stormCleanup.Remove(s);
            _stormCleanup.Add(s,new(s.DungeonId,s.DungeonEnteredAt,s.MapId,actor,(byte[])body.Clone()));
            return true;
        }
        await ConfirmStormCleanupAsync(stream,s,actor);
        return true;
    }
    private async Task ConfirmStormCleanupAsync(Stream stream,GameSession s,uint actor)
    {
        if(!s.KilledByMap.TryGetValue(s.MapId,out var dead))s.KilledByMap[s.MapId]=dead=[];
        dead.Add(actor);s.RoomKills.Add(actor);
        // Deliberately bypass experience, drops, item wear, quest and pass facts.
        await SendAsync(stream,s,0,38,Packets.GroundDeath((ushort)actor,0,[]),"storm-script-cleanup38");
    }
    private async Task FlushStormCleanupAsync(Stream stream,GameSession s)
    {
        if(!_stormCleanup.TryGetValue(s,out var pending))return;
        if(pending.Dungeon!=s.DungeonId || pending.Entry!=s.DungeonEnteredAt || pending.Map!=s.MapId)
        {_stormCleanup.Remove(s);return;}
        if(!CurrentPlayer(s) || !StormCleanup.Loaded(s) || !StormCleanup.Dependencies(s,pending.Actor))return;
        _stormCleanup.Remove(s);
        if(StormCleanup.Dummy(s,pending.Actor) && StormCleanup.Report(pending.Body,(ushort)s.Selected.Id,false))
            await ConfirmStormCleanupAsync(stream,s,pending.Actor);
    }
}
