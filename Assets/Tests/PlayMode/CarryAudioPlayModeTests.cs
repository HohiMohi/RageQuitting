using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;

public sealed class CarryAudioPlayModeTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string LogProfilePath = "Assets/ScriptableObjectAssets/New/WoodenLogCarryAudio.asset";
    private const string PanelProfilePath = "Assets/ScriptableObjectAssets/New/WoodenDeckPanelCarryAudio.asset";
    private readonly List<NetworkManager> managers = new List<NetworkManager>();
    private NetworkManager previousSingleton;
    private NetworkManager host;
    private NetworkManager remote;
    private NetworkManager lateJoin;
    private GameObject emitterPrefab;
    private GameObject playerPrefab;
    private Keyboard syntheticKeyboard;
    private readonly List<GameObject> runtimeFixtures = new List<GameObject>();
    private readonly Dictionary<Collider, bool> isolatedColliders = new Dictionary<Collider, bool>();
    private void IsolateColliders(GameObject root)
    {
        foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
        { 
            if (!isolatedColliders.ContainsKey(collider)) isolatedColliders.Add(collider, collider.enabled);
            collider.enabled = false;
        }
    }

    [Test]
    public void PilotProfilesReferenceTheApprovedCuesAndThresholds()
    {
        ScriptableObject log = AssetDatabase.LoadAssetAtPath<ScriptableObject>(LogProfilePath);
        ScriptableObject panel = AssetDatabase.LoadAssetAtPath<ScriptableObject>(PanelProfilePath);
        Assert.That(log, Is.Not.Null);
        Assert.That(panel, Is.Not.Null);
        Assert.That(((AudioClip)Read(log, "PickupClip")).name, Is.EqualTo("DAEDAL_Whoosh_027_Deep_0.3s_Center_Strike"));
        Assert.That(((AudioClip)Read(log, "ImpactClip")).name, Is.EqualTo("impact-wood-medium-000-c1b92218"));
        Assert.That(((AudioClip)Read(panel, "PickupClip")).name, Is.EqualTo("DAEDAL_Whoosh_063_Soft_0.3s_Center_Strike"));
        Assert.That(((AudioClip)Read(panel, "ImpactClip")).name, Is.EqualTo("impact-wood-medium-002-071663b6"));
        Assert.That(((AudioClip)Read(panel, "PlacementClip")).name, Is.EqualTo("impact-wood-light-000-ebe33593"));
        Assert.That((float)Read(log, "ImpactMinSpeed"), Is.EqualTo(0.7f).Within(0.001f));
        Assert.That((float)Invoke(log, "GetImpactGain", 0.7f), Is.EqualTo(0.25f).Within(0.001f));
        Assert.That((float)Invoke(log, "GetImpactGain", 5f), Is.EqualTo(0.9f).Within(0.001f));
        Assert.That((float)Read(log, "MinDistance"), Is.EqualTo(1f));
        Assert.That((float)Read(log, "MaxDistance"), Is.EqualTo(12f));
    }

    [Test]
    public void PickupAndPlacementPlayDetachedSpatialOneShotsAtTheirConfirmedPositions()
    {
        Type emitterType = Type.GetType("CarryAudioEmitter, Assembly-CSharp");
        ScriptableObject profile = AssetDatabase.LoadAssetAtPath<ScriptableObject>(PanelProfilePath);
        var owner = new GameObject("Carry audio cue test owner");
        Component emitter = owner.AddComponent(emitterType);
        SetField(emitter, "profile", profile);
        Vector3 placement = new Vector3(40f, 3f, -8f);
        try
        {
            int before = CountOneShots();
            Invoke(emitter, "PlayPickup");
            Assert.That(CountOneShots(), Is.EqualTo(before + 1));
            Invoke(emitter, "PlayPlacement", placement);
            Assert.That(CountOneShots(), Is.EqualTo(before + 2));

            AudioSource pickup = FindOneShotAt(owner.transform.position);
            AudioSource placed = FindOneShotAt(placement);
            Assert.That(pickup, Is.Not.Null);
            Assert.That(placed, Is.Not.Null);
            Assert.That(pickup.transform.parent, Is.Null);
            Assert.That(pickup.spatialBlend, Is.EqualTo(1f));
            Assert.That(pickup.rolloffMode, Is.EqualTo(AudioRolloffMode.Linear));
            Assert.That(pickup.minDistance, Is.EqualTo(1f));
            Assert.That(pickup.maxDistance, Is.EqualTo(12f));
            Assert.That(placed.volume, Is.EqualTo(0.25f).Within(0.001f));
        }
        finally
        {
            foreach (GameObject source in FindOneShotObjects()) UnityEngine.Object.DestroyImmediate(source);
            UnityEngine.Object.DestroyImmediate(owner);
        }
    }

    [UnityTest]
    public IEnumerator SameReleaseSurvivesAWeakWallContactThenConsumesOneStrongWallContact()
    {
        Type emitterType = Type.GetType("CarryAudioEmitter, Assembly-CSharp");
        ScriptableObject profile = AssetDatabase.LoadAssetAtPath<ScriptableObject>(LogProfilePath);
        Vector3 origin = new Vector3(900f, 30f, 900f);
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = "Carry audio impact test wall";
        wall.transform.position = origin;
        wall.transform.localScale = new Vector3(0.5f, 10f, 20f);
        var strongWall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        strongWall.name = "Carry audio strong impact test wall";
        strongWall.transform.position = origin + Vector3.left * 2f;
        strongWall.transform.localScale = new Vector3(0.5f, 10f, 20f);
        var bodyObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bodyObject.name = "Carry audio impact test body";
        bodyObject.transform.position = origin + Vector3.right * 0.76f;
        Rigidbody body = bodyObject.AddComponent<Rigidbody>();
        body.useGravity = false;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        Component emitter = bodyObject.AddComponent(emitterType);
        SetField(emitter, "profile", profile);
        try
        {
            int before = CountOneShots();
            body.linearVelocity = Vector3.left * 0.3f + Vector3.forward * 3f;
            Invoke(emitter, "ArmImpact");
            for (int i = 0; i < 10 && Mathf.Abs(body.linearVelocity.x) > 0.05f; i++)
                yield return new WaitForFixedUpdate();
            Assert.That(body.linearVelocity.x, Is.EqualTo(0f).Within(0.05f),
                "The weak contact must actually reach the first wall and remove its normal velocity.");
            Assert.That(body.linearVelocity.z, Is.GreaterThan(2.5f),
                "Tangential motion keeps this release awake while the weak contact remains below threshold.");
            Assert.That((bool)ReadField(emitter, "impactPending"), Is.True,
                "A weak wall contact while the object is still moving must leave this release armed.");
            Assert.That(CountOneShots(), Is.EqualTo(before));

            // Use another wall so the strong collision is an unambiguous new contact pair.
            body.position = origin + Vector3.left * 1.24f;
            body.linearVelocity = Vector3.left * 5f + Vector3.forward * 3f;
            body.WakeUp();
            Physics.SyncTransforms();
            for (int i = 0; i < 30 && CountOneShots() == before; i++)
                yield return new WaitForFixedUpdate();
            Assert.That(CountOneShots(), Is.EqualTo(before + 1));
            AudioClip impactClip = (AudioClip)Read(profile, "ImpactClip");
            AudioSource[] impactSources = SourcesForClip(impactClip);
            Assert.That(impactSources.Length, Is.EqualTo(1));
            AudioSource impact = impactSources[0];
            Assert.That(impact, Is.Not.Null);
            Vector3 contact = impact.transform.position;
            Assert.That(contact.x, Is.EqualTo(strongWall.transform.position.x + 0.25f).Within(0.02f),
                "The one-shot position lies on the strong wall face.");
            Assert.That(Mathf.Abs(contact.y - origin.y), Is.LessThanOrEqualTo(0.51f));
            Assert.That(Mathf.Abs(contact.z - origin.z), Is.LessThanOrEqualTo(0.51f));
            Assert.That(impact.volume, Is.EqualTo(0.9f).Within(0.02f));
            Assert.That((bool)ReadField(emitter, "impactPending"), Is.False);
            for (int i = 0; i < 12; i++) yield return new WaitForFixedUpdate();
            Assert.That(CountOneShots(), Is.EqualTo(before + 1), "Later wall contacts cannot replay the consumed release.");
        }
        finally
        {
            Invoke(emitter, "CancelPendingImpact");
            foreach (GameObject source in FindOneShotObjects()) UnityEngine.Object.DestroyImmediate(source);
            UnityEngine.Object.DestroyImmediate(bodyObject);
            UnityEngine.Object.DestroyImmediate(wall);
            UnityEngine.Object.DestroyImmediate(strongWall);
        }
    }

    [UnityTest]
    public IEnumerator NetworkPickupCuePlaysForConnectedPeersWithoutClientOriginOrLateJoinReplay()
    {
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            Assert.Ignore("The carry audio loopback test needs no pre-existing network session.");
        previousSingleton = NetworkManager.Singleton;
        DestroySources();
        Type emitterType = Type.GetType("CarryAudioEmitter, Assembly-CSharp");
        ScriptableObject profile = AssetDatabase.LoadAssetAtPath<ScriptableObject>(LogProfilePath);
        AudioClip pickup = (AudioClip)Read(profile, "PickupClip");
        emitterPrefab = new GameObject("Carry audio network emitter prefab");
        NetworkObject networkObject = emitterPrefab.AddComponent<NetworkObject>();
        typeof(NetworkObject).GetField("GlobalObjectIdHash", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .SetValue(networkObject, 0x43415259u);
        networkObject.SetSceneObjectStatus(false);
        Component prefabEmitter = emitterPrefab.AddComponent(emitterType);
        SetField(prefabEmitter, "profile", profile);

        ushort port = ReservePort();
        host = CreateManager("Carry audio host", port);
        Assert.That(host.StartHost(), Is.True);
        host.SetSingleton();
        yield return Until(() => host.LocalClient?.PlayerObject != null, "host emitter spawn");

        remote = CreateManager("Carry audio remote", port);
        Assert.That(remote.StartClient(), Is.True);
        remote.SetSingleton();
        yield return Until(() => remote.IsConnectedClient && remote.LocalClient?.PlayerObject != null
            && host.ConnectedClientsIds.Count == 2, "remote emitter spawn");
        host.SetSingleton();

        Component hostEmitter = host.LocalClient.PlayerObject.GetComponent(emitterType);
        Assert.That(hostEmitter, Is.Not.Null);
        Invoke(hostEmitter, "PlayPickup");
        yield return Until(() => CountClip(pickup) == 2, "pickup cue on host and connected client");
        Assert.That(CountClip(pickup), Is.EqualTo(2), "The server's event plays once on the host and observer.");

        Component remoteEmitter = remote.LocalClient.PlayerObject.GetComponent(emitterType);
        Invoke(remoteEmitter, "PlayPickup");
        yield return null;
        Assert.That(CountClip(pickup), Is.EqualTo(2), "A client cannot originate a network carry cue.");

        int sourceCountBeforeLateJoin = CountOneShots();
        lateJoin = CreateManager("Carry audio late join", port);
        Assert.That(lateJoin.StartClient(), Is.True);
        lateJoin.SetSingleton();
        yield return Until(() => lateJoin.IsConnectedClient && lateJoin.LocalClient?.PlayerObject != null
            && host.ConnectedClientsIds.Count == 3, "late observer spawn");
        yield return null;
        Assert.That(CountOneShots(), Is.LessThanOrEqualTo(sourceCountBeforeLateJoin),
            "Transient pickup cues do not create an additional source for a late observer.");
    }

    [UnityTest]
    public IEnumerator ActualPilotPrefabsUseNetworkPickupDropAndConfirmedPanelPlacementAudio()
    {
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            Assert.Ignore("The carry audio pilot integration test needs no pre-existing network session.");
        previousSingleton = NetworkManager.Singleton;
        DestroySources();
        GameObject logPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Resources/WoodenLogResource_prefab.prefab");
        GameObject panelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/BridgeComponents/WoodenDeckPanelMountable.prefab");
        Assert.That(logPrefab, Is.Not.Null);
        Assert.That(panelPrefab, Is.Not.Null);
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        runtimeFixtures.Add(floor);
        floor.name = "Carry audio integration floor";
        floor.transform.position = new Vector3(700f, -0.5f, 700f);
        floor.transform.localScale = new Vector3(20f, 1f, 20f);

        playerPrefab = CreatePlacementPlayerPrefab();
        ushort port = ReservePort();
        host = CreateManager("Carry audio pilot host", port, playerPrefab, logPrefab, panelPrefab);
        Assert.That(host.StartHost(), Is.True);
        host.SetSingleton();
        yield return Until(() => host.LocalClient?.PlayerObject != null, "pilot host player");
        remote = CreateManager("Carry audio pilot remote", port, playerPrefab, logPrefab, panelPrefab);
        Assert.That(remote.StartClient(), Is.True);
        remote.SetSingleton();
        yield return Until(() => remote.IsConnectedClient && remote.LocalClient?.PlayerObject != null
            && host.ConnectedClientsIds.Count == 2, "pilot remote player");
        host.LocalClient.PlayerObject.transform.position = new Vector3(699f, 0f, 700f);
        remote.LocalClient.PlayerObject.transform.position = new Vector3(701f, 0f, 700f);
        host.ConnectedClients[remote.LocalClientId].PlayerObject.transform.position = new Vector3(701f, 0f, 700f);

        Type interactionType = Type.GetType("PlayerInteractionNew, Assembly-CSharp");
        Type resourceType = Type.GetType("BaseResourceNew, Assembly-CSharp");
        Type bridgeType = Type.GetType("MountableBridgeComponent, Assembly-CSharp");
        Type inputType = Type.GetType("PlayerInputNew, Assembly-CSharp");
        Type controllerType = Type.GetType("PlayerSingleCarryPlacementController, Assembly-CSharp");
        Type previewType = Type.GetType("PlayerSingleCarryPlacementNetworkPreview, Assembly-CSharp");
        Component interaction = remote.LocalClient.PlayerObject.GetComponent(interactionType);
        AudioClip logPickup = (AudioClip)Read(AssetDatabase.LoadAssetAtPath<ScriptableObject>(LogProfilePath), "PickupClip");
        AudioClip logImpact = (AudioClip)Read(AssetDatabase.LoadAssetAtPath<ScriptableObject>(LogProfilePath), "ImpactClip");
        AudioClip panelPickup = (AudioClip)Read(AssetDatabase.LoadAssetAtPath<ScriptableObject>(PanelProfilePath), "PickupClip");
        AudioClip panelImpact = (AudioClip)Read(AssetDatabase.LoadAssetAtPath<ScriptableObject>(PanelProfilePath), "ImpactClip");
        AudioClip panelPlacement = (AudioClip)Read(AssetDatabase.LoadAssetAtPath<ScriptableObject>(PanelProfilePath), "PlacementClip");

        GameObject log = UnityEngine.Object.Instantiate(logPrefab);
        runtimeFixtures.Add(log);
        log.name = "Actual Wooden Log audio integration instance";
        log.transform.position = new Vector3(700f, 3f, 700f);
        NetworkObject logObject = log.GetComponent<NetworkObject>();
        logObject.SetSceneObjectStatus(false);
        host.SetSingleton();
        logObject.Spawn();
        yield return Until(() => Find(remote, logObject.NetworkObjectId) != null, "actual log prefab mirror");
        remote.SetSingleton();
        resourceType.GetMethod("PickedUp").Invoke(Find(remote, logObject.NetworkObjectId).GetComponent(resourceType),
            new object[] { remote.LocalClient.PlayerObject.transform });
        yield return Until(() => (int)resourceType.GetMethod("GetCurrentHolderCount", PrivateInstance)
            .Invoke(log.GetComponent(resourceType), null) == 1, "server accepts actual remote log pickup");
        yield return Until(() => interactionType.GetMethod("GetPickedUpGameObject").Invoke(interaction, null)
            == Find(remote, logObject.NetworkObjectId).gameObject, "remote holder bookkeeping receives actual pickup");
        yield return Until(() => CountClip(logPickup) == 2, "log pickup source reaches both peers");
        AssertPlayingCue(logPickup, 2, "Wooden Log pickup");
        SetCollidersEnabled(Find(remote, logObject.NetworkObjectId).gameObject, false);

        host.SetSingleton();
        GameObject hostLog = Find(host, logObject.NetworkObjectId).gameObject;
        Type holderCountMethodType = hostLog.GetComponent(resourceType).GetType();
        int sourcesBeforeSecondHolder = CountOneShots();
        holderCountMethodType.GetMethod("PickedUp").Invoke(hostLog.GetComponent(resourceType),
            new object[] { host.LocalClient.PlayerObject.transform });
        yield return Until(() => (int)holderCountMethodType.GetMethod("GetCurrentHolderCount", PrivateInstance)
            .Invoke(hostLog.GetComponent(resourceType), null) == 2, "second shared log holder");
        yield return null;
        Assert.That(CountOneShots(), Is.LessThanOrEqualTo(sourcesBeforeSecondHolder),
            "A later holder adds no duplicate pickup source.");
        Component hostInteraction = host.LocalClient.PlayerObject.GetComponent(interactionType);
        Assert.That((bool)interactionType.GetMethod("DropObject").Invoke(hostInteraction, null), Is.True);
        yield return new WaitForFixedUpdate();
        Assert.That(CountClip(logImpact), Is.Zero, "A nonfinal shared holder release does not arm a landing cue.");

        remote.LocalClient.PlayerObject.transform.position = new Vector3(701f, 0f, 700f);
        remote.SetSingleton();
        Assert.That((bool)interactionType.GetMethod("DropObject").Invoke(interaction, null), Is.True,
            "The remote final holder uses the real DropObject release route.");
        yield return Until(() => CountClip(logImpact) == 2, "real log impact cue on host and remote");
        AssertPlayingCue(logImpact, 2, "Wooden Log impact");
        for (int i = 0; i < 10; i++) yield return new WaitForFixedUpdate();
        Assert.That(CountClip(logImpact), Is.LessThanOrEqualTo(2), "Subsequent contacts cannot create another landing source.");
        host.SetSingleton();
        logObject.Despawn(true);
        yield return Until(() => Find(remote, logObject.NetworkObjectId) == null, "log removal before panel placement geometry");

        Transform aimAnchor = (Transform)interactionType.GetProperty("SingleCarryPlacementAimAnchor").GetValue(interaction);
        Vector3 target = aimAnchor.position + aimAnchor.forward * 1.25f;
        Physics.SyncTransforms();
        GameObject cameraObject = new GameObject("Carry audio F placement test camera");
        runtimeFixtures.Add(cameraObject);
        cameraObject.transform.SetParent(aimAnchor, false);
        cameraObject.transform.localPosition = Vector3.zero;
        cameraObject.transform.localRotation = Quaternion.Euler(40f, 90f, 0f);
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.nearClipPlane = 0.2f;
        interactionType.GetMethod("SetAimCamera").Invoke(interaction, new object[] { camera });
        ((Behaviour)remote.LocalClient.PlayerObject.GetComponent(inputType)).enabled = true;
        syntheticKeyboard = InputSystem.AddDevice<Keyboard>();

        GameObject panel = UnityEngine.Object.Instantiate(panelPrefab);
        runtimeFixtures.Add(panel);
        panel.name = "Actual Wooden Deck Panel audio integration instance";
        panel.transform.position = new Vector3(710f, 4f, 710f);
        NetworkObject panelObject = panel.GetComponent<NetworkObject>();
        panelObject.SetSceneObjectStatus(false);
        host.SetSingleton();
        panelObject.Spawn();
        yield return Until(() => Find(remote, panelObject.NetworkObjectId) != null, "actual panel prefab mirror");
        remote.SetSingleton();
        bridgeType.GetMethod("PickedUp").Invoke(Find(remote, panelObject.NetworkObjectId).GetComponent(bridgeType),
            new object[] { remote.LocalClient.PlayerObject.transform });
        yield return Until(() => CountClip(panelPickup) == 2
            && interactionType.GetMethod("GetPickedUpGameObject").Invoke(interaction, null) == Find(remote, panelObject.NetworkObjectId).gameObject,
            "remote real panel pickup and peer cues");
        AssertPlayingCue(panelPickup, 2, "Wooden Deck Panel pickup");
        SetCollidersEnabled(Find(remote, panelObject.NetworkObjectId).gameObject, false);

        Assert.That((bool)interactionType.GetMethod("DropObject").Invoke(interaction, null), Is.True,
            "The real physical panel follows its normal network throw/drop request route.");
        SetCollidersEnabled(Find(remote, panelObject.NetworkObjectId).gameObject, false);
        yield return Until(() => CountClip(panelImpact) == 2, "real panel throw contact on host and remote");
        AssertPlayingCue(panelImpact, 2, "Wooden Deck Panel physical impact");
        float cueExpiration = Mathf.Max(logPickup.length, logImpact.length, panelPickup.length, panelImpact.length) + 0.4f;
        yield return new WaitForSeconds(cueExpiration);

        var mappedFloor = floor.AddComponent(Type.GetType("FootstepSurfaceOverride, Assembly-CSharp"));
        var resolverData = new SerializedObject(AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/ScriptableObjectAssets/New/CarryImpactSurfaceResolver.asset"));
        var mappedData = new SerializedObject(mappedFloor);
        mappedData.FindProperty("profile").objectReferenceValue = resolverData.FindProperty("roadSurface").objectReferenceValue;
        mappedData.ApplyModifiedPropertiesWithoutUndo();

        remote.SetSingleton();
        bridgeType.GetMethod("PickedUp").Invoke(Find(remote, panelObject.NetworkObjectId).GetComponent(bridgeType),
            new object[] { remote.LocalClient.PlayerObject.transform });
        yield return Until(() => CountClip(panelPickup) == 2
            && interactionType.GetMethod("GetPickedUpGameObject").Invoke(interaction, null) == Find(remote, panelObject.NetworkObjectId).gameObject,
            "panel is picked up again for the actual F placement path");
        AssertPlayingCue(panelPickup, 2, "Wooden Deck Panel repickup");
        SetCollidersEnabled(Find(remote, panelObject.NetworkObjectId).gameObject, true);
        var remotePose = Find(remote, panelObject.NetworkObjectId).gameObject.AddComponent<CarryPlacementPoseFixture>();
        var hostPose = Find(host, panelObject.NetworkObjectId).gameObject.AddComponent<CarryPlacementPoseFixture>();
        remotePose.Position = hostPose.Position = new Vector3(698f, 1.5f, 698f);
        yield return null;


        remote.LocalClient.PlayerObject.transform.position = new Vector3(701f, 0f, 700f);
        host.ConnectedClients[remote.LocalClientId].PlayerObject.transform.position = new Vector3(701f, 0f, 700f);
        float anchorSyncDeadline = Time.realtimeSinceStartup + 5f;
        while (Vector3.Distance(remote.LocalClient.PlayerObject.transform.position,
                   host.ConnectedClients[remote.LocalClientId].PlayerObject.transform.position) > 0.03f
               && Time.realtimeSinceStartup < anchorSyncDeadline)
            yield return null;

        Component ownerPreview = remote.LocalClient.PlayerObject.GetComponent(previewType);
        Assert.That(ReadField(ownerPreview, "placementDistance"), Is.EqualTo(2f),
            "The test exercises the authored default placement distance.");
        ((Behaviour)remote.LocalClient.PlayerObject.GetComponent(inputType)).enabled = true;

        PressKey(Key.F);
        Component controller = remote.LocalClient.PlayerObject.GetComponent(controllerType);
        yield return Until(() => (bool)controllerType.GetProperty("IsActive").GetValue(controller), "remote F placement preview");
        yield return null;
        Assert.That((bool)controllerType.GetProperty("IsCurrentPlacementValid").GetValue(controller), Is.True,
            $"The actual panel F preview must be valid at the test floor. active={controllerType.GetProperty("IsActive").GetValue(controller)}, "
            + $"geometry={controllerType.GetProperty("LastGeometryStatus").GetValue(controller)}, "
            + $"validation={DescribeValidation(controllerType.GetProperty("LastValidation").GetValue(controller))}, "
            + $"player={remote.LocalClient.PlayerObject.transform.position}, anchor={aimAnchor.position}, "
            + $"camera={camera.transform.position}/{camera.transform.forward}, target={target}, floorTop={floor.transform.position + Vector3.up * 0.5f}, "
            + $"panel={Find(remote, panelObject.NetworkObjectId).transform.position}.");
        object previewPose = ReadField(controller, "lastRenderedPose");
        Vector3 confirmedPosition = (Vector3)Read(previewPose, "Position");
        PressKey(Key.E);
        UnityEngine.Object.DestroyImmediate(remotePose);
        UnityEngine.Object.DestroyImmediate(hostPose);
        Component preview = remote.LocalClient.PlayerObject.GetComponent(previewType);
        yield return Until(() => (ulong)previewType.GetProperty("LastCompletedPlacementRequestId").GetValue(preview) > 0,
            "real panel F/E placement request result");
        Assert.That(previewType.GetProperty("LastPlacementResult").GetValue(preview).ToString(), Is.EqualTo("Accepted"));
        yield return Until(() => CountClip(panelPlacement) == 2, "committed panel F cue on both peers");
        AssertPlayingCue(panelPlacement, 2, "Wooden Deck Panel F placement");
        foreach (AudioSource source in SourcesForClip(panelPlacement))
            Assert.That(Vector3.Distance(source.transform.position, confirmedPosition), Is.LessThan(0.01f),
                "Placement cues use the confirmed F preview pose; the authoritative server accepted this static world placement.");
        for (int i = 0; i < 12; i++) yield return new WaitForFixedUpdate();
        Assert.That(CountClip(panelImpact), Is.Zero, "A committed F placement does not later play a landing cue.");
        var panelData = new SerializedObject(AssetDatabase.LoadAssetAtPath<ScriptableObject>(PanelProfilePath));
        foreach (string field in new[] { "woodImpactClip", "soilImpactClip", "stoneImpactClip" })
            Assert.That(CountClip((AudioClip)panelData.FindProperty(field).objectReferenceValue), Is.Zero,
                "F placement on mapped support remains quiet.");
        Assert.That(CountClip(panelPlacement), Is.LessThanOrEqualTo(2), "Placement has no repeated source after contact settles.");
    }

    [Test]
    public void SurfaceProfilesAndFallbacksResolveWithoutChangingToolSettings()
    {
        var resolver = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/ScriptableObjectAssets/New/CarryImpactSurfaceResolver.asset");
        var data = new SerializedObject(resolver);
        var settings = new SerializedObject(data.FindProperty("footstepSettings").objectReferenceValue);
        var surfaces = new[]
        {
            data.FindProperty("woodSurface").objectReferenceValue,
            settings.FindProperty("soil").objectReferenceValue,
            data.FindProperty("roadSurface").objectReferenceValue,
            settings.FindProperty("looseSoil").objectReferenceValue
        };
        Type resolverType = resolver.GetType();
        var resolve = resolverType.GetMethod("Resolve", new[] { typeof(Collider), typeof(Vector3) });
        var overrideType = Type.GetType("FootstepSurfaceOverride, Assembly-CSharp");
        var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            var surface = root.AddComponent(overrideType);
            string[] expected = { "Wood", "Soil", "Stone", "Soil" };
            for (int i = 0; i < surfaces.Length; i++)
            {
                Assert.That(surfaces[i], Is.Not.Null);
                var serialized = new SerializedObject(surface);
                serialized.FindProperty("profile").objectReferenceValue = surfaces[i];
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(resolve.Invoke(resolver, new object[] { root.GetComponent<Collider>(), root.transform.position }).ToString(),
                    Is.EqualTo(expected[i]));
            }
            UnityEngine.Object.DestroyImmediate(surface);
            Assert.That(resolve.Invoke(resolver, new object[] { root.GetComponent<Collider>(), root.transform.position }).ToString(),
                Is.EqualTo("Default"));
            foreach (string path in new[] { LogProfilePath, PanelProfilePath })
            {
                var profile = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                var method = profile.GetType().GetMethod("GetImpactClip");
                Type enumType = method.GetParameters()[0].ParameterType;
                var fallback = (AudioClip)Read(profile, "ImpactClip");
                Assert.That(method.Invoke(profile, new[] { Enum.Parse(enumType, "Default") }), Is.EqualTo(fallback));
                Assert.That(method.Invoke(profile, new[] { Enum.Parse(enumType, "Metal") }), Is.EqualTo(fallback));
                var serialized = new SerializedObject(profile);
                var variants = new[] { "woodImpactClip", "soilImpactClip", "stoneImpactClip" };
                foreach (string variant in variants)
                    Assert.That(serialized.FindProperty(variant).objectReferenceValue, Is.Not.Null);
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    [Test]
    public void DominantTerrainLayerResolvesRoadAndSoil()
    {
        var original = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/ScriptableObjectAssets/New/CarryImpactSurfaceResolver.asset");
        var originalData = new SerializedObject(original);
        var settings = UnityEngine.Object.Instantiate((ScriptableObject)originalData.FindProperty("footstepSettings").objectReferenceValue);
        var resolver = UnityEngine.Object.Instantiate(original);
        var settingsData = new SerializedObject(settings);
        var road = originalData.FindProperty("roadSurface").objectReferenceValue;
        var soil = settingsData.FindProperty("soil").objectReferenceValue;
        var first = new TerrainLayer();
        var second = new TerrainLayer();
        var terrainData = new TerrainData { heightmapResolution = 33, alphamapResolution = 16, size = new Vector3(20, 5, 20) };
        GameObject terrain = null;
        try
        {
            var bindings = settingsData.FindProperty("terrainProfiles");
            bindings.arraySize = 2;
            bindings.GetArrayElementAtIndex(0).FindPropertyRelative("layer").objectReferenceValue = first;
            bindings.GetArrayElementAtIndex(0).FindPropertyRelative("profile").objectReferenceValue = soil;
            bindings.GetArrayElementAtIndex(1).FindPropertyRelative("layer").objectReferenceValue = second;
            bindings.GetArrayElementAtIndex(1).FindPropertyRelative("profile").objectReferenceValue = road;
            settingsData.ApplyModifiedPropertiesWithoutUndo();
            var resolverData = new SerializedObject(resolver);
            resolverData.FindProperty("footstepSettings").objectReferenceValue = settings;
            resolverData.ApplyModifiedPropertiesWithoutUndo();
            terrainData.terrainLayers = new[] { first, second };
            var weights = new float[16, 16, 2];
            for (int z = 0; z < 16; z++)
                for (int x = 0; x < 16; x++) weights[z, x, x < 8 ? 0 : 1] = 1f;
            terrainData.SetAlphamaps(0, 0, weights);
            terrain = Terrain.CreateTerrainGameObject(terrainData);
            terrain.transform.position = new Vector3(1000, 0, 1000);
            var collider = terrain.GetComponent<TerrainCollider>();
            var resolve = resolver.GetType().GetMethod("Resolve", new[] { typeof(Collider), typeof(Vector3) });
            Assert.That(resolve.Invoke(resolver, new object[] { collider, new Vector3(1003, 0, 1010) }).ToString(), Is.EqualTo("Soil"));
            Assert.That(resolve.Invoke(resolver, new object[] { collider, new Vector3(1017, 0, 1010) }).ToString(), Is.EqualTo("Stone"));
        }
        finally
        {
            if (terrain != null) UnityEngine.Object.DestroyImmediate(terrain);
            UnityEngine.Object.DestroyImmediate(terrainData);
            UnityEngine.Object.DestroyImmediate(first);
            UnityEngine.Object.DestroyImmediate(second);
            UnityEngine.Object.DestroyImmediate(resolver);
            UnityEngine.Object.DestroyImmediate(settings);
        }
    }
    [UnityTest]
    public IEnumerator ActualPrefabsPlayEachSurfaceImpactOnceOnHostAndClient()
    {
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            Assert.Ignore("The carry audio loopback test needs no pre-existing network session.");
        previousSingleton = NetworkManager.Singleton;
        DestroySources();
        var resolver = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/ScriptableObjectAssets/New/CarryImpactSurfaceResolver.asset");
        var data = new SerializedObject(resolver);
        var settings = new SerializedObject(data.FindProperty("footstepSettings").objectReferenceValue);
        var surfaces = new[]
        {
            data.FindProperty("woodSurface").objectReferenceValue,
            settings.FindProperty("soil").objectReferenceValue,
            data.FindProperty("roadSurface").objectReferenceValue
        };
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        runtimeFixtures.Add(floor);
        floor.transform.position = new Vector3(700f, -0.5f, 700f);
        floor.transform.localScale = new Vector3(20f, 1f, 20f);
        Component surface = floor.AddComponent(Type.GetType("FootstepSurfaceOverride, Assembly-CSharp"));
        var logPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Resources/WoodenLogResource_prefab.prefab");
        var panelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/BridgeComponents/WoodenDeckPanelMountable.prefab");
        playerPrefab = CreatePlacementPlayerPrefab();
        ushort port = ReservePort();
        host = CreateManager("Surface audio host", port, playerPrefab, logPrefab, panelPrefab);
        Assert.That(host.StartHost(), Is.True);
        host.SetSingleton();
        yield return Until(() => host.LocalClient?.PlayerObject != null, "surface host player");
        remote = CreateManager("Surface audio remote", port, playerPrefab, logPrefab, panelPrefab);
        Assert.That(remote.StartClient(), Is.True);
        remote.SetSingleton();
        yield return Until(() => remote.IsConnectedClient && remote.LocalClient?.PlayerObject != null
            && host.ConnectedClientsIds.Count == 2, "surface remote player");
        host.LocalClient.PlayerObject.transform.position = new Vector3(699f, 0f, 700f);
        remote.LocalClient.PlayerObject.transform.position = new Vector3(701f, 0f, 700f);
        host.ConnectedClients[remote.LocalClientId].PlayerObject.transform.position = new Vector3(701f, 0f, 700f);
        Type interactionType = Type.GetType("PlayerInteractionNew, Assembly-CSharp");
        Component interaction = host.LocalClient.PlayerObject.GetComponent(interactionType);
        foreach (bool panel in new[] { false, true })
        {
            var profile = AssetDatabase.LoadAssetAtPath<ScriptableObject>(panel ? PanelProfilePath : LogProfilePath);
            Type resourceType = Type.GetType(panel ? "MountableBridgeComponent, Assembly-CSharp" : "BaseResourceNew, Assembly-CSharp");
            var prefab = panel ? panelPrefab : logPrefab;
            string[] clipFields = { "woodImpactClip", "soilImpactClip", "stoneImpactClip" };
            for (int i = 0; i < 3; i++)
            {
                var serialized = new SerializedObject(surface);
                serialized.FindProperty("profile").objectReferenceValue = surfaces[i];
                serialized.ApplyModifiedPropertiesWithoutUndo();
                AudioClip clip = (AudioClip)new SerializedObject(profile).FindProperty(clipFields[i]).objectReferenceValue;
                Assert.That(clip, Is.Not.Null);
                host.LocalClient.PlayerObject.transform.position = new Vector3(701f, 0f, 700f);
                host.SetSingleton();
                GameObject instance = UnityEngine.Object.Instantiate(prefab);
                runtimeFixtures.Add(instance);
                instance.transform.position = new Vector3(700f, 3f, 700f);
                var probe = instance.AddComponent<CarryContactProbe>();
                var networkObject = instance.GetComponent<NetworkObject>();
                networkObject.SetSceneObjectStatus(false);
                networkObject.Spawn();
                ulong id = networkObject.NetworkObjectId;
                yield return Until(() => Find(remote, id) != null, "surface prefab mirror");
                remote.SetSingleton();
                var mirror = Find(remote, id).gameObject;
                IsolateColliders(mirror);
                IsolateColliders(host.LocalClient.PlayerObject.gameObject);
                IsolateColliders(Find(remote, host.LocalClient.PlayerObject.NetworkObjectId).gameObject);
                IsolateColliders(remote.LocalClient.PlayerObject.gameObject);
                IsolateColliders(host.ConnectedClients[remote.LocalClientId].PlayerObject.gameObject);
                instance.transform.position = new Vector3(700f, 3f, 700f);
                mirror.transform.position = instance.transform.position;
                Physics.SyncTransforms();
                host.SetSingleton();
                resourceType.GetMethod("PickedUp").Invoke(instance.GetComponent(resourceType),
                    new object[] { host.LocalClient.PlayerObject.transform });
                yield return Until(() => interactionType.GetMethod("GetPickedUpGameObject").Invoke(interaction, null) == instance,
                    "surface pickup " + panel + "/" + i);
                host.LocalClient.PlayerObject.transform.position = new Vector3(700f, 2f, 700f);
                host.ConnectedClients[remote.LocalClientId].PlayerObject.transform.position = new Vector3(700f, 2f, 700f);
                Assert.That((bool)interactionType.GetMethod("DropObject").Invoke(interaction, null), Is.True);
                SetCollidersEnabled(mirror, false);
                float deadline = Time.realtimeSinceStartup + 6f;
                var observed = new HashSet<string>();
                while (CountClip(clip) < 2 && Time.realtimeSinceStartup < deadline)
                {
                    foreach (var go in FindOneShotObjects()) observed.Add(go.GetComponent<AudioSource>().clip.name + " at " + go.transform.position);
                    yield return null;
                }
                string detail = string.Join("; ", Array.ConvertAll(FindOneShotObjects(), go =>
                    go.GetComponent<AudioSource>().clip.name + " at " + go.transform.position));
                Assert.That(CountClip(clip), Is.EqualTo(2), "Impact " + panel + "/" + i + " sources: " + detail + " observed: " + string.Join("; ", observed) + " contacts: " + string.Join("; ", probe.Contacts));

                foreach (var pair in isolatedColliders)
                    if (pair.Key != null) pair.Key.enabled = pair.Value;
                isolatedColliders.Clear();
                AssertPlayingCue(clip, 2, "Surface impact " + panel + "/" + i);
                AudioSource[] sources = SourcesForClip(clip);
                Assert.That(Mathf.Abs(sources[0].transform.position.y), Is.LessThan(0.1f));
                Assert.That(Mathf.Abs(sources[1].transform.position.y), Is.LessThan(0.1f));
                Assert.That(Vector3.Distance(sources[0].transform.position, sources[1].transform.position), Is.LessThan(0.01f));
                for (int tick = 0; tick < 10; tick++) yield return new WaitForFixedUpdate();
                Assert.That(CountClip(clip), Is.LessThanOrEqualTo(2), "No repeated impact after bounce.");
                host.SetSingleton();
                networkObject.Despawn(true);
                yield return Until(() => Find(remote, id) == null, "surface prefab despawn");
                yield return new WaitForSeconds(clip.length + 0.3f);
            }
        }
    }

    [UnityTearDown]
    public IEnumerator TearDownNetwork()
    {
        foreach (var pair in isolatedColliders)
            if (pair.Key != null) pair.Key.enabled = pair.Value;
        isolatedColliders.Clear();

        if (managers.Count == 0)
        {
            DestroySources();
            yield break;
        }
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
        if (emitterPrefab != null) UnityEngine.Object.Destroy(emitterPrefab);
        emitterPrefab = null;
        if (playerPrefab != null) UnityEngine.Object.Destroy(playerPrefab);
        playerPrefab = null;
        if (syntheticKeyboard != null) InputSystem.RemoveDevice(syntheticKeyboard);
        syntheticKeyboard = null;
        foreach (GameObject fixture in runtimeFixtures)
            if (fixture != null) UnityEngine.Object.Destroy(fixture);
        runtimeFixtures.Clear();
        host = remote = lateJoin = previousSingleton = null;
        DestroySources();
        yield return null;
    }

    private NetworkManager CreateManager(string name, ushort port)
    {
        GameObject root = new GameObject(name);
        UnityTransport transport = root.AddComponent<UnityTransport>();
        transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
        NetworkManager manager = root.AddComponent<NetworkManager>();
        manager.NetworkConfig = new NetworkConfig
        {
            NetworkTransport = transport,
            PlayerPrefab = emitterPrefab,
            EnableSceneManagement = false
        };
        managers.Add(manager);
        return manager;
    }

    private NetworkManager CreateManager(string name, ushort port, GameObject pilotPlayerPrefab,
        params GameObject[] sourcePrefabs)
    {
        GameObject root = new GameObject(name);
        UnityTransport transport = root.AddComponent<UnityTransport>();
        transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
        NetworkManager manager = root.AddComponent<NetworkManager>();
        manager.NetworkConfig = new NetworkConfig
        {
            NetworkTransport = transport,
            PlayerPrefab = pilotPlayerPrefab,
            EnableSceneManagement = false
        };
        foreach (GameObject source in sourcePrefabs)
            manager.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = source });
        managers.Add(manager);
        return manager;
    }

    private static GameObject CreatePlacementPlayerPrefab()
    {
        Type inputType = Type.GetType("PlayerInputNew, Assembly-CSharp");
        Type interactionType = Type.GetType("PlayerInteractionNew, Assembly-CSharp");
        Type controllerType = Type.GetType("PlayerSingleCarryPlacementController, Assembly-CSharp");
        Type previewType = Type.GetType("PlayerSingleCarryPlacementNetworkPreview, Assembly-CSharp");
        Type healthType = Type.GetType("PlayerHealth, Assembly-CSharp");
        Type transformType = Type.GetType("ClientNetworkTransform, Assembly-CSharp");
        var prefab = new GameObject("Carry audio integration player prefab");
        NetworkObject networkObject = prefab.AddComponent<NetworkObject>();
        typeof(NetworkObject).GetField("GlobalObjectIdHash", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .SetValue(networkObject, 0x43415241u);
        networkObject.SetSceneObjectStatus(false);
        ((Behaviour)prefab.AddComponent(inputType)).enabled = false;
        Component interaction = prefab.AddComponent(interactionType);
        prefab.AddComponent(healthType);
        prefab.AddComponent(controllerType);
        prefab.AddComponent(previewType);
        if (transformType != null) prefab.AddComponent(transformType);
        CharacterController characterController = prefab.AddComponent<CharacterController>();
        characterController.height = 1.8f;
        characterController.radius = 0.32f;
        characterController.center = new Vector3(0f, 0.9f, 0f);
        Transform anchor = new GameObject("PlacementAimAnchor").transform;
        anchor.SetParent(prefab.transform, false);
        anchor.localPosition = new Vector3(0f, 1.1f, 0f);
        interactionType.GetField("interactionOrigin", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(interaction, anchor);
        return prefab;
    }

    private void PressKey(Key key)
    {
        Assert.That(syntheticKeyboard, Is.Not.Null);
        InputSystem.QueueStateEvent(syntheticKeyboard, new KeyboardState());
        InputSystem.Update();
        InputSystem.QueueStateEvent(syntheticKeyboard, new KeyboardState(key));
        InputSystem.Update();
        InputSystem.QueueStateEvent(syntheticKeyboard, new KeyboardState());
        InputSystem.Update();
    }

    private static IEnumerator Until(Func<bool> predicate, string label)
    {
        float deadline = Time.realtimeSinceStartup + 20f;
        while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(predicate(), Is.True, "Timed out waiting for " + label);
    }

    private static ushort ReservePort()
    {
        using (var socket = new UdpClient(0)) return (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
    }

    private static NetworkObject Find(NetworkManager manager, ulong networkObjectId)
    {
        return manager != null && manager.SpawnManager != null
            && manager.SpawnManager.SpawnedObjects.TryGetValue(networkObjectId, out NetworkObject networkObject)
            ? networkObject : null;
    }

    private static void SetCollidersEnabled(GameObject root, bool enabled)
    {
        foreach (Collider collider in root.GetComponentsInChildren<Collider>(true)) collider.enabled = enabled;
    }

    private static int CountClip(AudioClip clip)
    {
        int count = 0;
        foreach (GameObject candidate in FindOneShotObjects())
            if (candidate.GetComponent<AudioSource>().clip == clip) count++;
        return count;
    }

    private static AudioSource[] SourcesForClip(AudioClip clip)
    {
        var matches = new List<AudioSource>();
        foreach (GameObject candidate in FindOneShotObjects())
        {
            AudioSource source = candidate.GetComponent<AudioSource>();
            if (source != null && source.clip == clip) matches.Add(source);
        }
        return matches.ToArray();
    }

    private static void AssertPlayingCue(AudioClip clip, int expectedCount, string label)
    {
        AudioSource[] sources = SourcesForClip(clip);
        Assert.That(sources.Length, Is.EqualTo(expectedCount), label + " emits exactly once per connected peer.");
        foreach (AudioSource source in sources)
            Assert.That(source.isPlaying, Is.True, label + " AudioSource is actually playing.");
    }

    private static string DescribeValidation(object validation)
    {
        if (validation == null) return "null";
        Type type = validation.GetType();
        object status = type.GetProperty("Status").GetValue(validation);
        Collider blocker = type.GetProperty("BlockingCollider").GetValue(validation) as Collider;
        object depth = type.GetProperty("PenetrationDepth").GetValue(validation);
        string blockerName = blocker != null ? blocker.name : "none";
        return $"{status}; blocker={blockerName}; depth={depth}";
    }

    private static void DestroySources()
    {
        foreach (GameObject source in FindOneShotObjects()) UnityEngine.Object.DestroyImmediate(source);
    }

    private static object Read(object instance, string property) => instance.GetType().GetProperty(property).GetValue(instance);
    private static object Invoke(object instance, string method, params object[] args) => instance.GetType().GetMethod(method).Invoke(instance, args);
    private static object ReadField(object instance, string name) => instance.GetType().GetField(name, PrivateInstance).GetValue(instance);
    private static void SetField(object instance, string name, object value) => instance.GetType().GetField(name, PrivateInstance).SetValue(instance, value);

    private static int CountOneShots() => FindOneShotObjects().Length;
    private static GameObject[] FindOneShotObjects()
    {
        var matches = new System.Collections.Generic.List<GameObject>();
        foreach (GameObject candidate in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            if (candidate.name == "Carry One Shot Audio") matches.Add(candidate);
        return matches.ToArray();
    }

    private static AudioSource FindOneShotAt(Vector3 position)
    {
        foreach (GameObject candidate in FindOneShotObjects())
            if (Vector3.Distance(candidate.transform.position, position) < 0.01f)
                return candidate.GetComponent<AudioSource>();
        return null;
    }
}









public sealed class CarryContactProbe : MonoBehaviour
{
    public readonly List<string> Contacts = new List<string>();
    private void OnCollisionEnter(Collision collision)
    {
        if (collision.contactCount == 0) return;
        ContactPoint point = collision.GetContact(0);
        Contacts.Add("collider=" + collision.collider.name + " root=" + collision.collider.transform.root.name
            + " other=" + (point.otherCollider != null ? point.otherCollider.name : "null") + " point=" + point.point);
    }
}










public sealed class CarryPlacementPoseFixture : MonoBehaviour
{
    public Vector3 Position;
    private void LateUpdate() => transform.position = Position;
}



