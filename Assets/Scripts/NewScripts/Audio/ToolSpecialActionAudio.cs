using UnityEngine;

/// <summary>Presentation for confirmed, ongoing tool actions. Callers must only publish accepted transitions.</summary>
public static class ToolSpecialActionAudio
{
    public static void StartCrowbarTension(MountingNail nail)
    {
        if (nail == null || !nail.isActiveAndEnabled || !nail.gameObject.activeInHierarchy
            || nail.IsSpawned && !nail.IsClient || IsDedicatedServer()) return;
        ToolSpecialActionAudioSettings settings = ToolSpecialActionAudioSettings.Load();
        if (settings == null || settings.CrowbarTensionLoop == null) return;

        AudioSource source = nail.GetCrowbarExtractionAudioSource();
        StartLoop(source, settings.CrowbarTensionLoop, settings.CrowbarTensionGain);
    }

    public static void StopCrowbarTension(MountingNail nail)
    {
        if (nail == null) return;
        AudioSource source = nail.CrowbarExtractionAudioSource;
        StopLoop(source);
    }

    public static void PlayCrowbarRemovalPop(Vector3 position)
    {
        ToolSpecialActionAudioSettings settings = ToolSpecialActionAudioSettings.Load();
        if (settings != null) PlayOneShotAtPosition("Crowbar Removal Pop Audio", settings.CrowbarRemovalPop,
            position, settings.CrowbarRemovalGain);
    }

    public static void PlayRopeThrow(Vector3 position)
    {
        ToolSpecialActionAudioSettings settings = ToolSpecialActionAudioSettings.Load();
        if (settings != null) PlayOneShotAtPosition("Rope Throw Audio", settings.RopeThrow, position, settings.RopeThrowGain);
    }

    public static void PlayRopeLatch(Vector3 position)
    {
        ToolSpecialActionAudioSettings settings = ToolSpecialActionAudioSettings.Load();
        if (settings != null) PlayOneShotAtPosition("Rope Latch Audio", settings.RopeLatch, position, settings.RopeLatchGain);
    }

    public static void PlayRopeUnclip(Vector3 position)
    {
        ToolSpecialActionAudioSettings settings = ToolSpecialActionAudioSettings.Load();
        if (settings != null) PlayOneShotAtPosition("Rope Unclip Audio", settings.RopeUnclip, position, settings.RopeUnclipGain);
    }

    public static void PlaySpiritLevelPlace(Vector3 position)
    {
        ToolSpecialActionAudioSettings settings = ToolSpecialActionAudioSettings.Load();
        if (settings != null) PlayOneShotAtPosition("Spirit Level Place Audio", settings.SpiritLevelPlace,
            position, settings.SpiritLevelPlaceGain);
    }

    public static void PlaySpiritLevelLift(Vector3 position)
    {
        ToolSpecialActionAudioSettings settings = ToolSpecialActionAudioSettings.Load();
        if (settings != null) PlayOneShotAtPosition("Spirit Level Lift Audio", settings.SpiritLevelLift,
            position, settings.SpiritLevelLiftGain);
    }

    public static bool StartRopeReel(AudioSource source)
    {
        ToolSpecialActionAudioSettings settings = ToolSpecialActionAudioSettings.Load();
        return settings != null && StartLoop(source, settings.RopeReelLoop, settings.RopeReelGain);
    }

    private static bool StartLoop(AudioSource source, AudioClip clip, float gain)
    {
        ToolSpecialActionAudioSettings settings = ToolSpecialActionAudioSettings.Load();
        if (source == null || clip == null || settings == null || IsDedicatedServer()) return false;
        Configure3D(source, settings);
        source.clip = clip;
        source.volume = Mathf.Clamp01(gain);
        source.loop = true;
        if (!source.isPlaying) source.Play();
        return true;
    }

    public static void StopLoop(AudioSource source)
    {
        if (source == null) return;
        source.Stop();
        source.loop = false;
    }

    private static bool PlayOneShotAtPosition(string objectName, AudioClip clip, Vector3 position, float gain)
    {
        if (clip == null || IsDedicatedServer()) return false;
        ToolSpecialActionAudioSettings settings = ToolSpecialActionAudioSettings.Load();
        if (settings == null) return false;
        GameObject emitter = new(objectName);
        emitter.transform.position = position;
        AudioSource source = emitter.AddComponent<AudioSource>();
        Configure3D(source, settings);
        source.clip = clip;
        source.volume = Mathf.Clamp01(gain);
        source.loop = false;
        source.Play();
        Object.Destroy(emitter, clip.length + 0.25f);
        return true;
    }

    private static void Configure3D(AudioSource source, ToolSpecialActionAudioSettings settings)
    {
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = settings.MinimumDistance;
        source.maxDistance = settings.MaximumDistance;
        source.outputAudioMixerGroup = settings.ToolsMixerGroup;
    }

    private static bool IsDedicatedServer()
    {
#if UNITY_SERVER
        return true;
#else
        return false;
#endif
    }
}
