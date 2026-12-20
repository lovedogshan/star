using UnityEngine;

public sealed class ScaledShopRestockClock : IShopRestockClock
{
    public double Now => Time.timeAsDouble;
}

// 环境数据未接入时 HasSecurityLevel 保持 false，不将默认值当成实际安全等级。
public sealed class DefaultShopRestockContextProvider : IShopRestockContextProvider
{
    private readonly double statisticsWindow;
    public DefaultShopRestockContextProvider(double statisticsWindowSeconds)
    { statisticsWindow = statisticsWindowSeconds; }

    public RestockContext GetContext(ShopTradeDepot depot, ShopRestockRule rule, double gameTime, double elapsedSeconds)
    {
        var history = depot.Economy.Snapshot(rule.product.itemID, gameTime, statisticsWindow);
        return new RestockContext
        {
            ItemId = rule.product.itemID,
            CurrentStock = depot.Stock(rule.product.itemID),
            PendingPurchaseQuantity = TraderManager.Instance
                ? TraderManager.Instance.GetPendingPurchaseQuantity(depot, rule.product.itemID) : 0,
            TargetStock = rule.targetStock,
            BaseQuantity = rule.quantityPerCycle,
            BaseIntervalSeconds = rule.intervalSeconds,
            GameTime = gameTime,
            ElapsedSeconds = elapsedSeconds,
            StatisticsWindowSeconds = statisticsWindow,
            RecentPlayerPurchases = history.PlayerPurchases,
            RecentPlayerSales = history.PlayerSales,
            RecentNpcSupply = history.NpcSupply
        };
    }
}

public sealed class DirectShopRestockDelivery : IShopRestockDelivery
{
    public int GetPendingQuantity(ShopTradeDepot depot, item product) => 0;
    public bool TryRequest(RestockDeliveryRequest request)
        => request.Depot && request.Depot.TryApplyRestock(request.Id, request.Product, request.Quantity);
}
