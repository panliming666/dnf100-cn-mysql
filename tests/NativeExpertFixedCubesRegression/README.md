# 原版副职业生产固定晶块合法来源回归

本版已有 C25、旧 C21 罗杰及标准C80的原生合法材料格规则；副职业 C238 生产仍沿用通用 ConsumeQuestItems，而其只核模板、数量和锁，未核具体固定晶块位置。本版 `ExpertJobs.Pvf.cs` cb32c271 原配方2600141：附魔师1级、3033×10及2610030×1，产2610034×1。本版 `ExpertJobs.DragonBeads.cs`7add4e76明确2610030/2610034为副职业材料（233类）；3033固定363。C238实际8B配方/数量/catalyst，已学且rank内原生产成功率100%。仅本次副职业生产配方的FixedCubeSlot材料应用当前 AllowedBagPosition，其 LegacyGoldCube 兼容也保留；普通材料、锁、逆序、其它消耗路径及原经验计算/回执一概不动。

纯逻辑：`dotnet run -c Release --project tests/NativeExpertFixedCubesRegression`

真实 C238/MySQL：同命令加 `-- --mysql`。仅显式 CN100_MYSQL_CONNECTION、127.0.0.1:33360、MySQL8.4.13、全新空 dnf100_audit_YYYYMMDD_HHMMSS、cn100_audit。真实合成已学rank1角色；检查异常旧slot10晶块实际能保存，只有非法库存或合法不足拒绝不扣、不写revision；合法混合仅消耗363固定晶块，错误slot10原量保留，另核普通材料消耗、原产品、原0–1经验及原ACK和一次CAS；正常合法单次生产保持，最终清理合成异常库存。未访问真实玩家或监听/原客户端。提交时待统一CI。