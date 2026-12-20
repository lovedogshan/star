using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>Only used by the standalone HaulingDemo scene.</summary>
public sealed class HaulingDemoSetup : MonoBehaviour
{
    public VisualTreeAsset commandLayout;
    public PanelSettings commandPanel;
    public VisualTreeAsset scheduleLayout;
    public PanelSettings schedulePanel;
    private Texture2D texture;
    private Sprite sprite;

    private IEnumerator Start()
    {
        texture = new Texture2D(1, 1);
        texture.SetPixel(0, 0, Color.white);
        texture.Apply();
        sprite = Sprite.Create(texture, new Rect(0, 0, 1, 1), Vector2.one * 0.5f, 1f, 0, SpriteMeshType.FullRect);
        GameObject cameraObject = new GameObject("Main Camera");
        cameraObject.tag = "MainCamera";
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.orthographic = true;
        camera.orthographicSize = 11;
        camera.backgroundColor = new Color(0.055f, 0.065f, 0.09f);
        cameraObject.transform.position = new Vector3(2, 1, -10);

        GameObject room = new GameObject("Demo Ship Interior");
        room.transform.SetParent(transform, false);
        Shiper grid = room.AddComponent<Shiper>();
        grid.EnsureFallbackGrid(new Vector2Int(-12, -7), new Vector2Int(12, 7));
        NavigationRegion region = room.AddComponent<NavigationRegion>();
        CreateVisual("Floor", room.transform, Vector2.zero, new Vector2(25, 15), new Color(0.15f, 0.19f, 0.24f), -5);
        for (int x = -12; x <= 12; x++)
            for (int y = -7; y <= 7; y++)
                if ((x + y) % 2 == 0) CreateVisual("Floor Tile", room.transform, new Vector2(x, y), Vector2.one * 0.98f,
                    new Color(0.17f, 0.21f, 0.26f), -4);

        GameObject manager = new GameObject("Hauling Services");
        manager.transform.SetParent(transform, false);
        manager.AddComponent<TaskController>();
        ZoneManager zones = manager.AddComponent<ZoneManager>();
        if (commandLayout && commandPanel)
        {
            GameObject ui = new GameObject("Command UI");
            ui.transform.SetParent(transform, false);
            UIDocument document = ui.AddComponent<UIDocument>();
            document.panelSettings = commandPanel;
            document.visualTreeAsset = commandLayout;
            document.sortingOrder = 10;
            ui.AddComponent<ZonePlacementController>();
            ui.AddComponent<CommandOverlayController>();
            document.enabled = false;
        }
        if (scheduleLayout && schedulePanel)
        {
            GameObject ui = new GameObject("Employee UI");
            ui.transform.SetParent(transform, false);
            UIDocument document = ui.AddComponent<UIDocument>();
            document.panelSettings = schedulePanel;
            document.visualTreeAsset = scheduleLayout;
            document.sortingOrder = 20;
            ui.AddComponent<WorkSchedulePanelController>();
            document.enabled = false;
        }

        for (int i = 0; i < 3; i++)
        {
            GameObject worker = CreateVisual("Worker " + (i + 1), room.transform,
                new Vector2(-9, -3 + i * 3), new Vector2(0.55f, 0.75f), new Color(0.3f + i * 0.2f, 0.8f, 0.8f), 10);
            worker.AddComponent<CircleCollider2D>().radius = 0.3f;
            Person person = worker.AddComponent<Person>();
            AIBehavior behaviour = worker.AddComponent<AIBehavior>();
            person.BindBehavior(behaviour);
            person.moveSpeed = new BaseProperty { baseValue = 3f };
            person.SetCurrentRegion(region);
            person.GetComponent<PersonCarry>().visualOffset = new Vector2(0, 0.65f);
            TaskController.Instance.AddPerson(person);
        }
        yield return null;
        ZoneTypeDefinition type = ZoneTypeDefinition.CreateRuntimeStockpile();
        List<Vector2Int> cells = new List<Vector2Int>();
        for (int x = 5; x <= 9; x++) for (int y = -4; y <= 4; y++) cells.Add(new Vector2Int(x, y));
        Zone storage = zones.CreateZone(type, region, cells);
        if (storage != null) storage.settings.priority = 2;
        Destroy(type);
        CreateCargo(region, new Vector2(-5, 3), "steel", 80, new Color(0.7f, 0.8f, 0.95f));
        CreateCargo(region, new Vector2(-5, 0), "food", 45, new Color(0.95f, 0.65f, 0.2f));
        CreateCargo(region, new Vector2(-5, -3), "steel", 35, new Color(0.7f, 0.8f, 0.95f));
    }

    private GameObject CreateVisual(string objectName, Transform parent, Vector2 position, Vector2 size, Color color, int order)
    {
        GameObject result = new GameObject(objectName);
        result.transform.SetParent(parent, false);
        result.transform.localPosition = position;
        // Keep the object transform at unit scale: grid distances and collider radii are local units.
        SpriteRenderer renderer = result.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.drawMode = SpriteDrawMode.Sliced;
        renderer.size = size;
        renderer.color = color;
        renderer.sortingOrder = order;
        return result;
    }

    private void CreateCargo(NavigationRegion region, Vector2 position, string id, int count, Color color)
    {
        GameObject obj = CreateVisual(id, region.CoordinateRoot, position, Vector2.one * 0.65f, color, 15);
        BoxCollider2D collider = obj.AddComponent<BoxCollider2D>();
        collider.size = Vector2.one * 0.65f;
        collider.isTrigger = true;
        CargoCrate2D cargo = obj.AddComponent<CargoCrate2D>();
        cargo.cargoId = id;
        cargo.quantity = count;
        cargo.SetRegion(region);
        GameObject labelObject = new GameObject("Quantity");
        labelObject.transform.SetParent(obj.transform, false);
        labelObject.transform.localPosition = new Vector3(0, -0.55f, 0);
        TextMesh label = labelObject.AddComponent<TextMesh>();
        label.fontSize = 40;
        label.characterSize = 0.08f;
        label.anchor = TextAnchor.MiddleCenter;
        label.GetComponent<MeshRenderer>().sortingOrder = 20;
    }

    private void Update()
    {
        foreach (CargoCrate2D cargo in CargoCrate2D.Active)
        {
            TextMesh label = cargo.GetComponentInChildren<TextMesh>();
            if (label) label.text = cargo.ItemId + " x" + cargo.quantity;
        }
    }

    private void OnDestroy()
    {
        if (sprite) Destroy(sprite);
        if (texture) Destroy(texture);
    }
}
