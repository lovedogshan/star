using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;
using UnityEngine.U2D;

/// <summary>Preserves uGUI world clicks without allocating hit arrays or missing-Renderer wrappers each frame.</summary>
[AddComponentMenu("Event/Buffered Physics 2D Raycaster")]
public sealed class BufferedPhysics2DRaycaster : Physics2DRaycaster
{
    private RaycastHit2D[] hits = new RaycastHit2D[64];
    private readonly List<SortingGroup> groups = new List<SortingGroup>(4);

    public override void Raycast(PointerEventData eventData, List<RaycastResult> results)
    {
        Ray ray = new Ray();
        float distance = 0f;
        int display = 0;
        if (!ComputeRayAndDistance(eventData, ref ray, ref display, ref distance)) return;

        // Grow only when crowded, so an arbitrary fixed limit cannot hide clickable objects.
        int count;
        while (true)
        {
            count = Physics2D.GetRayIntersectionNonAlloc(ray, hits, distance, finalEventMask);
            if (count < hits.Length) break;
            Array.Resize(ref hits, checked(hits.Length * 2));
        }

        for (int i = 0; i < count; i++)
        {
            RaycastHit2D hit = hits[i];
            hit.collider.TryGetComponent(out Renderer candidate);
            Renderer renderer = candidate is SpriteRenderer || candidate is TilemapRenderer || candidate is SpriteShapeRenderer
                ? candidate : null;
            var result = new RaycastResult
            {
                gameObject = hit.collider.gameObject,
                module = this,
                distance = hit.distance,
                worldPosition = hit.point,
                worldNormal = hit.normal,
                screenPosition = eventData.position,
                displayIndex = display,
                index = results.Count,
                sortingGroupID = -1,
                sortingGroupOrder = 0,
                sortingLayer = renderer ? renderer.sortingLayerID : 0,
                sortingOrder = renderer ? renderer.sortingOrder : 0
            };
            if (renderer)
            {
                renderer.GetComponentsInParent(false, groups);
                // Public API equivalent: the outermost enabled group controls external sorting.
                for (int g = groups.Count - 1; g >= 0; g--)
                {
                    SortingGroup group = groups[g];
                    if (!group.isActiveAndEnabled) continue;
                    result.sortingGroupID = group.GetInstanceID();
                    result.sortingGroupOrder = renderer.sortingOrder;
                    result.distance = Vector3.Dot(ray.direction, group.transform.position - ray.origin);
                    result.sortingLayer = group.sortingLayerID;
                    result.sortingOrder = group.sortingOrder;
                    break;
                }
            }
            results.Add(result);
        }
    }
}
