using UnityEngine;
using UnityEngine.Audio;

/// <summary>Shared one-shot cues for inventory and dropped-tool interactions.</summary>
[CreateAssetMenu(menuName = "Rage Quitting/Audio/Tool Inventory Audio Settings")]
public sealed class ToolInventoryAudioSettings : ScriptableObject
{
    private const string ResourcePath = "ToolInventoryAudioSettings";
    private const float DefaultMinimumDropNormalSpeed = 0.7f;
    private static ToolInventoryAudioSettings cached;

    [SerializeField] private AudioMixerGroup toolsMixerGroup;
    [SerializeField] private AudioClip pickupClip;
    [SerializeField] private AudioClip equipClip;
    [SerializeField] private AudioClip woodDropClip;
    [SerializeField] private AudioClip metalDropClip;
    [SerializeField] private AudioClip groundDropClip;
    [SerializeField] private AudioClip soilDropClip;
    [SerializeField, Range(0f, 1f)] private float pickupGain = 0.8f;
    [SerializeField, Range(0f, 1f)] private float equipGain = 0.7f;
    [SerializeField, Range(0f, 1f)] private float dropGain = 0.7f;
    [SerializeField, Range(0f, 1f)] private float groundDropGain = 1f;
    [SerializeField, Range(0f, 1f)] private float soilDropGain = 0.95f;
    [SerializeField, Min(0.1f)] private float inventoryMinimumDistance = 1f;
    [SerializeField, Min(0.1f)] private float inventoryMaximumDistance = 8f;
    [SerializeField, Min(0.1f)] private float dropMinimumDistance = 1f;
    [SerializeField, Min(0.1f)] private float dropMaximumDistance = 12f;
    [SerializeField, Min(0f)] private float minimumDropNormalSpeed = DefaultMinimumDropNormalSpeed;
    [SerializeField] private FootstepAudioSettings footstepSettings;
    [SerializeField] private FootstepSurfaceProfile woodSurface;
    [SerializeField] private FootstepSurfaceProfile roadSurface;

    public enum Cue : byte { Pickup, Equip }
    public static float MinimumDropNormalSpeed
    {
        get
        {
            ToolInventoryAudioSettings settings = Load();
            return settings != null ? Mathf.Max(0f, settings.minimumDropNormalSpeed) : DefaultMinimumDropNormalSpeed;
        }
    }

    public static bool PlayPickup(Vector3 position) => Play(position, Cue.Pickup);
    public static bool PlayEquip(Vector3 position) => Play(position, Cue.Equip);
    public static bool PlayCue(Cue cue, Vector3 position) => Play(position, cue);

    public static ActionImpactSurfaceType ResolveDropSurface(Collider contactedCollider, Vector3 point)
    {
        ToolInventoryAudioSettings settings = Load();
        return settings == null ? ActionImpactSurfaceType.Default : ImpactSurfaceResolver.Resolve(contactedCollider, point, settings.footstepSettings, settings.woodSurface, settings.roadSurface);
    }

    public static bool PlayDrop(Vector3 position, ActionImpactSurfaceType surface)
    {
        ToolInventoryAudioSettings settings = Load();
        if (settings == null || IsDedicatedServer()) return false;
        (AudioClip clip, float gain) = surface switch
        {
            ActionImpactSurfaceType.Wood when settings.woodDropClip != null => (settings.woodDropClip, settings.dropGain),
            ActionImpactSurfaceType.Metal when settings.metalDropClip != null => (settings.metalDropClip, settings.dropGain),
            ActionImpactSurfaceType.Soil when settings.soilDropClip != null => (settings.soilDropClip, settings.soilDropGain),
            ActionImpactSurfaceType.Default or ActionImpactSurfaceType.Stone when settings.groundDropClip != null =>
                (settings.groundDropClip, settings.groundDropGain),
            _ => (ActionImpactEffectSpawner.GetFallbackClip(surface), settings.dropGain)
        };
        return settings.PlayOneShot(position, clip, gain,
            settings.dropMinimumDistance, settings.dropMaximumDistance);
    }

    private static bool Play(Vector3 position, Cue cue)
    {
        ToolInventoryAudioSettings settings = Load();
        if (settings == null || IsDedicatedServer()) return false;
        bool pickup = cue == Cue.Pickup;
        return settings.PlayOneShot(position, pickup ? settings.pickupClip : settings.equipClip,
            pickup ? settings.pickupGain : settings.equipGain,
            settings.inventoryMinimumDistance, settings.inventoryMaximumDistance);
    }

    private bool PlayOneShot(Vector3 position, AudioClip clip, float gain, float minDistance, float maxDistance)
    {
        if (clip == null) return false;
        GameObject sourceObject = new GameObject("Tool Inventory One Shot");
        sourceObject.transform.position = position;
        AudioSource source = sourceObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = Mathf.Max(0.1f, minDistance);
        source.maxDistance = Mathf.Max(source.minDistance + 0.1f, maxDistance);
        source.outputAudioMixerGroup = toolsMixerGroup;
        source.clip = clip;
        source.volume = Mathf.Clamp01(gain);
        source.Play();
        Destroy(sourceObject, clip.length + 0.25f);
        return true;
    }

    private static ToolInventoryAudioSettings Load()
    {
        if (cached == null) cached = Resources.Load<ToolInventoryAudioSettings>(ResourcePath);
        return cached;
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

