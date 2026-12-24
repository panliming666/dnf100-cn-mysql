# 原版普通拾取和仓库数量重同步真实 MySQL 回归

仅允许 `cn100_audit`、`127.0.0.1:33360`、全新空 `dnf100_audit_YYYYMMDD_HHMMSS` 的隔离临时 CI 数据库。程序自行初始化并建立两个合成账号、三个合成角色。真实生产 C43、C19 在 MemoryStream 中合成运行，不开启客户端或服务，不连接已部署数据库。实际 C42 城镇切换未改变，仓库测试使用已回城的合成角色状态。

```sh
dotnet build tests/NativePickupCargoMySqlRegression -c Release -m:1 /p:UseSharedCompilation=false
# CI生成独立空schema和专用凭据，屏蔽DSN后传入 CN100_MYSQL_CONNECTION
dotnet run --project tests/NativePickupCargoMySqlRegression -c Release --no-build
```

验证普通 3221 拾取从804→805时，原ACK43、N39先于权威N14；重放不再记账，金钱路径不回归；个人仓/账号金库C19超出实际材料堆数的合法假设转移请求失败后只向当前角色重同步主包与对应仓库，正确数量重试保持原原子事务。错物品、非法目标、坏包、非Town、失效连接仍不刷新。以实际五表SQL摘要核对没有失败写入、原凭证及角色归属不变，不输出原始数据。预计27项断言，以CI实际输出为准。特殊玩法/MOD拾取、客户端实际画面不在此验证范围。
