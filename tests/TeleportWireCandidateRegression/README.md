# C237 离线兼容性候选（未启用）

本目录只核验 Gitee 固定版本的报文结构及当前城镇规则，不注册游戏 op237，不扣药、不传送、不连接数据库、不发送应答。真实客户端、同版模板、冷却以及原子性尚未确认。

参照 `nnlt/dof100service@bac49e0d7ebca38536fa16b17699d39ecea42fc0` 的独立行为核对：`Server/src/Serve100.Protocol/LocalTeleportPackets.cs`（blob 5a2e4ba8143b3f7b71b3d8f55d58c6c59f92bb79）、`Server/src/Serve100.Game/LocalTeleport.cs`（ff043fa21217db4942d5d06e87960b05678c698b）、`Server/src/Serve100.Infrastructure/Resources/LocalTeleportCatalog.cs`（745884581b5c0e023c339dd513868a65c86753b4）、`Server/src/Serve100.Host/LocalTeleportModule.cs`（bd056b13272197a3e41baf3cb86a2763d3f9f5fb）。

- Gitee 16/17 字节请求：槽 u16、模板 u32、列表 u8、城镇 u32、区域 u8、X/Y u16、可选模式 u8。列表 0；模式无或 1；且城镇不超过 255。双 32767 寻找具体原资源锚点；单 32767 拒绝。不是 13 字节社区推断。
- Gitee 成功/失败应答分别是 1 字节和 3 字节，成功后直接列表附 N23/N24。当前版本尚无原始请求/应答可对照，因此不实现应答、真实位置状态、存储或扣除。
- 已核另一版 37.9.13.0 PVF：2600014 是普通 Lv60 区域瞬移药，其他五种仅赛丽亚旅馆；旧 int data 城镇集合不能直接推导新城镇。冷却原值 10000ms。当前 38.9.12.0 未确认这些模板的同版定义，不能以旧版代替；C44 既有六种专用保护不变。旧集合只作排除候选，不能用作授权。
- 当前 TownResume 的已验证城镇/区域和剧情/可走矩形规则独立测试。即使该点合法，也不等于该药或协议在当前客户端合法。后续需要授权原版同版模板、真实报文、目标限制、原子扣除/位置/冷却更新、重放和失败不写。

执行 `dotnet run --project tests/TeleportWireCandidateRegression`。目前是候选草稿，不代表 CI 或游戏通过。
