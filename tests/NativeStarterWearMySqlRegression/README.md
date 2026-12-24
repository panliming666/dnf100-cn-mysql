# 原版初始装备 C19 MySQL 回归

使用实际 job0/branch1 一级角色创建，不伪造装备模板、职业技能或独立附魔/词条。六件原版装备逐一通过真实 C19 自动脱下与自动穿回，验证客户端 actor 槽位、首空装备袋、物品数量、本人存档和真实 MySQL world CAS。先以原 SetDurability 设置合成武器损耗为零，验证零值不是缺失属性；其余原初装备无耐久记录时按当前实际 PVF 上限。锁定、裤腰错槽及重复旧请求拒绝且无写入。原有同模板强化/换装测试不重复。

仅使用新建空库 dnf100_audit_YYYYMMDD_HHMMSS、127.0.0.1:33360、cn100_audit 非管理员账号和 MySQL 8.4.13，显式设置 CN100_MYSQL_CONNECTION。禁止复用非空库，无监听器、无真实玩家、未替代原客户端实机测试。

```sh
dotnet run --project tests/NativeStarterWearMySqlRegression/NativeStarterWearMySqlRegression.csproj -c Release
```
