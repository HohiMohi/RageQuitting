using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class ToolSwingPresentationPlayModeTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private GameObject player;
    private GameObject armsObject;
    private ScriptableObject profile;
    private ScriptableObject item;
    private Component controller;
    private Component arms;
    private bool outcomeVisibleDuringCallback;
    private readonly List<double> impactTimes = new();
    private readonly List<string> phaseTrace = new();
    private GameObject impactTarget;
    private GameObject staleTarget;
    private GameObject framingCameraObject;
    private ScriptableObject authoredProfile;
    private ScriptableObject cadenceProfileClone;
    private Type profileType;
    private Type controllerType;

    [SetUp]
    public void SetUp()
    {
        profileType = Type.GetType("EquippableActionProfileSO, Assembly-CSharp");
        controllerType = Type.GetType("PlayerActionController, Assembly-CSharp");
        Type inputType = Type.GetType("PlayerInputNew, Assembly-CSharp");
        Type inventoryType = Type.GetType("PlayerInventory, Assembly-CSharp");
        Type interactionType = Type.GetType("PlayerInteractionNew, Assembly-CSharp");
        Type armsType = Type.GetType("PlayerFirstPersonArms, Assembly-CSharp");
        Assert.That(profileType, Is.Not.Null);
        Assert.That(controllerType, Is.Not.Null);

        profile = ScriptableObject.CreateInstance(profileType);
        item = ScriptableObject.CreateInstance(Type.GetType("EquippableItemSO, Assembly-CSharp"));
        profileType.GetField("useProfiledSwingPresentation").SetValue(profile, true);
        profileType.GetField("toolWindUpPositionOffset").SetValue(profile, new Vector3(-0.1f, 0.05f, -0.02f));
        profileType.GetField("toolImpactPositionOffset").SetValue(profile, new Vector3(0.25f, -0.08f, 0.14f));
        profileType.GetField("toolWindUpEulerOffset").SetValue(profile, new Vector3(-20f, 8f, 15f));
        profileType.GetField("toolImpactEulerOffset").SetValue(profile, new Vector3(45f, -12f, -30f));
        profileType.GetField("rightArmWindUpEulerOffset").SetValue(profile, new Vector3(-25f, 8f, 17f));
        profileType.GetField("rightArmImpactEulerOffset").SetValue(profile, new Vector3(50f, -12f, -32f));
        item.GetType().GetField("actionProfile").SetValue(item, profile);

        player = new GameObject("Tool swing presentation fixture");
        player.AddComponent(inputType);
        player.AddComponent(inventoryType);
        player.AddComponent(interactionType);
        controller = player.AddComponent(controllerType);
        Transform actionHolder = new GameObject("ActionTransformHolder").transform;
        actionHolder.SetParent(player.transform, false);
        actionHolder.localPosition = new Vector3(0f, 0.5f, 0.5f);
        SetField(controller, "actionTransformHolder", actionHolder);
        armsObject = new GameObject("Tool swing arms fixture");
        arms = armsObject.AddComponent(armsType);
        armsType.GetField("playerActionController", Instance).SetValue(arms, controller);
        SetField(controller, "actionItem", item);
        SetField(controller, "currentActionPhase", Enum.Parse(Type.GetType("EquippableActionPhase, Assembly-CSharp"), "WindUp"));
        SetField(controller, "currentActionPhaseDuration", 1f);
        SetField(controller, "currentActionPhaseTimer", 0f);

        impactTarget = CreateCombatTarget("Current aim target", new Vector3(0f, 0f, 1f));
        staleTarget = CreateCombatTarget("Stale wind-up target", new Vector3(0.1f, 0f, 1f));
    }

    [TearDown]
    public void TearDown()
    {
        DestroyTransientArmMaterials();
        if (framingCameraObject != null) UnityEngine.Object.DestroyImmediate(framingCameraObject);
        if (armsObject != null) UnityEngine.Object.DestroyImmediate(armsObject);
        if (player != null) UnityEngine.Object.DestroyImmediate(player);
        if (impactTarget != null) UnityEngine.Object.DestroyImmediate(impactTarget);
        if (staleTarget != null) UnityEngine.Object.DestroyImmediate(staleTarget);
        if (item != null) UnityEngine.Object.DestroyImmediate(item);
        if (profile != null) UnityEngine.Object.DestroyImmediate(profile);
        if (cadenceProfileClone != null) UnityEngine.Object.DestroyImmediate(cadenceProfileClone);
    }

