# 剧情对象子任务金币同步回归
- 仅隔离空库 MySQL 8.4.13：127.0.0.1:33360，dnf100_audit_YYYYMMDD_HHMMSS，cn100_audit。
- 真正 C16/C37/C45/C39 服务端事件，固定同版资源 3425/3347、DGN61 地图76330→76331，对象109001851；原任务奖励3132金币，父任务仍独立。
- 测试金币真实保存后同一帧序列 N14 钱包投影，错误/重复不产生第二次发奖；不模拟真实玩家或客户端。
- 当前基线预期仅 N14 即时同步断言失败；其余所有前置检查、正常完成、数据与幂等均必须通过。
```sh
dotnet run --project tests/NativeQuestObjectWalletMySqlRegression/NativeQuestObjectWalletMySqlRegression.csproj -c Release
```
