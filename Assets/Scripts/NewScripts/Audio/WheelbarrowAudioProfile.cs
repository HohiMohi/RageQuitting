using System;
using UnityEngine;
using UnityEngine.Audio;

public enum WheelbarrowAudioCue
{
    SolidLoad, SolidUnload, WetLoad, WetUnload, Tip, SolidSpill, Righting, PassengerBoard,
    PourStart, UiWarning, UiSuccess, ToolHit
}

[CreateAssetMenu(menuName = "Rage Quitting/Audio/Wheelbarrow Audio Profile")]
public sealed class WheelbarrowAudioProfile : ScriptableObject
{
    [Serializable]
    public sealed class Surface
    {
        public AudioClip[] rolling = Array.Empty<AudioClip>();
        public AudioClip[] dragging = Array.Empty<AudioClip>();
        public AudioClip[] wetCargo = Array.Empty<AudioClip>();
        public AudioClip[] solidCargo = Array.Empty<AudioClip>();
    }

    [SerializeField] private Surface defaultSurface = new Surface();
    [Serializable]
    private sealed class CueEntry
    {
        public WheelbarrowAudioCue cue;
        public AudioClip[] clips = Array.Empty<AudioClip>();
        [Range(0f, 1f)] public float gain = 0.8f;
    }

    [SerializeField] private CueEntry[] cues = Array.Empty<CueEntry>();
    [SerializeField] private AudioClip[] pouringLoop = Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 1f)] private float pouringGain = 0.7f;
    public AudioClip[] PouringLoop => pouringLoop;
    public float PouringGain => Mathf.Clamp01(pouringGain);
    [SerializeField] private AudioMixerGroup outputMixer;
    [SerializeField, Min(0.1f)] private float minimumDistance = 1.5f;
    [SerializeField, Min(0.1f)] private float maximumDistance = 16f;
    [SerializeField, Range(0f, 1f)] private float minimumGain = 0.15f;
    [SerializeField, Range(0f, 1f)] private float maximumGain = 0.8f;
    [SerializeField, Min(0.1f)] private float minimumPitch = 0.8f;
    [SerializeField, Min(0.1f)] private float maximumPitch = 1.2f;
    [SerializeField, Min(0.1f)] private float referenceSpeed = 4f;
    [SerializeField, Min(0f)] private float movementThreshold = 0.15f;
    [SerializeField, Min(0.1f)] private float minimumAccentInterval = 2f;
    [SerializeField, Min(0.1f)] private float maximumAccentInterval = 5f;

    // Future surface resolvers can select an entry here. Unknown surfaces use the default.
    public Surface ResolveSurface(Collider ground = null) => defaultSurface;
    public AudioClip[] GetCue(WheelbarrowAudioCue cue, out float gain)
    {
        if (cues != null)
            foreach (CueEntry entry in cues)
                if (entry != null && entry.cue == cue && HasClip(entry.clips))
                {
                    gain = Mathf.Clamp01(entry.gain);
                    return entry.clips;
                }
        if (cue == WheelbarrowAudioCue.PassengerBoard) return GetCue(WheelbarrowAudioCue.SolidLoad, out gain);
        gain = 0f;
        return null;
    }

    private static bool HasClip(AudioClip[] clips)
    {
        if (clips == null) return false;
        foreach (AudioClip clip in clips) if (clip != null) return true;
        return false;
    }
    public AudioMixerGroup OutputMixer => outputMixer;
    public float MinimumDistance => Mathf.Max(0.1f, minimumDistance);
    public float MaximumDistance => Mathf.Max(MinimumDistance, maximumDistance);
    public float MinimumGain => Mathf.Clamp01(minimumGain);
    public float MaximumGain => Mathf.Max(MinimumGain, Mathf.Clamp01(maximumGain));
    public float MinimumPitch => Mathf.Clamp(minimumPitch, 0.1f, 3f);
    public float MaximumPitch => Mathf.Max(MinimumPitch, Mathf.Clamp(maximumPitch, 0.1f, 3f));
    public float ReferenceSpeed => Mathf.Max(0.1f, referenceSpeed);
    public float MovementThreshold => Mathf.Max(0f, movementThreshold);
    public float MinimumAccentInterval => Mathf.Max(0.1f, minimumAccentInterval);
    public float MaximumAccentInterval => Mathf.Max(MinimumAccentInterval, maximumAccentInterval);
}
