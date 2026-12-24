# 原版单件修理券场景回归

Gitee 固定 bac49e0 的 Equipment-01.md（27521f90）单件修理工具：10162253 可用于城镇及已载入的地下城；10093456 只用于实际当前副本4000。当前C# e72715c 的普通C23 已使用 `s.Phase=="Dungeon" && s.DungeonId!=0 && s.MapId!=0 && !s.PlayerDead`，但工具分支在此检查之前直接进入仅收 Phase/DungeonId 的原存储路径。只将现有场景边界用于原工具路径（城镇不变），保留10093456的原专属副本限制及所有库存、锁、耐久、价格、ACK和事务；普通修理/自动修理不改。

纯逻辑：`dotnet run -c Release --project tests/NativeRepairToolSceneRegression`

真实C23/MySQL：`dotnet run -c Release --project tests/NativeRepairToolSceneRegression -- --mysql`，只接受显式 CN100_MYSQL_CONNECTION、127.0.0.1:33360、MySQL8.4.13、全新空 dnf100_audit_YYYYMMDD_HHMMSS、cn100_audit。实际当前模板101040585（耐久48）设置耐久20；用合成已登录角色实际8字节单件工具请求，验证4个合法城镇/已加载Dungeon原成功ACK与修满、消耗1券、金币不变、一次revision；8个非加载、玩家死亡、无当前副本、错误副本及非合格阶段拒绝ACK17，整个角色存档与world revision不变。这里的DungeonId/MapId为合成场景状态，不宣称实际客户端已经载入；没有玩家数据或监听。提交时等待统一CI。