# 原生 C5 并发建角回归

专用全新合成 MySQL 8.4.13 schema，限定 127.0.0.1:33360 / cn100_audit / dnf100_audit_YYYYMMDD_HHMMSS；不访问真实账号、客户端或服务。运行：

```sh
dotnet run --project tests/NativeCharacterCreationRaceRegression -c Release -- --mysql
```

同一 GameServer 原 DispatchAsync，两个独立合成已认证 roster 会话提交竞态请求，真实原命令锁串行处理，不声称两个底层事务同时写。跨账号同名及 ASCII 大小写变体均恰一成功；同账号不同名均成功并分别占真实首空槽，不猜测请求 slot 字段。逐回复核对原 C5 ACK / N2 本次快照，重开 MySQL 后验证全局唯一、旧角色不变、成功次数对应 revision 与 NextCharId，无失败 ID 消耗。已有合成账号点券10000/7000，实际 SetCera 建立后验证创建角色仅继承镜像、余额增量零。末 ID 与模拟失效旧 world CAS 尚不在本阶段。
