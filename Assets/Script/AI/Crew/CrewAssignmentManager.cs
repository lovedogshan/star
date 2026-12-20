using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class CrewShipEntry
{
    public string Id;
    public string Name;
    public SpaceshipData Data;
    public ShipCrewManifest Instance;
}

[DisallowMultipleComponent]
public sealed class CrewAssignmentManager : MonoBehaviour
{
    public PlayerSpaceshipData playerShips;
    public ShipCrewManifest currentShip;
    public event Action Changed;
    private readonly Dictionary<CrewMember, CrewTransferTask> transfers = new Dictionary<CrewMember, CrewTransferTask>();
    private readonly List<CrewTransferTask> invalid = new List<CrewTransferTask>();

    public bool IsOwned(ShipCrewManifest ship) => ship && ship.IsPlayerOwned(playerShips);

    public List<CrewShipEntry> GetShips()
    {
        var result = new List<CrewShipEntry>();
        var byId = new Dictionary<string, CrewShipEntry>();
        if (!playerShips || playerShips.ownedShipIDs == null) return result;
        foreach (string id in playerShips.ownedShipIDs)
        {
            if (string.IsNullOrWhiteSpace(id) || byId.ContainsKey(id)) continue;
            var data = playerShips.allAvailableShips?.Find(value => value && value.shipID == id);
            var entry = new CrewShipEntry { Id = id, Data = data, Name = data ? data.shipName : id };
            byId.Add(id, entry); result.Add(entry);
        }
        foreach (var ship in ShipCrewManifest.Active)
        {
            if (!IsOwned(ship)) continue;
            ship.ResolveReferences();
            if (!byId.TryGetValue(ship.shipData.shipID, out var entry)) continue;
            // 同一资产出现多个实例时，优先当前控制船；其余保持稳定，不重复显示资产。
            if (!entry.Instance || ship == PreferredShip()) entry.Instance = ship;
        }
        var preferred = PreferredShip();
        result.Sort((a, b) =>
        {
            int pa = Priority(a.Instance, preferred), pb = Priority(b.Instance, preferred);
            return pa != pb ? pa.CompareTo(pb) : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        });
        return result;
    }

    private static int Priority(ShipCrewManifest ship, ShipCrewManifest preferred)
        => ship && ship == preferred ? 0 : 1;

    public ShipCrewManifest PreferredShip()
    {
        if (IsOwned(currentShip) && currentShip.Ship && currentShip.Ship.IsDocked) return currentShip;
        var control = GameControlManager.Instance;
        if (control && control.currentShip)
        {
            var controlled = control.currentShip.GetComponent<ShipCrewManifest>();
            if (IsOwned(controlled)) return controlled;
        }
        if (IsOwned(currentShip)) return currentShip;
        return null;
    }

    public bool Validate(CrewMember member, ShipCrewManifest ship, bool boarding, out string reason)
    {
        if (!IsOwned(ship)) { reason = "目标飞船不属于玩家或尚未生成"; return false; }
        if (!member || !member.IsAvailable) { reason = "船员不可用"; return false; }
        if (!TaskController.Instance || !CommandSystem.Instance || !TaskController.Instance.People.Contains(member.Person))
        { reason = "船员尚未接入任务系统"; return false; }
        if (!member.Person.Navigation || !member.Person.CurrentRegion || !member.Person.CurrentRegion.IsReady)
        { reason = "船员所在区域尚未就绪"; return false; }
        if (!boarding && member.assignedShip != ship) { reason = "该船员没有分配给此船"; return false; }
        // 已在站外的解除分配不需要再次跨越通道，但不能在另一艘船内直接解除。
        bool alreadyOutside = !boarding && member.Person.CurrentRegion == ship.Station;
        if (!alreadyOutside && !ship.CanUsePassage(out reason)) return false;
        var target = boarding ? ship.Interior : ship.Station;
        if (!target || !target.IsReady || target.Grid == null) { reason = "目标导航区域未配置"; return false; }
        if (!AirlockPortal.TryFindRoute(member.Person, member.Person.CurrentRegionId, target.RegionId, routeBuffer))
        { reason = "船员与目标之间没有开放路线"; return false; }
        foreach (var portal in routeBuffer)
            if (!portal.WalkThrough) { reason = "上下船仅支持连续步行通道"; return false; }
        var current = member.Person.IBehavior.CurrentTask;
        if (current != null && current.IsEmergency && !(current is CrewTransferTask))
        { reason = "船员正在执行紧急任务"; return false; }
        var carry = member.GetComponent<PersonCarry>();
        if (carry && carry.Cargo && !IsOpen(member.Person.CurrentRegion, CellAt(member.Person.CurrentRegion, member.transform.position)))
        { reason = "当前位置无法安全放下携带货物"; return false; }
        reason = null; return true;
    }
    private readonly List<AirlockPortal> routeBuffer = new List<AirlockPortal>();

