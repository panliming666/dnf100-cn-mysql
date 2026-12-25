# 原生 C593 附魔固定材料格位回归

直接使用当前配方10015132、卡片3600、原生武器101011021、原职业十级学习及进度逻辑、旧版 NativeSave 合成记录导入。验证正常固定368与合法历史材料格金色晶块，并核对错位材料不得扣卡、扣料、损失机器耐久或授予附魔；混合来源仅扣合法材料，仍保留原有费用及属性。互不接触真实账号或客户端。

需要独立空 MySQL 8.4.13 本地审计库（127.0.0.1:33360、cn100_audit、dnf100_audit_YYYYMMDD_HHMMSS）和明确 CN100_MYSQL_CONNECTION。

```sh
dotnet run -c Release --project tests/NativeEnchantFixedMaterialMySqlRegression
```

仅测试提交，未实际执行数据库前不宣称结果。
