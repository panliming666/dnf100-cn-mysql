# 原版纹章背包分类回归（待绿测）

基线 `990813a`。已通过实际旧版服务端 DLL 的合成角色测试，复现 C19 内部移动 3→9 被拒绝。本分支修正及专项测试尚未完成 Release 编译和绿测，未合入 dev。

```sh
dotnet run --project tests/NativeCharmBagRegression/NativeCharmBagRegression.csproj -c Release
```

范围仅为同版冻结装备表的13种 `[charm]`、背包类别及原有移动事务规划；不提供未知佩戴槽、不放宽分解、修理或堆叠。测试使用合成角色、内存数据和生产 C19 内部移动判据，不连接真实 MySQL 或客户端，不代表真实存档与客户端已验收。
