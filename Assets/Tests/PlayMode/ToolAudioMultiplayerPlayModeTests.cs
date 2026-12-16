using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.TestTools;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

public class ToolAudioMultiplayerPlayModeTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private GameObject owner;
    private Type pilotType;
    private Type itemType;
    private Type itemEnumType;
    private Component pilot;
    private ScriptableObject axe;
    private ScriptableObject hammer;
    private AudioClip clip;
    private readonly List<NetworkManager> managers = new();
    private readonly List<GameObject> networkRoots = new();
    private GameObject networkPlayerPrefab;
    private NetworkManager host;
    private NetworkManager remote;
    private NetworkManager lateJoin;
    private NetworkManager previousSingleton;

    [SetUp]
    public void SetUp()
    {
        pilotType = Type.GetType("ToolActionAudioPilot, Assembly-CSharp");
        itemType = Type.GetType("EquippableItemSO, Assembly-CSharp");
        itemEnumType = Type.GetType("EquippableItemType, Assembly-CSharp");
        Assert.That(pilotType, Is.Not.Null);
        Assert.That(itemType, Is.Not.Null);
        owner = new GameObject("Tool audio network presentation fixture");
        pilot = owner.AddComponent(pilotType);
        axe = UnityEngine.Object.Instantiate((ScriptableObject)AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/Axe.asset", typeof(ScriptableObject)));
        hammer = UnityEngine.Object.Instantiate((ScriptableObject)AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/IndustrialHammer.asset", typeof(ScriptableObject)));
        SetItemType(axe, "Axe");
        SetItemType(hammer, "IndustrialHammer");
        clip = AudioClip.Create("Tool audio test", 44100, 1, 22050, false);
        var serialized = new SerializedObject(pilot);
        SetClips(serialized, "axeWhooshes");
        SetClips(serialized, "hammerWhooshes");
        SetClips(serialized, "woodContacts");
        SetClips(serialized, "metalContacts");
        serialized.FindProperty("woodWorkAccent").objectReferenceValue = clip;
        serialized.FindProperty("nailWorkAccent").objectReferenceValue = clip;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        for (int i = managers.Count - 1; i >= 0; i--)
            if (managers[i] != null && managers[i].IsListening) managers[i].Shutdown();
        float shutdownDeadline = Time.realtimeSinceStartup + 10f;
        while (managers.Exists(manager => manager != null && (manager.IsListening || manager.ShutdownInProgress))
            && Time.realtimeSinceStartup < shutdownDeadline) yield return null;
        if (previousSingleton != null) previousSingleton.SetSingleton();
        else typeof(NetworkManager).GetMethod("ResetSingleton", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, null);
        yield return null;
        foreach (NetworkManager manager in managers)
            if (manager != null) UnityEngine.Object.Destroy(manager.gameObject);
        yield return null;
        if (networkPlayerPrefab != null) UnityEngine.Object.Destroy(networkPlayerPrefab);
        managers.Clear();
        networkRoots.Clear();
        if (owner != null) UnityEngine.Object.Destroy(owner);
        if (axe != null) UnityEngine.Object.Destroy(axe);
        if (hammer != null) UnityEngine.Object.Destroy(hammer);
        if (clip != null) UnityEngine.Object.Destroy(clip);
        DestroyNamedAudio("Tool Whoosh Audio");
        DestroyNamedAudio("Tool Contact Audio");
        DestroyNamedAudio("Tool Progress Accent Audio");
        DestroyNamedAudio("One shot audio");
        DestroyNamedAudio("ActionImpactEffect");
        yield return null;
    }

    [UnityTest]
    public IEnumerator RemoteOwnerGetsLocalWhooshAndHostObserverGetsOneSpatialCueAndContact()
    {
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            Assert.Ignore("The loopback fixture requires no pre-existing network session.");

        previousSingleton = NetworkManager.Singleton;
        GameObject resourcePrefab = (GameObject)AssetDatabase.LoadAssetAtPath("Assets/Prefabs/New/Resources/WoodenLogResource_prefab.prefab", typeof(GameObject));
        GameObject productPrefab = (GameObject)AssetDatabase.LoadAssetAtPath("Assets/Prefabs/New/Resources/WoodenBoardResource_prefab.prefab", typeof(GameObject));
        Assert.That(resourcePrefab, Is.Not.Null);
        Assert.That(productPrefab, Is.Not.Null);
        GameObject prefab = CreateNetworkPlayerPrefab();
        ushort port = ReservePort();
        host = CreateManager("Tool audio loopback host", prefab, port);
        host.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = resourcePrefab });
        host.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = productPrefab });
        Assert.That(host.StartHost(), Is.True);
        host.SetSingleton();
        yield return Until(() => host.LocalClient != null && host.LocalClient.PlayerObject != null, "host player");

        remote = CreateManager("Tool audio loopback remote owner", prefab, port);
        remote.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = resourcePrefab });
        remote.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = productPrefab });
        Assert.That(remote.StartClient(), Is.True);
        remote.SetSingleton();
        yield return Until(() => remote.IsConnectedClient && remote.LocalClient?.PlayerObject != null
            && host.ConnectedClientsIds.Count == 2, "remote player");
        host.SetSingleton();

        NetworkObject ownerObject = remote.LocalClient.PlayerObject;
        Component ownerController = ownerObject.GetComponent(Type.GetType("PlayerActionController, Assembly-CSharp"));
        Component ownerPilot = ownerObject.GetComponent(pilotType);
        MethodInfo whoosh = ownerController.GetType().GetMethod("PlayPilotWhooshAtStrike", PrivateInstance);
        whoosh.Invoke(ownerController, new object[] { axe });
        Assert.That(ownerObject.GetComponents<AudioSource>(), Has.Some.Matches<AudioSource>(s => s.spatialBlend == 0f));
        yield return Until(() => CountNamedAudio("Tool Whoosh Audio") == 1, "observer whoosh");

        Vector3 contactPosition = ownerObject.transform.position + Vector3.forward;
        MethodInfo contact = ownerController.GetType().GetMethod("PlayPilotContact", PrivateInstance);
        object contactResult = contact.Invoke(ownerController,
            new object[] { axe, Enum.Parse(Type.GetType("ActionImpactSurfaceType, Assembly-CSharp"), "Wood"),
                contactPosition, false });
        Assert.That((bool)contactResult, Is.True);
        yield return Until(() => CountNamedAudio("Tool Contact Audio") == 1, "owner local contact prediction");
        Type itemEnum = Type.GetType("EquippableItemType, Assembly-CSharp");
        Component ownerImpactSpawner = ownerObject.GetComponent(Type.GetType("ActionImpactEffectSpawner, Assembly-CSharp"));
        MethodInfo vfxOnly = ownerImpactSpawner.GetType().GetMethod("SpawnImpactWithPilotAudio");
        Type surfaceType = Type.GetType("ActionImpactSurfaceType, Assembly-CSharp");
        vfxOnly.Invoke(ownerImpactSpawner, new object[]
        {
            contactPosition, Vector3.up, Enum.Parse(surfaceType, "Wood"), 1f, Enum.Parse(itemEnum, "Axe"), true
        });
        yield return Until(() => CountNamedAudio("Tool Contact Audio") == 2,
            "one combined RPC relays contact to the observer without actor echo");
        yield return Until(() => CountNamed("ActionImpactEffect") == 2,
            "owner-authenticated pilot VFX relays without fallback audio");

        NetworkObject hostPlayer = host.LocalClient.PlayerObject;
        Component hostController = hostPlayer.GetComponent(ownerController.GetType());
        MethodInfo hostWhoosh = hostController.GetType().GetMethod("PlayPilotWhooshAtStrike", PrivateInstance);
        hostWhoosh.Invoke(hostController, new object[] { axe });
        Assert.That(hostPlayer.GetComponents<AudioSource>(), Has.Some.Matches<AudioSource>(s => s.spatialBlend == 0f));
        yield return Until(() => CountNamedAudio("Tool Whoosh Audio") == 2, "remote hears host whoosh once");
        MethodInfo hostContact = hostController.GetType().GetMethod("PlayPilotContact", PrivateInstance);
        Assert.That((bool)hostContact.Invoke(hostController, new object[]
        {
            axe, Enum.Parse(Type.GetType("ActionImpactSurfaceType, Assembly-CSharp"), "Wood"),
            hostPlayer.transform.position + Vector3.forward, false
        }), Is.True);
        Component hostImpactSpawner = hostPlayer.GetComponent(ownerImpactSpawner.GetType());
        vfxOnly.Invoke(hostImpactSpawner, new object[]
        {
            hostPlayer.transform.position + Vector3.forward, Vector3.up,
            Enum.Parse(surfaceType, "Wood"), 1f, Enum.Parse(itemEnum, "Axe"), true
        });
        yield return Until(() => CountNamedAudio("Tool Contact Audio") == 4,
            "host owner and remote observer hear one contact each");

        int fallbackAudioBaseline;
        contact.Invoke(ownerController, new object[]
        {
            axe, Enum.Parse(surfaceType, "Wood"), ownerObject.transform.position + Vector3.forward * 20f, false
        });
        yield return Until(() => CountNamedAudio("Tool Contact Audio") == 5,
            "owner predicts rejected far contact once");
        fallbackAudioBaseline = CountAudioSources();
        vfxOnly.Invoke(ownerImpactSpawner, new object[]
        {
            ownerObject.transform.position + Vector3.forward * 20f, Vector3.up,
            Enum.Parse(surfaceType, "Wood"), 1f, Enum.Parse(itemEnum, "Axe"), true
        });
        yield return Until(() => CountNamed("ActionImpactEffect") == 6,
            "rejected pilot contact still relays impact VFX");
        yield return null;
        Assert.That(CountAudioSources(), Is.GreaterThan(fallbackAudioBaseline),
            "A rejected pilot relay restores legacy fallback audio for its observer.");

        GameObject resource = UnityEngine.Object.Instantiate(resourcePrefab,
            ownerObject.transform.position + Vector3.forward * 2f, Quaternion.identity);
        NetworkObject resourceNetworkObject = resource.GetComponent<NetworkObject>();
        Assert.That(resourceNetworkObject, Is.Not.Null);
        resourceNetworkObject.Spawn();
        Type resourceType = Type.GetType("BaseResourceNew, Assembly-CSharp");
        Component ownerResource;
        yield return Until(() => remote.SpawnManager.SpawnedObjects.TryGetValue(
                resourceNetworkObject.NetworkObjectId, out NetworkObject mirror)
            && mirror != null && mirror.TryGetComponent(resourceType, out _), "remote wood resource replica");
        remote.SpawnManager.SpawnedObjects.TryGetValue(resourceNetworkObject.NetworkObjectId, out NetworkObject resourceMirror);
        ownerResource = resourceMirror.GetComponent(resourceType);
        MethodInfo damageFromPilot = resourceType.GetMethod("DamageReceivedFromPilot", PrivateInstance);
        MethodInfo serverDamageRequest = resourceType.GetMethod("RequestDamageServerRpc", PrivateInstance);
        Type surfaceEnum = Type.GetType("ActionImpactSurfaceType, Assembly-CSharp");
        int axeValue = (int)Enum.Parse(itemEnum, "Axe");
        serverDamageRequest.Invoke(ownerResource, new object[] { axeValue, 0f, true, contactPosition, default(ServerRpcParams) });
        yield return null;
        Assert.That(CountNamedAudio("Tool Progress Accent Audio"), Is.Zero,
            "A zero durability request cannot emit progress audio.");
        float axeDamage = (float)itemType.GetProperty("ResourceDamage").GetValue(axe);
        Component serverResource = resource.GetComponent(resourceType);
        PropertyInfo durability = resourceType.GetProperty("CurrentResourceDurability", PrivateInstance);
        float previousDurability = (float)durability.GetValue(serverResource);
        int committedProgressCount = 0;
        for (int strike = 0; strike < 16 && resourceNetworkObject != null && resourceNetworkObject.IsSpawned; strike++)
        {
            damageFromPilot.Invoke(ownerResource, new object[] { axe, axeDamage, ownerController, contactPosition });
            float previous = previousDurability;
            yield return Until(() => serverResource == null || !resourceNetworkObject.IsSpawned
                || (float)durability.GetValue(serverResource) < previous, "server durability commit");
            committedProgressCount++;
            if (serverResource != null && resourceNetworkObject.IsSpawned)
                previousDurability = (float)durability.GetValue(serverResource);
            yield return Until(() => CountNamedAudio("Tool Progress Accent Audio") == committedProgressCount * 2,
                "server accent delivered to actor and observer");
        }
        Assert.That(resourceNetworkObject == null || !resourceNetworkObject.IsSpawned, Is.True,
            "The authored Axe damage eventually destroys the real wooden log resource.");
        MethodInfo hostProgress = hostController.GetType().GetMethod("EmitPilotProgressAccentServer", PrivateInstance);
        hostProgress.Invoke(hostController, new[]
        {
            Enum.Parse(itemEnum, "Axe"), Enum.Parse(surfaceEnum, "Wood"), hostPlayer.transform.position
        });
        yield return Until(() => CountNamedAudio("Tool Progress Accent Audio") == committedProgressCount * 2 + 2,
            "host actor and remote observer receive the host progress accent");
        int cuesBeforeLateJoin = CountNamedAudio("Tool Progress Accent Audio");

        lateJoin = CreateManager("Tool audio late observer manager runtime", prefab, port);
        lateJoin.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = resourcePrefab });
        lateJoin.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = productPrefab });
        Assert.That(lateJoin.StartClient(), Is.True);
        lateJoin.SetSingleton();
        yield return Until(() => lateJoin.IsConnectedClient && host.ConnectedClientsIds.Count == 3,
            "late observer connection");
        Assert.That(CountNamedAudio("Tool Progress Accent Audio"), Is.EqualTo(cuesBeforeLateJoin),
            "A late observer receives no historical progress accent replay.");
        Assert.That(ownerPilot, Is.Not.Null);
        Assert.That(CountNamedAudio("Tool Whoosh Audio"), Is.EqualTo(2));
        Assert.That(CountNamedAudio("Tool Contact Audio"), Is.EqualTo(5));
    }

    [Test]
    public void RemoteWhooshUsesActorPositionAndSixMeterLinearFalloff()
    {
        MethodInfo play = pilotType.GetMethod("PlayRemoteWhoosh");
        Assert.That((bool)play.Invoke(pilot, new object[] { axe, new Vector3(3f, 4f, 5f) }), Is.True);
        GameObject sourceObject = GameObject.Find("Tool Whoosh Audio");
        Assert.That(sourceObject, Is.Not.Null);
        AudioSource source = sourceObject.GetComponent<AudioSource>();
        Assert.That(source.spatialBlend, Is.EqualTo(1f));
        Assert.That(source.rolloffMode, Is.EqualTo(AudioRolloffMode.Linear));
        Assert.That(source.minDistance, Is.EqualTo(1f));
        Assert.That(source.maxDistance, Is.EqualTo(6f));
        Assert.That(sourceObject.transform.position, Is.EqualTo(new Vector3(3f, 4f, 5f)));
    }

    [Test]
    public void ProgressAccentOnlyPlaysForTheCommittedToolMaterialPair()
    {
        MethodInfo play = pilotType.GetMethod("PlayProgressAccent");
        Type surfaceType = Type.GetType("ActionImpactSurfaceType, Assembly-CSharp");
        Assert.That(surfaceType, Is.Not.Null);
        object wood = Enum.Parse(surfaceType, "Wood");
        object metal = Enum.Parse(surfaceType, "Metal");

        Assert.That((bool)play.Invoke(pilot, new[] { axe, wood, Vector3.zero }), Is.True);
        Assert.That((bool)play.Invoke(pilot, new[] { axe, metal, Vector3.zero }), Is.False);
        Assert.That((bool)play.Invoke(pilot, new[] { hammer, wood, Vector3.zero }), Is.False);
        Assert.That((bool)play.Invoke(pilot, new[] { hammer, metal, Vector3.zero }), Is.True);
        Assert.That(GameObject.Find("Tool Progress Accent Audio"), Is.Not.Null);
    }

    private void SetItemType(ScriptableObject item, string value)
    {
        var serialized = new SerializedObject(item);
        serialized.FindProperty("itemType").enumValueIndex = Array.IndexOf(
            itemEnumType.GetEnumNames(), value);
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private void SetClips(SerializedObject serialized, string propertyName)
    {
        SerializedProperty clips = serialized.FindProperty(propertyName);
        clips.arraySize = 1;
        clips.GetArrayElementAtIndex(0).objectReferenceValue = clip;
    }

    private static void DestroyNamedAudio(string objectName)
    {
        foreach (GameObject found in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            if (found.name == objectName) UnityEngine.Object.DestroyImmediate(found);
    }

    private GameObject CreateNetworkPlayerPrefab()
    {
        networkPlayerPrefab = new GameObject("Tool audio loopback player prefab");
        networkRoots.Add(networkPlayerPrefab);
        NetworkObject networkObject = networkPlayerPrefab.AddComponent<NetworkObject>();
        typeof(NetworkObject).GetField("GlobalObjectIdHash", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .SetValue(networkObject, 0x54415532u);
        networkObject.SetSceneObjectStatus(false);
        Component input = networkPlayerPrefab.AddComponent(Type.GetType("PlayerInputNew, Assembly-CSharp"));
        ((Behaviour)input).enabled = false;
        Component inventory = networkPlayerPrefab.AddComponent(Type.GetType("PlayerInventory, Assembly-CSharp"));
        var catalog = Array.CreateInstance(itemType, 1);
        catalog.SetValue(axe, 0);
        var slots = Array.CreateInstance(itemType, 2);
        slots.SetValue(axe, 0);
        inventory.GetType().GetField("equippableItemCatalog", PrivateInstance).SetValue(inventory, catalog);
        inventory.GetType().GetField("inventoryItems", PrivateInstance).SetValue(inventory, slots);
        inventory.GetType().GetField("_currentInventoryOccupiedSlots", PrivateInstance).SetValue(inventory, 1);
        pilot = networkPlayerPrefab.AddComponent(pilotType);
        var serialized = new SerializedObject(pilot);
        SetClips(serialized, "axeWhooshes");
        SetClips(serialized, "hammerWhooshes");
        SetClips(serialized, "woodContacts");
        SetClips(serialized, "metalContacts");
        serialized.FindProperty("woodWorkAccent").objectReferenceValue = clip;
        serialized.FindProperty("nailWorkAccent").objectReferenceValue = clip;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        networkPlayerPrefab.AddComponent(Type.GetType("ActionImpactEffectSpawner, Assembly-CSharp"));
        Component controller = networkPlayerPrefab.AddComponent(Type.GetType("PlayerActionController, Assembly-CSharp"));
        Type controllerType = Type.GetType("PlayerActionController, Assembly-CSharp");
        controllerType.GetField("_toolActionAudioPilot", PrivateInstance)
            .SetValue(controller, pilot);
        return networkPlayerPrefab;
    }

    private NetworkManager CreateManager(string name, GameObject prefab, ushort port)
    {
        GameObject root = new GameObject(name);
        networkRoots.Add(root);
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
        using UdpClient socket = new UdpClient(0);
        return (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
    }

    private static int CountNamedAudio(string name)
    {
        int count = 0;
        foreach (GameObject found in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            if (found.name == name) count++;
        return count;
    }

    private static int CountAudioSources()
    {
        int count = 0;
        foreach (GameObject found in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            count += found.GetComponents<AudioSource>().Length;
        return count;
    }

    private static int CountNamed(string name) =>
        UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None).Count(found => found.name == name);
}
