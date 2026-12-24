# 全修候选规划真库合同

本测试只以反射调用现有 PlanGiteeFullRepair 与已有角色 CommitCharacterState CAS，绝不注册 C217、不增加生产 handler 或 GM 入口、不猜当前客户端 ACK、不修改原版 C23 与费用算法。真实 27601 / 101040585 的快捷栏、普通装备栏、穿戴实例与金币在一次计划中保存；重新打开 CharStore 核对实际持久化、锁/强化/其他字段保留、旧快照重放拒绝、全满零变更、一金币不足全部拒绝、恰好余额与其他角色隔离。

独立空库 dnf100_audit_YYYYMMDD_HHMMSS、127.0.0.1:33360、MySQL 8.4.13、cn100_audit，显式 CN100_MYSQL_CONNECTION 配置；只初始化独立的新库，拒绝任何非空库。不启动监听器，也不验证真实客户端。此回归通过不等于玩家可用 C217。

```sh
dotnet run --project tests/FullRepairPlanMySqlRegression/FullRepairPlanMySqlRegression.csproj -c Release
```
