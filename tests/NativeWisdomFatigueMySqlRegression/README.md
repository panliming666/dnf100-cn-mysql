# 智慧的引导 C16 重复扣除疲劳回归

本版合法 C16 实测专项 run51722880444/job159893514118 已见原始回执01030100、合法票扣除、角色一次持久提交，疲劳156→147。本版 `PlanQuestDungeon` 智慧路径已扣8，而普通额外疲劳再次扣除，组队原路径排除了此额外费用。此独立测试仅使用合法票与合法标准材料，验证普通智慧入场原8点及余额1/7/8/9、零余额拒绝，原票/材料、钱包及角色状态保持，绝不包含旧错位券研究。

需要显式 CN100_MYSQL_CONNECTION 指向独立空 MySQL8.4.13 本地127.0.0.1:33360审计库，cn100_audit、dnf100_audit_YYYYMMDD_HHMMSS。

```sh
dotnet run -c Release --project tests/NativeWisdomFatigueMySqlRegression
```

合成旧版存档经原导入器，真实 C16 dispatch，不接触真实用户或客户端。
