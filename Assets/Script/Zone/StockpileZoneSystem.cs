using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Publishes demands without reserving space until a worker starts the trip.</summary>
public sealed class StockpileZoneTaskGenerator : MonoBehaviour
{
    public static StockpileZoneTaskGenerator Instance { get; private set; }
    [SerializeField, Min(0.25f)] private float scanInterval = 1f;
    [SerializeField, Min(1f)] private float failureCooldown = 5f;
    private readonly List<StockpileHaulTask> tasks = new List<StockpileHaulTask>();
    private readonly Dictionary<CargoCrate2D, float> retryAt = new Dictionary<CargoCrate2D, float>();
    private readonly Dictionary<StorageCell, StockpileHaulTask> reservations = new Dictionary<StorageCell, StockpileHaulTask>();
    private readonly List<CargoCrate2D> cargoBuffer = new List<CargoCrate2D>();
    private readonly List<CargoCrate2D> expiredCargo = new List<CargoCrate2D>();
    private readonly List<DestinationOption> destinationOptions = new List<DestinationOption>();
    private readonly FindPath carryPathFinder = new FindPath();
    private float nextScanTime;
    private ZoneManager zones;

    public readonly struct StorageCell : IEquatable<StorageCell>
    {
        public readonly int RegionId;
        public readonly Vector2Int Cell;
        public StorageCell(Zone zone, Vector2Int cell) { RegionId = zone.regionId; Cell = cell; }
        public bool Equals(StorageCell other) => RegionId == other.RegionId && Cell == other.Cell;
        public override bool Equals(object obj) => obj is StorageCell other && Equals(other);
        public override int GetHashCode() => (RegionId * 397) ^ Cell.GetHashCode();
    }

    public sealed class Destination
    {
        public Zone Zone;
        public Vector2Int Cell;
        public CargoCrate2D MergeTarget;
        public int Count;
        public Vector3 WorldPosition => Zone.CellToWorld(Cell);
    }

    private struct DestinationOption
    {
        public Zone Zone;
        public Vector2Int Cell;
        public CargoCrate2D MergeTarget;
        public int Count;
        public float DistanceSquared;
    }

    private static int CompareOptions(DestinationOption a, DestinationOption b)
    {
        int priority = b.Zone.settings.priority.CompareTo(a.Zone.settings.priority);
        if (priority != 0) return priority;
        int merge = (b.MergeTarget ? 1 : 0).CompareTo(a.MergeTarget ? 1 : 0);
        return merge != 0 ? merge : a.DistanceSquared.CompareTo(b.DistanceSquared);
    }

    private void Awake() { Instance = this; zones = GetComponent<ZoneManager>(); }
    private void Start()
    {
        zones = zones ? zones : ZoneManager.Instance;
        if (!zones) { enabled = false; return; }
        zones.OnZoneCreated += OnZoneChanged;
        zones.OnZoneModified += OnZoneChanged;
        zones.OnZoneSettingsChanged += OnZoneChanged;
        zones.OnZoneDeleted += OnZoneChanged;
    }

    private void Update()
    {
        // Abort orphaned tasks even if a worker was disabled between action ticks.
        for (int i = tasks.Count - 1; i >= 0; i--)
        {
            StockpileHaulTask task = tasks[i];
            if (task.IsFinished) { Release(task, false); continue; }
            if ((!task.HasPickedUp ? !task.Cargo : !task.CarriedCargo) ||
                task.Person && (!task.Person.isActiveAndEnabled || task.Person.IsDead))
                Cancel(task);
        }
        if (Time.time < nextScanTime || !TaskController.Instance) return;
        expiredCargo.Clear();
        foreach (var entry in retryAt) if (!entry.Key || entry.Value <= Time.time) expiredCargo.Add(entry.Key);
        foreach (CargoCrate2D cargo in expiredCargo) retryAt.Remove(cargo);
        nextScanTime = Time.time + scanInterval;
        cargoBuffer.Clear();
        cargoBuffer.AddRange(CargoCrate2D.Active);
        for (int i = 0; i < cargoBuffer.Count; i++)
        {
            CargoCrate2D cargo = cargoBuffer[i];
            if (!cargo || !cargo.IsAvailable || cargo.InventoryArea || CargoTransportSystem.HasDestination(cargo) || HasSourceTask(cargo) ||
                retryAt.TryGetValue(cargo, out float retry) && Time.time < retry) continue;
            if (!ResolveRegion(cargo)) { cargo.HaulStatus = "不在可搬运的舱内区域"; continue; }
            if (!TryFindDestination(cargo, null, null, false, 1, out _))
            {
                cargo.HaulStatus = IsCorrectlyStored(cargo) ? "已入库" : "无可用仓储：过滤、容量或优先级不符";
                continue;
            }
            StockpileHaulTask task = new StockpileHaulTask(this, cargo);
            tasks.Add(task);
            if (!TaskController.Instance.AddTaskToMain(task)) Release(task, false);
            else cargo.HaulStatus = "等待员工搬运";
        }
    }

