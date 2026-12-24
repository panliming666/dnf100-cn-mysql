# 阵营问答原版答复与分流回归（待实际CI）

Gitee 固定版本 bac49e0d7ebca38536fa16b17699d39ecea42fc0，LocalQuestQuestions.cs e2646dcc2543ca6e815c0916539926c07d51fb50、LocalQuestQuestionPackets.cs e0e3e07cdbe4bd65cbf8030e3e051ad007596158、LocalQuestQuestionModule.cs 645186554bc4183e6633e23c723d944b66dc8148、Docs/Modules/Quests-04.md 279b5e460957c0b62feadaddb53f41abab9c83fc 确认原有 C33 六字节选择，NPC331，城镇22/区域3，3868三选一及3869二选一。现仓 past-quest-texts.json、quest-catalog.json、past-quests.json 也明确这两个原任务、职业限制、85级、前置3867、互斥和答复分流关系：3868/0→3870、1→3871、2→3873；3869/0→3872、1→3874。现仓早已有 C33 两ID场景判断和七字节 ACK；此改动不加新 opcode 或新任务文本。

C33原实际答案与ready同角色CAS，未发奖励，重放同答案幂等且异答案拒绝；C34走现有普通交付事务；已完成的新问答 N342 flag=answer+1。旧无答案的已完成历史维持原flag=1并保留已接受/已完成分流，不猜测历史。取消只清未完成回答。其它任务、奖励和原角色条件不变。未知7字节问答布局不推断，其他现有通用C33布局不变。

运行 `dotnet run --project tests/NativeFactionQuestionMySqlRegression`，需独立空MySQL审计库。使用实际合成C33/C34分派、真实数据库CAS及当前N342投影；覆盖五种合法选择、场景、职业、等级、前置、答复范围、重复、普通领取、错误分支、过时快照、放弃和旧历史。未运行真实客户端或连接玩家库。
