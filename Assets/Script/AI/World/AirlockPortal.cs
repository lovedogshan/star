using System.Collections.Generic;
using UnityEngine;

public class AirlockPortal : MonoBehaviour
{
    private static readonly List<AirlockPortal> Portals = new List<AirlockPortal>();

    [SerializeField]
    private NavigationRegion interiorRegion;
    [SerializeField]
    private NavigationRegion exteriorRegion;
    [SerializeField]
    private Transform interiorPoint;
    [SerializeField]
    private Transform exteriorPoint;
    [SerializeField]
    private bool isOperational = true;
    [SerializeField]
    private bool isOpen;
    [SerializeField]
    private float cycleDuration = 1.5f;
    // Dock passages walk across their world-space gap; EVA airlocks retain their cycle.
    public bool WalkThrough { get; private set; }

    public NavigationRegion InteriorRegion => interiorRegion;
    public NavigationRegion ExteriorRegion => exteriorRegion;
    public Transform InteriorPoint => interiorPoint ? interiorPoint : transform;
    public Transform ExteriorPoint => exteriorPoint ? exteriorPoint : transform;
    public bool IsOperational => isOperational;
    public bool IsOpen => isOpen;
    public float CycleDuration => Mathf.Max(0f, cycleDuration);
    public void Configure(NavigationRegion from, NavigationRegion to, Transform fromPoint, Transform toPoint)
    { interiorRegion = from; exteriorRegion = to; interiorPoint = fromPoint; exteriorPoint = toPoint; }
    public void SetOperational(bool value) { isOperational = value; }
    public void SetWalkThrough(bool value) { WalkThrough = value; }

    public MovementStatus WalkStep(Transform actor, NavigationRegion destination, float speed, float deltaTime)
    {
        if (!WalkThrough || !isOperational || !actor || !destination ||
            destination != interiorRegion && destination != exteriorRegion) return MovementStatus.Failed;
        Vector3 exit = GetExitPosition(destination.RegionId);
        Vector2 delta = Vector2.ClampMagnitude((Vector2)(exit - actor.position), Mathf.Max(0f, speed * deltaTime));
        var person = actor.GetComponent<Person>();
        if (person) person.TryMoveSafely(delta, out _);
        else
        {
            var body = actor.GetComponent<Collider2D>();
            float length = delta.magnitude;
            if (body && body.enabled && length > .00001f)
            {
                var filter = new ContactFilter2D(); filter.SetLayerMask(Physics2D.AllLayers); filter.useTriggers = false;
                int hits = body.Cast(delta / length, filter, walkHits, length + .01f);
                for (int i = 0; i < hits; i++)
                    if (walkHits[i].collider && !walkHits[i].collider.transform.IsChildOf(actor))
                        length = Mathf.Min(length, Mathf.Max(0f, walkHits[i].distance - .01f));
                delta = delta.normalized * length;
            }
            actor.position += (Vector3)delta;
        }
        if (Vector2.Distance(actor.position, exit) > .001f) return MovementStatus.Running;
        // Only ownership changes here. Never assign the actor's position to the exit.
        actor.SetParent(destination.CoordinateRoot, true);
        if (person) person.SetCurrentRegion(destination);
        var carry = actor.GetComponent<PersonCarry>();
        if (carry && carry.Cargo) carry.Cargo.SetRegion(destination);
        return MovementStatus.Arrived;
    }
    private readonly RaycastHit2D[] walkHits = new RaycastHit2D[32];

    private void OnEnable()
    {
        if (!Portals.Contains(this))
        {
            Portals.Add(this);
        }
    }

    private void OnDisable()
    {
        Portals.Remove(this);
    }

    public bool Connects(int fromRegionId, int toRegionId)
    {
        if (!interiorRegion || !exteriorRegion)
        {
            return false;
        }

        return interiorRegion.RegionId == fromRegionId && exteriorRegion.RegionId == toRegionId ||
               exteriorRegion.RegionId == fromRegionId && interiorRegion.RegionId == toRegionId;
    }