    public NavigationRegion ResolveRegion(CargoCrate2D cargo)
    {
        if (!cargo) return null;
        NavigationRegion region = cargo.Region;
        if (!region && zones && zones.TryGetRegionAtWorld(cargo.transform.position, out region)) cargo.SetRegion(region);
        return region && region.Domain == NavigationDomain.InteriorGrid && region.IsReady ? region : null;
    }

    private bool HasSourceTask(CargoCrate2D cargo)
    {
        for (int i = 0; i < tasks.Count; i++)
            if (!tasks[i].IsFinished && tasks[i].Cargo == cargo && !tasks[i].HasPickedUp) return true;
        return false;
    }

    public bool TryCreatePlayerTask(CargoCrate2D cargo, Person worker, out AITask result, out string reason)
    {
        result = null;
        reason = "目标禁止搬运、正在被搬运，或不在同一舱内区域。";
        if (!cargo || !cargo.IsAvailable || !worker || ResolveRegion(cargo) != worker.CurrentRegion) return false;
        PersonCarry carry = worker.GetComponent<PersonCarry>() ?? worker.gameObject.AddComponent<PersonCarry>();
        if (carry.Cargo) { reason = "员工正在携带物资，请先完成当前搬运。"; return false; }
        if (carry.CapacityFor(cargo) <= 0) { reason = "物品单件重量超过员工负重上限。"; return false; }
        // A player may take over a demand that has not been assigned, never another worker's cargo.
        StockpileHaulTask existing = tasks.Find(task => !task.IsFinished && task.Cargo == cargo && !task.HasPickedUp);
        if (existing != null && existing.Person) { reason = "这堆物资已有员工领取。"; return false; }
        if (!TryFindDestination(cargo, worker, null, true, 1, out _))
        { reason = "找不到可到达且允许存放此物资的仓储位置。"; return false; }
        if (existing != null) Cancel(existing);
        StockpileHaulTask task = new StockpileHaulTask(this, cargo);
        tasks.Add(task);
        result = task;
        reason = null;
        return true;
    }

    public void NotifyCargoChanged(CargoCrate2D cargo)
    {
        foreach (StockpileHaulTask task in tasks.ToArray())
            if (task.Cargo == cargo || task.CarriedCargo == cargo) Cancel(task);
        retryAt.Remove(cargo);
        nextScanTime = 0f;
    }

    public bool TryReserveDestination(StockpileHaulTask task, CargoCrate2D cargo, Person person,
        bool playerIssued, int count, out Destination destination)
    {
        ReleaseDestination(task);
        if (!TryFindDestination(cargo, person, task, playerIssued, count, out destination)) return false;
        reservations.Add(new StorageCell(destination.Zone, destination.Cell), task);
        return true;
    }

