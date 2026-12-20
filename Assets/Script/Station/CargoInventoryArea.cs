using System;
using System.Collections.Generic;
using UnityEngine;

public interface ICargoInventory
{
    int Total(string itemId);
    int Available(string itemId);
    bool TryConsume(string itemId, int count);
    CargoCrate2D TryExtract(CargoCrate2D stack, int count, CargoTradeOrder order = null);
    bool TryCreateAndStore(item definition, int count, CargoCrate2D prefab);
    bool TryDeposit(CargoCrate2D cargo, CargoSpaceReservation reservation = null);
    bool TryReserve(item definition, string itemId, float unitMass, int stackLimit, int count,
        CargoTradeOrder order, out CargoSpaceReservation reservation);
}

/// <summary>A capacity promise owned by one delivery/order. Slots stay reserved until disposal.</summary>
public sealed class CargoSpaceReservation : IDisposable
{
    public CargoInventoryArea Area { get; internal set; }
    public string ItemId;
    public float UnitMass;
    public int StackLimit;
    public int Remaining;
    public int Total;
    public CargoTradeOrder Order;
    public bool PreserveReturnSpace;
    internal readonly List<int> Slots = new List<int>();
    public void Dispose() { if (Area) Area.Release(this); Area = null; }
}

/// <summary>Physical stacks are authoritative. Cached totals are rebuilt only after a mutation.</summary>
[DisallowMultipleComponent]
public class CargoInventoryArea : MonoBehaviour, ICargoInventory, IInteractable
{
    public string displayName = "货物区域";
    public NavigationRegion region;
    public Transform interactionPoint;
    [Min(1)] public int columns = 4;
    [Min(1)] public int rows = 3;
    public Vector2 spacing = Vector2.one;
    [Min(0)] public int capacity = 600;
    [Min(0)] public float maxMass = 1000f;
    public ZoneFilter filter = new ZoneFilter();
    public bool allowAutomaticLoading = true;
    public static readonly List<CargoInventoryArea> Active = new List<CargoInventoryArea>();
    public event Action Changed;
    private readonly List<CargoCrate2D> stacks = new List<CargoCrate2D>();
    private readonly Dictionary<CargoCrate2D, int> locations = new Dictionary<CargoCrate2D, int>();
    private readonly Dictionary<string, int> totals = new Dictionary<string, int>();
    private readonly List<CargoSpaceReservation> reservations = new List<CargoSpaceReservation>();
    private bool dirty = true;
    private bool notificationPending;
    private int used;
    private float mass;
    public IReadOnlyList<CargoCrate2D> Stacks => stacks;
    public int Used { get { Rebuild(); return used; } }
    public float UsedMass { get { Rebuild(); return mass; } }
    public int ReservedCount { get { Rebuild(); int count = 0; foreach (var r in reservations) count += r.Remaining; return count; } }
    public float ReservedMass { get { Rebuild(); float count = 0; foreach (var r in reservations) count += r.Remaining * r.UnitMass; return count; } }
    public Vector3 AccessPosition => interactionPoint ? interactionPoint.position : transform.position;
    public NavigationRegion Region => region ? region : GetComponentInParent<NavigationRegion>();
    public int SlotCount => Mathf.Max(1, columns) * Mathf.Max(1, rows);

