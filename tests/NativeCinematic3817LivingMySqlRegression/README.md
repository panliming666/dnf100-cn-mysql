# 原版3817过场活体与会话资格回归（待 CI）

固定 Gitee bac49e0d7ebca38536fa16b17699d39ecea42fc0 的 LocalQuestCinematic.cs（4cbaf6b0d30f949566f9d53e1e375555fb0c6890）明确当前活体、已加载原场景的电影回调条件；LocalQuestMixedDungeonParents.cs（a5af03c07b1f72f26ee40896dbd6a44fba276c55）确证3494的3817、movie2123/DGN163/map91597。当前同版原DGN/房间数据吻合，91597含439–445实际敌方。仅补现3817 C33活体与当前角色条件，保留原地图、回执、后续3818、普通C39、其它过场和全部奖励。不声称客户端实际播放证明。

`dotnet run --project tests/NativeCinematic3817LivingMySqlRegression -c Release`

隔离127.0.0.1:33360、新空 dnf100_audit_YYYYMMDD_HHMMSS schema、cn100_audit 非root、MySQL8.4.13。实际服务端C16/C37/原相邻C45、先前原真实房间演员的合成死亡元组；到91597后经现有C40实际标记死亡，C33拒绝且角色/世界revision无变化，另一路活体正常3817、父尚未完成、下一3818与原重放，错房/失去当前会话对照。没有模拟原客户端、真实玩家或实际玩家攻击。此测试待首轮实际CI；失败须按真实日志校核。