    public bool CanTraverse(Person person, int destinationRegionId)
    {
        return person && CanTraverseFrom(person, person.CurrentRegionId, destinationRegionId);
    }

    public bool CanTraverseFrom(Person person, int fromRegionId, int destinationRegionId)
    {
        if (!isOperational || !person || !Connects(fromRegionId, destinationRegionId))
        {
            return false;
        }

        bool enteringExterior = exteriorRegion && exteriorRegion.RegionId == destinationRegionId && exteriorRegion.Domain == NavigationDomain.ExteriorSpace;
        return !enteringExterior || person.EvaCapability && person.EvaCapability.CanEva;
    }

    public Vector3 GetEntryPosition(int fromRegionId)
    {
        return interiorRegion && interiorRegion.RegionId == fromRegionId ? InteriorPoint.position : ExteriorPoint.position;
    }

    public Vector3 GetExitPosition(int destinationRegionId)
    {
        return exteriorRegion && exteriorRegion.RegionId == destinationRegionId ? ExteriorPoint.position : InteriorPoint.position;
    }

    public NavigationRegion GetRegion(int regionId)
    {
        if (interiorRegion && interiorRegion.RegionId == regionId)
        {
            return interiorRegion;
        }

        return exteriorRegion && exteriorRegion.RegionId == regionId ? exteriorRegion : null;
    }

    public NavigationRegion GetOtherRegion(int regionId)
    {
        if (interiorRegion && interiorRegion.RegionId == regionId)
        {
            return exteriorRegion;
        }

        return exteriorRegion && exteriorRegion.RegionId == regionId ? interiorRegion : null;
    }

    public void SetOpen(bool value)
    {
        isOpen = value;
    }

    public static bool TryFind(int fromRegionId, int toRegionId, out AirlockPortal portal)
    {
        portal = Portals.Find(item => item && item.isOperational && item.Connects(fromRegionId, toRegionId));
        return portal;
    }

    public static bool CanTravel(Person person, int fromRegionId, int toRegionId)
    {
        if (!person) return false;
        if (fromRegionId == toRegionId) return true;
        List<AirlockPortal> route = new List<AirlockPortal>();
        return TryFindRoute(person, fromRegionId, toRegionId, route);
    }

    public static bool TryFindRoute(Person person, int fromRegionId, int toRegionId, List<AirlockPortal> route)
    {
        route.Clear();
        if (!person)
        {
            return false;
        }

        if (fromRegionId == toRegionId)
        {
            return true;
        }

        Queue<int> open = new Queue<int>();
        HashSet<int> visited = new HashSet<int>();
        Dictionary<int, int> previousRegion = new Dictionary<int, int>();
        Dictionary<int, AirlockPortal> previousPortal = new Dictionary<int, AirlockPortal>();
        open.Enqueue(fromRegionId);
        visited.Add(fromRegionId);

        while (open.Count > 0)
        {
            int current = open.Dequeue();
            foreach (AirlockPortal portal in Portals)
            {
                if (!portal || !portal.isOperational)
                {
                    continue;
                }

                NavigationRegion nextRegion = portal.GetOtherRegion(current);
                if (!nextRegion || visited.Contains(nextRegion.RegionId) || !portal.CanTraverseFrom(person, current, nextRegion.RegionId))
                {
                    continue;
                }

                visited.Add(nextRegion.RegionId);
                previousRegion[nextRegion.RegionId] = current;
                previousPortal[nextRegion.RegionId] = portal;
                if (nextRegion.RegionId == toRegionId)
                {
                    int cursor = toRegionId;
                    while (cursor != fromRegionId)
                    {
                        route.Add(previousPortal[cursor]);
                        cursor = previousRegion[cursor];
                    }

                    route.Reverse();
                    return true;
                }

                open.Enqueue(nextRegion.RegionId);
            }
        }

        return false;
    }
}
