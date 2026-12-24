using System.Diagnostics;

// 游戏、服务分别核对归属。其他实例需要服务时不申请停服。
internal static class SessionExit
{
    internal static async Task Run(Func<Task<bool>> closeClient,Func<GameState> read,Func<int,bool> owns,
        Func<int,Task<bool>> saved,Func<int,Task> stop,Action<string> report,
        int timeoutMs=35000,int interval=350)
    {
        if(!await closeClient())throw new IOException("游戏还没正常退出。请在游戏中确认退出，再关闭启动器。服务仍在运行。");
        var clock=Stopwatch.StartNew();
        bool LeaveRunning(GameState state)=>
            state.Playing||state.Phase is "legacy" or "offline"||state.Pid>0&&!owns(state.Pid);
        while(true)
        {
            var state=read();
            if(LeaveRunning(state))return;
            if(state.CanStop&&await saved(state.Pid))
            {
                var check=read();
                // 其他实例、游戏重新运行或已正常退出：不再请求停服。
                if(check.Pid>0&&check.Pid!=state.Pid||LeaveRunning(check))return;
                if(check.CanStop&&check.Pid==state.Pid)
                {
                    report("正在保存并关闭本机服务");
                    await stop(check.Pid);
                    return;
                }
                // 自己的核心可能暂时未就绪、正在关闭或仍在退出保护期。
                // 不能将暂态当成退出成功；继续在原时限内确认状态及保存结果。
            }
            if(clock.ElapsedMilliseconds>=timeoutMs)throw new IOException("无法确认角色已保存，保留服务和启动器。请稍后重试。");
            await Task.Delay(interval);
        }
    }
}
