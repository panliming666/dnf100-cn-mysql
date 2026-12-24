# 原生 C6 最后一角删除及账号资产保留

仅运行于全新独立合成 MySQL 8.4.13 schema（127.0.0.1:33360、cn100_audit、dnf100_audit_YYYYMMDD_HHMMSS），不读取实际账号、存档或客户端。无参数拒绝执行。

```sh
dotnet run --project tests/NativeLastCharacterRegression -c Release -- --mysql
```

真实 C5 建唯一角色，使用已验证合成等级/金币/3300材料 fixture，通过原 CreateAccountCargo 和 MoveAccountCargo 付费创建容量1并存24个材料，账号点券10000。真 C6 删除唯一角色、返回空 N2，重新打开数据库及真实 C5 重建时核对账户仍存在、ID高水位不回退、首空槽0、Lv1空背包及原点券继承、账号仓真实 JSON 原样保留。数据库读取只用 SELECT，不直接写 SQL fixture；不处理公会/活动/拍卖/邮件或推测额外协议。
