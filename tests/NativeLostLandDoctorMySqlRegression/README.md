# 原版遗忘之地医生任务最低等级回归（待 CI 验证）

固定 Gitee bac49e0d7ebca38536fa16b17699d39ecea42fc0，LocalLostLandQuests.cs blob d895dd97176714f2037c3082544c6a5273f47fd5 的 Talk 对当前实际岛屿与任务资格做校验，LocalQuests.cs blob a1b38024811fc75b5140b8a868b343335f3db8d7 包括最低等级。当前同版 13609 Lv45/前置13608/NPC1052，医生房11250；乔安13601及DGN4000入场最低25不同。只补13609新C33对话的原最低等级，保留当前已就绪旧C34路径；不改NPC、房间布局、怪物、任务物、EXP或其它任务。

`dotnet run --project tests/NativeLostLandDoctorMySqlRegression -c Release`

仅明确127.0.0.1:33360、新空 dnf100_audit_YYYYMMDD_HHMMSS schema、非root cn100_audit 与MySQL8.4.13。正常原任务接受后用现有合成等级编辑路径产生旧状态；真实服务端 C16/C37/C45 原DGN相邻/传送边到医生房，实际 C33错场/低级拒绝、恢复45级正常就绪和重复、C42返回、已就绪旧C34保持及13601对照。所有角色与请求均合成，不制造C39/真实玩家击杀、不连接原游戏客户端。当前尚待CI，不宣称实机验收。
