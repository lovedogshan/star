using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class CargoTradingValidation
{
    private static readonly List<string> results = new List<string>();
    private static Scene scene;
    private static NavigationRegion region;
    private static item definition;
    private static ShipCargoHold hold;
    private static ShopTradeDepot depot;
    private static TraderManager manager;
    private static PersonCarry hands;
    private static Shop shop;
    private static float oldMoney;
    private static TraderManager previousManager;
    private static ShipCargoHold previousHold;
    private static CargoTransportSystem previousTransport;
    [MenuItem("Tools/Hauling/Run Cargo Trading Checks")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new Exception("Stop Play first.");
        results.Clear(); oldMoney = currency.Money;
        previousManager = TraderManager.Instance; previousHold = ShipCargoHold.PlayerHold; previousTransport = CargoTransportSystem.Instance;
        try
        {
            scene = EditorSceneManager.NewPreviewScene();
            var root = Make("Cargo Trading Region");
            var grid = root.AddComponent<Shiper>(); grid.EnsureFallbackGrid(new Vector2Int(-10,-10), new Vector2Int(10,10));
            region = root.AddComponent<NavigationRegion>(); Invoke(region,"Awake");
            hold = Make("Test Hold").AddComponent<ShipCargoHold>(); hold.region = region; hold.capacity = 100; hold.maxMass = 100;
            Invoke(hold,"OnEnable");
            definition = ScriptableObject.CreateInstance<item>(); definition.itemID = "test_steel"; definition.itemName = "Steel";
            definition.stackLimit = 75; definition.unitMass = 1; definition.basePrice = 2; definition.isBuyable = definition.isSellable = true;
            shop = ScriptableObject.CreateInstance<Shop>(); shop.itemList.Add(new InventoryEntry { itemData = definition, count = 500 });
            depot = Make("Depot").AddComponent<ShopTradeDepot>(); depot.shop = shop;
            depot.outputArea = Make("Output").AddComponent<CargoInventoryArea>(); depot.outputArea.region = region;
            depot.receivingArea = Make("Receipt").AddComponent<CargoInventoryArea>(); depot.receivingArea.region = region;
            depot.cargoPrefab = Stack(1);
            manager = Make("Manager").AddComponent<TraderManager>(); SetStatic(typeof(TraderManager),"Instance",null); Invoke(manager,"Awake");
            manager.playerHold = hold; manager.currentDepot = depot; manager.currentShop = shop;
            hands = Make("Manual Carrier").AddComponent<PersonCarry>();
            currency.Money = 1000;
            Check(manager.BuyItem(definition.itemID, 60) == TransactionResult.OrderCreated, "purchase creates a shipment");
            var buy = manager.Orders[0];
            Check(manager.GetPendingPurchaseQuantity(depot, definition.itemID) == 60,
                "未完成购买数量按商店统计供补货占位");
            Check(currency.Money == 1000 && currency.Available == 880 && hold.Used == 0 && depot.Stock(definition.itemID) == 440,
                "order freezes funds and materializes stock without charging or adding phantom hold stock");
            Check(manager.BuyItem(definition.itemID, 50) == TransactionResult.NotEnoughInventorySpace, "incoming reservations prevent overbooking");
            Transfer(buy,25); Check(buy.Delivered == 25 && currency.Money == 1000 && hold.Used == 25, "partial delivery updates physical totals without payment");
            CargoCrate2D deliveredStack=null;
            foreach(var stack in buy.Cargo) if(stack && buy.IsAtDestination(stack)) {deliveredStack=stack;break;}
            Check(deliveredStack && !deliveredStack.CanTake(buy), "pending delivered goods cannot be taken back out before settlement");
            Transfer(buy,25); Transfer(buy,10);
            Check(buy.State == CargoTradeState.Completed && currency.Money == 880 && currency.Reserved == 0 && hold.Available(definition.itemID) == 60,
                "final purchase delivery settles once and unlocks actual cargo");
            buy.OnDeliveryChanged(); Check(currency.Money == 880, "repeated completion notification cannot pay twice");
            Check(manager.GetPendingPurchaseQuantity(depot, definition.itemID) == 0 &&
                depot.Economy.Snapshot(definition.itemID, depot.EconomyTime, 3600).PlayerPurchases == 60,
                "购买完成释放补货占位且成交只统计一次");
            Check(manager.SellItem(definition.itemID,40) == TransactionResult.OrderCreated, "sale reserves actual hold stacks");
            var sell = manager.Orders[1];
            Check(currency.Money == 880 && hold.Used == 60 && hold.Available(definition.itemID) == 0, "sale creates no early payment and locks its source stack");
            Transfer(sell,25); Check(hold.Used == 35 && sell.Delivered == 25 && currency.Money == 880, "unloaded sale leaves the hold before settlement");
            Transfer(sell,15);
            Check(sell.State == CargoTradeState.Completed && currency.Money == 960 && hold.Used == 20 && hold.Available(definition.itemID)==20 && depot.Stock(definition.itemID)==480,
                "sale pays only on full receipt and preserves unreserved stack remainder");
            Check(manager.BuyItem(definition.itemID,30)==TransactionResult.OrderCreated,"create purchase for physical return");
            var cancelledBuy=manager.Orders[2]; Transfer(cancelledBuy,20); cancelledBuy.Cancel();
            Check(cancelledBuy.State==CargoTradeState.Returning && currency.Reserved==60 && hold.Used==40,"cancel keeps funds frozen until delivered cargo is returned");
            Check(manager.GetPendingPurchaseQuantity(depot, definition.itemID) == 30,
                "退货中的购买继续占用补货目标");
            Transfer(cancelledBuy,20);
            Check(cancelledBuy.State==CargoTradeState.Cancelled && currency.Money==960 && currency.Reserved==0 && hold.Used==20 && depot.Stock(definition.itemID)==480,
                "purchase return restores shop stock without teleporting or refund duplication");
            var history = depot.Economy.Snapshot(definition.itemID, depot.EconomyTime, 3600);
            Check(manager.GetPendingPurchaseQuantity(depot, definition.itemID) == 0 &&
                history.PlayerPurchases == 60 && history.PlayerSales == 40,
                "取消退货不计成交且已完成买卖分别记录");
            Check(manager.SellItem(definition.itemID,15)==TransactionResult.OrderCreated,"create sale for physical return");
            var cancelledSell=manager.Orders[3]; Transfer(cancelledSell,10); cancelledSell.Cancel();
            Check(cancelledSell.State==CargoTradeState.Returning && hold.ReservedCount==10,"return space remains reserved for unloaded cargo");
            Transfer(cancelledSell,10);
            Check(cancelledSell.State==CargoTradeState.Cancelled && hold.Used==20 && hold.Available(definition.itemID)==20 && currency.Money==960,
                "sale return preserves all physical cargo and releases source locks");
            Check(manager.BuyItem(definition.itemID,-1)==TransactionResult.InvalidTransaction,"negative quantity rejected");
            Check(!hold.TryConsume(definition.itemID,21) && hold.Used==20,"failed production consumption does not partially remove cargo");
            Check(hold.TryConsume(definition.itemID,5) && hold.Used==15,"unified consume removes actual entities");
            Check(manager.BuyItem(definition.itemID,85)==TransactionResult.OrderCreated,"all remaining hold capacity can be reserved");
            var pending=manager.Orders[4];
            Check(!hold.TryDeposit(Stack(1)),"ordinary delivery cannot steal order capacity");
            pending.Cancel(); Check(pending.State==CargoTradeState.Cancelled && hold.ReservedCount==0,"cancel before pickup releases all reservations");
            Check(manager.BuyItem(definition.itemID,85)==TransactionResult.OrderCreated,"purchase spans multiple physical stacks");
            var multi=manager.Orders[5];
            Transfer(multi,25); Transfer(multi,25); Transfer(multi,25); Transfer(multi,10);
            Check(multi.State==CargoTradeState.Completed && hold.Used==100 && currency.Money==790,"multi-stack shipment preserves quantity and settles exactly once");
            Check(hold.TryConsume(definition.itemID,85) && hold.Used==15,"multi-stack physical consumption conserves remaining cargo");
            ValidateCargoSelection();
            hold.maxMass=15;
            Check(manager.BuyItem(definition.itemID,1)==TransactionResult.NotEnoughInventorySpace,"weight cap rejects incoming cargo");
            hold.maxMass=100; hold.filter.allowAllItems=false;
            Check(manager.BuyItem(definition.itemID,1)==TransactionResult.NotEnoughInventorySpace,"hold item filter rejects purchase");
            ValidateSlotDelivery();
            ValidateWalkingPassage();
            hold.filter.allowAllItems = true;
            ValidateLossRecovery();
            results.Add("PASS: all cargo trading checks completed");
        }
        catch(Exception ex) { results.Add("FAIL: "+ex); Debug.LogException(ex); }
        finally
        {
            if(manager) foreach(var order in manager.Orders) currency.ReleaseReservation(order.Id);
            if(scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            if(definition) UnityEngine.Object.DestroyImmediate(definition);
            if(shop) UnityEngine.Object.DestroyImmediate(shop);
            SetStatic(typeof(TraderManager),"Instance",previousManager); SetStatic(typeof(ShipCargoHold),"PlayerHold",previousHold); SetStatic(typeof(CargoTransportSystem),"Instance",previousTransport);
            currency.Money=oldMoney;
            Directory.CreateDirectory("Temp/CargoValidation"); File.WriteAllLines("Temp/CargoValidation/integration-results.txt",results);
            Debug.Log(string.Join("\n",results));
        }
    }
    private static void ValidateLossRecovery()
    {
        float beforeMoney = currency.Money;
        float beforeShopMoney = depot.money;
        int beforeStock = depot.Stock(definition.itemID);
        int beforeHold = hold.Used;
        Check(manager.BuyItem(definition.itemID, 10) == TransactionResult.OrderCreated, "货损购买订单建立");
        var order = manager.Orders[manager.Orders.Count - 1];
        Transfer(order, 5);
        CargoCrate2D source = null;
        foreach (var stack in order.Cargo) if (stack && !order.IsAtDestination(stack)) { source = stack; break; }
        source.quantity -= 1;
        order.ReviewPendingChanges();
        Check(order.State == CargoTradeState.LossPending && order.LostQuantity == 1 && currency.Money == beforeMoney,
            "数量减少及时显示货损但不提前扣款");
        Check(order.Cancel() && order.State == CargoTradeState.Returning && currency.Reserved == 20,
            "货损订单取消后仍等待在外实体退回");
        Transfer(order, 5);
        Check(order.State == CargoTradeState.Cancelled && order.ReturnedQuantity == 9 && order.LossCharge == 2 &&
            currency.Money == beforeMoney - 2 && currency.Reserved == 0 && depot.money == beforeShopMoney + 2 &&
            depot.Stock(definition.itemID) == beforeStock - 1 && hold.Used == beforeHold &&
            hold.ReservedCount == 0 && depot.outputArea.ReservedCount == 0,
            "退回九件只补回九件库存并结清一件货损及全部预留");
        order.OnDeliveryChanged(); order.ReviewPendingChanges();
        Check(!order.Cancel() && currency.Money == beforeMoney - 2, "重复通知取消不得重复收取货损");

        Check(manager.BuyItem(definition.itemID, 10) == TransactionResult.OrderCreated, "建立暂时禁用与拆堆检查订单");
        order = manager.Orders[manager.Orders.Count - 1];
        source = order.Cargo[0];
        source.gameObject.SetActive(false); order.ReviewPendingChanges();
        Check(order.PhysicalQuantity == 10 && order.LostQuantity == 0 && order.State == CargoTradeState.Transporting,
            "暂时禁用实体不认定为货损");
        source.gameObject.SetActive(true);
        Check(depot.outputArea.TryDeposit(source, order.ReturnSpace), "重新启用货物可登记回原区域");
        Check(hands.PickUp(source, 4, null, order), "订单允许正常拆堆拾取");
        order.ReviewPendingChanges();
        Check(order.PhysicalQuantity == 10 && order.LostQuantity == 0, "拆堆不会被误判为货损");
        Check(order.Cancel() && order.State == CargoTradeState.Returning, "携带货物取消必须实际退回");
        var returned = hands.PutDown(depot.outputArea.Region, source.transform.position);
        Check(depot.outputArea.TryDeposit(returned, order.ReturnSpace), "退回实体与原堆合并");
        Check(order.State == CargoTradeState.Cancelled && order.LostQuantity == 0 && currency.Money == beforeMoney - 2,
            "合堆销毁空实体不收取货损");

        Check(manager.BuyItem(definition.itemID, 10) == TransactionResult.OrderCreated, "建立全部销毁购买订单");
        order = manager.Orders[manager.Orders.Count - 1];
        var removed = new List<CargoCrate2D>(order.Cargo);
        foreach (var stack in removed) if (stack) UnityEngine.Object.DestroyImmediate(stack.gameObject);
        order.ReviewPendingChanges();
        Check(order.State == CargoTradeState.LossPending && order.LostQuantity == 10, "实体销毁触发货损检查");
        Check(order.Cancel() && order.State == CargoTradeState.Cancelled && order.LossCharge == 20 &&
            currency.Money == beforeMoney - 22 && currency.Reserved == 0 && hold.ReservedCount == 0,
            "全部货物丢失也能取消并仅扣锁定全价");

        float saleMoney = currency.Money;
        float reservedShopMoney = depot.ReservedMoney;
        int saleStock = depot.Stock(definition.itemID);
        Check(manager.SellItem(definition.itemID, 10) == TransactionResult.OrderCreated, "建立货损出售订单");
        order = manager.Orders[manager.Orders.Count - 1];
        Transfer(order, 5);
        foreach (var stack in order.Cargo)
            if (stack && order.IsAtDestination(stack)) { stack.quantity -= 1; break; }
        order.ReviewPendingChanges(); order.Cancel();
        Transfer(order, 4);
        Check(order.State == CargoTradeState.Cancelled && order.LostQuantity == 1 && order.ReturnedQuantity == 9 &&
            hold.Used == beforeHold - 1 && hold.Available(definition.itemID) == beforeHold - 1 &&
            currency.Money == saleMoney && depot.Stock(definition.itemID) == saleStock &&
            depot.ReservedMoney == reservedShopMoney && hold.ReservedCount == 0 && depot.receivingArea.ReservedCount == 0,
            "出售货损退回存活实体不付款不补货并解锁余货及商店资金");
        Check(!manager.HasPendingOrders(hold.ship), "已处理货损订单不再阻止离港");
    }
    private static void ValidateWalkingPassage()
    {
        var root=Make("Walking Destination"); root.transform.position=new Vector3(6,0,0);
        var destination=root.AddComponent<NavigationRegion>(); Invoke(destination,"Awake");
        var entry=Make("Walking Entry").transform; entry.position=Vector3.zero;
        var exit=Make("Walking Exit").transform; exit.position=new Vector3(6,0,0);
        var portal=Make("Walking Passage").AddComponent<AirlockPortal>();
        portal.Configure(region,destination,entry,exit); portal.SetWalkThrough(true); portal.SetOperational(true);
        var actor=Make("Walking Carrier"); actor.transform.SetParent(region.transform,false);
        actor.transform.position=Vector3.zero;
        var worker=actor.AddComponent<Person>(); Invoke(worker,"Awake"); worker.SetCurrentRegion(region);
        worker.moveSpeed=new BaseProperty { baseValue=3 };
        var carry=worker.GetComponent<PersonCarry>();
        var stack=Stack(5);
        Check(carry.PickUp(stack,5,null),"walking passage begins with physical cargo in hands");
        Check(portal.WalkStep(actor.transform,destination,2,.1f)==MovementStatus.Running &&
            Vector2.Distance(actor.transform.position,new Vector3(.2f,0,0))<.001f && worker.CurrentRegion==region,
            "passage moves only speed times deltaTime without switching region early");
        Invoke(carry,"LateUpdate");
        Check(carry.Cargo && Vector2.Distance(carry.Cargo.transform.position,actor.transform.position)<1,
            "cargo follows carrier during continuous crossing");
        MovementStatus status=MovementStatus.Running;
        for(int i=0;i<40 && status==MovementStatus.Running;i++)
        {
            Vector3 before=actor.transform.position;
            status=portal.WalkStep(actor.transform,destination,2,.1f); Invoke(carry,"LateUpdate");
            Check(Vector2.Distance(before,actor.transform.position)<=.2001f,"crossing has no position jump "+i);
        }
        Check(status==MovementStatus.Arrived && worker.CurrentRegion==destination &&
            actor.transform.parent==destination.CoordinateRoot && carry.Cargo.Region==destination && carry.Cargo.quantity==5,
            "arrival changes region and parent while preserving carried cargo");
        portal.SetOperational(false); Vector3 stopped=actor.transform.position;
        Check(portal.WalkStep(actor.transform,region,2,.1f)==MovementStatus.Failed && actor.transform.position==stopped,
            "closed passage cannot move carrier");
        carry.Drop();
        // A blocker on the corridor must stop walking, never be skipped by the region switch.
        portal.SetOperational(true); worker.SetCurrentRegion(region); actor.transform.position=Vector3.zero;
        var collider=actor.AddComponent<BoxCollider2D>(); collider.size=Vector2.one*.4f;
        var body=actor.AddComponent<Rigidbody2D>(); body.bodyType=RigidbodyType2D.Kinematic;
        var wall=Make("Passage Blocker").AddComponent<BoxCollider2D>();
        wall.transform.position=new Vector3(2,0,0); wall.size=new Vector2(.5f,3);
        Physics2D.SyncTransforms();
        for(int i=0;i<20;i++) { portal.WalkStep(actor.transform,destination,2,.1f); Physics2D.SyncTransforms(); }
        Check(actor.transform.position.x<2 && worker.CurrentRegion==region,"corridor wall blocks actor without teleport fallback");
        var ship=Make("Dock Walking Ship").AddComponent<DockableShip2D>();
        typeof(DockableShip2D).GetField("<State>k__BackingField",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(ship,DockableShip2D.DockState.Docked);
        var link=entry.gameObject.AddComponent<ShipCargoDockLink>();
        link.ship=ship; link.shipRegion=region; link.stationRegion=destination;
        link.shipPoint=entry; link.stationPoint=exit; link.maxPassageLength=8;
        var grid=root.AddComponent<Shiper>(); grid.EnsureFallbackGrid(new Vector2Int(-2,-2),new Vector2Int(2,2));
        Invoke(destination,"Awake");
        UnityEngine.Object.DestroyImmediate(wall.gameObject); Physics2D.SyncTransforms();
        Invoke(link,"Awake");
        Check(link.TryConnectDock() && Vector2.Distance(entry.position,exit.position)<=8,
            "docked ship resolves station floor beside real door");
        ship.transform.position=new Vector3(100,100); entry.position=ship.transform.position;
        link.maxPassageLength=1;
        // Reconnecting a distant dock must never reuse the former remote endpoint.
        Invoke(link,"Changed",DockableShip2D.DockState.Flying);
        Check(!link.TryConnectDock() && !entry.GetComponent<AirlockPortal>().IsOperational,
            "remote station endpoint is rejected instead of teleporting");
    }
    // Batch entry point also runs the existing stockpile hauling regression suite.
    public static void RunAllBatch()
    {
        Run();
        bool failed = File.ReadAllText("Temp/CargoValidation/integration-results.txt").Contains("FAIL:");
        HaulingValidation.Run();
        failed |= File.ReadAllText("Temp/Hauling/integration-results.txt").Contains("FAIL:");
        if (Application.isBatchMode) EditorApplication.Exit(failed ? 1 : 0);
    }
    private static void ValidateSlotDelivery()
    {
        var area = Make("Slot Delivery Area").AddComponent<CargoInventoryArea>();
        area.transform.SetParent(region.transform, false);
        area.transform.localPosition = new Vector3(0,-3,0);
        area.region = region; area.columns = 3; area.rows = 1; area.spacing = new Vector2(4,4);
        var access = Make("Remote Interaction Point").transform;
        access.position = new Vector3(60,60); area.interactionPoint = access;
        var source = Stack(25);
        var actor = Make("Slot Delivery Worker"); actor.transform.SetParent(region.transform, false);
        var worker = actor.AddComponent<Person>(); Invoke(worker,"Awake"); worker.SetCurrentRegion(region);
        var reservations = Make("Slot Reservations").AddComponent<ReservationManager>();
        var previousReservations = ReservationManager.Instance;
        SetStatic(typeof(ReservationManager),"Instance",null); Invoke(reservations,"Awake");
        try
        {
            definition.stackLimit = 10;
            var transport = manager.GetComponent<CargoTransportSystem>();
            var task = new CargoTransportTask(transport,source,area) { Person = worker, State = Constants.TaskState.work };
            Check(task.Prepare(),"reserve slot delivery at hold local (0,-3)");
            worker.transform.position = source.transform.position;
            Check(task.PickUp(),"slot delivery picks up load spanning three slots");
            Check(Vector2.Distance(task.TargetPoint,area.SlotPosition(0))<.001f,"worker targets reserved slot instead of interaction point");
            var carry = worker.GetComponent<PersonCarry>();
            worker.transform.position = access.position;
            Check(!task.Deposit() && area.Used == 0 && carry.Cargo.quantity == 25,
                "remote interaction point cannot teleport a carried load into storage");
            for(int i=0;i<3;i++)
            {
                worker.transform.position = area.SlotPosition(i);
                Check(task.Deposit(),"deposit only after reaching slot "+i);
                Check(area.Used == Mathf.Min(25,(i+1)*10),"only physically delivered portion enters inventory "+i);
                if(i<2) Check(carry.Cargo && carry.Cargo.quantity == 25-(i+1)*10,"remainder stays carried for next slot "+i);
            }
            Check(!carry.Cargo && area.Stacks.Count==3,"multi-slot delivery conserves cargo and clears hands");
            for(int i=0;i<area.Stacks.Count;i++)
                Check(Vector2.Distance(area.Stacks[i].transform.position,area.SlotPosition(i))<.001f,"cargo remains at delivered slot "+i);
            var extra = Stack(1);
            Check(area.TryReserveNear(extra,area.SlotPosition(2),out var ticket),"manual delivery reserves nearest available slot");
            Check(area.TryGetDeliverySlot(extra,ticket,out int slot,out _,area.SlotPosition(2)) && slot==2,"manual target uses nearby free space");
            extra.transform.position = access.position;
            Check(!area.TryDepositAtSlot(extra,ticket,slot) && extra.quantity==1 && ticket.Remaining==1,
                "slot API rejects distant cargo without consuming reservation or items");
            extra.transform.position=area.SlotPosition(slot);
            Check(area.TryDepositAtSlot(extra,ticket,slot) && area.Used==26,"slot API accepts cargo at actual destination");
            ticket.Dispose();
            var localPosition=area.Stacks[0].transform.localPosition;
            area.transform.position+=new Vector3(23,17,0);
            area.transform.rotation=Quaternion.Euler(0,0,30);
            Check(Vector2.Distance(area.Stacks[0].transform.position,area.SlotPosition(0))<.001f &&
                area.Stacks[0].transform.localPosition==localPosition,"translated rotated hold keeps cargo in its local slots");
            // Changing a shared reservation's first stack forces the next carrier to retarget.
            var sharedArea=Make("Concurrent Delivery Area").AddComponent<CargoInventoryArea>();
            sharedArea.region=region; sharedArea.columns=2; sharedArea.rows=1;
            var a=Stack(10); var b=Stack(10);
            Check(sharedArea.TryReserve(definition,definition.itemID,1,10,20,null,out var shared),"reserve shared multi-slot space");
            Check(sharedArea.TryGetDeliverySlot(a,shared,out int first,out _) && first==0,"first carrier selects first slot");
            a.transform.position=sharedArea.SlotPosition(first);
            Check(sharedArea.TryDepositAtSlot(a,shared,first),"first concurrent carrier fills selected slot");
            Check(sharedArea.TryGetDeliverySlot(b,shared,out int second,out _) && second==1,"second carrier retargets filled slot instead of remote merging");
            b.transform.position=sharedArea.SlotPosition(second);
            Check(sharedArea.TryDepositAtSlot(b,shared,second) && sharedArea.Used==20,"concurrent delivery preserves total quantities");
            shared.Dispose();
        }
        finally { definition.stackLimit=75; SetStatic(typeof(ReservationManager),"Instance",previousReservations); }
    }
    private static void ValidateCargoSelection()
    {
        var panel = Make("Trade UI Regression");
        var transaction = panel.AddComponent<Transaction>();
        var view = panel.AddComponent<CargoDisplayUI>();
        var grid = Make("Cargo Grid"); grid.transform.SetParent(panel.transform, false);
        var slotPrefab = Make("Cargo Slot");
        slotPrefab.AddComponent<UnityEngine.UI.Button>(); slotPrefab.AddComponent<Slot>();
        view.slotGrid = grid; view.slotPrefab = slotPrefab;
        view.Refresh(); view.Refresh();
        var slot = grid.GetComponentInChildren<Slot>();
        transaction.SetSelectedItemID("previous_shop_selection", TradeItemSource.Shop);
        slot.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        Check(transaction.currentSelectedItemID == definition.itemID && transaction.SelectedSource == TradeItemSource.Cargo,
            "cargo button selects its actual item after pooled refresh");
        Check(transaction.MaxAvailableQuantity == 15, "cargo quantity limit uses hold stock instead of larger shop stock");
        transaction.transactionQuantity = 14; transaction.IncreaseQuantity(); transaction.IncreaseQuantity();
        Check(transaction.transactionQuantity == 15, "cargo quantity cannot increase past available hold stock");
        transaction.transactionQuantity = 5;
        int before = manager.Orders.Count;
        transaction.OnSellButtonClicked();
        Check(manager.Orders.Count == before + 1 && manager.Orders[before].Direction == CargoTradeDirection.Sell &&
            manager.Orders[before].Quantity == 5, "cargo button selection creates the correct sale through Transaction UI");
        manager.Orders[before].Cancel();
        Check(hold.Available(definition.itemID) == 15, "UI sale cancellation releases original hold stock");
        UnityEngine.Object.DestroyImmediate(panel);
        UnityEngine.Object.DestroyImmediate(slotPrefab);
    }

    private static void Transfer(CargoTradeOrder order,int count)
    {
        CargoCrate2D source=null;
        foreach(var stack in order.Cargo) if(stack && stack.OrderQuantity>=count && !order.IsAtDestination(stack)) {source=stack;break;}
        Check(source && hands.PickUp(source,count,null,order),"physical pickup for "+order.Direction+" "+count);
        while(hands.Cargo)
        {
            var destination=order.Destination;
            var reservation=order.DestinationSpace;
            Check(destination.TryGetDeliverySlot(hands.Cargo,reservation,out int slot,out int amount),"resolve delivery slot for "+order.Direction);
            var dropped=hands.PutDownAmount(destination.Region,destination.SlotPosition(slot),amount);
            Check(destination.TryDepositAtSlot(dropped,reservation,slot),"physical receipt for "+order.Direction+" "+amount);
        }
    }
    private static CargoCrate2D Stack(int count)
    {
        var stack=Make("Steel Stack").AddComponent<CargoCrate2D>(); stack.itemData=definition; stack.quantity=count;
        stack.SetRegion(region); Invoke(stack,"OnEnable"); return stack;
    }
    private static GameObject Make(string name) {var obj=new GameObject(name); SceneManager.MoveGameObjectToScene(obj,scene); return obj;}
    private static void Invoke(object target,string method) => target.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Invoke(target,null);
    private static void Invoke(object target,string method,object argument) => target.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Invoke(target,new[] {argument});
    private static void SetStatic(Type type,string name,object value) => type.GetField("<"+name+">k__BackingField",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,value);
    private static void Check(bool result,string name) {if(!result) throw new Exception(name); results.Add("PASS: "+name);}
}
