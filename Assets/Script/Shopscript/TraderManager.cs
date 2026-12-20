using System;
using System.Collections.Generic;
using UnityEngine;

public enum TransactionResult
{
    Success, NotEnoughCurrency, NotEnoughInventorySpace, ItemNotAvailable, InvalidTransaction,
    OrderCreated, DepotNotConfigured
}

public class TraderManager : MonoBehaviour
{
    public static TraderManager Instance { get; private set; }
    [Tooltip("旧资产仅供物品定义查找，不再作为可写库存")]
    public Inventory playerCargo;
    public ShipCargoHold playerHold;
    public Shop currentShop;
    public ShopTradeDepot currentDepot;
    public List<item> itemDatabase = new List<item>();
    public event Action<TransactionResult> OnTransactionCompleted;
    public event Action OrdersChanged;
    private readonly List<CargoTradeOrder> orders = new List<CargoTradeOrder>();
    public IReadOnlyList<CargoTradeOrder> Orders => orders;
    public string LastReason { get; private set; }
    public ShipCargoHold PlayerHold => playerHold ? playerHold : ShipCargoHold.PlayerHold;
    private void Awake()
    {
        if (Instance && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        if (!GetComponent<CargoTransportSystem>()) gameObject.AddComponent<CargoTransportSystem>();
    }
    private void OnDestroy() { if (Instance == this) Instance = null; }
    private void LateUpdate()
    {
        int count = orders.Count;
        for (int i = 0; i < count; i++) orders[i].ReviewPendingChanges();
    }
    public void SetShop(ShopTradeDepot depot)
    { currentDepot = depot; currentShop = depot ? depot.shop : null; RefreshViews(); }
    public TransactionResult BuyItem(string id, int count) => CreateOrder(id, count, CargoTradeDirection.Buy);
    public TransactionResult SellItem(string id, int count) => CreateOrder(id, count, CargoTradeDirection.Sell);
    private TransactionResult Fail(TransactionResult result, string reason) { LastReason = reason; OrdersChanged?.Invoke(); return result; }
    private TransactionResult CreateOrder(string id, int count, CargoTradeDirection direction)
    {
        LastReason = null;
        if (count <= 0 || string.IsNullOrWhiteSpace(id)) return Fail(TransactionResult.InvalidTransaction, "数量必须为正整数");
        ShipCargoHold hold = PlayerHold;
        ShopTradeDepot depot = currentDepot;
        if (!hold || !depot || !depot.Ready || currentShop != depot.shop)
            return Fail(TransactionResult.DepotNotConfigured, "请先配置并选择商店出货区、收货区和飞船货舱");
        if (hold.ship && !hold.ship.IsDocked)
            return Fail(TransactionResult.InvalidTransaction, "飞船必须先停靠，才能建立装卸交易订单");
        item definition = GetItemData(id);
        if (!definition || (direction == CargoTradeDirection.Buy ? !definition.isBuyable : !definition.isSellable))
            return Fail(TransactionResult.ItemNotAvailable, "该物品不允许交易");
        float price = (definition.basePrice > 0 ? definition.basePrice : definition.price) * count;
        if (price < 0 || float.IsNaN(price) || float.IsInfinity(price)) return Fail(TransactionResult.InvalidTransaction, "物品价格无效");
        var order = new CargoTradeOrder(this, direction, definition, count, price, hold, depot);
        CargoInventoryArea destination = direction == CargoTradeDirection.Buy ? (CargoInventoryArea)hold : depot.receivingArea;
        if (direction == CargoTradeDirection.Buy && depot.Stock(id) < count)
            return Fail(TransactionResult.ItemNotAvailable, $"商店库存不足：需要 {count} 件，可购买 {depot.Stock(id)} 件");
        if (direction == CargoTradeDirection.Sell && hold.Available(id) < count)
            return Fail(TransactionResult.ItemNotAvailable,
                $"船舱可出售数量不足：需要 {count} 件，船舱共有 {hold.Total(id)} 件，可出售 {hold.Available(id)} 件。禁止搬运或已被订单锁定的货物暂不能出售");
        if (direction == CargoTradeDirection.Buy ? currency.Available < price : depot.money - depot.ReservedMoney < price)
            return Fail(TransactionResult.NotEnoughCurrency, "买方可用资金不足");
        if (!destination.TryReserve(definition, id, definition.unitMass, definition.stackLimit, count, order, out var delivery))
            return Fail(TransactionResult.NotEnoughInventorySpace, "目标区域件数、重量、堆叠空间或物品过滤不满足要求");
        order.DeliverySpace = delivery;
        if (direction == CargoTradeDirection.Buy)
        {
            if (!depot.outputArea.TryReserve(definition, id, definition.unitMass, definition.stackLimit, count, order, out var output))
            { delivery.Dispose(); return Fail(TransactionResult.NotEnoughInventorySpace, "商店出货区空间不足"); }
            if (!currency.TryReserve(order.Id, price)) { output.Dispose(); delivery.Dispose(); return Fail(TransactionResult.NotEnoughCurrency, "资金预留失败"); }
            CargoCrate2D stack = Instantiate(depot.cargoPrefab, depot.outputArea.AccessPosition, Quaternion.identity);
            stack.itemData = definition; stack.quantity = count; stack.SetRegion(depot.outputArea.Region);
            stack.SetForbidden(false); order.Lock(stack, count);
            if (!depot.outputArea.TryDeposit(stack, output))
            {
                currency.ReleaseReservation(order.Id); output.Dispose(); delivery.Dispose();
                if (Application.isPlaying) Destroy(stack.gameObject); else DestroyImmediate(stack.gameObject);
                return Fail(TransactionResult.InvalidTransaction, "出货区备货失败，订单未建立");
            }
            output.Dispose();
            order.ReturnSpace = depot.outputArea.ReserveReturn(order);
            depot.RemoveStock(id, count);
        }
        else
        {
            int remaining = count;
            foreach (CargoCrate2D stack in hold.Stacks)
            {
                if (remaining <= 0) break;
                if (!stack || stack.ItemId != id || !stack.IsAvailable) continue;
                int amount = Mathf.Min(remaining, stack.quantity); order.Lock(stack, amount); remaining -= amount;
            }
            order.ReturnSpace = hold.ReserveReturn(order);
            depot.ReservedMoney += price;
        }
        orders.Add(order); LastReason = "订单已建立，实际交齐后结算"; NotifyOrdersChanged(); RefreshViews();
        return TransactionResult.OrderCreated;
    }
    public void NotifyOrdersChanged()
    {
        OrdersChanged?.Invoke(); InventoryManage.RefreshItem();
        foreach (var selector in FindObjectsOfType<SelectionManager>())
            if (selector.CargoArea) selector.SelectArea(selector.CargoArea);
    }
    public void CompleteOrder(CargoTradeOrder order)
    {
        if (order == null || order.State != CargoTradeState.Completed) return;
        if (order.Depot) order.Depot.RecordTradeCompleted(order);
        NotifyOrdersChanged(); RefreshViews(); OnTransactionCompleted?.Invoke(TransactionResult.Success);
    }
    public int GetPendingPurchaseQuantity(ShopTradeDepot depot, string itemId)
    {
        long count = 0;
        foreach (var order in orders)
            if (order.IsActive && order.Direction == CargoTradeDirection.Buy && order.Depot == depot &&
                order.Item && order.Item.itemID == itemId) count += order.Quantity;
        return (int)Math.Min(int.MaxValue, count);
    }
    public void NotifyShopStockChanged(ShopTradeDepot depot)
    {
        if (!depot || currentDepot != depot || currentShop != depot.shop) return;
        foreach (var view in FindObjectsOfType<ShopDisplayUI>()) view.Refresh();
        foreach (var view in FindObjectsOfType<ShopListUI>()) view.Refresh();
    }
    private void RefreshViews()
    {
        InventoryManage.RefreshItem();
        foreach (var view in FindObjectsOfType<ShopDisplayUI>()) view.Refresh();
        foreach (var view in FindObjectsOfType<ShopListUI>()) view.Refresh();
    }
    public bool HasPendingOrders(DockableShip2D ship)
    {
        foreach (var order in orders) if (order.IsActive && order.Hold && order.Hold.ship == ship) return true;
        return false;
    }
    public item GetItemData(string id)
    {
        if (currentShop)
            foreach (var entry in currentShop.itemList) if (entry != null && entry.itemData && entry.itemData.itemID == id) return entry.itemData;
        if (PlayerHold)
            foreach (var stack in PlayerHold.Stacks) if (stack && stack.ItemId == id && stack.itemData) return stack.itemData;
        if (playerCargo)
            foreach (var entry in playerCargo.itemList) if (entry != null && entry.itemData && entry.itemData.itemID == id) return entry.itemData;
        return itemDatabase.Find(it => it && it.itemID == id);
    }
    public float GetPlayerCurrency() => currency.Available;
    public Dictionary<string, int> GetPlayerInventory() => PlayerHold ? PlayerHold.Snapshot() : new Dictionary<string, int>();
}
