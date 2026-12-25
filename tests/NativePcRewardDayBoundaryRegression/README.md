# 网吧奖励可信时间跨日（真实 MySQL）

仅使用专用的新建空审计库：MySQL 8.4.13、127.0.0.1:33360、非 root 的 `cn100_audit`、`dnf100_audit_YYYYMMDD_HHMMSS`。显式通过 `CN100_MYSQL_CONNECTION` 提供临时连接，不使用任何真实账户、真实角色、线上服务、客户端或修改系统时钟。

```
dotnet build tests/NativePcRewardDayBoundaryRegression -c Release
dotnet run --project tests/NativePcRewardDayBoundaryRegression -c Release --no-build -- --mysql
```

实际服务器 `PremiumContracts.cs` 的 C1542/C1629 处理器捕获可信 UTC 当前时间后调用 `ClaimPcReward`。专项仅在内部测试调用中提供上一有效服务日的最后一刻，以模拟请求已捕获时间、但处理延迟到北京时间 06:00 之后。不是新协议字段。要求旧日期请求不改变持久角色、库存、账号领取回执或世界版本。随后走现有 DispatchAsync，验证当前登录奖励账号一次、租赁礼盒角色一次、实际 ACK/N14、重复无写、同账号另一角色、独立 MySQL 重开。正负样例均使用原有物品和原有合法 Epic 网吧设置。若测试自然再次跨日则中止，改用新的空审计库重跑。此次首先为红测，不宣称尚未运行的结果。