using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

internal static class RaidRegressionFixture
{
    internal static CharRow Row(int id,params long[] tickets) =>
        new(id,"raid_audit_"+id,0,"审计"+id,100,0,
            JsonSerializer.Serialize(new {inventory=tickets.Select((item,index)=>new long[]{65+index,item,2}),fatigue=156}));

    internal static CharRow Edit(CharRow row,Action<JsonObject> edit)
    {
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        edit(root);
        return row with {StateJson=root.ToJsonString()};
    }

    internal static GameSession Session(RaidAdmission admission,bool sirocco,DateTimeOffset now)
    {
        var s=new GameSession {SpecialRunKind=sirocco?(byte)10:(byte)8,SpecialPartyMode=0};
        if(sirocco)s.Sirocco=new SiroccoRun((uint)admission.Members[0].Id,now){Admission=admission};
        else s.Ozma=new OzmaRun((uint)admission.Members[0].Id,now){Admission=admission};
        return s;
    }

    private static readonly MethodInfo Select=typeof(GameServer).GetMethod("RaidSelection",
        BindingFlags.Static|BindingFlags.NonPublic)!;

    internal static uint[] Selection(GameSession s,RaidAdmission admission,DateTimeOffset now) =>
        (uint[])Select.Invoke(null,[s,admission,now])!;

    internal static bool Failed(GameSession s)=>s.Sirocco?.Failed??s.Ozma!.Failed;
    internal static bool TimerShape(byte[] data,uint due,uint remaining) =>
        data.Length==13 && data[0]==0 && BitConverter.ToUInt32(data,1)==0 &&
        BitConverter.ToUInt32(data,5)==due && BitConverter.ToUInt32(data,9)==remaining;

    internal static void TimerContracts(DateTimeOffset now,Action<bool,string> check)
    {
        uint Due(DateTimeOffset t)=>(uint)t.ToUnixTimeSeconds();
        var ozma=new OzmaRun(101,now);
        var sirocco=new SiroccoRun(102,now);
        check(TimerShape(ozma.TimerPacket(now),Due(now.AddSeconds(1800)),1800) &&
              TimerShape(sirocco.TimerPacket(now),Due(now.AddSeconds(2400)),2400),
              "actual N583 timer body is 13 bytes with correct initial phase deadline and remaining seconds");
        check(TimerShape(ozma.TimerPacket(now.AddSeconds(1799)),Due(now.AddSeconds(1800)),1) &&
              TimerShape(sirocco.TimerPacket(now.AddSeconds(2399)),Due(now.AddSeconds(2400)),1),
              "native phase deadline remains stable and countdown decreases");
        check(TimerShape(ozma.TimerPacket(now.AddSeconds(1800)),Due(now.AddSeconds(1800)),0) && ozma.Failed &&
              TimerShape(sirocco.TimerPacket(now.AddSeconds(2400)),Due(now.AddSeconds(2400)),0) && sirocco.Failed,
              "exact phase expiry becomes failed and projects zero remaining time");
        check(ozma.TimerPacket(now.AddDays(1)).SequenceEqual(ozma.TimerPacket(now.AddDays(2))) &&
              sirocco.TimerPacket(now.AddDays(1)).SequenceEqual(sirocco.TimerPacket(now.AddDays(2))),
              "expired timer refresh does not restart either run");

        // Synthetic rest-state fixtures test only timer projection, not successful clears.
        var breakEnd=now.AddSeconds(300);
        var ozRest=new OzmaRun(103,now){InBreak=true,BreakEndsAt=breakEnd};
        var siRest=new SiroccoRun(104,now){InBreak=true,BreakEndsAt=breakEnd};
        check(TimerShape(ozRest.TimerPacket(now),Due(breakEnd),300) &&
              TimerShape(siRest.TimerPacket(now),Due(breakEnd),300),"rest phase uses its own deadline");
        check(TimerShape(ozRest.TimerPacket(breakEnd),Due(breakEnd.AddSeconds(1200)),1200) &&
              ozRest.Phase==2 && !ozRest.InBreak &&
              TimerShape(siRest.TimerPacket(breakEnd),Due(breakEnd.AddSeconds(2400)),2400) &&
              siRest.Phase==2 && !siRest.InBreak,"phase two timer uses each raid's original duration");
        ozRest.Finished=true;siRest.Finished=true;
        check(BitConverter.ToUInt32(ozRest.TimerPacket(breakEnd),9)==0 &&
              BitConverter.ToUInt32(siRest.TimerPacket(breakEnd),9)==0,
              "finished runs project zero without reopening");
    }
}
