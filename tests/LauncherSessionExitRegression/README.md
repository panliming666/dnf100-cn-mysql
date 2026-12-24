# 启动器正常退出回归

```sh
dotnet run --project tests/LauncherSessionExitRegression/LauncherSessionExitRegression.csproj --configuration Release
```

直接编译启动器项目内的 `SessionExit.cs`、`GameState.cs`，使用合成委托覆盖退出时序，并检查保存、停服和归属检查调用顺序。无需数据库、游戏资源、Windows GUI 或真实进程；不执行任何停服命令。

覆盖：保存确认后的暂态（pending、stopping、unknown、退出保护期）重新核对；服务正常退出、正在运行的游戏、外部服务或 PID/归属变化不发停服请求；拒绝关闭、超时、保存中断和停服失败保留错误，不重复停服。

本测试不是 Windows 实际游戏退出、远程服务或安装更新的验收。未新增强制终止进程的逻辑。
