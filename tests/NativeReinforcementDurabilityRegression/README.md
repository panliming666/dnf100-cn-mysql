# 原版普通强化满耐久资格回归

Gitee 固定 bac49e0 的 Equipment-01.md（27521f90）规定普通强化及便携强化器目标满耐久。当前 C80 method0 的 `ReinforceOrdinary` 共同路径以前未检查耐久；复用已实际验证 C430 的 known-template 规则，目标实例和槽验证之后、付款及随机之前检查。仅已知修理模板且实际耐久不足拒绝；旧档缺记录默认满耐、不明或不可修模板保持原逻辑。增幅、固定券、勋章及其它路线均不变。

实际武器模板101040585的耐久48（equipment-repair e6ef26ae），100级稀有度6。KiriUpgrade.Pvf.cs d714de71 本版普通首级材料3037×10、金币354600（百级独立表：73875×1.2×8×0.5）；PortableReinforcement.Pvf.cs 9e5fe67e 的机器490021325、首级失败率0。原 Kiri 城镇条件39/0、等级17+、任务3156和坐标不放宽。

纯逻辑：`dotnet run -c Release --project tests/NativeReinforcementDurabilityRegression`

真实 C80/MySQL：`dotnet run -c Release --project tests/NativeReinforcementDurabilityRegression -- --mysql`。仅接受显式 CN100_MYSQL_CONNECTION 指向127.0.0.1:33360、MySQL8.4.13、全新空 dnf100_audit_YYYYMMDD_HHMMSS、cn100_audit。不访问真实玩家，不启动监听或原客户端。普通/便携×背包/穿戴四组，20字节真实请求；拒绝时ACK19且全部角色存档和revision不变；正例检查原成功ACK、装备+1、耐久、实际扣费或免金币及一次CAS。提交后等待统一CI，非测试通过声明。