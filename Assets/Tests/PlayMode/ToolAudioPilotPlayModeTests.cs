using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

public class ToolAudioPilotPlayModeTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private GameObject owner;
    private Component pilot;
    private AudioMixerGroup toolsGroup;
    private Type pilotType;
    private Type itemType;
    private Type itemEnumType;

    [SetUp]
    public void SetUp()
    {
        pilotType = Type.GetType("ToolActionAudioPilot, Assembly-CSharp");
        itemType = Type.GetType("EquippableItemSO, Assembly-CSharp");
        itemEnumType = Type.GetType("EquippableItemType, Assembly-CSharp");
        Assert.That(pilotType, Is.Not.Null);
        Assert.That(itemType, Is.Not.Null);
        Assert.That(itemEnumType, Is.Not.Null);

        owner = new GameObject("Tool audio pilot test owner");
        pilot = owner.AddComponent(pilotType);
        foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath("Assets/Audio/Tools/ToolsMixer.mixer"))
        {
            if (asset is AudioMixerGroup group && group.name == "Tools")
            {
                toolsGroup = group;
                break;
            }
        }
        Assert.That(toolsGroup, Is.Not.Null);

        var serialized = new SerializedObject(pilot);
        serialized.FindProperty("toolsMixerGroup").objectReferenceValue = toolsGroup;
        SetClips(serialized, "axeWhooshes", "DAEDAL_Whoosh_003_Airy_0.3s_RL_Strike.wav");
        SetClips(serialized, "hammerWhooshes", "DAEDAL_Whoosh_027_Deep_0.3s_Center_Strike.wav");
        SetClips(serialized, "woodContacts", "impact-wood-medium-000-c1b92218.ogg");
        SetClips(serialized, "metalContacts", "impact-metal-heavy-000-fbfc8e4b.ogg");
        serialized.FindProperty("woodWorkAccent").objectReferenceValue = LoadClip("impact-wood-light-000-ebe33593.ogg");
        serialized.FindProperty("nailWorkAccent").objectReferenceValue = LoadClip("impact-metal-light-000-0f9b6e23.ogg");
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    [TearDown]
    public void TearDown()
    {
        if (owner != null) UnityEngine.Object.DestroyImmediate(owner);
        foreach (GameObject contactSource in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            if (contactSource.name == "Tool Contact Audio") UnityEngine.Object.DestroyImmediate(contactSource);
    }

    [Test]
    public void TunedWhooshesAreShortMonoPcmAtTheTargetSampleRate()
    {
        AudioClip axe = LoadClip("DAEDAL_Whoosh_003_Airy_0.3s_RL_Strike.wav");
        AudioClip hammer = LoadClip("DAEDAL_Whoosh_027_Deep_0.3s_Center_Strike.wav");

        Assert.That(axe.channels, Is.EqualTo(1));
        Assert.That(axe.frequency, Is.EqualTo(22050));
        Assert.That(axe.length, Is.EqualTo(0.28f).Within(0.001f));
        Assert.That(hammer.channels, Is.EqualTo(1));
        Assert.That(hammer.frequency, Is.EqualTo(22050));
        Assert.That(hammer.length, Is.EqualTo(0.38f).Within(0.001f));
    }

    [Test]
    public void MissingPilotCuesLeaveTheLegacyPathAvailable()
    {
        var emptyOwner = new GameObject("Unconfigured pilot");
        ScriptableObject axe = CreateItem("Axe");
        try
        {
            Component emptyPilot = emptyOwner.AddComponent(pilotType);
            Assert.That((bool)pilotType.GetMethod("IsConfiguredFor").Invoke(emptyPilot, new object[] { axe }), Is.False);
            Assert.That((bool)pilotType.GetMethod("PlayWhoosh").Invoke(emptyPilot, new object[] { axe }), Is.False);
            Assert.That(InvokeContact(emptyPilot, axe, "Wood", Vector3.zero, false), Is.False);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(axe);
            UnityEngine.Object.DestroyImmediate(emptyOwner);
        }
    }

    [Test]
    public void ProfiledStrikeTransitionStartsOneOwnerWhooshAfterWindUp()
    {
        Type controllerType = Type.GetType("PlayerActionController, Assembly-CSharp");
        Type inputType = Type.GetType("PlayerInputNew, Assembly-CSharp");
        Type inventoryType = Type.GetType("PlayerInventory, Assembly-CSharp");
        Type interactionType = Type.GetType("PlayerInteractionNew, Assembly-CSharp");
        Type phaseType = Type.GetType("EquippableActionPhase, Assembly-CSharp");
        Assert.That(controllerType, Is.Not.Null);
        Assert.That(inputType, Is.Not.Null);
        Assert.That(inventoryType, Is.Not.Null);
        Assert.That(interactionType, Is.Not.Null);

        var actionOwner = new GameObject("Profiled tool audio action fixture");
        ScriptableObject axe = CreateItem("Axe");
        try
        {
            actionOwner.AddComponent(inputType);
            actionOwner.AddComponent(inventoryType);
            actionOwner.AddComponent(interactionType);
            Component actionPilot = actionOwner.AddComponent(pilotType);
            EditorUtility.CopySerialized(pilot, actionPilot);
            Component controller = actionOwner.AddComponent(controllerType);
            var controllerSerialized = new SerializedObject(controller);
            controllerSerialized.FindProperty("_toolActionAudioPilot").objectReferenceValue = actionPilot;
            controllerSerialized.ApplyModifiedPropertiesWithoutUndo();
            controllerType.GetField("actionItem", PrivateInstance).SetValue(controller, axe);
            MethodInfo setPhase = controllerType.GetMethod("SetProfiledActionPhase", PrivateInstance);

            int audioSourcesBefore = actionOwner.GetComponents<AudioSource>().Length;
            setPhase.Invoke(controller, new[] { Enum.Parse(phaseType, "WindUp") });
            Assert.That(actionOwner.GetComponents<AudioSource>().Length, Is.EqualTo(audioSourcesBefore),
                "A profiled action does not start the pilot whoosh during WindUp.");

            setPhase.Invoke(controller, new[] { Enum.Parse(phaseType, "Strike") });
            AudioSource[] sources = actionOwner.GetComponents<AudioSource>();
            Assert.That(sources, Has.Length.EqualTo(audioSourcesBefore + 1));
            AudioSource ownerAudio = Array.Find(sources, source => source.spatialBlend == 0f);
            Assert.That(ownerAudio, Is.Not.Null, "The owner whoosh remains 2D.");
            Assert.That(ownerAudio.outputAudioMixerGroup, Is.SameAs(toolsGroup));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(axe);
            UnityEngine.Object.DestroyImmediate(actionOwner);
        }
    }

    [TestCase("Axe", "Metal")]
    [TestCase("IndustrialHammer", "Wood")]
    public void ContactUsesTheRecognizedMaterialEvenWhenToolDoesNotMatch(string itemName, string surfaceName)
    {
        ScriptableObject item = CreateItem(itemName);
        try
        {
            Assert.That((bool)pilotType.GetMethod("IsConfiguredFor").Invoke(pilot, new object[] { item }), Is.True);
            Vector3 point = new Vector3(3f, 1f, -2f);
            Assert.That(InvokeContact(pilot, item, surfaceName, point, false), Is.True);

            GameObject sourceObject = GameObject.Find("Tool Contact Audio");
            Assert.That(sourceObject, Is.Not.Null);
            Assert.That(sourceObject.transform.parent, Is.Null, "A short contact tail remains at the struck point as the player moves.");
            Assert.That(sourceObject.transform.position, Is.EqualTo(point));
            AudioSource source = sourceObject.GetComponent<AudioSource>();
            Assert.That(source.spatialBlend, Is.EqualTo(1f));
            Assert.That(source.minDistance, Is.EqualTo(1f));
            Assert.That(source.maxDistance, Is.EqualTo(12f));
            Assert.That(source.rolloffMode, Is.EqualTo(AudioRolloffMode.Linear));
            Assert.That(source.outputAudioMixerGroup, Is.SameAs(toolsGroup));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(item);
        }
    }

    [Test]
    public void UnrecognizedPilotSurfaceFallsBackToTheExistingSpawner()
    {
        ScriptableObject hammer = CreateItem("IndustrialHammer");
        try
        {
            Assert.That(InvokeContact(pilot, hammer, "Default", Vector3.zero, false), Is.False);
            Assert.That(GameObject.Find("Tool Contact Audio"), Is.Null);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(hammer);
        }
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void ProfiledHammerImpactUsesNailHitCountDeltaForProgressAccent(bool expirePreparation, bool expectedProgress)
    {
        NailAudioFixture fixture = CreateNailAudioFixture();
        try
        {
            if (expirePreparation)
                fixture.nailType.GetField("preparedDeadline", PrivateInstance).SetValue(fixture.nail, Time.timeAsDouble - 1d);

            fixture.controllerType.GetMethod("StartProfiledAction", PrivateInstance).Invoke(fixture.controller, new[] { fixture.hammer });
            fixture.controllerType.GetMethod("SetProfiledActionPhase", PrivateInstance)
                .Invoke(fixture.controller, new[] { Enum.Parse(Type.GetType("EquippableActionPhase, Assembly-CSharp"), "Strike") });
            fixture.controllerType.GetMethod("ResolveProfiledImpact", PrivateInstance).Invoke(fixture.controller, null);

            bool progressed = (bool)fixture.controllerType.GetField("lastAimedNailProgressed", PrivateInstance).GetValue(fixture.controller);
            int hitCount = (int)fixture.nailType.GetProperty("HitCount").GetValue(fixture.nail);
            Assert.That(progressed, Is.EqualTo(expectedProgress));
            Assert.That(hitCount, Is.EqualTo(expectedProgress ? 1 : 0),
                "Only a confirmed HitCount increase, including a one-hit final strike, receives the nail work accent.");
            Assert.That(GameObject.Find("Tool Contact Audio"), Is.Not.Null,
                "A physical nail impact still gets its material contact when it makes no progress.");
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [TestCase(0f, false)]
    [TestCase(1f, true)]
    public void ProfiledAxeResourceImpactUsesActualDurabilityChange(float resourceDamage, bool expectedProgress)
    {
        NailAudioFixture fixture = CreateNailAudioFixture();
        ScriptableObject axe = UnityEngine.Object.Instantiate(
            AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/ScriptableObjectAssets/New/Axe.asset"));
        try
        {
            UnityEngine.Object.DestroyImmediate(fixture.nailObject);
            fixture.nailObject = null;
            axe.GetType().GetField("damage").SetValue(axe, 0f);
            axe.GetType().GetField("resourceDamage").SetValue(axe, resourceDamage);
            Bounds targetBounds = fixture.board.GetComponentInChildren<Collider>().bounds;
            fixture.player.transform.position = new Vector3(targetBounds.center.x, targetBounds.center.y - 0.5f,
                targetBounds.min.z - 1.2f);
            SetInventoryItem(fixture.inventory, axe);
            fixture.controllerType.GetMethod("SetActionParameters").Invoke(fixture.controller, new[] { axe });
            fixture.interaction.GetType().GetField("_currentTarget", PrivateInstance).SetValue(fixture.interaction, fixture.boardResource);

            float durabilityBefore = (float)fixture.boardResource.GetType().GetMethod("GetCurrentResourceDurabilityNormalized")
                .Invoke(fixture.boardResource, null);
            fixture.controllerType.GetMethod("StartProfiledAction", PrivateInstance).Invoke(fixture.controller, new[] { axe });
            fixture.controllerType.GetMethod("SetProfiledActionPhase", PrivateInstance)
                .Invoke(fixture.controller, new[] { Enum.Parse(Type.GetType("EquippableActionPhase, Assembly-CSharp"), "Strike") });
            fixture.controllerType.GetMethod("ResolveProfiledImpact", PrivateInstance).Invoke(fixture.controller, null);
            float durabilityAfter = (float)fixture.boardResource.GetType().GetMethod("GetCurrentResourceDurabilityNormalized")
                .Invoke(fixture.boardResource, null);

            Assert.That(durabilityAfter < durabilityBefore, Is.EqualTo(expectedProgress));
            Assert.That(GameObject.Find("Tool Contact Audio"), Is.Not.Null,
                "A physical wood contact plays for both work and a non-progressing hit.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(axe);
            fixture.Dispose();
        }
    }

    private static bool InvokeContact(Component target, ScriptableObject item, string surface, Vector3 point, bool progressed)
    {
        MethodInfo method = target.GetType().GetMethod("PlayContact");
        object surfaceValue = Enum.Parse(method.GetParameters()[1].ParameterType, surface);
        return (bool)method.Invoke(target, new[] { item, surfaceValue, (object)point, progressed });
    }

    private static void SetClips(SerializedObject serialized, string propertyName, params string[] fileNames)
    {
        SerializedProperty property = serialized.FindProperty(propertyName);
        property.arraySize = fileNames.Length;
        for (int i = 0; i < fileNames.Length; i++)
            property.GetArrayElementAtIndex(i).objectReferenceValue = LoadClip(fileNames[i]);
    }

    private static AudioClip LoadClip(string fileName)
    {
        return AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Tools/" + fileName);
    }

    private ScriptableObject CreateItem(string name)
    {
        ScriptableObject item = ScriptableObject.CreateInstance(itemType);
        itemType.GetField("itemType").SetValue(item, Enum.Parse(itemEnumType, name));
        return item;
    }

    private NailAudioFixture CreateNailAudioFixture()
    {
        var fixture = new NailAudioFixture();
        fixture.nailType = Type.GetType("MountingNail, Assembly-CSharp");
        fixture.controllerType = Type.GetType("PlayerActionController, Assembly-CSharp");
        Type interactionType = Type.GetType("PlayerInteractionNew, Assembly-CSharp");
        Type inventoryType = Type.GetType("PlayerInventory, Assembly-CSharp");
        Type healthType = Type.GetType("PlayerHealth, Assembly-CSharp");
        Type inputType = Type.GetType("PlayerInputNew, Assembly-CSharp");
        ScriptableObject nailPrefabProfile = (ScriptableObject)fixture.nailType.GetProperty("Profile").GetValue(
            ((GameObject)AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Resources/MetalProducts/SingleMountingNail.prefab")).GetComponent(fixture.nailType));
        fixture.nailProfile = UnityEngine.Object.Instantiate(nailPrefabProfile);
        fixture.nailProfile.GetType().GetField("requiredHitsForSingleObject", PrivateInstance).SetValue(fixture.nailProfile, 1);

        GameObject nailPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Resources/MetalProducts/SingleMountingNail.prefab");
        fixture.nailObject = UnityEngine.Object.Instantiate(nailPrefab);
        fixture.nail = fixture.nailObject.GetComponent(fixture.nailType);
        fixture.nailType.GetField("profile", PrivateInstance).SetValue(fixture.nail, fixture.nailProfile);
        fixture.nailType.GetMethod("ApplyProfileConfiguration", PrivateInstance).Invoke(fixture.nail, null);

        GameObject boardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Resources/WoodenLogResource_prefab.prefab");
        fixture.board = UnityEngine.Object.Instantiate(boardPrefab, new Vector3(10f, 15f, 0f), Quaternion.identity);
        fixture.boardResource = fixture.board.GetComponent(Type.GetType("BaseResourceNew, Assembly-CSharp"));
        fixture.player = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNew.prefab"),
            new Vector3(-20f, 15f, -20f), Quaternion.identity);
        fixture.controller = fixture.player.GetComponent(fixture.controllerType);
        fixture.interaction = fixture.player.GetComponent(interactionType);
        fixture.inventory = fixture.player.GetComponent(inventoryType);
        fixture.hammer = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/ScriptableObjectAssets/New/IndustrialHammer.asset");

        GameObject cameraObject = new GameObject("Tool audio nail aim camera");
        cameraObject.tag = "MainCamera";
        fixture.camera = cameraObject.AddComponent<Camera>();
        fixture.interaction.GetType().GetField("aimCamera", PrivateInstance).SetValue(fixture.interaction, fixture.camera);
        SetInventoryItem(fixture.inventory, fixture.hammer);
        foreach (Collider playerCollider in fixture.player.GetComponentsInChildren<Collider>(true)) playerCollider.enabled = false;
        foreach (MonoBehaviour behaviour in fixture.player.GetComponentsInChildren<MonoBehaviour>(true))
            if (behaviour != fixture.controller && behaviour != fixture.interaction && behaviour != fixture.inventory
                && behaviour.GetType().Name != "PlayerHealth" && behaviour.GetType().Name != "PlayerInputNew"
                && behaviour.GetType().Name != "ToolActionAudioPilot") behaviour.enabled = false;

        Collider boardCollider = fixture.board.GetComponentInChildren<Collider>();
        Bounds bounds = boardCollider.bounds;
        Vector3 desiredTipPosition = new Vector3(bounds.center.x, bounds.center.y, bounds.min.z - 0.005f);
        Transform tip = (Transform)fixture.nailType.GetProperty("Tip").GetValue(fixture.nail);
        Vector3 tipOffset = tip.position - fixture.nailObject.transform.position;
        fixture.nailObject.transform.SetPositionAndRotation(desiredTipPosition - tipOffset, Quaternion.identity);
        fixture.camera.transform.SetPositionAndRotation(new Vector3(bounds.center.x, bounds.center.y, bounds.min.z - 1f), Quaternion.identity);
        fixture.nailType.GetMethod("OnSingleCarryPlacementCommitted").Invoke(fixture.nail, new object[] { null });
        fixture.controllerType.GetField("actionRange", PrivateInstance).SetValue(fixture.controller,
            fixture.hammer.GetType().GetField("actionRange").GetValue(fixture.hammer));
        Physics.SyncTransforms();
        return fixture;
    }

    private static void SetInventoryItem(Component inventory, ScriptableObject item)
    {
        Type type = inventory.GetType();
        FieldInfo itemsField = type.GetField("inventoryItems", PrivateInstance);
        Array items = Array.CreateInstance(itemsField.FieldType.GetElementType(), 2);
        items.SetValue(item, 0);
        itemsField.SetValue(inventory, items);
        type.GetField("_currentInventoryOccupiedSlots", PrivateInstance).SetValue(inventory, 1);
        type.GetField("_selectedItemIndex", PrivateInstance).SetValue(inventory, 0);
    }

    private sealed class NailAudioFixture
    {
        public Type nailType;
        public Type controllerType;
        public GameObject nailObject;
        public Component nail;
        public ScriptableObject nailProfile;
        public GameObject board;
        public Component boardResource;
        public GameObject player;
        public Component controller;
        public Component interaction;
        public Component inventory;
        public ScriptableObject hammer;
        public Camera camera;
        public void Dispose()
        {
            if (player != null) UnityEngine.Object.DestroyImmediate(player);
            if (nailObject != null) UnityEngine.Object.DestroyImmediate(nailObject);
            if (board != null) UnityEngine.Object.DestroyImmediate(board);
            if (nailProfile != null) UnityEngine.Object.DestroyImmediate(nailProfile);
            if (camera != null) UnityEngine.Object.DestroyImmediate(camera.gameObject);
        }
    }
}
