# 原生高等级经验阈值 MySQL oracle

在真正空 MySQL 8.4.13 审计库中通过生产 CreateAccount/CreateCharacter 新建 job9/raw0、job10/raw0 对照及独立 job9 封顶角色，实际调用生产 AddExp。核验86/90/95/100的原始累计经验阈值前一经验、跨级、跨级后一经验，以及100级第一次跨越保留1点超额、之后不再增加。逐步重读真实 MySQL snapshot_json 中 role Level、StateJson 中原始 level/exp、完整技能三元组、SP/TP、职业成长字段和其他所有不应变化的数据，并验证独立对照、账号/世界其他数据与全局 revision。不编造本架构没有的角色级 revision。不调 GM/SetLevel、不直接写裸存档、不声称实机刷图或提前开放等级。

使用明确 CN100_MYSQL_CONNECTION 指向专用空本地审计库，127.0.0.1:33360、cn100_audit、dnf100_audit_YYYYMMDD_HHMMSS。

```sh
dotnet run -c Release --project tests/NativeHighLevelExpMySqlRegression
```

测试以本版 CharStore.cs a18d884c（原 EXP/SP 表及 AddExp）、CharStore.Growth.cs 66274254、CharStore.Branch.cs 1ee7c34b、初始技能 ed772037、职业技能 88fc139f 与原 MySQL schema 34f42bcc 为依据。实际 CI 红绿及每步原始观察是 Rust 对照证据，不用测试期待值代替运行结果。
