using System.Collections;
using UnityEngine;

/// <summary>A docked ship exposes an interior-to-interior route using the existing portal navigator.</summary>
[RequireComponent(typeof(AirlockPortal))]
public sealed class ShipCargoDockLink : MonoBehaviour, IInteractable
{
    public DockableShip2D ship;
    public NavigationRegion shipRegion;
    public NavigationRegion stationRegion;
    public Transform shipPoint;
    public Transform stationPoint;
    [Min(.1f)] public float maxPassageLength = 12f;
    private AirlockPortal portal;
    private bool needsConnection;
    private float nextConnectionAttempt;
    private Coroutine playerCrossing;
    private AirlockPortal Passage => shipPoint ? shipPoint.GetComponent<AirlockPortal>() : null;
    public string ConnectionIssue { get; private set; }
    private void Awake()
    {
        portal = GetComponent<AirlockPortal>();
        portal.Configure(shipRegion, stationRegion, shipPoint, stationPoint);
        portal.SetWalkThrough(true);
        if (ship) ship.StateChanged += Changed;
        Changed(ship ? ship.State : DockableShip2D.DockState.Flying);
    }
    private void OnDestroy() { if (ship) ship.StateChanged -= Changed; }
    private void OnEnable()
    {
        if(portal) Changed(ship ? ship.State : DockableShip2D.DockState.Flying);
    }
    private void OnDisable()
    {
        if(playerCrossing != null) { StopCoroutine(playerCrossing); playerCrossing=null; }
        if(portal) portal.SetOperational(false);
    }
    private void Changed(DockableShip2D.DockState state)
    {
        portal.SetOperational(false);
        if(stationPoint && stationPoint != shipPoint)
        {
            var stationPortal=stationPoint.GetComponent<AirlockPortal>();
            if(stationPortal) stationPortal.SetOperational(false);
        }
        needsConnection = state == DockableShip2D.DockState.Docked && transform == shipPoint;
        nextConnectionAttempt = 0;
        if (needsConnection) ConnectDock();
    }
    private void Update()
    {
        if (needsConnection && Time.time >= nextConnectionAttempt)
        { nextConnectionAttempt = Time.time + .5f; ConnectDock(); }
    }
    private void ConnectDock()
    {
        if (!ship || !ship.IsDocked || !shipRegion || !stationRegion || !shipPoint || !stationPoint ||
            !stationRegion.IsReady || stationRegion.Grid == null || !shipRegion.IsReady || shipRegion.Grid == null) return;
        if (!TryResolveShipEntrance())
        { ConnectionIssue = "船内入口没有足够的地板和碰撞空间，请调整入口与墙体"; return; }
        // The old station point was at (-3,-6), unrelated to where the ship landed.
        // Find a real station floor cell beside the ship's door, within a bounded gap.
        PathGrid grid = stationRegion.Grid;
        Vector3 closest = Vector3.zero;
        float best = maxPassageLength * maxPassageLength;
        bool found = false;
        for (int x = 0; x < grid.size.x; x++)
            for (int y = 0; y < grid.size.y; y++)
            {
                PathNode node = grid.grid[x,y];
                if (node == null || node.isCollision) continue;
                Vector2Int cell = grid.PositionFromNode(node);
                Vector3 point = stationRegion.CoordinateRoot.TransformPoint(new Vector3(cell.x,cell.y,0));
                float distance = ((Vector2)(point - shipPoint.position)).sqrMagnitude;
                if (distance > best || !ClearPassage(point,shipPoint.position)) continue;
                best = distance; closest = point; found = true;
            }
        if (!found)
        { ConnectionIssue = "船门旁没有可通行的空间站地板，请检查停靠点、船门与墙体"; return; }
        stationPoint.position = closest;
        portal.Configure(shipRegion,stationRegion,shipPoint,stationPoint);
        portal.SetOperational(true); needsConnection = false; ConnectionIssue = null;
    }

