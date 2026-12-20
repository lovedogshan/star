using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

// Opt-in Play validation. All docking/AI changes are discarded when leaving Play.
public static class CrewAssignmentValidation
{
    private static readonly List<string> lines = new List<string>();
    private static readonly Dictionary<CrewMember, Vector3> positions = new Dictionary<CrewMember, Vector3>();
    private static readonly BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static CrewAssignmentManager manager;
    private static ShipCrewManifest ship;
    private static CrewMember[] members;
    private static CrewShipsPanel panel;
    private static string stage;
    private static float started, lastTime;
    private static int lastFrame, samples, jumps, crossings;
    private static readonly Dictionary<CrewMember, int> regions = new Dictionary<CrewMember, int>();
    public static string Status { get; private set; } = "idle";

    public static string Begin()
    {
        if (!Application.isPlaying) return "Enter Play first";
        if (stage != null) return Status;
        lines.Clear(); positions.Clear(); regions.Clear(); samples = jumps = crossings = 0;
        manager = UnityEngine.Object.FindObjectOfType<CrewAssignmentManager>();
        if (!manager) return "Missing scene crew manager";
        ship = manager.currentShip;
        // Door-edge regression: calibrate before connection using the full actor footprint.
        ship.ResolveReferences();
        ship.DockLink.shipPoint.position = ship.Interior.CoordinateRoot.TransformPoint(new Vector3(-.2f,-6.45f));
        members = CrewMember.Active.Where(m => m && m.IsAvailable).Take(2).ToArray();
        if (!ship || members.Length != 2) return "Need ship and two available employees";
        foreach (var person in UnityEngine.Object.FindObjectsOfType<Person>())
        {
            if (!person.IBehavior) continue;
            foreach (var task in person.IBehavior.AITasks.ToArray()) TaskController.Instance.CancelTask(task);
            person.Navigation.Cancel(); person.IBehavior.enabled = members.Any(m => m.Person == person);
        }
        var transport = UnityEngine.Object.FindObjectOfType<CargoTransportSystem>();
        if (transport) transport.enabled = false;
        foreach (var member in members) member.Person.moveSpeed = new BaseProperty { baseValue = 6 };
        if (!ship.Ship.IsDocked)
        {
            var zone = UnityEngine.Object.FindObjectsOfType<DockingZone2D>().OrderBy(z =>
                Vector2.Distance(z.DockPoint.position, ship.transform.position)).FirstOrDefault();
            if (!zone) return "Missing docking zone";
            typeof(DockableShip2D).GetField("approachSpeed", fields).SetValue(ship.Ship, 30f);
            typeof(DockableShip2D).GetField("landingSpeed", fields).SetValue(ship.Ship, 30f);
            if (!ship.Ship.BeginLanding(zone, zone.DockPoint, 1)) return "Docking failed";
        }
        stage = "dock"; started = Time.time; lastTime = Time.time; lastFrame = Time.frameCount;
        Status = "docking"; EditorApplication.update += Tick; return Status;
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        lines.Add("PASS " + label);
    }

    private static void StartBoarding()
    {
        foreach (var member in members)
        {
            var collider=member.GetComponent<Collider2D>();
            float radius=collider?Mathf.Max(collider.bounds.extents.x,collider.bounds.extents.y):.2f;
            Check(ship.Interior.AllowsFloorPosition(ship.DockLink.shipPoint.position,radius), "entrance fits " + member.name);
        }
        Check(manager.GetShips().Count > 0 && manager.GetShips()[0].Instance == ship, "current docked ship is first");
        Check(!CrewMember.Active.Any(m => m && m.GetComponent<ShopNPC>()), "merchant excluded from crew");
        var portal = ship.DockLink.shipPoint.GetComponent<AirlockPortal>();
        portal.SetOperational(false);
        Check(!manager.Submit(ship, members, true).Succeeded && members.All(m => !m.assignedShip && m.Transfer == null),
            "closed passage rejects whole batch without assignment");
        portal.SetOperational(true);
        var result = manager.Submit(ship, members, true);
        Check(result.Succeeded, "two crew board submission: " + result.Message);
        Check(members.All(m => m.assignedShip == ship && m.Transfer != null), "boarding assigns selected crew");
        var first = members[0].Transfer; var second = members[1].Transfer;
        Check(first.Cell != second.Cell, "crew reserve separate destination cells");
        Check(manager.Submit(ship, members, true).Succeeded && members[0].Transfer == first && members[1].Transfer == second,
            "repeated boarding does not duplicate commands");
        Check(CrewAssignmentManager.BlocksDeparture(ship.Ship) && !ship.Ship.BeginTakeoff(), "transfer blocks takeoff");
        manager.CancelTransfer(members[0]);
        Check(members[0].assignedShip == ship && members[0].Transfer == null, "cancel boarding retains assignment");
        Check(manager.Submit(ship, new[] { members[0] }, true).Succeeded, "cancelled boarding can retry");
        foreach (var member in members) { positions[member] = member.transform.position; regions[member] = member.Person.CurrentRegionId; }
        stage = "board"; started = Time.time;
    }

