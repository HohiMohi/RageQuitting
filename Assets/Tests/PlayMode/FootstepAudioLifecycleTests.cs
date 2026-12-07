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
    }
}
