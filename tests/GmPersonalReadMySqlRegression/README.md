# 本机 GM 邮件历史 / 个人拍卖真实 MySQL 只读回归

仅允许专用合成 CI 用户 `cn100_audit`，`127.0.0.1:33360`，数据库 `dnf100_audit_YYYYMMDD_HHMMSS`，并且连接后确认该 schema 无任何表。必须使用全新隔离临时容器及单独合成 schema，绝不能连接已部署数据库。由测试自行建立原版五张表并创建两个合成账号、三个合成角色；测试结束由 CI 删除对应容器和卷。没有游戏客户端、服务器启动、联网玩法或真实玩家。

已构建后运行：

```sh
# CN100_MYSQL_CONNECTION 由隔离 CI 为每个独立 schema 生成、屏蔽并传入。
dotnet build tests/GmPersonalReadMySqlRegression -c Release -m:1 /p:UseSharedCompilation=false
dotnet run --project tests/GmPersonalReadMySqlRegression -c Release --no-build
```

调用真实 GmApplication.Dispatch 和生产原生 MySQL 存储。合成邮件/挂单 fixture 由现有原生模型和 CAS 写入建立；显式邮箱初始化属于测试准备，不属于只读 API。SQL 观察者只 SELECT 五表和文档版本，在内存计算摘要、不输出任何原始记录。验证 205 封邮件、43 个两类物品的正常在售挂单完整分页、按物品编号精确分页且排除其他归属、64位字符串编号、同账号不同角色与外账号/错归属隔离、无敏感字段、不改持久数据、不隐式恢复、冷读和旧 CAS 拒绝、真实持久 Pending/标量不一致拒绝、DB 重开后快照不变。预期 50 项断言；以实际 CI 输出为准。仅测试代码，未修改原版业务规则；不代表真实客户端/Windows GM UI 或生产库验收。
