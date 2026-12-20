using System.Collections.Generic;
using UnityEngine;

/// <summary>Publishes physical trips; all capacity is reserved before pickup.</summary>
public sealed class CargoTransportSystem : MonoBehaviour
{
    public static CargoTransportSystem Instance { get; private set; }
    private readonly List<CargoTransportTask> tasks = new List<CargoTransportTask>();
    private readonly List<CargoCrate2D> buffer = new List<CargoCrate2D>();
    private readonly Dictionary<CargoCrate2D, float> retry = new Dictionary<CargoCrate2D, float>();
    private readonly List<CargoCrate2D> expired = new List<CargoCrate2D>();
    private float nextScan;
    private void Awake() { Instance = this; }
    private void OnDestroy()
    {
        for (int i = tasks.Count - 1; i >= 0; i--) tasks[i].AbortSafe();
        if (Instance == this) Instance = null;
    }
    public static CargoInventoryArea DestinationFor(CargoCrate2D cargo)
    {
        if (!cargo) return null;
        if (cargo.TradeOrder != null)
            return cargo.TradeOrder.IsActive && cargo.OrderQuantity > 0 && !cargo.TradeOrder.IsAtDestination(cargo)
                ? cargo.TradeOrder.Destination : null;
        if (!cargo.IsAvailable || cargo.InventoryArea) return null;
        foreach (var area in CargoInventoryArea.Active)
            if (area is ShipCargoHold hold && hold.allowAutomaticLoading && hold.filter.Accepts(cargo.ItemId, cargo.category) &&
                (!hold.ship || hold.ship.IsDocked || cargo.Region == hold.Region)) return area;
        return null;
    }
    public static bool HasDestination(CargoCrate2D cargo) => DestinationFor(cargo);
    private void Update()
    {
        for (int i = tasks.Count - 1; i >= 0; i--)
        {
            var task = tasks[i];
            if (task.IsFinished) { Release(task, false); continue; }
            if (!task.Source || !task.Destination || task.Person && (!task.Person.isActiveAndEnabled || task.Person.IsDead)) task.AbortSafe();
        }
        if (Time.time < nextScan || !TaskController.Instance) return;
        nextScan = Time.time + 1;
        expired.Clear();
        foreach (var entry in retry) if (!entry.Key || entry.Value <= Time.time) expired.Add(entry.Key);
        foreach (var entry in expired) retry.Remove(entry);
        buffer.Clear(); buffer.AddRange(CargoCrate2D.Active);
        foreach (var source in buffer)
        {
            if (!source || source.IsCarried || source.Forbidden || source.quantity <= 0 ||
                retry.TryGetValue(source, out float at) && at > Time.time || Find(source) != null) continue;
            CargoInventoryArea destination = DestinationFor(source);
            if (!destination || !source.CanTake(source.TradeOrder)) continue;
            var task = new CargoTransportTask(this, source, destination);
            tasks.Add(task);
            if (!TaskController.Instance.AddTaskToMain(task)) Release(task, true);
        }
    }
    private CargoTransportTask Find(CargoCrate2D source)
    {
        foreach (var task in tasks) if (!task.IsFinished && task.Source == source && !task.PickedUp) return task;
        return null;
    }
    public static bool TryCreatePriorityTask(CargoCrate2D source, Person person, out AITask result, out string reason)
    {
        result = null; reason = "没有可用货舱或交易目的地";
        var destination = DestinationFor(source);
        if (!Instance || !person || !destination || !source.CanTake(source.TradeOrder)) return false;
        var existing = Instance.Find(source);
        if (existing != null)
        {
            if (existing.Person) { reason = "已有员工正在搬运"; return false; }
            TaskController.Instance.CancelTask(existing);
        }
        var task = new CargoTransportTask(Instance, source, destination);
        if (!task.CanAssignTo(person)) { reason = "员工负重不足或区域之间没有可用通道"; return false; }
        Instance.tasks.Add(task); result = task; reason = null; return true;
    }
    internal void Release(CargoTransportTask task, bool failed)
    {
        tasks.Remove(task);
        if (failed && task.Source) retry[task.Source] = Time.time + 5;
        if (failed && task.LastDropped) retry[task.LastDropped] = Time.time + 5;
        ReservationManager.Instance?.ReleaseTask(task);
    }
    public static void CancelTrips(CargoTradeOrder order)
    {
        if (!Instance) return;
        for (int i = Instance.tasks.Count - 1; i >= 0; i--)
            if (Instance.tasks[i].Order == order) TaskController.Instance?.CancelTask(Instance.tasks[i]);
    }
}

