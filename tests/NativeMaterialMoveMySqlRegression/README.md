# 原生 C19 普通材料拖动合堆专项

只允许 CI 新建空合成 schema、127.0.0.1:33360、专用 cn100_audit 用户；需要带本次 GITHUB_RUN_ID-GITHUB_RUN_ATTEMPT 标记的隔离 mysql 容器，真实 SQL fault 使用同一隔离容器的临时 trigger，不增应用权限。本程序不启动网络服务、不使用真实玩家或客户端。

- 同包 count0 原始 ACK 实际转移数量、余量、容量、锁、未知属性保持原流程。
- 个人仓/账号仓显式合法空槽单目标合并、整笔装不下退回原槽、权威 ACK 槽和数量、N13 及现有已接任务 N561。
- 原版 v5 用户提供归档 SHA256 `36e75c5bbdc46bedee17cbba8add56930ec037e1f79b55e6ccd7d4b3ac93f0f4`；0013 文本 SHA256 `ffec679a562dea0bc83fc61723455cf38783382c32208961a9c7c128387b5bef`。仅参考已证行为，原始源码和资产未复制。

运行：
```sh
dotnet build tests/NativeMaterialMoveMySqlRegression -c Release -m:1 /p:UseSharedCompilation=false
dotnet run --project tests/NativeMaterialMoveMySqlRegression -c Release --no-build
```
待 CI 实测，不表示客户端验收。