    public bool IsDestinationValid(StockpileHaulTask task, CargoCrate2D cargo, int count)
    {
        Destination target = task.Target;
        if (target == null || !cargo || !target.Zone.region || zones.GetZone(target.Zone.id) != target.Zone ||
            !target.Zone.Contains(target.Cell) || !Accepts(target.Zone, cargo, task.IsPlayerIssued) ||
            !zones.CanUseCell(target.Zone.region, target.Cell)) return false;
        StorageCell key = new StorageCell(target.Zone, target.Cell);
        if (!reservations.TryGetValue(key, out StockpileHaulTask owner) || owner != task) return false;
        return CellCapacity(target.Zone, target.Cell, cargo, out CargoCrate2D merge) >= count &&
               merge == target.MergeTarget && ZoneFreeCapacity(target.Zone, task) >= count;
    }

    public void ReleaseDestination(StockpileHaulTask task)
    {
        StorageCell? remove = null;
        foreach (var entry in reservations) if (entry.Value == task) { remove = entry.Key; break; }
        if (remove.HasValue) reservations.Remove(remove.Value);
    }

    public void Release(StockpileHaulTask task, bool failed)
    {
        ReleaseDestination(task);
        tasks.Remove(task);
        ReservationManager.Instance?.ReleaseTask(task);
        if (failed && task.Cargo) retryAt[task.Cargo] = Time.time + failureCooldown;
        if (failed && task.LastDroppedCargo) retryAt[task.LastDroppedCargo] = Time.time + failureCooldown;
        nextScanTime = Mathf.Min(nextScanTime, Time.time + 0.1f);
    }

    private void Cancel(StockpileHaulTask task)
    {
        if (TaskController.Instance) TaskController.Instance.CancelTask(task);
        else task.AbortSafe();
        Release(task, false);
    }

    public bool TryFindDestination(CargoCrate2D cargo, Person person, StockpileHaulTask task,
        bool playerIssued, int minimumCount, out Destination best)
    {
        best = null;
        NavigationRegion region = ResolveRegion(cargo);
        if (!region || person && person.CurrentRegion != region) return false;
        int sourcePriority = -1;
        // Carried stacks are not considered stored at the worker's current position.
        if (!cargo.IsCarried)
            foreach (Zone zone in zones.Zones)
                if (zone.region == region && zone.Contains(zones.WorldToCell(region, cargo.transform.position)) &&
                    Accepts(zone, cargo, playerIssued)) sourcePriority = Mathf.Max(sourcePriority, zone.settings.priority);

        int desired = cargo.quantity;
        if (person && !cargo.IsCarried)
        {
            PersonCarry carry = person.GetComponent<PersonCarry>();
            desired = Mathf.Min(desired, carry ? carry.CapacityFor(cargo) : 25);
        }
        if (desired < minimumCount) return false;
        // This leg does not depend on the chosen storage cell: test it only once.
        if (person && (!person.Navigation || !person.Navigation.CanReach(cargo.transform.position, 1))) return false;
        destinationOptions.Clear();
        Vector3 sourcePosition = cargo.transform.position;
        foreach (Zone zone in zones.Zones)
        {
            if (zone.region != region || zone.settings.priority <= sourcePriority || !Accepts(zone, cargo, playerIssued)) continue;
            int zoneFree = ZoneFreeCapacity(zone, task);
            if (zoneFree < minimumCount) continue;
            foreach (Vector2Int cell in zone.Cells)
            {
                if (!zones.CanUseCell(region, cell) ||
                    reservations.TryGetValue(new StorageCell(zone, cell), out StockpileHaulTask reserved) && reserved != task) continue;
                int capacity = CellCapacity(zone, cell, cargo, out CargoCrate2D merge);
                int amount = Mathf.Min(desired, Mathf.Min(capacity, zoneFree));
                if (amount >= minimumCount) destinationOptions.Add(new DestinationOption
                {
                    Zone = zone, Cell = cell, MergeTarget = merge, Count = amount,
                    DistanceSquared = (zone.CellToWorld(cell) - sourcePosition).sqrMagnitude
                });
            }
        }
        destinationOptions.Sort(CompareOptions);
        foreach (DestinationOption candidate in destinationOptions)
        {
            if (person && !CanCarryBetween(region, sourcePosition, candidate.Zone.CellToWorld(candidate.Cell))) continue;
            best = new Destination { Zone = candidate.Zone, Cell = candidate.Cell, MergeTarget = candidate.MergeTarget, Count = candidate.Count };
            return true;
        }
        return false;
    }

