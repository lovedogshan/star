using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro; // 增加对 TextMeshPro 的支持

public enum TradeItemSource { Unspecified, Shop, Cargo }

public class Transaction : MonoBehaviour
{
    public TradeItemSource SelectedSource { get; private set; }
    public int MaxAvailableQuantity => GetMaxAvailableQuantity();
    [Header("=== 交易 UI 绑定 ===")]
    public string currentSelectedItemID; // 当前选中的物品 ID
    public int transactionQuantity = 1;  // 每次交易的数量，默认 1
    public TMP_Text quantityText;        // 改为 TMP_Text 以匹配你的 UI

    private void Start()
    {
        UpdateQuantityUI();
    }

    // 获取当前选中物品在商店或货舱中的最大可用数量
    private int GetMaxAvailableQuantity()
    {
        if (string.IsNullOrEmpty(currentSelectedItemID) || !TraderManager.Instance) return 1;
        int cargoAvailable = TraderManager.Instance.PlayerHold ? TraderManager.Instance.PlayerHold.Available(currentSelectedItemID) : 0;

        if (SelectedSource == TradeItemSource.Cargo) return cargoAvailable;

        // 选中商店商品时按商店库存限制，选中船舱物资时按船舱可用量限制。
        if (TraderManager.Instance.currentShop != null)
        {
            int shopAvailable = 0;
            foreach (var entry in TraderManager.Instance.currentShop.itemList)
                if (entry != null && entry.itemData && entry.itemData.itemID == currentSelectedItemID)
                    shopAvailable += entry.count;
            if (SelectedSource == TradeItemSource.Shop) return shopAvailable;
            return Mathf.Max(shopAvailable, cargoAvailable);
        }

        // 检查玩家货舱库存
        if (TraderManager.Instance.PlayerHold)
            return TraderManager.Instance.PlayerHold.Available(currentSelectedItemID);

        return cargoAvailable;
    }

    // 增加交易数量
    public void IncreaseQuantity()
    {
        int max = GetMaxAvailableQuantity();
        if (transactionQuantity < max)
        {
            transactionQuantity++;
            UpdateQuantityUI();
        }
        else
        {
            Debug.LogWarning($"[Transaction] 已达到最大库存限制: {max}");
        }
    }

    // 减少交易数量
    public void DecreaseQuantity()
    {
        if (transactionQuantity > 1)
        {
            transactionQuantity--;
            UpdateQuantityUI();
        }
    }

    // 刷新数量显示
    private void UpdateQuantityUI()
    {
        if (quantityText != null)
        {
            quantityText.text = transactionQuantity.ToString();
            // 强制开启物体，防止被意外隐藏
            quantityText.gameObject.SetActive(true); 
        }
        else
        {
            // 如果 TMP_Text 为空，尝试寻找传统的 Text 组件作为备选
            var legacyText = GetComponentInChildren<Text>();
            if (legacyText != null) legacyText.text = transactionQuantity.ToString();
        }
    }

    // 供其他 UI 脚本（如 Slot）调用，更新当前选中的物品
    public void SetSelectedItemID(string itemID)
    {
        SetSelectedItemID(itemID, TradeItemSource.Unspecified);
    }

    public void SetSelectedItemID(string itemID, TradeItemSource source)
    {
        SelectedSource = source;
        currentSelectedItemID = itemID;
        transactionQuantity = 1; // 切换物品时，数量重置为 1
        UpdateQuantityUI();      // 立即刷新显示
        Debug.Log($"[Transaction] 当前选中物品：{itemID}，数量重置为 1");
    }

    public void OnBuyButtonClicked()
    {
        if (string.IsNullOrEmpty(currentSelectedItemID) || !TraderManager.Instance)
        {
            Debug.LogWarning("[Transaction] 未选择任何物品！");
            return;
        }

        TransactionResult result = TraderManager.Instance.BuyItem(currentSelectedItemID, transactionQuantity);
        
        if (result == TransactionResult.OrderCreated)
        {
            Debug.Log($"[Transaction] 购买订单已建立：{transactionQuantity} 个 {currentSelectedItemID}，装入货舱后结算。");
            transactionQuantity = 1; // 交易成功后重置
            UpdateQuantityUI();
        }
        else
        {
            Debug.LogWarning($"[Transaction] 购买失败：{TraderManager.Instance.LastReason}");
        }
    }

    public void OnSellButtonClicked()
    {
        if (string.IsNullOrEmpty(currentSelectedItemID) || !TraderManager.Instance)
        {
            Debug.LogWarning("[Transaction] 未选择任何物品！");
            return;
        }

        TransactionResult result = TraderManager.Instance.SellItem(currentSelectedItemID, transactionQuantity);
        
        if (result == TransactionResult.OrderCreated)
        {
            Debug.Log($"[Transaction] 出售订单已建立：{transactionQuantity} 个 {currentSelectedItemID}，送到商店后收款。");
            transactionQuantity = 1; // 交易成功后重置
            UpdateQuantityUI();
        }
        else
        {
            Debug.LogWarning($"[Transaction] 卖出失败：{TraderManager.Instance.LastReason}");
        }
    }
}
