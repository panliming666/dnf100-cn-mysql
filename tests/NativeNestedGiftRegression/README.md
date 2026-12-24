# 原版自选子礼盒分类回归

`dotnet run --project tests/NativeNestedGiftRegression/NativeNestedGiftRegression.csproj -c Release`

检查实际生产 GiftCatalog.Build / CharStore.PreviewGift 及嵌入的原版资源，不构造虚假的奖池，不连接数据库。

- 原版父盒 10304847、10304848 的 0/0 类候选 10304375、10304376；10155152 的 0/0、1/0 类分别候选 10155197、10155198。真实资源中父盒都在 [equipment] 列出这些数量为 1 的子盒，四个子盒实际是 [booster selection] STK，均不是 equipment-kinds 索引中的 EQU。
- 仅分类，不改变原版等级、掉落、资格、候选、数量、绑定或活动时限。不复活已过期活动，也不处理其他未知礼盒。
- 装备页满时，消耗品页可用则正常发放；已有同类堆叠合并，满上限且无可用格则拒绝，锁定原盒、跨类、伪造选择均拒绝。原存档从未改动。既有冒险团子盒和真正的装备分类仍使用原生路径。
- 反馈表第24行未提供实际道具ID及原客户端请求，因此这里只证明具体同类型服务器逻辑缺陷，不能当作实机反馈已解决。

待真实 CI 验证；无数据库或原客户端运行。
