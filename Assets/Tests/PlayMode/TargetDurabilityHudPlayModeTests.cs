using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif

public sealed class TargetDurabilityHudPlayModeTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] ResourcePrefabPaths =
    {
        "Assets/Prefabs/New/Resources/BaseResource_prefab.prefab",
        "Assets/Prefabs/New/Resources/WoodResource_prefab.prefab",
        "Assets/Prefabs/New/Resources/ThornyBushResource.prefab"
    };

    private GameObject player;
    private GameObject playerStaging;
    private GameObject wood;
    private GameObject bush;
    private GameObject invalidResource;
    private ScriptableObject invalidResourceProfile;
    private Component playerInteraction;
    private Component hud;
    private Component playerInput;
    private GameObject durabilityRoot;
    private UnityEngine.UI.Image durabilityFill;
    private Component durabilityName;
    private Component durabilityValue;

    [UnityTest]
    public IEnumerator AuthoredHudShowsExactTargetStateAndDefersToExistingProgress()
    {
#if !UNITY_EDITOR
        Assert.Ignore("The authored PlayerNew and resource prefabs are loaded through AssetDatabase.");
        yield break;
#else
        if (Unity.Netcode.NetworkManager.Singleton != null && Unity.Netcode.NetworkManager.Singleton.IsListening)
            Assert.Ignore("This local HUD fixture requires the Editor to be offline.");

        GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNew.prefab");
        Assert.That(playerPrefab, Is.Not.Null);
        playerStaging = new GameObject("Target durability HUD inactive staging");
        playerStaging.SetActive(false);
        player = UnityEngine.Object.Instantiate(playerPrefab, playerStaging.transform);
        player.name = "Target durability HUD test player";
        player.transform.position = new Vector3(0f, 100f, 0f);
        Type interactionType = Resolve("PlayerInteractionNew, Assembly-CSharp");
        Type hudType = Resolve("LookingAtComponentUI, Assembly-CSharp");
        Type inputType = Resolve("PlayerInputNew, Assembly-CSharp");
        Type resourceType = Resolve("BaseResourceNew, Assembly-CSharp");
        playerInteraction = player.GetComponent(interactionType);
        playerInput = player.GetComponent(inputType);
        playerInput.GetType().GetProperty("enabled").SetValue(playerInput, false);
        playerStaging.SetActive(true);
        hud = player.GetComponentInChildren(hudType, true);
        Assert.That(playerInteraction, Is.Not.Null);
        Assert.That(playerInput, Is.Not.Null);
        Assert.That(hud, Is.Not.Null);
        durabilityRoot = (GameObject)GetField(hud, "targetDurabilityRoot");
        durabilityName = (Component)GetField(hud, "targetDurabilityNameText");
        durabilityValue = (Component)GetField(hud, "targetDurabilityValueText");
        durabilityFill = (UnityEngine.UI.Image)GetField(hud, "targetDurabilityFill");
        Assert.That(durabilityRoot, Is.Not.Null);
        Assert.That(durabilityName, Is.Not.Null);
        Assert.That(durabilityValue, Is.Not.Null);
        Assert.That(durabilityFill, Is.Not.Null);
        Assert.That(durabilityRoot.activeSelf, Is.False, "The authored durability panel starts inactive.");

        wood = InstantiateResource("Assets/Prefabs/New/Resources/WoodResource_prefab.prefab");
        bush = InstantiateResource("Assets/Prefabs/New/Resources/ThornyBushResource.prefab");
        yield return null;
        yield return null;
        string woodName = ResourceName(wood, resourceType);
        float woodMaximum = ResourceMaximum(wood, resourceType);
        Assert.That((bool)resourceType.GetProperty("CanBeDestroyed").GetValue(wood.GetComponent(resourceType)), Is.True);
        SetCurrentTarget(wood.GetComponent(resourceType));
        EvaluateHud();
        Assert.That(durabilityRoot.activeSelf, Is.True, "A full durability target is shown as soon as it is aimed.");
        Assert.That(ReadText(durabilityName), Is.EqualTo(woodName));
        Assert.That(ReadText(durabilityValue), Is.EqualTo(Format(woodMaximum) + " / " + Format(woodMaximum)));
        Assert.That(durabilityFill.type, Is.EqualTo(UnityEngine.UI.Image.Type.Filled));
        Assert.That(durabilityFill.fillMethod, Is.EqualTo(UnityEngine.UI.Image.FillMethod.Horizontal));
        Assert.That(durabilityFill.fillAmount, Is.EqualTo(1f).Within(0.000001f));

        SetInventoryItem("Assets/ScriptableObjectAssets/New/Shovel.asset");
        wood.transform.position = player.transform.position + Vector3.forward;
        EvaluateHud();
        Assert.That(PromptText(), Does.Contain("Equip Axe"), "A wrong tool keeps the existing equip prompt while the durability strip remains visible.");
        Assert.That(durabilityRoot.activeSelf, Is.True);

        SetInventoryItem("Assets/ScriptableObjectAssets/New/Axe.asset");
        wood.transform.position = player.transform.position + Vector3.forward * 2.4f;
        EvaluateHud();
        Assert.That(PromptText(), Does.Contain("Move closer"), "Beyond hit range, the existing range prompt is preserved.");
        Assert.That(durabilityRoot.activeSelf, Is.True, "The strip remains available beyond hit range.");

        SetResourceDurability(wood, resourceType, 24.4f);
        EvaluateHud();
        Assert.That(ReadText(durabilityValue), Is.EqualTo("24 / " + Format(woodMaximum)));
        Assert.That(durabilityFill.fillAmount, Is.EqualTo(24.4f / woodMaximum).Within(0.000001f),
            "The bar uses the exact fraction while the number uses the rounded value.");
        SetResourceDurability(wood, resourceType, 0.4f);
        EvaluateHud();
        Assert.That(ReadText(durabilityValue), Is.EqualTo("<1 / " + Format(woodMaximum)));
        Assert.That(durabilityFill.fillAmount, Is.EqualTo(0.4f / woodMaximum).Within(0.000001f));

        Component playerInteractionComponent = playerInteraction;
        Type bucketType = Resolve("PortableSubstanceContainer, Assembly-CSharp");
        Component bucket = wood.GetComponent(bucketType);
        if (bucket == null) bucket = wood.AddComponent(bucketType);
        SetField(playerInteractionComponent, "activeBucketHold", bucket);
        EvaluateHud();
        GameObject progressHolder = (GameObject)GetField(hud, "progressCircleHolder");
        Assert.That(progressHolder.activeSelf, Is.True, "The existing bucket progress presentation remains active.");
        Assert.That(durabilityRoot.activeSelf, Is.False, "An in-progress presentation takes priority over target durability.");
        SetField(playerInteractionComponent, "activeBucketHold", null);

        Type resourceSoType = Resolve("BaseResourceSO, Assembly-CSharp");
        object woodSo = resourceType.GetMethod("GetBaseResourceSO").Invoke(wood.GetComponent(resourceType), null);
        invalidResourceProfile = UnityEngine.Object.Instantiate((ScriptableObject)woodSo);
        resourceSoType.GetField("resourceName").SetValue(invalidResourceProfile, "Invalid target");
        resourceSoType.GetField("resourceDurability").SetValue(invalidResourceProfile, 10f);
        resourceSoType.GetField("baseResourceDestructionRecipeArray").SetValue(invalidResourceProfile, Array.CreateInstance(Resolve("BaseResourceDestructionRecipe, Assembly-CSharp"), 0));
        invalidResource = GameObject.CreatePrimitive(PrimitiveType.Cube);
        invalidResource.name = "Invalid durability target";
        Component invalid = invalidResource.AddComponent(resourceType);
        SetField(invalid, "baseResourceSO", invalidResourceProfile);
        SetResourceDurability(invalidResource, resourceType, 10f);
        yield return null;
        SetResourceDurability(invalidResource, resourceType, 10f);
        SetCurrentTarget(invalid);
        EvaluateHud();
        Assert.That(durabilityRoot.activeSelf, Is.False, "Resources without a destruction recipe have no target strip.");

        string bushName = ResourceName(bush, resourceType);
        SetCurrentTarget(bush.GetComponent(resourceType));
        EvaluateHud();
        Assert.That(durabilityRoot.activeSelf, Is.True);
        Assert.That(ReadText(durabilityName), Is.EqualTo(bushName), "Switching targets immediately replaces the name and presentation.");
        SetResourceDurability(bush, resourceType, 0f);
        EvaluateHud();
        Assert.That(durabilityRoot.activeSelf, Is.False, "Depleted resources clear the strip immediately.");
        SetCurrentTarget(null);
        EvaluateHud();
        Assert.That(durabilityRoot.activeSelf, Is.False, "Losing the target leaves no stale strip visible.");
        yield return null;
#endif
    }

    [UnityTest]
    public IEnumerator PlayerAndResourcePrefabsKeepOnlyTheTargetDurabilityHudActive()
    {
#if !UNITY_EDITOR
        Assert.Ignore("Prefab inspection requires the Unity Editor AssetDatabase.");
        yield break;
#else
        GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNew.prefab");
        Type hudType = Resolve("LookingAtComponentUI, Assembly-CSharp");
        Component hudPrefab = playerPrefab.GetComponentInChildren(hudType, true);
        Assert.That(GetField(hudPrefab, "targetDurabilityRoot"), Is.Not.Null);
        Assert.That(GetField(hudPrefab, "targetDurabilityNameText"), Is.Not.Null);
        Assert.That(GetField(hudPrefab, "targetDurabilityValueText"), Is.Not.Null);
        Assert.That(GetField(hudPrefab, "targetDurabilityFill"), Is.Not.Null);

        foreach (string path in ResourcePrefabPaths)
        {
            GameObject resource = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(resource, Is.Not.Null, path);
            foreach (string legacyName in new[] { "BaseResourceDurabilityUI", "BaseResourceNeededEquippableItemUI" })
            {
                Transform legacy = resource.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == legacyName);
                Assert.That(legacy, Is.Not.Null, path + " must retain the legacy component binding.");
                Assert.That(legacy.gameObject.activeSelf, Is.False, path + " must deactivate " + legacyName + ".");
            }
        }
        yield return null;
