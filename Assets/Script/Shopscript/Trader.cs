using System.Collections.Generic;
using UnityEngine;

// Compatibility entry points also create physical delivery orders.
public class Trader
{
    public int sellprice;
    public Shop shop;
    public List<InventoryEntry> goodslist = new List<InventoryEntry>();
    public int money;
}
public class BuyItem : Trader
{
    public BuyItem(item definition)
    {
        if (TraderManager.Instance && definition) TraderManager.Instance.BuyItem(definition.itemID, 1);
    }
}
class SellItem : Trader
{
    public SellItem(item definition)
    {
        if (TraderManager.Instance && definition) TraderManager.Instance.SellItem(definition.itemID, 1);
    }
}
