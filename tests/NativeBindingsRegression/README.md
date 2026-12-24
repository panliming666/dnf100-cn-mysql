# 原版快捷键 C198 文本格式回归（待验证）

基线 `82ec3bfa2c704d9dbb184a14351f211502e08284`：原生 C198 保存每行由动作名、TAB、十进制键值、LF 组成的文本。现有 `CompleteBindingInput` 校验有终止 LF、分隔 TAB 和计数长度，但未校验键值为数字；例如 `ATTACK\\tx\\n`、仅空格的键值会覆盖先前有效的表并下发 N440。

本草稿仅补齐十进制词法校验，复用于实际 C198 保存计划。保留既有 framing、长度、TAB、行终止符、编码与 N440 格式；不限制数值范围，保留此前可接受的有符号/带零/带空白/CRLF 形式。没有足够的原版客户端帧确认客户端实际发出上述所有兼容形式或验证特定 unset 值；保留兼容而非新增游戏机制。空值原本已拒绝；不将空键表解释为清空配置。不得据此宣称解决 GUI 常用栏位置问题。

运行不需要 MySQL 的生产函数回归：

```sh
dotnet run --project tests/NativeBindingsRegression/NativeBindingsRegression.csproj -c Release
```

另在现有的 FullFeatureRegression AuthorUpdate 测试加入经原始 dispatch 保存无效键值后、重新打开 MySQL 存档的断言；仅在隔离测试库执行。草稿尚未编译或运行任何新增用例；真实客户端及 MySQL 未验证。
