# 原版标准及便携增幅满耐久资格回归

Gitee 固定 bac49e0 的 Equipment-01.md（27521f90）原普通克伦特增幅、便携增幅器目标满耐且已鉴定1–4异次元属性。当前 C# 的 method1 原有 Type1–4、槽、锁、等级、成长限制仍保留；本改动只在 `ticketUse==false` 时复用已验证的 ForgeDurabilityReady，实际已知可修耐久不足则在付款/RNG前拒绝；不改变无repair元数据、旧档缺耐久默认、固定券、金币/材料/概率及其他路线。

现同版真实武器101040585（100级 rarity6，耐久48），equipment-craft 1038b546 实际 96–100价92400×2×4=739200，首级3242×1、失败权重0；非活动依赖便携490023466（原专用资格最多从+6尝试；实际EventOf=0）与固定+3券8233是不同分支（后者概率100、等级1–100）。无耐久85级项链100300079、EQU grade90已通过现版本报价专项，138600原价不改变。当前克伦特场景41/1、任务3223等原逻辑。

纯逻辑：`dotnet run -c Release --project tests/NativeAmplificationDurabilityRegression`

真实 C80/MySQL：同命令加 `-- --mysql`。只接受显式 CN100_MYSQL_CONNECTION、127.0.0.1:33360、MySQL8.4.13、独立全新空 dnf100_audit_YYYYMMDD_HHMMSS、cn100_audit。合成角色真实20B方法1请求：普通/便携×包/穿，损47或0拒绝、满48及老记录缺失合法，原Type0仍拒绝，原固定券损47仍正例，以及无repair项链原价正例。成功检查原ACK/精确扣费/道具/耐久/同一实例异次元属性和单次revision；拒绝完整角色与revision无写。不访问玩家数据、不启动监听或客户端。等待统一CI。
首次实际DB CI（51621887627）指出旧测试所用活动绑定道具490020771在活动不可用时正确拒绝。保留原EventOf=601和SupplyAvailable限制，改用现有非活动依赖便携器，以便正负测试独立于活动日期；生产代码不变。
