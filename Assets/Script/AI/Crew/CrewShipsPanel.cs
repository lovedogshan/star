using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

// 在命令面板内维护船只列表与勾选草稿，按钮提交前不改变实际归属。
public sealed class CrewShipsPanel
{
    private readonly CrewAssignmentManager manager;
    private readonly VisualElement panel;
    private readonly ScrollView ships;
    private readonly Label details;
    private readonly ScrollView crew;
    private readonly Label feedback;
    private readonly Button assign;
    private readonly Button board;
    private readonly Button leave;
    private readonly Dictionary<CrewMember, bool> draft = new Dictionary<CrewMember, bool>();
    private CrewShipEntry selected;
    private bool editing;
    private bool dirty = true;
    private float nextRefresh;
    private string signature;
    public bool Visible => panel.style.display == DisplayStyle.Flex;

    public CrewShipsPanel(VisualElement root, CrewAssignmentManager manager)
    {
        this.manager = manager;
        panel = new VisualElement { name = "command-ships-panel" };
        panel.AddToClassList("crew-ships-panel"); panel.style.display = DisplayStyle.None;
        var heading = new VisualElement(); heading.AddToClassList("crew-heading");
        heading.Add(new Label("船只"));
        heading.Add(new Button(Hide) { text = "关闭" }); panel.Add(heading);
        var body = new VisualElement(); body.AddToClassList("crew-body"); panel.Add(body);
        ships = new ScrollView(); ships.AddToClassList("crew-ship-list"); body.Add(ships);
        var right = new VisualElement(); right.AddToClassList("crew-details"); body.Add(right);
        details = new Label(); details.style.whiteSpace = WhiteSpace.Normal; right.Add(details);
        assign = new Button(() => { editing = true; ResetDraft(); dirty = true; Refresh(); }) { text = "分配船员" };
        right.Add(assign);
        crew = new ScrollView(); crew.style.flexGrow = 1; right.Add(crew);
        var actions = new VisualElement(); actions.AddToClassList("crew-heading"); right.Add(actions);
        board = new Button(() => Submit(true)) { text = "上船" }; actions.Add(board);
        leave = new Button(() => Submit(false)) { text = "下船并取消分配" }; actions.Add(leave);
        actions.Add(new Button(() => { editing = false; draft.Clear(); dirty = true; Refresh(); }) { text = "返回" });
        feedback = new Label(); feedback.style.whiteSpace = WhiteSpace.Normal; right.Add(feedback);
        root.Add(panel);
        manager.Changed += MarkDirty;
    }

