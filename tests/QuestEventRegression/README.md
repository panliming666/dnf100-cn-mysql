# 主线 3729 / 3763 事件回归

原有 CN100 仓库自带任务目录中，3729 为 subtype=2 的顺序父任务，3762 向 NPC79 交付后才接续 3763；后者的 `[complete npc index]` 为 -1，必须与原目标 NPC79 对话并提交四种小晶块各200个。子任务没有物品奖励，父任务交付时才发10164775×1。修复只将3763纳入已有的事件交付白名单。

无需数据库的源码/PVF契约：
```sh
dotnet run --project tests/StoryEventPolicyRegression -c Release
```

真实生产DLL条件断言，不连接数据库或客户端：
```sh
dotnet run --project tests/QuestEventRegression -c Release -- --conditions-only
```

实际服务端 C33/C34 及 MySQL 回归：
```sh
dotnet run --project tests/QuestEventRegression -c Release
```

后者沿用项目既有测试的独立数据库约束：连接仅允许127.0.0.1:33360，schema 名必须为 `dnf100_audit_YYYYMMDD_HHMMSS`，且为空数据库。测试仅创建临时角色；不操作生产玩家存档。覆盖错误区域、未激活子步骤、晶块不足、已达成条件的事件完成、持久化扣款和父子奖励防重发。无数据库的环境只执行源码/PVF契约、真实DLL条件断言并编译MySQL回归，不报告实际持久化或真实客户端通过。
