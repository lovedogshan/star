using System.Collections.Generic;
using UnityEngine;

// 关联飞船资产与场景实体；集合点留空时在停靠门内侧寻找合法格子。
[DisallowMultipleComponent, RequireComponent(typeof(DockableShip2D))]
public sealed class ShipCrewManifest : MonoBehaviour
{
    public SpaceshipData shipData;
    public Transform boardingPoint;
    public Transform disembarkPoint;
    public static readonly List<ShipCrewManifest> Active = new List<ShipCrewManifest>();
    public DockableShip2D Ship { get; private set; }
    public ShipCargoDockLink DockLink { get; private set; }
    public NavigationRegion Interior => DockLink ? DockLink.shipRegion : null;
    public NavigationRegion Station => DockLink ? DockLink.stationRegion : null;
    public string DisplayName => shipData && !string.IsNullOrEmpty(shipData.shipName) ? shipData.shipName : name;

    private void Awake() { ResolveReferences(); }
    private void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
    private void OnDisable() { Active.Remove(this); }
    public void ResolveReferences()
    {
        if (!Ship) Ship = GetComponent<DockableShip2D>();
        if (DockLink) return;
        foreach (var link in GetComponentsInChildren<ShipCargoDockLink>(true))
            if (link.ship == Ship && link.transform == link.shipPoint) { DockLink = link; break; }
    }

    public bool CanUsePassage(out string reason)
    {
        ResolveReferences();
        if (!isActiveAndEnabled || !Ship || !Ship.isActiveAndEnabled) { reason = "飞船当前不可用"; return false; }
        if (!Ship.IsDocked) { reason = "飞船必须停靠后才能上下船"; return false; }
        if (!DockLink || !DockLink.isActiveAndEnabled || !Interior || !Station || !DockLink.shipPoint || !DockLink.stationPoint)
        { reason = "飞船未配置停靠通道"; return false; }
        var portal = DockLink.shipPoint.GetComponent<AirlockPortal>();
        if (!portal || !portal.isActiveAndEnabled || !portal.IsOperational || !portal.WalkThrough ||
            !portal.Connects(Interior.RegionId, Station.RegionId))
        { reason = DockLink.ConnectionIssue ?? "停靠通道未开放"; return false; }
        if (!Interior.IsReady || !Station.IsReady) { reason = "导航区域尚未就绪"; return false; }
        reason = null; return true;
    }

    public bool IsPlayerOwned(PlayerSpaceshipData owner)
        => owner && shipData && owner.ownedShipIDs != null && owner.HasShip(shipData.shipID);
}
