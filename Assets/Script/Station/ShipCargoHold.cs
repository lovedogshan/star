using UnityEngine;

public sealed class ShipCargoHold : CargoInventoryArea
{
    public DockableShip2D ship;
    public static ShipCargoHold PlayerHold { get; private set; }
    public bool isPlayerHold = true;
    protected override void OnEnable() { base.OnEnable(); if (isPlayerHold) PlayerHold = this; }
    protected override void OnDisable() { if (PlayerHold == this) PlayerHold = null; base.OnDisable(); }
}