    private bool CanCarryBetween(NavigationRegion region, Vector3 from, Vector3 to)
    {
        if (region.Grid == null) return false;
        carryPathFinder.pathGrid = region.Grid;
        return carryPathFinder.FindingPath(zones.WorldToCell(region, from),
            zones.WorldToCell(region, to), out _, 1);
    }

    private bool Accepts(Zone zone, CargoCrate2D cargo, bool playerIssued)
    {
        return zone.kind == ZoneKind.Stockpile && zone.settings.enabled &&
               (playerIssued ? zone.settings.allowPlayerTasks : zone.settings.allowAutomaticTasks) &&
               zone.settings.filter.Accepts(cargo.ItemId, cargo.category);
    }

    private int CellCapacity(Zone zone, Vector2Int cell, CargoCrate2D cargo, out CargoCrate2D merge)
    {
        merge = null;
        foreach (CargoCrate2D other in CargoCrate2D.Active)
        {
            if (!other || other == cargo || other.IsCarried || other.quantity <= 0 || other.Region != zone.region ||
                zones.WorldToCell(zone.region, other.transform.position) != cell) continue;
            if (merge || !cargo.CanStackWith(other) || other.quantity >= other.StackLimit) return 0;
            merge = other;
        }
        return merge ? merge.StackLimit - merge.quantity : cargo.StackLimit;
    }

    private int ZoneFreeCapacity(Zone zone, StockpileHaulTask excluding)
    {
        if (zone.settings.capacity < 0) return int.MaxValue;
        int used = 0;
        foreach (CargoCrate2D cargo in CargoCrate2D.Active)
            if (cargo && !cargo.IsCarried && cargo.Region == zone.region &&
                zone.Contains(zones.WorldToCell(zone.region, cargo.transform.position))) used += cargo.quantity;
        foreach (var reservation in reservations)
            if (reservation.Value != excluding && reservation.Value.Target != null && reservation.Value.Target.Zone == zone)
                used += reservation.Value.Target.Count;
        return Mathf.Max(0, zone.settings.capacity - used);
    }

    private bool IsCorrectlyStored(CargoCrate2D cargo)
    {
        foreach (Zone zone in zones.Zones)
            if (zone.region == cargo.Region && zone.Contains(zones.WorldToCell(zone.region, cargo.transform.position)) &&
                Accepts(zone, cargo, false)) return true;
        return false;
    }

    private void OnZoneChanged(Zone zone) { nextScanTime = 0f; retryAt.Clear(); }
    private void OnDisable()
    {
        foreach (StockpileHaulTask task in tasks.ToArray()) Cancel(task);
    }
    private void OnDestroy()
    {
        if (zones)
        {
            zones.OnZoneCreated -= OnZoneChanged;
            zones.OnZoneModified -= OnZoneChanged;
            zones.OnZoneSettingsChanged -= OnZoneChanged;
            zones.OnZoneDeleted -= OnZoneChanged;
        }
        if (Instance == this) Instance = null;
    }
}

/// <summary>One interruptible trip; the source quantity is locked until pickup.</summary>
public sealed class StockpileHaulTask : AITask
{
    private readonly StockpileZoneTaskGenerator owner;
    private readonly NavigationRegion sourceRegion;
    private PersonCarry carry;
    private float stalledSeconds;
    private Vector3 lastLocalPosition;
    private bool observingProgress;
    private bool released;
    public CargoCrate2D Cargo { get; }
    public CargoCrate2D CarriedCargo => carry && carry.Owner == this ? carry.Cargo : null;
    public CargoCrate2D LastDroppedCargo { get; private set; }
    public bool HasPickedUp { get; private set; }
    public bool IsFinished => State == Constants.TaskState.abort || State == Constants.TaskState.succeed;
    public bool IsDelivering => HasPickedUp && CarriedCargo;
    public string FailureReason { get; private set; }
    public StockpileZoneTaskGenerator.Destination Target { get; private set; }
    public override int AIID => 31;
    public override Constants.WorkKind WorkKind => Constants.WorkKind.Collect;
    public override Vector2 TargetPoint => HasPickedUp && Target != null ? Target.WorldPosition : Cargo ? Cargo.transform.position : Vector3.zero;
    public override object ReservationTarget => HasPickedUp ? null : Cargo;
    public override bool CanAssignTo(Person person) => Cargo && Cargo.IsAvailable && person &&
        !person.IsDead && person.CurrentRegion == sourceRegion && (!person.GetComponent<PersonCarry>() ||
        person.GetComponent<PersonCarry>().CapacityFor(Cargo) > 0);

