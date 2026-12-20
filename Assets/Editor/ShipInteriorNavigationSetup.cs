using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Explicit scene migration; never modifies navigation or assets automatically on load.
public static class ShipInteriorNavigationSetup
{
    [MenuItem("Tools/Crew/Configure Main Ship Floor Navigation")]
    public static void Configure()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play first.");
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (scene.path != "Assets/rougetrade1_0demo.unity") throw new InvalidOperationException("Open the main scene first.");
        var manifest = UnityEngine.Object.FindObjectOfType<ShipCrewManifest>();
        if (!manifest) throw new InvalidOperationException("Missing crew ship.");
        manifest.ResolveReferences();
        var region = manifest.Interior;
        var floorRoot = region.CoordinateRoot.Find("floor");
        if (!floorRoot) throw new InvalidOperationException("Missing floor artwork.");
        var colliders = new List<Collider2D>();
        foreach (var renderer in floorRoot.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (!renderer.sprite) continue;
            var polygon = renderer.GetComponent<PolygonCollider2D>();
            if (!polygon) polygon = Undo.AddComponent<PolygonCollider2D>(renderer.gameObject);
            Undo.RecordObject(polygon, "Configure ship floor outline");
            polygon.isTrigger = true; polygon.offset = Vector2.zero;
            int count = renderer.sprite.GetPhysicsShapeCount();
            if (count == 0) throw new InvalidOperationException("Floor sprite needs a physics outline: " + renderer.name);
            polygon.pathCount = count;
            var points = new List<Vector2>();
            for (int i = 0; i < count; i++)
            {
                renderer.sprite.GetPhysicsShape(i, points);
                for (int p = 0; p < points.Count; p++)
                    points[p] = Vector2.Scale(points[p], new Vector2(renderer.flipX ? -1 : 1, renderer.flipY ? -1 : 1));
                polygon.SetPath(i, points.ToArray()); points.Clear();
            }
            colliders.Add(polygon);
            var surface = renderer.GetComponent<StationFloorSurface>();
            if (!surface) surface = Undo.AddComponent<StationFloorSurface>(renderer.gameObject);
            var surfaceData = new SerializedObject(surface);
            surfaceData.FindProperty("colliders").arraySize = 1;
            surfaceData.FindProperty("colliders").GetArrayElementAtIndex(0).objectReferenceValue = polygon;
            surfaceData.ApplyModifiedProperties();
        }
        var baker = region.GetComponent<StationGridBaker>();
        if (!baker) baker = Undo.AddComponent<StationGridBaker>(region.gameObject);
        var settings = new SerializedObject(baker);
        settings.FindProperty("shipGridOwner").objectReferenceValue = manifest.GetComponent<Shiper>();
        settings.FindProperty("coordinateRoot").objectReferenceValue = region.CoordinateRoot;
        settings.FindProperty("floorColliders").arraySize = colliders.Count;
        for (int i = 0; i < colliders.Count; i++) settings.FindProperty("floorColliders").GetArrayElementAtIndex(i).objectReferenceValue = colliders[i];
        settings.FindProperty("constrainMovementToFloor").boolValue = true;
        settings.FindProperty("agentRadius").floatValue = .25f;
        settings.FindProperty("obstacleCellPadding").floatValue = 0f;
        settings.ApplyModifiedProperties();
        var navigation = new SerializedObject(region);
        navigation.FindProperty("stationGridBaker").objectReferenceValue = baker;
        navigation.FindProperty("buildFallbackGridIfEmpty").boolValue = false;
        navigation.ApplyModifiedProperties();
        // Resolve the existing entrance to actual deck, rather than leaving it outside the hull.
        var bake = baker.BakeIncremental(true);
        while (bake.MoveNext()) { }
        if (!baker.IsReady) throw new InvalidOperationException("Ship floor bake failed.");
        var link = manifest.DockLink;
        Vector3 previous = link.shipPoint.position, chosen = default;
        float best = float.PositiveInfinity;
        var grid = region.Grid;
        for (int x = 0; x < grid.size.x; x++) for (int y = 0; y < grid.size.y; y++)
        {
            var node = grid.grid[x,y];
            if (node == null || node.isCollision) continue;
            var cell = grid.PositionFromNode(node);
            Vector3 world = region.CoordinateRoot.TransformPoint(new Vector3(cell.x, cell.y));
            if (!baker.ContainsFootprint(world, .6f)) continue;
            float distance = (world - previous).sqrMagnitude;
            if (distance >= best) continue;
            best = distance; chosen = world;
        }
        if (float.IsPositiveInfinity(best)) throw new InvalidOperationException("No valid deck entrance.");
        Undo.RecordObject(link.shipPoint, "Place entrance on deck"); link.shipPoint.position = chosen;
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("Ship floor navigation configured from " + colliders.Count + " floor outlines; entrance local=" +
            region.CoordinateRoot.InverseTransformPoint(chosen) + ". Ordinary movement stays on deck; dock crossings remain enabled.");
    }
}