    private static void StartLeaving()
    {
        Check(members.All(m => m.assignedShip == ship && m.Person.CurrentRegion == ship.Interior), "both crew walked into ship");
        var overlay = UnityEngine.Object.FindObjectOfType<CommandOverlayController>();
        overlay.Open();
        panel = new CrewShipsPanel(overlay.GetComponent<UIDocument>().rootVisualElement, manager);
        panel.Toggle();
        typeof(CrewShipsPanel).GetField("editing", fields).SetValue(panel, true);
        typeof(CrewShipsPanel).GetMethod("ResetDraft", fields).Invoke(panel, null);
        typeof(CrewShipsPanel).GetField("dirty", fields).SetValue(panel, true);
        typeof(CrewShipsPanel).GetMethod("Refresh", fields).Invoke(panel, null);
        var root = (VisualElement)typeof(CrewShipsPanel).GetField("panel", fields).GetValue(panel);
        foreach (var toggle in root.Query<Toggle>().ToList()) toggle.value = false;
        Check(members.All(m => m.assignedShip == ship && m.Transfer == null), "unchecking alone preserves assignment");
        typeof(CrewShipsPanel).GetMethod("Submit", fields).Invoke(panel, new object[] { false });
        var feedback = (Label)typeof(CrewShipsPanel).GetField("feedback", fields).GetValue(panel);
        Check(members.All(m => m.assignedShip == ship && m.Transfer != null && !m.Transfer.Boarding),
            "UI disembark starts walk and retains assignment until arrival: " + feedback.text);
        var portal = ship.DockLink.shipPoint.GetComponent<AirlockPortal>();
        portal.SetOperational(false);
        stage = "closed"; started = Time.time;
    }

    private static void Tick()
    {
        if (!Application.isPlaying || !manager) { Finish("INTERRUPTED"); return; }
        if (Time.frameCount == lastFrame) return;
        try
        {
            if (stage != "dock")
            {
                samples++;
                foreach (var member in members)
                {
                    float step = Vector2.Distance(positions[member], member.transform.position);
                    if (step > 6 * Mathf.Max(Time.deltaTime, Time.time - lastTime) + .1f)
                    { jumps++; lines.Add("JUMP " + member.name + " distance=" + step); }
                    if (regions[member] != member.Person.CurrentRegionId) crossings++;
                    positions[member] = member.transform.position; regions[member] = member.Person.CurrentRegionId;
                    if ((stage == "board" || stage == "leave") && member.Transfer == null)
                    {
                        bool arrived = stage == "board" ? member.Person.CurrentRegion == ship.Interior && member.TransferStatus == null
                            : member.Person.CurrentRegion == ship.Station && !member.assignedShip;
                        if (!arrived) throw new Exception(member.name + " failed " + stage + ": " + member.TransferStatus +
                            " position=" + member.transform.position + " local=" + member.transform.localPosition +
                            " blocker=" + member.Person.LastMovementBlocker);
                    }
                }
            }
            lastTime = Time.time; lastFrame = Time.frameCount;
            Status = stage + " elapsed=" + (Time.time - started).ToString("0.0") + " samples=" + samples + " jumps=" + jumps;
            if (Time.time - started > 100)
                throw new Exception("Timeout " + Status + " " + string.Join("; ", members.Select(m => m.name + ":" + m.StatusFor(ship) + " pos=" + m.transform.position)));
            if (stage == "dock")
            {
                if (ship.CanUsePassage(out _)) StartBoarding();
            }
            else if (stage == "board" && members.All(m => m.Transfer == null)) StartLeaving();
            else if (stage == "closed" && members.All(m => m.Transfer == null))
            {
                Check(members.All(m => m.assignedShip == ship), "closure during disembark retains assignment");
                ship.DockLink.shipPoint.GetComponent<AirlockPortal>().SetOperational(true);
                typeof(CrewShipsPanel).GetMethod("Submit", fields).Invoke(panel, new object[] { false });
                Check(members.All(m => m.Transfer != null), "UI retries unchecked disembark after reopening");
                stage = "leave"; started = Time.time;
            }
            else if (stage == "leave" && members.All(m => m.Transfer == null))
            {
                Check(members.All(m => !m.assignedShip && m.Person.CurrentRegion == ship.Station), "arrival outside removes assignment");
                Check(!CrewAssignmentManager.BlocksDeparture(ship.Ship), "completed transfers release departure block");
                Check(jumps == 0 && crossings >= 4, "continuous boarding and disembarking without teleport");
                Finish("PASS");
            }
        }
        catch (Exception exception) { Finish("FAIL " + exception); }
    }

    private static void Finish(string result)
    {
        EditorApplication.update -= Tick; panel?.Dispose(); panel = null; stage = null;
        Status = result + " samples=" + samples + " jumps=" + jumps + " regionChanges=" + crossings;
        lines.Add(Status); Directory.CreateDirectory("Temp/CrewValidation");
        File.WriteAllLines("Temp/CrewValidation/play-results.txt", lines);
        Debug.Log(Status);
    }
}
