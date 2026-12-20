using UnityEngine;
using UnityEngine.UIElements;

/// <summary>Order status inside the existing shop panel, active only while that shop UI is open.</summary>
public sealed class TradeOrderPanel : MonoBehaviour
{
    private UIDocument document;
    private VisualElement list;
    private TraderManager trader;
    private void OnEnable()
    {
        trader = TraderManager.Instance;
        if (!trader) return;
        if (!document)
        {
            document = gameObject.AddComponent<UIDocument>();
            var source = FindObjectOfType<CommandOverlayController>();
            var sourceDocument = source ? source.GetComponent<UIDocument>() : null;
            if (sourceDocument) document.panelSettings = sourceDocument.panelSettings;
            document.sortingOrder = 20;
        }
        document.enabled = true;
        {
            var root = document.rootVisualElement; root.Clear(); root.pickingMode = PickingMode.Ignore;
            list = new ScrollView();
            list.style.position = Position.Absolute; list.style.right = 12; list.style.bottom = 12;
            list.style.width = 360; list.style.maxHeight = 300; list.style.paddingLeft = 12;
            list.style.paddingRight = 12; list.style.paddingTop = 10; list.style.paddingBottom = 10;
            list.style.backgroundColor = new Color(.08f, .1f, .14f, .97f); list.style.color = Color.white;
            root.Add(list);
        }
        trader.OrdersChanged += Refresh; Refresh();
    }
    private void OnDisable() { if (trader) trader.OrdersChanged -= Refresh; if (document) document.enabled = false; }
    private void Refresh()
    {
        if (list == null || !trader) return;
        list.Clear(); list.Add(new Label("运输交易订单 · 交齐后结算"));
        if (!string.IsNullOrEmpty(trader.LastReason)) list.Add(new Label(trader.LastReason));
        foreach (var order in trader.Orders)
        {
            if (order.Depot != trader.currentDepot) continue;
            list.Add(new Label((order.Direction == CargoTradeDirection.Buy ? "购买 " : "出售 ") + order.Item.itemName +
                " · " + order.Delivered + "/" + order.Quantity + " · $" + order.TotalPrice.ToString("0.##")));
            list.Add(new Label(order.PauseReason));
            if (order.State == CargoTradeState.Transporting || order.State == CargoTradeState.LossPending)
            { var selected = order; list.Add(new Button(() => selected.Cancel()) { text = "取消并退货" }); }
            else if (order.State == CargoTradeState.Returning && order.Delivered == order.PhysicalQuantity)
            { var selected = order; list.Add(new Button(selected.RetryReturnSettlement) { text = "重试退货结算" }); }
        }
    }
}
