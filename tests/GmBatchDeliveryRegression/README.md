# GM 清单邮件数量预检

`dotnet run --project tests/GmBatchDeliveryRegression -c Release`

通过真实服务端程序集，使用合成角色、内存中的典藏币 65535 堆叠规则及实际 GmMailChunk / PlaceInBag / 批次预检函数。覆盖上限、超限、多收件人中途身份不符、指定目标、装备数量、旧超限待发批次与已发回执的重复请求。不打开真实玩家数据库、不投递邮件，不模拟 SQL 提交；实际 MySQL 投递事务和客户端领取仍待验收。
