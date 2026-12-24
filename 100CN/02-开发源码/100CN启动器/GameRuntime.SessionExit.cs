using System.Diagnostics;
using System.ComponentModel;

internal readonly record struct SessionProcess(int Id,DateTime Started)
{
    internal static SessionProcess Of(Process p)=>new(p.Id,p.StartTime.ToUniversalTime());
    internal bool MatchesProcess(Process current,string file)=>
        !current.HasExited&&this==Of(current)&&string.Equals(current.MainModule?.FileName,file,StringComparison.OrdinalIgnoreCase);
}

internal sealed partial class GameRuntime
{
    private SessionProcess? managedClient,managedService;
    private string ClientImage=>Path.Combine(client,"DNF.exe");
    private void TrackLaunch(LaunchReport? report,DateTime start)
    {
        if(report?.ReadAttempt().Started is not int id)return;
        try
        {
            using var p=Process.GetProcessById(id);
            var token=SessionProcess.Of(p);
            if(token.Started>=start&&token.MatchesProcess(p,ClientImage))
            {
                managedClient=token;
                watchingClient=true; idleSince=null;
            }
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or Win32Exception)
        { Log("未认领已退出或无法核实的游戏进程。"); }
    }

    internal Task EndSessionAsync(Action<string> report)
    {
        bool Owns(int id)
        {
            if(managedService is not {} token||token.Id!=id)return false;
            using var current=Process.GetProcessById(id);
            return token.MatchesProcess(current,service);
        }
        async Task<bool> CloseGame()
        {
            if(managedClient is not {} token)return true;
            Process p;
            try{p=Process.GetProcessById(token.Id);}catch(ArgumentException){managedClient=null;return true;}
            using(p)
            {
                if(!p.HasExited&&token.MatchesProcess(p,ClientImage))
                {
                    report("正在请求游戏正常退出，请确认游戏内提示");
                    _=p.Handle;
                    if(!p.CloseMainWindow()&&!p.HasExited)return false;
                    using var wait=new CancellationTokenSource(TimeSpan.FromSeconds(35));
                    try{await p.WaitForExitAsync(wait.Token);}catch(OperationCanceledException){return false;}
                }
            }
            managedClient=null;
            return true;
        }
        async Task<bool> Saved(int id)
        {
            var roles=await GmCallAsync(id,"characters",new {});
            return !roles.EnumerateArray().Any(r=>r.GetProperty("online").GetBoolean());
        }
        return SessionExit.Run(CloseGame,Read,Owns,Saved,id=>StopAsync(id),report);
    }
}
