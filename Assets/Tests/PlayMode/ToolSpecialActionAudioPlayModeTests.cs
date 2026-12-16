using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class ToolSpecialActionAudioPlayModeTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private GameObject player;
    private GameObject target;
    private Component rope;
    private Component currentReelAudio;

    [UnityTest]
    public IEnumerator AcceptedRopeActionsPlayAndStopTheir3dCuesAtRealTransitions()
    {
#if !UNITY_EDITOR
        Assert.Ignore("Loads the production PlayerNew and rope profile from the Unity Editor AssetDatabase.");
        yield break;
#else
        Assert.That(NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening, Is.True,
            "The focused rope audio test requires the offline authority path.");
        GameObject playerPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNew.prefab");
        ScriptableObject profile = UnityEditor.AssetDatabase.LoadAssetAtPath<ScriptableObject>(
            "Assets/ScriptableObjectAssets/New/RopeToolProfile.asset");
        Assert.That(playerPrefab, Is.Not.Null);
        Assert.That(profile, Is.Not.Null);
        player = Object.Instantiate(playerPrefab, new Vector3(80f, 20f, 80f), Quaternion.identity);
        Type ropeType = Type.GetType("RopeToolController, Assembly-CSharp");
        Assert.That(ropeType, Is.Not.Null);
        rope = player.GetComponent(ropeType);
        Assert.That(rope, Is.Not.Null);
        SetField(rope, "profile", profile);

        Type stateType = Type.GetType("RopeState, Assembly-CSharp");
        Type inputActionType = Type.GetType("RopeToolController+RopeInputAction, Assembly-CSharp");
        Type targetKindType = Type.GetType("RopeTargetKind, Assembly-CSharp");
        Assert.That(new[] { stateType, inputActionType, targetKindType }, Has.None.Null);

        SetField(rope, "localState", System.Enum.Parse(stateType, "Charging"));
        Invoke(rope, "ApplyAction", System.Enum.Parse(inputActionType, "Throw"), 1f, Vector3.forward, 0UL);
        Assert.That(FindAudioObject("Rope Throw Audio"), Is.Not.Null,
            "The accepted throw transition emits its 3D cue after creating the endpoint.");

        target = GameObject.CreatePrimitive(PrimitiveType.Cube);
        target.name = "Tool special audio rope target";
        target.transform.position = player.transform.position + Vector3.forward * 10f;
        NetworkObject targetNetworkObject = target.AddComponent<NetworkObject>();
        Assert.That(Invoke(rope, "ReserveTarget", targetNetworkObject), Is.True,
            "The test target must pass the same reservation gate used before attachment.");
        Type attachmentType = Type.GetType("RopeAttachment, Assembly-CSharp");
        object attachment = Activator.CreateInstance(attachmentType, targetNetworkObject,
            Enum.Parse(targetKindType, "Resource"), Vector3.zero);
        Invoke(rope, "Attach", attachment);
        Assert.That(FindAudioObject("Rope Latch Audio"), Is.Not.Null,
            "A successfully reserved and attached target emits one latch cue.");

        Invoke(rope, "ApplyAction", System.Enum.Parse(inputActionType, "Detach"), 0f, Vector3.zero, 0UL);
        Assert.That(FindAudioObject("Rope Unclip Audio"), Is.Not.Null,
            "An accepted detach emits an unclip cue at the former endpoint.");

        SetField(rope, "localState", System.Enum.Parse(stateType, "Reeling"));
        SetField(rope, "localBlocked", false);
        SetField(rope, "localLength", 14f);
        Invoke(rope, "Simulate", 0.1f);
        Transform audioChild = player.transform.Find("RopeHandAnchor/Rope Reeling Audio");
        Assert.That(audioChild, Is.Not.Null, "Successful rope shortening creates one hand-anchored loop source.");
        AudioSource audioSource = audioChild.GetComponent<AudioSource>();
        currentReelAudio = audioSource;
        Assert.That(audioSource.isPlaying, Is.True);
        Assert.That(audioSource.loop, Is.True);
        Assert.That(audioSource.spatialBlend, Is.EqualTo(1f));
        Assert.That(audioSource.rolloffMode, Is.EqualTo(AudioRolloffMode.Linear));
        Assert.That(audioSource.outputAudioMixerGroup, Is.Not.Null);

        float distance = Vector3.Distance((Vector3)ropeType.GetProperty("RopeStartPosition", Instance).GetValue(rope),
            (Vector3)ropeType.GetProperty("RopeEndPosition", Instance).GetValue(rope));
        FieldInfo tautDeadZoneField = profile.GetType().GetField("tautDeadZone", Instance);
        FieldInfo maximumStretchField = profile.GetType().GetField("maximumStretch", Instance);
        float minimumAtHardLimit = distance - (float)tautDeadZoneField.GetValue(profile)
            - (float)maximumStretchField.GetValue(profile);
        SetField(rope, "localLength", minimumAtHardLimit);
        Invoke(rope, "Simulate", 0.1f);
        Assert.That(audioSource.isPlaying, Is.False,
            "The loop stops when the rope is at its tension-limited minimum and shortening fails.");

        SetField(rope, "localBlocked", false);
        SetField(rope, "localLength", 14f);
        Invoke(rope, "Simulate", 0.1f);
        Assert.That(audioSource.isPlaying, Is.True, "A subsequent successful reel restarts the loop before obstruction.");
        SetField(rope, "localBlocked", true);
        SetField(rope, "localLength", 14f);
        Invoke(rope, "Simulate", 0.1f);
        Assert.That(audioSource.isPlaying, Is.False, "A blocked reel does not leave a stale loop running.");
        yield return null;
#endif
    }

    [UnityTest]
    public IEnumerator AcceptedSpiritLevelTransitionsUsePoseAndDeduplicatePlaceAndLiftCues()
    {
#if !UNITY_EDITOR
        Assert.Ignore("Loads the production PlayerNew prefab and shared audio settings through the Unity Editor.");
        yield break;
#else
        Assert.That(NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening, Is.True,
            "The focused spirit-level audio test requires the offline authority path.");
        GameObject playerPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/PlayerNew.prefab");
        Assert.That(playerPrefab, Is.Not.Null);
        player = Object.Instantiate(playerPrefab, new Vector3(100f, 20f, 100f), Quaternion.identity);
        Type spiritType = Type.GetType("PlayerSpiritLevelController, Assembly-CSharp");
        Type settingsType = Type.GetType("ToolSpecialActionAudioSettings, Assembly-CSharp");
        Assert.That(spiritType, Is.Not.Null);
        Assert.That(settingsType, Is.Not.Null);
        Component spiritController = player.GetComponent(spiritType);
        Assert.That(spiritController, Is.Not.Null);
        object settings = settingsType.GetMethod("Load", BindingFlags.Static | BindingFlags.Public).Invoke(null, null);
        Assert.That(settings, Is.Not.Null);
        Assert.That(settingsType.GetProperty("SpiritLevelPlace").GetValue(settings), Is.Not.Null);
        Assert.That(settingsType.GetProperty("SpiritLevelLift").GetValue(settings), Is.Not.Null);

        Invoke(spiritController, "ClearLocalMeasurement");
        Assert.That(CountNamedAudioObjects("Spirit Level Place Audio"), Is.Zero,
            "Stopping without an active measurement does not emit a lift cue.");
        Assert.That(CountNamedAudioObjects("Spirit Level Lift Audio"), Is.Zero);

        Vector3 firstPose = new(101f, 22f, 103f);
        Vector3 secondPose = new(105f, 22f, 103f);
        Invoke(spiritController, "ApplyAcceptedMeasurement", 581, 3, (sbyte)1, firstPose);
        Assert.That(CountNamedAudioObjects("Spirit Level Place Audio"), Is.EqualTo(1));
        AudioSource firstPlace = FindAudioObject("Spirit Level Place Audio");
        Assert.That(firstPlace.transform.position, Is.EqualTo(firstPose));

        Invoke(spiritController, "ApplyAcceptedMeasurement", 581, 3, (sbyte)-1, firstPose);
        Assert.That(CountNamedAudioObjects("Spirit Level Place Audio"), Is.EqualTo(1),
            "An identical accepted begin updates its view sign without replaying the placement cue.");
        Assert.That(CountNamedAudioObjects("Spirit Level Lift Audio"), Is.Zero);

        Invoke(spiritController, "ApplyAcceptedMeasurement", 581, 4, (sbyte)1, secondPose);
        Assert.That(CountNamedAudioObjects("Spirit Level Lift Audio"), Is.EqualTo(1),
            "Changing an active measurement point emits one lift at the previous accepted point.");
        Assert.That(FindAudioObject("Spirit Level Lift Audio").transform.position, Is.EqualTo(firstPose),
            "A removed point falls back to its last accepted measurement pose.");
        Assert.That(CountNamedAudioObjects("Spirit Level Place Audio"), Is.EqualTo(2));
        Assert.That(FindAudioObjectAtPosition("Spirit Level Place Audio", secondPose), Is.Not.SameAs(firstPlace));

        Invoke(spiritController, "ClearLocalMeasurement");
        Assert.That(CountNamedAudioObjects("Spirit Level Lift Audio"), Is.EqualTo(2));
        Assert.That(FindAudioObjectAtPosition("Spirit Level Lift Audio", secondPose), Is.Not.Null);
        Invoke(spiritController, "ClearLocalMeasurement");
        Assert.That(CountNamedAudioObjects("Spirit Level Lift Audio"), Is.EqualTo(2),
            "Duplicate stop requests do not emit another lift cue.");
        yield return null;
#endif
    }

    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        if (player != null) Object.Destroy(player);
        if (target != null) Object.Destroy(target);
        if (currentReelAudio != null) Object.Destroy(((AudioSource)currentReelAudio).gameObject);
        AudioSource[] sources = Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        foreach (AudioSource source in sources)
            if (source != null && (source.gameObject.name == "Rope Throw Audio"
                || source.gameObject.name == "Rope Latch Audio" || source.gameObject.name == "Rope Unclip Audio"
                || source.gameObject.name == "Spirit Level Place Audio" || source.gameObject.name == "Spirit Level Lift Audio"))
                Object.Destroy(source.gameObject);
        yield return null;
    }

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name, Instance).SetValue(target, value);

    private static object Invoke(object target, string name, params object[] arguments)
        => target.GetType().GetMethod(name, Instance).Invoke(target, arguments);

    private static AudioSource FindAudioObject(string name)
    {
        AudioSource[] sources = Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        foreach (AudioSource source in sources)
            if (source != null && source.gameObject.name == name) return source;
        return null;
    }

    private static int CountNamedAudioObjects(string name)
    {
        AudioSource[] sources = Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        int count = 0;
        foreach (AudioSource source in sources)
            if (source != null && source.gameObject.name == name) count++;
        return count;
    }

    private static AudioSource FindAudioObjectAtPosition(string name, Vector3 position)
    {
        AudioSource[] sources = Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        foreach (AudioSource source in sources)
            if (source != null && source.gameObject.name == name && source.transform.position == position) return source;
        return null;
    }
}
