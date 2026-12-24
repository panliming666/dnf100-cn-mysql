# 主线3581「挡路的列车」结算层回归（待验证）

固定 C# 基线 `f090f3f3fcdd23f89dfee064b18b95a25d659884`：原 quest-catalog 3581 最低73、前置3580；原 epic-quests-meta 目标 dgn91/怪物70136/数量1。当前仓库的原始布局 Maze0，首房70072，基础房70077、层70078均在(4,0)。原场景数据：70077 actor414 code70136 type3；70078 actor415 code70136 type3，以及非敌对 actor416 code65478（仅415在 Enemies）。社区 v5 0012 的文本说明指 CMT2447 进70078、CMT2448 销毁415且 IS REWARD=1、不回70077，与当前资源吻合；社区实机陈述并非本仓通过实机。

原 `ResolveStoryRooms` 未处理该路线，层70078不被 `IsEndRoom` 认作终点，合法最后击杀无法开启普通结算。本次独立补充严格 Quest/Dungeon/Maze/raw Boss/Target/双房坐标与层标记匹配，保留每个房间、actor、门、C45动画层切换、原Hunt计数和奖励，仅将原终点投影到实战结束房。未复制社区补丁实现。目标是确保基房死亡不结算，415实际击败后走既有 C39/C46，不自动完成任务、不修改演员或发放奖励。

## 无数据库回归
```sh
dotnet run --project tests/StoryTrainSettlementRegression/StoryTrainSettlementRegression.csproj -c Release
```
纯生产布局/物件/战斗判据，真实 C45/N29，旧3275、严格错误布局、错层/未杀/非敌方、退层等反例。旧生产基线预期第一条终点断言失败；待真实 red/green 执行确认。

## 隔离 MySQL 集成（仅显式选择）
```sh
dotnet run --project tests/StoryTrainSettlementRegression/StoryTrainSettlementRegression.csproj -c Release -- --mysql
```
仅允许明确 `CN100_MYSQL_CONNECTION`、127.0.0.1:33360、全新空 `dnf100_audit_YYYYMMDD_HHMMSS` schema、非root账号与MySQL8.4.13；绝不清除或重用现存数据。真实新角色73级，从已完成实际前置3554/3580并接受3581的合成存档、原入口(9,1) C16 开始，C37加载、真实C45行进及合法C39各敌人，基房不结算、异常演员拒/无奖、真实终层415后N31与C46普通结果和原始一次性MySQL收据。未强制写入结算标记或目标任务完成，未运行客户端或监听服务。本分支初稿尚未编译/执行任何新增测试。
