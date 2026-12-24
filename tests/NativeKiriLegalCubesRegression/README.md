# 原版普通强化合法晶块来源回归

固定 Gitee Equipment-01.md（27521f90）普通强化使用原3037材料、金币及实际来源。当前原版 C21 赛丽亚与克伦特材料兑换通过 PlanLandMaterial 逐格核对 AllowedBagPosition；已有 C80 method0 满耐修复，但其付费晶块选择此前仅验slot>=3、锁及唯一性，显式材料来源也未核合法格。当前原版3037固定367（CharStore.FixedCubeSlot），GetInventory旧错位slot10不会自动归格（只处理>=369固定项）。本提交仅付费 method0 对显式来源及自动候选应用原 AllowedBagPosition，不改变合法固定格/先选中后固定排序、锁、重复、价格、原成功率、保护券或其它路线。

真实目标101040585 Lv100 rarity6，耐久48，原首级费用354600、3037×10、失败0。纯回归 `dotnet run -c Release --project tests/NativeKiriLegalCubesRegression`；真实C80/MySQL同命令加 `-- --mysql`。

合成隔离角色验证错误slot10可否实际保存并保持；真实20B C80显式非法/自动只有非法/合法不足/显式非法且有合法等拒绝，全部状态与revision不变；自动混合和显式合法367混合只扣合法10个、错位100个全保留、真实ACK/金币/属性/耐久/一次CAS，最后合法正例用于清理合成异常库存。仅专用127.0.0.1:33360、MySQL8.4.13、空 dnf100_audit_YYYYMMDD_HHMMSS、cn100_audit 及显式 CN100_MYSQL_CONNECTION。不宣称玩家实际异常可达或原版客户端成功；未启动监听。待统一CI。