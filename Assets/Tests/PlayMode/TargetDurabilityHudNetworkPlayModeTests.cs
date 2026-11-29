using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif

public sealed class TargetDurabilityHudNetworkPlayModeTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<GameObject> managerRoots = new();
    private readonly List<NetworkManager> managers = new();
    private NetworkManager priorSingleton;
    private NetworkManager host;
    private NetworkManager client;
    private NetworkManager lateJoin;

    [UnitySetUp]
    public IEnumerator CapturePriorSingleton()
    {
        priorSingleton = NetworkManager.Singleton;
        yield return null;
    }

    [UnityTest]
    public IEnumerator NetworkDurabilitySnapshotAndChangeReachCurrentAndLateJoiningHudOwners()
    {
#if !UNITY_EDITOR
        Assert.Ignore("This fixture loads the authored player and resource prefabs through AssetDatabase.");
        yield break;
#else
        if (priorSingleton != null && priorSingleton.IsListening)
            Assert.Ignore("The isolated durability replication test requires no pre-existing NGO session.");

        GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNew.prefab");
        GameObject woodPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Resources/WoodResource_prefab.prefab");
        GameObject bushPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Resources/ThornyBushResource.prefab");
        Assert.That(playerPrefab, Is.Not.Null);
        Assert.That(woodPrefab, Is.Not.Null);
        Assert.That(bushPrefab, Is.Not.Null);
        ushort port = ReservePort();
        host = CreateManager("Target durability host", playerPrefab, port);
        client = CreateManager("Target durability client", playerPrefab, port);
        RegisterResourcePrefabs(host, woodPrefab, bushPrefab);
        RegisterResourcePrefabs(client, woodPrefab, bushPrefab);
        Assert.That(host.StartHost(), Is.True);
        host.SetSingleton();
        yield return Until(() => host.LocalClient != null && host.LocalClient.PlayerObject != null, "host player spawn");
        Assert.That(client.StartClient(), Is.True);
        client.SetSingleton();
        yield return Until(() => client.IsConnectedClient && host.ConnectedClientsIds.Count == 2
            && client.LocalClient != null && client.LocalClient.PlayerObject != null, "client connection and player spawn");

        GameObject serverWood = UnityEngine.Object.Instantiate(woodPrefab, new Vector3(0f, 100f, 6f), Quaternion.identity);
        NetworkObject serverWoodObject = serverWood.GetComponent<NetworkObject>();
        Assert.That(serverWoodObject, Is.Not.Null);
        host.SetSingleton();
        serverWoodObject.Spawn();
        Component serverResource = GetResource(serverWood);
        Type resourceType = serverResource.GetType();
        string resourceName = ResourceName(serverResource);
        float maximum = ResourceMaximum(serverResource);
        ulong serverWoodId = serverWoodObject.NetworkObjectId;
        Assert.That(ReadCurrent(serverResource), Is.EqualTo(maximum));

        Component clientResource = null;
        yield return Until(() =>
        {
            clientResource = FindSpawnedResource(client, serverWoodObject.NetworkObjectId);
            return clientResource != null;
        }, "client resource spawn");
        yield return null;
        yield return null;

        NetworkObject hostPlayer = host.LocalClient.PlayerObject;
        NetworkObject clientPlayer = client.LocalClient.PlayerObject;
        Component hostHud = GetHud(hostPlayer.gameObject);
        Component clientHud = GetHud(clientPlayer.gameObject);
        host.SetSingleton();
        SetCurrentTarget(hostPlayer.gameObject, serverResource);
        EvaluateHud(hostHud);
        client.SetSingleton();
        SetCurrentTarget(clientPlayer.gameObject, clientResource);
        EvaluateHud(clientHud);
        AssertHud(hostHud, resourceName, Format(maximum) + " / " + Format(maximum), 1f);
        AssertHud(clientHud, resourceName, Format(maximum) + " / " + Format(maximum), 1f);

        Type toolType = Type.GetType("EquippableItemType, Assembly-CSharp");
        object axe = Enum.Parse(toolType, "Axe");
        host.SetSingleton();
        bool damaged = (bool)resourceType.GetMethod("TryDamageFromNpc").Invoke(serverResource, new[] { axe, (object)5f });
        Assert.That(damaged, Is.True, "The server applies a normal recipe-valid durability change.");
        float expectedCurrent = maximum - 5f;
        yield return Until(() => Math.Abs(ReadCurrent(clientResource) - expectedCurrent) < 0.001f,
            "client durability replication");
        host.SetSingleton();
        SetCurrentTarget(hostPlayer.gameObject, serverResource);
        EvaluateHud(hostHud);
        client.SetSingleton();
        SetCurrentTarget(clientPlayer.gameObject, clientResource);
        EvaluateHud(clientHud);
        AssertHud(hostHud, resourceName, Format(expectedCurrent) + " / " + Format(maximum), expectedCurrent / maximum);
        AssertHud(clientHud, resourceName, Format(expectedCurrent) + " / " + Format(maximum), expectedCurrent / maximum);

        lateJoin = CreateManager("Target durability late join", playerPrefab, port);
        RegisterResourcePrefabs(lateJoin, woodPrefab, bushPrefab);
        Assert.That(lateJoin.StartClient(), Is.True);
        lateJoin.SetSingleton();
        yield return Until(() => lateJoin.IsConnectedClient && host.ConnectedClientsIds.Count == 3
            && lateJoin.LocalClient != null && lateJoin.LocalClient.PlayerObject != null, "late join player spawn");
        Component lateResource = null;
        yield return Until(() =>
        {
            lateResource = FindSpawnedResource(lateJoin, serverWoodObject.NetworkObjectId);
            return lateResource != null && Math.Abs(ReadCurrent(lateResource) - expectedCurrent) < 0.001f;
        }, "late-join durability snapshot");
        NetworkObject latePlayer = lateJoin.LocalClient.PlayerObject;
        Component lateHud = GetHud(latePlayer.gameObject);
        lateJoin.SetSingleton();
        SetCurrentTarget(latePlayer.gameObject, lateResource);
        EvaluateHud(lateHud);
        AssertHud(lateHud, resourceName, Format(expectedCurrent) + " / " + Format(maximum), expectedCurrent / maximum);

        host.SetSingleton();
        GameObject serverBush = UnityEngine.Object.Instantiate(bushPrefab, new Vector3(0f, 100f, 8f), Quaternion.identity);
        NetworkObject serverBushObject = serverBush.GetComponent<NetworkObject>();
        serverBushObject.Spawn();
        Component lateBush = null;
        yield return Until(() =>
        {
            lateBush = FindSpawnedResource(lateJoin, serverBushObject.NetworkObjectId);
            return lateBush != null;
        }, "late-join bush spawn");
        lateJoin.SetSingleton();
        SetCurrentTarget(latePlayer.gameObject, lateBush);
        EvaluateHud(lateHud);
        AssertHud(lateHud, ResourceName(lateBush), Format(ResourceMaximum(lateBush)) + " / " + Format(ResourceMaximum(lateBush)), 1f);

        host.SetSingleton();
        SetCurrentTarget(hostPlayer.gameObject, serverResource);
        client.SetSingleton();
        SetCurrentTarget(clientPlayer.gameObject, clientResource);
        lateJoin.SetSingleton();
        SetCurrentTarget(latePlayer.gameObject, lateResource);
        serverWoodObject.Despawn(true);
        yield return Until(() => FindSpawnedResource(client, serverWoodId) == null
            && FindSpawnedResource(lateJoin, serverWoodId) == null, "resource despawn on observers");
        host.SetSingleton();
        EvaluateHud(hostHud);
        client.SetSingleton();
        EvaluateHud(clientHud);
        lateJoin.SetSingleton();
        EvaluateHud(lateHud);
        Assert.That(GetTargetRoot(hostHud).activeInHierarchy, Is.False, "Host HUD clears its despawned target.");
        Assert.That(GetTargetRoot(clientHud).activeInHierarchy, Is.False, "Current client HUD clears its despawned target.");
        Assert.That(GetTargetRoot(lateHud).activeInHierarchy, Is.False, "Late-joining client HUD clears its despawned target.");
#endif
    }

    private NetworkManager CreateManager(string name, GameObject playerPrefab, ushort port)
    {
        GameObject root = new(name);
        managerRoots.Add(root);
        UnityTransport transport = root.AddComponent<UnityTransport>();
        transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
        NetworkManager manager = root.AddComponent<NetworkManager>();
        manager.NetworkConfig = new NetworkConfig
        {
            NetworkTransport = transport,
            PlayerPrefab = playerPrefab,
            EnableSceneManagement = false
        };
        managers.Add(manager);
        return manager;
    }

    private static void RegisterResourcePrefabs(NetworkManager manager, GameObject wood, GameObject bush)
    {
        manager.AddNetworkPrefab(wood);
        manager.AddNetworkPrefab(bush);
    }

    private static Component GetResource(GameObject target) => target.GetComponent(Type.GetType("BaseResourceNew, Assembly-CSharp"));
    private static Component GetHud(GameObject player) => player.GetComponentInChildren(Type.GetType("LookingAtComponentUI, Assembly-CSharp"), true);

    private static Component FindSpawnedResource(NetworkManager manager, ulong networkObjectId)
    {
        if (manager == null || manager.SpawnManager == null
            || !manager.SpawnManager.SpawnedObjects.TryGetValue(networkObjectId, out NetworkObject networkObject)) return null;
        return GetResource(networkObject.gameObject);
    }

    private static void SetCurrentTarget(GameObject player, Component target)
    {
        Component interaction = player.GetComponent(Type.GetType("PlayerInteractionNew, Assembly-CSharp"));
        interaction.GetType().GetMethod("SetCurrentTarget", PrivateInstance).Invoke(interaction, new object[] { target });
    }

    private static void EvaluateHud(Component hud) => hud.GetType().GetMethod("LateUpdate", PrivateInstance).Invoke(hud, null);

    private static void AssertHud(Component hud, string expectedName, string expectedValue, float expectedFill)
    {
        GameObject root = GetTargetRoot(hud);
        Component name = (Component)hud.GetType().GetField("targetDurabilityNameText", PrivateInstance).GetValue(hud);
        Component value = (Component)hud.GetType().GetField("targetDurabilityValueText", PrivateInstance).GetValue(hud);
        UnityEngine.UI.Image fill = (UnityEngine.UI.Image)hud.GetType().GetField("targetDurabilityFill", PrivateInstance).GetValue(hud);
        Assert.That(root.activeSelf, Is.True);
        Assert.That(ReadText(name), Is.EqualTo(expectedName));
        Assert.That(ReadText(value), Is.EqualTo(expectedValue));
        Assert.That(fill.fillAmount, Is.EqualTo(expectedFill).Within(0.00001f));
    }

    private static GameObject GetTargetRoot(Component hud) =>
        (GameObject)hud.GetType().GetField("targetDurabilityRoot", PrivateInstance).GetValue(hud);

    private static string ResourceName(Component resource)
    {
        object profile = resource.GetType().GetMethod("GetBaseResourceSO").Invoke(resource, null);
        return (string)profile.GetType().GetField("resourceName").GetValue(profile);
    }

    private static float ResourceMaximum(Component resource)
    {
        object profile = resource.GetType().GetMethod("GetBaseResourceSO").Invoke(resource, null);
        return (float)profile.GetType().GetField("resourceDurability").GetValue(profile);
    }

    private static float ReadCurrent(Component resource) =>
        (float)resource.GetType().GetProperty("CurrentResourceDurability", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(resource);

    private static string ReadText(Component text) => (string)text.GetType().GetProperty("text").GetValue(text);

    private static string Format(float value) => value > 0f && value < 1f ? "<1" : Mathf.RoundToInt(value).ToString();

    private static ushort ReservePort()
    {
        using UdpClient socket = new UdpClient(0);
        return (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
    }

    private static IEnumerator Until(Func<bool> predicate, string label)
    {
        float deadline = Time.realtimeSinceStartup + 20f;
        while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(predicate(), Is.True, "Timed out waiting for " + label + ".");
    }

    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        for (int i = managers.Count - 1; i >= 0; i--)
            if (managers[i] != null && managers[i].IsListening) managers[i].Shutdown(true);
        yield return null;
        foreach (NetworkManager manager in managers)
            if (manager != null && (manager.IsListening || manager.ShutdownInProgress))
                yield return Until(() => !manager.IsListening && !manager.ShutdownInProgress, "network shutdown");
        for (int i = managers.Count - 1; i >= 0; i--)
            if (managers[i] != null) managers[i].SetSingleton();
        foreach (GameObject root in managerRoots) if (root != null) UnityEngine.Object.Destroy(root);
        yield return null;
        if (priorSingleton != null) priorSingleton.SetSingleton();
        else typeof(NetworkManager).GetMethod("ResetSingleton", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, null);
        managers.Clear();
        managerRoots.Clear();
        host = null;
        client = null;
        lateJoin = null;
    }
}
