using UnityEngine;

// 补货策略只计算计划，库存变更由交付接口执行。
public interface IShopRestockPolicy
{
    RestockDecision Evaluate(RestockContext context);
}

public interface IShopRestockContextProvider
{
    RestockContext GetContext(ShopTradeDepot depot, ShopRestockRule rule, double gameTime, double elapsedSeconds);
}

public interface IShopRestockClock
{
    double Now { get; }
}

// 异步交付实现必须报告在途供货；请求成功不代表库存已经增加。
public interface IShopRestockDelivery
{
    int GetPendingQuantity(ShopTradeDepot depot, item product);
    bool TryRequest(RestockDeliveryRequest request);
}

public struct RestockContext
{
    public string ItemId;
    public int CurrentStock;
    public int PendingPurchaseQuantity;
    public int PendingSupplyQuantity;
    public int TargetStock;
    public int BaseQuantity;
    public double BaseIntervalSeconds;
    public double GameTime;
    public double ElapsedSeconds;
    public double StatisticsWindowSeconds;
    public bool HasSecurityLevel;
    public float SecurityLevel;
    public long RecentPlayerPurchases;
    public long RecentPlayerSales;
    public long RecentNpcSupply;
}

public struct RestockDecision
{
    public int AddQuantity;
    public double NextIntervalSeconds;
}

public readonly struct RestockDeliveryRequest
{
    public readonly string Id;
    public readonly ShopTradeDepot Depot;
    public readonly item Product;
    public readonly int Quantity;
    public readonly double GameTime;

    public RestockDeliveryRequest(string id, ShopTradeDepot depot, item product, int quantity, double gameTime)
    { Id = id; Depot = depot; Product = product; Quantity = quantity; GameTime = gameTime; }
}