    public CommandResult Submit(ShipCrewManifest ship, IList<CrewMember> selected, bool boarding)
    {
        if (selected == null || selected.Count == 0) return CommandResult.Failure(boarding ? "请勾选要上船的船员" : "请取消勾选要下船的已分配船员");
        var plans = new List<CrewTransferTask>();
        var releaseOutside = new List<CrewMember>();
        var unique = new HashSet<CrewMember>();
        foreach (var member in selected)
        {
            if (!unique.Add(member)) continue;
            if (!Validate(member, ship, boarding, out string reason)) return CommandResult.Failure((member ? member.name : "船员") + "：" + reason);
            if (member.Transfer != null && member.Transfer.Ship == ship && member.Transfer.Boarding == boarding) continue;
            if (!boarding && member.Person.CurrentRegion == ship.Station) { releaseOutside.Add(member); continue; }
            var target = boarding ? ship.Interior : ship.Station;
            if (!TryFindSlot(ship, member, target, boarding, plans, out Vector2Int cell))
                return CommandResult.Failure(member.name + "：没有可用且可到达的集合位置");
            plans.Add(new CrewTransferTask(this, member, ship, target, cell, boarding));
        }
        // 所有人完成预检后才修改任务和分配，避免某人校验失败时只执行一半。
        foreach (var member in releaseOutside)
        {
            CancelTransfer(member);
            member.assignedShip = null; member.TransferStatus = "已下船并取消分配";
        }
        foreach (var plan in plans)
        {
            var member = plan.Member;
            CancelTransfer(member);
            var oldTasks = new List<AITask>(member.Person.IBehavior.AITasks);
            foreach (var task in oldTasks) TaskController.Instance.CancelTask(task);
            member.Person.Navigation.Cancel();
            var carry = member.GetComponent<PersonCarry>();
            if (carry && carry.Cargo) carry.Drop();
            member.Transfer = plan; member.TransferStatus = plan.Boarding ? "等待上船" : "等待下船";
            transfers[member] = plan;
            var result = CommandSystem.Instance.IssueTask(plan, CommandType.Work,
                (boarding ? "上船：" : "下船：") + ship.DisplayName, member.Person, false, true, true);
            if (!result.Succeeded)
            {
                plan.AbortSafe(); Changed?.Invoke();
                return CommandResult.Failure(member.name + "：" + result.Message);
            }
            if (boarding) member.assignedShip = ship;
        }
        Changed?.Invoke();
        return CommandResult.Success(boarding ? "已提交登船指令" : "已提交下船指令，下船成功后解除分配");
    }

    public void CancelTransfer(CrewMember member)
    {
        if (!member || member.Transfer == null) return;
        if (TaskController.Instance) TaskController.Instance.CancelTask(member.Transfer);
        else member.Transfer.AbortSafe();
    }
    internal void Complete(CrewTransferTask task)
    {
        if (!task.Member || task.Member.Transfer != task) return;
        if (task.Boarding) task.Member.assignedShip = task.Ship;
        else if (task.Member.assignedShip == task.Ship) task.Member.assignedShip = null;
        task.Member.TransferStatus = task.Boarding ? null : "已下船并取消分配";
        task.Member.Transfer = null; transfers.Remove(task.Member); Changed?.Invoke();
    }
    internal void Fail(CrewTransferTask task, string reason)
    {
        if (task.Member && task.Member.Transfer == task)
        { task.Member.Transfer = null; task.Member.TransferStatus = reason; }
        transfers.Remove(task.Member); Changed?.Invoke();
    }
    private void Update()
    {
        invalid.Clear();
        foreach (var task in transfers.Values)
            if (!task.Member || !task.Member.IsAvailable || !IsOwned(task.Ship) || !task.Ship.CanUsePassage(out _) ||
                task.State == Constants.TaskState.abort) invalid.Add(task);
        foreach (var task in invalid)
        {
            if (TaskController.Instance) TaskController.Instance.CancelTask(task);
            else task.AbortSafe();
        }
    }
    private void OnDisable()
    {
        invalid.Clear(); invalid.AddRange(transfers.Values);
        foreach (var task in invalid)
        {
            if (TaskController.Instance) TaskController.Instance.CancelTask(task);
            else task.AbortSafe();
        }
    }
    public static bool BlocksDeparture(DockableShip2D ship)
    {
        foreach (var member in CrewMember.Active)
            if (member && member.Transfer != null && member.Transfer.Ship && member.Transfer.Ship.Ship == ship) return true;
        return false;
    }

