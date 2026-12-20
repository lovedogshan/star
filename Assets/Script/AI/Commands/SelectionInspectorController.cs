using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.UIElements;
using Button = UnityEngine.UIElements.Button;
using Toggle = UnityEngine.UIElements.Toggle;

/// <summary>Object-specific controls, independent of the command-mode document.</summary>
[DisallowMultipleComponent]
public sealed class SelectionInspectorController : MonoBehaviour
{
    private SelectionManager selection;
    private CommandOverlayController commands;
    private UIDocument document;
    private GameObject documentObject;
    private VisualElement panel;
    private VisualElement content;
    private Label title;
    private Label details;
    private Label feedback;
    private Button forbid;
    private VisualElement workerList;
    private IntegerField capacity;
    private DropdownField priority;
    private Toggle enabledToggle;
    private Toggle automaticToggle;
    private ZoneFilter draftFilter;
    private readonly Dictionary<string, Toggle> itemToggles = new Dictionary<string, Toggle>();
    private readonly List<RaycastResult> uiHits = new List<RaycastResult>();
    private readonly Dictionary<string, string> catalog = new Dictionary<string, string>();
    private int pointerFrame = -1;
    private int displayedQuantity = -1;
    private bool displayedForbidden;
    public bool HasSelection => selection && selection.Type != WorldSelectionType.None;

    private void Awake()
    {
        commands = GetComponent<CommandOverlayController>();
        selection = GetComponent<SelectionManager>() ?? gameObject.AddComponent<SelectionManager>();
        UIDocument source = GetComponent<UIDocument>();
        documentObject = new GameObject("Object Selection UI");
        // Keep it outside the disabled command UIDocument's visual hierarchy.
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(documentObject, gameObject.scene);
        documentObject.transform.SetParent(transform.parent, false);
        document = documentObject.AddComponent<UIDocument>();
        document.panelSettings = source ? source.panelSettings : null;
        document.sortingOrder = (source ? source.sortingOrder : 0) + 1;
        document.visualTreeAsset = Resources.Load<VisualTreeAsset>("UI/SelectionInspector");
        if (!document.visualTreeAsset)
        {
            Debug.LogError("Missing UI/SelectionInspector layout.", this);
            enabled = false;
            return;
        }
        VisualElement root = document.rootVisualElement;
        root.pickingMode = PickingMode.Ignore;
        VisualElement canvas = root.Q<VisualElement>("selection-canvas");
        canvas.pickingMode = PickingMode.Ignore;
        panel = root.Q<VisualElement>("selection-inspector");
        panel.RegisterCallback<PointerDownEvent>(evt => pointerFrame = Time.frameCount, TrickleDown.TrickleDown);
        title = root.Q<Label>("selection-title");
        details = root.Q<Label>("selection-details");
        feedback = root.Q<Label>("selection-feedback");
        content = root.Q<ScrollView>("selection-content");
        root.Q<UnityEngine.UIElements.Button>("selection-close").clicked += ClearSelection;
        selection.Changed += RefreshSelection;
        RefreshSelection();
    }

    private void OnDestroy()
    {
        if (selection) selection.Changed -= RefreshSelection;
        if (documentObject) Destroy(documentObject);
    }

    private void OnDisable() { if (panel != null) panel.style.display = DisplayStyle.None; }
    private void OnEnable() { if (panel != null) RefreshSelection(); }

