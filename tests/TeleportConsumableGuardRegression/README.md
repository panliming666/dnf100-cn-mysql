# 瞬移药普通消耗保护

本机用户授权的2021-10-13 Script.pvf（客户端37.9.13.0）原始STK中，六种道具2600014、490701707、2749064、2680443、2680728、2680784均为 `[stackable type]` 的 teleport potion。2600014原先已受到通用C44保护；其余五种补齐同一保护，不改其他道具。此修复不实现C237、目的地选择、冷却、跨区或地图传送，不代表已修复瞬移功能。

```sh
dotnet run --project tests/TeleportConsumableGuardRegression -c Release
```

测试使用合成CharRow与刻意未初始化的CharStore，绝不连接数据库。基线仅当真正抵达既有持久化锁之前才抛可识别ArgumentNullException；修复后六种药应在提交之前拒绝，保留原存档文本、堆栈及冷却；普通恢复药仍正常到达原保存边界。可通过 `-p:FreshRootDll=/path/to/FreshRoot.dll` 指定已构建DLL对比红绿，随其所需依赖。未测试真实MySQL扣款或真实客户端。

本草稿尚未完成绿测和全量生产编译；不得将本次保存草稿作为C237或瞬移功能验证通过的依据。
