# 原生拍卖行 C183 重复旧存档格位回归

仅使用独立、本地、空 MySQL 8.4.13 审计库（端口 33360，账号 cn100_audit，库名 dnf100_audit_YYYYMMDD_HHMMSS），从合成旧版 NativeSave 由原导入器导入。先验证合法同版装备 C183 托管和 C184 取消原始费用、耐久及数量，再验证同一旧存档格两种物品必须拒绝、无异常、无资产或业务库写入。此测试不接真实用户或客户端，不更改生产代码。

```sh
dotnet run -c Release --project tests/NativeAuctionAmbiguousSourceMySqlRegression
```

需显式配置 CN100_MYSQL_CONNECTION 指向专用审计库。测试预期暴露既有异常；不得以编译成功或合成结果代替实际数据库红绿验证。
