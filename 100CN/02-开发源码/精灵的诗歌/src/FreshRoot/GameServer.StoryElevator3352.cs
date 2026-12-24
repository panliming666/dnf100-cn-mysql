using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace FreshRoot;

internal static class StoryElevator3352
{
    internal const uint Quest=3352, Dungeon=53, Map=76384, FinalCode=56716;
    internal const ushort GuardActor=423, FinalActor=441;

    internal static bool LoadedRoute(GameSession s) =>
        s.SpecialRunKind==0 && s.SirocoChainQuest==Quest && s.DungeonId==Dungeon &&
        s.MapId==Map && s.ActiveDungeonRoute is {Quest:Quest,Dungeon:Dungeon,Maze:2} route &&
        SirocoQuestChain.CurrentRoom(route,s) is {Id:Map,X:1,Y:2,Layer:true} &&
        s.Phase=="Dungeon" && s.DungeonEnteredAt!=default &&
        s.AcceptedQuests.Contains(Quest) && !s.PlayerDead &&
        !s.SettlementStarted && !s.SettlementPublished;
}

public sealed partial class GameServer
{
    // The common C39 path has already rejected stale sessions, unloaded
    // rooms, duplicate reports and actors absent from the current room.
    // Only the two special story fixtures have this no-reward path.
    private async Task<bool> HandleStoryElevator3352RemovalAsync(Stream stream,GameSession s,uint actor,byte[] body)
    {
        if(s.DungeonId!=StoryElevator3352.Dungeon || s.MapId!=StoryElevator3352.Map ||
           actor is not (StoryElevator3352.GuardActor or StoryElevator3352.FinalActor))return false;
        if(!CurrentPlayer(s) || !StoryElevator3352.LoadedRoute(s) ||
           body.Length<38 || QuestObjects.IsObjectReport(body) ||
           !TryGetRoomMonsterFor(s,(ushort)actor,out uint code,out _,out byte special))return true;
        bool final=actor==StoryElevator3352.FinalActor;
        if(final ? code!=StoryElevator3352.FinalCode || special!=1 : code!=1 || special!=0)return true;

        s.KilledByMap.TryGetValue(s.MapId,out var dead);
        // The ordinary hidden guard is destroyed by the client's final
        // elevator action. Do not accept an early report or synthesize it.
        if(!final && dead?.Contains(StoryElevator3352.FinalActor)!=true)return true;
        if(dead==null)s.KilledByMap[s.MapId]=dead=new HashSet<uint>();
        if(!dead.Add(actor))return true; // common C39 replay already answered duplicates
        s.RoomKills.Add(actor);

        // Same N254 order as the ordinary elevator (16408), once for this
        // entry and only after the actual special final actor report.
        if(final)await SendAsync(stream,s,0,254,new byte[]{0,1},"story-elevator-clear254");
        await SendAsync(stream,s,0,38,Packets.GroundDeath((ushort)actor,0,[]),"story-elevator-remove38");
        return true;
    }
}