    public StockpileHaulTask(StockpileZoneTaskGenerator taskOwner, CargoCrate2D cargo)
    {
        owner = taskOwner;
        Cargo = cargo;
        sourceRegion = owner.ResolveRegion(cargo);
        RegionId = sourceRegion ? sourceRegion.RegionId : AnyRegionId;
        Level = 10;
        EstimatedWorkTime = 1f;
        AIActions.Add(new StockpileHaulAction(this, 0));
        AIActions.Add(new StockpileHaulAction(this, 1));
        AIActions.Add(new StockpileHaulAction(this, 2));
        AIActions.Add(new StockpileHaulAction(this, 3));
    }

    public override bool TryGetTargetPosition(out Vector3 position)
    {
        position = TargetPoint;
        return HasPickedUp ? Target != null : Cargo;
    }

    public override bool CheckSame(AITask other) => base.CheckSame(other) ||
        other is StockpileHaulTask task && !HasPickedUp && !task.HasPickedUp && task.Cargo == Cargo;

    public bool Prepare()
    {
        if (!Person || Person.IsDead || !Person.Navigation || !Cargo || !Cargo.IsAvailable || Person.CurrentRegion != sourceRegion)
            return Fail("货物不可搬运或不在同一舱内区域");
        carry = Person.GetComponent<PersonCarry>() ?? Person.gameObject.AddComponent<PersonCarry>();
        if (carry.CapacityFor(Cargo) <= 0) return Fail("负重不足或员工已有携带物");
        if (!ReservationManager.Instance || !ReservationManager.Instance.TryReserve(Person, Cargo, this))
            return Fail("货物已被其他员工预约");
        if (!owner.TryReserveDestination(this, Cargo, Person, IsPlayerIssued, 1, out var target))
            return Fail("无可达仓储位置");
        Target = target;
        Cargo.HaulStatus = "员工正在前往拾取";
        return true;
    }

    public MovementStatus MoveToSource()
    {
        if (Target == null && !Prepare()) return MovementStatus.Failed;
        if (!Cargo || !Cargo.IsAvailable || Person.IsDead || Person.CurrentRegion != sourceRegion ||
            Cargo.Region != sourceRegion) { Fail("货物已失效或离开区域"); return MovementStatus.Failed; }
        return Observe(Person.Navigation.Navigate(Cargo.transform, Cargo.transform.position, 1f));
    }

    public bool PickUp()
    {
        if (!Cargo || !Cargo.IsAvailable || !carry || Person.CurrentRegion != sourceRegion ||
            LocalDistance(Person.transform.position, Cargo.transform.position) > 1.6f) return Fail("无法拾取目标物资");
        // Re-select after travel; filters, quantities and occupied cells may have changed.
        if (!owner.TryReserveDestination(this, Cargo, Person, IsPlayerIssued, 1, out var target)) return Fail("仓储位置已失效");
        Target = target;
        if (!carry.PickUp(Cargo, target.Count, this)) return Fail("拾取失败");
        HasPickedUp = true;
        ReservationManager.Instance?.Release(Person, Cargo);
        observingProgress = false;
        CarriedCargo.HaulStatus = "正在搬运";
        return true;
    }

