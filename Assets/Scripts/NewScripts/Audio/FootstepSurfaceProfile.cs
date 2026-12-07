using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Rage Quitting/Audio/Footstep Surface Profile")]
public sealed class FootstepSurfaceProfile : ScriptableObject
{
    [SerializeField] private List<AudioClip> clips = new List<AudioClip>();
    [SerializeField, Range(0f, 1f)] private float baseGain = 0.8f;

    public IReadOnlyList<AudioClip> Clips => clips;
    public float BaseGain => Mathf.Clamp01(baseGain);

    public AudioClip ChooseClip(AudioClip previous, int randomIndex)
    {
        if (clips == null || clips.Count == 0) return null;
        bool hasAlternative = false;
        int validCount = 0;
        for (int i = 0; i < clips.Count; i++)
            if (clips[i] != null && clips[i] != previous) { hasAlternative = true; validCount++; }
        if (!hasAlternative)
            for (int i = 0; i < clips.Count; i++) if (clips[i] != null) validCount++;
        if (validCount == 0) return null;
        int choice = Mathf.Abs(randomIndex % validCount);
        for (int i = 0; i < clips.Count; i++)
        {
            AudioClip clip = clips[i];
            if (clip == null || hasAlternative && clip == previous) continue;
            if (choice-- == 0) return clip;
        }
        return null;
    }
}
