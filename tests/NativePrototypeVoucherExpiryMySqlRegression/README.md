# C19 原型史诗选择礼盒旧超栈拆分期限回归

已核本版内嵌礼盒资源 9fc39c82 中 10302653 原有可用期限2天、堆叠上限1。CharStore.SpiritStones.cs 07f19871 保留旧超限栈手动拆分兼容。测试由支持的旧 NativeSave 导入带已记录未来截止时间的合法消耗品旧超栈，不造新期限。原单件移动应保留原期限，旧两份拆为两合法格后两份应保留同一既有截止，不容把任何剩余份额变为无限期；锁/非法目标仍拒绝。实际 C19 ACK、数量和 MySQL 重读、world revision 是证据。不更改生产、不触真实用户或客户端。

需要显式 CN100_MYSQL_CONNECTION 指向独立空 MySQL8.4.13 本地127.0.0.1:33360审计库，cn100_audit、dnf100_audit_YYYYMMDD_HHMMSS。

```sh
dotnet run -c Release --project tests/NativePrototypeVoucherExpiryMySqlRegression
```

仅测试，实际红绿前不宣称缺陷复现。
