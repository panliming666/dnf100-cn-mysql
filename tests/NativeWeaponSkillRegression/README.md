# 原版任务武器技能要求回归

Gitee 固定 bac49e0d7ebca38536fa16b17699d39ecea42fc0 的实际 `Docs/Modules/Assets-01.md` blob c8fa9b60a3005e22111c1557b2719c280ffbd7dd，明确任务3198/3145这些武器的完整技能佩戴限制。当前 C# 3a80e84 的 `equipment-meta.json.gz` blob 232d3b002d535c121039b42a251a81a2069b78b1、`wear-sale.json.gz` blob 92734eb0c0187bc4fc62ca05dbca5252f5edd2ae 实际精确匹配等级/部位；`WeaponRules.Pvf.cs` 当前的职类mask也是130/1288/64，但六件的旧光剑标志列为0；实际 `all-job-skills.json` 与 `initial-job-skills.json` 核对这些技能 ID、职业及正确分支从1级授予。

| 精确模板 | 最低等级 | 允许职业原mask | 佩戴技能 |
|---|---:|---|---:|
| 102030225 / 402030091 | 25 / 5 | 1、7 | 34 |
| 106040148 / 106040494 | 25 / 5 | 3、8、10 | 91 |
| 109040035 / 409040106 | 25 / 5 | 6 | 83 |
| 102030227 | 35 | 1、7 | 34 |
| 106040150 | 35 | 3、8、10 | 91 |
| 109040037 | 35 | 6 | 83 |

新增三件任务3258向量：Gitee 固定 bac49e0 实际 `Server/src/Serve100.Game/LocalQuestRewardWeapons.cs` 378c4a293a4f289ff03e0d6dc76a0ec68bff4472。当前 C# 2dfa51f 实际 `quest-rewards.json.gz` 4dedd8123891b01720a86eb464bfce81cffe6690 的 Lv36 任务 Fix 表匹配三件35级装备；`equipment-meta`、`wear-sale` 及 `WeaponRules.Pvf.cs` 88fa59599e4811a78845aeb4d786e9b07d94c592 的三个职业掩码一致。实际 QuestRewards.Resolve 验证七组原职业/分支在有技能、无技能下同一奖励，不限制原领取。

只补九件准确模板的已学正等级检查，继续走原有 C19、职业、等级、达人契约、独立实例移动和原角色 CAS。旧光剑101040193（Job0/9技能33或11技能95）已有原规则，不改，邻近其他模板不推断同一武器族的条件；不修改获取、背包/仓库移动、不强制卸下、不新增技能或修改原数据表，不新增协议。已佩戴旧实例仍能合法脱下。

```sh
dotnet run --project tests/NativeWeaponSkillRegression/NativeWeaponSkillRegression.csproj -c Release
dotnet run --project tests/NativeWeaponSkillRegression/NativeWeaponSkillRegression.csproj -c Release -- --mysql
```

无参数直接调用现有实际 WeaponRules、真实等级目录及职业初始技能定义。--mysql 额外使用实际 C19 DispatchCoreAsync 的28B请求和原 ACK，分别保存九件合成实例，确认缺技能不写角色/世界revision，正确职业技能后的一次持久穿戴保留独立实例耐久及金币，旧无技能存量仍可脱下。仅允许 127.0.0.1:33360、MySQL8.4.13、独立全新空库 dnf100_audit_YYYYMMDD_HHMMSS、cn100_audit 与显式 CN100_MYSQL_CONNECTION，不重置现存库。没有玩家存档、监听器或真实客户端验收。
