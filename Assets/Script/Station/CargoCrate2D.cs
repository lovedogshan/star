using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(CargoForbiddenIndicator))]
public class CargoCrate2D : MonoBehaviour, ICommandTaskProvider, IInteractable
{
    private static readonly HashSet<CargoCrate2D> active = new HashSet<CargoCrate2D>();
    public static IEnumerable<CargoCrate2D> Active => active;
    public static event System.Action<CargoCrate2D> Changed;
    public CargoInventoryArea InventoryArea { get; internal set; }
    public CargoTradeOrder TradeOrder { get; internal set; }
    public int OrderQuantity { get; internal set; }
    public string cargoId;
    [UnityEngine.Serialization.FormerlySerializedAs("quantity"), SerializeField, Min(0)] private int storedQuantity = 1;
    public int quantity
    {
        get => storedQuantity;
        set { int next = Mathf.Max(0, value); if (storedQuantity == next) return; storedQuantity = next; NotifyChanged(); }
    }
    public item itemData;
    public string category = "Cargo";
    [Min(0.01f)] public float unitMass = 1f;
    [Min(1)] public int stackLimit = 75;
    [SerializeField] private bool forbidden;
    [SerializeField] private NavigationRegion region;

    public string ItemId => itemData ? itemData.itemID : cargoId;
    public string DisplayName => itemData ? itemData.itemName : cargoId;
    public float UnitMass => Mathf.Max(0.01f, itemData ? itemData.unitMass : unitMass);
    public int StackLimit => Mathf.Max(1, itemData ? itemData.stackLimit : stackLimit);
    public bool Forbidden => forbidden;
    public bool IsCarried { get; private set; }
    public bool IsAvailable => CanTake(null);
    public bool CanTake(CargoTradeOrder order) => isActiveAndEnabled && quantity > 0 && !forbidden &&
        !IsCarried && !CurrentStorage && TradeOrder == order &&
        (!InventoryArea || InventoryArea.isActiveAndEnabled) &&
        (order == null || order.IsActive && OrderQuantity > 0 && !order.IsAtDestination(this));
    public string HaulStatus { get; internal set; } = "等待搬运";
    public NavigationRegion Region => region ? region : GetComponentInParent<NavigationRegion>();

    private void Awake()
    {
        if (!GetComponent<CargoForbiddenIndicator>()) gameObject.AddComponent<CargoForbiddenIndicator>();
    }

    private void OnEnable() { active.Add(this); NotifyChanged(); }
    private void OnDisable()
    {
        active.Remove(this);
        if (InventoryArea) InventoryArea.Remove(this);
        NotifyChanged();
        GetComponent<CargoForbiddenIndicator>()?.RefreshNow();
    }
    private void OnDestroy() { TradeOrder?.RequestReview(); }

    public void SetForbidden(bool value)
    {
        forbidden = value;
        GetComponent<CargoForbiddenIndicator>()?.RefreshNow();
        HaulStatus = value ? "已禁止搬运" : "等待搬运";
        StockpileZoneTaskGenerator.Instance?.NotifyCargoChanged(this);
        NotifyChanged();
    }

    [ContextMenu("切换允许/禁止搬运")]
    public void ToggleForbidden() => SetForbidden(!forbidden);

    public void SetRegion(NavigationRegion value, bool reparent = true)
    {
        region = value;
        if (value && reparent) transform.SetParent(value.CoordinateRoot, true);
    }

    public bool CanStackWith(CargoCrate2D other)
    {
        return other && ItemId == other.ItemId && category == other.category &&
               itemData == other.itemData && Mathf.Approximately(UnitMass, other.UnitMass) &&
               StackLimit == other.StackLimit && forbidden == other.forbidden && TradeOrder == other.TradeOrder;
    }

    public CargoCrate2D Take(int count, CargoTradeOrder order = null)
    {
        if (!CanTake(order) || count <= 0 || count > quantity || order != null && count > OrderQuantity) return null;
        if (count == quantity)
        {
            SetCarried(true);
            return this;
        }
        GameObject clone = Instantiate(gameObject, transform.position, transform.rotation, transform.parent);
        clone.name = gameObject.name + " (搬运)";
        CargoCrate2D result = clone.GetComponent<CargoCrate2D>();
        result.quantity = count;
        result.InventoryArea = null;
        result.TradeOrder = order;
        result.OrderQuantity = order != null ? count : 0;
        order?.Track(result);
        result.SetCarried(true);
        result.CurrentStorage = null;
        active.Add(result);
        quantity -= count;
        if (order != null)
        {
            OrderQuantity -= count;
        }
        NotifyChanged();
        return result;
    }

    public void SetCarried(bool value)
    {
        IsCarried = value;
        if (value && InventoryArea) InventoryArea.Remove(this);
        GetComponent<CargoForbiddenIndicator>()?.RefreshNow();
        NotifyChanged();
    }

    public void NotifyChanged()
    {
        if (InventoryArea) InventoryArea.Invalidate();
        TradeOrder?.RequestReview();
        Changed?.Invoke(this);
    }
    public string GetPrompt() => "拾取 " + DisplayName;
    public void Interact(PlayerInteractor interactor)
    {
        PlayerCargoCarrier carrier = interactor.GetComponent<PlayerCargoCarrier>();
        if (!carrier) carrier = interactor.gameObject.AddComponent<PlayerCargoCarrier>();
        carrier.TryPickUp(this, quantity);
    }

    public bool TryCreateCommandTask(CommandType commandType, Person worker, out AITask task, out string reason)
    {
        task = null;
        reason = "搬运系统尚未就绪。";
        if (TradeOrder != null || CargoTransportSystem.HasDestination(this))
            return CargoTransportSystem.TryCreatePriorityTask(this, worker, out task, out reason);
        return StockpileZoneTaskGenerator.Instance &&
               StockpileZoneTaskGenerator.Instance.TryCreatePlayerTask(this, worker, out task, out reason);
    }

    public StorageZone2D CurrentStorage { get; private set; }

    public void StoreIn(StorageZone2D storage, Vector3 position)
    {
        if (IsCarried) return;
        CurrentStorage = storage;
        transform.position = position;
        transform.SetParent(storage.transform, true);

        Rigidbody2D rb = GetComponent<Rigidbody2D>();
        if (rb != null)
        {
            rb.velocity = Vector2.zero;
            rb.angularVelocity = 0f;
        }
    }

    public void RemoveFromStorage(StorageZone2D storage)
    {
        if (CurrentStorage == storage)
        {
            CurrentStorage = null;
        }
    }
}
