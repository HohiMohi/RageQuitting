using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.TestTools;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;

public sealed class ToolInventoryAudioPlayModeTests
{
    private ScriptableObject settings;
    private Type settingsType;
    private Type surfaceEnum;
    private AudioClip pickup;
    private AudioClip equip;
    private AudioMixerGroup toolsGroup;
    private readonly List<NetworkManager> managers = new List<NetworkManager>();
    private GameObject networkPlayerPrefab;
    private NetworkManager host;
    private NetworkManager remote;
    private NetworkManager lateJoin;
    private NetworkManager previousSingleton;

    [SetUp]
    public void SetUp()
    {
        settingsType = Type.GetType("ToolInventoryAudioSettings, Assembly-CSharp");
        surfaceEnum = Type.GetType("ActionImpactSurfaceType, Assembly-CSharp");
        Assert.That(settingsType, Is.Not.Null);
        Assert.That(surfaceEnum, Is.Not.Null);
        settings = (ScriptableObject)AssetDatabase.LoadAssetAtPath("Assets/Resources/ToolInventoryAudioSettings.asset", settingsType);
        pickup = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Tools/ToolPickup.wav");
        equip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Tools/ToolEquip.wav");
        Assert.That(settings, Is.Not.Null);
        Assert.That(pickup, Is.Not.Null);
        Assert.That(equip, Is.Not.Null);
        foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath("Assets/Audio/Tools/ToolsMixer.mixer"))
            if (asset is AudioMixerGroup group && group.name == "Tools") toolsGroup = group;
        Assert.That(toolsGroup, Is.Not.Null);
    }

    [TearDown]
    public void TearDown()
    {
        DestroySources();
    }

    [UnityTearDown]
    public IEnumerator TearDownNetwork()
    {
        if (managers.Count == 0) yield break;
        foreach (NetworkManager manager in managers)
            if (manager != null && manager.IsListening) manager.Shutdown();
        float deadline = Time.realtimeSinceStartup + 10f;
        while (managers.Exists(manager => manager != null && (manager.IsListening || manager.ShutdownInProgress))
            && Time.realtimeSinceStartup < deadline) yield return null;
        if (previousSingleton != null) previousSingleton.SetSingleton();
        else typeof(NetworkManager).GetMethod("ResetSingleton", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, null);
        yield return null;
        foreach (NetworkManager manager in managers)
            if (manager != null) UnityEngine.Object.Destroy(manager.gameObject);
        managers.Clear();
        if (networkPlayerPrefab != null) UnityEngine.Object.Destroy(networkPlayerPrefab);
        networkPlayerPrefab = null;
        host = remote = lateJoin = previousSingleton = null;
        yield return null;
        DestroySources();
    }

    [Test]
    public void AuthoredCuesAreDistinctMonoPcmAndShort()
    {
        Assert.That(pickup, Is.Not.SameAs(equip));
        Assert.That(pickup.channels, Is.EqualTo(1));
        Assert.That(equip.channels, Is.EqualTo(1));
        Assert.That(pickup.frequency, Is.EqualTo(22050));
        Assert.That(equip.frequency, Is.EqualTo(22050));
        Assert.That(pickup.length, Is.LessThan(0.3f));
        Assert.That(equip.length, Is.LessThan(0.3f));
        Assert.That(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(pickup)), Is.TypeOf<AudioImporter>());
        Assert.That(((AudioImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(pickup)))
            .defaultSampleSettings.compressionFormat, Is.EqualTo(AudioCompressionFormat.PCM));
    }

    [Test]
    public void PickupAndEquipCreateDifferentLinearThreeDimensionalCues()
    {
        Vector3 point = new Vector3(3f, 1f, -2f);
        Assert.That((bool)settingsType.GetMethod("PlayPickup").Invoke(null, new object[] { point }), Is.True);
        AudioSource pickupSource = FindSource();
        AssertConfigured(pickupSource, pickup, point, 8f);

        UnityEngine.Object.DestroyImmediate(pickupSource.gameObject);
        Assert.That((bool)settingsType.GetMethod("PlayEquip").Invoke(null, new object[] { point }), Is.True);
        AudioSource equipSource = FindSource();
        AssertConfigured(equipSource, equip, point, 8f);
        Assert.That(equipSource.clip, Is.Not.SameAs(pickup));
    }

    [Test]
    public void SuccessfulInventoryPickupsAndTypeChangingSwapPublishTheirCues()
    {
        Type inventoryType = Type.GetType("PlayerInventory, Assembly-CSharp");
        Type inputType = Type.GetType("PlayerInputNew, Assembly-CSharp");
        Type itemType = Type.GetType("EquippableItemSO, Assembly-CSharp");
        GameObject player = new GameObject("Inventory tool audio mutation fixture");
        try
        {
            Component inventory = player.AddComponent(inventoryType);
            UnityEngine.Object axe = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/Axe.asset", itemType);
            UnityEngine.Object pickaxe = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/Pickaxe.asset", itemType);
            MethodInfo addItem = inventoryType.GetMethod("AddItem");
            Assert.That((bool)addItem.Invoke(inventory, new[] { axe }), Is.True);
            Assert.That(FindSource().clip, Is.SameAs(pickup));
            DestroySources();
            Assert.That((bool)addItem.Invoke(inventory, new[] { pickaxe }), Is.True);
            Assert.That(FindSource().clip, Is.SameAs(pickup), "A pickup into a spare slot also sounds once.");
            DestroySources();

            inventoryType.GetMethod("SwapItemsAuthority", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(inventory, null);
            Assert.That(FindSource().clip, Is.SameAs(equip), "The confirmed active type change uses the handling cue.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(player);
            DestroySources();
        }
    }

    [Test]
    public void SuccessfulDropPromotingAnotherToolPublishesOneEquipCue()
    {
        Type inventoryType = Type.GetType("PlayerInventory, Assembly-CSharp");
        Type itemType = Type.GetType("EquippableItemSO, Assembly-CSharp");
        GameObject player = new GameObject("Drop promotion tool audio fixture");
        try
        {
            player.AddComponent<Unity.Netcode.NetworkObject>();
            Component inventory = player.AddComponent(inventoryType);
            UnityEngine.Object axe = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/Axe.asset", itemType);
            UnityEngine.Object pickaxe = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/Pickaxe.asset", itemType);
            MethodInfo addItem = inventoryType.GetMethod("AddItem");
            Assert.That((bool)addItem.Invoke(inventory, new[] { axe }), Is.True);
            DestroySources();
            Assert.That((bool)addItem.Invoke(inventory, new[] { pickaxe }), Is.True);
            DestroySources();

            bool dropped = (bool)inventoryType.GetMethod("RemoveSelectedItemAndDrop", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(inventory, null);
            Assert.That(dropped, Is.True);
            Assert.That(FindSource().clip, Is.SameAs(equip));
        }
        finally
        {
            foreach (GameObject go in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
                if (go != null && go.name == "Axe(Clone)") UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(player);
            DestroySources();
        }
    }

    [UnityTest]
    public IEnumerator RealInventoryDropsMeasureFirstGroundContactAndAudioPlayback()
    {
        string[] labels = { "Axe", "Pickaxe", "Shovel", "SpiritLevel" };
        string[] itemPaths =
        {
            "Assets/ScriptableObjectAssets/New/Axe.asset",
            "Assets/ScriptableObjectAssets/New/Pickaxe.asset",
            "Assets/ScriptableObjectAssets/New/Shovel.asset",
            "Assets/ScriptableObjectAssets/New/SpiritLevel.asset"
        };
        Type inventoryType = Type.GetType("PlayerInventory, Assembly-CSharp");
        Type inputType = Type.GetType("PlayerInputNew, Assembly-CSharp");
        Type itemType = Type.GetType("EquippableItemSO, Assembly-CSharp");
        Type physicsType = Type.GetType("EquippableWorldPhysics, Assembly-CSharp");
        FieldInfo pendingField = physicsType.GetField("pendingDropContactCue", BindingFlags.Instance | BindingFlags.NonPublic);
        System.Collections.Generic.List<string> evidence = new System.Collections.Generic.List<string>();

        for (int itemIndex = 0; itemIndex < labels.Length; itemIndex++)
        {
            Vector3 origin = new Vector3(150f + itemIndex * 50f, 150f, 150f);
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Real drop audio probe ground " + labels[itemIndex];
            ground.transform.position = origin + Vector3.down * 0.5f;
            ground.transform.localScale = new Vector3(30f, 1f, 30f);
            GameObject player = new GameObject("Real drop audio probe player " + labels[itemIndex]);
            player.transform.position = origin + Vector3.up;
            player.AddComponent<Unity.Netcode.NetworkObject>();
            Behaviour input = (Behaviour)player.AddComponent(inputType);
            input.enabled = false;
            Component inventory = player.AddComponent(inventoryType);
            UnityEngine.Object item = AssetDatabase.LoadAssetAtPath(itemPaths[itemIndex], itemType);
            GameObject droppedRoot = null;
            try
            {
                Assert.That((bool)inventoryType.GetMethod("AddItem").Invoke(inventory, new[] { item }), Is.True);
                DestroySources();
                Assert.That((bool)inventoryType.GetMethod("RemoveSelectedItemAndDrop", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(inventory, null), Is.True);
                foreach (GameObject candidate in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
                    if (candidate != null && candidate.name == labels[itemIndex] + "(Clone)") droppedRoot = candidate;
                Assert.That(droppedRoot, Is.Not.Null, "The actual inventory drop must instantiate its configured prefab.");
                Component physics = droppedRoot.GetComponent(physicsType);
                Assert.That(physics, Is.Not.Null);
                DropContactMeasurementProbe probe = droppedRoot.AddComponent<DropContactMeasurementProbe>();
                Rigidbody body = droppedRoot.GetComponent<Rigidbody>();
                Vector3 launchPosition = body.position;
                Vector3 launchVelocity = body.linearVelocity;
                float initialClearance = physics.GetType().GetMethod("GetWorldColliderBounds").Invoke(physics, null) is Bounds initialBounds
                    ? initialBounds.min.y - ground.GetComponent<Collider>().bounds.max.y
                    : float.NaN;
                for (int frame = 0; frame < 150 && probe.ContactCount == 0; frame++) yield return new WaitForFixedUpdate();

                AudioSource source = FindSourceOrNull();
                bool sourceEverFound = source != null;
                for (int frame = 0; frame < 25 && !sourceEverFound; frame++)
                {
                    yield return new WaitForFixedUpdate();
                    source = FindSourceOrNull();
                    sourceEverFound = source != null;
                }
                string sourceSummary = source == null
                    ? "source=none"
                    : $"source={source.clip.name}, gain={source.volume:F2}, min/max={source.minDistance:F1}/{source.maxDistance:F1}, rms={MeasureRmsDb(source.clip):F1}dBFS, effectiveRms={MeasureRmsDb(source.clip) + 20f * Mathf.Log10(Mathf.Max(0.0001f, source.volume)):F1}dBFS";
                string result = $"{labels[itemIndex]} clearance={initialClearance:F3}m, launchPosition={launchPosition}, launchVelocity={launchVelocity}, firstContactNormal={probe.FirstNormalSpeed:F3}m/s at {probe.FirstContactPoint} normal={probe.FirstContactNormal}, maxNormal={probe.MaximumNormalSpeed:F3}m/s, contacts={probe.ContactCount}, pendingAfterObserve={(bool)pendingField.GetValue(physics)}, sourceEverFound={sourceEverFound}, {sourceSummary}";
                evidence.Add(result);
                TestContext.WriteLine(result);
                if (probe.ContactCount == 0)
                    Assert.Fail("Real inventory drop did not reach ground within 150 fixed steps. " + result);
                Assert.That(source, Is.Not.Null, "Real inventory drop did not emit its configured sound. " + result);
                Assert.That(CountNamedSources(), Is.EqualTo(1), "An intentional drop emits exactly one sound source. " + result);
                if (source != null)
                {
                    AudioClip configuredGroundClip = (AudioClip)settingsType
                        .GetField("groundDropClip", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(settings);
                    Assert.That(source.clip, Is.SameAs(configuredGroundClip), "Default ground contact uses the authored hard transient. " + result);
                }
                if (itemIndex == labels.Length - 1)
                    Assert.That(initialClearance, Is.LessThan(0.1f), "SpiritLevel must keep testing the shallow placement that exposed threshold rejection. " + result);

                DestroySources();
            }
            finally
            {
                if (droppedRoot != null) UnityEngine.Object.DestroyImmediate(droppedRoot);
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(ground);
            }
        }

        Assert.That(evidence, Has.Count.EqualTo(labels.Length));
        Assert.That(evidence.Exists(result => result.Contains("source=none")), Is.False,
            "An actual inventory drop made ground contact without starting its one-shot: " + string.Join(" | ", evidence));
    }

    [UnityTest]
    public IEnumerator DropContactWaitsForConfiguredNormalSpeedAndPlaysOnlyOnce()
    {
        Vector3 testOrigin = new Vector3(100f, 100f, 100f);
        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = "Tool inventory audio contact wall";
        wall.transform.position = testOrigin;
        wall.transform.localScale = new Vector3(0.1f, 4f, 4f);
        GameObject droppedTool = new GameObject("Initialized dropped tool audio fixture");
        Rigidbody body = droppedTool.AddComponent<Rigidbody>();
        droppedTool.AddComponent(Type.GetType("EquippableItem, Assembly-CSharp"));
        Component physics = droppedTool.AddComponent(Type.GetType("EquippableWorldPhysics, Assembly-CSharp"));
        Type physicsType = physics.GetType();
        FieldInfo pending = physicsType.GetField("pendingDropContactCue", BindingFlags.Instance | BindingFlags.NonPublic);
        try
        {
            physicsType.GetMethod("InitializeDrop").Invoke(physics, new object[] { null });
            body.useGravity = false;
            body.angularVelocity = Vector3.zero;

            body.position = testOrigin + new Vector3(-0.3f, 1f, 0f);
            droppedTool.transform.position = body.position;
            body.linearVelocity = Vector3.right * 0.4f;
            Physics.SyncTransforms();
            for (int i = 0; i < 30; i++) yield return new WaitForFixedUpdate();
            Assert.That((bool)pending.GetValue(physics), Is.True, "A subthreshold normal contact must leave the drop cue armed.");
            Assert.That(body.position.x, Is.InRange(testOrigin.x - 0.27f, testOrigin.x - 0.07f),
                "The subthreshold tool must have moved into the wall and been stopped by the actual collision.");
            Assert.That(Mathf.Abs(body.linearVelocity.x), Is.LessThan(0.1f),
                "A subthreshold collision must measurably stop the tool before the cue is checked.");
            Assert.That(CountNamedSources(), Is.Zero, "A subthreshold contact is silent.");

            body.position = testOrigin + new Vector3(-1f, 1f, 0f);
            droppedTool.transform.position = body.position;
            body.linearVelocity = Vector3.zero;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            body.position = testOrigin + new Vector3(-0.3f, 1f, 0f);
            droppedTool.transform.position = body.position;
            body.linearVelocity = Vector3.right * 2f;
            Physics.SyncTransforms();
            for (int i = 0; i < 30 && (bool)pending.GetValue(physics); i++) yield return new WaitForFixedUpdate();

            Assert.That((bool)pending.GetValue(physics), Is.False, "The first qualifying contact consumes the pending cue.");
            AudioSource firstCue = FindSource();
            Assert.That(firstCue, Is.Not.Null);
            Assert.That(firstCue.spatialBlend, Is.EqualTo(1f));
            Assert.That(firstCue.rolloffMode, Is.EqualTo(AudioRolloffMode.Linear));
            Assert.That(firstCue.maxDistance, Is.EqualTo(12f));

            body.position = testOrigin + new Vector3(-1f, 1f, 0f);
            droppedTool.transform.position = body.position;
            body.linearVelocity = Vector3.zero;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            body.position = testOrigin + new Vector3(-0.3f, 1f, 0f);
            droppedTool.transform.position = body.position;
            body.linearVelocity = Vector3.right * 3f;
            Physics.SyncTransforms();
            for (int i = 0; i < 10; i++) yield return new WaitForFixedUpdate();
            Assert.That(CountNamedSources(), Is.EqualTo(1), "Subsequent bounces of one drop do not replay the cue.");

            DestroySources();
            GameObject ordinaryTool = new GameObject("Ordinary world tool audio fixture");
            try
            {
                Rigidbody ordinaryBody = ordinaryTool.AddComponent<Rigidbody>();
                ordinaryTool.AddComponent(Type.GetType("EquippableItem, Assembly-CSharp"));
                ordinaryTool.AddComponent(Type.GetType("EquippableWorldPhysics, Assembly-CSharp"));
                ordinaryBody.useGravity = false;
                ordinaryBody.position = testOrigin + new Vector3(-0.3f, 1f, 0f);
                ordinaryTool.transform.position = ordinaryBody.position;
                ordinaryBody.linearVelocity = Vector3.right * 3f;
                Physics.SyncTransforms();
                for (int i = 0; i < 10; i++) yield return new WaitForFixedUpdate();
                Assert.That(CountNamedSources(), Is.Zero, "A scene or ordinary spawn without InitializeDrop stays silent.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(ordinaryTool);
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(droppedTool);
            UnityEngine.Object.DestroyImmediate(wall);
            DestroySources();
        }
    }

    [UnityTest]
    public IEnumerator NetworkInventoryCuePlaysOnceForHostAndObserverWithoutLateJoinReplay()
    {
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            Assert.Ignore("The loopback fixture requires no pre-existing network session.");
        previousSingleton = NetworkManager.Singleton;
        Type inventoryType = Type.GetType("PlayerInventory, Assembly-CSharp");
        Type itemType = Type.GetType("EquippableItemSO, Assembly-CSharp");
        UnityEngine.Object axe = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/Axe.asset", itemType);
        UnityEngine.Object pickaxe = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/Pickaxe.asset", itemType);
        networkPlayerPrefab = CreateNetworkPlayerPrefab(inventoryType, itemType, axe, pickaxe);
        ushort port = ReservePort();
        host = CreateManager("Tool inventory audio host", networkPlayerPrefab, port);
        Assert.That(host.StartHost(), Is.True);
        host.SetSingleton();
        yield return Until(() => host.LocalClient?.PlayerObject != null, "host player spawn");

        remote = CreateManager("Tool inventory audio remote", networkPlayerPrefab, port);
        Assert.That(remote.StartClient(), Is.True);
        remote.SetSingleton();
        yield return Until(() => remote.IsConnectedClient && remote.LocalClient?.PlayerObject != null
            && host.ConnectedClientsIds.Count == 2, "remote player spawn");
        host.SetSingleton();

        NetworkObject hostPlayer = host.LocalClient.PlayerObject;
        Component inventory = hostPlayer.GetComponent(inventoryType);
        MethodInfo addItem = inventoryType.GetMethod("AddItem");
        Assert.That((bool)addItem.Invoke(inventory, new[] { axe }), Is.True);
        yield return Until(() => CountClip(pickup) == 2, "pickup cue on host and remote observer");
        Assert.That(CountClip(pickup), Is.EqualTo(2), "The host actor and remote observer each get one pickup cue.");

        Assert.That((bool)addItem.Invoke(inventory, new[] { pickaxe }), Is.True);
        yield return Until(() => CountClip(pickup) >= 2, "second accepted pickup cue");
        inventoryType.GetMethod("SwapItemsAuthority", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(inventory, null);
        yield return Until(() => CountClip(equip) == 2, "confirmed swap cue on both peers");
        Assert.That(CountClip(equip), Is.EqualTo(2), "The server's swap relay plays once per connected peer.");

        int cueCountBeforeLateJoin = CountNamedSources();
        lateJoin = CreateManager("Tool inventory audio late observer", networkPlayerPrefab, port);
        Assert.That(lateJoin.StartClient(), Is.True);
        lateJoin.SetSingleton();
        yield return Until(() => lateJoin.IsConnectedClient && host.ConnectedClientsIds.Count == 3,
            "late observer connection");
        Assert.That(CountNamedSources(), Is.LessThanOrEqualTo(cueCountBeforeLateJoin),
            "Inventory cues are transient and are not replayed to a late joiner.");
    }

    [Test]
    public void DropMaterialUsesExplicitSurfaceOverride()
    {
        GameObject surface = new GameObject("Tool audio drop surface");
        try
        {
            BoxCollider collider = surface.AddComponent<BoxCollider>();
            UnityEngine.Object wood = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/FootstepAudio/WoodFootsteps.asset",
                Type.GetType("FootstepSurfaceProfile, Assembly-CSharp"));
            Type overrideType = Type.GetType("FootstepSurfaceOverride, Assembly-CSharp");
            Component surfaceOverride = surface.AddComponent(overrideType);
            var serialized = new SerializedObject(surfaceOverride);
            serialized.FindProperty("profile").objectReferenceValue = wood;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            object woodType = settingsType.GetMethod("ResolveDropSurface").Invoke(null, new object[] { collider, Vector3.zero });
            Assert.That(woodType.ToString(), Is.EqualTo("Wood"));

            object metalType = Enum.Parse(surfaceEnum, "Metal");
            Assert.That((bool)settingsType.GetMethod("PlayDrop").Invoke(null, new[] { (object)Vector3.zero, metalType }), Is.True);
            AssertConfigured(FindSource(), settingsMetalClip(), Vector3.zero, 12f);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(surface);
        }
    }

    private AudioClip settingsMetalClip()
    {
        return (AudioClip)settingsType
            .GetField("metalDropClip", BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(settings);
    }

    private GameObject CreateNetworkPlayerPrefab(Type inventoryType, Type itemType,
        UnityEngine.Object axe, UnityEngine.Object pickaxe)
    {
        GameObject prefab = new GameObject("Tool inventory audio loopback player prefab");
        NetworkObject networkObject = prefab.AddComponent<NetworkObject>();
        typeof(NetworkObject).GetField("GlobalObjectIdHash", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .SetValue(networkObject, 0x54494135u);
        networkObject.SetSceneObjectStatus(false);
        Behaviour input = (Behaviour)prefab.AddComponent(Type.GetType("PlayerInputNew, Assembly-CSharp"));
        input.enabled = false;
        Component inventory = prefab.AddComponent(inventoryType);
        Array catalog = Array.CreateInstance(itemType, 2);
        catalog.SetValue(axe, 0);
        catalog.SetValue(pickaxe, 1);
        inventoryType.GetField("equippableItemCatalog", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(inventory, catalog);
        inventoryType.GetField("inventoryItems", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(inventory, Array.CreateInstance(itemType, 2));
        inventoryType.GetField("_currentInventoryOccupiedSlots", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(inventory, 0);
        return prefab;
    }

    private NetworkManager CreateManager(string name, GameObject prefab, ushort port)
    {
        GameObject root = new GameObject(name);
        UnityTransport transport = root.AddComponent<UnityTransport>();
        transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
        NetworkManager manager = root.AddComponent<NetworkManager>();
        manager.NetworkConfig = new NetworkConfig
        {
            NetworkTransport = transport,
            PlayerPrefab = prefab,
            EnableSceneManagement = false
        };
        managers.Add(manager);
        return manager;
    }

    private static IEnumerator Until(Func<bool> predicate, string label)
    {
        float deadline = Time.realtimeSinceStartup + 20f;
        while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(predicate(), Is.True, "Timed out: " + label);
    }

    private static ushort ReservePort()
    {
        using (var socket = new UdpClient(0)) return (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
    }

    private static int CountClip(AudioClip clip)
    {
        int count = 0;
        foreach (GameObject go in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
        {
            if (go == null || go.name != "Tool Inventory One Shot") continue;
            AudioSource source = go.GetComponent<AudioSource>();
            if (source != null && source.clip == clip) count++;
        }
        return count;
    }

    private static AudioSource FindSource()
    {
        foreach (GameObject go in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            if (go.name == "Tool Inventory One Shot") return go.GetComponent<AudioSource>();
        Assert.Fail("Expected a stationary tool inventory one-shot source.");
        return null;
    }

    private static AudioSource FindSourceOrNull()
    {
        foreach (GameObject go in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            if (go != null && go.name == "Tool Inventory One Shot") return go.GetComponent<AudioSource>();
        return null;
    }

    private static int CountNamedSources()
    {
        int count = 0;
        foreach (GameObject go in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            if (go != null && go.name == "Tool Inventory One Shot") count++;
        return count;
    }

    private static float MeasureRmsDb(AudioClip clip)
    {
        if (clip == null) return float.NegativeInfinity;
        float[] samples = new float[clip.samples * clip.channels];
        if (!clip.GetData(samples, 0)) return float.NaN;
        double sumSquares = 0d;
        for (int i = 0; i < samples.Length; i++) sumSquares += samples[i] * samples[i];
        return (float)(20d * Math.Log10(Math.Sqrt(sumSquares / samples.Length)));
    }

    private void AssertConfigured(AudioSource source, AudioClip expectedClip, Vector3 position, float maxDistance)
    {
        Assert.That(source, Is.Not.Null);
        Assert.That(source.clip, Is.SameAs(expectedClip));
        Assert.That(source.transform.position, Is.EqualTo(position));
        Assert.That(source.spatialBlend, Is.EqualTo(1f));
        Assert.That(source.rolloffMode, Is.EqualTo(AudioRolloffMode.Linear));
        Assert.That(source.minDistance, Is.EqualTo(1f));
        Assert.That(source.maxDistance, Is.EqualTo(maxDistance));
        Assert.That(source.outputAudioMixerGroup, Is.SameAs(toolsGroup));
    }

    private static void DestroySources()
    {
        foreach (GameObject go in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            if (go.name == "Tool Inventory One Shot") UnityEngine.Object.DestroyImmediate(go);
    }
}

public sealed class DropContactMeasurementProbe : MonoBehaviour
{
    public int ContactCount { get; private set; }
    public float FirstNormalSpeed { get; private set; }
    public float MaximumNormalSpeed { get; private set; }
    public Vector3 FirstContactPoint { get; private set; }
    public Vector3 FirstContactNormal { get; private set; }

    private void OnCollisionEnter(Collision collision)
    {
        for (int i = 0; i < collision.contactCount; i++)
        {
            float speed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, collision.GetContact(i).normal));
            if (ContactCount == 0)
            {
                FirstNormalSpeed = speed;
                FirstContactPoint = collision.GetContact(i).point;
                FirstContactNormal = collision.GetContact(i).normal;
            }
            MaximumNormalSpeed = Mathf.Max(MaximumNormalSpeed, speed);
            ContactCount++;
        }
    }
}
