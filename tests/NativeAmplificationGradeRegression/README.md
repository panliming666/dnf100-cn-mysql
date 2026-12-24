# 原版无耐久装备标准增幅报价回归

Gitee 固定 bac49e0 的 Equipment-01.md（27521f90）描述原普通克伦特增幅按装备品级及稀有度应用原表。当前 C# 的旧标准增幅对1–95级仅从修理表取品级，而无耐久的原版首饰没有修理行，导致实际可增幅的装备无报价。此提交只在原修理品级缺失时复用本版已用于强化报价的 WeaponCraftCN.UpgradeGrade（明确EQU品级），仍无品级则拒绝。已有修理品级、96–100独立表、书/券/便携器、等级限制、概率及其他规则均不变。

实际本版记录：100300079 为85级 rarity6 项链，内槽21/wire19，修理字典无行，armor-craft-cn（7129c67f）实际[90,0]（品级90、无禁止）。equipment-meta（232d3b00）、wear-sale（92734eb0）相符。equipment-craft（1038b546）原价66000×0.7×3=138600，首级3242×1，失败权重0。24178 是本版68级戒指但 armor/weapon/repair 均无码，不推断品级。当前原克伦特条件41/1、等级30+、任务3223及坐标保持不变。

纯逻辑：`dotnet run -c Release --project tests/NativeAmplificationGradeRegression`

真实 C80/MySQL：`dotnet run -c Release --project tests/NativeAmplificationGradeRegression -- --mysql`，只接受显式 CN100_MYSQL_CONNECTION、127.0.0.1:33360、MySQL8.4.13、全新空 dnf100_audit_YYYYMMDD_HHMMSS、cn100_audit。合成角色实际20B方法1请求，验证无品级、缺金币、缺材料拒绝无写；已鉴定+0的项链在背包及穿戴均按本版确定首级成功、完整原ACK、材料/金币及原属性一次CAS。无玩家数据、监听或真实客户端。等待统一CI，非已通过声明。