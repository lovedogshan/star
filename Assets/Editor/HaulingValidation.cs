using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Deterministic integration checks against the actual game components, without modifying open scenes.</summary>
public static class HaulingValidation
{
    private static readonly List<GameObject> created = new List<GameObject>();
    private static readonly List<string> results = new List<string>();
    private static Scene testScene;
    private static NavigationRegion region;
    private static ZoneManager zones;
    private static StockpileZoneTaskGenerator generator;
    private static Person worker;
    private static Zone storage;
    private static ZoneTypeDefinition zoneType;

    [MenuItem("Tools/Hauling/Run Integration Checks")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("Stop Play mode before running edit-mode hauling checks."); return; }
        results.Clear();
        try
        {
            testScene = EditorSceneManager.NewPreviewScene();
            GameObject root = Create("Hauling Test Region");
            Shiper grid = root.AddComponent<Shiper>();
            grid.EnsureFallbackGrid(new Vector2Int(-10, -10), new Vector2Int(10, 10));
            region = root.AddComponent<NavigationRegion>();
            InvokeLifecycle(region, "Awake");
            GameObject services = Create("Hauling Test Services");
            TaskController controller = services.AddComponent<TaskController>();
            InvokeLifecycle(controller, "Awake");
            InvokeLifecycle(services.GetComponent<ReservationManager>(), "Awake");
            InvokeLifecycle(services.GetComponent<JobSystem>(), "Awake");
            zones = services.AddComponent<ZoneManager>();
            InvokeLifecycle(zones, "Awake");
            generator = services.GetComponent<StockpileZoneTaskGenerator>();
            InvokeLifecycle(generator, "Awake");
            InvokeLifecycle(generator, "Start");
            worker = CreateWorker("Worker A", new Vector2(-5, 0));
            zoneType = ZoneTypeDefinition.CreateRuntimeStockpile();
            storage = zones.CreateZone(zoneType, region, new[] { new Vector2Int(5, 0), new Vector2Int(5, 1), new Vector2Int(5, -1) });
            CargoCrate2D source = CreateCargo("steel", 60, new Vector2(-4, 0));
            StockpileHaulTask first = Trip(source, worker);
            Check(first.Prepare(), "source and destination can be reserved");
            worker.transform.position = source.transform.position;
            Check(first.PickUp(), "pickup splits the source stack");
            Check(source.quantity == 35 && worker.GetComponent<PersonCarry>().Cargo.quantity == 25 && Total("steel") == 60,
                "pickup obeys carry capacity and conserves quantity");
            Deliver(first, worker);
            Check(Total("steel") == 60 && !worker.GetComponent<PersonCarry>().Cargo, "deposit conserves quantity and clears carry slot");
            CargoCrate2D stored = CargoCrate2D.Active.First(c => c && c.ItemId == "steel" && c != source);
            StockpileHaulTask second = Trip(source, worker);
            Check(second.Prepare() && second.Target.MergeTarget == stored, "partially filled compatible stack is preferred");
            worker.transform.position = source.transform.position;
            Check(second.PickUp(), "second trip pickup");
            Deliver(second, worker);
            Check(stored.quantity == 50 && source.quantity == 10 && Total("steel") == 60, "multiple trips merge without duplication");

            StockpileHaulTask cancelled = Trip(source, worker);
            Check(cancelled.Prepare(), "cancel test reserve");
            worker.transform.position = source.transform.position;
            Check(cancelled.PickUp(), "cancel test pickup");
            cancelled.AbortSafe();
            Check(!worker.GetComponent<PersonCarry>().Cargo && Total("steel") == 60, "cancel while carrying drops physical cargo without loss");
            Check(!ReservationManager.Instance.IsReservedByOther(CreateWorker("Worker B", Vector2.zero), source), "cancel releases source reservation");

            CargoCrate2D food = CreateCargo("food", 8, new Vector2(-3, -3));
            SelectionManager selection = services.AddComponent<SelectionManager>();
            selection.SelectWorker(worker);
            selection.SelectCargo(food);
            Check(selection.Type == WorldSelectionType.Cargo && selection.Cargo == food && selection.Stockpile == null,
                "cargo selection excludes the storage inspector");
            selection.SelectZone(storage);
            Check(selection.Type == WorldSelectionType.Stockpile && selection.Stockpile == storage && !selection.Cargo,
                "storage selection excludes cargo actions");
            selection.Clear();
            Check(selection.Type == WorldSelectionType.None && selection.Worker == worker,
                "clearing object selection retains the worker for orders");
            food.SetForbidden(true);
            CargoForbiddenIndicator indicator = food.GetComponent<CargoForbiddenIndicator>();
            indicator.RefreshNow();
            Check(food.transform.Find("Forbidden Red Cross").gameObject.activeSelf, "forbidden cargo shows red cross");
            Check(!food.TryCreateCommandTask(CommandType.Work, worker, out _, out _), "forbidden cargo rejects manual hauling");
            food.SetForbidden(false);
            Check(!food.transform.Find("Forbidden Red Cross").gameObject.activeSelf, "allowed cargo hides red cross immediately");
            storage.settings.filter.allowAllItems = false;
            Check(!generator.TryFindDestination(food, worker, null, true, 1, out _), "explicit allow-none filter rejects all cargo");
            ZoneSettings filterCopy = storage.settings.Clone();
            Check(!filterCopy.filter.allowAllItems, "cloning storage preserves explicit allow-none setting");
            storage.settings.filter.allowAllItems = true;
            storage.settings.filter.allowedItemIds.Add("steel");
            zones.NotifySettingsChanged(storage);
            Check(!generator.TryFindDestination(food, worker, null, true, 1, out _), "storage filter rejects disallowed item");
            storage.settings.filter.allowedItemIds.Clear();
            storage.settings.capacity = 50;
            Check(!generator.TryFindDestination(food, worker, null, true, 1, out _), "zone item capacity prevents overfill");
            storage.settings.capacity = -1;

            Check(generator.TryCreatePlayerTask(food, worker, out AITask rejectedTask, out _), "manual hauling demand can be created");
            CommandSystem commands = services.AddComponent<CommandSystem>();
            InvokeLifecycle(commands, "Awake");
            CommandResult rejected = commands.IssueTask(rejectedTask, CommandType.Work, "Rejected haul", null, false, true);
            Check(!rejected.Succeeded && rejectedTask.State == Constants.TaskState.abort,
                "rejected manual command releases its hauling demand");

            CargoCrate2D removedSource = CreateCargo("removed-source", 40, new Vector2(-4, -4));
            Check(generator.TryCreatePlayerTask(removedSource, worker, out AITask createdTask, out _), "split delivery demand can be created");
            StockpileHaulTask splitDelivery = (StockpileHaulTask)createdTask;
            splitDelivery.Person = worker;
            splitDelivery.State = Constants.TaskState.work;
            worker.transform.position = removedSource.transform.position;
            Check(splitDelivery.Prepare() && splitDelivery.PickUp(), "split delivery picks up independent physical stack");
            UnityEngine.Object.DestroyImmediate(removedSource.gameObject);
            InvokeLifecycle(generator, "Update");
            Check(!splitDelivery.IsFinished && splitDelivery.CarriedCargo && splitDelivery.CarriedCargo.quantity == 25,
                "removing the remaining source does not cancel cargo already in transit");
            CargoCrate2D deliveredSplit = splitDelivery.CarriedCargo;
            Deliver(splitDelivery, worker);
            UnityEngine.Object.DestroyImmediate(deliveredSplit.gameObject);

            Person heavyWorker = CreateWorker("Heavy Worker", Vector2.zero);
            heavyWorker.GetComponent<PersonCarry>().maxMass = 0.5f;
            Check(!new StockpileHaulTask(generator, food).CanAssignTo(heavyWorker), "overweight cargo is rejected before assignment");
            Person other = CreateWorker("Worker C", Vector2.zero);
            StockpileHaulTask lockA = Trip(food, worker);
            StockpileHaulTask lockB = Trip(food, other);
            Check(lockA.Prepare() && !lockB.Prepare(), "two workers cannot claim the same source stack");
            lockB.AbortSafe();
            lockA.AbortSafe();

            CargoCrate2D ore = CreateCargo("ore", 70, new Vector2(-3, 3));
            StockpileHaulTask spaceA = Trip(food, worker);
            StockpileHaulTask spaceB = Trip(ore, other);
            Check(spaceA.Prepare() && spaceB.Prepare() && spaceA.Target.Cell != spaceB.Target.Cell,
                "workers reserve different destinations");
            spaceA.AbortSafe();
            spaceB.AbortSafe();

            CargoCrate2D moving = CreateCargo("moving", 12, new Vector2(-5, -5));
            StockpileHaulTask movingTask = Trip(moving, worker);
            Check(movingTask.Prepare(), "moving region reserve");
            worker.transform.position = moving.transform.position;
            Check(movingTask.PickUp(), "moving region pickup");
            Vector3 old = movingTask.Target.WorldPosition;
            region.transform.position += new Vector3(40, -20, 0);
            region.transform.rotation = Quaternion.Euler(0, 0, 40);
            Check(Vector3.Distance(old, movingTask.Target.WorldPosition) > 10, "destination follows moving and rotating region");
            Deliver(movingTask, worker);
            Check(Total("moving") == 12, "moving region delivery preserves cargo");

            CargoCrate2D invalid = CreateCargo("invalid", 9, new Vector2(-6, 4));
            StockpileHaulTask invalidTask = Trip(invalid, worker);
            Check(invalidTask.Prepare(), "deleted storage reserve");
            worker.transform.position = invalid.transform.position;
            Check(invalidTask.PickUp(), "deleted storage pickup");
            zones.DeleteZone(storage.id);
            Check(invalidTask.MoveToStorage() == MovementStatus.Failed, "deleted destination fails safely");
            invalidTask.AbortSafe();
            Check(Total("invalid") == 9 && !worker.GetComponent<PersonCarry>().Cargo, "invalid destination drops cargo and clears ownership");

            storage = zones.CreateZone(zoneType, region, new[] { new Vector2Int(5, 0) });
            storage.settings.priority = 1;
            CargoCrate2D transfer = CreateCargo("transfer", 5, new Vector2(5, 0));
            Check(!generator.TryFindDestination(transfer, worker, null, false, 1, out _), "correctly stored cargo does not loop between equal priority zones");
            Zone high = zones.CreateZone(zoneType, region, new[] { new Vector2Int(7, 0) });
            high.settings.priority = 3;
            Check(generator.TryFindDestination(transfer, worker, null, false, 1, out var destination) && destination.Zone == high,
                "stored cargo moves to a higher priority zone");
            results.Add("PASS: all integration checks completed");
        }
        catch (Exception exception)
        {
            results.Add("FAIL: " + exception);
            Debug.LogException(exception);
        }
        finally
        {
            if (generator) generator.enabled = false;
            foreach (GameObject obj in created.AsEnumerable().Reverse().ToArray()) if (obj) UnityEngine.Object.DestroyImmediate(obj);
            created.Clear();
            if (zoneType) UnityEngine.Object.DestroyImmediate(zoneType);
            if (testScene.IsValid()) EditorSceneManager.ClosePreviewScene(testScene);
            Directory.CreateDirectory("Temp/Hauling");
            File.WriteAllLines("Temp/Hauling/integration-results.txt", results);
            Debug.Log(string.Join("\n", results));
        }
    }

    private static void InvokeLifecycle(object target, string method)
    {
        target.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Invoke(target, null);
    }

    private static GameObject Create(string name)
    {
        GameObject obj = new GameObject(name);
        SceneManager.MoveGameObjectToScene(obj, testScene);
        created.Add(obj);
        return obj;
    }
    private static Person CreateWorker(string name, Vector2 position)
    {
        GameObject obj = Create(name);
        obj.transform.SetParent(region.transform, false);
        obj.transform.localPosition = position;
        AIBehavior ai = obj.AddComponent<AIBehavior>();
        Person person = obj.AddComponent<Person>();
        InvokeLifecycle(ai, "Awake");
        InvokeLifecycle(person, "Awake");
        InvokeLifecycle(person.Navigation, "Awake");
        person.moveSpeed = new BaseProperty { baseValue = 3 };
        person.SetCurrentRegion(region);
        TaskController.Instance.AddPerson(person);
        return person;
    }
    private static CargoCrate2D CreateCargo(string id, int count, Vector2 local)
    {
        GameObject obj = Create(id);
        obj.transform.SetParent(region.transform, false);
        obj.transform.localPosition = local;
        CargoCrate2D cargo = obj.AddComponent<CargoCrate2D>();
        cargo.cargoId = id;
        cargo.quantity = count;
        cargo.SetRegion(region);
        InvokeLifecycle(cargo, "OnEnable");
        return cargo;
    }
    private static StockpileHaulTask Trip(CargoCrate2D cargo, Person person)
    {
        return new StockpileHaulTask(generator, cargo) { Person = person, State = Constants.TaskState.work };
    }
    private static void Deliver(StockpileHaulTask task, Person person)
    {
        person.transform.position = task.Target.WorldPosition;
        Check(task.Deposit(), "deposit at reserved storage cell");
        task.State = Constants.TaskState.succeed;
    }
    private static int Total(string id) => CargoCrate2D.Active.Where(c => c && c.ItemId == id).Sum(c => c.quantity);
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception(description);
        results.Add("PASS: " + description);
    }

    [MenuItem("Tools/Hauling/Open Demo")]
    public static void OpenDemo()
    {
        if (EditorApplication.isPlaying) return;
        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene("Assets/Scenes/HaulingDemo.unity");
    }

    [MenuItem("Tools/Hauling/Create Cargo At Selection")]
    public static void CreateCargoAtSelection()
    {
        if (EditorApplication.isPlaying) return;
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefber/Cargo/CargoCrate.prefab");
        if (!prefab) { Debug.LogWarning("Missing CargoCrate prefab."); return; }
        Transform parent = Selection.activeTransform;
        NavigationRegion selectedRegion = parent ? parent.GetComponentInParent<NavigationRegion>() : null;
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        Undo.RegisterCreatedObjectUndo(instance, "Create haulable cargo");
        instance.transform.SetParent(selectedRegion ? selectedRegion.CoordinateRoot : parent, false);
        instance.transform.localPosition = Vector3.zero;
        instance.GetComponent<CargoCrate2D>().SetRegion(selectedRegion);
        Selection.activeGameObject = instance;
        EditorSceneManager.MarkSceneDirty(instance.scene);
    }
}

