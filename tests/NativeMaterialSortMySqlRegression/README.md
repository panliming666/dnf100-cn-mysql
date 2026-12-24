# 普通材料整理合堆真实 MySQL 回归

使用本次 GitHub Ubuntu CI 的全新空隔离容器 schema。程序严格要求专用合成用户 `cn100_audit`，127.0.0.1:33360，`dnf100_audit_YYYYMMDD_HHMMSS` 且无任何表；真实 SQL 故障触发器仅使用名为 `dnf100-stage1-mysql` 且标签 `cn100-audit` 精确等于本次 `GITHUB_RUN_ID-GITHUB_RUN_ATTEMPT` 的容器管理员。游戏测试用户仍仅需要原现有 schema 权限，不赋 TRIGGER/root。程序不连接已部署数据库，不启动客户端或游戏服务器，故障测试结束恢复触发器，CI负责删除临时容器。

```sh
dotnet build tests/NativeMaterialSortMySqlRegression -c Release -m:1 /p:UseSharedCompilation=false
# 独立CI任务生成全新空schema和专用凭据后设置 CN100_MYSQL_CONNECTION
dotnet run --project tests/NativeMaterialSortMySqlRegression -c Release --no-build
```

验证已有 C20 list0 普通材料栏（category=3/10）及 list2 个人仓库的保守同模板合堆。仅真实已知普通堆叠材料、有效未锁槽、原三元组与无实例/槽元数据证据才合；保留真实容量与余量，其他存量的原排序和锁/装备/属性映射不扩大。未知容器字段或变更涉及其他槽元数据时退回原排序。只在主包实际合并已持久提交且已有有效任务时原 N13→ACK20 后下发当前 N561，不改任务进度/奖励；不添加账号仓排序入口。合成真实 MySQL 测试包括完整合堆、容量余量、锁/已知和未知槽元数据/额外行字段保护、个人仓、无多余任务通知、实际SQL拒写/重试，五表SQL摘要不打印实际内容。预计22项断言，以实际 CI 结果为准；不代表客户端实机验收。
