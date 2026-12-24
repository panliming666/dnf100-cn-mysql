# 原版普通 C23 手动全修模糊目标回归

实际原 CharStore.ImportNativeSave 导入独立合成旧 FileDb 快照，通过 MySQL 重开确认异常槽位/数量完整保留。不声称现代正常玩法可生成旧异常数据；不直接 SQL 插入，不改任何真实玩家。

调用真实原 C23 8B 手动普通全修 list0/slot FFFF/tool FFFF/automatic0/quick0：正例只修穿戴和快捷格，保留普通格9的损坏状态；三具体模糊位置负例分别为同穿戴槽一满一损、同快捷格一满一损和快捷格装备数量2。重复槽两件均损已有 CommitRepair 重复计划键拒绝，作为对照。所有负例需原失败 ACK、无扣金、无改耐久、无版本变化；记录各实际观测后统一报失败，未修前预期红。没有改变 C217、自动、修理券或原全修范围。

仅允许新建空库 dnf100_audit_YYYYMMDD_HHMMSS、127.0.0.1:33360、cn100_audit 非管理员、MySQL 8.4.13；显式 CN100_MYSQL_CONNECTION。无监听器、真实玩家或原客户端。

```sh
dotnet run --project tests/NativeOrdinaryFullRepairTargetMySqlRegression/NativeOrdinaryFullRepairTargetMySqlRegression.csproj -c Release
```