#endif
    }

    [TearDown]
    public void TearDown()
    {
        if (player != null) UnityEngine.Object.DestroyImmediate(player);
        if (playerStaging != null) UnityEngine.Object.DestroyImmediate(playerStaging);
        if (wood != null) UnityEngine.Object.DestroyImmediate(wood);
        if (bush != null) UnityEngine.Object.DestroyImmediate(bush);
        if (invalidResource != null) UnityEngine.Object.DestroyImmediate(invalidResource);
        if (invalidResourceProfile != null) UnityEngine.Object.DestroyImmediate(invalidResourceProfile);
    }

#if UNITY_EDITOR
    private GameObject InstantiateResource(string path)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Assert.That(prefab, Is.Not.Null, path);
        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        instance.name = path.Substring(path.LastIndexOf('/') + 1);
        instance.transform.position = player.transform.position + Vector3.forward * 50f;
        return instance;
    }

    private void SetInventoryItem(string assetPath)
    {
        Component inventory = player.GetComponent(Resolve("PlayerInventory, Assembly-CSharp"));
        Type equippableType = Resolve("EquippableItemSO, Assembly-CSharp");
        Array slots = (Array)GetField(inventory, "inventoryItems");
        if (slots == null || slots.Length == 0)
        {
            slots = Array.CreateInstance(equippableType, 2);
            SetField(inventory, "inventoryItems", slots);
        }
        slots.SetValue(AssetDatabase.LoadAssetAtPath(assetPath, equippableType), 0);
        SetField(inventory, "_currentInventoryOccupiedSlots", 1);
        SetField(inventory, "_selectedItemIndex", 0);
    }
