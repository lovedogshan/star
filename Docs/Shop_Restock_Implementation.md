# 商店补货实现记录

日期：2026-12-10。

新增补货配置、固定策略、执行器、环境数据与时间接口、交付接口，以及滚动成交统计。主场景的 ShopTradeDepot 绑定 StationRestock.asset，沿用当前商品与开局 93 件库存，自动补货目标 93、最多每次 50、间隔 300 秒。首轮不会开局立即发货。

未结束购买（包括取消退货）计入补货占位；扩展的 NPC 运输可报告在途数量。库存变化合并刷新当前商店列表。正常完成的买卖记录统计，取消不计成交；NPC 供货到货入口统一登记库存和统计，定时补货不构成 NPC 供货。已存在的商店 UI 临时展示副本添加了释放处理，避免补货刷新引起对象累积。

动态策略尚未设置游戏公式：第一版使用固定规则。星区安全数据默认为不可用；以后在 GetContext 提供实际数据，再由 Evaluate 返回动态数量及间隔。详细配置和接口说明位于 Assets/Script/Shopscript/Restock/README.md。

## 验证

- 实际补货、统计与 ShopTradeDepot 源码隔离运行：40 项断言通过。Unity 生命周期、时间及外部 TraderManager 使用替身；覆盖计时、暂停、商品目标、购买占位、在途占位、动态环境/数量/间隔、重算、异常回退、去重、统计过期、多商店隔离、金额不变及溢出。
- 运行时程序集与编辑器程序集通过 Unity 安装目录 Roslyn 编译器检查，输出到 Temp/ShopRestockValidation，不覆盖编辑器当前加载的程序集。
- 运行时仍有项目既有五项警告（Cabin 成员隐藏、TaskController/Biology/Construction 未使用字段）；新模块没有新增编译警告。
- 编辑器真实组件用例新增到 Tools → Trading → Run Shop Restock Checks；现有交易检查增加完成/退货统计断言。

证据文件：Temp/ShopRestockValidation/logic-results.txt、runtime-compile.txt、editor-compile.txt。

本次未执行 Unity 场景运行回归，不将编译和隔离测试视为主场景实测。完整存档、动态经济公式、实际 NPC 供货任务仍需后续系统接入。
