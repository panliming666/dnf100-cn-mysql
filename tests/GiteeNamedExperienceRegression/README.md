# 原版具名怪经验纯计算合同（未接入游戏）

固定 Gitee 对照 `bac49e0d7ebca38536fa16b17699d39ecea42fc0` 四个实际公开文本：

- `LocalDungeonNamedExperience.cs` blob `cebc4f5823d5075d2272719cbc107eff14e11a54`：仅普通奖励副本、原type<3、非dummy、无AiScriptIndex，编号50000..51000/56000..60000或可信副本明确名单分类为具名怪。
- `LocalDungeonExperienceCatalog.cs` blob `b2a4c4e959a459c256e4bd05c723ce884a08d0d8`：普通使用真实副本倍率、怪物倍率、实际难度倍率、真实故事加成；特殊副本保留自身倍率。具名原type0..2提升为type2，不改变type3。按一次十进制乘积截断、正常非零奖励至少1且饱和UInt32，再乘(type+1)并饱和。非满级使用明确等级差策略；满级使用实际资源惩罚表。
- `LocalDungeonSettlementTests.Experience.cs` blob `79887df826e2f58e3621faf05dae515d11cf385e`：实际原合成例基数256、普通难度1.3、故事100%使倍率2.6，type0为665、type3为2660。
- `LocalExperienceEventPolicy.cs` blob `dd7663319b9b88093f4ed034ee826bb3977798a6`：独立整数活动倍率1..100，将最终普通经验乘该明确倍率并饱和，未从当前代码推断倍率。

当前 C# 91bcfc4 的 `Packets.cs` blob `95d9ca89daff35a5d07bf647985a7ee5d35be17d` 已有原生 monsterexp 等级表、难度及普通等级差；具名房间源中实际出现 d86/20306 的56139、d87具名房内56137及56010，与普通62106、61191、61220等同房。不能把整个具名房间都视为具名怪。当前 `GameServer.cs` 5225–5241 的普通击杀统一×2与原分类不同，但既有×2可能属于另一明确经验策略，未作任何替换、叠加或调整。

此阶段仅新建 `GiteeNamedExperienceContract` 独立纯函数：真实怪物等级基数、所属副本及actor类型/dummy/AI信息、普通奖励判据、难度/故事倍率、最大等级及可信满级惩罚表值必须由未来实际权威调用者提供；活动倍率显式提供，不偷用当前×2。分类条件只决定是否提升type，不是实际合法击杀或发放资格。输入缺失或无效拒绝、有效零倍率不发。没有读取原PVF资源值，没有适配真实怪物身份、掉落、收益、协议、战斗或玩家存档；不接入 GameServer、没有改任意已有经验或奖励。

```sh
dotnet build tests/GiteeNamedExperienceRegression -c Release -m:1 /p:UseSharedCompilation=false
dotnet run --project tests/GiteeNamedExperienceRegression -c Release --no-build
```

仅合成输入的纯计算专项覆盖原例、具名边界与明确名单、类型/普通/特殊及排除条件、截断、等级差、明确满级惩罚、零/溢出/饱和、活动系数独立性、输入拒绝。同版实际 PVF 资源、原客户端、数据库及收益仍待验，不能把纯合同称为实际经验融合完成。
