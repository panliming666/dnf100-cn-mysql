# 本机 GM 邮件历史与个人拍卖页面回归

两项工具通过启动器当前用户的本机 PID 验证管道调用已有只读 API，远程模式不启用。每次读页面不产生写入 ticket；分页 view 仅为启动器内存中的只读导航标记，绑定 PID、页面、角色、账号和前一次实际结果。角色切换、离页、刷新均不复用分页参数。原有邮件管理/发放和远程GM维持不变。

运行：

```sh
npm ci --prefix tests/RemoteGmInventoryRegression
node tests/GmPersonalReadUiRegression/run.cjs
```

复用已锁定 jsdom 依赖，执行真实菜单、加载和渲染脚本，合成 WebView 消息。覆盖字符串精确编号、转义、无写入操作、页尾、关闭、错误、过时回包、角色切换与静态 C# 角色/远程/分页守卫。没有在真实 Windows 启动器、MySQL、玩家存档或游戏客户端运行，尚待实机验收。