    private void Update()
    {
        if (panel == null) return;
        bool piloting = GameControlManager.Instance && GameControlManager.Instance.CurrentMode == GameControlManager.ControlMode.Piloting;
        if (piloting) { if (HasSelection) selection.Clear(); return; }
        if (selection.Type == WorldSelectionType.Cargo && (!selection.Cargo || !selection.Cargo.isActiveAndEnabled || selection.Cargo.IsCarried)) selection.Clear();
        if (selection.Type == WorldSelectionType.Stockpile && (selection.Stockpile == null || !selection.Stockpile.region ||
            !ZoneManager.Instance || ZoneManager.Instance.GetZone(selection.Stockpile.id) != selection.Stockpile)) selection.Clear();
        if (Input.GetKeyDown(KeyCode.Escape)) { selection.Clear(); return; }
        if (selection.Type == WorldSelectionType.CargoArea && (!selection.CargoArea || !selection.CargoArea.isActiveAndEnabled)) selection.Clear();
        if (selection.Cargo)
        {
            if (displayedQuantity != selection.Cargo.quantity)
            {
                displayedQuantity = selection.Cargo.quantity;
                details.text = "数量：" + displayedQuantity;
            }
            if (displayedForbidden != selection.Cargo.Forbidden)
            {
                displayedForbidden = selection.Cargo.Forbidden;
                forbid.text = displayedForbidden ? "允许搬运" : "禁止搬运";
            }
        }
        // Command mode owns its world clicks; ordinary selection remains available outside it.
        if ((!commands || !commands.IsOpen) && Input.GetMouseButtonDown(0) && !IsPointerOverAnyUi()) SelectAtPointer();
    }

    public void SelectCargo(CargoCrate2D value) => selection.SelectCargo(value);
    public void SelectZone(Zone value) => selection.SelectZone(value);
    public void ClearSelection() => selection.Clear();

    private void SelectAtPointer()
    {
        Camera camera = Camera.main;
        if (!camera) return;
        Vector3 world = camera.ScreenToWorldPoint(Input.mousePosition);
        Collider2D[] hits = Physics2D.OverlapPointAll(world);
        CargoCrate2D cargo = hits.Select(h => h.GetComponentInParent<CargoCrate2D>()).FirstOrDefault(c => c && !c.IsCarried);
        if (cargo) { selection.SelectCargo(cargo); return; }
        foreach (var area in CargoInventoryArea.Active)
            if (area.ContainsPoint(world)) { selection.SelectArea(area); return; }
        Person person = hits.Select(h => h.GetComponentInParent<Person>()).FirstOrDefault(p => p && !p.IsDead && p.IBehavior);
        if (person) { selection.SelectWorker(person); selection.Clear(); return; }
        Zone zone = FindContainingZone(world);
        if (zone != null) selection.SelectZone(zone);
        else selection.Clear();
    }

    private void RefreshSelection()
    {
        if (panel == null) return;
        // Ignore the remainder of the click that selected or dismissed this UI.
        pointerFrame = Time.frameCount;
        content.Clear();
        itemToggles.Clear();
        workerList = null;
        feedback.text = string.Empty;
        panel.style.display = HasSelection ? DisplayStyle.Flex : DisplayStyle.None;
        if (selection.Cargo) ShowCargo();
        else if (selection.CargoArea) ShowArea();
        else if (selection.Stockpile != null) ShowZone();
    }

    private void ShowCargo()
    {
        panel.style.height = 320;
        CargoCrate2D cargo = selection.Cargo;
        displayedQuantity = cargo.quantity;
        displayedForbidden = cargo.Forbidden;
        title.text = cargo.DisplayName;
        details.text = "数量：" + cargo.quantity;
        forbid = new Button(() => { if (selection.Cargo) selection.Cargo.ToggleForbidden(); })
        { name = "cargo-forbid", text = cargo.Forbidden ? "允许搬运" : "禁止搬运" };
        content.Add(forbid);
        var amount = new IntegerField("拾取数量") { value = Mathf.Min(25, cargo.quantity), isDelayed = true };
        content.Add(amount);
        content.Add(new Button(() =>
        {
            var control = GameControlManager.Instance;
            var actor = control && control.player ? control.player : PlayerCargoCarrier.Player ? PlayerCargoCarrier.Player.gameObject : null;
            if (!actor) { feedback.text = "找不到玩家角色"; return; }
            var carrier = actor.GetComponent<PlayerCargoCarrier>();
            if (!carrier) carrier = actor.AddComponent<PlayerCargoCarrier>();
            carrier.TryPickUp(cargo, amount.value); feedback.text = carrier.Feedback;
        }) { text = "亲自拾取" });
        if (cargo.InventoryArea)
            content.Add(new Button(() => selection.SelectArea(cargo.InventoryArea)) { text = "选择所在货舱/交货区" });
        if (cargo.TradeOrder != null) content.Add(new Label("交易订单锁定：" + cargo.OrderQuantity));
        content.Add(new Button(() => IssuePriorityHaul(selection.Worker)) { name = "cargo-prioritize", text = "优先搬运" });
        content.Add(new Button(ShowWorkers) { name = "cargo-assign-worker", text = "分配给员工…" });
        workerList = new VisualElement { name = "cargo-workers" };
        content.Add(workerList);
        Zone containingZone = FindContainingZone(cargo.transform.position);
        if (containingZone != null)
            content.Add(new Button(() => selection.SelectZone(containingZone)) { text = "选择所在存放区" });
    }

