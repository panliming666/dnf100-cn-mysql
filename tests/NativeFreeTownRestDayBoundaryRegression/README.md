# C9 契约免费恢复可信服务日边界（真实 MySQL）

仅使用专用空审计库：MySQL 8.4.13、127.0.0.1:33360、非 root 的 `cn100_audit`、`dnf100_audit_YYYYMMDD_HHMMSS`。显式提供临时 `CN100_MYSQL_CONNECTION`；不使用任何真实账号、用户存档、线上服务或真实客户端，不改时钟、不直接用 SQL 修改数据。

```
dotnet build tests/NativeFreeTownRestDayBoundaryRegression -c Release
dotnet run --project tests/NativeFreeTownRestDayBoundaryRegression -c Release --no-build -- --mysql
```

原 C9 免费恢复捕获服务器可信 UTC 时间并调用 `FreeTownRest`，账号契约按北京时间 06:00 的服务日记次数。测试用已有仅允许全新空数据库的 `ImportNativeSave` 创建一份明确合成的此前已购 7 日契约，昨日已使用 9 次、今日仍有效，并通过原 `SaveTownRest` 持久化 600 秒虚弱。只在内部方法调用传入前一服务日末尾可信时间，模拟服务端排队跨日；不增加客户端时间字段。应拒绝清除本日虚弱、改昨日回执或动任何钱包/角色/世界版本。

随后真实 Dispatch C9 验证现行 ACK、N4=100、今日次数1、重复拒绝；如旧实现错误接受前一请求，另用现有测试存储接口准备新的虚弱正例，不覆盖已记录失败或改旧次数。独立合成控制账号真实 C64 购买原商品 100538（160 点券、7 日），再真实 C9 校验现行合法功能及重登持久化。若测试自然又跨服务日，使用新空库重跑。此提交为红测验证入口，不宣称未经运行的通过或失败。