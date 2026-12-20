using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class goods : MonoBehaviour
{
    public item thisItem;
    public Inventory playerInventory;
    public void AddNewItem()
    {
        // A pickup creates physical cargo at its origin; transport is required to enter the ship inventory.
        CargoCrate2D stack = GetComponent<CargoCrate2D>();
        if (stack) return;
        var definition = thisItem;
        stack = gameObject.AddComponent<CargoCrate2D>();
        stack.itemData = definition; stack.quantity = 1; stack.NotifyChanged();
    }
  
}
