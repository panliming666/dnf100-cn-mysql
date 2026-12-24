# 原版 GM 主线只读候选预览（内部第一阶段）

固定 Gitee 行为参考：`bac49e0d7ebca38536fa16b17699d39ecea42fc0` 的 `LocalGmMainQuests.cs`（ecec05210fa02ad79901f96997e35d2911dfd1f5）、`GmWebMainQuests.cs`（66ed7769c3c8886a7e640372d5685f7a35029e3b）、`LocalPastQuests.cs`（ca09f625ef01cb5d79d4ccc31206ceead508aec6）。只作原规则行为对照，不复制其源码。

当前双资源 `past-quests.json`（622432cf0a97ad399bd2f1d886b05739189b0034）1022条和 `quest-catalog.json`（f83c616e58d5e4420dc99a570ab70f9826e0999b）全部有对应ID；其中946项顶层主线、76项子任务。本阶段只计算明确初始化、完成引导且至少Lv2的角色，等级范围含当前等级；同版两套目录的等级、目标、职业、前置OR/AND组、冲突、实际子树和原生隐含资格共同约束。当前9项未列在父任务Children列表的孤立子项不自动纳入。未知互斥路线、问答依赖、专用转职/觉醒、装备槽、账号共享、活动及未核特殊资格排除，保守输出候选而非声称可执行完成计划；未引入原 Gitee 的默认问答选择或额外职业阶段例外。

独立内部纯函数 `PastQuests.GmMainlinePreview`，只读现有合成状态，返回资格、候选数量和排序ID，不生成写入token，不处理真实角色、经验、金币、物品、转职、觉醒、技能或SP，不调用 `SkipPastQuests` 或等级范围GM写操作。**尚未接入GM API、HTTPS、管道或游戏原生协议，没有新增权限。** Existing ordinary gameplay `PastQuests.Plan` and `SkipPastQuests` remain unchanged.

```sh
dotnet build tests/GmMainlinePreviewRegression -c Release -m:1 /p:UseSharedCompilation=false
dotnet run --project tests/GmMainlinePreviewRegression -c Release --no-build
```

只用合成角色和真实嵌入目录，验证初始化、引导、Lv2、等级含当前、父子树、已有标记不重复、隐藏条件、未确认问答/职业条件、纯函数不改存档和不发token。未连接实际数据库、客户端或线上GM，待实际CI结果。
