using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Explicit regression checks. Play-only isolation/motion is discarded on leaving Play.
public static class ShipInteriorNavigationValidation
{
    private static readonly List<string> lines = new List<string>();
    private static readonly Dictionary<CrewMember, Vector3> previous = new Dictionary<CrewMember, Vector3>();
    private static readonly Dictionary<CrewMember, float> distances = new Dictionary<CrewMember, float>();
    private static CrewAssignmentManager manager;
    private static ShipCrewManifest ship;
    private static CrewMember[] crew;
    private static StationGridBaker floor;
    private static Rigidbody2D body;
    private static string stage;
    private static float stageStarted, lastTime;
    private static int lastFrame, samples, violations;
    public static string Status { get; private set; } = "idle";

    public static string CheckGeometry()
    {
        var manifest = UnityEngine.Object.FindObjectOfType<ShipCrewManifest>(); manifest.ResolveReferences();
        var region = manifest.Interior;
        var baker = region.GetComponent<StationGridBaker>();
        if (!Application.isPlaying) { var bake = baker.BakeIncremental(true); while (bake.MoveNext()) { } }
        Require(region.IsReady && region.HasFloorBoundary, "real deck grid and boundary enabled");
        int open = 0;
        for (int x = 0; x < region.Grid.size.x; x++) for (int y = 0; y < region.Grid.size.y; y++)
        {
            var node = region.Grid.grid[x,y]; if (node == null || node.isCollision) continue;
            var cell = region.Grid.PositionFromNode(node);
            Require(baker.ContainsFootprint(region.CoordinateRoot.TransformPoint(new Vector3(cell.x,cell.y)), .25f), "grid footprint"); open++;
        }
        Require(open > 20, "usable interior cells");
        Require(region.AllowsFloorPosition(manifest.DockLink.shipPoint.position,.25f), "entrance on deck");
        Require(!region.AllowsFloorPosition(region.CoordinateRoot.TransformPoint(new Vector3(9,0)),.25f), "hull exterior rejected");
        var grid = new PathGrid(); grid.AddNode(Vector2Int.zero,out _); grid.AddNode(Vector2Int.one,out _);
        var finder = new FindPath {pathGrid=grid};
        Require(!finder.FindingPath(Vector2Int.zero,Vector2Int.one,out _,0), "diagonal cannot cross missing floor corners");
        return "PASS geometry: open="+open+", entrance="+manifest.DockLink.shipPoint.localPosition+", exterior/corner guards pass";
    }

