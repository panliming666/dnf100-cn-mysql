# 米娅的通讯器原版使用边界回归（待 CI 验证）

Gitee 固定版本 bac49e0d7ebca38536fa16b17699d39ecea42fc0 的 `LocalCommunicator.cs` (396ba95658de53ee52947cdfaa32ba464014c550)、`LocalCommunicatorResources.cs` (a5c87d2afdde219f76f029d15abe7488ee2ce0a9)、`LocalCommunicatorPackets.cs` (0359841d242fd250a1048a6663cb96acdaa3bf76) 原资源规则明确 10312154 无限使用、Lv96、单件、消耗品栏/快捷栏、锁定与物品实例条件、3000ms角色级持久冷却。当前仓已有同道具、Lv96、3秒的 C44/C507 入口和同 [use item n meet npc] 12122 任务，物品 10312154、NPC100000198、前置12121和目标76/0；当前完整树及嵌入 gift-resources 子集未提供该道具同版 STK，因此不推断未知的本版原始 action/wire，也不移植异版场景限制或规则。

仅复用当前权威背包合法格/锁定检查，在同一角色原子提交中记录每次成功使用的毫秒时间和原有任务标记。缺失旧存档冷却键允许原有第一次使用，错误/未来时间和值拒绝，原间隔不变。旧有接取任务前登船、完成后复用、数量和目的地/ACK不变。无新的道具、op码、扣费、奖励或全局规则。

`dotnet run --project tests/NativeCommunicatorMySqlRegression` 需独立新空MySQL 8.4.13 审计库；验证真实持久化、重载与精确时间、原背包/锁/前置/物品条件、两条现成合成C44/C507入口。未连接真实客户端或玩家库，不宣称实际客户端已验收。
