# 原版宠物栏默认整理候选合同（纯规划）

固定 Gitee bac49e0d7ebca38536fa16b17699d39ecea42fc0：
- `Docs/Protocol-03.md` c827744cfc9a7d6b3cf77b1535984b6eb445521b：原实机 C20 `06000000100718062000`，list7/category6/order0，后续完整宠物栏 N13、N105、ACK20。
- `Docs/Modules/SpecialAssets-03.md` 6b8e43055d8c930c3d11fb38abb4f6974de455e8：0..159 独立宠物实例按原槽位顺序压紧；160..215装备、216..271食物、穿戴和锁定均不变、不合并。Gitee有游戏内验收，不表示本仓客户端通过。

当前 C# a1b1f0a 的 `GameServer.InventorySort.cs` 尚无 list7 生产路由，现阶段**仅纯计划，不调用 CAS，不接入 C20，不发送任何网络帧、不操作玩家或数据库**。既有 list0/2/46 以及所有其他生产文件保持原样。

纯规划自身使用当前真实 `PetInventory`、`PetProgress` 与 `SkillSwitchCN`。原JSON每个独立实例只更改 Slot，序号、属性、所有未知字段、宠物装备/食物/穿戴及其它根级记录不变；有未知实例字段的行原位锚定，缺少合法模板、MOD模板、无法核实保护或陈旧引用、重复/无效序号拒绝。仅精确模板、序号和原格匹配的强化登记引用映射新格；无变化返回原始字节，无任何持久写。

```sh
dotnet run --project tests/NativePetSortPlanRegression/NativePetSortPlanRegression.csproj -c Release
```

合成纯回归验证实际目录、两个相同模板不同序号、旧锁/未知字段、其他容器、登记和重放；尚未通过统一 CI，不声称已运行真实 MySQL / 客户端或融合玩家可用整理功能。若未来生产路由获得批准，再验证原协议请求、一次CAS及N13→N105→ACK20实际发送顺序、合法错误回复及重登；当前不开放。
