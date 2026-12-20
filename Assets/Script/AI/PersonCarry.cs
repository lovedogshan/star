using UnityEngine;

/// <summary>Owns the carried stack and restores its physics on every exit path.</summary>
[DisallowMultipleComponent]
public sealed class PersonCarry : MonoBehaviour
{
    [Min(0.01f)] public float maxMass = 25f;
    [Min(1)] public int maxItems = 25;
    public Vector2 visualOffset = new Vector2(0f, 0.45f);
    [Range(0f, 0.75f)] public float loadedSlowdown = 0.2f;
    public CargoCrate2D Cargo { get; private set; }
    public AITask Owner { get; private set; }
    public float SpeedMultiplier => Cargo ? 1f - loadedSlowdown : 1f;
    private Rigidbody2D cargoBody;
    private bool wasSimulated;
    private Collider2D[] colliders;
    private bool[] colliderStates;
    private Person personComponent;

    public int CapacityFor(CargoCrate2D cargo)
    {
        return cargo && !Cargo ? Mathf.Max(0, Mathf.Min(maxItems, Mathf.FloorToInt(maxMass / cargo.UnitMass))) : 0;
    }

    private void Awake()
    {
        TryGetComponent(out personComponent);
    }

    public bool PickUp(CargoCrate2D source, int count, AITask owner, CargoTradeOrder order = null)
    {
        if (!source || Cargo || count <= 0 || count > CapacityFor(source)) return false;
        Cargo = source.InventoryArea ? source.InventoryArea.TryExtract(source, count, order) : source.Take(count, order);
        if (!Cargo) return false;
        Owner = owner;
        cargoBody = Cargo.GetComponent<Rigidbody2D>();
        if (cargoBody)
        {
            wasSimulated = cargoBody.simulated;
            cargoBody.velocity = Vector2.zero;
            cargoBody.angularVelocity = 0f;
            cargoBody.simulated = false;
        }
        colliders = Cargo.GetComponentsInChildren<Collider2D>();
        colliderStates = new bool[colliders.Length];
        for (int i = 0; i < colliders.Length; i++)
        {
            colliderStates[i] = colliders[i].enabled;
            colliders[i].enabled = false;
        }
        Follow();
        return true;
    }

    public CargoCrate2D PutDown(NavigationRegion region, Vector3 position)
    {
        CargoCrate2D result = Cargo;
        if (result)
        {
            result.SetRegion(region);
            result.transform.position = position;
            result.SetCarried(false);
            result.HaulStatus = "等待搬运";
            if (cargoBody) cargoBody.simulated = wasSimulated;
            for (int i = 0; colliders != null && i < colliders.Length; i++)
                if (colliders[i]) colliders[i].enabled = colliderStates[i];
        }
        Cargo = null;
        Owner = null;
        cargoBody = null;
        colliders = null;
        colliderStates = null;
        return result;
    }

    public CargoCrate2D PutDownAmount(NavigationRegion region, Vector3 position, int count)
    {
        if (!Cargo || count <= 0 || count > Cargo.quantity) return null;
        if (count == Cargo.quantity) return PutDown(region, position);
        // Keep the remainder in the worker's hands, including its original physics state.
        CargoCrate2D placed = Instantiate(Cargo, position, Cargo.transform.rotation, Cargo.transform.parent);
        placed.quantity = count; placed.InventoryArea = null;
        placed.TradeOrder = Cargo.TradeOrder;
        placed.OrderQuantity = placed.TradeOrder != null ? count : 0;
        placed.TradeOrder?.Track(placed);
        Cargo.quantity -= count;
        Cargo.OrderQuantity = Mathf.Max(0, Cargo.OrderQuantity - placed.OrderQuantity);
        placed.SetRegion(region); placed.transform.position = position; placed.SetCarried(false);
        Rigidbody2D body = placed.GetComponent<Rigidbody2D>();
        if (body) body.simulated = wasSimulated;
        Collider2D[] placedColliders = placed.GetComponentsInChildren<Collider2D>(true);
        for (int i = 0; i < placedColliders.Length && colliderStates != null && i < colliderStates.Length; i++)
            placedColliders[i].enabled = colliderStates[i];
        return placed;
    }

    public void Drop()
    {
        PutDown(personComponent ? personComponent.CurrentRegion : GetComponentInParent<NavigationRegion>(), transform.position);
    }

    private void Follow()
    {
        if (Cargo) Cargo.transform.position = transform.position + transform.TransformVector(visualOffset);
    }

    private void LateUpdate() => Follow();
    private void Update()
    {
        if (Cargo && personComponent && personComponent.IsDead) { if (Owner != null) Owner.AbortSafe(); else Drop(); }
    }
    private void OnDisable()
    {
        AITask owner = Owner;
        if (owner != null) owner.AbortSafe();
        else Drop();
    }
}
