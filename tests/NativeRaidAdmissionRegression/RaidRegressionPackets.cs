using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using FreshRoot;

internal static class RaidRegressionPackets
{
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    private sealed record Frame(byte Class,ushort Op,byte[] Body);
    private static List<Frame> Drain(MemoryStream memory)
    {
        memory.Position=0;
        var frames=new List<Frame>();
        while(memory.Position<memory.Length)
        {
            var frame=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
            frames.Add(new(frame[0],BitConverter.ToUInt16(frame,1),frame[16..]));
        }
        return frames;
    }

    internal static void Run(Action<bool,string> check)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // Synthetic channel directory, using the real channel parser and the
        // original normal Ozma/Sirocco channel group/type only; no listener.
        var table=new ChannelTable(ChannelTable.DefaultScript()+"""
        
        [server]
        109
        1 `奥兹玛` 76 `[ozma]` 0 0 0 0 0 0 0 0 0 0 0 `Lv.100~100`
        [/server]
        [server]
        113
        1 `希洛克` 67 `[siroco]` 0 0 0 0 0 0 0 0 0 0 0 `Lv.100~100`
        [/server]
        """);
        string directory=Path.Combine(Path.GetTempPath(),"cn100-raid-regression-"+Guid.NewGuid().ToString("N"));
        var game=new GameServer(new AppConfig(),null!,new FileLog(directory),table:table);
        var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",Flags)!.GetValue(game)!;
        var parties=(PartyHub)typeof(GameServer).GetField("_parties",Flags)!.GetValue(game)!;
        var anton=typeof(GameServer).GetMethod("HandleAntonOpAsync",Flags)!;
        var choose=typeof(GameServer).GetMethod("HandleRaidSelectionAsync",Flags)!;
        var validate=typeof(GameServer).GetMethod("ValidateSpecialSelectionAsync",Flags)!;
        foreach(bool sirocco in new[]{false,true})
        {
            string name=sirocco?"Sirocco":"Ozma";
            uint group=sirocco?113u:109u;
            int type=sirocco?67:76;
            var endpoint=table.Endpoints.Single(e=>e.Def.Group==group && e.Def.Type==type);
            var row=RaidRegressionFixture.Row(sirocco?202:201,sirocco?10316036L:490021188L);
            using var memory=new MemoryStream();
            var s=new GameSession { Authed=true,Account=row.AccountId,Selected=row,Stream=memory,
                Phase="Town",Town=sirocco?83u:98u,Area=0,GamePort=endpoint.Port};
            online[row.Id]=s;
            List<Frame> Send(ushort op,byte[] body)
            {
                memory.SetLength(0);memory.Position=0;
                ((Task)anton.Invoke(game,[memory,s,op,body])!).GetAwaiter().GetResult();
                return Drain(memory);
            }
            bool Reply(List<Frame> data,ushort op,byte expected) =>
                data.Count(f=>f.Class==1 && f.Op==op)==1 &&
                data.Single(f=>f.Class==1 && f.Op==op).Body[0]==expected;
            int Index(List<Frame> data,ushort op)=>data.FindIndex(f=>f.Class==0 && f.Op==op);
            var recruitment=Send(656,new byte[5]); // captured U8 + U32 empty title; no guessed mode
            check(Reply(recruitment,656,1) && s.Anton is {State:AntonState.Recruiting} &&
                Index(recruitment,578)>=0 && Index(recruitment,574)>=0 &&
                Index(recruitment,583)==-1,name+" real C656 recruitment has no started raid timer");
            var malformed=Send(658,[1]);
            check(Reply(malformed,658,0) && s.Anton!.State==AntonState.Recruiting &&
                s.SpecialRunKind==0 && s.Selected==row,
                name+" malformed C658 rejected before any paid admission");
            var before=Send(660,BitConverter.GetBytes(s.Anton!.Id));
            check(Reply(before,660,1) && Index(before,583)==-1,
                name+" C660 recruiting rejoin does not present a started timer");

            // The C658 success path needs real MySQL for account song counts.
            // Construct explicitly synthetic *unpaid* run state for bounded
            // C15/C16 reject/C660 contracts; this is not a C658 success test.
            var admission=RaidAdmission.Prepare([row],sirocco,DateTimeOffset.UtcNow)!;
            var active=RaidRegressionFixture.Session(admission,sirocco,DateTimeOffset.UtcNow);
            s.SpecialRunKind=active.SpecialRunKind;s.Ozma=active.Ozma;s.Sirocco=active.Sirocco;
            s.PartyId=parties.Join(0,row.AccountId,(uint)row.Id).PartyId;
            s.SpecialRunPartyId=s.PartyId;s.SpecialRunMembers=s.SpecialRunInitialMembers=1;
            s.Anton!.State=AntonState.Fighting;
            memory.SetLength(0);memory.Position=0;
            bool selected=((Task<bool>)choose.Invoke(game,[memory,s])!).GetAwaiter().GetResult();
            var choices=Drain(memory);
            uint[] expected=RaidRegressionFixture.Selection(s,admission,DateTimeOffset.UtcNow);
            var listing=choices.Single(f=>f.Class==0 && f.Op==5).Body;
            uint[] actual=Enumerable.Range(0,BitConverter.ToUInt16(listing,0))
                .Select(i=>BitConverter.ToUInt32(listing,2+5*i)).ToArray();
            check(selected && Reply(choices,15,1) && Index(choices,27)>Index(choices,5) &&
                listing.Length==2+5*actual.Length && actual.SequenceEqual(expected) && expected.Length>0 &&
                Enumerable.Range(0,actual.Length).All(i=>listing[6+5*i]==1),
                name+" real C15 projects the selected native admission's map list before N27");

            var wrong=new byte[5];BitConverter.GetBytes(sirocco?100000592u:100000231u).CopyTo(wrong,0);
            memory.SetLength(0);memory.Position=0;
            bool allowed=((Task<bool>)validate.Invoke(game,[memory,s,wrong])!).GetAwaiter().GetResult();
            check(!allowed && Reply(Drain(memory),16,0) && admission.Paid==0 && s.Selected==row,
                name+" actual C16 pre-payment guard rejects other raid map without store access");

            uint raidId=s.Anton.Id;
            var invalid=Send(660,BitConverter.GetBytes(raidId^1u));
            check(Reply(invalid,660,0) && Index(invalid,583)==-1 &&
                s.Anton.Id==raidId && admission.Paid==0 && s.Selected==row,
                name+" wrong raid identity C660 cannot expose timer or alter unpaid state");
            var rejoin=Send(660,BitConverter.GetBytes(raidId));
            int state=Index(rejoin,574),timer=Index(rejoin,583);
            var clock=rejoin.Single(f=>f.Class==0 && f.Op==583).Body;
            uint remaining=BitConverter.ToUInt32(clock,9);
            var expires=sirocco?s.Sirocco!.ExpiresAt:s.Ozma!.ExpiresAt;
            check(Reply(rejoin,660,1) && Index(rejoin,578)>=0 && state>Index(rejoin,578) && timer>state &&
                remaining>0 && remaining<=(sirocco?2400u:1800u) &&
                RaidRegressionFixture.TimerShape(clock,(uint)expires.ToUnixTimeSeconds(),remaining),
                name+" actual modern C660 publishes state then the live-run timer, with real deadline");
            var repeat=Send(660,BitConverter.GetBytes(raidId));
            var repeated=repeat.Single(f=>f.Class==0 && f.Op==583).Body;
            check(Reply(repeat,660,1) && BitConverter.ToUInt32(repeated,5)==BitConverter.ToUInt32(clock,5) &&
                BitConverter.ToUInt32(repeated,9)<=remaining && admission.Paid==0 && s.Selected==row,
                name+" C660 repeat preserves timer deadline, original inventory, and unpaid admission");
            online.TryRemove(row.Id,out _);
        }
        // PrepareEntryData runs asynchronously. The unique temporary logs are
        // left for local diagnosis rather than racing its startup writes.
    }
}
