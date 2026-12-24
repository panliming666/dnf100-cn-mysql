# 原版角色创建 C5 核验

只测当前已存在的 C# 创建机制，为重写对照提供真实源级和隔离 MySQL 基线，不改生产或实际用户角色。固定原版 `建角六件.tsv` 63组378行（腰带internal14、下装internal15）、14未选分支原基础装备，与 `initial-job-skills.json`、当前真实装备类型及职业成长分支资格独立核对。77个 canonical Job/branch，另测 job9/10 原raw1归一为canonical0，不计为新职业。所有角色初始Lv1/EXP0/疲劳156、金币点券0、未完成引导、任务/主包/装扮为空、6件正确装备与免费技能、唯一slot。真实 C5 使用已存在8/12字节creation options两形式，经实际外层 DispatchAsync 进入，解析原姓名、ACK名单index和N2、隔离账户唯一ID记录；重复名、跨账号英文大小写同名、非法职业/选项/分支拒绝。只用实际合成名、16新合成账号79角色，不启动listener、原客户端或真实库。不会改变角色创建、授权、奖励或觉醒逻辑。仅测试未占满的正常槽，不声称测试了ID65535耗尽、全槽上限或真实多客户端并发。

`dotnet run --project tests/NativeCharacterCreationRegression -c Release`；独立真实存储加 `-- --mysql`，强制127.0.0.1:33360、MySQL 8.4.13、新建空 dnf100_audit_YYYYMMDD_HHMMSS 和 cn100_audit 非root。实际CI运行前不宣称通过。
