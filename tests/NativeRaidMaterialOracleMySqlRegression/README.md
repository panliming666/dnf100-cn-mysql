# 原版攻坚门票与黑鸦材料证据回归

独立核验五个当前模板10316916、10319615、10319635、490023247、490023248。绑定来自本版真实 account-cargo-policy 导出（account/trade），执行实际 CategoryRange、BagRange、AllowedBagPosition、StackCapacity、SeparateCopies。最后两个谓词仅报告当前 C# 行为，若为默认回退并不证明真实缺失的 STK 堆叠上限。

10316916 使用原 RaidTicketWeek，固定验证北京时间周六06:00边界；真实隔离数据库中按现原生角色背包读写验证旧合法周戳过滤、下一写入清理、缺周戳旧存档兼容及首次写入现周戳、现周票在其他材料变更时保留。未生成邮件、未领取旧票、未修改期限或生产逻辑，不代表真实邮件附件期限已知。

只允许全新空库 dnf100_audit_YYYYMMDD_HHMMSS，127.0.0.1:33360，cn100_audit 非管理员，MySQL 8.4.13。显式提供 CN100_MYSQL_CONNECTION，拒绝复用非空库，不启动监听器，不操作真实玩家。

```sh
dotnet run --project tests/NativeRaidMaterialOracleMySqlRegression/NativeRaidMaterialOracleMySqlRegression.csproj -c Release
```