#if UNITY_EDITOR
    [TestCase("Assets/ScriptableObjectAssets/New/ToolActionProfiles/AxeActionProfile.asset", "Axe", 0.08f)]
    [TestCase("Assets/ScriptableObjectAssets/New/ToolActionProfiles/IndustrialHammerActionProfile.asset", "IndustrialHammer", 0.08f)]
    [TestCase("Assets/ScriptableObjectAssets/New/ToolActionProfiles/PickaxeActionProfile.asset", "Pickaxe", 0.08f)]
    [TestCase("Assets/ScriptableObjectAssets/New/ToolActionProfiles/ShovelActionProfile.asset", "Shovel", 0.03f)]
    [TestCase("Assets/ScriptableObjectAssets/New/ToolActionProfiles/CrowbarActionProfile.asset", "Crowbar", 0.06f)]
    [TestCase("Assets/ScriptableObjectAssets/New/ToolActionProfiles/WrenchActionProfile.asset", "Wrench", 0.045f)]
    public void AuthoredToolHeadStaysFramedAndHitMissBranchesSeparateAtNarrowFov(
        string profilePath, string itemTypeName, float minimumVisibleSeparation)
    {
        authoredProfile = (ScriptableObject)LoadEditorAsset(profilePath, profileType);
        Assert.That(authoredProfile, Is.Not.Null, $"Could not load authored profile {profilePath}.");
        item.GetType().GetField("actionProfile").SetValue(item, authoredProfile);
        item.GetType().GetField("itemType").SetValue(item,
            Enum.Parse(Type.GetType("EquippableItemType, Assembly-CSharp"), itemTypeName));
        SetField(controller, "actionItem", item);

        GameObject playerPrefab = (GameObject)LoadEditorAsset("Assets/Prefabs/PlayerNew.prefab", typeof(GameObject));
        Component authoredArms = playerPrefab.GetComponent(arms.GetType());
        Assert.That(authoredArms, Is.Not.Null);

        string[] rigFields =
        {
            "rootLocalPosition", "rootLocalEulerAngles", "armSpacing", "toolVisualMaterials",
            "toolLocalPosition", "toolLocalEulerAngles", "toolLocalScale",
            "toolSwingPositionOffset", "toolSwingEulerOffset", "firstPersonRenderLayer", "poseLerpSpeed"
        };
        foreach (string fieldName in rigFields)
            SetField(arms, fieldName, authoredArms.GetType().GetField(fieldName, Instance).GetValue(authoredArms));

        framingCameraObject = new GameObject("Tool swing viewport fixture camera");
        framingCameraObject.transform.position = new Vector3(0f, 1.1f, 0f);
        Camera camera = framingCameraObject.AddComponent<Camera>();
        camera.fieldOfView = 42f;
        camera.aspect = 16f / 9f;
        SetField(arms, "playerInventory", player.GetComponent(Type.GetType("PlayerInventory, Assembly-CSharp")));
        SetField(arms, "cameraRoot", framingCameraObject.transform);
        arms.GetType().GetMethod("CreateArms", Instance).Invoke(arms, null);

        Transform toolAnchor = (Transform)arms.GetType().GetField("rightToolAnchor", Instance).GetValue(arms);
        object materials = arms.GetType().GetField("toolVisualMaterials", Instance).GetValue(arms);
        Type builderType = Type.GetType("EquippableToolVisualBuilder, Assembly-CSharp");
        MethodInfo buildVisual = builderType.GetMethod("BuildVisual", BindingFlags.Public | BindingFlags.Static);
        object itemType = Enum.Parse(Type.GetType("EquippableItemType, Assembly-CSharp"), itemTypeName);
        GameObject toolVisual = (GameObject)buildVisual.Invoke(null, new[] { itemType, toolAnchor, materials });
        Assert.That(toolVisual, Is.Not.Null, $"Could not build the production {itemTypeName} tool visual.");
        SetField(arms, "rightToolVisual", toolVisual);

        ViewportSample hitFreeze = SampleToolHead(camera, toolVisual, itemTypeName, "ImpactFreeze", 0.5f, true);
        ViewportSample missFreeze = SampleToolHead(camera, toolVisual, itemTypeName, "ImpactFreeze", 0.5f, false);
        AssertToolHeadVisible(hitFreeze, itemTypeName, "hit ImpactFreeze");
        AssertToolHeadVisible(missFreeze, itemTypeName, "miss ImpactFreeze");
        AssertVisibleBranchSeparation(hitFreeze, missFreeze, itemTypeName, "ImpactFreeze", camera.aspect, minimumVisibleSeparation);

        ViewportSample hitRecovery = SampleToolHead(camera, toolVisual, itemTypeName, "Recovery", 0.1f, true);
        ViewportSample missRecovery = SampleToolHead(camera, toolVisual, itemTypeName, "Recovery", 0.1f, false);
        AssertToolHeadVisible(hitRecovery, itemTypeName, "hit early Recovery");
        AssertToolHeadVisible(missRecovery, itemTypeName, "miss early Recovery");
        AssertVisibleBranchSeparation(hitRecovery, missRecovery, itemTypeName, "early Recovery", camera.aspect, minimumVisibleSeparation);
    }

    [TestCase("Pickaxe", 0.300f, 0.140f, 0.060f, 0.380f, 0.10f, 0.16f)]
    [TestCase("Shovel", 0.245f, 0.125f, 0.045f, 0.325f, 0.10f, 0.16f)]
    [TestCase("Crowbar", 0.370f, 0.135f, 0.070f, 0.455f, 0.10f, 0.16f)]
    [TestCase("Wrench", 0.100f, 0.060f, 0.020f, 0.180f, 0.12f, 0.20f)]
    public void StageTwoProfileAssetsUseApprovedTimingAndSwingCurves(
        string toolName, float windUp, float strike, float impactFreeze, float recovery, float hitFraction, float missFraction)
    {
        ScriptableObject authored = (ScriptableObject)LoadEditorAsset(
            $"Assets/ScriptableObjectAssets/New/ToolActionProfiles/{toolName}ActionProfile.asset", profileType);
        Assert.That(authored, Is.Not.Null);
        ScriptableObject authoredItem = (ScriptableObject)LoadEditorAsset(
            $"Assets/ScriptableObjectAssets/New/{toolName}.asset", item.GetType());
        Assert.That(authoredItem.GetType().GetField("actionProfile").GetValue(authoredItem), Is.SameAs(authored),
            $"{toolName} must use its authored ActionProfile asset.");
        Assert.That((bool)profileType.GetField("useProfiledSwingPresentation").GetValue(authored), Is.True, toolName);
        Assert.That((float)profileType.GetField("windUpDuration").GetValue(authored), Is.EqualTo(windUp).Within(0.00001f), toolName);
        Assert.That((float)profileType.GetField("strikeDuration").GetValue(authored), Is.EqualTo(strike).Within(0.00001f), toolName);
        Assert.That((float)profileType.GetField("impactFreezeDuration").GetValue(authored), Is.EqualTo(impactFreeze).Within(0.00001f), toolName);
        Assert.That((float)profileType.GetField("recoveryDuration").GetValue(authored), Is.EqualTo(recovery).Within(0.00001f), toolName);
        Assert.That((float)profileType.GetField("hitReboundFraction").GetValue(authored), Is.EqualTo(hitFraction).Within(0.00001f), toolName);
        Assert.That((float)profileType.GetField("missFollowThroughFraction").GetValue(authored), Is.EqualTo(missFraction).Within(0.00001f), toolName);
        AssertCurveEndpoints(authored, "windUpEaseOut");
        AssertCurveEndpoints(authored, "strikeAcceleration");
        AssertCurveEndpoints(authored, "recoveryEaseOut");
        AssertCurveMidpoint(authored, "windUpEaseOut", 0.75f);
        AssertCurveMidpoint(authored, "strikeAcceleration", 0.25f);
        AssertCurveMidpoint(authored, "recoveryEaseOut", 0.75f);
        if (toolName == "Crowbar")
            Assert.That((float)profileType.GetField("crowbarExtractionDuration").GetValue(authored), Is.EqualTo(10f).Within(0.0001f));
    }

    [UnityTest]
    public IEnumerator PickaxeProfiledActionPreservesRepeatCadence() => RepeatableStageTwoProfileCadence("Pickaxe", 47);

    [UnityTest]
    public IEnumerator ShovelProfiledActionPreservesRepeatCadence() => RepeatableStageTwoProfileCadence("Shovel", 41);

    [UnityTest]
    public IEnumerator CrowbarProfiledActionPreservesRepeatCadence() => RepeatableStageTwoProfileCadence("Crowbar", 54);

    private IEnumerator RepeatableStageTwoProfileCadence(string toolName, int expectedSpacingTicks)
    {
        ScriptableObject authored = (ScriptableObject)LoadEditorAsset(
            $"Assets/ScriptableObjectAssets/New/ToolActionProfiles/{toolName}ActionProfile.asset", profileType);
        ScriptableObject actionProfile = authored;
        bool comparePickaxeCadences = toolName == "Pickaxe";
        if (comparePickaxeCadences)
        {
            cadenceProfileClone = UnityEngine.Object.Instantiate(authored);
            actionProfile = cadenceProfileClone;
            SetProfileDurations(actionProfile, 0.280f, 0.180f, 0.060f, 0.360f);
        }
        item.GetType().GetField("actionProfile").SetValue(item, actionProfile);
        item.GetType().GetField("itemType").SetValue(item,
            Enum.Parse(Type.GetType("EquippableItemType, Assembly-CSharp"), toolName));
        item.GetType().GetField("actionRepeatability").SetValue(item, true);
        item.GetType().GetField("inventorySlotsRequired").SetValue(item, 1);
        item.GetType().GetField("damage").SetValue(item, 10f);
        item.GetType().GetField("actionRange").SetValue(item, 1.2f);

        Component interaction = player.GetComponent(Type.GetType("PlayerInteractionNew, Assembly-CSharp"));
        Component inventory = player.GetComponent(Type.GetType("PlayerInventory, Assembly-CSharp"));
        controllerType.GetMethod("SetActionParameters").Invoke(controller, new[] { item });
        Assert.That(inventory.GetType().GetMethod("AddItem").Invoke(inventory, new[] { item }), Is.EqualTo(true));
        ((Behaviour)interaction).enabled = false;
        interaction.GetType().GetField("_currentTarget", Instance)
            .SetValue(interaction, impactTarget.GetComponent(Type.GetType("PlayerHealth, Assembly-CSharp")));
        Physics.SyncTransforms();
        SetField(controller, "actionRange", 1.2f);
        SetField(controller, "actionDamage", 10f);
        SetField(controller, "performAction", true);

        impactTimes.Clear();
        phaseTrace.Clear();
        EventInfo impactEvent = controllerType.GetEvent("OnToolActionImpact");
        MethodInfo captureCycle = GetType().GetMethod(nameof(CaptureImpactCycle), Instance)
            .MakeGenericMethod(impactEvent.EventHandlerType.GetGenericArguments()[0]);
        Delegate typedCycleCallback = Delegate.CreateDelegate(impactEvent.EventHandlerType, this, captureCycle);
        impactEvent.AddEventHandler(controller, typedCycleCallback);
        float initialHealth = GetHealth(impactTarget);
        try
        {
            controllerType.GetMethod("TryPerformAction").Invoke(controller, null);
            Assert.That((bool)controllerType.GetProperty("IsActionInProgress").GetValue(controller), Is.True,
                $"The {toolName} fixture should start its first profiled action.");
            float deadline = Time.realtimeSinceStartup + 3f;
            while (impactTimes.Count < 2 && Time.realtimeSinceStartup < deadline)
            {
                yield return new WaitForFixedUpdate();
                RecordPhaseTrace();
            }

            Assert.That(impactTimes, Has.Count.EqualTo(2), $"Holding the repeatable {toolName} action should produce two impacts.");
            int measuredSpacingTicks = Mathf.RoundToInt((float)((impactTimes[1] - impactTimes[0]) / Time.fixedDeltaTime));
            string oldPhaseTrace = string.Join(",", phaseTrace);
            if (comparePickaxeCadences)
            {
                SetField(controller, "performAction", false);
                float stopDeadline = Time.realtimeSinceStartup + 3f;
                while ((bool)controllerType.GetProperty("IsActionInProgress").GetValue(controller)
                    && Time.realtimeSinceStartup < stopDeadline)
                    yield return new WaitForFixedUpdate();
                Assert.That((bool)controllerType.GetProperty("IsActionInProgress").GetValue(controller), Is.False,
                    "Pickaxe must finish its current cycle after held input is released.");

                impactTimes.Clear();
                phaseTrace.Clear();
                item.GetType().GetField("actionProfile").SetValue(item, authored);
                SetField(controller, "performAction", true);
                controllerType.GetMethod("TryPerformAction").Invoke(controller, null);
                deadline = Time.realtimeSinceStartup + 3f;
                while (impactTimes.Count < 2 && Time.realtimeSinceStartup < deadline)
                {
                    yield return new WaitForFixedUpdate();
                    RecordPhaseTrace();
                }
                Assert.That(impactTimes, Has.Count.EqualTo(2), "Retuned Pickaxe action should produce two impacts.");
                int retunedSpacingTicks = Mathf.RoundToInt((float)((impactTimes[1] - impactTimes[0]) / Time.fixedDeltaTime));
                Assert.That(retunedSpacingTicks, Is.EqualTo(measuredSpacingTicks),
                    $"Retuning Pickaxe phase allocation must preserve actual fixed-tick impact spacing. old={measuredSpacingTicks} [{oldPhaseTrace}], retuned={retunedSpacingTicks} [{string.Join(",", phaseTrace)}].");
            }
            else
            {
                Assert.That(measuredSpacingTicks, Is.EqualTo(expectedSpacingTicks),
                    $"{toolName} impacts should preserve the authored phase cadence plus its existing start tick.");
            }
        }
        finally
        {
            impactEvent.RemoveEventHandler(controller, typedCycleCallback);
        }

        Assert.That(GetHealth(impactTarget), Is.EqualTo(initialHealth - (comparePickaxeCadences ? 40f : 20f)).Within(0.001f));
    }

    private static void SetProfileDurations(ScriptableObject targetProfile, float windUp, float strike, float impactFreeze, float recovery)
    {
        Type type = targetProfile.GetType();
        type.GetField("windUpDuration").SetValue(targetProfile, windUp);
        type.GetField("strikeDuration").SetValue(targetProfile, strike);
        type.GetField("impactFreezeDuration").SetValue(targetProfile, impactFreeze);
        type.GetField("recoveryDuration").SetValue(targetProfile, recovery);
    }

    private void RecordPhaseTrace()
    {
        object phase = controllerType.GetField("currentActionPhase", Instance).GetValue(controller);
        float timer = (float)controllerType.GetField("currentActionPhaseTimer", Instance).GetValue(controller);
        string entry = $"{Time.fixedTimeAsDouble:F2}:{phase}:{timer:F3}";
        if (phaseTrace.Count == 0 || !phaseTrace[phaseTrace.Count - 1].Contains($":{phase}:"))
            phaseTrace.Add(entry);
    }
