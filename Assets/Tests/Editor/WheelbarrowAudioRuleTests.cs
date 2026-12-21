using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public sealed class WheelbarrowAudioRuleTests
{
    private static Type Emitter => Type.GetType("WheelbarrowAudioEmitter, Assembly-CSharp", true);
    private static object Call(string method, params object[] args) =>
        Emitter.GetMethod(method, BindingFlags.Public | BindingFlags.Static).Invoke(null, args);

    [TestCase("Free", true, false, 1f, "Rolling")]
    [TestCase("Driven", true, true, 1f, "Rolling")]
    [TestCase("Tipped", true, true, 1f, "Dragging")]
    [TestCase("Tipped", true, false, 1f, "Silent")]
    [TestCase("Free", false, false, 1f, "Silent")]
    [TestCase("Driven", true, false, 0f, "Silent")]
    [TestCase("Docked", true, true, 2f, "Silent")]
    [TestCase("Righting", true, true, 2f, "Silent")]
    public void MovementRequiresContactAndPermittedState(string state, bool grounded, bool towed, float speed, string expected)
    {
        object value = Enum.Parse(Type.GetType("WheelbarrowState, Assembly-CSharp", true), state);
        Assert.That(Call("ResolveLoop", value, grounded, towed, speed, 0.15f).ToString(), Is.EqualTo(expected));
    }

    [Test]
    public void CargoClassificationAndIntervals()
    {
        Assert.That(Call("ResolveCargo", 0, 0, true).ToString(), Is.EqualTo("None"));
        Assert.That(Call("ResolveCargo", 1, 0, false).ToString(), Is.EqualTo("Wet"));
        Assert.That(Call("ResolveCargo", 1, 0, true).ToString(), Is.EqualTo("Solid"));
        Assert.That(Call("ResolveCargo", 0, 3, false).ToString(), Is.EqualTo("Solid"));
        float full = (float)Call("AccentInterval", 4f, 1f, 3);
        float partial = (float)Call("AccentInterval", 4f, 1f, 1);
        Assert.That(full, Is.LessThan(partial));
        Assert.That(full, Is.GreaterThanOrEqualTo(2f));
    }

    [Test]
    public void ClipSelectionSkipsNullAndImmediateRepeat()
    {
        AudioClip first = AudioClip.Create("first", 16, 1, 22050, false);
        AudioClip second = AudioClip.Create("second", 16, 1, 22050, false);
        try
        {
            Assert.That(Call("ChooseClip", new AudioClip[] { null, first, second }, first), Is.EqualTo(second));
            Assert.That(Call("ChooseClip", new AudioClip[] { first }, first), Is.EqualTo(first));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(first);
            UnityEngine.Object.DestroyImmediate(second);
        }
    }

    [Test]
    public void PassengerCueFallsBackToSolidLoadOnlyWhenUnassigned()
    {
        Type profileType = Type.GetType("WheelbarrowAudioProfile, Assembly-CSharp", true);
        Type cueType = Type.GetType("WheelbarrowAudioCue, Assembly-CSharp", true);
        Type entryType = profileType.GetNestedType("CueEntry", BindingFlags.NonPublic);
        ScriptableObject profile = ScriptableObject.CreateInstance(profileType);
        AudioClip clip = AudioClip.Create("load", 16, 1, 22050, false);
        try
        {
            object entry = Activator.CreateInstance(entryType);
            entryType.GetField("cue").SetValue(entry, Enum.Parse(cueType, "SolidLoad"));
            entryType.GetField("clips").SetValue(entry, new[] { clip });
            Array entries = Array.CreateInstance(entryType, 1);
            entries.SetValue(entry, 0);
            profileType.GetField("cues", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(profile, entries);
            MethodInfo getCue = profileType.GetMethod("GetCue");
            object[] args = { Enum.Parse(cueType, "PassengerBoard"), 0f };
            Assert.That((AudioClip[])getCue.Invoke(profile, args), Is.EqualTo(new[] { clip }));
            args[0] = Enum.Parse(cueType, "WetUnload");
            Assert.That(getCue.Invoke(profile, args), Is.Null);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(clip);
            UnityEngine.Object.DestroyImmediate(profile);
        }
    }

    [Test]
    public void PourWarningRearmsOnlyAfterReturningInsideHysteresis()
    {
        Type type = Type.GetType("WheelbarrowPouringMinigame, Assembly-CSharp", true);
        MethodInfo method = type.GetMethod("UpdateWarningLatch");
        object[] args = { 0.16f, 0.15f, 0.02f, true };
        Assert.That(method.Invoke(null, args), Is.True);
        args[0] = 0.14f;
        Assert.That(method.Invoke(null, args), Is.False);
        args[0] = 0.16f;
        Assert.That(method.Invoke(null, args), Is.False);
        args[0] = 0.12f;
        Assert.That(method.Invoke(null, args), Is.False);
        args[0] = 0.16f;
        Assert.That(method.Invoke(null, args), Is.True);
    }

    [Test]
    public void PourRecipientsDeduplicateAndExcludeEmptySlots()
    {
        Type type = Type.GetType("WheelbarrowPouringMinigame, Assembly-CSharp", true);
        MethodInfo method = type.GetMethod("ResolveUiRecipients");
        Assert.That((ulong[])method.Invoke(null, new object[] { 4UL, 4UL }), Is.EqualTo(new[] { 4UL }));
        Assert.That((ulong[])method.Invoke(null, new object[] { ulong.MaxValue, 7UL }), Is.EqualTo(new[] { 7UL }));
        Assert.That((ulong[])method.Invoke(null, new object[] { 4UL, 7UL }), Is.EqualTo(new[] { 4UL, 7UL }));
        Assert.That((ulong[])method.Invoke(null, new object[] { ulong.MaxValue, ulong.MaxValue }), Is.Empty);
    }

    [Test]
    public void PourLoopRequiresActivePositiveSynchronizedTilt()
    {
        Type type = Type.GetType("WheelbarrowPouringMinigame, Assembly-CSharp", true);
        Type state = Type.GetType("WheelbarrowPouringState, Assembly-CSharp", true);
        MethodInfo method = type.GetMethod("IsPourAudible");
        object active = Enum.Parse(state, "Active");
        Assert.That(method.Invoke(null, new[] { active, 0.2f, 0.25f, 0.15f }), Is.True);
        Assert.That(method.Invoke(null, new[] { active, 0f, 0.1f, 0.15f }), Is.False);
        Assert.That(method.Invoke(null, new[] { active, 0.2f, 0.5f, 0.15f }), Is.False);
        Assert.That(method.Invoke(null, new[] { Enum.Parse(state, "Success"), 1f, 1f, 0.15f }), Is.False);
    }

    [Test]
    public void OnlyImpactToolsCanProduceCartHits()
    {
        Type controller = Type.GetType("PlayerActionController, Assembly-CSharp", true);
        Type item = Type.GetType("EquippableItemType, Assembly-CSharp", true);
        MethodInfo method = controller.GetMethod("IsWheelbarrowImpactTool");
        foreach (string name in new[] { "Axe", "IndustrialHammer", "Pickaxe", "Shovel", "Wrench", "Crowbar", "Hammer", "Weapon" })
            Assert.That(method.Invoke(null, new[] { Enum.Parse(item, name) }), Is.True, name);
        foreach (string name in new[] { "Saw", "Rope", "SpiritLevel", "None" })
            Assert.That(method.Invoke(null, new[] { Enum.Parse(item, name) }), Is.False, name);
    }
}
