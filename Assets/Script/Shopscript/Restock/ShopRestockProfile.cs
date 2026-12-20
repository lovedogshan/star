using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class ShopRestockRule
{
    public bool enabled = true;
    public item product;
    [Min(0)] public int targetStock = 200;
    [Min(0)] public int quantityPerCycle = 50;
    [Min(1)] public float intervalSeconds = 300;
}

[CreateAssetMenu(fileName = "ShopRestockProfile", menuName = "Shop/Restock Profile")]
public sealed class ShopRestockProfile : ScriptableObject
{
    [Tooltip("留空使用固定规则；自定义策略资产须实现 IShopRestockPolicy")]
    public ScriptableObject policy;
    [Min(1)] public float minimumIntervalSeconds = 1;
    [Min(1)] public int maximumQuantityPerCycle = 1000;
    [Min(1)] public float statisticsWindowSeconds = 3600;
    public List<ShopRestockRule> products = new List<ShopRestockRule>();
}
