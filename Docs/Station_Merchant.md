# 空间站商人

主场景 Assets/rougetrade1_0demo.unity 已保存商人实例 SpaceStation/StationMerchant，空间站局部坐标 (-11, 1, 0)，世界坐标约 (-57.14, 5.19, 0)。编辑器 Hierarchy 搜索 StationMerchant，选中后按 F 定位。

人物基于现有 Person.cs，复用 PlayerEmployee_1 的人物数据与小人精灵，世界尺寸约 0.62 × 1.16，衣服为金黄色。具备 PersonNavigation、PersonCarry（运行时由 Person 添加）、Rigidbody2D 和 CapsuleCollider2D。当前常驻待命，没有 AIBehavior，因此不会领取玩家员工工作，也不会加入命令面板的员工切换列表。

点击商人打开现有 ShopPanel。ShopNPC.tradeDepot 指向原 Shop 上的 ShopTradeDepot，继续使用其运行时库存、资金、出货区和收货区。原 Shop 的旧人物显示、碰撞和交互组件已禁用，库存与物流配置保留。未添加右键交易菜单、走近后交互任务或商店搬运员工。

预制体：Assets/Prefber/StationMerchant.prefab。新实例需放在对应 NavigationRegion 下，设置 Person.shiper，并在 ShopNPC 中指定 tradeDepot 和 shopUIPanel；这些场景引用不保存在预制体中。myShopData 为商品模板，交易优先使用关联 depot 的运行时副本。不同商人可关联同一家店；新增独立商店需提供独立 depot。

创建入口：Tools → Trading → Create Station Merchant；只在主场景、停止 Play 时执行，已有同名实例时仅选择它。入口不会在运行时自动生成 NPC。

验证：Unity 编译成功。主场景 Play 中确认人物存活、所属区域为 SpaceStation、站位网格可通行、不会接收员工任务；通过 ExecuteEvents 派发左键 PointerClick 事件，确认打开 ShopPanel，并选中正确 depot 和运行时 Shop，depot.Ready 为 true。控制台错误 0。此验证没有进行真实鼠标点击或再次完成买卖运输测试。结束后停止 Play，场景保存了创建结果。
