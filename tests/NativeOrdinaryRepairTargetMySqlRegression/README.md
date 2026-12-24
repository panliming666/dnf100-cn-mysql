# 原版普通 C23 模糊目标回归

独立合成旧 FileDb snapshot 通过原 CharStore.ImportNativeSave 接收，真实 MySQL 重读验证旧背包同格双件、单格装备数量2和同穿戴槽两件确实保留。不是声称现代正常玩法能够生成这些旧异常数据，也不直接 SQL 插入或改真实账号。真实 C23 普通单修以原 8 字节请求在合法城镇执行；正常单件必须保持原报价/ACK/耐久；三种模糊目标应拒绝且不扣金、不改耐久/原行/版本。测试记录全部实际观测后统一报失败，未修前预期红。

仅允许全新空库 dnf100_audit_YYYYMMDD_HHMMSS、127.0.0.1:33360、cn100_audit 非管理员、MySQL 8.4.13。显式提供 CN100_MYSQL_CONNECTION。无监听器、真实玩家或原客户端。

```sh
dotnet run --project tests/NativeOrdinaryRepairTargetMySqlRegression/NativeOrdinaryRepairTargetMySqlRegression.csproj -c Release
```
