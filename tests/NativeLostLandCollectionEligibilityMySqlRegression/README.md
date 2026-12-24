# 原版遗忘之地三种收集任务当前资格回归（待 CI）

Gitee 固定 bac49e0d7ebca38536fa16b17699d39ecea42fc0 的 LocalQuests.cs（blob a1b38024811fc75b5140b8a868b343335f3db8d7）明确 active dungeon candidate 需当前最低等级、真实前置和职业/父子资格；LocalQuestDrops.cs（9243ee8a1f19fd8982731ef26f9a2eec16d66a71）和 LocalLostLandQuests.cs（d895dd97176714f2037c3082544c6a5273f47fd5）三种收集物由此约束。当前同版13607 Lv35/13606、13611 Lv55/13610、13612 Lv55/13613，固定DGN4000怪源与原100%×1/cap1已核；只补这三个普通支线生成新任务物的当前资格，不动其他掉落、已有任务材料、超过最高等级已接支线、死亡或GM行为。

`dotnet run --project tests/NativeLostLandCollectionEligibilityMySqlRegression -c Release`

显式隔离本机127.0.0.1:33360、新空库 dnf100_audit_YYYYMMDD_HHMMSS、非root cn100_audit、MySQL8.4.13。真实任务接受、当前既有合成角色的前置撤销/降级、真实Joann授权条件及DGN4000入场CAS，向生产掉落函数输入合成原怪源元组。验证无新增物、现存物保留、恢复资格原奖励、上限、其它任务对照；不模拟真实 C39 或原客户端，也不修改真实账号。当前尚待实际CI执行。
