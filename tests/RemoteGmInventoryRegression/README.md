# 网页 GM 只读容器回归

从仓库根目录运行（Node.js 20+）：

```sh
cd tests/RemoteGmInventoryRegression
npm ci
npm test
```

测试通过 jsdom 执行实际发布的 GM HTML、JavaScript，并模拟已授权会话与 `gm-panel` 查询。覆盖背包/穿戴/个人仓库/账号金库、原始格位、过滤、保护状态、空容器、换角、延迟回执、会话失效等。会话请求依然走原有客户端 CSRF 头及同源设置；无任何写操作、真实玩家数据、真实网络或数据库。该测试不是实际浏览器渲染验收。
