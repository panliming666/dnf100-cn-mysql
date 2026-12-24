# 暗精灵警备队员终场哑元回归

`dotnet run --project tests/StoryDummyRegression -c Release`

使用真实服务端的冻结路由与 N29 怪物目录，以及原生 C39 scene actor / C37 story room 处理函数；测试全程使用合成当前角色、内存流和无数据库 GameServer。

仅对任务3265 / 地下城154 / 最终层70174 的原生 actor（417，code109012352）有效且明确的 reason=7 销毁报告保存场景证据；普通 reason=0 战斗由原处理路径负责。测试覆盖截断、非该角色/任务/房间/演员、未入场、角色死亡、重复及再次入场；不构造假击杀、奖励或跳过关卡。已就绪任务 fixture 用来测试 N38 后真实 C37 路径发出的单一 N31，不是假称数据库写入。原客户端报文及真实 MySQL 持久化仍须验收。
