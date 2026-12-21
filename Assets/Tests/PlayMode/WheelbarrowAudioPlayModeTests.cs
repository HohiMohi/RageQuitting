#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class WheelbarrowAudioPlayModeTests
{
    [UnityTest]
    public IEnumerator ConfiguredPrefabPlaysPhysicalCueAndStopsWhenDisabled()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Wheelbarrow.prefab");
        Assert.That(prefab, Is.Not.Null);
        Type emitterType = Type.GetType("WheelbarrowAudioEmitter, Assembly-CSharp", true);
        Type cueType = Type.GetType("WheelbarrowAudioCue, Assembly-CSharp", true);
        GameObject instance = UnityEngine.Object.Instantiate(prefab, Vector3.up * 1000f, Quaternion.identity);
        try
        {
            Component emitter = instance.GetComponent(emitterType);
            Assert.That(emitter, Is.Not.Null);
            emitterType.GetMethod("PlayConfirmedCue").Invoke(emitter, new[] { Enum.Parse(cueType, "Tip") });
            Transform sourceTransform = instance.transform.Find("Wheelbarrow Cues");
            Assert.That(sourceTransform, Is.Not.Null);
            AudioSource source = sourceTransform.GetComponent<AudioSource>();
            Assert.That(source.spatialBlend, Is.EqualTo(1f));
            Assert.That(source.rolloffMode, Is.EqualTo(AudioRolloffMode.Linear));
            ((Behaviour)emitter).enabled = false;
            yield return null;
            Assert.That(source.isPlaying, Is.False);
        }
        finally { UnityEngine.Object.Destroy(instance); }
    }

    [Test]
    public void PrefabProfileHasEveryRequiredCueAndLoop()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Wheelbarrow.prefab");
        Type emitterType = Type.GetType("WheelbarrowAudioEmitter, Assembly-CSharp", true);
        Type cueType = Type.GetType("WheelbarrowAudioCue, Assembly-CSharp", true);
        Component emitter = prefab.GetComponent(emitterType);
        Assert.That(emitter, Is.Not.Null);
        UnityEngine.Object profile = new SerializedObject(emitter).FindProperty("profile").objectReferenceValue;
        Assert.That(profile, Is.Not.Null);
        foreach (object cue in Enum.GetValues(cueType))
        {
            object[] args = { cue, 0f };
            AudioClip[] clips = (AudioClip[])profile.GetType().GetMethod("GetCue").Invoke(profile, args);
            Assert.That(clips, Is.Not.Null, cue.ToString());
            Assert.That(Array.Exists(clips, clip => clip != null), Is.True, cue.ToString());
        }
        AudioClip[] pour = (AudioClip[])profile.GetType().GetProperty("PouringLoop").GetValue(profile);
        Assert.That(Array.Exists(pour, clip => clip != null), Is.True);
        SerializedProperty surface = new SerializedObject(profile).FindProperty("defaultSurface");
        foreach (string field in new[] { "rolling", "dragging", "wetCargo", "solidCargo" })
        {
            SerializedProperty clips = surface.FindPropertyRelative(field);
            Assert.That(clips.arraySize, Is.GreaterThan(0), field);
            for (int i = 0; i < clips.arraySize; i++)
                Assert.That(clips.GetArrayElementAtIndex(i).objectReferenceValue, Is.Not.Null, field);
        }
    }

    [UnityTest]
    public IEnumerator FreeCartRollsOnGroundAndStopsWhenMotionStops()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Wheelbarrow.prefab");
        Type controllerType = Type.GetType("WheelbarrowController, Assembly-CSharp", true);
        Type emitterType = Type.GetType("WheelbarrowAudioEmitter, Assembly-CSharp", true);
        Vector3 position = Vector3.up * 1000f;
        GameObject cart = UnityEngine.Object.Instantiate(prefab, position, Quaternion.identity);
        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            Component controller = cart.GetComponent(controllerType);
            Vector3 localWheel = (Vector3)controllerType.GetField("wheelVisualRootLocalPosition",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(controller);
            Vector3 center = cart.transform.TransformPoint(localWheel);
            object profile = controllerType.GetProperty("Profile").GetValue(controller);
            float radius = (float)profile.GetType().GetProperty("WheelRadius").GetValue(profile);
            ground.transform.position = center - Vector3.up * (radius + 0.1f - 0.02f);
            ground.transform.localScale = new Vector3(20f, 0.2f, 20f);
            Rigidbody body = cart.GetComponent<Rigidbody>();
            body.useGravity = false;
            body.isKinematic = false;
            body.linearVelocity = Vector3.right;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            Transform sourceTransform = cart.transform.Find("Wheelbarrow Loop");
            Assert.That(sourceTransform, Is.Not.Null);
            AudioSource source = sourceTransform.GetComponent<AudioSource>();
            Assert.That(source.clip, Is.Not.Null);
            Assert.That(source.loop, Is.True);
            Component emitter = cart.GetComponent(emitterType);
            FieldInfo current = emitterType.GetField("currentLoop", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(current.GetValue(emitter).ToString(), Is.EqualTo("Rolling"));
            body.linearVelocity = Vector3.zero;
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(current.GetValue(emitter).ToString(), Is.EqualTo("Silent"));
        }
        finally
        {
            UnityEngine.Object.Destroy(cart);
            UnityEngine.Object.Destroy(ground);
        }
    }
}
#endif
