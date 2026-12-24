# 本版金色波比宠物成长回归

只验证当前已经存在的 100330838（species258、起始1级、最大20级）与实际原版宠物累计阈值 2、5、315 等。Gitee 固定源 `LocalPetGrowth.cs` cb1efa8d / `LocalPetGrowthCatalog.cs` 9d53140b 明确把每房+1 标注为 90CN 参考规则、非实测100服疲劳公式。本测试不实现或迁移该公式、不修改现有原版宠物成长。纯断言只验证已存在的真实 template 和当前 `PetProgress.Grow` 的实际已付疲劳输入、同实例、饱腹、上限与备用同模板宠物不变。

隔离 MySQL 测试沿用已测试 `StoryTrainSettlementRegression` 的任务3581、原地图及合法请求。初始仅设置原有前置任务快照和两个独立序列合成宠物，无真实玩家或客户端；实际外层 `DispatchAsync` 包含命令锁和付费疲劳累计。中间房、基底boss、错误时机、原场景哑元和最终死亡报告均不提前成长；合法最终清算 C46 才将现行付费疲劳对应成长与清算回执一起持久化，N102 映射已存值且重复结算不重复成长。合成原生死亡报告不是实际客户端战斗验证。限定新空库、MySQL 8.4.13、127.0.0.1:33360、cn100_audit 非 root 测试账户，不启动服务监听，不访问真实数据。

`dotnet run --project tests/NativeBobiPetGrowthRegression -c Release`；真实独立MySQL加 `-- --mysql`。执行前不能宣称通过。
