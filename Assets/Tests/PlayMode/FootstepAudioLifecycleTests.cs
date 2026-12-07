using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace RageQuitting.Tests.PlayMode
{
    public sealed class FootstepAudioLifecycleTests
    {
        [UnityTest]
        public IEnumerator AudioSources_AreCreatedWithOwner2DAndRemote3DAttenuation()
        {
            GameObject player = new GameObject("Footstep audio lifecycle test player");
            try
            {
                System.Type componentType = System.Type.GetType("PlayerFootstepAudio, Assembly-CSharp");
                Assert.That(componentType, Is.Not.Null);
                player.AddComponent(componentType);
                yield return null;

                AudioSource[] sources = player.GetComponentsInChildren<AudioSource>(true);
                Assert.That(sources.Length, Is.EqualTo(2));
                Assert.That(sources[0].spatialBlend + sources[1].spatialBlend, Is.EqualTo(1f).Within(0.001f));
                Assert.That(sources[0].playOnAwake || sources[1].playOnAwake, Is.False);
                Assert.That(sources[0].rolloffMode == AudioRolloffMode.Linear || sources[1].rolloffMode == AudioRolloffMode.Linear, Is.True);
            }
            finally
            {
                Object.Destroy(player);
            }
        }

        [UnityTest]
        public IEnumerator SharedCarryPresentation_IsResolvedLazilyAndUsesVisibleBodyPosition()
        {
            GameObject player = new GameObject("Footstep shared-carry presentation test player");
            try
            {
                player.transform.position = new Vector3(10f, 0f, 0f);
                System.Type networkObjectType = System.Type.GetType("Unity.Netcode.NetworkObject, Unity.Netcode.Runtime");
                System.Type networkSetupType = System.Type.GetType("PlayerNetworkSetup, Assembly-CSharp");
                System.Type audioType = System.Type.GetType("PlayerFootstepAudio, Assembly-CSharp");
                System.Type overrideType = System.Type.GetType("SharedCarryPlayerVisualOverride, Assembly-CSharp");
                Assert.That(networkObjectType, Is.Not.Null);
                Assert.That(networkSetupType, Is.Not.Null);
                Assert.That(audioType, Is.Not.Null);
                Assert.That(overrideType, Is.Not.Null);
                player.AddComponent(networkObjectType);
                Component networkSetup = player.AddComponent(networkSetupType);
                GameObject bodyVisual = new GameObject("Footstep presented body visual");
                bodyVisual.transform.SetParent(player.transform, false);
                networkSetupType.GetMethod("SetPlayerBodyVisual").Invoke(networkSetup, new object[] { bodyVisual });
                Component audio = player.AddComponent(audioType);
                Component carryOverride = player.AddComponent(overrideType);
                overrideType.GetField("isOverriding", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(carryOverride, true);
                bodyVisual.transform.position = new Vector3(3f, 4f, 5f);

                MethodInfo active = audioType.GetMethod("IsSharedCarryPresentationActive", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo trackingPosition = audioType.GetMethod("GetRemoteTrackingPosition", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo supportOrigin = audioType.GetMethod("GetBodyBottomOrigin", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That((bool)active.Invoke(audio, null), Is.True, "the audio component discovers a later-added override");
                Assert.That((Vector3)trackingPosition.Invoke(audio, new object[] { true }), Is.EqualTo(bodyVisual.transform.position));
                Assert.That((Vector3)supportOrigin.Invoke(audio, new object[] { bodyVisual.transform.position, true }),
                    Is.EqualTo(bodyVisual.transform.position + Vector3.up * 0.12f), "support follows the presented body offset");
                Assert.That((bool)audioType.GetMethod("IsPresentationExcluded", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(audio, null),
                    Is.False, "shared carry presentation remains eligible for remote footstep markers");
                yield return null;
            }
            finally
            {
                Object.Destroy(player);
            }
        }
    }
}
