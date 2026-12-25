# C16 智慧的引导普通入场券原格位回归

仅合成原版 NativeSave 从正式导入器导入。使用智慧的引导100000151（Town78 Area0、原任务门槛与原始C16）和已核本版普通券10314853及常规材料10312874。合法券维持原8疲劳与一张券；错位装备格券不得缴费，混合券仅取合法位置，若仅错位券而有足量普通材料，则依原标准材料费用进图。既不导入95规则，也不更改其他票或过期规则。

需要空的本地MySQL8.4.13专用审计库（127.0.0.1:33360、cn100_audit、dnf100_audit_YYYYMMDD_HHMMSS）和显式 CN100_MYSQL_CONNECTION。

```sh
dotnet run -c Release --project tests/NativeWisdomTicketPositionMySqlRegression
```

独立测试先核原合法正例；执行真实数据库前不宣称红绿结果，不访问真实用户或客户端。
