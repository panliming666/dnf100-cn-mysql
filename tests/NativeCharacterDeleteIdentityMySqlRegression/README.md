# 原生 C6 删除角色标识与名字一致性回归

仅独立空 MySQL 合成账号和角色。沿用已有 NativeLastCharacterRegression、NativeCharacterIdBoundaryRegression 的原生 C6 请求 U16 角色 ID/U32 编码名长/名字，以及 S6 原 ID 回执、完整 N2 名单。当前同账号两个不同身份不一致、曾删除角色 ID 与其他名字不一致都应原失败、无角色或账号资产变更；正常匹配角色成功删除仍维持原回执。合成角色通过真实 C5/C8 创建与名单初始化，用非零账号钱包检查持久原子性，不接触真实用户或实际玩家数据，未改生产。

需要显式 CN100_MYSQL_CONNECTION 指向专用空 MySQL8.4.13 本地127.0.0.1:33360、cn100_audit、dnf100_audit_YYYYMMDD_HHMMSS。

```sh
dotnet run -c Release --project tests/NativeCharacterDeleteIdentityMySqlRegression
```

测试先证明真实原回执与一致性差异，未执行实际数据库前不宣称缺陷或通过。
