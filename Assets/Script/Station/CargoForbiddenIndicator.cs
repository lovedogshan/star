using UnityEngine;

/// <summary>Shows the single red cross used to mark cargo that cannot be hauled.</summary>
[DisallowMultipleComponent]
public sealed class CargoForbiddenIndicator : MonoBehaviour
{
    private CargoCrate2D cargo;
    private GameObject cross;
    private static Material sharedMaterial;

    private void Awake()
    {
        cargo = GetComponent<CargoCrate2D>();
        RefreshNow();
    }

    private void LateUpdate() => RefreshNow();
    private void OnEnable() => RefreshNow();
    private void OnDisable() { if (cross) cross.SetActive(false); }

    private void BuildCross()
    {
        Transform existing = transform.Find("Forbidden Red Cross");
        if (existing) { cross = existing.gameObject; return; }
        cross = new GameObject("Forbidden Red Cross");
        cross.transform.SetParent(transform, false);
        cross.transform.localPosition = new Vector3(0f, 0.55f, 0f);
        cross.transform.localScale = Vector3.one * 0.55f;

        CreateLine("Cross A", new Vector3(-0.35f, -0.35f, -0.1f), new Vector3(0.35f, 0.35f, -0.1f));
        CreateLine("Cross B", new Vector3(-0.35f, 0.35f, -0.1f), new Vector3(0.35f, -0.35f, -0.1f));
    }

    private void CreateLine(string name, Vector3 start, Vector3 end)
    {
        GameObject lineObject = new GameObject(name);
        lineObject.transform.SetParent(cross.transform, false);
        LineRenderer line = lineObject.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.positionCount = 2;
        line.SetPosition(0, start);
        line.SetPosition(1, end);
        line.startWidth = 0.14f;
        line.endWidth = 0.14f;
        line.startColor = new Color(0.95f, 0.08f, 0.08f, 1f);
        line.endColor = new Color(0.95f, 0.08f, 0.08f, 1f);
        if (!sharedMaterial) sharedMaterial = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
        line.sharedMaterial = sharedMaterial;
        SpriteRenderer body = GetComponent<SpriteRenderer>();
        if (body) line.sortingLayerID = body.sortingLayerID;
        line.sortingOrder = body ? body.sortingOrder + 10 : 100;
    }

    public void RefreshNow()
    {
        if (!cargo) cargo = GetComponent<CargoCrate2D>();
        if (!cargo) return;
        if (!cross) BuildCross();
        bool visible = enabled && cargo.Forbidden && !cargo.IsCarried && cargo.isActiveAndEnabled;
        if (cross.activeSelf != visible) cross.SetActive(visible);
        if (!visible) return;
        Camera camera = Camera.main;
        if (camera) cross.transform.rotation = camera.transform.rotation;
    }
}