    protected virtual void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
    protected virtual void Start()
    {
        // One initial registration pass; later transfers register through the inventory interface.
        foreach (CargoCrate2D cargo in GetComponentsInChildren<CargoCrate2D>())
            if (!cargo.IsCarried && !cargo.InventoryArea) TryDeposit(cargo);
    }
    protected virtual void OnDisable()
    {
        Active.Remove(this);
        Invalidate();
    }
    public void Invalidate()
    {
        dirty = true;
        if (Application.isPlaying) notificationPending = true;
        else Changed?.Invoke();
    }
    private void LateUpdate()
    {
        if (!notificationPending) return;
        notificationPending = false; Changed?.Invoke();
    }
    public void RefreshReservations() { Rebuild(); }
    private void Rebuild()
    {
        if (!dirty) return;
        dirty = false; totals.Clear(); used = 0; mass = 0;
        foreach (CargoCrate2D cargo in stacks)
        {
            if (!cargo || cargo.IsCarried || cargo.quantity <= 0) continue;
            totals.TryGetValue(cargo.ItemId, out int count);
            totals[cargo.ItemId] = count + cargo.quantity;
            used += cargo.quantity; mass += cargo.quantity * cargo.UnitMass;
        }
        foreach (var ticket in reservations)
        {
            if (!ticket.PreserveReturnSpace) continue;
            int present = 0;
            foreach (var cargo in stacks)
                if (cargo && cargo.TradeOrder == ticket.Order && cargo.ItemId == ticket.ItemId) present += cargo.OrderQuantity;
            ticket.Remaining = Mathf.Max(0, ticket.Total - present);
        }
    }
    public int Total(string id) { Rebuild(); return totals.TryGetValue(id, out int count) ? count : 0; }
    public int Available(string id)
    {
        int count = 0;
        foreach (var cargo in stacks) if (cargo && cargo.ItemId == id && cargo.IsAvailable) count += cargo.quantity;
        return count;
    }
    public Dictionary<string, int> Snapshot() { Rebuild(); return new Dictionary<string, int>(totals); }
    public bool ContainsPoint(Vector3 point)
    {
        Vector3 local = transform.InverseTransformPoint(point);
        return Mathf.Abs(local.x) <= columns * spacing.x * .5f && Mathf.Abs(local.y) <= rows * spacing.y * .5f;
    }
    public Vector3 SlotPosition(int index) => transform.TransformPoint(new Vector3(
        (index % columns - (columns - 1) * .5f) * spacing.x,
        (index / columns - (rows - 1) * .5f) * spacing.y, 0));
    private CargoCrate2D At(int slot)
    {
        foreach (var cargo in stacks) if (cargo && locations.TryGetValue(cargo, out int index) && index == slot) return cargo;
        return null;
    }
    private bool SlotReserved(int slot)
    {
        foreach (var ticket in reservations) if (ticket.Slots.Contains(slot)) return true;
        return false;
    }
    public bool TryReserve(item definition, string id, float unitMass, int stackLimit, int count,
        CargoTradeOrder order, out CargoSpaceReservation ticket)
        => ReserveInternal(definition, id, unitMass, stackLimit, count, order, out ticket, null);

    public bool TryReserveNear(CargoCrate2D cargo, Vector3 position, out CargoSpaceReservation ticket)
        => ReserveInternal(cargo.itemData, cargo.ItemId, cargo.UnitMass, cargo.StackLimit, cargo.quantity,
            cargo.TradeOrder, out ticket, position);