    public void Dispose() { if (manager) manager.Changed -= MarkDirty; panel.RemoveFromHierarchy(); }
    private void MarkDirty() { dirty = true; }
    public void Toggle()
    {
        if (Visible) { Hide(); return; }
        panel.style.display = DisplayStyle.Flex;
        selected = null; editing = false; draft.Clear(); feedback.text = string.Empty;
        dirty = true; nextRefresh = 0; Refresh();
    }
    public void Hide() { panel.style.display = DisplayStyle.None; }
    public void Tick()
    {
        if (!Visible || Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + .5f; Refresh();
    }

    private List<CrewMember> Members()
    {
        var members = new List<CrewMember>();
        foreach (var member in CrewMember.Active)
            if (member && member.playerControlled && member.Person && member.Person.IBehavior && !member.GetComponent<ShopNPC>()) members.Add(member);
        members.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        return members;
    }

    private void ResetDraft()
    {
        draft.Clear();
        foreach (var member in Members()) draft[member] = selected?.Instance && member.assignedShip == selected.Instance;
    }

    private void Refresh()
    {
        var entries = manager.GetShips();
        CrewShipEntry replacement = selected == null ? null : entries.Find(value => value.Id == selected.Id);
        bool selectionChanged = selected != null && replacement == null;
        selected = replacement ?? (entries.Count > 0 ? entries[0] : null);
        if (selectionChanged) { editing = false; draft.Clear(); }
        var members = Members();
        var hash = new StringBuilder();
        hash.Append(selected?.Id).Append(editing);
        foreach (var entry in entries) hash.Append(entry.Id).Append(entry.Instance ? entry.Instance.GetInstanceID() : 0)
            .Append(entry.Instance && entry.Instance.Ship ? entry.Instance.Ship.State.ToString() : "未生成");
        foreach (var member in members) hash.Append(member.GetInstanceID()).Append(member.assignedShip ? member.assignedShip.GetInstanceID() : 0)
            .Append(member.IsAvailable).Append(selected?.Instance ? member.StatusFor(selected.Instance) : string.Empty);
        string current = hash.ToString();
        if (!dirty && current == signature) return;
        dirty = false; signature = current;
        ships.Clear(); crew.Clear();
        foreach (var entry in entries)
        {
            var chosen = entry;
            string tag = entry.Instance && entry.Instance == manager.PreferredShip()
                ? entry.Instance.Ship.IsDocked ? "〔当前停靠〕" : "〔当前船只〕" : string.Empty;
            var button = new Button(() =>
            {
                selected = chosen; editing = false; draft.Clear(); feedback.text = string.Empty;
                dirty = true; Refresh();
            }) { text = entry.Name + tag + (entry.Instance ? string.Empty : "〔未在场景生成〕") };
            button.AddToClassList("crew-ship-item");
            button.EnableInClassList("selected", selected != null && entry.Id == selected.Id);
            ships.Add(button);
        }
        var ship = selected?.Instance;
        assign.SetEnabled(ship); board.style.display = leave.style.display = editing ? DisplayStyle.Flex : DisplayStyle.None;
        if (!ship)
        {
            details.text = selected == null ? "没有可显示的玩家飞船" : selected.Name + "\n当前未在场景中生成，不能上下船";
            board.SetEnabled(false); leave.SetEnabled(false); return;
        }
        int assigned = 0, onboard = 0;
        foreach (var member in members)
            if (member.assignedShip == ship) { assigned++; if (member.Person.CurrentRegion == ship.Interior) onboard++; }
        details.text = ship.DisplayName + "\n" + (ship.Ship.IsDocked ? "已停靠" : "未停靠") +
            " · 已分配 " + assigned + " 人 · 在船内 " + onboard + " 人\n" +
            (editing ? "勾选后点上船；取消勾选后点下船，成功离船后解除分配。" : "点击分配船员选择人员。");
        int toBoard = 0, toLeave = 0;
        foreach (var member in members)
        {
            if (!editing && member.assignedShip != ship && member.Transfer?.Ship != ship) continue;
            if (!draft.ContainsKey(member)) draft[member] = member.assignedShip == ship;
            var row = new VisualElement(); row.AddToClassList("crew-member-row");
            string text = member.name + " · " + member.StatusFor(ship);
            if (editing)
            {
                var chosen = member;
                var toggle = new Toggle(text); toggle.SetValueWithoutNotify(draft[member]);
                toggle.SetEnabled(member.IsAvailable);
                toggle.RegisterValueChangedCallback(evt => { draft[chosen] = evt.newValue; dirty = true; });
                row.Add(toggle);
                if (draft[member] && (member.assignedShip != ship || member.Person.CurrentRegion != ship.Interior || member.Transfer != null)) toBoard++;
                if (!draft[member] && member.assignedShip == ship) toLeave++;
            }
            else row.Add(new Label(text));
            if (member.Transfer != null)
            {
                var chosen = member;
                row.Add(new Button(() => manager.CancelTransfer(chosen)) { text = "取消移动" });
            }
            crew.Add(row);
        }
        board.text = "上船（" + toBoard + "）"; leave.text = "下船并取消分配（" + toLeave + "）";
        board.SetEnabled(toBoard > 0); leave.SetEnabled(toLeave > 0);
    }

    private void Submit(bool boarding)
    {
        var ship = selected?.Instance;
        if (!ship) { feedback.text = "请先选择场景中可用的飞船"; return; }
        var selectedMembers = new List<CrewMember>();
        foreach (var member in Members())
        {
            if (!draft.TryGetValue(member, out bool value)) continue;
            if (boarding && value && (member.assignedShip != ship || member.Person.CurrentRegion != ship.Interior || member.Transfer != null) ||
                !boarding && !value && member.assignedShip == ship) selectedMembers.Add(member);
        }
        var result = manager.Submit(ship, selectedMembers, boarding);
        feedback.text = result.Message;
        dirty = true; Refresh();
    }
}
