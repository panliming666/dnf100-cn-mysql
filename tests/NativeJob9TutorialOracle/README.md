# 原版 job9 普通教程成功路径 oracle
使用隔离空库 MySQL 8.4.13（127.0.0.1:33360，dnf100_audit_YYYYMMDD_HHMMSS，cn100_audit，明确由 CI 传入 CN100_MYSQL_CONNECTION），不接触真实账户、外部客户端或资产。
从真实 C5、C4、C120 内部选图/入场，按同版 tutorial-data.json DGN10001 的七房十六原 actor 走实际 C37/C39/C45，再 C46/C475/C42/C7/C4/C120。记录每个实际命令及帧 class/op/长度、关键教程帧内容及独立重开 MySQL 的角色字段。这是当前 C# 实现已运行的合成 oracle，不是原客户端连线证明。当前 C46 的教程专用提前返回不发布普通翻牌，不修改规则，不触碰冻结教程故障修复。
```sh
dotnet run --project tests/NativeJob9TutorialOracle/NativeJob9TutorialOracle.csproj -c Release
```
产物：artifacts/native-job9-tutorial-oracle/<audit-db>/job9-tutorial-server-oracle.json。只有 completed:true 和实际CI通过才能作为已验证 Rust 参考。
