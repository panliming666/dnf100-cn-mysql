# C22 原生 NPC 出售独立装备数量回归

使用真实原 C22 请求和本版已知售价、独立装备存储契约。验证合法装备出售、普通材料批量出售，以及由原支持 NativeSave 导入的多件同格装备须整单无写拒绝（包括同时选择合法材料）。不修改生产、不涉及真实帐号或原客户端。

需要空 MySQL 8.4.13 专用审计库（本地 127.0.0.1:33360，cn100_audit，dnf100_audit_YYYYMMDD_HHMMSS）及显式 CN100_MYSQL_CONNECTION。

```sh
dotnet run -c Release --project tests/NativeNpcSaleGearCountMySqlRegression
```

此提交先定义待实际数据库核验的红测，不宣称测试已通过。