    private bool TryFindSlot(ShipCrewManifest ship, CrewMember member, NavigationRegion target, bool boarding,
        List<CrewTransferTask> plans, out Vector2Int chosen)
    {
        chosen = default;
        var anchor = boarding ? ship.boardingPoint : ship.disembarkPoint;
        Vector3 entry = boarding ? ship.DockLink.shipPoint.position : ship.DockLink.stationPoint.position;
        Vector2Int center = CellAt(target, anchor ? anchor.position : entry);
        var candidates = new List<Vector2Int>();
        for (int x = -8; x <= 8; x++) for (int y = -8; y <= 8; y++)
            candidates.Add(center + new Vector2Int(x, y));
        candidates.Sort((a, b) => (a - center).sqrMagnitude.CompareTo((b - center).sqrMagnitude));
        Vector2Int from = CellAt(target, member.Person.CurrentRegion == target ? member.transform.position : entry);
        var finder = new FindPath { pathGrid = target.Grid };
        var blocked = new HashSet<Vector2Int>();
        var body = member.GetComponent<Collider2D>();
        float radius = body ? Mathf.Max(.05f, Mathf.Max(body.bounds.extents.x, body.bounds.extents.y)) : .2f;
        // 空间站网格不会随停靠飞船重新烘焙；集合点和路径还必须避开当前实体墙体。
        foreach (var candidate in candidates)
        {
            Vector2 world = target.CoordinateRoot.TransformPoint(new Vector3(candidate.x, candidate.y, 0));
            int count = Physics2D.OverlapCircleNonAlloc(world, radius, slotHits);
            if (count == slotHits.Length) { blocked.Add(candidate); continue; }
            for (int i = 0; i < count; i++)
                if (slotHits[i] && !slotHits[i].isTrigger && !slotHits[i].GetComponentInParent<Person>())
                { blocked.Add(candidate); break; }
        }
        blocked.Remove(from);
        foreach (var cell in candidates)
        {
            if (!IsOpen(target, cell) || blocked.Contains(cell) || IsOccupied(target, cell, member, plans)) continue;
            Vector3 world = target.CoordinateRoot.TransformPoint(new Vector3(cell.x, cell.y, 0));
            if (Vector2.Distance(world, entry) < 1.25f || !target.AllowsFloorPosition(world,radius)) continue;
            if (!finder.FindingPath(from, cell, out var path, 0, blocked) ||
                !IsPathClear(target, member.Person.CurrentRegion == target ? member.transform.position : entry, path, radius)) continue;
            chosen = cell; return true;
        }
        return false;
    }
    private readonly Collider2D[] slotHits = new Collider2D[32];
    private readonly RaycastHit2D[] slotPathHits = new RaycastHit2D[32];
    private bool IsPathClear(NavigationRegion region, Vector2 start, List<Vector2Int> path, float radius)
    {
        var filter = new ContactFilter2D(); filter.SetLayerMask(Physics2D.AllLayers); filter.useTriggers = false;
        foreach (var cell in path)
        {
            Vector2 end = region.CoordinateRoot.TransformPoint(new Vector3(cell.x, cell.y, 0));
            if (!region.AllowsFloorSegment(start,end,radius)) return false;
            Vector2 delta = end - start;
            if (delta.sqrMagnitude > .0004f)
            {
                int count = Physics2D.CircleCast(start, radius, delta.normalized, filter, slotPathHits, delta.magnitude + .02f);
                if (count == slotPathHits.Length) return false;
                for (int i = 0; i < count; i++)
                {
                    var hit = slotPathHits[i];
                    if (!hit.collider || hit.collider.isTrigger || hit.collider.GetComponentInParent<Person>() || hit.distance >= delta.magnitude - .02f) continue;
                    // 与现有导航相同，允许从已接触的墙边向外离开。
                    if (hit.distance <= .001f && (end - hit.collider.ClosestPoint(end)).sqrMagnitude >
                        (start - hit.collider.ClosestPoint(start)).sqrMagnitude + .0001f) continue;
                    return false;
                }
            }
            start = end;
        }
        return true;
    }
    private bool IsOccupied(NavigationRegion region, Vector2Int cell, CrewMember self, List<CrewTransferTask> plans)
    {
        foreach (var plan in plans) if (plan.Destination == region && plan.Cell == cell) return true;
        foreach (var task in transfers.Values) if (task.Member != self && task.Destination == region && task.Cell == cell) return true;
        foreach (var member in CrewMember.Active)
            if (member && member != self && member.Person && member.Person.CurrentRegion == region && CellAt(region, member.transform.position) == cell) return true;
        return false;
    }
    internal static Vector2Int CellAt(NavigationRegion region, Vector3 world)
    { var local = region.CoordinateRoot.InverseTransformPoint(world); return new Vector2Int(Mathf.RoundToInt(local.x), Mathf.RoundToInt(local.y)); }
    internal static bool IsOpen(NavigationRegion region, Vector2Int cell)
        => region && region.Grid != null && region.Grid.ToPathNode(cell, out PathNode node) && node != null && !node.isCollision;
}
