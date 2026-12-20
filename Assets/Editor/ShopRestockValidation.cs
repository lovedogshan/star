using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ShopRestockValidation
{
    [MenuItem("Tools/Trading/Run Shop Restock Checks")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("请先停止 Play");
        var lines = new List<string>();
        var scene = EditorSceneManager.NewPreviewScene();
        ShopRestockProfile profile = null;
        item product = null;
        Shop shop = null;
        try
        {
            product = ScriptableObject.CreateInstance<item>(); product.itemID = "restock_test";
            shop = ScriptableObject.CreateInstance<Shop>();
            shop.itemList.Add(new InventoryEntry { itemData = product, count = 10 });
            profile = ScriptableObject.CreateInstance<ShopRestockProfile>();
            profile.products.Add(new ShopRestockRule { product = product, targetStock = 100, quantityPerCycle = 30, intervalSeconds = 10 });
            var obj = new GameObject("Restock Validation");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(obj, scene);
            var depot = obj.AddComponent<ShopTradeDepot>(); depot.shop = shop;
            var controller = obj.AddComponent<ShopRestockController>(); controller.profile = profile;
            controller.Tick(0); controller.Tick(9);
            Check(depot.Stock(product.itemID) == 10, "到期前不补货", lines);
            controller.Tick(10); controller.Tick(10);
            Check(depot.Stock(product.itemID) == 40, "周期只执行一次", lines);
            controller.Tick(20); controller.Tick(30);
            Check(depot.Stock(product.itemID) == 100, "补货不超过目标", lines);
            controller.Tick(1000);
            Check(depot.Stock(product.itemID) == 100, "错过周期不突发补多批", lines);
            depot.RemoveStock(product.itemID, 10);
            controller.Tick(1010);
            Check(depot.Stock(product.itemID) == 100, "只补剩余缺口", lines);
            float money = depot.money;
            Check(depot.TryApplyRestock("direct-1", product, 1) && !depot.TryApplyRestock("direct-1", product, 1),
                "交付 ID 防止重复入库", lines);
            Check(depot.money == money && depot.Economy.Snapshot(product.itemID, depot.EconomyTime, 3600).NpcSupply == 0,
                "定期补货不改资金且不计 NPC 供货", lines);
            Check(depot.RecordNpcSupplyReceived("npc-1", product, 3) && !depot.RecordNpcSupplyReceived("npc-1", product, 3),
                "NPC 实际到货只登记一次", lines);
            Check(depot.Economy.Snapshot(product.itemID, depot.EconomyTime, 3600).NpcSupply == 3,
                "NPC 到货进入统计", lines);
            var policy = new FixedRestockPolicy();
            var decision = policy.Evaluate(new RestockContext { CurrentStock = 40, PendingPurchaseQuantity = 40,
                PendingSupplyQuantity = 10, TargetStock = 100, BaseQuantity = 30, BaseIntervalSeconds = 10 });
            Check(decision.AddQuantity == 10, "待退货及在途供货占补货目标", lines);
            controller.SetServices(new InvalidPolicy()); controller.Tick(2000); controller.Tick(2010);
            Check(controller.GetNextRestockTime(product.itemID) >= 2011, "非法动态间隔回退且不逐帧执行", lines);
            lines.Add("PASS: 全部商店补货检查完成");
        }
        catch (Exception exception) { lines.Add("FAIL: " + exception); Debug.LogException(exception); }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            if (profile) UnityEngine.Object.DestroyImmediate(profile);
            if (product) UnityEngine.Object.DestroyImmediate(product);
            if (shop) UnityEngine.Object.DestroyImmediate(shop);
            Directory.CreateDirectory("Temp/ShopRestockValidation");
            File.WriteAllLines("Temp/ShopRestockValidation/unity-results.txt", lines);
            Debug.Log(string.Join("\n", lines));
        }
    }

    private sealed class InvalidPolicy : IShopRestockPolicy
    {
        public RestockDecision Evaluate(RestockContext context)
            => new RestockDecision { AddQuantity = int.MaxValue, NextIntervalSeconds = double.NaN };
    }

    private static void Check(bool result, string label, List<string> lines)
    {
        if (!result) throw new Exception(label);
        lines.Add("PASS: " + label);
    }
}