    private bool ReserveInternal(item definition, string id, float unitMass, int stackLimit, int count,
        CargoTradeOrder order, out CargoSpaceReservation ticket, Vector3? nearestTo)
    {
        ticket = null;
        if (!isActiveAndEnabled || count <= 0 || string.IsNullOrEmpty(id) || !filter.Accepts(id, "Cargo") ||
            Used + ReservedCount + count > capacity || UsedMass + ReservedMass + count * unitMass > maxMass + .0001f) return false;
        var next = new CargoSpaceReservation { Area = this, ItemId = id, UnitMass = unitMass,
            StackLimit = Mathf.Max(1, stackLimit), Remaining = count, Total = count, Order = order };
        int space = 0;
        var candidates = new List<int>();
        for (int slot = 0; slot < SlotCount; slot++) candidates.Add(slot);
        if (nearestTo.HasValue)
            candidates.Sort((a, b) => ((Vector2)(SlotPosition(a) - nearestTo.Value)).sqrMagnitude.CompareTo(
                ((Vector2)(SlotPosition(b) - nearestTo.Value)).sqrMagnitude));
        foreach (int slot in candidates)
        {
            if (space >= count) break;
            if (SlotReserved(slot)) continue;
            CargoCrate2D existing = At(slot);
            if (existing && (existing.ItemId != id || existing.itemData != definition || existing.TradeOrder != order ||
                existing.Forbidden || existing.StackLimit != next.StackLimit || !Mathf.Approximately(existing.UnitMass, unitMass))) continue;
            int free = existing ? Mathf.Max(0, existing.StackLimit - existing.quantity) : next.StackLimit;
            if (free == 0) continue;
            next.Slots.Add(slot); space += free;
        }
        if (space < count) return false;
        reservations.Add(next); ticket = next; Invalidate(); return true;
    }
    public void Release(CargoSpaceReservation ticket) { reservations.Remove(ticket); Invalidate(); }
    public CargoSpaceReservation ReserveReturn(CargoTradeOrder order)
    {
        var ticket = new CargoSpaceReservation { Area = this, ItemId = order.Item.itemID, UnitMass = order.Item.unitMass,
            StackLimit = order.Item.stackLimit, Total = order.Quantity, Order = order, PreserveReturnSpace = true };
        foreach (var stack in stacks)
            if (stack && stack.TradeOrder == order && locations.TryGetValue(stack, out int slot) && !ticket.Slots.Contains(slot)) ticket.Slots.Add(slot);
        reservations.Add(ticket); Invalidate(); return ticket;
    }
    public void Remove(CargoCrate2D cargo)
    {
        if (!cargo) return;
        stacks.Remove(cargo); locations.Remove(cargo);
        if (cargo.InventoryArea == this) cargo.InventoryArea = null;
        Invalidate();
    }
    // Resolve a real destination before walking. Order reservations can span several slots
    // and can be shared by workers, so recheck the remaining room before each delivery.
    public bool TryGetDeliverySlot(CargoCrate2D cargo, CargoSpaceReservation reservation,
        out int slot, out int amount, Vector3? nearestTo = null)
    {
        Rebuild(); slot = -1; amount = 0;
        if (!isActiveAndEnabled || !cargo || reservation == null || reservation.Area != this ||
            !reservations.Contains(reservation) || reservation.ItemId != cargo.ItemId ||
            reservation.Order != cargo.TradeOrder || reservation.Remaining <= 0 ||
            !Mathf.Approximately(reservation.UnitMass, cargo.UnitMass) || !filter.Accepts(cargo.ItemId, cargo.category)) return false;
        float best = float.PositiveInfinity;
        foreach (int index in reservation.Slots)
        {
            if (index < 0 || index >= SlotCount) continue;
            CargoCrate2D existing = At(index);
            int free = !existing ? cargo.StackLimit : existing.CanStackWith(cargo)
                ? Mathf.Max(0, existing.StackLimit - existing.quantity) : 0;
            if (free <= 0) continue;
            float distance = nearestTo.HasValue ? ((Vector2)(SlotPosition(index) - nearestTo.Value)).sqrMagnitude : index;
            if (distance >= best) continue;
            best = distance; slot = index;
            amount = Mathf.Min(cargo.quantity, Mathf.Min(free, reservation.Remaining));
        }
        return slot >= 0 && amount > 0;
    }
    public bool TryDepositAtSlot(CargoCrate2D cargo, CargoSpaceReservation reservation, int slot)
    {
        if (reservation == null || slot < 0 || slot >= SlotCount || !reservation.Slots.Contains(slot)) return false;
        if (!cargo || cargo.Region != Region || Vector2.Distance(cargo.transform.position, SlotPosition(slot)) > .05f) return false;
        return DepositInternal(cargo, reservation, slot);
    }
    public bool TryDeposit(CargoCrate2D cargo, CargoSpaceReservation reservation = null)
        => DepositInternal(cargo, reservation, -1);

