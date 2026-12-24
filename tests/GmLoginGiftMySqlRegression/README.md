# 创号与上线赠送持久配置／预约／邮件原子回归（第二阶段）

继承 `GmLoginGiftPlanRegression` 的真实 Gitee 基线核验。活动配置、稳定单角色或账号领取键、冻结的 pending 计划、delivered 邮件编号均放入原有 `auction-mailbox` 文档；复用单文档 MySQL CAS 保存，旧邮箱无新字段时默认为关闭且不自动迁移。新活动先保存关闭，明确启用才允许候选领取；已有领取后禁直接改领取范围。当前只允许已确认普通材料的真实堆、文字或金币邮件；按本版堆叠及原邮件领取容量拆格最多30格，正文超本版 GB18030 显示字节上限拒绝。未核模板、装备、期限/特殊附件不降级为其他物品或自动发放。

本阶段仅有内部显式方法和真实合成仓储验证，**没有新 GM 接口、远程权限、城镇自动调用、客户端通知或发布版配置入口**。真实存档不触碰。后续仍需全目录／实例附件支持、独立授权管理入口与真正城镇流程验收，不能将此视为完整 Gitee 创号上线功能。

## 隔离 CI

复用既有 MySQL 8.4.13 官方镜像固定摘要、127.0.0.1:33360、专用 cn100_audit 用户、新空 schema `dnf100_audit_YYYYMMDD_HHMMSS`。必须有本次 GitHub run/attempt 标签的专属隔离 mysql 容器。测试故障仅在该合成 schema 创建/删除临时 SQL trigger；移除测试邮件的 SQL 仅用于模拟已归档记录，真实领取账本保持，不能在玩家库执行。

```sh
dotnet build tests/GmLoginGiftMySqlRegression -c Release -m:1 /p:UseSharedCompilation=false
dotnet run --project tests/GmLoginGiftMySqlRegression -c Release --no-build
```

断言：关闭默认、明确创建/启用、旧版本拒绝、不核装备及超量/临界正文拒绝、真实 SQL 预约/投递失败回滚、同账号不同角色名额、旧 CAS 写者观察读取不污染版本、修改活动后冻结原内容、真实一封邮件+delivered 同提交、材料数量/Gold/文字保持、角色资产不直接发放、重开及归档后不重复、文本/金币无附件邮件。待真实 CI。