    private readonly Collider2D[] entranceHits = new Collider2D[64];
    private bool TryResolveShipEntrance()
    {
        if (!shipRegion.HasFloorBoundary) return true;
        // Grid movement uses the actor's full sample radius, not the smaller bake radius.
        float radius = .6f;
        if (TaskController.Instance)
            foreach (var person in TaskController.Instance.People)
            {
                if (!person || !person.isActiveAndEnabled) continue;
                var body = person.GetComponent<Collider2D>();
                if (body && body.enabled) radius = Mathf.Max(radius, Mathf.Max(body.bounds.extents.x, body.bounds.extents.y));
            }
        Vector3 original = shipPoint.position;
        var root = shipRegion.CoordinateRoot;
        var grid = shipRegion.Grid;
        Vector3 bestPoint = default;
        float best = float.PositiveInfinity;
        // Keep the connection near the configured entrance; do not relocate across the ship.
        Vector3 local = root.InverseTransformPoint(original);
        var center = new Vector2Int(Mathf.RoundToInt(local.x), Mathf.RoundToInt(local.y));
        for (int x = -3; x <= 3; x++) for (int y = -3; y <= 3; y++)
        {
            var cell = center + new Vector2Int(x,y);
            if (!grid.ToPathNode(cell, out PathNode node) || node == null || node.isCollision) continue;
            Vector3 world = root.TransformPoint(new Vector3(cell.x,cell.y,local.z));
            float score = ((Vector2)(world-original)).sqrMagnitude;
            if (score >= best || !shipRegion.AllowsFloorPosition(world,radius) || !HasEntranceSpace(world,radius)) continue;
            // A landing cell needs an onward step, otherwise an actor can occupy the only usable cell.
            bool onward = false;
            for (int dx = -1; dx <= 1 && !onward; dx++) for (int dy = -1; dy <= 1 && !onward; dy++)
            {
                if (dx == 0 && dy == 0) continue;
                var next = cell + new Vector2Int(dx,dy);
                if (!grid.ToPathNode(next,out PathNode other) || other == null || other.isCollision) continue;
                Vector3 end = root.TransformPoint(new Vector3(next.x,next.y,local.z));
                onward = shipRegion.AllowsFloorSegment(world,end,radius) && HasEntranceSpace(end,radius);
            }
            if (!onward) continue;
            best = score; bestPoint = world;
        }
        if (float.IsPositiveInfinity(best)) return false;
        shipPoint.position = bestPoint;
        return true;
    }
    private bool HasEntranceSpace(Vector2 point,float radius)
    {
        int count = Physics2D.OverlapCircleNonAlloc(point,radius,entranceHits);
        if (count == entranceHits.Length) return false;
        for (int i = 0; i < count; i++)
            if (entranceHits[i] && !entranceHits[i].isTrigger && !entranceHits[i].GetComponentInParent<Person>()) return false;
        return true;
    }

    public bool TryConnectDock()
    {
        if(transform != shipPoint) return false;
        if(portal) portal.SetOperational(false);
        ConnectDock(); return portal && portal.IsOperational;
    }
    private readonly RaycastHit2D[] passageHits = new RaycastHit2D[64];
    private bool ClearPassage(Vector2 from, Vector2 to)
    {
        Vector2 delta = to-from;
        if (delta.sqrMagnitude < .000001f) return true;
        var filter = new ContactFilter2D(); filter.SetLayerMask(Physics2D.AllLayers); filter.useTriggers=false;
        int count = Physics2D.CircleCast(from,.25f,delta.normalized,filter,passageHits,delta.magnitude);
        if (count == passageHits.Length) return false;
        for(int i=0;i<count;i++)
            if(passageHits[i].collider && !passageHits[i].collider.GetComponentInParent<Person>()) return false;
        return true;
    }
    public string GetPrompt() => "通过停靠通道";
    public void Interact(PlayerInteractor actor)
    {
        if (playerCrossing != null || !ship || !ship.IsDocked || !shipRegion || !stationRegion || !shipPoint || !stationPoint ||
            !Passage || !Passage.IsOperational) return;
        bool fromShip = Vector2.Distance(actor.transform.position, shipPoint.position) <= Vector2.Distance(actor.transform.position, stationPoint.position);
        var destination = fromShip ? stationRegion : shipRegion;
        var entry = fromShip ? shipPoint : stationPoint;
        if (Vector2.Distance(actor.transform.position,entry.position) > actor.interactRadius + .1f) return;
        playerCrossing = StartCoroutine(WalkPlayer(actor,destination));
        InteractionInputGuard.ConsumeCurrentFrame();
    }
    private IEnumerator WalkPlayer(PlayerInteractor actor, NavigationRegion destination)
    {
        var person = actor.GetComponent<Person>();
        var passage = Passage;
        var visual = ship.GetComponent<ShipVisualController>();
        MonoBehaviour movement = visual ? visual.playerMoveScript : null;
        bool restoreMovement = movement && movement.enabled;
        bool restoreInteraction = actor.enabled;
        try
        {
            actor.enabled=false;
            if (movement) movement.enabled = false;
            float stalled=0; Vector3 last=actor.transform.position;
            while(actor && ship && ship.IsDocked && passage && passage.IsOperational)
            {
                if (person && ReservationManager.Instance && !ReservationManager.Instance.TryReserve(person,passage))
                { yield return null; continue; }
                passage.SetOpen(true);
                float speed = person ? Mathf.Max(.01f,person.MoveSpeed+person.MoveSpeedSlow) : 3f;
                MovementStatus status = passage.WalkStep(actor.transform,destination,speed,Time.deltaTime);
                if(person) person.IsRun = status==MovementStatus.Running;
                if(status==MovementStatus.Arrived || status==MovementStatus.Failed) break;
                stalled = (actor.transform.position-last).sqrMagnitude > .000001f ? 0 : stalled+Time.deltaTime;
                last=actor.transform.position;
                if(stalled>5) break;
                yield return null;
            }
        }
        finally
        {
            if(passage) passage.SetOpen(false);
            if(person) { person.IsRun=false; ReservationManager.Instance?.Release(person,passage); }
            if(movement && restoreMovement) movement.enabled=true;
            if(actor && restoreInteraction) actor.enabled=true;
            playerCrossing=null;
        }
    }
}
