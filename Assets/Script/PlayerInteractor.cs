using System.Collections;
using System.Collections.Generic;
using UnityEngine;



public class PlayerInteractor : MonoBehaviour
{
    public float interactRadius = 1.2f;
    public LayerMask interactLayer;

    private IInteractable currentInteractable;
    private readonly Collider2D[] interactionHits = new Collider2D[64];
    private PersonCarry carry;

    private void Awake()
    {
        if (interactLayer.value == 0)
        {
            interactLayer = Physics2D.AllLayers;
        }
        TryGetComponent(out carry);
    }

    void Update()
    {
        FindInteractable();

        if (currentInteractable != null && Input.GetKeyDown(KeyCode.E))
        {
            currentInteractable.Interact(this);
        }
    }

    void FindInteractable()
    {
        currentInteractable = FindNearestInteractable();
    }

    private IInteractable FindNearestInteractable()
    {
        IInteractable nearestInteractable = null;

        int hitCount = Physics2D.OverlapCircleNonAlloc(transform.position, interactRadius, interactionHits, interactLayer);

        float nearestDistance = float.MaxValue;

        for (int i = 0; i < hitCount; i++)
        {
            Collider2D hit = interactionHits[i];
            if (!hit.TryGetComponent(out IInteractable interactable))
            {
                interactable = hit.GetComponentInParent<IInteractable>();
            }

            if (interactable == null) continue;
            PersonCarry hands = carry;
            if (hands && hands.Cargo && !(interactable is CargoInventoryArea) && !(interactable is ShipCargoDockLink)) continue;
            if ((!hands || !hands.Cargo) && interactable is CargoInventoryArea) continue;

            float dis = Vector2.Distance(transform.position, hit.transform.position);
            if (dis < nearestDistance)
            {
                nearestDistance = dis;
                nearestInteractable = interactable;
            }
        }

        return nearestInteractable;
    }

    public IInteractable GetCurrentInteractable()
    {
        return currentInteractable;
    }

    public bool HasNearbyInteractable()
    {
        return FindNearestInteractable() != null;
    }
}
