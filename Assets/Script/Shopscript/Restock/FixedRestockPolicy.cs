using System;

public sealed class FixedRestockPolicy : IShopRestockPolicy
{
    public RestockDecision Evaluate(RestockContext context)
    {
        long occupied = Math.Max(0, context.CurrentStock) + (long)Math.Max(0, context.PendingPurchaseQuantity) +
            Math.Max(0, context.PendingSupplyQuantity);
        long shortage = Math.Max(0L, (long)context.TargetStock - occupied);
        return new RestockDecision
        {
            AddQuantity = (int)Math.Min(shortage, Math.Max(0, context.BaseQuantity)),
            NextIntervalSeconds = context.BaseIntervalSeconds
        };
    }
}
