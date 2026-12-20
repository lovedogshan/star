using UnityEngine;

[RequireComponent(typeof(PersonCarry))]
public sealed class PlayerCargoCarrier : MonoBehaviour
{
    public static PlayerCargoCarrier Player { get; private set; }
    private PersonCarry hands;
    private CargoSpaceReservation space;
    public string Feedback { get; private set; }
    public CargoCrate2D Cargo => hands ? hands.Cargo : null;
    private void Awake() { hands = GetComponent<PersonCarry>(); Player = this; }
    private void OnDestroy() { if (Player == this) Player = null; }
    public bool TryPickUp(CargoCrate2D source, int requested)
    {
        if (!hands) hands = GetComponent<PersonCarry>();
        if (!source || hands.Cargo || !source.CanTake(source.TradeOrder) || requested <= 0) return Fail("无法拾取该物资");
        float range = GetComponent<PlayerInteractor>() ? GetComponent<PlayerInteractor>().interactRadius : 1.6f;
        if (Vector2.Distance(transform.position, source.transform.position) > range) return Fail("请靠近物资后拾取");
        CargoTradeOrder order = source.TradeOrder;
        int count = Mathf.Min(requested, Mathf.Min(hands.CapacityFor(source), order != null ? source.OrderQuantity : source.quantity));
        if (count <= 0) return Fail("负重不足");
        if (ReservationManager.Instance && ReservationManager.Instance.IsReservedByOther(GetComponent<Person>(), source)) return Fail("该物资已由员工领取");
        StockpileZoneTaskGenerator.Instance?.NotifyCargoChanged(source);
        if (!hands.PickUp(source, count, null, order)) return Fail("拾取失败");
        Feedback = "已拾取，靠近货舱或交货区按 E 存入；Q 放下"; return true;
    }
    public bool TryDeposit(CargoInventoryArea destination)
    {
        if (!Cargo || !destination) return Fail("没有携带物资");
        float range = GetComponent<PlayerInteractor>() ? GetComponent<PlayerInteractor>().interactRadius : 1.6f;
        Person person = GetComponent<Person>();
        NavigationRegion currentRegion = person ? person.CurrentRegion : GetComponentInParent<NavigationRegion>();
        if (!destination.Region || currentRegion != destination.Region) return Fail("请先进入目标区域");
        CargoTradeOrder order = Cargo.TradeOrder;
        if (order != null)
        {
            if (!order.IsActive || order.Destination != destination) return Fail("请送到该订单指定的交货区域");
            space = order.DestinationSpace;
        }
        else if (!destination.TryReserveNear(Cargo, transform.position, out space))
            return Fail("容量不足或不允许存放，请放下后减少拾取数量");
        if (!destination.TryGetDeliverySlot(Cargo, space, out int slot, out int amount, transform.position) ||
            Vector2.Distance(transform.position, destination.SlotPosition(slot)) > range)
        {
            if (order == null) space?.Dispose(); space = null;
            return Fail("请靠近有空位的存放格子后按 E，不能从交互点远程存入");
        }
        CargoCrate2D stack = hands.PutDownAmount(destination.Region, destination.SlotPosition(slot), amount);
        bool result = destination.TryDepositAtSlot(stack, space, slot);
        if (order == null) space?.Dispose(); space = null;
        if (!result) return Fail("交货失败，物资已放在地面");
        Feedback = Cargo ? "已放入该格，携带余量请到下一空格按 E 存入" : "交付成功"; return true;
    }
    private bool Fail(string message) { Feedback = message; return false; }
    private void Update()
    {
        if (Cargo && Input.GetKeyDown(KeyCode.Q)) { hands.Drop(); Feedback = "已放下物资"; }
    }
}