#endif

    private void SetCurrentTarget(Component target) => playerInteraction.GetType()
        .GetMethod("SetCurrentTarget", PrivateInstance).Invoke(playerInteraction, new object[] { target });
    private void EvaluateHud()
    {
        SetField(playerInput, "inputInitialized", true);
        try
        {
            Assert.That((bool)playerInput.GetType().GetProperty("IsLocalGameplayInputActive").GetValue(playerInput), Is.True);
            hud.GetType().GetMethod("LateUpdate", PrivateInstance).Invoke(hud, null);
        }
        finally
        {
            SetField(playerInput, "inputInitialized", false);
        }
    }
    private string PromptText() => ReadText((Component)GetField(hud, "componentInfoText"));
    private static string ReadText(Component text) => (string)text.GetType().GetProperty("text").GetValue(text);
    private static string ResourceName(GameObject target, Type resourceType)
    {
        Component resource = target.GetComponent(resourceType);
        object profile = resourceType.GetMethod("GetBaseResourceSO").Invoke(resource, null);
        return (string)profile.GetType().GetField("resourceName").GetValue(profile);
    }
    private static float ResourceMaximum(GameObject target, Type resourceType)
    {
        Component resource = target.GetComponent(resourceType);
        object profile = resourceType.GetMethod("GetBaseResourceSO").Invoke(resource, null);
        return (float)profile.GetType().GetField("resourceDurability").GetValue(profile);
    }
    private static void SetResourceDurability(GameObject target, Type resourceType, float value) =>
        SetField(target.GetComponent(resourceType), "resourceDurability", value);
    private static object GetField(object target, string name) => target.GetType()
        .GetField(name, PrivateInstance).GetValue(target);
    private static void SetField(object target, string name, object value) => target.GetType()
        .GetField(name, PrivateInstance).SetValue(target, value);
    private static string Format(float value) => value > 0f && value < 1f ? "<1" : Mathf.RoundToInt(value).ToString();
    private static Type Resolve(string name) => Type.GetType(name);
}

