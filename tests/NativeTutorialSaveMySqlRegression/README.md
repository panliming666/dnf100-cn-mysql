# 原版普通教程结算持久化故障回归（预期红测）

基线 `3c741be356eb1453a54f21121c289fe7bdf13f38`。仅独立测试，**生产逻辑未改**。在实际隔离 MySQL 8.4.13 空库及当前 CI 自己的有标记容器运行；没有真实玩家、客户端或网络监听。禁止对现有数据库运行。

测试从真实新建职业3角色开始，经实际处理 C4、C120、C37、C39、C45 及同版 DGN7111 原地图，抵达76023，按实际已加载 actor401/75027 触发最后一次合成敌人报告。先在实际 MySQL 查询 `cn100_characters.snapshot_json` 内 `StateJson` 的原教程布尔值。在独立容器为唯一目标角色安装仅拒绝 `tutorial_finished=false→true` 的临时触发器，普通击杀EXP、耐久等写入不受该条件阻断；无条件故障或其它SQL错误不是目标复现。finally 删除触发器。

期望：真实持久化失败不得发布N31或将本次教程结算标成成功；既有合法击杀不应重复EXP；移除故障后沿当前代码已存在的 C191 路径由同一合成会话重试，持久化完成后才发一次N31，再次调用无新写、无重复结算，疲劳不变。本测试预期能暴露原先先设置 Op31Sent/SettlementStarted 再保存的缺陷，但初次提交尚未运行或确认红测结果。捕获的实际 MySQL 合成异常允许观察直接 handler 内部状态，不代表真实网络连接存活或客户端会主动重试。C42原退出行为及7115特殊教程不在改动范围。

运行入口：

```sh
dotnet run --project tests/NativeTutorialSaveMySqlRegression/NativeTutorialSaveMySqlRegression.csproj -c Release
```

须由既有独立 CI 提供 `CN100_MYSQL_CONNECTION`、GITHUB_RUN_ID、GITHUB_RUN_ATTEMPT，使用标记名相符的临时容器 `dnf100-stage1-mysql`。未经过实际红/绿回归之前不得合入开发分支。