public sealed class CargoTransportTask : AITask
{
    private readonly CargoTransportSystem owner;
    public CargoCrate2D Source { get; }
    public CargoInventoryArea Destination { get; }
    public CargoTradeOrder Order { get; }
    public bool PickedUp { get; private set; }
    public CargoCrate2D LastDropped { get; private set; }
    public bool IsFinished => State == Constants.TaskState.abort || State == Constants.TaskState.succeed;
    private PersonCarry carry;
    private CargoSpaceReservation space;
    private int count;
    private bool released;
    private float lastProgressTime;
    private Vector3 lastLocal;
    private int lastRegion;
    private int deliverySlot = -1;
    private Vector3 DeliveryPosition => Destination && deliverySlot >= 0 ? Destination.SlotPosition(deliverySlot) : Destination ? Destination.AccessPosition : Vector3.zero;
    public override int AIID => 32;
    public override Constants.WorkKind WorkKind => Constants.WorkKind.Collect;
    public override object ReservationTarget => PickedUp ? null : Source;
    public override Vector2 TargetPoint => PickedUp ? DeliveryPosition : Source ? Source.transform.position : Vector3.zero;
    public CargoTransportTask(CargoTransportSystem system, CargoCrate2D source, CargoInventoryArea destination)
    {
        owner = system; Source = source; Destination = destination; Order = source.TradeOrder;
        RegionId = AnyRegionId; Level = Order != null ? 30 : 15;
        for (int i = 0; i < 4; i++) AIActions.Add(new CargoTransportAction(this, i));
    }
    public override bool CanAssignTo(Person person)
    {
        if (!Source || !Destination || !Source.CanTake(Order) || !person || person.IsDead || !person.Navigation ||
            !Source.Region || !Destination.Region || !Source.Region.IsReady || !Destination.Region.IsReady) return false;
        if (Destination is ShipCargoHold destinationHold && destinationHold.ship && !destinationHold.ship.IsDocked &&
            Source.Region != Destination.Region) return false;
        if (Order != null && Order.Hold && Order.Hold.ship && !Order.Hold.ship.IsDocked) return false;
        var hands = person.GetComponent<PersonCarry>();
        if (hands && hands.CapacityFor(Source) <= 0) return false;
        return person.CurrentRegion && AirlockPortal.CanTravel(person, person.CurrentRegionId, Source.Region.RegionId) &&
            AirlockPortal.CanTravel(person, Source.Region.RegionId, Destination.Region.RegionId);
    }
    public override bool TryGetTargetPosition(out Vector3 position) { position = TargetPoint; return Source && Destination; }
    public bool Prepare()
    {
        if (!CanAssignTo(Person) || !ReservationManager.Instance || !ReservationManager.Instance.TryReserve(Person, Source, this)) return Fail("货物已被领取或没有可用通道");
        carry = Person.GetComponent<PersonCarry>();
        if (!carry) carry = Person.gameObject.AddComponent<PersonCarry>();
        count = Mathf.Min(carry.CapacityFor(Source), Order != null ? Source.OrderQuantity : Source.quantity);
        if (count <= 0) return Fail("负重不足");
        if (Order != null)
        {
            if (!Order.IsActive || Order.Destination != Destination) return Fail("订单目的地已改变");
            space = Order.DestinationSpace;
            Destination.RefreshReservations();
        }
        else
        {
            // Smaller partial loads may fit even when the worker's full load does not.
            while (count > 0 && !Destination.TryReserve(Source.itemData, Source.ItemId, Source.UnitMass, Source.StackLimit, count, null, out space)) count--;
        }
        if (space == null || space.Area != Destination || space.Remaining < count) return Fail("目标容量不足");
        lastProgressTime = Time.time; return true;
    }
    public MovementStatus Move(bool toDestination)
    {
        if (!toDestination && space == null && !Prepare()) return MovementStatus.Failed;
        if (!Person || !Destination || Order != null && (!Order.IsActive || Order.Destination != Destination))
        { Fail("订单或货物区域已失效"); return MovementStatus.Failed; }
        CargoCrate2D target = toDestination ? carry ? carry.Cargo : null : Source;
        if (!target || target.Forbidden) { Fail("货物被禁止或已丢失"); return MovementStatus.Failed; }
        if (toDestination && !Destination.TryGetDeliverySlot(target, space, out deliverySlot, out _))
        { Fail("没有可用的存放格子"); return MovementStatus.Failed; }
        NavigationRegion region = toDestination ? Destination.Region : Source.Region;
        MovementStatus status = Person.Navigation.Navigate(toDestination ? null : Source.transform,
            toDestination ? DeliveryPosition : Source.transform.position, toDestination ? 0 : 1, false, 0, region);
        Vector3 local = Person.CurrentRegion ? Person.CurrentRegion.CoordinateRoot.InverseTransformPoint(Person.transform.position) : Person.transform.position;
        if (Person.CurrentRegionId != lastRegion || (local - lastLocal).sqrMagnitude > .0025f)
        { lastRegion = Person.CurrentRegionId; lastLocal = local; lastProgressTime = Time.time; }
        if (status == MovementStatus.Failed || Time.time - lastProgressTime > 15)
        { Fail("路线不可达或长时间阻塞，稍后重试"); return MovementStatus.Failed; }
        return status;
    }
    private bool Near(Vector3 point, NavigationRegion region)
    {
        return Person.CurrentRegion == region && Vector2.Distance(region.CoordinateRoot.InverseTransformPoint(Person.transform.position),
            region.CoordinateRoot.InverseTransformPoint(point)) <= 1.6f;
    }
    public bool PickUp()
    {
        if (!Source || !Near(Source.transform.position, Source.Region) || !carry || !carry.PickUp(Source, count, this, Order)) return Fail("拾取失败");
        PickedUp = true; lastProgressTime = Time.time; ReservationManager.Instance?.Release(Person, Source);
        return Destination.TryGetDeliverySlot(carry.Cargo, space, out deliverySlot, out _) || Fail("没有可用的存放格子");
    }
    public bool Deposit()
    {
        if (!carry || carry.Owner != this || !carry.Cargo || !Destination ||
            !Destination.TryGetDeliverySlot(carry.Cargo, space, out int slot, out int amount)) return Fail("目标格子无法接收");
        deliverySlot = slot;
        if (!Person || Person.CurrentRegion != Destination.Region ||
            Vector2.Distance(Destination.Region.CoordinateRoot.InverseTransformPoint(Person.transform.position),
                Destination.Region.CoordinateRoot.InverseTransformPoint(DeliveryPosition)) > .8f)
            return Fail("未到达存放格子");
        CargoCrate2D cargo = carry.PutDownAmount(Destination.Region, DeliveryPosition, amount);
        if (!Destination.TryDepositAtSlot(cargo, space, deliverySlot)) { LastDropped = cargo; return Fail("目标格子无法接收，物资已放下"); }
        if (carry.Cargo) { lastProgressTime = Time.time; return true; }
        Release(false); return true;
    }
    public MovementStatus Deliver()
    {
        MovementStatus status = Move(true);
        if (status != MovementStatus.Arrived) return status;
        if (!Deposit()) return MovementStatus.Failed;
        return carry.Cargo ? MovementStatus.Running : MovementStatus.Arrived;
    }
    private bool Fail(string reason) { if (Order != null) Order.PauseReason = reason; if (Source) Source.HaulStatus = reason; return false; }
    public override void Pause() => AbortSafe();
    public override void Abort()
    {
        if (carry && carry.Owner == this) { LastDropped = carry.Cargo; carry.Drop(); }
        if (Person && Person.IBehavior != null && Person.IBehavior.CurrentTask == this) Person.Navigation?.Cancel();
        Release(true); base.Abort();
    }
    private void Release(bool failed)
    {
        if (released) return; released = true;
        if (Order == null) space?.Dispose();
        owner.Release(this, failed);
    }
}

public sealed class CargoTransportAction : AIAction
{
    private readonly CargoTransportTask task;
    private readonly int step;
    public override string Title => step == 0 ? "前往订单物资" : step == 1 ? "拾取物资" : step == 2 ? "运输至交货区" : "交付物资";
    public CargoTransportAction(CargoTransportTask task, int step) : base(task) { this.task = task; this.step = step; }
    public override void Execute()
    {
        if (step == 1)
        { ActionState = task.PickUp() ? AIActionState.Success : AIActionState.Fail; return; }
        if (step == 3) { ActionState = AIActionState.Success; return; }
        MovementStatus status = step == 2 ? task.Deliver() : task.Move(false);
        if (status == MovementStatus.Arrived) ActionState = AIActionState.Success;
        if (status == MovementStatus.Failed) ActionState = AIActionState.Fail;
    }
}
