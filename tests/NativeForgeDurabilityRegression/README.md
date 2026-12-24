# 原版锻造满耐久资格回归

Gitee 固定 bac49e0 的 Equipment-01.md（27521f90）确认普通/便携锻造的满耐久资格。当前版本 C430 的真实模板101040585在 equipment-meta（232d3b00）、equipment-repair（e6ef26ae；151200、105、48）、weapon-craft-cn（d333b471；105,0,0,0,0,0）都有记录；首级确定成功，普通材料3326实价71（96–100级独立稀有度表：51×1.4截断），便携炉490021327消耗1件。

仅在 C430 已验证目标实例及槽后、扣料和随机之前核对实际耐久。沿用当前 GetDurabilityFor 的无记录默认满耐及上限截断，不改变缺少 repair 元数据的原规则；实际0或47不扣材料、不写存档。普通与便携炉、背包与穿戴四组合。没有修改其他装备操作、概率、价格或协议。

纯逻辑：`dotnet run -c Release --project tests/NativeForgeDurabilityRegression`

实际 C430/MySQL：`dotnet run -c Release --project tests/NativeForgeDurabilityRegression -- --mysql`（仅接受 CN100_MYSQL_CONNECTION 指向127.0.0.1:33360，MySQL8.4.13，全新空 dnf100_audit_YYYYMMDD_HHMMSS、cn100_audit）。合成角色的真实14字节请求、拒绝ACK和持久化不变，满耐/缺旧记录成功ACK与材料一次CAS。无真实客户端/监听，也不访问玩家资料。提交时等待统一验证，不是通过声明。