    public static string Begin()
    {
        if (!Application.isPlaying) return "Enter Play first";
        if (stage != null) return Status;
        lines.Clear(); previous.Clear(); distances.Clear(); samples=violations=0;
        manager=UnityEngine.Object.FindObjectOfType<CrewAssignmentManager>(); ship=manager.currentShip;
        crew=CrewMember.Active.Where(m=>m && m.IsAvailable).OrderBy(m=>m.name).ToArray();
        Require(crew.Length>=2, "multiple crew");
        floor=ship.Interior.GetComponent<StationGridBaker>(); body=ship.GetComponent<Rigidbody2D>();
        lines.Add(CheckGeometry());
        // Reproduce a user-adjusted entrance just inside the artwork but outside an actor's safe footprint.
        ship.DockLink.shipPoint.position=ship.Interior.CoordinateRoot.TransformPoint(new Vector3(-.2f,-6.45f));
        foreach(var person in UnityEngine.Object.FindObjectsOfType<Person>())
        {
            if (!person.IBehavior) continue;
            foreach(var task in person.IBehavior.AITasks.ToArray()) TaskController.Instance.CancelTask(task);
            person.Navigation.Cancel(); person.IBehavior.enabled=crew.Any(m=>m.Person==person);
        }
        // Disable automatic work assignment only; employees still use their real AI and idle tasks.
        TaskController.Instance.enabled=false;
        var transport=UnityEngine.Object.FindObjectOfType<CargoTransportSystem>(); if(transport)transport.enabled=false;
        foreach(var member in crew) {member.Person.moveSpeed=new BaseProperty{baseValue=6};distances[member]=0;}
        if(!ship.Ship.IsDocked)
        {
            var zone=UnityEngine.Object.FindObjectsOfType<DockingZone2D>().OrderBy(z=>Vector2.Distance(z.DockPoint.position,ship.transform.position)).First();
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(DockableShip2D).GetField("approachSpeed",flags).SetValue(ship.Ship,30f);
            typeof(DockableShip2D).GetField("landingSpeed",flags).SetValue(ship.Ship,30f);
            Require(ship.Ship.BeginLanding(zone,zone.DockPoint,1),"start real docking");
        }
        SetStage("dock"); lastFrame=Time.frameCount;lastTime=Time.time;
        EditorApplication.update+=Tick; return Status;
    }
    private static void Require(bool condition,string label) {if(!condition)throw new Exception(label);}
    private static void SetStage(string value){stage=value;stageStarted=Time.time;Status=value;}
    private static void Tick()
    {
        if(!Application.isPlaying || !ship){Finish("INTERRUPTED");return;}
        if(lastFrame==Time.frameCount)return;
        float dt=Time.time-lastTime;lastTime=Time.time;lastFrame=Time.frameCount;
        try
        {
            Status=stage+" elapsed="+(Time.time-stageStarted).ToString("0.0")+" samples="+samples+" outside="+violations;
            if(stage=="dock" && ship.CanUsePassage(out _))
            {
                foreach(var member in crew)
                {
                    var collider=member.GetComponent<Collider2D>();
                    float radius=collider?Mathf.Max(collider.bounds.extents.x,collider.bounds.extents.y):.2f;
                    Require(ship.Interior.AllowsFloorPosition(ship.DockLink.shipPoint.position,radius),"calibrated entrance fits "+member.name);
                }
                lines.Add("PASS edge entrance calibrated to actor footprint: "+ship.DockLink.shipPoint.localPosition);
                var result=manager.Submit(ship,crew,true);Require(result.Succeeded,result.Message);SetStage("board");
            }
            else if(stage=="board")
            {
                foreach(var member in crew) if(member.Transfer==null) Require(member.Person.CurrentRegion==ship.Interior,member.name+":"+member.TransferStatus);
                if(crew.All(m=>m.Transfer==null))
                {
                    lines.Add("PASS all "+crew.Length+" employees boarded by walking");
                    foreach(var member in crew)previous[member]=ship.Interior.CoordinateRoot.InverseTransformPoint(member.transform.position);
                    SetStage("idle docked");
                }
            }
            else if(stage=="idle docked" || stage=="moving" || stage=="takeoff")
            {
                samples++;
                foreach(var member in crew)
                {
                    Require(member.Person.CurrentRegion==ship.Interior,member.name+" left region while idle");
                    if(!floor.ContainsFootprint(member.transform.position,.2f)){violations++;throw new Exception(member.name+" outside deck "+member.transform.localPosition);}
                    Vector3 local=ship.Interior.CoordinateRoot.InverseTransformPoint(member.transform.position);
                    distances[member]+=Vector2.Distance(local,previous[member]);previous[member]=local;
                    if(member.Person.Navigation.Status==MovementStatus.Failed) { /* Idle retries legitimate blocked paths. */ }
                }
                if(stage=="idle docked" && Time.time-stageStarted>25)
                {
                    Require(crew.All(m=>distances[m]>3),"all crew actually walk while idle");
                    lines.Add("PASS 25 seconds of docked idle movement on deck");
                    Require(ship.Ship.BeginTakeoff(),"takeoff after crew arrived");SetStage("takeoff");
                }
                else if(stage=="takeoff" && ship.Ship.State==DockableShip2D.DockState.Flying)
                {
                    Require(!ship.CanUsePassage(out _),"flying passage closed");
                    var move=ship.GetComponent<ShipMove>();if(move)move.enabled=false;
                    body.bodyType=RigidbodyType2D.Kinematic;body.velocity=Vector2.zero;body.angularVelocity=0;
                    foreach(var member in crew)distances[member]=0;
                    SetStage("moving");
                }
                else if(stage=="moving")
                {
                    // Move and rotate the physical ship; AI remains active in its local interior.
                    ship.transform.position+=new Vector3(dt*2,dt*.5f,0);
                    ship.transform.Rotate(0,0,dt*12);Physics2D.SyncTransforms();
                    if(Time.time-stageStarted>45)
                    {
                        Require(crew.All(m=>distances[m]>5),"crew continue walking aboard moving/rotating ship");
                        lines.Add("PASS 45 seconds moving and rotating, local distances="+string.Join(",",crew.Select(m=>m.name+":"+distances[m].ToString("0.0"))));
                        Finish("PASS");return;
                    }
                }
            }
            if(Time.time-stageStarted>100)throw new Exception("timeout "+Status+" "+string.Join(";",crew.Select(m=>m.name+":"+m.TransferStatus+" "+m.transform.localPosition)));
        }
        catch(Exception e){Finish("FAIL "+e);}
    }
    private static void Finish(string result)
    {
        EditorApplication.update-=Tick;stage=null;
        Status=result+" samples="+samples+" outside="+violations;lines.Add(Status);
        Directory.CreateDirectory("Temp/ShipInteriorValidation");File.WriteAllLines("Temp/ShipInteriorValidation/play-results.txt",lines);Debug.Log(Status);
    }
}
