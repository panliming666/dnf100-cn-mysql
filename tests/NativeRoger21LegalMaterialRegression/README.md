# 原版罗杰 C21 合法材料格回归

当前版本保留 NPC29/shop20 的旧 C21 生产兼容入口（不是 v5 原生 C25 mode1）。v5 已核对的原版生产配方及 C25 现行规划要求合法材料格和未锁定材料。当前 `LevelShops.Roger.Pvf.cs` blob90234bc1 有31个真实配方；5057为3030×1、50金币→3134×1。原 C21 `MakeRogerMaterial` 经 `ConsumeQuestItems` 从背包逆序选取材料，只核锁和模板，没有C25的 AllowedBagPosition 条件；因此导入或异常库存的普通材料若在slot9装备栏也会被扣除。在旧入口局部排除非法格，保留其它原料、合法栈反序、锁、数量、金价、C21绝对产物与钱包回执；不修改公共任务扣除函数及 C25。

`dotnet run -c Release --project tests/NativeRoger21LegalMaterialRegression`

独立真实 MySQL 测试（无无参数纯逻辑模式）；显式 CN100_MYSQL_CONNECTION，127.0.0.1:33360、MySQL8.4.13、cn100_audit、全新空 dnf100_audit_YYYYMMDD_HHMMSS。实际合成已登录角色，检查3030位于slot9的异常旧存档能否真实保存，而非假定客户端可产生。真实17字节 C21 和9字节 C25，非法唯一库存/合法不足拒绝不扣、不写revision；合法与非法混合只消耗合法格123再121，保留slot9、金币1000→900、3134已有7→9，精确原C21绝对回执；合法单次生产保留。隔离测试最后清除合成异常行，不接触玩家数据、无监听或真实客户端。本提交尚待统一CI。