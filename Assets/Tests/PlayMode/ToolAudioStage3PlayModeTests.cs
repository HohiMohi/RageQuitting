using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public sealed class ToolAudioStage3PlayModeTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private GameObject owner;
    private GameObject cameraObject;
    private GameObject targetObject;
    private Component controller;
    private Component interaction;
    private Component inventory;
    private Component pilot;
    private Type controllerType;
    private ScriptableObject item;
    private bool itemIsFixture;

    [TestCase("Pickaxe", "Stone")]
    [TestCase("Shovel", "Soil")]
    [TestCase("Wrench", "Metal")]
    [TestCase("Crowbar", "Wood")]
    public void Stage3ToolsHaveDistinctStrikeWhooshesAndMaterialContactCues(string itemName, string surfaceName)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNew.prefab");
        Assert.That(prefab, Is.Not.Null);
        Component configuredPilot = prefab.GetComponent(Type.GetType("ToolActionAudioPilot, Assembly-CSharp"));
        var fixture = new GameObject("Stage3 audio profile fixture");
        Component instancePilot = fixture.AddComponent(configuredPilot.GetType());
        EditorUtility.CopySerialized(configuredPilot, instancePilot);
        ScriptableObject tool = AssetDatabase.LoadAssetAtPath<ScriptableObject>(
            "Assets/ScriptableObjectAssets/New/" + itemName + ".asset");
        try
        {
            Assert.That((bool)instancePilot.GetType().GetMethod("IsConfiguredFor").Invoke(instancePilot, new object[] { tool }), Is.True);
            Assert.That((bool)instancePilot.GetType().GetMethod("PlayWhoosh").Invoke(instancePilot, new object[] { tool }), Is.True);
            AudioSource ownerSource = fixture.GetComponent<AudioSource>();
            Assert.That(ownerSource, Is.Not.Null);
            Assert.That(ownerSource.spatialBlend, Is.EqualTo(0f), "The owner's strike cue remains 2D.");

            Assert.That((bool)instancePilot.GetType().GetMethod("PlayRemoteWhoosh").Invoke(instancePilot,
                new object[] { tool, new Vector3(2f, 0f, 0f) }), Is.True);
            GameObject remote = GameObject.Find("Tool Whoosh Audio");
            Assert.That(remote, Is.Not.Null);
            AudioSource remoteSource = remote.GetComponent<AudioSource>();
            Assert.That(remoteSource.spatialBlend, Is.EqualTo(1f));
            Assert.That(remoteSource.minDistance, Is.EqualTo(1f));
            Assert.That(remoteSource.maxDistance, Is.EqualTo(6f));

            MethodInfo contact = instancePilot.GetType().GetMethod("PlayContact");
            object surface = Enum.Parse(contact.GetParameters()[1].ParameterType, surfaceName);
            Assert.That((bool)contact.Invoke(instancePilot, new object[] { tool, surface, Vector3.one, false }), Is.True);
            GameObject contactObject = GameObject.Find("Tool Contact Audio");
            Assert.That(contactObject, Is.Not.Null);
            AudioSource contactSource = contactObject.GetComponent<AudioSource>();
            Assert.That(contactSource.spatialBlend, Is.EqualTo(1f));
            Assert.That(contactSource.minDistance, Is.EqualTo(1f));
            Assert.That(contactSource.maxDistance, Is.EqualTo(12f));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(fixture);
            DestroyNamed("Tool Whoosh Audio");
            DestroyNamed("Tool Contact Audio");
        }
    }

    [TestCase("Pickaxe", "Stone", true)]
    [TestCase("Shovel", "Soil", true)]
    [TestCase("Wrench", "Metal", true)]
    [TestCase("Crowbar", "Wood", false)]
    public void ProgressCueUsesTheCommittedToolMaterialMapping(string itemName, string surfaceName, bool expected)
    {
        DestroyNamed("Tool Progress Accent Audio");
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNew.prefab");
        Type pilotType = Type.GetType("ToolActionAudioPilot, Assembly-CSharp");
        Component instancePilot = new GameObject("Stage3 progress fixture").AddComponent(pilotType);
        EditorUtility.CopySerialized(prefab.GetComponent(pilotType), instancePilot);
        ScriptableObject tool = AssetDatabase.LoadAssetAtPath<ScriptableObject>(
            "Assets/ScriptableObjectAssets/New/" + itemName + ".asset");
        try
        {
            MethodInfo play = pilotType.GetMethod("PlayProgressAccent");
            object surface = Enum.Parse(play.GetParameters()[1].ParameterType, surfaceName);
            Assert.That((bool)play.Invoke(instancePilot, new object[] { tool, surface, new Vector3(2f, 3f, 4f) }),
                Is.EqualTo(expected));
            Vector3 expectedPosition = new Vector3(2f, 3f, 4f);
            GameObject cue = Array.Find(FindNamed("Tool Progress Accent Audio"),
                candidate => candidate.transform.position == expectedPosition);
            Assert.That(cue != null, Is.EqualTo(expected));
            if (cue != null)
            {
                Assert.That(cue.transform.position, Is.EqualTo(expectedPosition));
                AudioSource source = cue.GetComponent<AudioSource>();
                Assert.That(source.spatialBlend, Is.EqualTo(1f));
                Assert.That(source.maxDistance, Is.EqualTo(12f));
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instancePilot.gameObject);
            DestroyNamed("Tool Progress Accent Audio");
        }
    }

    [Test]
    public void OrdinaryToolMissPlaysOneContactWithoutImpactVisualsOrHitFeedback()
    {
        CreateActionFixture("Pickaxe", false);
        try
        {
            MethodInfo nearest = controllerType.GetMethod("TryFindNearestSolidHit", PrivateInstance);
            object[] rayArgs = { new Ray(cameraObject.transform.position, cameraObject.transform.forward), 2f, default(RaycastHit) };
            Assert.That((bool)nearest.Invoke(controller, rayArgs), Is.True, "The test geometry is the nearest solid hit.");
            Assert.That((bool)controllerType.GetMethod("IsImpactPointInActionVolume", PrivateInstance)
                .Invoke(controller, new object[] { ((RaycastHit)rayArgs[2]).point, 1f }), Is.True,
                "The contact point lies inside the ordinary action box.");
            ResolveStrike();
            Assert.That(GameObject.Find("Tool Contact Audio"), Is.Not.Null,
                "A nearest solid geometry contact gets an audio-only cue.");
            Assert.That(FindNamed("Tool Contact Audio"), Has.Length.EqualTo(1));
            Assert.That(GameObject.Find("ActionImpactEffect"), Is.Null,
                "An audio-only geometry contact has no impact VFX.");
            Assert.That(controllerType.GetProperty("CurrentActionHit").GetValue(controller), Is.EqualTo(false),
                "A geometry contact does not become a gameplay hit.");
        }
        finally { DisposeFixture(); }
    }

    [Test]
    public void ExistingGameplayHitDoesNotAlsoEmitTheAudioOnlyMissCue()
    {
        CreateActionFixture("Pickaxe", true);
        try
        {
            ResolveStrike();
            Assert.That(FindNamed("Tool Contact Audio"), Has.Length.EqualTo(1),
                "The actual hit contact is played once and bypasses the miss-only route.");
            Assert.That(controllerType.GetProperty("CurrentActionHit").GetValue(controller), Is.EqualTo(true));
        }
        finally { DisposeFixture(); }
    }

    [Test]
    public void PickaxeResourceProgressCueRequiresAnActualDurabilityDecrease()
    {
        CreateActionFixture("Pickaxe", true, "IronVeinResource_prefab.prefab");
        try
        {
            Component resource = targetObject.GetComponent(Type.GetType("BaseResourceNew, Assembly-CSharp"));
            PropertyInfo durability = resource.GetType().GetProperty("CurrentResourceDurability", PrivateInstance);
            float before = (float)durability.GetValue(resource);
            ResolveStrike();
            float after = (float)durability.GetValue(resource);
            Assert.That(after, Is.LessThan(before), "The authored pickaxe recipe must commit real Iron Vein durability loss.");
            Assert.That(FindNamed("Tool Progress Accent Audio"), Has.Length.EqualTo(1));

            DisposeFixture();
            DestroyNamed("Tool Progress Accent Audio");
            Assert.That(FindNamed("Tool Progress Accent Audio"), Is.Empty, "Clear the prior successful cue before the no-op case.");
            CreateActionFixture("Pickaxe", true, "IronVeinResource_prefab.prefab");
            item = UnityEngine.Object.Instantiate(item);
            itemIsFixture = true;
            item.GetType().GetField("damage").SetValue(item, 0f);
            item.GetType().GetField("resourceDamage").SetValue(item, 0f);
            SetInventoryItem(item);
            before = (float)durability.GetValue(targetObject.GetComponent(Type.GetType("BaseResourceNew, Assembly-CSharp")));
            ResolveStrike();
            after = (float)durability.GetValue(targetObject.GetComponent(Type.GetType("BaseResourceNew, Assembly-CSharp")));
            Assert.That(after, Is.EqualTo(before), "A recognized recipe with zero damage is not committed progress.");
            Assert.That(FindNamed("Tool Progress Accent Audio"), Is.Empty);
        }
        finally { DisposeFixture(); }
    }

    [TestCase(0f, 0f, false)]
    [TestCase(0f, 0.1f, false)]
    [TestCase(0.1f, 0f, true)]
    [TestCase(1f, 0f, true)]
    public void ShovelProgressSnapshotRequiresStoredWorkOrSoilRemovalTransition(
        float progressAfter, float timerAfter, bool expected)
    {
        AssertShovelSnapshotProgress(progressAfter, timerAfter, false, expected);
    }

    private static void AssertShovelSnapshotProgress(float progressAfter, float timerAfter,
        bool enteredSoilRemoval, bool expected)
    {
        Type stateType = Type.GetType("BridgeComponentNetworkState, Assembly-CSharp");
        Type componentType = Type.GetType("BridgeComponent, Assembly-CSharp");
        Type shovelType = Type.GetType("EquippableItemType, Assembly-CSharp");
        var target = new GameObject("Stage3 shovel progress snapshot fixture");
        target.AddComponent(componentType);
        object before = Activator.CreateInstance(stateType);
        object after = Activator.CreateInstance(stateType);
        int digging = (int)Enum.Parse(Type.GetType("BridgeConstructionStage, Assembly-CSharp"), "Digging");
        int loosening = (int)Enum.Parse(Type.GetType("FoundationDiggingSubstage, Assembly-CSharp"), "Loosening");
        stateType.GetField("constructionStage").SetValue(before, digging);
        stateType.GetField("constructionStage").SetValue(after, digging);
        stateType.GetField("constructionValueB").SetValue(before, loosening);
        stateType.GetField("constructionValueB").SetValue(after, loosening);
        stateType.GetField("constructionProgress").SetValue(after, progressAfter);
        stateType.GetField("constructionAux1").SetValue(after, timerAfter);
        if (enteredSoilRemoval)
        {
            int soilRemoval = (int)Enum.Parse(Type.GetType("FoundationDiggingSubstage, Assembly-CSharp"), "SoilRemoval");
            stateType.GetField("constructionValueB").SetValue(after, soilRemoval);
        }
        MethodInfo compare = Type.GetType("GameplayManager, Assembly-CSharp").GetMethod("HasToolActionProgressed",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        bool progressed = (bool)compare.Invoke(null, new[] { target.GetComponent(componentType),
            Enum.Parse(shovelType, "Shovel"), before, after });
        Assert.That(progressed, Is.EqualTo(expected));
        UnityEngine.Object.DestroyImmediate(target);
    }

    private void CreateActionFixture(string itemName, bool damageable, string resourcePrefabName = null)
    {
        Type inputType = Type.GetType("PlayerInputNew, Assembly-CSharp");
        Type inventoryType = Type.GetType("PlayerInventory, Assembly-CSharp");
        Type interactionType = Type.GetType("PlayerInteractionNew, Assembly-CSharp");
        controllerType = Type.GetType("PlayerActionController, Assembly-CSharp");
        Type pilotType = Type.GetType("ToolActionAudioPilot, Assembly-CSharp");
        owner = new GameObject("Stage3 action contact fixture");
        owner.AddComponent(inputType);
        inventory = owner.AddComponent(inventoryType);
        interaction = owner.AddComponent(interactionType);
        owner.AddComponent(pilotType);
        pilot = owner.GetComponent(pilotType);
        Component sourcePilot = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNew.prefab").GetComponent(pilotType);
        EditorUtility.CopySerialized(sourcePilot, pilot);
        owner.AddComponent(Type.GetType("ActionImpactEffectSpawner, Assembly-CSharp"));
        controller = owner.AddComponent(controllerType);
        controllerType.GetField("_toolActionAudioPilot", PrivateInstance).SetValue(controller, pilot);
        Transform holder = new GameObject("Action holder").transform;
        holder.SetParent(owner.transform, false);
        holder.localPosition = new Vector3(0f, 0f, 0.5f);
        controllerType.GetField("actionTransformHolder", PrivateInstance).SetValue(controller, holder);

        cameraObject = new GameObject("Stage3 action aim camera");
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.nearClipPlane = 0.03f;
        cameraObject.transform.position = new Vector3(0f, 0f, -1f);
        cameraObject.transform.rotation = Quaternion.identity;
        interaction.GetType().GetField("aimCamera", PrivateInstance).SetValue(interaction, camera);
        item = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/ScriptableObjectAssets/New/" + itemName + ".asset");
        SetInventoryItem(item);
        controllerType.GetField("actionRange", PrivateInstance).SetValue(controller,
            item.GetType().GetField("actionRange").GetValue(item));
        controllerType.GetField("actionDamage", PrivateInstance).SetValue(controller,
            item.GetType().GetField("damage").GetValue(item));

        targetObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
        targetObject.name = "Stage3 solid target";
        targetObject.transform.position = new Vector3(0f, 0f, 0.75f);
        if (damageable)
        {
            UnityEngine.Object.DestroyImmediate(targetObject);
            targetObject = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/New/Resources/" + (resourcePrefabName ?? "WoodenLogResource_prefab.prefab")));
            targetObject.name = "Stage3 damageable resource target";
            targetObject.transform.position = new Vector3(0f, 0f, 0.75f);
            Component resource = targetObject.GetComponent(Type.GetType("BaseResourceNew, Assembly-CSharp"));
            Assert.That(resource, Is.Not.Null);
            interaction.GetType().GetField("_currentTarget", PrivateInstance)
                .SetValue(interaction, resource);
        }
        Physics.SyncTransforms();
    }

    private void ResolveStrike()
    {
        controllerType.GetMethod("StartProfiledAction", PrivateInstance).Invoke(controller, new[] { item });
        Type phaseType = Type.GetType("EquippableActionPhase, Assembly-CSharp");
        controllerType.GetMethod("SetProfiledActionPhase", PrivateInstance)
            .Invoke(controller, new[] { Enum.Parse(phaseType, "Strike") });
        controllerType.GetMethod("ResolveProfiledImpact", PrivateInstance).Invoke(controller, null);
    }

    private void SetInventoryItem(ScriptableObject selected)
    {
        FieldInfo itemsField = inventory.GetType().GetField("inventoryItems", PrivateInstance);
        Array items = Array.CreateInstance(itemsField.FieldType.GetElementType(), 2);
        items.SetValue(selected, 0);
        itemsField.SetValue(inventory, items);
        inventory.GetType().GetField("_currentInventoryOccupiedSlots", PrivateInstance).SetValue(inventory, 1);
        inventory.GetType().GetField("_selectedItemIndex", PrivateInstance).SetValue(inventory, 0);
    }

    private void DisposeFixture()
    {
        if (owner != null) UnityEngine.Object.DestroyImmediate(owner);
        if (cameraObject != null) UnityEngine.Object.DestroyImmediate(cameraObject);
        if (targetObject != null) UnityEngine.Object.DestroyImmediate(targetObject);
        if (itemIsFixture && item != null) UnityEngine.Object.DestroyImmediate(item);
        itemIsFixture = false;
        DestroyNamed("Tool Whoosh Audio");
        DestroyNamed("Tool Contact Audio");
        DestroyNamed("ActionImpactEffect");
        DestroyNamed("Tool Progress Accent Audio");
    }

    private static GameObject[] FindNamed(string name)
    {
        var found = new System.Collections.Generic.List<GameObject>();
        foreach (GameObject candidate in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            if (candidate.name == name) found.Add(candidate);
        return found.ToArray();
    }

    private static void DestroyNamed(string name)
    {
        foreach (GameObject candidate in FindNamed(name)) UnityEngine.Object.DestroyImmediate(candidate);
    }

    [Test]
    public void SoilRemovalSubstageTransitionCountsEvenWhenContinuousProgressResets()
    {
        AssertShovelSnapshotProgress(0f, 0f, true, true);
    }

    [Test]
    public void WrenchProgressUsesCrossBeamClampOrGirderFastenerGrowthAndIgnoresPairTimer()
    {
        Type bridgeType = Type.GetType("BridgeComponent, Assembly-CSharp");
        Type siteType = Type.GetType("BridgeConstructionSite, Assembly-CSharp");
        Type crossBeamType = Type.GetType("BridgeCrossBeamConstructionSite, Assembly-CSharp");
        Type girderType = Type.GetType("BridgeGirderConstructionSite, Assembly-CSharp");
        Type stageType = Type.GetType("BridgeConstructionStage, Assembly-CSharp");
        Type toolType = Type.GetType("EquippableItemType, Assembly-CSharp");
        Type stateType = Type.GetType("BridgeComponentNetworkState, Assembly-CSharp");
        MethodInfo capture = Type.GetType("GameplayManager, Assembly-CSharp").GetMethod(
            "CaptureToolActionProgressState", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        MethodInfo compare = Type.GetType("GameplayManager, Assembly-CSharp").GetMethod(
            "HasToolActionProgressed", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        object wrench = Enum.Parse(toolType, "Wrench");
        GameObject crossBeam = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/New/BridgeComponents/WoodenCrossBeamBridgeComponent.prefab"));
        GameObject girder = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/New/BridgeComponents/WoodenMainGirderBridgeComponent.prefab"));
        try
        {
            Component crossComponent = crossBeam.GetComponent(bridgeType);
            Component crossSite = crossBeam.GetComponent(crossBeamType);
            siteType.GetField("currentStage", PrivateInstance).SetValue(crossSite, Enum.Parse(stageType, "Clamping"));
            crossBeamType.GetField("leftClampProgress", PrivateInstance).SetValue(crossSite, 0f);
            crossBeamType.GetField("rightClampProgress", PrivateInstance).SetValue(crossSite, 0f);
            object clampBefore = capture.Invoke(null, new[] { crossComponent });
            crossBeamType.GetField("leftClampProgress", PrivateInstance).SetValue(crossSite, 0.1f);
            object clampAfter = capture.Invoke(null, new[] { crossComponent });
            Assert.That((bool)compare.Invoke(null, new[] { crossComponent, wrench, clampBefore, clampAfter }), Is.True,
                "CrossBeam aux clamp growth counts as real fastening progress while the stage is Clamping.");

            Component girderComponent = girder.GetComponent(bridgeType);
            Component girderSite = girder.GetComponent(girderType);
            siteType.GetField("currentStage", PrivateInstance).SetValue(girderSite, Enum.Parse(stageType, "Fastening"));
            girderType.GetField("activeFirstFastenerIndex", PrivateInstance).SetValue(girderSite, 0);
            girderType.GetField("fastenerPairDeadline", PrivateInstance).SetValue(girderSite, 10d);
            object timerBefore = capture.Invoke(null, new[] { girderComponent });
            girderType.GetField("fastenerPairDeadline", PrivateInstance).SetValue(girderSite, 11d);
            object timerAfter = capture.Invoke(null, new[] { girderComponent });
            Assert.That((bool)compare.Invoke(null, new[] { girderComponent, wrench, timerBefore, timerAfter }), Is.False,
                "Girder pair-window time is not construction progress.");

            Array fasteners = (Array)girderType.GetField("fastenerProgress", PrivateInstance).GetValue(girderSite);
            fasteners.SetValue(0.1f, 0);
            object fastenerAfter = capture.Invoke(null, new[] { girderComponent });
            Assert.That((bool)compare.Invoke(null, new[] { girderComponent, wrench, timerBefore, fastenerAfter }), Is.True,
                "Stored fastener anchor growth counts as real progress.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(crossBeam);
            UnityEngine.Object.DestroyImmediate(girder);
        }
    }

}
