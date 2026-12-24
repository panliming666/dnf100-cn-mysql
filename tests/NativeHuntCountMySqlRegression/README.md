# 原版多目标狩猎真实持久化专项（待 CI 验证）

固定 C# 基线 `8cb3ad2813c47259f7a8c978f57bdd59d28a4615`。原 `epic-quests-meta.json`：3520的两目标 DGN80/61803×25、66315×1；674的三目标 DGN163/63021、59018、59046各1，最低难度2。既有 `NativeHuntProgressRegression` 覆盖全32个目标的线协议投影。本专项仅补两条确切任务的实际角色接受、命中计数、错来源排除、独立MySQL CAS/重载、部分及超额、原C33/N561生产投影以及普通C34对应的真实存储交付函数。

`dotnet run --project tests/NativeHuntCountMySqlRegression -c Release`

需显式配置仅本机127.0.0.1:33360、全新空库 dnf100_audit_YYYYMMDD_HHMMSS、非root cn100_audit、MySQL8.4.13。禁止重用玩家库。输入是合成事件元组，调用真实生产计数函数，不模拟真实 C39 或捏造玩家命中、不启动客户端。这是测试专用提交，未改变原始任务、掉落或结算规则，尚待实际 CI。