#endif

    [Test]
    public void NormalizedCurvesClampAndEmptyCurveFallsBackToLinear()
    {
        MethodInfo evaluate = profileType.GetMethod("EvaluateNormalizedCurve", BindingFlags.Public | BindingFlags.Static);
        Assert.That((float)evaluate.Invoke(null, new object[] { new AnimationCurve(), 0.4f }), Is.EqualTo(0.4f).Within(0.0001f));
        var quadratic = new AnimationCurve(new Keyframe(0f, 0f, 0f, 0f), new Keyframe(1f, 1f, 2f, 2f));
        Assert.That((float)evaluate.Invoke(null, new object[] { quadratic, 0.5f }), Is.EqualTo(0.25f).Within(0.001f));
        Assert.That((float)evaluate.Invoke(null, new object[] { quadratic, 2f }), Is.EqualTo(1f).Within(0.0001f));
    }

    [Test]
    public void AuthoredWindUpStrikeAndImpactBoundariesPreservePose()
    {
        SetField(controller, "currentActionPhaseTimer", 0f);
        Vector3 windUpEnd = GetPose();
        SetPhase("Strike", 0f, 10000f);
        Vector3 strikeStart = GetPose();
        Assert.That(Vector3.Distance(strikeStart, windUpEnd), Is.LessThan(0.0002f));

        SetPhase("Strike", 1f, 1f);
        Vector3 impactEnd = GetPose();
        SetPhase("ImpactFreeze", 0f, 1f);
        Vector3 impactStart = GetPose();
        Assert.That(Vector3.Distance(impactStart, impactEnd), Is.LessThan(0.0002f));
    }

    [Test]
    public void ImpactOutcomeSelectsReboundOrFollowThroughAndCancellationResetsIt()
    {
        SetPhase("ImpactFreeze", 0.5f, 1f);
        SetField(controller, "currentActionHit", true);
        Vector3 hitPose = GetPose();
        SetField(controller, "currentActionHit", false);
        Vector3 missPose = GetPose();
        Assert.That(Vector3.Distance(hitPose, missPose), Is.GreaterThan(0.001f));

        controllerType.GetMethod("CancelCurrentAction").Invoke(controller, null);
        PropertyInfo hitProperty = controllerType.GetProperty("CurrentActionHit");
        Assert.That(hitProperty.GetValue(controller), Is.Null);
        MethodInfo start = controllerType.GetMethod("StartProfiledAction", Instance);
        start.Invoke(controller, new[] { item });
        Assert.That(hitProperty.GetValue(controller), Is.Null, "A subsequent swing starts without a stale hit result.");
    }

    [Test]
    public void DisabledProfileKeepsLegacyLinearStrikeProgress()
    {
        profileType.GetField("useProfiledSwingPresentation").SetValue(profile, false);
        SetPhase("Strike", 0.5f, 1f);
        Vector3 expected = Vector3.Lerp(
            (Vector3)profileType.GetField("toolWindUpPositionOffset").GetValue(profile),
            (Vector3)profileType.GetField("toolImpactPositionOffset").GetValue(profile), 0.5f);
        Assert.That(Vector3.Distance(GetPose(), expected), Is.LessThan(0.0001f));
    }

    [Test]
    public void StrikeUsesTheTargetCurrentAtImpactAndPublishesOutcomeBeforeImpactEvent()
    {
        Type interactionType = Type.GetType("PlayerInteractionNew, Assembly-CSharp");
        Component interaction = player.GetComponent(interactionType);
        interactionType.GetField("_currentTarget", Instance).SetValue(interaction, staleTarget.GetComponent(Type.GetType("PlayerHealth, Assembly-CSharp")));

        SetField(controller, "actionRange", 1.2f);
        SetField(controller, "actionDamage", 10f);
        Type itemType = item.GetType();
        itemType.GetField("damage").SetValue(item, 10f);
        itemType.GetField("actionRange").SetValue(item, 1.2f);
        controllerType.GetMethod("StartProfiledAction", Instance).Invoke(controller, new[] { item });
        interactionType.GetField("_currentTarget", Instance).SetValue(interaction, impactTarget.GetComponent(Type.GetType("PlayerHealth, Assembly-CSharp")));
        SetPhase("Strike", 1f, 1f);
        float targetHealthBefore = GetHealth(impactTarget);
        float staleHealthBefore = GetHealth(staleTarget);
        EventInfo impactEvent = controllerType.GetEvent("OnToolActionImpact");
        outcomeVisibleDuringCallback = false;
        MethodInfo capture = GetType().GetMethod(nameof(CaptureImpactOutcome), Instance)
            .MakeGenericMethod(impactEvent.EventHandlerType.GetGenericArguments()[0]);
        Delegate typedCallback = Delegate.CreateDelegate(impactEvent.EventHandlerType, this, capture);
        impactEvent.AddEventHandler(controller, typedCallback);
        try
        {
            controllerType.GetMethod("ResolveProfiledImpact", Instance).Invoke(controller, null);
        }
        finally
        {
            impactEvent.RemoveEventHandler(controller, typedCallback);
        }

        float targetHealthAfter = GetHealth(impactTarget);
        float staleHealthAfter = GetHealth(staleTarget);
        Assert.That(targetHealthAfter, Is.EqualTo(targetHealthBefore - 10f).Within(0.001f));
        Assert.That(staleHealthAfter, Is.EqualTo(staleHealthBefore));
        Assert.That(outcomeVisibleDuringCallback, Is.True);
    }

    [UnityTest]
    public IEnumerator HeldRepeatableProfiledActionResolvesMultipleImpactCycles()
    {
        Component interaction = player.GetComponent(Type.GetType("PlayerInteractionNew, Assembly-CSharp"));
        interaction.GetType().GetField("_currentTarget", Instance)
            .SetValue(interaction, impactTarget.GetComponent(Type.GetType("PlayerHealth, Assembly-CSharp")));
        profileType.GetField("windUpDuration").SetValue(profile, 0.175f);
        profileType.GetField("strikeDuration").SetValue(profile, 0.09f);
        profileType.GetField("impactFreezeDuration").SetValue(profile, 0.035f);
        profileType.GetField("recoveryDuration").SetValue(profile, 0.27f);
        item.GetType().GetField("damage").SetValue(item, 10f);
        item.GetType().GetField("actionRange").SetValue(item, 1.2f);
        item.GetType().GetField("actionRepeatability").SetValue(item, true);
        item.GetType().GetField("inventorySlotsRequired").SetValue(item, 1);
        controllerType.GetMethod("SetActionParameters").Invoke(controller, new[] { item });
        Component inventory = player.GetComponent(Type.GetType("PlayerInventory, Assembly-CSharp"));
        Assert.That(inventory.GetType().GetMethod("AddItem").Invoke(inventory, new[] { item }), Is.EqualTo(true));
        ((Behaviour)interaction).enabled = false;
        interaction.GetType().GetField("_currentTarget", Instance)
            .SetValue(interaction, impactTarget.GetComponent(Type.GetType("PlayerHealth, Assembly-CSharp")));
        Physics.SyncTransforms();
        SetField(controller, "actionRange", 1.2f);
        SetField(controller, "actionDamage", 10f);
        SetField(controller, "performAction", true);
        impactTimes.Clear();
        EventInfo impactEvent = controllerType.GetEvent("OnToolActionImpact");
        MethodInfo captureCycle = GetType().GetMethod(nameof(CaptureImpactCycle), Instance)
            .MakeGenericMethod(impactEvent.EventHandlerType.GetGenericArguments()[0]);
        Delegate typedCycleCallback = Delegate.CreateDelegate(impactEvent.EventHandlerType, this, captureCycle);
        impactEvent.AddEventHandler(controller, typedCycleCallback);
        float initialHealth = GetHealth(impactTarget);
        controllerType.GetMethod("TryPerformAction").Invoke(controller, null);
        Assert.That((bool)controllerType.GetProperty("IsActionInProgress").GetValue(controller), Is.True,
            "The repeat fixture should begin its first action cycle.");
        float deadline = Time.realtimeSinceStartup + 2f;
        try
        {
            while (impactTimes.Count < 2 && Time.realtimeSinceStartup < deadline)
                yield return new WaitForFixedUpdate();
        }
        finally
        {
            impactEvent.RemoveEventHandler(controller, typedCycleCallback);
        }

        Assert.That(impactTimes, Has.Count.EqualTo(2), "Holding action input should complete two profiled impacts.");
        Assert.That(GetHealth(impactTarget), Is.EqualTo(initialHealth - 20f).Within(0.001f));
        int impactSpacingTicks = Mathf.RoundToInt((float)((impactTimes[1] - impactTimes[0]) / Time.fixedDeltaTime));
        Assert.That(impactSpacingTicks, Is.EqualTo(31), "Axe impacts follow the authored 30-tick cycle plus the start tick.");
    }

