using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class Slot : MonoBehaviour
{
    public int slotID;
    public item slotItem;
    public Image slotImage;
    public Text slotNum;
    public string slotInfo;

    public GameObject iteminslot;
    private Transaction transaction;
    private TradeItemSource source;

    public void BindTransaction(Transaction target, TradeItemSource itemSource)
    {
        transaction = target;
        source = itemSource;
    }

    public void ItemOnClicked()
    {
        if (!slotItem) return;
        InventoryManage.UpdateItemInfo(slotInfo);
        Transaction target = transaction ? transaction : GetComponentInParent<Transaction>();
        if (!target) target = FindObjectOfType<Transaction>();
        if (target) target.SetSelectedItemID(slotItem.itemID, source);
    }

    public void SetupSlot(item item)
    {
        if (item == null)
        {
            if (iteminslot != null) iteminslot.SetActive(false);
            return;
        }

        if (iteminslot != null) iteminslot.SetActive(true);
        if (slotImage != null) slotImage.sprite = item.itemImage;
        if (slotNum != null) slotNum.text = item.itemHeld.ToString();
        slotInfo = item.itemInfo;
        slotItem = item; 
        Button button = GetComponent<Button>();
        if (!button) button = GetComponentInChildren<Button>();
        if (button)
        {
            button.onClick.RemoveListener(ItemOnClicked);
            button.onClick.AddListener(ItemOnClicked);
        }
    }
    
}
