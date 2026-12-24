# 已有达人契约（type27）到期退款回归

仅测试现有 `CharStore.ReconcileGrowthAtSelection`、原 C29 和实际本版技能目录，不增加游戏行为、不涉及未知物品 10313209、不创建第二技能页或 GM 权限。默认仅纯元数据断言；`--mysql` 强制指定新建空库、MySQL 8.4.13、127.0.0.1:33360 和专用非 root cn100_audit。仅合成两个账号。在独立库用实际原 C29 购买技能，直接 SQL 只构造已存在 type27 账户时限（CAS 后重新加载），不插入技能等级、SP、TP，不访问实际玩家资料。没有真实客户端或监听服务。

- 技能 8，job0/grow2，20 级普通 3 / 契约 6，真实增量 45 SP。
- 技能 161，50 和 54 级普通 1 / 契约 2；54 级真实自然 TP，回退 1 TP；技能 143 的实际前置 8 与免费 18 保持。
- 未到期、无原记录、UTC 期限当秒及过期、持久重开、重复选角幂等。

执行：`dotnet run --project tests/NativeSkillMasterExpiryRegression -c Release`；隔离库预检通过后加 `-- --mysql`。未运行此测试之前不能声称通过。
