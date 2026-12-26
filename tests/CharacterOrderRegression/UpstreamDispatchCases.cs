using System.Collections.Concurrent;
using System.Reflection;
using FreshRoot;

internal static class UpstreamDispatchCases
{
    internal static async Task Run(AppConfig cfg,CharStore store,FileLog log,string output,Action<bool,string> check)
    {
        var table=new ChannelTable(File.ReadAllText("tests/fixtures/channel_info.etc"));var game=new GameServer(cfg,store,log,table:table);
        var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(game)!;
        var dispatch=typeof(GameServer).GetMethod("DispatchAsync",BindingFlags.NonPublic|BindingFlags.Instance)!;
        GameSession Player(int n)
        {
            string suffix=Guid.NewGuid().ToString("N")[..6],account="duel_"+suffix;store.EnsureAccount(account);
            var row=store.CreateCharacter(account,"D"+suffix,0,0)!;row=store.SetLevel(account,row.Id,100)!;
            var s=new GameSession{Authed=true,Account=account,Peer=1000+n,Selected=row,Stream=new MemoryStream(),Phase="Town",Town=10,Area=0,GamePort=table.Endpoints.Single(e=>e.Def.Type==13).Port,UdpEndpoint=new(1,0x0100007F,0x0100007F,10000,1200)};
            online[row.Id]=s;return s;
        }
        var a=Player(1);var b=Player(2);
        async Task Send(GameSession s,ushort op,byte[] body)
        {((MemoryStream)s.Stream!).SetLength(0);await(Task)dispatch.Invoke(game,[s.Stream,s,"synthetic-duel",op,body])!;}
        List<(byte Class,ushort Op,byte[] Body)> Frames(GameSession s)
        {
            var m=(MemoryStream)s.Stream!;m.Position=0;var list=new List<(byte,ushort,byte[])>();
            while(m.Position<m.Length){byte[] f=Wire.ReadServerFrameAsync(m,CancellationToken.None).GetAwaiter().GetResult();list.Add((f[0],BitConverter.ToUInt16(f,1),f[16..]));}return list;
        }
        string stateA=a.Selected!.StateJson,stateB=b.Selected!.StateJson;
        await Send(a,50,[1,0,0,0,0,0]);
        var listed=Frames(a).Single(f=>f.Op==41).Body;ushort room=BitConverter.ToUInt16(listed,2);
        await Send(b,51,[..BitConverter.GetBytes(room),0]);
        check(Frames(b).Any(f=>f.Class==1&&f.Op==51&&f.Body.Length==17)&&a.DuelRoomActive&&b.DuelRoomActive,
            "actual dispatch registers both native duel seats and their exclusive scene state");
        await Send(b,53,[1]);await Send(a,53,[1]);
        check(Frames(a).Any(f=>f.Op==45)&&Frames(a).All(f=>f.Op!=26),"real start dispatch publishes battle entry without an ordinary party-host notification");
        await Send(a,52,[0,254]);
        check(!a.DuelRoomActive&&Frames(a).Any(f=>f.Op==24),"actual leave publishes the native lobby return instead of leaving a freed current-room pointer");
        await Send(b,52,[1,254]);
        a.Area=4;a.GamePort=table.Endpoints.Single(e=>e.Def.Type==8).Port;
        await Send(a,50,[0,0,0,0,0,0,0,0,3,1]);
        check(a.PracticeRoom!=0&&a.PracticeMode==10&&Frames(a).Any(f=>f.Op==41),"ranked AI entrance admits the native client-owned Arcade presentation");
        await Send(a,52,[0,254]);
        check(a.PracticeRoom==0&&!a.DuelRoomActive&&Frames(a).Count(f=>f.Op==42)==2,"AI leave resets waiting state before deleting its room and restores the lobby");
        check(store.FindCharacter(a.Selected.Id)!.StateJson==stateA&&store.FindCharacter(b.Selected.Id)!.StateJson==stateB,
            "duel and local AI presentation never fabricate persisted wins, quest credit, equipment or money");
        var completed=(byte[])typeof(GameServer).GetMethod("CompletedForChannel",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(game,[a,QuestCatalog.Completed(a.Selected)])!;
        check(Wire.ZlibDecompress(completed)[2670+4]==1&&!CharStore.GetCompletedQuests(store.FindCharacter(a.Selected.Id)!).Contains(2670u),
            "dedicated-channel AI prerequisites are a client projection and never a persisted completed quest");
        var views=store.ClientViews();store.SaveClientViews(views with{HideStory=false});
        check(store.StoryLevel(a.Selected)==0,"showing story digest restores the unviewed state rather than marking it read");
        await Send(a,1438,[]);
        check(new CharStore(cfg,log,output).ReadNativeOptions(a.Account!).Character(a.Selected.Id).StoryLevel==100,
            "a real story acknowledgement retains the authoritative level through a fresh MySQL store");
        store.SaveClientViews(store.ClientViews() with{HideStory=true});
        check(store.StoryLevel(a.Selected)==100,"default story suppression can be restored without altering quest state");
    }
}
