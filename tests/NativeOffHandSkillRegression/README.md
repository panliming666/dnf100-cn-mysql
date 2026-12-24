# 原版流浪武士副武器资格回归

固定 Gitee bac49e0 的 Equipment-02.md（437a79a1）记录了客户端 C19 list3/slot24 实测光剑401040099及原版技能251与95资格。当前客户端工程同样资源：`vagabond-lightsabers.json`(5a385866)、`equipment-meta.json.gz`(232d3b00)、`all-job-skills.json`(88fc139f)、`initial-job-skills.json`(ed772037)。正常 job11/branch4 初始赠送两个 Lv1 被动，本补丁不自动赋技能，也不改变主武器、强化、属性与耐久规则。

独立纯回归：
`dotnet run -c Release --project tests/NativeOffHandSkillRegression`

实际 C19 派发及独立 MySQL 事务回归：
`dotnet run -c Release --project tests/NativeOffHandSkillRegression -- --mysql`

后者只接受显式 CN100_MYSQL_CONNECTION、127.0.0.1:33360、cn100_audit、MySQL8.4.13、全新空 dnf100_audit_YYYYMMDD_HHMMSS。每项使用合成角色，不读取真实玩家数据，不启动网络监听或原版客户端。纯回归核对真实资源、技能0/缺失、职业/转职/觉醒编码、等级/非光剑及主手；DB 回归发送真实28B C19，核对四种拒绝无写，主手老规则，副手一次事务与耐久保留，旧副手缺技能仍可卸下。提交时等待协调验证，非实际通过声明。