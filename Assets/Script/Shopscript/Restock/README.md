# 商店补货

## 模块职责

按商品安排商店补货。第一版使用固定策略并直接增加商店运行时库存；支持替换动态策略、环境数据、游戏时钟和实际运输交付。补货不修改商人现金。

## 核心数据流

ShopTradeDepot.restockProfile → ShopRestockController → GetContext → Evaluate → 校验数量与间隔 → IShopRestockDelivery.TryRequest。

主场景 Shop 物体已绑定 StationRestock.asset。运行时自动创建补货控制器。商品配置采用已有库存商品，目标 93、每周期最多 50、间隔 300 个受 Time.timeScale 影响的秒。首次启动等待完整周期。修改配置资产中的 Products 可增加商品、调整目标、数量和间隔；新增商店在 ShopTradeDepot 的 Restock Profile 字段绑定自己的配置即可。

## 开发设计硬锁

- 只修改 ShopTradeDepot.shop 的运行时副本，配置资产不充当运行时库存。
- 购买后实际生成和搬运的规则不变；定期补货不在出货区生成实体。
- 当前库存、未结束购买订单原数量、在途供货共同占用自动补货目标。正常购买、货损待处理及退货订单均保留占位，结束后释放。
- 策略是纯计算，不修改库存、订单或资金；执行器使用权威库存和预留再次限制补货。
- 负补货量按零处理，非法间隔回退配置并至少间隔一秒；库存超过目标不删除库存。
- 关闭 UI 不停止补货；暂停停止计时，加速同步加速；错过多周期只执行一轮，不集中追补。
- 只有已完成且结算成功的订单计成交；取消及退货不计成交。NPC 必须实际到货后登记。定期补货不计 NPC 供货。
- 每个商店独立计时、库存、统计和交付去重；同一商店的交付 ID 会话内不得复用。

## Interfaces

- `IShopRestockPolicy.Evaluate(RestockContext)`：返回 AddQuantity 与 NextIntervalSeconds。自定义策略可写为实现该接口的 ScriptableObject，并绑定 Profile.Policy；留空使用 FixedRestockPolicy。
- `IShopRestockContextProvider.GetContext(...)`：提供安全等级及近期交易等上下文。组件可绑定 Controller.Context Provider Component，也可通过 SetServices 注入。默认 HasSecurityLevel=false，不把默认零当成危险星区。真实库存和预留由执行器重新读取，扩展不能覆盖。
- `IShopRestockClock.Now`：单调递增的游戏时间。默认使用 Time.timeAsDouble；接入统一时钟可用 SetServices。切换时间源会重建周期，统计也必须使用同一时间域，已有历史需迁移或重新开始会话。
- `IShopRestockDelivery.GetPendingQuantity/TryRequest`：默认直接调用 TryApplyRestock；以后可创建供货任务，在途数量须立即可查询，任务结束或失败须移除占位。任务实际到达时调用 RecordNpcSupplyReceived，不能请求时和到达时各加一次库存。
- `ShopTradeDepot.RecordNpcSupplyReceived(id, product, count)`：统一执行实际到货入库及 NPC 供货统计；同一交付 ID 不可通过其他入库入口再次使用。
- `ShopTradeDepot.RecordTradeCompleted(order)`：仅接受本商店 Completed 订单；TraderManager 完成订单时调用，订单 ID 去重。
- `ShopRestockController.RequestReevaluation()`：重算下一周期，不立即增加库存。普通环境变化默认等到下次到期再计算。
- `ShopRestockController.GetNextRestockTime(itemId)`：查询当前安排的时间；无配置返回正无穷。Inspector 修改商品列表后可通过 SetServices 重建运行中计划，或下次进入 Play 生效。
- `ShopEconomyLedger.Snapshot(...)`：按配置窗口查询玩家购买、出售和 NPC 供货数量；事件明细滚动清理，去重 ID 会话内保留。
- `ShopTradeDepot.StockChanged`：库存变更按帧合并通知，仅当前打开商店的列表刷新。

## Dependencies

- ShopTradeDepot、Shop 和 item：库存及商品定义。
- TraderManager、CargoTradeOrder：活动购买数量、真实成交事件。
- ShopDisplayUI、ShopListUI：显示补货后的库存；展示副本按刷新/销毁释放。
- Unity Time：默认游戏时间；不依赖当前 Timesystem 的日历推进。

## 存档接入边界

本模块与现有订单系统一致，当前是会话内运行状态，尚未新增完整存读档。将来存档须一起保存商品周期 LastCycle/NextDue、活动供货请求、统计窗口事件及去重 ID，并映射至恢复后的统一时间轴；不可只恢复库存后重新执行旧供货。不能把当前 SetServices 当成存档恢复接口。

## 验证

Unity 菜单 Tools → Trading → Run Shop Restock Checks；交易集成菜单 Tools → Hauling → Run Cargo Trading Checks 包含购买占位、成交记录和退货不计成交的用例。

当次运行结果及执行限制记录在项目 Docs/Shop_Restock_Implementation.md。当前 README 中规则不依赖该报告生效。
