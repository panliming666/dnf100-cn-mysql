# 普通 C4 选角及首次 Town 发布：C# 原生基准

仅在真实隔离新空 MySQL 审计库（8.4.13、127.0.0.1:33360、非 root `cn100_audit`、`dnf100_audit_YYYYMMDD_HHMMSS`）运行。必须显式提供临时 `CN100_MYSQL_CONNECTION`。不使用真实用户、真实客户端、网络监听、外部资源、实际游戏账号凭据。

```
dotnet build tests/NativeCharacterEntryOracle -c Release
dotnet run --project tests/NativeCharacterEntryOracle -c Release --no-build -- --mysql
```

现有真实 C5 普通角色创建与 N2 校验：job9 raw0、job10 raw1（原单分支 alias）。生产默认 ChannelTable 脚本、活动 master 默认关闭、缺配置文件原 SoloPerks.Legacy S 级网吧权益（不是 Rust 当前可能采用的 no-perk 子集）。使用既有合成已认证 roster fixture 走真实 DispatchAsync C4；没有伪造网络认证请求。检查 230B ACK4 真实动态字段、原 N124→N23/N24、主背包、技能/疲劳/任务/频道 ready、N1755 两者一致，并记录全部实际发出的帧、body SHA256 与 bytes。无效、截断、越权 roster index/映射不成功；foreign roster 仅为服务端测试夹具，不是客户端可发送角色对象。

输出 `artifacts/native-character-entry-oracle/<disposable-schema>/job9-entry.json(.gz)`、job10 同名，含完全合成的角色前后状态、持久世界版本/全局状态摘要、actual shared doc 存在性与 SHA、帧次序/类/操作号/body bytes、来源基线及运行时。未手写或保存空邮箱文档；保留生产 fresh-world 读取语义。普通 C4 允许发生原逻辑的真实初始化持久化，不把它声称为纯读。未涵盖现有真实 doc 损坏/恢复、客户端实机认可、完整 C1715 ready/后续教程；后两者由独立专项负责。

用于可移植 oracle 数据的可选 `--mysql --emit-chunks` 在 CI 输出压缩文件的有界 base64 chunks（每行最多3072字符、每份 gzip 上限192KiB，包含 SHA256、文件名和序号），常规默认仅输出摘要/关键帧。超出日志限制时保留生成文件而不打印大段内容。每份帧数据总计上限2MiB/512帧。动态时间、身份、世界修订与当次实际环境相关；不得当作客户端固定常量。实际 C# 完整执行结果需由 CI 验证后才能用作 Rust 对照。