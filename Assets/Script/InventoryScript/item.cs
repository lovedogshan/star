using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName= "New Item",menuName ="Inventory/New Item")]


public class item : ScriptableObject
{
    public string itemName;
    public Sprite itemImage;
    public int itemHeld;
    public int price;
    [TextArea]
    public string itemInfo;
    public ItemType itemType;
    public string itemID;
    public float basePrice;  
    public bool isSellable;   
    public bool isBuyable; 

    [Header("搬运与堆叠")]
    [Min(0.01f)] public float unitMass = 1f;
    [Min(1)] public int stackLimit = 75;

    public enum ItemType
    {
        Goods,
        ShipAccessory,
        ShipWeapon,
    }

}