    private void ShowArea()
    {
        var area = selection.CargoArea;
        panel.style.height = 520;
        title.text = area.displayName;
        details.text = "实体库存：" + area.Used + " / " + area.capacity + " 件\n重量：" + area.UsedMass.ToString("0.##") +
            " / " + area.maxMass.ToString("0.##") + "\n已预留容量：" + area.ReservedCount + " 件";
        foreach (var pair in area.Snapshot())
            content.Add(new Label(pair.Key + "：" + pair.Value + "（可用 " + area.Available(pair.Key) + "）"));
        content.Add(new Button(() =>
        {
            var control = GameControlManager.Instance;
            var carrier = control && control.player ? control.player.GetComponent<PlayerCargoCarrier>() : PlayerCargoCarrier.Player;
            if (!carrier) { feedback.text = "请先拾取物资"; return; }
            carrier.TryDeposit(area); feedback.text = carrier.Feedback;
        }) { text = "存入携带物资" });
        if (area is ShipCargoHold)
        {
            var count = new IntegerField("容量（件）") { value = area.capacity, isDelayed = true };
            var weight = new FloatField("承重上限") { value = area.maxMass, isDelayed = true };
            var automatic = new Toggle("自动搬入货舱") { value = area.allowAutomaticLoading };
            content.Add(count); content.Add(weight); content.Add(automatic);
            content.Add(new Button(() =>
            {
                if (count.value < area.Used + area.ReservedCount || weight.value < area.UsedMass + area.ReservedMass)
                { feedback.text = "上限不能小于实际库存与已预留容量之和"; return; }
                area.capacity = Mathf.Max(0, count.value); area.maxMass = Mathf.Max(0, weight.value);
                area.allowAutomaticLoading = automatic.value; area.Invalidate();
            }) { text = "应用货舱设置" });
        }
        var trader = TraderManager.Instance;
        if (trader)
            foreach (var order in trader.Orders)
            {
                if (order.Hold != area && order.Depot.outputArea != area && order.Depot.receivingArea != area) continue;
                content.Add(new Label((order.Direction == CargoTradeDirection.Buy ? "购买 " : "出售 ") + order.Item.itemName +
                    "：" + order.Delivered + " / " + order.Quantity + " · " + order.PauseReason));
                if (order.State == CargoTradeState.Transporting || order.State == CargoTradeState.LossPending)
                {
                    var selectedOrder = order;
                    content.Add(new Button(() => { selectedOrder.Cancel(); content.Clear(); ShowArea(); }) { text = "取消订单并退货" });
                }
                else if (order.State == CargoTradeState.Returning && order.Delivered == order.PhysicalQuantity)
                {
                    var selectedOrder = order;
                    content.Add(new Button(selectedOrder.RetryReturnSettlement) { text = "重试退货结算" });
                }
            }
    }

    private void ShowWorkers()
    {
        workerList.Clear();
        if (!TaskController.Instance) { feedback.text = "员工管理器尚未就绪。"; return; }
        foreach (Person person in TaskController.Instance.People)
        {
            if (!person || person.IsDead || !person.IBehavior) continue;
            Person selected = person;
            workerList.Add(new Button(() => { selection.SelectWorker(selected); IssuePriorityHaul(selected); }) { text = person.name });
        }
        if (workerList.childCount == 0) feedback.text = "当前没有可用员工。";
    }

    private static Zone FindContainingZone(Vector3 world)
    {
        return ZoneManager.Instance ? ZoneManager.Instance.Zones.FirstOrDefault(z => z.region &&
            z.Contains(ZoneManager.Instance.WorldToCell(z.region, world))) : null;
    }

