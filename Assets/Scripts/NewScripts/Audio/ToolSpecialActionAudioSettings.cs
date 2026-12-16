using UnityEngine;
using UnityEngine.Audio;

[CreateAssetMenu(menuName = "Rage Quitting/Audio/Tool Special Action Audio Settings")]
public sealed class ToolSpecialActionAudioSettings : ScriptableObject
{
    private const string ResourcePath = "ToolSpecialActionAudioSettings";
    private static ToolSpecialActionAudioSettings cached;

    [SerializeField] private AudioMixerGroup toolsMixerGroup;
    [SerializeField] private AudioClip crowbarTensionLoop;
    [SerializeField] private AudioClip crowbarRemovalPop;
    [SerializeField] private AudioClip ropeThrow;
    [SerializeField] private AudioClip ropeLatch;
    [SerializeField] private AudioClip ropeReelLoop;
    [SerializeField] private AudioClip ropeUnclip;
    [SerializeField] private AudioClip spiritLevelPlace;
    [SerializeField] private AudioClip spiritLevelLift;
    [SerializeField, Range(0f, 1f)] private float crowbarTensionGain = 0.72f;
    [SerializeField, Range(0f, 1f)] private float crowbarRemovalGain = 1f;
    [SerializeField, Range(0f, 1f)] private float ropeThrowGain = 0.6f;
    [SerializeField, Range(0f, 1f)] private float ropeLatchGain = 0.9f;
    [SerializeField, Range(0f, 1f)] private float ropeReelGain = 0.65f;
    [SerializeField, Range(0f, 1f)] private float ropeUnclipGain = 0.9f;
    [SerializeField, Range(0f, 1f)] private float spiritLevelPlaceGain = 0.95f;
    [SerializeField, Range(0f, 1f)] private float spiritLevelLiftGain = 0.95f;
    [SerializeField, Min(0.1f)] private float minimumDistance = 1f;
    [SerializeField, Min(0.1f)] private float maximumDistance = 12f;

    public AudioMixerGroup ToolsMixerGroup => toolsMixerGroup;
    public AudioClip CrowbarTensionLoop => crowbarTensionLoop;
    public AudioClip CrowbarRemovalPop => crowbarRemovalPop;
    public AudioClip RopeThrow => ropeThrow;
    public AudioClip RopeLatch => ropeLatch;
    public AudioClip RopeReelLoop => ropeReelLoop;
    public AudioClip RopeUnclip => ropeUnclip;
    public AudioClip SpiritLevelPlace => spiritLevelPlace;
    public AudioClip SpiritLevelLift => spiritLevelLift;
    public float CrowbarTensionGain => Mathf.Clamp01(crowbarTensionGain);
    public float CrowbarRemovalGain => Mathf.Clamp01(crowbarRemovalGain);
    public float RopeThrowGain => Mathf.Clamp01(ropeThrowGain);
    public float RopeLatchGain => Mathf.Clamp01(ropeLatchGain);
    public float RopeReelGain => Mathf.Clamp01(ropeReelGain);
    public float RopeUnclipGain => Mathf.Clamp01(ropeUnclipGain);
    public float SpiritLevelPlaceGain => Mathf.Clamp01(spiritLevelPlaceGain);
    public float SpiritLevelLiftGain => Mathf.Clamp01(spiritLevelLiftGain);
    public float MinimumDistance => Mathf.Max(0.1f, minimumDistance);
    public float MaximumDistance => Mathf.Max(MinimumDistance + 0.1f, maximumDistance);

    public static ToolSpecialActionAudioSettings Load()
    {
        if (cached == null) cached = Resources.Load<ToolSpecialActionAudioSettings>(ResourcePath);
        return cached;
    }
}
