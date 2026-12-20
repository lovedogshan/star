using UnityEngine;
using UnityEngine.EventSystems;

// Dragging only reorders presentation slots; the physical inventory never changes.
public class ItemOnDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    public Transform originalParent;
    public Inventory cargo;
    private CanvasGroup group;
    public void OnBeginDrag(PointerEventData eventData)
    {
        originalParent = transform.parent;
        if (!originalParent) return;
        group = GetComponent<CanvasGroup>();
        transform.SetParent(originalParent.parent, true);
        if (group) group.blocksRaycasts = false;
    }
    public void OnDrag(PointerEventData eventData)
    {
        if (originalParent) transform.position = eventData.position;
    }
    public void OnEndDrag(PointerEventData eventData)
    {
        if (!originalParent) return;
        var hit = eventData.pointerCurrentRaycast.gameObject;
        var target = hit ? hit.GetComponentInParent<Slot>() : null;
        var source = originalParent.GetComponent<Slot>();
        if (source && target && target.transform.parent == source.transform.parent)
            source.transform.SetSiblingIndex(target.transform.GetSiblingIndex());
        transform.SetParent(originalParent, false);
        transform.localPosition = Vector3.zero;
        if (group) group.blocksRaycasts = true;
        originalParent = null;
    }
}