    private bool DepositInternal(CargoCrate2D cargo, CargoSpaceReservation reservation, int deliverySlot)
    {
        Rebuild();
        if (!isActiveAndEnabled || !cargo || cargo.quantity <= 0 || cargo.IsCarried || cargo.InventoryArea == this) return false;
        bool temporary = reservation == null;
        if (temporary && !TryReserve(cargo.itemData, cargo.ItemId, cargo.UnitMass, cargo.StackLimit, cargo.quantity, cargo.TradeOrder, out reservation)) return false;
        if (reservation == null || reservation.Area != this || !reservations.Contains(reservation) ||
            reservation.ItemId != cargo.ItemId || reservation.Order != cargo.TradeOrder ||
            reservation.Remaining < cargo.quantity || !Mathf.Approximately(reservation.UnitMass, cargo.UnitMass) ||
            !filter.Accepts(cargo.ItemId, cargo.category)) { if (temporary) reservation?.Dispose(); return false; }
        int actualSpace = 0;
        foreach (int index in reservation.Slots)
        {
            if (index < 0 || index >= SlotCount || deliverySlot >= 0 && index != deliverySlot) continue;
            CargoCrate2D other = At(index);
            if (!other) actualSpace += cargo.StackLimit;
            else if (other.CanStackWith(cargo)) actualSpace += Mathf.Max(0, other.StackLimit - other.quantity);
        }
        if (actualSpace < cargo.quantity) { if (temporary) reservation.Dispose(); return false; }
        int amount = cargo.quantity;
        if (cargo.InventoryArea) cargo.InventoryArea.Remove(cargo);
        reservation.Remaining -= amount;
        foreach (int index in reservation.Slots)
        {
            if (index < 0 || index >= SlotCount || deliverySlot >= 0 && index != deliverySlot) continue;
            if (cargo.quantity <= 0) break;
            CargoCrate2D existing = At(index);
            if (existing)
            {
                int add = Mathf.Min(cargo.quantity, existing.StackLimit - existing.quantity);
                existing.quantity += add; cargo.quantity -= add;
                if (cargo.TradeOrder != null) { existing.OrderQuantity += add; cargo.OrderQuantity -= add; }
            }
            else
            {
                int add = Mathf.Min(cargo.quantity, cargo.StackLimit);
                CargoCrate2D placed = cargo;
                if (add < cargo.quantity)
                {
                    placed = Instantiate(cargo, SlotPosition(index), Quaternion.identity, transform);
                    placed.TradeOrder = cargo.TradeOrder;
                    placed.quantity = add; placed.OrderQuantity = placed.TradeOrder != null ? add : 0;
                    placed.TradeOrder?.Track(placed);
                    cargo.quantity -= add; cargo.OrderQuantity = Mathf.Max(0, cargo.OrderQuantity - add);
                }
                else { cargo = null; }
                placed.SetRegion(Region, false);
                placed.transform.SetParent(transform, true);
                placed.transform.position = SlotPosition(index);
                placed.InventoryArea = this; stacks.Add(placed); locations[placed] = index;
                Rigidbody2D body = placed.GetComponent<Rigidbody2D>();
                if (body) { body.velocity = Vector2.zero; body.angularVelocity = 0; body.bodyType = RigidbodyType2D.Kinematic; }
                if (!cargo) break;
            }
        }
        if (cargo && cargo.quantity == 0)
        {
            cargo.TradeOrder?.Untrack(cargo);
            if (Application.isPlaying) Destroy(cargo.gameObject); else DestroyImmediate(cargo.gameObject);
        }
        Invalidate();
        if (temporary) reservation.Dispose();
        reservation.Order?.OnDeliveryChanged();
        return true;
    }
    public bool TryConsume(string id, int count)
    {
        if (count <= 0 || Available(id) < count) return false;
        for (int i = stacks.Count - 1; i >= 0 && count > 0; i--)
        {
            CargoCrate2D cargo = stacks[i];
            if (!cargo || cargo.ItemId != id || !cargo.IsAvailable) continue;
            int amount = Mathf.Min(count, cargo.quantity); cargo.quantity -= amount; count -= amount;
            if (cargo.quantity == 0)
            {
                Remove(cargo);
                if (Application.isPlaying) Destroy(cargo.gameObject); else DestroyImmediate(cargo.gameObject);
            }
        }
        Invalidate(); return true;
    }
    public CargoCrate2D TryExtract(CargoCrate2D stack, int count, CargoTradeOrder order = null)
    {
        if (!stack || stack.InventoryArea != this || count <= 0 || count > stack.quantity) return null;
        return stack.Take(count, order);
    }
    public bool TryCreateAndStore(item definition, int count, CargoCrate2D prefab)
    {
        if (!definition || !prefab || !TryReserve(definition, definition.itemID, definition.unitMass,
            definition.stackLimit, count, null, out var ticket)) return false;
        CargoCrate2D cargo = Instantiate(prefab, AccessPosition, Quaternion.identity);
        cargo.itemData = definition; cargo.quantity = count; cargo.SetForbidden(false); cargo.SetRegion(Region);
        bool result = TryDeposit(cargo, ticket); ticket.Dispose();
        if (!result) { if (Application.isPlaying) Destroy(cargo.gameObject); else DestroyImmediate(cargo.gameObject); }
        return result;
    }
    public string GetPrompt() => "存入 " + displayName;
    public void Interact(PlayerInteractor interactor)
    {
        var carrier = interactor.GetComponent<PlayerCargoCarrier>();
        if (carrier) carrier.TryDeposit(this);
    }
    private void OnDrawGizmosSelected()
    {
        Matrix4x4 previousMatrix = Gizmos.matrix;
        Color previousColor = Gizmos.color;
        Gizmos.color = new Color(.2f, .8f, 1, .5f);
        // A transformed size vector distorts cells under rotation/non-uniform scale.
        // Draw each outline with an equal world-space side, independently of its slot centre.
        float side = .8f * Mathf.Min(
            transform.TransformVector(Vector3.right * spacing.x).magnitude,
            transform.TransformVector(Vector3.up * spacing.y).magnitude);
        try
        {
            for (int i = 0; i < SlotCount; i++)
            {
                Gizmos.matrix = Matrix4x4.TRS(SlotPosition(i), transform.rotation, Vector3.one);
                Gizmos.DrawWireCube(Vector3.zero, new Vector3(side, side, 0));
            }
        }
        finally
        {
            Gizmos.matrix = previousMatrix;
            Gizmos.color = previousColor;
        }
    }
}
