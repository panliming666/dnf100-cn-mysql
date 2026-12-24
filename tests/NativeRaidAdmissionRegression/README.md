# 原版奥兹玛 / 希洛克攻坚准入与计时回归（草稿，待验证）

基于 `49db7bb8a7dccda22b21ab9d795d935abd36470b`，只新增测试，不改变生产逻辑、票价、准入条件、阶段推进或客户端报文。对应反馈 #43、#45 仍需真实客户端验证。

- 实际 `CharStore.PlanRaidTicket` / `RaidAdmission.Prepare`：普通、困难、引导/小队原票及准入目录、角色归属、锁定、人数、模式冲突、日/周次数、预览不扣票、重复和过期。使用固定合理 UTC 日期及生产次数归一化生成状态，不修改 GM 开关。
- 实际 `RaidSelection` / `PreviewEntry`：从真实内嵌地图目录选出本次票价与阶段下的首图；预览过期不推进真实战局。不凭手工构造的已付票宣称实际入场成功。
- 实际 `OzmaRun.TimerPacket` / `SiroccoRun.TimerPacket`：13 字节布局、Unix deadline、自然到期、休整与二阶段计时。合成休整仅验证计时，不表示实际通关。
- 实际 `HandleAntonOpAsync` (C656、拒绝不合法 C658、C660)、`HandleRaidSelectionAsync` (C15)、`ValidateSpecialSelectionAsync` (错误 C16 入场的付款前拒绝)：用生产 ChannelTable/PartyHub/Wire、合成未支付战局、内存流读取真正服务器响应。C660 重连的 N578/N574→N583 为现有服务端序列。
- 静态观察到当前 C658 开团先发 N583，再发 N578/N574 状态；这是待调查观察，不作为原版正确时序，也不编造成功 C658 数据。真实成功开团依赖账号歌之碎片计数数据库读取；首次 C16 合法扣票依赖真正事务。需在独立 MySQL 新 schema 中追加 C656→C658→C15→C16→C37 的实测，不能在本无 DB 用例中绕过。

运行：

```sh
dotnet run --project tests/NativeRaidAdmissionRegression/NativeRaidAdmissionRegression.csproj -c Release
```

本分支初次提交时仍未编译/执行新增用例；不声称真实客户端 GUI 计时正常，也不声称修复了无法入图的用户反馈。
