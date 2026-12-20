# 船舱列表无法出售修复

修复前在主场景 Play 复现：船舱存入测试物品 sale_ui_only 共 7 件，先点击商店商品 01，再点击船舱测试物品，Transaction.currentSelectedItemID 仍为 01。slot 预制体 Button 没有持久化点击事件，CargoDisplayUI 也没有为生成的按钮绑定 Slot.ItemOnClicked。Sell 因此查询错误物品的船舱库存并返回不足。

修复内容：

- Slot.SetupSlot 为按钮绑定选择事件，重复刷新先移除同一运行时监听再添加，避免池化导致重复绑定。优先使用明确绑定或父级的 Transaction，兼容原有查找方式。
- 船舱列表将物品来源绑定为 Cargo，商店列表绑定为 Shop。数量增加上限按选中来源计算，不再让商店较大库存扩大船舱出售数量。
- 保留 SetSelectedItemID(string) 以兼容已有调用和 Unity 事件，增加带来源的重载。
- 买卖库存失败分别显示商店可购买数量、船舱总量与可出售量，保留订单预留和禁止搬运限制。

验证：CargoTradingValidation 增加池化列表点击、来源和数量限制、通过 Transaction 建立出售订单及取消释放库存检查，全套通过，控制台错误 0。

主场景 Play 验证使用临时数据，未保存场景：商店商品 01 → 点击船舱独有商品 sale_ui_only 后 ID 正确切换；7 件库存数量上限为 7；通过场景 SellButton.onClick 建立 3 件出售订单，未提前收款。测试直接调用 PersonCarry 拾取/放货和目标区域接收接口交付后，订单完成，船舱剩余 4 件，商店新增 3 件，可选数量更新为 4；再次点商店商品并调用场景 BuyButton.onClick 成功建立购买订单。该测试验证 UI 按钮事件及交付结算，未进行真实鼠标点击或 NPC 全程寻路回归。

已停止 Play。本次未保存场景，保留用户原有场景未保存状态。
