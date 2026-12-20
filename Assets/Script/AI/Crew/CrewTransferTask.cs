using UnityEngine;

// 通过现有导航逐帧上下船，完成后由管理器提交归属变化。
public sealed class CrewTransferTask : AITask
{
    public readonly CrewMember Member;
    public readonly ShipCrewManifest Ship;
    public readonly NavigationRegion Destination;
    public readonly Vector2Int Cell;
    public readonly bool Boarding;
    private readonly CrewAssignmentManager owner;
    private float progressAt;
    private Vector3 lastLocal;
    private int lastRegion;
    private bool finished;
    private readonly System.Collections.Generic.List<AirlockPortal> route = new System.Collections.Generic.List<AirlockPortal>();
    public string FailureReason { get; private set; }
    public Vector3 Position => Destination ? Destination.CoordinateRoot.TransformPoint(new Vector3(Cell.x, Cell.y, 0)) : Vector3.zero;
    public override int AIID => 33;
    public override Constants.WorkKind WorkKind => Constants.WorkKind.None;
    public override Vector2 TargetPoint => Position;
    public override bool TryGetTargetPosition(out Vector3 position) { position = Position; return Destination; }
    public override bool CanAssignTo(Person person) => !finished && Member && Member.Person == person && Member.IsAvailable;

    public CrewTransferTask(CrewAssignmentManager manager, CrewMember member, ShipCrewManifest ship,
        NavigationRegion destination, Vector2Int cell, bool boarding)
    {
        owner = manager; Member = member; Ship = ship; Destination = destination; Cell = cell; Boarding = boarding;
        RegionId = destination.RegionId; IsEmergency = true; Level = 100; progressAt = Time.time;
        AIActions.Add(new TransferAction(this));
    }

    public MovementStatus Step()
    {
        if (finished) return MovementStatus.Failed;
        if (!Member || !Member.IsAvailable || !Person || !Ship || !Destination || !owner.IsOwned(Ship))
            return Fail("船员或目标飞船已失效");
        if (!Ship.CanUsePassage(out string reason)) return Fail(reason);
        if (Destination.Grid == null || !Destination.Grid.ToPathNode(Cell, out PathNode node) || node == null || node.isCollision)
            return Fail("集合位置已不可通行，请重试");
        if (!AirlockPortal.TryFindRoute(Person, Person.CurrentRegionId, Destination.RegionId, route)) return Fail("上下船路线已关闭");
        foreach (var portal in route) if (!portal.WalkThrough) return Fail("上下船路线必须为连续步行通道");
        Member.TransferStatus = Boarding ? "正在上船" : "正在下船";
        var status = Person.Navigation.Navigate(null, Position, .15f, false, 0, Destination);
        Vector3 local = Person.CurrentRegion ? Person.CurrentRegion.CoordinateRoot.InverseTransformPoint(Person.transform.position) : Person.transform.position;
        if (lastRegion != Person.CurrentRegionId || (lastLocal - local).sqrMagnitude > .0025f)
        { lastRegion = Person.CurrentRegionId; lastLocal = local; progressAt = Time.time; }
        if (status == MovementStatus.Failed) return Fail(Person.Navigation.FailureReason ?? "路线不可达");
        if (Time.time - progressAt > 30) return Fail("通道拥堵或长时间没有移动，请重试");
        if (status == MovementStatus.Arrived)
        {
            if (Person.CurrentRegion != Destination || Vector2.Distance(Person.transform.position, Position) > .3f)
                return Fail("尚未到达目标区域的集合位置");
            finished = true; Person.Navigation.Cancel();
            owner.Complete(this);
        }
        return status;
    }

    private MovementStatus Fail(string reason) { FailureReason = reason; return MovementStatus.Failed; }
    public override void Pause() { Person?.Navigation?.Cancel(); progressAt = Time.time; }
    public override void Abort()
    {
        if (!finished)
        {
            finished = true;
            if (Person) Person.Navigation?.Cancel();
            owner.Fail(this, FailureReason ?? "已取消上下船，可重新提交");
        }
        base.Abort();
    }
    private sealed class TransferAction : AIAction
    {
        private readonly CrewTransferTask task;
        public TransferAction(CrewTransferTask task) : base(task) { this.task = task; }
        public override void Execute()
        {
            var result = task.Step();
            if (result == MovementStatus.Arrived) ActionState = AIActionState.Success;
            else if (result == MovementStatus.Failed) ActionState = AIActionState.Fail;
        }
    }
}