#if UNITY_EDITOR
    [UnityTest]
    public IEnumerator WrenchProfiledActionResolvesOncePerSeparateClickWhileHeld()
    {
        ScriptableObject wrench = (ScriptableObject)LoadEditorAsset("Assets/ScriptableObjectAssets/New/Wrench.asset", item.GetType());
        Assert.That(wrench, Is.Not.Null);
        Assert.That((bool)wrench.GetType().GetField("actionRepeatability").GetValue(wrench), Is.False);
        Component interaction = player.GetComponent(Type.GetType("PlayerInteractionNew, Assembly-CSharp"));
        Component inventory = player.GetComponent(Type.GetType("PlayerInventory, Assembly-CSharp"));
        Assert.That(inventory.GetType().GetMethod("AddItem").Invoke(inventory, new[] { wrench }), Is.EqualTo(true));
        controllerType.GetMethod("SetActionParameters").Invoke(controller, new[] { wrench });
        SetField(controller, "actionRange", (float)wrench.GetType().GetField("actionRange").GetValue(wrench));
        SetField(controller, "actionDamage", (float)wrench.GetType().GetField("damage").GetValue(wrench));
        ((Behaviour)interaction).enabled = false;
        interaction.GetType().GetField("_currentTarget", Instance)
            .SetValue(interaction, impactTarget.GetComponent(Type.GetType("PlayerHealth, Assembly-CSharp")));
        Physics.SyncTransforms();

        impactTimes.Clear();
        EventInfo impactEvent = controllerType.GetEvent("OnToolActionImpact");
        MethodInfo captureCycle = GetType().GetMethod(nameof(CaptureImpactCycle), Instance)
            .MakeGenericMethod(impactEvent.EventHandlerType.GetGenericArguments()[0]);
        Delegate typedCycleCallback = Delegate.CreateDelegate(impactEvent.EventHandlerType, this, captureCycle);
        impactEvent.AddEventHandler(controller, typedCycleCallback);
        Component input = player.GetComponent(Type.GetType("PlayerInputNew, Assembly-CSharp"));
        EventHandler press = (EventHandler)input.GetType().GetField("OnAction").GetValue(input);
        EventHandler release = (EventHandler)input.GetType().GetField("OnActionCanceled").GetValue(input);
        float initialHealth = GetHealth(impactTarget);
        try
        {
            press.Invoke(input, EventArgs.Empty);
            controllerType.GetMethod("TryPerformAction").Invoke(controller, null);
            Assert.That((bool)controllerType.GetProperty("IsActionInProgress").GetValue(controller), Is.True,
                "A Wrench click should start the profiled action.");
            float deadline = Time.realtimeSinceStartup + 2f;
            while ((bool)controllerType.GetProperty("IsActionInProgress").GetValue(controller) && Time.realtimeSinceStartup < deadline)
                yield return new WaitForFixedUpdate();
            Assert.That((bool)controllerType.GetProperty("IsActionInProgress").GetValue(controller), Is.False,
                "The separate-click Wrench action should finish within its authored duration.");
            yield return new WaitForSecondsRealtime(0.55f);
            Assert.That(impactTimes, Has.Count.EqualTo(1), "Holding after the first Wrench press must not repeat.");

            release.Invoke(input, EventArgs.Empty);
            yield return new WaitForFixedUpdate();
            press.Invoke(input, EventArgs.Empty);
            controllerType.GetMethod("TryPerformAction").Invoke(controller, null);
            Assert.That((bool)controllerType.GetProperty("IsActionInProgress").GetValue(controller), Is.True,
                "A second Wrench press after release should start a fresh action.");
            deadline = Time.realtimeSinceStartup + 2f;
            while ((bool)controllerType.GetProperty("IsActionInProgress").GetValue(controller) && Time.realtimeSinceStartup < deadline)
                yield return new WaitForFixedUpdate();
            Assert.That((bool)controllerType.GetProperty("IsActionInProgress").GetValue(controller), Is.False,
                "The second separate-click Wrench action should complete.");
            yield return new WaitForSecondsRealtime(0.55f);
        }
        finally
        {
            impactEvent.RemoveEventHandler(controller, typedCycleCallback);
        }

        Assert.That(impactTimes, Has.Count.EqualTo(2), "Only a second press after release should produce a second Wrench impact.");
        float damage = (float)wrench.GetType().GetField("damage").GetValue(wrench);
        Assert.That(GetHealth(impactTarget), Is.EqualTo(initialHealth - 2f * damage).Within(0.001f));
    }
