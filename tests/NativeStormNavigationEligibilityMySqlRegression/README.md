# 原版风暴航路导航任务新就绪资格回归（待 CI）

Gitee 固定 bac49e0d7ebca38536fa16b17699d39ecea42fc0 的 LocalQuests.cs blob a1b38024811fc75b5140b8a868b343335f3db8d7，原 StormLaneNavigation 12196 的当前任务资格包含最低等级与前置，并仅在比拉谢尔号原生场景触发。当前同版任务目录12196 Min96、Previous12122；原通讯器10312154登船只需真实12121与Lv96。限定新12196就绪写入检查自身真实等级和前置，已就绪旧状态（含后续丢失资格）、原重置、原C34和其它SetWisdomReady不变，不改报文或导航资源。

`dotnet run --project tests/NativeStormNavigationEligibilityMySqlRegression -c Release`

显式本机127.0.0.1:33360、全新空 dnf100_audit_YYYYMMDD_HHMMSS schema、cn100_audit 非root MySQL8.4.13。实际原任务接受、现有合成角色撤销12122、真实C44登船、C33拒绝与原行/实际世界版本不变、恢复前置后保留原3000ms冷却下合法C44及C33就绪/重放、错场、95级不可上船；不构造低级登船状态。测试仅生产服务端和隔离数据库，不连接真实玩家或原客户端，当前待CI。
