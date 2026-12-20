using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Explicit scene authoring; never spawns merchants automatically at runtime.</summary>
public static class StationMerchantSetup
{
    public const string MerchantName = "StationMerchant";
    public const string PrefabPath = "Assets/Prefber/StationMerchant.prefab";

    [MenuItem("Tools/Trading/Create Station Merchant")]
    public static void Create()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Stop Play before creating the merchant.");
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (scene.path != "Assets/rougetrade1_0demo.unity")
            throw new InvalidOperationException("Open rougetrade1_0demo first.");
        var existing = GameObject.Find(MerchantName);
        if (existing)
        {
            Selection.activeGameObject = existing;
            return;
        }
        var station = Object.FindObjectOfType<SpaceStationController>();
        var region = station ? station.GetComponent<NavigationRegion>() : null;
        var source = Object.FindObjectsOfType<Person>().FirstOrDefault(p => p.name == "PlayerEmployee_1");
        var oldShop = GameObject.Find("Shop");
        var depot = oldShop ? oldShop.GetComponent<ShopTradeDepot>() : null;
        var oldInteraction = oldShop ? oldShop.GetComponent<ShopNPC>() : null;
        if (!region || !source || !depot || !oldInteraction || !oldInteraction.shopUIPanel)
            throw new InvalidOperationException("Main scene merchant dependencies are missing.");
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath))
            throw new InvalidOperationException("Merchant prefab already exists; instantiate it instead of overwriting it.");

        // Copy the existing Person setup and artwork, without employee task ownership.
        var template = Object.Instantiate(source.gameObject);
        template.name = MerchantName;
        template.transform.SetParent(null, true);
        template.transform.localScale = source.transform.lossyScale;
        var behavior = template.GetComponent<AIBehavior>();
        if (behavior) Object.DestroyImmediate(behavior);
        var person = template.GetComponent<Person>();
        person.shiper = null;
        person.entityID = 0;
        var serialized = new SerializedObject(person);
        serialized.FindProperty("fullName").stringValue = "空间站商人";
        serialized.FindProperty("isOnlyInitialized").boolValue = false;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        var renderer = template.GetComponent<SpriteRenderer>();
        renderer.color = new Color(1f, .78f, .32f, 1f);
        var interaction = template.AddComponent<ShopNPC>();
        interaction.myShopData = oldInteraction.myShopData;

        // The prefab has no scene references; each instance connects to its own shop.
        var prefab = PrefabUtility.SaveAsPrefabAsset(template, PrefabPath);
        Object.DestroyImmediate(template);
        var merchant = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        Undo.RegisterCreatedObjectUndo(merchant, "Create station merchant");
        merchant.transform.SetParent(region.CoordinateRoot, true);
        merchant.transform.localPosition = new Vector3(-11, 1, 0);
        person = merchant.GetComponent<Person>();
        person.shiper = region.GetComponent<Shiper>();
        person.entityID = Object.FindObjectsOfType<Entity>().Where(e => e != person)
            .Select(e => e.entityID).DefaultIfEmpty(10000).Max() + 1;
        person.transformData = new TransformData();
        person.transformData.FormEntity(person);
        interaction = merchant.GetComponent<ShopNPC>();
        interaction.tradeDepot = depot;
        interaction.shopUIPanel = oldInteraction.shopUIPanel;
        PrefabUtility.RecordPrefabInstancePropertyModifications(person);
        PrefabUtility.RecordPrefabInstancePropertyModifications(interaction);
        PrefabUtility.RecordPrefabInstancePropertyModifications(merchant.transform);

        // Keep the shop's stock/buffers; replace its old oversized merchant display.
        Undo.RecordObject(oldInteraction, "Replace merchant interaction");
        oldInteraction.enabled = false;
        var oldRenderer = oldShop.GetComponent<SpriteRenderer>();
        if (oldRenderer) { Undo.RecordObject(oldRenderer, "Hide old merchant display"); oldRenderer.enabled = false; }
        foreach (var collider in oldShop.GetComponents<Collider2D>())
        { Undo.RecordObject(collider, "Remove old merchant obstacle"); collider.enabled = false; }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Selection.activeGameObject = merchant;
        SceneView.lastActiveSceneView?.FrameSelected();
        Debug.Log("Created StationMerchant: Person, station region, existing shop, no employee AI.", merchant);
    }
}
