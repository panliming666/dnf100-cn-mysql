# 原生角色 ID 上界与旧 world CAS 专项

须使用独立全新合成 MySQL 8.4.13 schema（127.0.0.1:33360、cn100_audit、dnf100_audit_YYYYMMDD_HHMMSS），不读取任何实际存档或账号。无参数拒绝运行。

```sh
dotnet run --project tests/NativeCharacterIdBoundaryRegression -c Release -- --mysql
```

只通过现有 ImportNativeSave 的空世界一次性约束加载合成空档 NextCharId=65534；真实账号创建、C5 创建 65534/65535，账号 Cera 10000；真实 C5 耗尽拒绝、C6 删除末号、重开再次拒绝，检测不烧号、不复用、无钱包增量。第二 CharStore 是明确不支持的旧服务缓存 fixture，不是普通玩家并发或第二服务部署；实际 CreateCharacter 的 world CAS 精确异常、内存回滚以及只读 SQL 原始 globals/角色快照一致。无客户端/监听/生产改动，没有直接 SQL 写 fixture。