    private void IssuePriorityHaul(Person worker)
    {
        CargoCrate2D cargo = selection.Cargo;
        if (!cargo) return;
        if (!worker || !worker.IBehavior) { feedback.text = "请先点击员工，或选择“分配给员工”。"; ShowWorkers(); return; }
        if (!CommandSystem.Instance) { feedback.text = "指令系统尚未就绪。"; return; }
        if (!cargo.TryCreateCommandTask(CommandType.Work, worker, out AITask task, out string reason)) { feedback.text = reason; return; }
        CommandResult result = CommandSystem.Instance.IssueTask(task, CommandType.Work, "优先搬运 " + cargo.DisplayName, worker, false, true);
        feedback.text = worker.name + "：" + result.Message;
    }

    private void ShowZone()
    {
        panel.style.height = 560;
        Zone zone = selection.Stockpile;
        title.text = "物资存放区 #" + zone.id;
        details.text = "格子数：" + zone.Cells.Count;
        draftFilter = zone.settings.Clone().filter;
        if (draftFilter.allowedItemIds.Count > 0 || draftFilter.allowedCategories.Count > 0) draftFilter.allowAllItems = false;
        priority = new DropdownField("仓储优先级", new List<string> { "低", "普通", "重要", "紧急" }, Mathf.Clamp(zone.settings.priority, 0, 3)) { name = "storage-priority" };
        capacity = new IntegerField("数量上限（-1 不限）") { name = "storage-capacity", value = zone.settings.capacity, isDelayed = true };
        enabledToggle = new Toggle("启用存放区") { name = "storage-enabled", value = zone.settings.enabled };
        automaticToggle = new Toggle("允许自动搬运") { name = "storage-automatic", value = zone.settings.allowAutomaticTasks };
        content.Add(priority);
        content.Add(capacity);
        content.Add(enabledToggle);
        content.Add(automaticToggle);
        content.Add(new Label("允许存放的物品"));
        VisualElement buttons = new VisualElement();
        buttons.AddToClassList("selection-row");
        buttons.Add(new Button(() => SetAllFilters(true)) { name = "storage-allow-all", text = "全部允许" });
        buttons.Add(new Button(() => SetAllFilters(false)) { name = "storage-allow-none", text = "全部禁止" });
        content.Add(buttons);
        content.Add(new VisualElement { name = "storage-items" });
        AddKnownItemChoices();
        content.Add(new Button(AddKnownItemChoices) { name = "storage-refresh-items", text = "刷新物品列表" });
        content.Add(new Button(ApplyZone) { name = "storage-apply", text = "应用设置" });
        content.Add(new Button(() => { Zone selected = selection.Stockpile; if (selected != null && ZoneManager.Instance) ZoneManager.Instance.DeleteZone(selected.id); selection.Clear(); })
            { name = "storage-delete", text = "删除存放区" });
    }

    private void AddKnownItemChoices()
    {
        // Keep previously seen definitions available after the last world stack is removed.
        foreach (item definition in Resources.FindObjectsOfTypeAll<item>()) AddCatalogItem(definition.itemID, definition.itemName);
        foreach (TraderManager trader in FindObjectsOfType<TraderManager>())
            foreach (item definition in trader.itemDatabase) if (definition) AddCatalogItem(definition.itemID, definition.itemName);
        foreach (CargoCrate2D cargo in CargoCrate2D.Active) if (cargo) AddCatalogItem(cargo.ItemId, cargo.DisplayName);
        foreach (string id in draftFilter.allowedItemIds.Concat(draftFilter.forbiddenItemIds)) AddCatalogItem(id, id);
        VisualElement list = content.Q<VisualElement>("storage-items");
        foreach (var entry in catalog.OrderBy(p => p.Value))
        {
            if (itemToggles.ContainsKey(entry.Key)) continue;
            string id = entry.Key;
            Toggle toggle = new Toggle(entry.Value) { name = "storage-item-" + id, tooltip = id };
            toggle.SetValueWithoutNotify(draftFilter.Accepts(id, CatalogCategory(id)));
            toggle.RegisterValueChangedCallback(evt => SetFilter(id, evt.newValue));
            itemToggles.Add(id, toggle);
            list.Add(toggle);
        }
    }

