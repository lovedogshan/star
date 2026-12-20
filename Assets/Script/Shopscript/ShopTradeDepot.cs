using System.Collections.Generic;
using UnityEngine;

/// <summary>Separate physical output/receipt buffers; Shop remains the shop's unmaterialized stock.</summary>
public sealed class ShopTradeDepot : MonoBehaviour
{
    public Shop shop;
    public CargoInventoryArea outputArea;
    public CargoInventoryArea receivingArea;
    public CargoCrate2D cargoPrefab;
    public ShopRestockProfile restockProfile;
    [Min(0)] public float money = 100000;
    public float ReservedMoney { get; internal set; }
    public static readonly List<ShopTradeDepot> Active = new List<ShopTradeDepot>();
    public event System.Action StockChanged;
    public ShopEconomyLedger Economy { get; } = new ShopEconomyLedger();
    private readonly HashSet<string> restockDeliveries = new HashSet<string>();
    private bool stockNotificationPending;
    public double EconomyTime => GetComponent<ShopRestockController>() is ShopRestockController controller
        ? controller.GameTime : Time.timeAsDouble;
    private void Awake()
    {
        if (shop) shop = Instantiate(shop);
        if (restockProfile)
        {
            var controller = GetComponent<ShopRestockController>();
            if (!controller) controller = gameObject.AddComponent<ShopRestockController>();
            controller.profile = restockProfile;
        }
    }
    private void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
    private void OnDisable() { Active.Remove(this); }
    private void LateUpdate()
    {
        if (!stockNotificationPending) return;
        stockNotificationPending = false;
        StockChanged?.Invoke();
        if (TraderManager.Instance) TraderManager.Instance.NotifyShopStockChanged(this);
    }
    public int Stock(string id)
    {
        long result = 0;
        if (shop) foreach (var entry in shop.itemList) if (entry != null && entry.itemData && entry.itemData.itemID == id) result += entry.count;
        return (int)System.Math.Min(int.MaxValue, System.Math.Max(0L, result));
    }
    public void AddStock(item definition, int count)
    {
        TryAddStock(definition, count);
    }
    private bool TryAddStock(item definition, int count)
    {
        if (!shop || !definition || string.IsNullOrWhiteSpace(definition.itemID) || count <= 0 ||
            (long)Stock(definition.itemID) + count > int.MaxValue) return false;
        var entry = shop.itemList.Find(e => e != null && e.itemData && e.itemData.itemID == definition.itemID);
        if (entry == null) shop.itemList.Add(new InventoryEntry { itemData = definition, count = count });
        else entry.count += count;
        stockNotificationPending = true;
        return true;
    }
    public bool TryApplyRestock(string deliveryId, item definition, int count)
    {
        if (string.IsNullOrWhiteSpace(deliveryId) || restockDeliveries.Contains(deliveryId) || !TryAddStock(definition, count)) return false;
        restockDeliveries.Add(deliveryId);
        return true;
    }
    // NPC 实际到货后调用；定时生成库存不得走此入口，避免供货统计自反馈。
    public bool RecordNpcSupplyReceived(string deliveryId, item definition, int count)
    {
        string key = "npc:" + deliveryId;
        double time = EconomyTime;
        if (!definition || string.IsNullOrWhiteSpace(deliveryId) || restockDeliveries.Contains(deliveryId) ||
            !Economy.CanRecord(key, definition.itemID, count, time)) return false;
        if (!TryAddStock(definition, count)) return false;
        restockDeliveries.Add(deliveryId);
        return Economy.Record(key, definition.itemID, count, ShopEconomyEventKind.NpcSupply, time);
    }
    public bool RecordTradeCompleted(CargoTradeOrder order)
    {
        if (order == null || order.Depot != this || order.State != CargoTradeState.Completed || !order.Item) return false;
        return Economy.Record("trade:" + order.Id, order.Item.itemID, order.Quantity,
            order.Direction == CargoTradeDirection.Buy ? ShopEconomyEventKind.PlayerPurchase : ShopEconomyEventKind.PlayerSale, EconomyTime);
    }
    public void RemoveStock(string id, int count)
    {
        for (int i = shop.itemList.Count - 1; i >= 0 && count > 0; i--)
        {
            var entry = shop.itemList[i];
            if (entry == null || !entry.itemData || entry.itemData.itemID != id) continue;
            int remove = Mathf.Min(count, entry.count); entry.count -= remove; count -= remove;
            if (remove > 0) stockNotificationPending = true;
        }
    }
    public bool Ready => shop && outputArea && receivingArea && cargoPrefab && outputArea.Region && receivingArea.Region;
}
