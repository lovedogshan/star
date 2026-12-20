using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Pooled presentation of the physical hold. Never owns or mutates item quantities.</summary>
public class CargoDisplayUI : MonoBehaviour
{
    public GameObject slotGrid;
    public GameObject slotPrefab;
    public ScrollRect scrollRect;
    private readonly List<GameObject> slots = new List<GameObject>();
    private readonly List<item> displayItems = new List<item>();
    private void OnEnable() { if (InventoryManage.instance) InventoryManage.instance.RegisterUI(this); Refresh(); }
    private void OnDisable() { if (InventoryManage.instance) InventoryManage.instance.UnregisterUI(this); }
    private void OnDestroy() { foreach (var definition in displayItems) if (definition) Destroy(definition); }
    public void Refresh()
    {
        if (!isActiveAndEnabled || !slotGrid || !slotPrefab) return;
        ShipCargoHold hold = TraderManager.Instance ? TraderManager.Instance.PlayerHold : ShipCargoHold.PlayerHold;
        var entries = new List<InventoryEntry>();
        var ids = new List<string>();
        if (hold)
        {
            foreach (var pair in hold.Snapshot())
            {
                item definition = null;
                foreach (var cargo in hold.Stacks) if (cargo && cargo.ItemId == pair.Key && cargo.itemData) { definition = cargo.itemData; break; }
                entries.Add(new InventoryEntry { itemData = definition, count = pair.Value }); ids.Add(pair.Key);
            }
        }
        while (slots.Count < entries.Count)
        {
            slots.Add(Instantiate(slotPrefab, slotGrid.transform));
            displayItems.Add(ScriptableObject.CreateInstance<item>());
        }
        for (int i = 0; i < slots.Count; i++)
        {
            slots[i].SetActive(i < entries.Count);
            if (i >= entries.Count) continue;
            var source = entries[i].itemData;
            var target = displayItems[i];
            target.itemID = ids[i]; target.itemName = source ? source.itemName : ids[i]; target.itemInfo = source ? source.itemInfo : ids[i];
            target.itemImage = source ? source.itemImage : null; target.itemHeld = entries[i].count;
            Slot slot = slots[i].GetComponent<Slot>();
            if (slot)
            {
                slot.slotID = i;
                slot.BindTransaction(GetComponentInParent<Transaction>(), TradeItemSource.Cargo);
                slot.SetupSlot(target);
            }
            Text label = slots[i].transform.Find("itemname")?.GetComponent<Text>();
            if (label) label.text = target.itemName;
        }
    }
}