    private void AddCatalogItem(string id, string displayName)
    {
        if (!string.IsNullOrWhiteSpace(id)) catalog[id] = string.IsNullOrWhiteSpace(displayName) ? id : displayName;
    }
    private static string CatalogCategory(string id)
    {
        CargoCrate2D cargo = CargoCrate2D.Active.FirstOrDefault(c => c && c.ItemId == id);
        return cargo ? cargo.category : "Cargo";
    }
    private void SetAllFilters(bool allow)
    {
        draftFilter.allowAllItems = allow;
        draftFilter.allowedItemIds.Clear();
        draftFilter.forbiddenItemIds.Clear();
        draftFilter.allowedCategories.Clear();
        RefreshFilterChecks();
    }
    private void SetFilter(string id, bool allow)
    {
        if (draftFilter.allowedItemIds.Count > 0 || draftFilter.allowedCategories.Count > 0) draftFilter.allowAllItems = false;
        if (allow)
        {
            draftFilter.forbiddenItemIds.Remove(id);
            if (!(draftFilter.allowAllItems && draftFilter.allowedItemIds.Count == 0 && draftFilter.allowedCategories.Count == 0) && !draftFilter.allowedItemIds.Contains(id)) draftFilter.allowedItemIds.Add(id);
        }
        else
        {
            draftFilter.allowedItemIds.Remove(id);
            if (!draftFilter.forbiddenItemIds.Contains(id)) draftFilter.forbiddenItemIds.Add(id);
        }
        RefreshFilterChecks();
    }
    private void RefreshFilterChecks()
    {
        foreach (var entry in itemToggles) entry.Value.SetValueWithoutNotify(draftFilter.Accepts(entry.Key, CatalogCategory(entry.Key)));
    }
    private void ApplyZone()
    {
        Zone zone = selection.Stockpile;
        if (zone == null || !ZoneManager.Instance || ZoneManager.Instance.GetZone(zone.id) != zone) return;
        zone.settings.priority = priority.index;
        zone.settings.capacity = Mathf.Max(-1, capacity.value);
        zone.settings.enabled = enabledToggle.value;
        zone.settings.allowAutomaticTasks = automaticToggle.value;
        // Store a snapshot so unapplied edits stay local to this inspector.
        ZoneSettings copy = new ZoneSettings { filter = draftFilter };
        zone.settings.filter = copy.Clone().filter;
        ZoneManager.Instance.NotifySettingsChanged(zone);
        feedback.text = "仓储设置已应用。";
    }

    public bool IsPointerOverPanel()
    {
        if (pointerFrame == Time.frameCount) return true;
        if (panel == null || panel.resolvedStyle.display == DisplayStyle.None || panel.panel == null) return false;
        Vector2 position = RuntimePanelUtils.ScreenToPanel(panel.panel, new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y));
        VisualElement picked = panel.panel.Pick(position);
        while (picked != null)
        {
            if (picked.ClassListContains("unity-base-dropdown") || picked.ClassListContains("unity-base-dropdown__item")) return true;
            picked = picked.parent;
        }
        return panel.worldBound.Contains(position);
    }
    private bool IsPointerOverAnyUi()
    {
        if (IsPointerOverPanel()) return true;
        if (EventSystem.current)
        {
            uiHits.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Input.mousePosition }, uiHits);
            if (uiHits.Any(hit => hit.module is GraphicRaycaster)) return true;
        }
        foreach (UIDocument ui in FindObjectsOfType<UIDocument>())
        {
            VisualElement root = ui.rootVisualElement;
            if (!ui.enabled || root == null || root.panel == null) continue;
            Vector2 position = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y));
            VisualElement picked = root.panel.Pick(position);
            while (picked != null)
            {
                if (picked is UnityEngine.UIElements.Button || picked.ClassListContains("command-panel") || picked is BaseField<int> || picked is TextField || picked is Toggle) return true;
                picked = picked.parent;
            }
        }
        return false;
    }
}
