using System;
using System.Collections.Generic;
using UnityEngine;

public enum CargoTradeDirection { Buy, Sell }
public enum CargoTradeState { Transporting, Returning, Completed, Cancelled, LossPending }

/// <summary>One price-locked physical shipment. Progress is derived from entities at its destination.</summary>
public sealed class CargoTradeOrder
{
    public readonly string Id = Guid.NewGuid().ToString("N");
    public readonly CargoTradeDirection Direction;
    public readonly item Item;
    public readonly int Quantity;
    public readonly float TotalPrice;
    public readonly ShipCargoHold Hold;
    public readonly ShopTradeDepot Depot;
    public CargoTradeState State { get; private set; } = CargoTradeState.Transporting;
    public string PauseReason { get; internal set; } = "等待搬运";
    public CargoSpaceReservation DeliverySpace { get; internal set; }
    public CargoSpaceReservation ReturnSpace { get; internal set; }
    private readonly List<CargoCrate2D> cargo = new List<CargoCrate2D>();
    private readonly TraderManager manager;
    private bool reviewing;
    private bool reviewPending;
    public int LostQuantity { get; private set; }
    public int ReturnedQuantity { get; private set; }
    public float LossCharge { get; private set; }
    public int PhysicalQuantity
    {
        get
        {
            int count = 0;
            foreach (var stack in cargo)
                if (stack) count += Mathf.Min(stack.OrderQuantity, stack.quantity);
            return count;
        }
    }
    public IReadOnlyList<CargoCrate2D> Cargo => cargo;
    public bool IsActive => State == CargoTradeState.Transporting || State == CargoTradeState.Returning || State == CargoTradeState.LossPending;
    public CargoInventoryArea Destination => State == CargoTradeState.Returning
        ? (Direction == CargoTradeDirection.Buy ? Depot ? Depot.outputArea : null : (CargoInventoryArea)Hold)
        : (Direction == CargoTradeDirection.Buy ? (CargoInventoryArea)Hold : Depot ? Depot.receivingArea : null);
    public CargoSpaceReservation DestinationSpace => State == CargoTradeState.Returning ? ReturnSpace : DeliverySpace;
    public int Delivered
    {
        get
        {
            if (State == CargoTradeState.Completed) return Quantity;
            if (State == CargoTradeState.Cancelled) return ReturnedQuantity;
            if (!Destination) return 0;
            int count = 0;
            foreach (var stack in cargo)
                if (stack && stack.isActiveAndEnabled && !stack.IsCarried && stack.InventoryArea == Destination)
                    count += Mathf.Min(stack.OrderQuantity, stack.quantity);
            return count;
        }
    }
    public CargoTradeOrder(TraderManager owner, CargoTradeDirection direction, item definition, int count,
        float price, ShipCargoHold hold, ShopTradeDepot depot)
    { manager = owner; Direction = direction; Item = definition; Quantity = count; TotalPrice = price; Hold = hold; Depot = depot; }
    public void Track(CargoCrate2D stack) { if (stack && !cargo.Contains(stack)) cargo.Add(stack); RequestReview(); }
    public void Untrack(CargoCrate2D stack) { cargo.Remove(stack); RequestReview(); }
    // 实体转移中的数量变化合并到帧末检查，避免把拆堆、合堆误判为货损。
    public void RequestReview() { if (IsActive) reviewPending = true; }
    public void ReviewPendingChanges()
    {
        if (!reviewPending || !IsActive) return;
        reviewPending = false;
        OnDeliveryChanged();
    }
    public void Lock(CargoCrate2D stack, int count)
    {
        stack.TradeOrder = this; stack.OrderQuantity = count; Track(stack);
        StockpileZoneTaskGenerator.Instance?.NotifyCargoChanged(stack);
        stack.NotifyChanged();
    }
    public bool IsAtDestination(CargoCrate2D stack) => stack && Destination && !stack.IsCarried && stack.InventoryArea == Destination;
    public void OnDeliveryChanged()
    {
        if (!IsActive || reviewing) return;
        reviewing = true;
        try
        {
            int physical = PhysicalQuantity;
            LostQuantity = Mathf.Max(0, Quantity - physical);
            if (!Destination || !Depot || !Depot.shop)
            { PauseReason = "货物区域或商店已失效，等待恢复"; manager.NotifyOrdersChanged(); return; }
            if (State == CargoTradeState.Returning)
            {
                PauseReason = $"退货中：已退回 {Delivered}/{physical} 件，损失 {LostQuantity} 件";
                if (Delivered == physical) FinishReturn();
                else manager.NotifyOrdersChanged();
                return;
            }
            State = LostQuantity > 0 ? CargoTradeState.LossPending : CargoTradeState.Transporting;
            PauseReason = LostQuantity > 0
                ? $"货损待处理：缺失 {LostQuantity} 件，请取消并退回剩余货物" : "等待搬运";
            if (LostQuantity == 0 && Delivered == Quantity) Settle();
            else manager.NotifyOrdersChanged();
        }
        finally { reviewing = false; }
    }
    private void Settle()
    {
        if (Direction == CargoTradeDirection.Buy)
        {
            if (!currency.SpendReserved(Id)) { PauseReason = "冻结资金异常，等待处理"; manager.NotifyOrdersChanged(); return; }
            Depot.money += TotalPrice;
            Unlock();
        }
        else
        {
            if (Depot.ReservedMoney < TotalPrice || Depot.money < TotalPrice)
            { PauseReason = "商店货款异常，等待处理"; manager.NotifyOrdersChanged(); return; }
            Depot.ReservedMoney -= TotalPrice; Depot.money -= TotalPrice;
            currency.Money += TotalPrice;
            Depot.AddStock(Item, Quantity);
            ConsumeDelivered();
        }
        State = CargoTradeState.Completed; PauseReason = "已交齐并结算";
        DisposeSpace(); manager.CompleteOrder(this);
    }
    public bool Cancel()
    {
        if (!IsActive || State == CargoTradeState.Returning) return false;
        CargoTransportSystem.CancelTrips(this);
        State = CargoTradeState.Returning; PauseReason = "退货中，退还后解除资金与货物预留";
        // Source leftovers above the reserved quantity are never part of the shipment.
        OnDeliveryChanged(); manager.NotifyOrdersChanged(); return true;
    }
    public void RetryReturnSettlement()
    {
        if (State == CargoTradeState.Returning) OnDeliveryChanged();
    }
    private void FinishReturn()
    {
        int returned = Delivered;
        float charge = Direction == CargoTradeDirection.Buy
            ? (LostQuantity == Quantity ? TotalPrice : TotalPrice * ((float)LostQuantity / Quantity)) : 0;
        if (Direction == CargoTradeDirection.Buy)
        {
            if (!currency.TrySettleReservation(Id, charge))
            { PauseReason = "冻结资金异常，无法结清货损，请恢复资金后重试"; manager.NotifyOrdersChanged(); return; }
            Depot.money += charge;
        }
        else
        {
            Depot.ReservedMoney = Mathf.Max(0, Depot.ReservedMoney - TotalPrice);
        }
        ReturnedQuantity = returned; LossCharge = charge;
        State = CargoTradeState.Cancelled;
        if (Direction == CargoTradeDirection.Buy)
        {
            if (returned > 0) Depot.AddStock(Item, returned);
            ConsumeDelivered();
        }
        else Unlock();
        PauseReason = LostQuantity > 0
            ? $"订单已取消：退回 {returned} 件，损失 {LostQuantity} 件" +
                (Direction == CargoTradeDirection.Buy ? $"，货损扣款 ${charge:0.##}" : "，未支付货款")
            : "已退还，订单取消";
        DisposeSpace(); manager.NotifyOrdersChanged();
    }
    private void Unlock()
    {
        foreach (var stack in cargo)
            if (stack) { stack.TradeOrder = null; stack.OrderQuantity = 0; stack.NotifyChanged(); }
        cargo.Clear();
    }
    private void ConsumeDelivered()
    {
        for (int i = cargo.Count - 1; i >= 0; i--)
        {
            CargoCrate2D stack = cargo[i];
            if (!stack) continue;
            int remove = Mathf.Min(stack.quantity, stack.OrderQuantity);
            stack.quantity -= remove; stack.TradeOrder = null; stack.OrderQuantity = 0;
            stack.NotifyChanged();
            if (stack.quantity == 0)
            {
                if (stack.InventoryArea) stack.InventoryArea.Remove(stack);
                if (Application.isPlaying) UnityEngine.Object.Destroy(stack.gameObject); else UnityEngine.Object.DestroyImmediate(stack.gameObject);
            }
        }
        cargo.Clear();
    }
    private void DisposeSpace() { DeliverySpace?.Dispose(); ReturnSpace?.Dispose(); }
}
