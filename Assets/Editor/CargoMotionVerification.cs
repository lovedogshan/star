using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Opt-in instrumentation. Run only in Play; all setup is discarded on leaving Play.
public static class CargoMotionVerification
{
    private static Person worker;
    private static CargoTransportTask task;
    private static TraderManager manager;
    private static CargoTradeOrder order;
    private static ShipCargoDockLink link;
    private static string id;
    private static string stage;
    private static float started, lastTime;
    private static int lastFrame, lastRegion, samples, jumps, regionChanges;
    private static Vector3 lastPosition;
    private static CargoCrate2D lastCargo;
    private static Vector3 lastCargoPosition;
    private static float maxStep, maxCargoStep;
    private static int shipmentQuantity;
    private static float testSpeed;
    private static readonly List<string> lines = new List<string>();
    public static string Status { get; private set; } = "idle";

    public static string Begin(int quantity = 20, float speed = 12)
    {
        if (!Application.isPlaying) return "Enter Play first";
        EditorApplication.update -= Tick;
        lines.Clear(); samples=jumps=regionChanges=0; maxStep=maxCargoStep=0;
        worker=null; id=null; link=null;
        shipmentQuantity=quantity; testSpeed=speed;
        foreach(var l in UnityEngine.Object.FindObjectsOfType<ShipCargoDockLink>())
            if(l.transform==l.shipPoint) link=l;
        if(!link || !link.ship.IsDocked || !link.GetComponent<AirlockPortal>().IsOperational) return "Dock first";
        manager=TraderManager.Instance;
        var depot=UnityEngine.Object.FindObjectOfType<ShopTradeDepot>(); manager.SetShop(depot);
        foreach(var e in depot.shop.itemList) if(e!=null && e.itemData && e.count>=quantity) {id=e.itemData.itemID; break;}
        if(id==null) return "No stock";
        // Isolate a real employee, then run its normal AI/task/navigation pipeline.
        foreach(var p in UnityEngine.Object.FindObjectsOfType<Person>())
        {
            if(!worker && p.IBehavior && p.name.StartsWith("PlayerEmployee")) worker=p;
            if(p.IBehavior) {foreach(var t in p.IBehavior.AITasks.ToArray())t.AbortSafe(); p.IBehavior.AITasks.Clear(); p.Navigation.Cancel(); p.IBehavior.enabled=false;}
        }
        if(!worker) return "No employee";
        CargoTransportSystem.Instance.enabled=false;
        worker.transform.SetParent(link.stationRegion.CoordinateRoot,true);
        worker.SetCurrentRegion(link.stationRegion);
        worker.transform.position=depot.outputArea.AccessPosition;
        worker.moveSpeed=new BaseProperty {baseValue=speed}; worker.IBehavior.enabled=true;
        currency.Money=Mathf.Max(currency.Money,100000);
        var result=manager.BuyItem(id,quantity);
        if(result!=TransactionResult.OrderCreated) return manager.LastReason;
        order=manager.Orders[manager.Orders.Count-1];
        Assign();
        stage="buy"; started=Time.time; ResetSample();
        Status="running buy"; EditorApplication.update+=Tick; return Status;
    }
    private static void Assign()
    {
        CargoCrate2D source=null;
        foreach(var c in order.Cargo) if(c && !order.IsAtDestination(c)) {source=c;break;}
        task=new CargoTransportTask(CargoTransportSystem.Instance,source,order.Destination);
        if(!TaskController.Instance.AssignPlayerCommand(task,worker,false)) throw new Exception("assignment failed");
    }
    private static void ResetSample()
    {
        lastTime=Time.time; lastFrame=Time.frameCount; lastPosition=worker.transform.position;
        lastRegion=worker.CurrentRegionId; lastCargo=null;
    }
    private static void Tick()
    {
        if(!Application.isPlaying || !worker) {Finish("interrupted");return;}
        if(Time.frameCount==lastFrame) return;
        try
        {
            samples++;
            float dt=Time.time-lastTime;
            float distance=Vector2.Distance(lastPosition,worker.transform.position);
            maxStep=Mathf.Max(maxStep,distance);
            float allowed=testSpeed*Mathf.Max(dt,Time.deltaTime)+.08f;
            if(distance>allowed) {jumps++; lines.Add("JUMP actor "+stage+" distance="+distance+" allowed="+allowed+" from="+lastPosition+" to="+worker.transform.position);}
            var carried=worker.GetComponent<PersonCarry>().Cargo;
            if(lastCargo && carried==lastCargo)
            {
                float step=Vector2.Distance(lastCargoPosition,carried.transform.position);
                maxCargoStep=Mathf.Max(maxCargoStep,step);
                if(step>allowed+.05f) {jumps++;lines.Add("JUMP carried "+step);}
            }
            if(!lastCargo && carried) lines.Add("PICKUP "+stage+" at="+worker.transform.position+" cargo="+carried.quantity);
            if(lastCargo && !carried) lines.Add("DROP "+stage+" at="+worker.transform.position+" previousCargo="+lastCargoPosition);
            if(lastRegion!=worker.CurrentRegionId) {regionChanges++;lines.Add("REGION "+stage+" from="+lastRegion+" to="+worker.CurrentRegionId+" step="+distance);}
            lastPosition=worker.transform.position; lastRegion=worker.CurrentRegionId;
            lastCargo=carried; if(carried)lastCargoPosition=carried.transform.position;
            lastTime=Time.time; lastFrame=Time.frameCount;
            if(task.ExecuteIndex<task.AIActions.Count && task.CurrentAction.ActionState==AIActionState.Fail)
            {
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var driver=typeof(PersonNavigation).GetField("gridDriver",flags).GetValue(worker.Navigation);
                foreach(var f in driver.GetType().GetFields(flags))
                {
                    var value=f.GetValue(driver);
                    if(f.FieldType==typeof(bool) || f.Name=="requestedTarget") lines.Add(f.Name+"="+value);
                    var cells=value as IEnumerable<Vector2Int>;
                    if(cells!=null)lines.Add(f.Name+"="+string.Join(",",cells));
                }
                lines.Add("ACTION FAIL target="+task.TargetPoint+" reason="+order.PauseReason+" nav="+worker.Navigation.Status+" blocker="+worker.LastMovementBlocker);
                worker.IBehavior.enabled=false; Finish("action failed"); return;
            }
            Status=stage+" elapsed="+(Time.time-started).ToString("0.0")+" position="+worker.transform.position+" task="+task.State+" step="+task.ExecuteIndex+" delivered="+order.Delivered+" jumps="+jumps;
            if(order.State==CargoTradeState.Completed)
            {
                lines.Add("COMPLETE "+stage+" delivered="+order.Delivered);
                if(stage=="buy")
                {
                    if(manager.SellItem(id,shipmentQuantity)!=TransactionResult.OrderCreated) {Finish("sale create failed "+manager.LastReason);return;}
                    order=manager.Orders[manager.Orders.Count-1]; Assign(); stage="sell";
                }
                else Finish("complete");
            }
            else if(task.State==Constants.TaskState.succeed) Assign();
            else if(task.State==Constants.TaskState.abort || Time.time-started>180)
            {
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var driver=typeof(PersonNavigation).GetField("gridDriver",flags).GetValue(worker.Navigation);
                foreach(var f in driver.GetType().GetFields(flags))
                    if(f.FieldType==typeof(bool) || f.Name=="requestedTarget") lines.Add(f.Name+"="+f.GetValue(driver));
                Finish("FAILED "+Status+" reason="+order.PauseReason+" nav="+worker.Navigation.FailureReason+" blocker="+worker.LastMovementBlocker);
            }
        }
        catch(Exception ex) {Finish("FAILED "+ex);}
    }
    private static void Finish(string reason)
    {
        EditorApplication.update-=Tick;
        Status=reason+" samples="+samples+" jumps="+jumps+" regionChanges="+regionChanges+" maxActorStep="+maxStep+" maxCarriedStep="+maxCargoStep;
        lines.Add(Status); Directory.CreateDirectory("Temp/CargoValidation");
        File.WriteAllLines("Temp/CargoValidation/motion-play.txt",lines);
    }
}
