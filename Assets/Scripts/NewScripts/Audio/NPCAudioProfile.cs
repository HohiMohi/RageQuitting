using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

public enum NPCAudioCue
{
    Notice,
    Hurt,
    MeleeSnap,
    LungeWhoosh,
    MeleeHit,
    MudballThrow,
    MudballSplash,
    Windup,
    ResourceHit,
    ResourceDestroy
}

[CreateAssetMenu(menuName = "Rage Quitting/Audio/NPC Audio Profile")]
public sealed class NPCAudioProfile : ScriptableObject
{
    private static readonly System.Random AudioRandom = new System.Random();
    [Serializable]
    private struct CueEntry
    {
        public NPCAudioCue cue;
        public List<AudioClip> clips;
        [Range(0f, 1f)] public float gain;
    }

    [SerializeField] private List<CueEntry> cues = new List<CueEntry>();
    [SerializeField] private FootstepAudioSettings footstepSettings;
    [SerializeField] private AudioMixerGroup outputMixer;
    [SerializeField, Min(0f)] private float footstepInterval = 0.38f;
    [SerializeField, Min(0.01f)] private float stepDistance = 0.65f;
    [SerializeField, Min(0f)] private float stepProbeDistance = 0.4f;
    [SerializeField, Min(0f)] private float stepGain = 0.7f;
    [SerializeField, Min(0.1f)] private float stepMinimumDistance = 1f;
    [SerializeField, Min(0.1f)] private float stepMaximumDistance = 8f;
    [SerializeField, Min(0.1f)] private float minimumDistance = 1.5f;
    [SerializeField, Min(0.1f)] private float maximumDistance = 14f;

    public FootstepAudioSettings FootstepSettings => footstepSettings;
    public AudioMixerGroup OutputMixer => outputMixer;
    public float FootstepInterval => Mathf.Max(0f, footstepInterval);
    public float StepDistance => Mathf.Max(0.01f, stepDistance);
    public float StepProbeDistance => Mathf.Max(0f, stepProbeDistance);
    public float StepGain => Mathf.Max(0f, stepGain);
    public float StepMinimumDistance => Mathf.Max(0.1f, stepMinimumDistance);
    public float StepMaximumDistance => Mathf.Max(StepMinimumDistance, stepMaximumDistance);
    public float MinimumDistance => Mathf.Max(0.1f, minimumDistance);
    public float MaximumDistance => Mathf.Max(MinimumDistance, maximumDistance);
    public static int NextRandomIndex() => AudioRandom.Next(int.MaxValue);

    public int ChooseClipIndex(NPCAudioCue cue, int randomIndex, out float gain)
    {
        gain = 0f;
        for (int i = 0; i < cues.Count; i++)
        {
            CueEntry entry = cues[i];
            if (entry.cue != cue || entry.clips == null) continue;
            gain = Mathf.Clamp01(entry.gain);
            int count = 0;
            for (int j = 0; j < entry.clips.Count; j++) if (entry.clips[j] != null) count++;
            if (count == 0) return -1;
            int pick = Mathf.Abs(randomIndex % count);
            int validIndex = 0;
            for (int j = 0; j < entry.clips.Count; j++)
            {
                if (entry.clips[j] == null) continue;
                if (pick-- == 0) return validIndex;
                validIndex++;
            }
            return -1;
        }
        return -1;
    }

    public AudioClip GetClip(NPCAudioCue cue, int validIndex)
    {
        for (int i = 0; i < cues.Count; i++)
        {
            CueEntry entry = cues[i];
            if (entry.cue != cue || entry.clips == null) continue;
            for (int j = 0; j < entry.clips.Count; j++)
                if (entry.clips[j] != null && validIndex-- == 0) return entry.clips[j];
            return null;
        }
        return null;
    }

    public float GetGain(NPCAudioCue cue)
    {
        for (int i = 0; i < cues.Count; i++)
            if (cues[i].cue == cue) return Mathf.Clamp01(cues[i].gain);
        return 0f;
    }
}
