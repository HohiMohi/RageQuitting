using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RageQuitting.Tests.PlayMode
{
    public sealed class PlayerNicknamePlayModeTests
    {
        private NetworkManager host;
        private NetworkManager client;
        private NetworkManager observer;
        private GameObject hostRoot;
        private GameObject clientRoot;
        private GameObject observerRoot;
        private GameObject rosterInstance;
        private NetworkManager priorSingleton;
        private Scene priorActiveScene;
        private Scene testLobbyScene;
        private Scene temporaryGameplayScene;
        private bool createdTestLobbyScene;
        private static readonly Type RosterType = Type.GetType("PlayerNicknameRoster, Assembly-CSharp");

        [SetUp]
        public void ResetFixtureState()
        {
            host = null;
            client = null;
            observer = null;
            hostRoot = null;
            clientRoot = null;
            observerRoot = null;
            rosterInstance = null;
            priorSingleton = null;
            priorActiveScene = default;
            testLobbyScene = default;
            temporaryGameplayScene = default;
            createdTestLobbyScene = false;
        }

        [Test]
        public void NamesTrimAndAllowPolishLettersButRejectRichTextAndUnsupportedSymbols()
        {
            object[] normalizeArgs = { "  Zażółć_Łódź 2  ", null };
            Assert.That((bool)RosterType.GetMethod("TryNormalizeName").Invoke(null, normalizeArgs), Is.True);
            string normalized = (string)normalizeArgs[1];
            Assert.That(normalized, Is.EqualTo("Zażółć_Łódź 2"));
            Assert.That(Normalize("<b>Player</b>"), Is.False);
            Assert.That(Normalize("Name!"), Is.False);
            Assert.That(Normalize("123456789012345678901"), Is.False);
            normalizeArgs = new object[] { "   ", null };
            Assert.That((bool)RosterType.GetMethod("TryNormalizeName").Invoke(null, normalizeArgs), Is.True);
            normalized = (string)normalizeArgs[1];
            Assert.That(normalized, Is.Empty, "A blank name intentionally resets to the client-id fallback label.");
        }

        [Test]
        public void WheelPaletteUsesFullValueAndCapsSaturationAtPointEight()
        {
            MethodInfo palette = RosterType.GetMethod("ColorFromHueSaturation");
            Color center = (Color)palette.Invoke(null, new object[] { .37f, 0f });
            Color greenish = (Color)palette.Invoke(null, new object[] { .37f, 1f });
            Color reddish = (Color)palette.Invoke(null, new object[] { .02f, 1f });
            Color.RGBToHSV(greenish, out _, out float saturation, out float value);
            Assert.That(center, Is.EqualTo(Color.white));
            Assert.That(value, Is.EqualTo(1f).Within(.001f));
            Assert.That(saturation, Is.LessThanOrEqualTo(.805f));
            Assert.That(Vector3.Distance(new Vector3(greenish.r, greenish.g, greenish.b),
                new Vector3(reddish.r, reddish.g, reddish.b)), Is.GreaterThan(.1f));
        }

        [UnityTest]
        public IEnumerator RemoteClientProfileIsServerAcceptedReplicatedAndRemovedOnDisconnect()
        {
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                Assert.Ignore("The loopback nickname test requires no preexisting NGO session.");

            priorSingleton = NetworkManager.Singleton;
            priorActiveScene = SceneManager.GetActiveScene();
            if (priorActiveScene.name != "MultiplayerStartScene")
            {
                testLobbyScene = SceneManager.CreateScene("MultiplayerStartScene");
                createdTestLobbyScene = true;
                SceneManager.SetActiveScene(testLobbyScene);
            }
            GameObject rosterPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNicknameRoster.prefab");
            Assert.That(rosterPrefab, Is.Not.Null);
            ushort port = ReservePort();
            host = CreateManager("Nickname roster host", rosterPrefab, port, out hostRoot);
            Assert.That(host.StartHost(), Is.True);
            host.SetSingleton();

            rosterInstance = UnityEngine.Object.Instantiate(rosterPrefab);
            NetworkObject rosterObject = rosterInstance.GetComponent<NetworkObject>();
            Assert.That(rosterObject, Is.Not.Null);
            rosterObject.Spawn(destroyWithScene: false);

            client = CreateManager("Nickname roster client", rosterPrefab, port, out clientRoot);
            Assert.That(client.StartClient(), Is.True);
            client.SetSingleton();
            yield return WaitFor(() => client.IsConnectedClient && host.ConnectedClientsIds.Count == 2,
                "the loopback nickname client to connect");
            yield return WaitFor(() => FindRoster(client) != null && FindRoster(host) != null,
                "the registered roster object to replicate to both managers");

            Component hostRoster = FindRoster(host);
            Component clientRoster = FindRoster(client);
            Color selected = (Color)RosterType.GetMethod("ColorFromHueSaturation").Invoke(null, new object[] { .68f, .55f });
            client.SetSingleton();
            RosterType.GetMethod("SubmitLocalProfile").Invoke(clientRoster, new object[] { "Zażółć_Łódź", selected });

            ulong disconnectedClientId = client.LocalClientId;
            yield return WaitFor(() => TryReadProfile(hostRoster, disconnectedClientId, out object hostProfile)
                    && ReadProfileName(hostProfile) == "Zażółć_Łódź"
                    && TryReadProfile(clientRoster, disconnectedClientId, out object clientProfile)
                    && clientProfile.Equals(hostProfile),
                "server validation and replicated nickname/color acceptance");

            Assert.That(TryReadProfile(hostRoster, disconnectedClientId, out object accepted), Is.True);
            Color acceptedColor = (Color)accepted.GetType().GetProperty("Color").GetValue(accepted);
            Assert.That(Quantize(acceptedColor.r), Is.EqualTo(Quantize(selected.r)));
            Assert.That(Quantize(acceptedColor.g), Is.EqualTo(Quantize(selected.g)));
            Assert.That(Quantize(acceptedColor.b), Is.EqualTo(Quantize(selected.b)));

            observer = CreateManager("Nickname roster late observer", rosterPrefab, port, out observerRoot);
            Assert.That(observer.StartClient(), Is.True);
            observer.SetSingleton();
            yield return WaitFor(() => observer.IsConnectedClient && host.ConnectedClientsIds.Count == 3
                    && FindRoster(observer) != null,
                "the late observer to connect and receive the roster object");
            Component observerRoster = FindRoster(observer);
            yield return WaitFor(() => TryReadProfile(observerRoster, disconnectedClientId, out object snapshot)
                    && ReadProfileName(snapshot) == "Zażółć_Łódź",
                "the late observer to receive the accepted name and color snapshot");
            Assert.That(TryReadProfile(observerRoster, disconnectedClientId, out object observerProfile), Is.True);
            Color observerColor = (Color)observerProfile.GetType().GetProperty("Color").GetValue(observerProfile);
            Assert.That(Quantize(observerColor.r), Is.EqualTo(Quantize(selected.r)));
            Assert.That(Quantize(observerColor.g), Is.EqualTo(Quantize(selected.g)));
            Assert.That(Quantize(observerColor.b), Is.EqualTo(Quantize(selected.b)));

            temporaryGameplayScene = SceneManager.CreateScene("Tutorial_scene");
            SceneManager.SetActiveScene(temporaryGameplayScene);
            Color rejectedChange = (Color)RosterType.GetMethod("ColorFromHueSaturation").Invoke(null, new object[] { .12f, .4f });
            client.SetSingleton();
            RosterType.GetMethod("SubmitLocalProfile").Invoke(clientRoster, new object[] { "GameplayRename", rejectedChange });
            yield return new WaitForSecondsRealtime(.8f);
            Assert.That(ReadProfileName(GetProfile(hostRoster, disconnectedClientId)), Is.EqualTo("Zażółć_Łódź"),
                "A returning client cannot edit its profile after leaving the lobby.");
            AsyncOperation unloadGameplay = SceneManager.UnloadSceneAsync(temporaryGameplayScene);
            if (unloadGameplay != null) yield return unloadGameplay;
            temporaryGameplayScene = default;

            client.Shutdown();
            yield return WaitFor(() => !host.ConnectedClients.ContainsKey(disconnectedClientId)
                    && !TryReadProfile(hostRoster, disconnectedClientId, out _),
                "the disconnected client's roster entry to be removed");
        }

        [UnityTearDown]
        public IEnumerator CleanupNetworkManagers()
        {
            if (temporaryGameplayScene.IsValid() && temporaryGameplayScene.isLoaded)
            {
                Scene restore = testLobbyScene.IsValid() && testLobbyScene.isLoaded ? testLobbyScene : priorActiveScene;
                if (restore.IsValid() && restore.isLoaded) SceneManager.SetActiveScene(restore);
                AsyncOperation unloadGameplay = SceneManager.UnloadSceneAsync(temporaryGameplayScene);
                if (unloadGameplay != null) yield return unloadGameplay;
                temporaryGameplayScene = default;
            }
            if (client != null && client.IsListening) client.Shutdown(true);
            if (observer != null && observer.IsListening) observer.Shutdown(true);
            if (host != null && host.IsListening) host.Shutdown(true);
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                && ((client != null && (client.IsListening || client.ShutdownInProgress))
                    || (observer != null && (observer.IsListening || observer.ShutdownInProgress))
                    || (host != null && (host.IsListening || host.ShutdownInProgress)))) yield return null;
            if (clientRoot != null) UnityEngine.Object.Destroy(clientRoot);
            if (observerRoot != null) UnityEngine.Object.Destroy(observerRoot);
            if (hostRoot != null) UnityEngine.Object.Destroy(hostRoot);
            if (rosterInstance != null) UnityEngine.Object.Destroy(rosterInstance);
            yield return null;
            bool hadTestManagers = clientRoot != null || observerRoot != null || hostRoot != null;
            if (hadTestManagers)
            {
                if (priorSingleton != null) priorSingleton.SetSingleton();
                else typeof(NetworkManager).GetMethod("ResetSingleton", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.Invoke(null, null);
            }
            if (createdTestLobbyScene)
            {
                if (priorActiveScene.IsValid() && priorActiveScene.isLoaded) SceneManager.SetActiveScene(priorActiveScene);
                if (testLobbyScene.IsValid() && testLobbyScene.isLoaded)
                {
                    AsyncOperation unloadLobby = SceneManager.UnloadSceneAsync(testLobbyScene);
                    if (unloadLobby != null) yield return unloadLobby;
                }
            }
            createdTestLobbyScene = false;
            testLobbyScene = default;
            host = null;
            client = null;
            observer = null;
            hostRoot = null;
            clientRoot = null;
            observerRoot = null;
            rosterInstance = null;
            priorSingleton = null;
            priorActiveScene = default;
            temporaryGameplayScene = default;
        }

        private static NetworkManager CreateManager(string name, GameObject rosterPrefab, ushort port, out GameObject root)
        {
            root = new GameObject(name);
            UnityTransport transport = root.AddComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
            NetworkManager manager = root.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                EnableSceneManagement = false
            };
            manager.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = rosterPrefab });
            return manager;
        }

        private static Component FindRoster(NetworkManager manager)
        {
            if (manager == null || manager.SpawnManager == null) return null;
            foreach (NetworkObject networkObject in manager.SpawnManager.SpawnedObjectsList)
                if (networkObject != null && networkObject.GetComponent(RosterType) != null) return networkObject.GetComponent(RosterType);
            return null;
        }

        private static bool Normalize(string value)
        {
            object[] args = { value, null };
            return (bool)RosterType.GetMethod("TryNormalizeName").Invoke(null, args);
        }

        private static bool TryReadProfile(Component roster, ulong clientId, out object profile)
        {
            MethodInfo method = RosterType.GetMethod("TryGetProfile");
            object[] args = { clientId, null };
            bool found = (bool)method.Invoke(roster, args);
            profile = args[1];
            return found;
        }

        private static string ReadProfileName(object profile) => profile.GetType().GetField("Name").GetValue(profile).ToString();
        private static object GetProfile(Component roster, ulong clientId)
        {
            Assert.That(TryReadProfile(roster, clientId, out object profile), Is.True);
            return profile;
        }
        private static byte Quantize(float value) => (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);

        private static IEnumerator WaitFor(Func<bool> condition, string operation)
        {
            float deadline = Time.realtimeSinceStartup + 15f;
            while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(condition(), Is.True, "Timed out waiting for " + operation + ".");
        }

        private static ushort ReservePort()
        {
            using UdpClient listener = new UdpClient(0);
            return (ushort)((IPEndPoint)listener.Client.LocalEndPoint).Port;
        }
    }
}