#endif

    private Vector3 GetPose()
    {
        MethodInfo method = arms.GetType().GetMethod("GetProfiledActionPose", Instance);
        object[] args = { null, null, null, 0f, false };
        method.Invoke(arms, args);
        return (Vector3)args[0];
    }

    private ViewportSample SampleToolHead(Camera camera, GameObject toolVisual, string itemTypeName,
        string phase, float normalizedProgress, bool hit)
    {
        SetField(controller, "currentActionHit", hit);
        SetPhase(phase, normalizedProgress, 100000f);
        arms.GetType().GetMethod("UpdatePose", Instance).Invoke(arms, new object[] { 0.016f });

        Vector3[] headPoints = GetStrikeHeadPoints(toolVisual, itemTypeName);
        Assert.That(headPoints.Length, Is.GreaterThan(0), $"No authored strike-head points found for {itemTypeName}.");
        Vector2 center = Vector2.zero;
        int visiblePoints = 0;
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;
        foreach (Vector3 point in headPoints)
        {
            Vector3 viewport = camera.WorldToViewportPoint(point);
            center += new Vector2(viewport.x, viewport.y);
            minY = Mathf.Min(minY, viewport.y);
            maxY = Mathf.Max(maxY, viewport.y);
            if (viewport.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f)
                visiblePoints++;
        }

        return new ViewportSample(center / headPoints.Length, (float)visiblePoints / headPoints.Length, minY, maxY);
    }

    private static Vector3[] GetStrikeHeadPoints(GameObject toolVisual, string itemTypeName)
    {
        if (itemTypeName == "IndustrialHammer")
            return GetBoundsCornerPoints(toolVisual, "HammerHead");

        if (itemTypeName == "Shovel")
            return GetBoundsCornerPoints(toolVisual, "Blade");

        if (itemTypeName == "Crowbar")
            return GetBoundsCornerPoints(toolVisual, "StrikingEnd", "HookForkLeft", "HookForkRight");

        if (itemTypeName == "Wrench")
            return GetBoundsCornerPoints(toolVisual, "JawBase", "JawLeft", "JawRight");

        if (itemTypeName == "Pickaxe" && toolVisual.transform.Find("HeadCenter") != null)
            return GetBoundsCornerPoints(toolVisual, "HeadCenter", "LeftPick", "RightPick");

        MeshFilter axeMesh = toolVisual.GetComponentInChildren<MeshFilter>(true);
        Assert.That(axeMesh, Is.Not.Null, $"The production {itemTypeName} visual must contain its imported tool mesh.");
        if (itemTypeName == "Pickaxe")
        {
            Transform modelRoot = toolVisual.transform.GetChild(0);
            Bounds bounds = axeMesh.sharedMesh.bounds;
            Vector3[] boundCorners = GetBoundsCorners(bounds);
            return boundCorners
                .Select(corner => new { world = axeMesh.transform.TransformPoint(corner), root = modelRoot.InverseTransformPoint(axeMesh.transform.TransformPoint(corner)) })
                .Where(point => point.root.z > 0.5f)
                .Select(point => point.world)
                .ToArray();
        }

        return axeMesh.sharedMesh.vertices
            .Where(vertex => vertex.z > 0.33f && vertex.x > 0.1f)
            .Select(vertex => axeMesh.transform.TransformPoint(vertex))
            .ToArray();
    }

    private static Vector3[] GetBoundsCornerPoints(GameObject toolVisual, params string[] partNames)
    {
        var points = new List<Vector3>(partNames.Length * 8);
        foreach (string partName in partNames)
        {
            Transform part = toolVisual.transform.Find(partName);
            Assert.That(part, Is.Not.Null, $"The production tool visual must contain {partName}.");
            MeshFilter filter = part.GetComponent<MeshFilter>();
            Assert.That(filter, Is.Not.Null, $"The production tool part {partName} must contain a mesh.");
            Bounds bounds = filter.sharedMesh.bounds;
            Vector3 center = bounds.center;
            Vector3 extents = bounds.extents;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
                points.Add(filter.transform.TransformPoint(center + Vector3.Scale(extents, new Vector3(x, y, z))));
        }
        return points.ToArray();
    }

    private static Vector3[] GetBoundsCorners(Bounds bounds)
    {
        Vector3[] corners = new Vector3[8];
        Vector3 center = bounds.center;
        Vector3 extents = bounds.extents;
        int index = 0;
        for (int x = -1; x <= 1; x += 2)
        for (int y = -1; y <= 1; y += 2)
        for (int z = -1; z <= 1; z += 2)
            corners[index++] = center + Vector3.Scale(extents, new Vector3(x, y, z));
        return corners;
    }

    private static void AssertToolHeadVisible(ViewportSample sample, string itemTypeName, string phase)
    {
        Assert.That(sample.center.x, Is.InRange(0f, 1f), $"{itemTypeName} {phase} head center is horizontally outside the FPP viewport.");
        Assert.That(sample.center.y, Is.InRange(0f, 1f), $"{itemTypeName} {phase} head center is vertically outside the FPP viewport.");
        Assert.That(sample.visibleFraction, Is.GreaterThanOrEqualTo(0.75f),
            $"{itemTypeName} {phase} shows only {sample.visibleFraction:P0} of sampled head/blade points; y range {sample.minY:F3}–{sample.maxY:F3}.");
    }

    private static void AssertVisibleBranchSeparation(ViewportSample hit, ViewportSample miss,
        string itemTypeName, string phase, float aspect, float minimumSeparation)
    {
        Vector2 heightNormalizedDelta = Vector2.Scale(miss.center - hit.center, new Vector2(aspect, 1f));
        float separation = heightNormalizedDelta.magnitude;
        Assert.That(separation, Is.GreaterThan(minimumSeparation),
            $"{itemTypeName} hit/miss head-center separation at {phase} was only {separation:P1} of viewport height-equivalent.");
    }

    private static void AssertCurveEndpoints(ScriptableObject authored, string curveField)
    {
        AnimationCurve curve = (AnimationCurve)authored.GetType().GetField(curveField).GetValue(authored);
        Assert.That(curve, Is.Not.Null);
        Assert.That(curve.keys.Length, Is.GreaterThanOrEqualTo(2), curveField);
        Assert.That(curve.keys[0].time, Is.EqualTo(0f).Within(0.0001f), curveField);
        Assert.That(curve.keys[0].value, Is.EqualTo(0f).Within(0.0001f), curveField);
        Assert.That(curve.keys[curve.keys.Length - 1].time, Is.EqualTo(1f).Within(0.0001f), curveField);
        Assert.That(curve.keys[curve.keys.Length - 1].value, Is.EqualTo(1f).Within(0.0001f), curveField);
    }

    private static void AssertCurveMidpoint(ScriptableObject authored, string curveField, float expected)
    {
        AnimationCurve curve = (AnimationCurve)authored.GetType().GetField(curveField).GetValue(authored);
        Assert.That(curve.Evaluate(0.5f), Is.EqualTo(expected).Within(0.001f), curveField);
    }

    private static UnityEngine.Object LoadEditorAsset(string path, Type assetType)
    {
        Type assetDatabase = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("UnityEditor.AssetDatabase", false))
            .FirstOrDefault(type => type != null);
        MethodInfo load = assetDatabase.GetMethod("LoadAssetAtPath", BindingFlags.Public | BindingFlags.Static,
            null, new[] { typeof(string), typeof(Type) }, null);
        return (UnityEngine.Object)load.Invoke(null, new object[] { path, assetType });
    }

    private void DestroyTransientArmMaterials()
    {
        if (arms == null) return;
        foreach (string fieldName in new[] { "skinMaterial", "forearmMaterial" })
        {
            FieldInfo field = arms.GetType().GetField(fieldName, Instance);
            if (field == null) continue;
            UnityEngine.Object material = field.GetValue(arms) as UnityEngine.Object;
            if (material != null) UnityEngine.Object.DestroyImmediate(material);
            field.SetValue(arms, null);
        }
    }

    private readonly struct ViewportSample
    {
        public readonly Vector2 center;
        public readonly float visibleFraction;
        public readonly float minY;
        public readonly float maxY;

        public ViewportSample(Vector2 center, float visibleFraction, float minY, float maxY)
        {
            this.center = center;
            this.visibleFraction = visibleFraction;
            this.minY = minY;
            this.maxY = maxY;
        }
    }

    private void SetPhase(string phase, float normalizedProgress, float duration)
    {
        SetField(controller, "currentActionPhase", Enum.Parse(Type.GetType("EquippableActionPhase, Assembly-CSharp"), phase));
        SetField(controller, "currentActionPhaseDuration", duration);
        SetField(controller, "currentActionPhaseTimer", duration * (1f - normalizedProgress));
    }

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, Instance).SetValue(target, value);
    }

    private static GameObject CreateCombatTarget(string name, Vector3 position)
    {
        var target = new GameObject(name);
        target.transform.position = position;
        target.AddComponent<BoxCollider>();
        target.AddComponent(Type.GetType("PlayerHealth, Assembly-CSharp"));
        return target;
    }

    private void CaptureImpactOutcome<TArgs>(object sender, TArgs args) where TArgs : EventArgs
    {
        outcomeVisibleDuringCallback = (bool)controllerType.GetProperty("CurrentActionHit").GetValue(controller);
    }

    private void CaptureImpactCycle<TArgs>(object sender, TArgs args) where TArgs : EventArgs
    {
        if ((bool?)controllerType.GetProperty("CurrentActionHit").GetValue(controller) == true)
            impactTimes.Add(Time.fixedTimeAsDouble);
    }

    private static float GetHealth(GameObject target)
    {
        Component health = target.GetComponent(Type.GetType("PlayerHealth, Assembly-CSharp"));
        return (float)health.GetType().GetProperty("CurrentHealth").GetValue(health);
    }
}
