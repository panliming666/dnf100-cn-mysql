# Gitee 创号与上线赠送：纯规划合同（第一阶段）

固定 Gitee `bac49e0d7ebca38536fa16b17699d39ecea42fc0` 行为依据（均已实际读到文本，未复制其源码）：

- `Server/GmWeb/README.md` blob `fabdee0e92137b9e84ed35091e2c9b9bcd58c1ca`；`Server/GmWeb/js/gifts.js` blob `0fbd4d873d351d09c9fcc3ea63d4d3048dd7e648`：独立活动，新老邮件分别启用，开始/结束，每账号或每角色一次。
- `Server/src/Serve100.Host/LocalGmOperatorService.Events.cs` blob `d0eee665dfdd1961079f376144cab11a281d6821`：新角色是创建 Unix 秒 >= 活动开始 Unix 秒；账号级使用当前账号角色的最早时间；进城当前角色归属校验后保留名额，再由单收件方幂等邮件命令投递，成功或已执行重放保存 delivered。
- `GmOperationsStore.cs` blob `d44f98136487d96b7de594987c6b73fe65745fc3`：独立正整数活动 ID，0 为新建输入；毫秒存储、开始包含、结束排除、结束可空；领取唯一键为 campaign 与 scope（`account:<account>` 或 `character:<id>`）。pending 原角色可恢复，failed 才可重新保留名额，delivered 不再打开。
- `GmWebOperations.cs` blob `3328c3f520bb44e269d7ebf8bfd7987531d17b7b`：缺省 start 取服务端当前时间，name/title 最多60，body 最多480，gold 0–20亿，新老邮件模板均提供，启用活动至少一个模板启用，启用模板标题正文不可空，文本邮件和金币邮件可无附件。附件实际模板、数量和按真实堆叠累计不超过30格须后续原生物品验证。

此阶段仅为默认关闭的独立纯规划合同：没有文件读取、数据库写入、邮件生成、进城挂钩、GM API 或权限变化。返回 READY 是待进一步校验的候选，而不是已完成的发放。既有固定原版礼包、在线活动、批量邮件不改变。

- 输入使用当前角色实际的 `CharStore.GetCreated` 和调用者从权威存储获得的完整同账号角色列表及该活动的完整持久领取列表。缺失、未来、外账号或冲突的角色身份及异常领取记录拒绝规划。
- 纯时间窗口函数采用已核规则，包括缺省 start 的显式传入时钟和毫秒归一。开始与创建同秒边界已由源码证实，不再视为未知。
- 稳定领取键不随邮件内容改变。pending 同收件人仅得到待恢复状态，不从修改后的配置重新生成邮件；另一角色不能取得已有 pending 名额。failed 是已有明确失败记录才允许重新规划。
- **本项目有意保守的安全差异：** 上游活动修改范围并不迁移旧 claims，可能产生新键后重新发放。本阶段对已有任何领取记录的范围改变拒绝规划，不实现删除领取账本或自动重发。未知起始/归属/收据迁移不猜测；对于重叠的同一毫秒起止不构造有效窗口。
- 基础标量识别现有 C# 原生 GM 临时/保留编号并拒绝候选，不把合法标量解释为合法模板、堆叠或附件总格数。后续实际配置/投递必须独立批准、做目录验证、权威活动版本与当前 TownReady 角色核对、原子持久化领取和邮件，真实 MySQL 故障/并发/重放验证后再接入口。

运行（无需数据库或游戏客户端）：

```sh
dotnet build tests/GmLoginGiftPlanRegression -c Release -m:1 /p:UseSharedCompilation=false
dotnet run --project tests/GmLoginGiftPlanRegression -c Release --no-build
```

纯合成测试覆盖资格、精确窗口和分类、模板启停、领取状态、重复与范围冲突、内容修改及角色状态不变。等待实际 CI。
