# 本机 GM 个人在售拍卖只读合同

`dotnet run --project tests/GmAuctionOwnRegression/GmAuctionOwnRegression.csproj -c Release`

直接链接生产 GmAuctionOwnRead.cs 验证请求约束、角色/账号双校验、只读标量快照、普通拍卖有效期与分页、损坏/pending 快照拒绝及数据不变。同时检查锁内纯观察的持久/内存快照不一致拒绝。生产通过只读 SELECT payload 的 PeekDocument，避免更新写入器 CAS 缓存；MySQL 实际访问未包含在这组测试中。无 DB、真实玩家或游戏操作。完整服务程序集编译、本机 Windows pipe、MySQL 读取及 UI 均是独立验收。

本机已有授权管道新增 gm-auction-own 操作，payload 必须指定 characterId（正整数）及对应 accountId，itemId 可选正 uint，page 默认 1，pageSize 默认 20 且 1–100。返回角色自己普通商品挂单，市场关闭且快照确定返回 marketEnabled=false；缺持久快照或 pending 则明确拒绝，不将未知市场误报为空。ListingId 和 Count 为十进制字符串避免 JS 精度丢失。无全服私有查询、无交易写入、不扩展远程 GM allow-list。暂未接 UI，不含摆摊或寄售。
