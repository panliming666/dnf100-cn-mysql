# 原版材料生产 C25 MySQL 回归

不启动监听器、不读取玩家存档。使用真实 DispatchCoreAsync、C25 mode1 请求字节、原角色 CAS、MySQL 存储和 Wire.ReadServerFrameAsync 解码回执。罗杰两地区、梅尔文工坊分别单件/批量，验证扣料/扣金/成品增量、原样重复请求（有足够材料可再次生产，耗尽则失败）、过期角色快照、错区、缺等级/任务、缺材料、缺金币、非法尾字节和零数量。每次重新创建 CharStore 从 MySQL 读回，核对持久化。此回归不等于原客户端实际运行。

仅允许独立空库 dnf100_audit_YYYYMMDD_HHMMSS、127.0.0.1:33360、cn100_audit 非管理员账号和 MySQL 8.4.13。预先由 CI 管理员创建独立数据库并给予该账号最少测试权限；必须通过环境变量 CN100_MYSQL_CONNECTION 显式配置。禁止复用非空库，不自动清理或删除其他数据。每个回归用不同空库。

```sh
dotnet run --project tests/NativeProductionMySqlRegression/NativeProductionMySqlRegression.csproj -c Release
```
