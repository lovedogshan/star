using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Explicit, repeatable setup of the existing main scene; no runtime scene searches or demo scene.</summary>
public static class ShipCargoSceneSetup
{
    [MenuItem("Tools/Hauling/Configure Main Scene Cargo Trading")]
    public static void Configure()
    {
        if (EditorApplication.isPlaying) return;
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (scene.path != "Assets/rougetrade1_0demo.unity") throw new System.Exception("Open the main scene first.");
        var ship = Object.FindObjectOfType<DockableShip2D>();
        var visual = ship.GetComponent<ShipVisualController>();
        var interior = visual.interiorRoot.GetComponent<NavigationRegion>();
        var station = Object.FindObjectOfType<SpaceStationController>().GetComponent<NavigationRegion>();
        var trader = Object.FindObjectOfType<TraderManager>();
        var npc = Object.FindObjectOfType<ShopNPC>();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefber/Cargo/CargoCrate.prefab").GetComponent<CargoCrate2D>();
        var hold = interior.GetComponentInChildren<ShipCargoHold>();
        if (!hold)
        {
            var obj = Child(interior.transform, "Ship Cargo Hold", new Vector3(-3, -3, 0));
            hold = obj.AddComponent<ShipCargoHold>();
        }
        hold.displayName = "飞船货舱"; hold.region = interior; hold.ship = ship;
        hold.capacity = 600; hold.maxMass = 1000; hold.columns = 4; hold.rows = 3;
        AccessAndVisual(hold, new Color(.2f, .7f, .9f, .16f));
        trader.playerHold = hold;
        var depot = npc.GetComponent<ShopTradeDepot>();
        if (!depot) depot = npc.gameObject.AddComponent<ShopTradeDepot>();
        depot.shop = npc.myShopData; depot.cargoPrefab = prefab;
        // The old merchant stood off the station floor. Put the merchant next to reachable loading buffers.
        npc.transform.position = station.CoordinateRoot.TransformPoint(new Vector3(-10, -2, 0));
        if (!depot.outputArea) depot.outputArea = MakeArea(station, "Shop Output Area", new Vector3(-8, -3, 0), "商店出货区", new Color(.3f,.9f,.4f,.17f));
        if (!depot.receivingArea) depot.receivingArea = MakeArea(station, "Shop Receiving Area", new Vector3(-8, 2, 0), "商店收货区", new Color(1,.7f,.2f,.17f));
        var link = interior.GetComponentInChildren<ShipCargoDockLink>();
        if (!link)
        {
            var entry = Child(interior.transform, "Docked Cargo Passage", new Vector3(0, -8, 0));
            link = entry.AddComponent<ShipCargoDockLink>();
            var trigger = entry.AddComponent<BoxCollider2D>(); trigger.isTrigger = true;
        }
        link.ship = ship; link.shipRegion = interior; link.stationRegion = station; link.shipPoint = link.transform;
        if (!link.stationPoint)
            link.stationPoint = Child(station.transform, "Cargo Passage Station Exit", new Vector3(-3, -6, 0)).transform;
        var exit = link.stationPoint.GetComponent<ShipCargoDockLink>();
        if (!exit) exit = link.stationPoint.gameObject.AddComponent<ShipCargoDockLink>();
        exit.ship = ship; exit.shipRegion = interior; exit.stationRegion = station;
        exit.shipPoint = link.shipPoint; exit.stationPoint = link.stationPoint;
        var exitCollider = exit.GetComponent<BoxCollider2D>();
        if (!exitCollider) exitCollider = exit.gameObject.AddComponent<BoxCollider2D>();
        exitCollider.isTrigger = true;
        var actor = visual.playerObject;
        if (actor && !actor.GetComponent<PlayerCargoCarrier>()) actor.AddComponent<PlayerCargoCarrier>();
        if (!trader.GetComponent<CargoTransportSystem>()) trader.gameObject.AddComponent<CargoTransportSystem>();
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        Debug.Log("Main scene cargo hold, merchant buffers and docked passage configured.");
    }
    private static GameObject Child(Transform parent, string name, Vector3 local)
    { var obj = new GameObject(name); obj.transform.SetParent(parent, false); obj.transform.localPosition = local; return obj; }
    private static CargoInventoryArea MakeArea(NavigationRegion region, string name, Vector3 local, string label, Color color)
    {
        var area = Child(region.CoordinateRoot, name, local).AddComponent<CargoInventoryArea>();
        area.region = region; area.displayName = label; area.capacity = 1200; area.maxMass = 4000;
        area.columns = 4; area.rows = 3; area.allowAutomaticLoading = false;
        AccessAndVisual(area, color); return area;
    }
    private static void AccessAndVisual(CargoInventoryArea area, Color color)
    {
        var collider = area.GetComponent<BoxCollider2D>();
        if (!collider) collider = area.gameObject.AddComponent<BoxCollider2D>();
        collider.isTrigger = true; collider.size = new Vector2(area.columns, area.rows);
        var renderer = area.GetComponent<SpriteRenderer>();
        if (!renderer) renderer = area.gameObject.AddComponent<SpriteRenderer>();
        renderer.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        renderer.drawMode = SpriteDrawMode.Sliced; renderer.size = collider.size;
        renderer.color = color; renderer.sortingOrder = 2;
        if (!area.interactionPoint)
            area.interactionPoint = Child(area.transform, "Interaction Point", new Vector3(0, -(area.rows + 1) * .5f, 0)).transform;
        var accessCollider = area.interactionPoint.GetComponent<CircleCollider2D>();
        if (!accessCollider) accessCollider = area.interactionPoint.gameObject.AddComponent<CircleCollider2D>();
        accessCollider.isTrigger = true; accessCollider.radius = .2f;
    }
}
