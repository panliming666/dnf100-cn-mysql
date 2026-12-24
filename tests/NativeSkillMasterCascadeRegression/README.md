# 已有达人契约到期前置级联退款专项

测试范围：固定本版原 skill7/217 与 job8/branch2/stage1 Profile。65级普通 skill7 cap9，契约+5 cap10；skill217 的前置要求为 skill7 rank10，本身普通 cap3、每 rank 2TP。依据同版资源与既有 SkillRankCatalogAuditCases 的合成 Profile 初始化方式，创建专用已初始化技能页，不执行觉醒券/职业变更/GM，不添加奖励。实际原 C29 学习全部付费 rank，既有选角退款方法回退一个父技能并级联移除不再满足前置的三个 TP rank，准确回 30SP+6TP；免费等级及其他存档字段不变，重开重复选角幂等。

默认纯目录断言；`--mysql` 必须新建空独立库、MySQL 8.4.13、127.0.0.1:33360 和独立 cn100_audit 非root账号。只构造一个合成账号和已知type27账户时限，直接SQL期限构造执行世界CAS并重开。没有玩家数据或真实客户端／监听。只新增测试，不改变现行原版或权限。未运行前不得宣称通过。

执行 `dotnet run --project tests/NativeSkillMasterCascadeRegression -c Release`，隔离 MySQL 测试加 `-- --mysql`。
