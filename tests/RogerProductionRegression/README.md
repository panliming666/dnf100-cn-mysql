# 罗杰 / 梅尔文材料生产 C25 回归

对应用户提供的官方1.1适用社区 v5 修复说明与0014协议证据：客户端生产请求 C25 mode1 为9字节（recipe U32、mode 1、qty U16、0、1）。原仓已包含NPC29/product20全部31条配方却只在C21路径使用；本修复保留原C21与mode0图纸路径，接入精确mode1及现有罗杰合法城镇范围40/0或40/3。补充核验原版 quest5928/5929 的 [npc index]59、NpcFavorCN 的 NPC59 地图位置 (6,0)、TownResume.Pvf 的 Gent_Workshop.map（63级/任务3515），结合 v5 同属 product20 的说明，仅接入梅尔文在根特工坊的合法生产入口；不开放根特其他区域。

金币和未锁定真实材料格、分堆扣减、材料栏容量及产物在同一角色变更计划内，成功CAS后才回C25。ACK扣除行使用实际扣量（金钱slot0）；产物153字节行使用本次获得数量，不使用叠堆后总数。原活动任务561刷新保留。

```sh
dotnet run --project tests/RogerProductionRegression/RogerProductionRegression.csproj -c Release
```

合成数据直接调用生产代码解析、合法地区及真实31项配方规划，验证31项单/批两次、梅尔文同配方同状态与完全相同ACK、63级/3515精确门槛及其他根特区域拒绝、协议delta与原背包不动、锁、容量、分堆及失败边界。未替代实际数据库/客户端验收。

另输出全部43个真实配方输入/产物ID的 CategoryRange、StackCapacity 和 SeparateCopies 实际调用结果，断言材料栏121、int.MaxValue堆叠上限、无需独立实例；若实际规则有例外，先完整打印各ID与异常，不修改生产规则。