    public MovementStatus MoveToStorage()
    {
        CargoCrate2D carried = CarriedCargo;
        if (!carried || carried.Forbidden || Person.CurrentRegion != sourceRegion)
        { Fail("携带物已失效"); return MovementStatus.Failed; }
        if (!owner.IsDestinationValid(this, carried, carried.quantity))
        {
            if (!owner.TryReserveDestination(this, carried, Person, IsPlayerIssued, carried.quantity, out var target))
            { Fail("没有可用的替代仓储位置"); return MovementStatus.Failed; }
            Target = target;
            Person.Navigation.Cancel();
            observingProgress = false;
        }
        return Observe(Person.Navigation.Navigate(null, Target.WorldPosition, 1f));
    }

    public bool Deposit()
    {
        CargoCrate2D carried = CarriedCargo;
        if (!carried || !owner.IsDestinationValid(this, carried, carried.quantity) ||
            LocalDistance(Person.transform.position, Target.WorldPosition) > 1.6f) return Fail("无法存放物资");
        CargoCrate2D dropped = carry.PutDown(Target.Zone.region, Target.WorldPosition);
        if (Target.MergeTarget)
        {
            Target.MergeTarget.quantity += dropped.quantity;
            Target.MergeTarget.NotifyChanged();
            dropped.quantity = 0;
            if (Application.isPlaying) UnityEngine.Object.Destroy(dropped.gameObject);
            else UnityEngine.Object.DestroyImmediate(dropped.gameObject);
        }
        else dropped.HaulStatus = "已入库";
        Release(false);
        return true;
    }

    private MovementStatus Observe(MovementStatus status)
    {
        Vector3 local = sourceRegion.CoordinateRoot.InverseTransformPoint(Person.transform.position);
        if (!observingProgress || (local - lastLocalPosition).sqrMagnitude > 0.0025f)
        { lastLocalPosition = local; stalledSeconds = 0f; observingProgress = true; }
        else stalledSeconds += Time.deltaTime;
        if (status == MovementStatus.Failed || stalledSeconds > 12f)
        { Fail("路线不可达或长时间阻塞"); return MovementStatus.Failed; }
        return status;
    }

    private float LocalDistance(Vector3 a, Vector3 b)
    {
        Transform root = sourceRegion.CoordinateRoot;
        return Vector2.Distance(root.InverseTransformPoint(a), root.InverseTransformPoint(b));
    }

    private bool Fail(string reason)
    {
        FailureReason = reason;
        if (Cargo) Cargo.HaulStatus = reason;
        return false;
    }

    public override void Pause()
    {
        // Interruptions drop the cargo, end this trip and let the demand be rediscovered.
        AbortSafe();
    }
    public override void Continue() { if (!IsFinished) base.Continue(); }
    public override void Abort()
    {
        if (Person && Person.IBehavior != null && Person.IBehavior.CurrentTask == this) Person.Navigation?.Cancel();
        CargoCrate2D dropped = CarriedCargo;
        LastDroppedCargo = dropped;
        if (carry && carry.Owner == this) carry.Drop();
        if (dropped) dropped.HaulStatus = FailureReason ?? "搬运已中断";
        Release(true);
        base.Abort();
    }
    private void Release(bool failed)
    {
        if (released) return;
        released = true;
        owner.Release(this, failed);
        ReservationManager.Instance?.ReleaseTask(this);
    }
}

public sealed class StockpileHaulAction : AIAction
{
    private readonly StockpileHaulTask task;
    private readonly int step;
    public override string Title => step == 0 ? "前往物资" : step == 1 ? "拾取物资" : step == 2 ? "搬运至存放区" : "存放物资";
    public StockpileHaulAction(StockpileHaulTask task, int step) : base(task) { this.task = task; this.step = step; }
    public override void Execute()
    {
        if (step == 1 || step == 3)
        { ActionState = (step == 1 ? task.PickUp() : task.Deposit()) ? AIActionState.Success : AIActionState.Fail; return; }
        MovementStatus status = step == 0 ? task.MoveToSource() : task.MoveToStorage();
        if (status == MovementStatus.Arrived) ActionState = AIActionState.Success;
        else if (status == MovementStatus.Failed) ActionState = AIActionState.Fail;
    }
}
