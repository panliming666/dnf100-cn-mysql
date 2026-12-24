# 黑鸦之境原版单人 C1853 冷却重置时机（测试先行）

固定基线 C# `ff214edf57a9108ec4c4646b13cf1b6cb2bb97e4`，对照 Gitee 官方 !22 新提交 `91e38f0ca026c953fff60fcd6e84293a81d5ce63`（父 bac49e0），仅以其真实行为证据作独立回归，不复制实现、不修改生产或真实角色。

- Gitee `LocalBlackCrow.cs` 076d1a0dd1b10e8e499f512e662d19a6367619c0 明确成品服 20261222-002751 单人波西亚房在本房首次 C39 前已有 S1853 成功，普通组队则仍须清房；模式0、6各一次。其 `BlackCrowTests.cs` 4018908c4905affbabe2b7d0a80417825c20816c 新证单人未清可使用、清房后不重复。
- 当前 `GameServer.CrowRescue.cs` b886c4f5d3032ebc8d464764192d99cd76580b42 的 C1853 现无区别要求清房；`BlackCrowRun.Rescue.cs` 721e018cde4a5ad456739940f1ee322ef8658c0b 已有实际 mode0/6、(10,1)、限时及每角色一次约束。保留当前本版失败码及成功 ACK，不套用另一版本的其他报文。
- 当前 `BlackCrowRoutes.Pvf.cs` cb9fd39a2099062bc1594f569e4770e80956e532 两模式共享有向原图，实际合法 (0,1)→(1,2)→(3,2)→(3,1)→(6,2)→(8,2)→(8,1)→(9,1)→(10,1)，按真实生产入场选择的 maze 取 map。当前 `exile-blackcrow-rooms.json` 563a09d07a1e0ca38e29503f9ae48c63f0e74922 的 solo 100003924/100003959/100003994 与 party 100001864/100002089/100002124 均有实际敌人，并未造房间或怪物。

实际测试使用仅本次隔离 MySQL8.4.13 空库合成账号、真实 paid solo C1851→C16、双角色普通模式C16生产fan-out、原C37/C39/C45邻接/有向门，波西亚房首次真实加载后、任何当前房死亡之前尝试空 C1853；另测错房、未加载、错误body、死者、重复及实际普通组队未清/已清。每次 C1853 都比较真实世界版本与隔离数据库角色、非本次资产写入无变化，不发奖励。若旧版本首个合法 solo 请求失败，仍验证原有清房后首次允许、重复拒绝；首个 intended 断言保留失败。

```sh
dotnet run --project tests/NativeBlackCrowSoloSkillResetMySqlRegression/NativeBlackCrowSoloSkillResetMySqlRegression.csproj -c Release
```

必须明确提供 `CN100_MYSQL_CONNECTION`，127.0.0.1:33360 / dnf100_audit_YYYYMMDD_HHMMSS / cn100_audit，仅空库；不连接玩家库、不启动真实网络/客户端。本提交尚未实际运行，需在独立免费CI中确认真实红测，生产修复另行批准。
