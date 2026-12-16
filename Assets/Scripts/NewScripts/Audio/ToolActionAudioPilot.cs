using Unity.Netcode;
using UnityEngine;
using UnityEngine.Audio;

/// <summary>Audio cues for profiled tool actions.</summary>
[DisallowMultipleComponent]
public sealed class ToolActionAudioPilot : MonoBehaviour
{
    [SerializeField] private AudioMixerGroup toolsMixerGroup;
    [SerializeField, Range(0f, 1f)] private float whooshVolume = 0.8f;
    [SerializeField, Range(0f, 1f)] private float contactVolume = 0.9f;
    [SerializeField, Range(0f, 1f)] private float progressVolume = 0.75f;
    [SerializeField, Range(0f, 1f)] private float profiledToolWhooshVolume = 0.68f;
    [SerializeField, Range(0f, 1f)] private float profiledToolContactVolume = 0.48f;
    [SerializeField, Range(0f, 1f)] private float profiledToolProgressVolume = 0.9f;
    [SerializeField, Min(0f)] private float pitchVariation = 0.06f;
    [SerializeField] private AudioClip[] axeWhooshes;
    [SerializeField] private AudioClip[] hammerWhooshes;
    [SerializeField] private AudioClip[] pickaxeWhooshes;
    [SerializeField] private AudioClip[] shovelWhooshes;
    [SerializeField] private AudioClip[] wrenchWhooshes;
    [SerializeField] private AudioClip[] crowbarWhooshes;
    [SerializeField] private AudioClip[] woodContacts;
    [SerializeField] private AudioClip[] metalContacts;
    [SerializeField] private AudioClip[] stoneContacts;
    [SerializeField] private AudioClip[] soilContacts;
    [SerializeField] private AudioClip[] defaultContacts;
    [SerializeField] private AudioClip woodWorkAccent;
    [SerializeField] private AudioClip nailWorkAccent;
    [SerializeField] private AudioClip pickaxeWorkAccent;
    [SerializeField] private AudioClip shovelWorkAccent;
    [SerializeField] private AudioClip wrenchWorkAccent;

    private AudioSource ownerSource;
    private int lastAxeWhoosh = -1;
    private int lastHammerWhoosh = -1;
    private int lastPickaxeWhoosh = -1;
    private int lastShovelWhoosh = -1;
    private int lastWrenchWhoosh = -1;
    private int lastCrowbarWhoosh = -1;
    private int lastWoodContact = -1;
    private int lastMetalContact = -1;
    private int lastStoneContact = -1;
    private int lastSoilContact = -1;
    private int lastDefaultContact = -1;
    private readonly System.Random random = new System.Random();

    public bool IsConfiguredFor(EquippableItemSO item)
    {
        return item != null && IsConfiguredForType(item.itemType);
    }

    public bool IsConfiguredForType(EquippableItemType itemType)
    {
        if (!isActiveAndEnabled) return false;
        return itemType switch
        {
            EquippableItemType.Axe => HasAny(axeWhooshes) && HasAny(woodContacts) && HasAny(metalContacts)
                && woodWorkAccent != null,
            EquippableItemType.IndustrialHammer => HasAny(hammerWhooshes) && HasAny(woodContacts)
                && HasAny(metalContacts) && nailWorkAccent != null,
            EquippableItemType.Pickaxe => HasAny(pickaxeWhooshes) && HasAny(woodContacts)
                && HasAny(metalContacts) && HasAny(stoneContacts) && HasAny(soilContacts) && HasAny(defaultContacts)
                && pickaxeWorkAccent != null,
            EquippableItemType.Shovel => HasAny(shovelWhooshes) && HasAny(woodContacts)
                && HasAny(metalContacts) && HasAny(stoneContacts) && HasAny(soilContacts) && HasAny(defaultContacts)
                && shovelWorkAccent != null,
            EquippableItemType.Wrench => HasAny(wrenchWhooshes) && HasAny(woodContacts)
                && HasAny(metalContacts) && HasAny(stoneContacts) && HasAny(soilContacts) && HasAny(defaultContacts)
                && wrenchWorkAccent != null,
            EquippableItemType.Crowbar => HasAny(crowbarWhooshes) && HasAny(woodContacts)
                && HasAny(metalContacts) && HasAny(stoneContacts) && HasAny(soilContacts) && HasAny(defaultContacts),
            _ => false
        };
    }

    public bool PlayWhoosh(EquippableItemSO item)
    {
        if (!IsConfiguredFor(item)) return false;
        AudioClip clip = SelectWhoosh(item.itemType);
        if (clip == null) return false;
        EnsureOwnerSource();
        ownerSource.pitch = RandomPitch();
        ownerSource.PlayOneShot(clip, GetWhooshVolume(item.itemType));
        return true;
    }

    public bool PlayRemoteWhoosh(EquippableItemSO item, Vector3 position)
    {
        if (!IsConfiguredFor(item)) return false;
        AudioClip clip = SelectWhoosh(item.itemType);
        if (clip == null) return false;
        GameObject sourceObject = new GameObject("Tool Whoosh Audio");
        sourceObject.transform.position = position;
        AudioSource source = sourceObject.AddComponent<AudioSource>();
        Configure(source, 1f);
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 1f;
        source.maxDistance = 6f;
        float playbackPitch = RandomPitch();
        source.pitch = playbackPitch;
        source.PlayOneShot(clip, GetWhooshVolume(item.itemType));
        Destroy(sourceObject, clip.length / Mathf.Max(0.01f, playbackPitch) + 0.25f);
        return true;
    }

    public bool PlayContact(EquippableItemSO item, ActionImpactSurfaceType surfaceType, Vector3 position, bool progressed)
    {
        if (!IsConfiguredFor(item)) return false;
        if (surfaceType == ActionImpactSurfaceType.Flesh) return false;
        bool isWood = surfaceType == ActionImpactSurfaceType.Wood;
        AudioClip clip = SelectContact(surfaceType);
        if (clip == null) return false;
        GameObject sourceObject = new GameObject("Tool Contact Audio");
        sourceObject.transform.position = position;
        AudioSource source = sourceObject.AddComponent<AudioSource>();
        Configure(source, 1f);
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 1f;
        source.maxDistance = 12f;
        float playbackPitch = RandomPitch();
        source.pitch = playbackPitch;
        source.PlayOneShot(clip, IsStage3Tool(item.itemType) ? profiledToolContactVolume : contactVolume);

        AudioClip accent = progressed
            ? (item.itemType == EquippableItemType.Axe && isWood ? woodWorkAccent
                : item.itemType == EquippableItemType.IndustrialHammer && surfaceType == ActionImpactSurfaceType.Metal ? nailWorkAccent : null)
            : null;
        if (accent != null)
        {
            source.PlayOneShot(accent, progressVolume);
        }
        Destroy(sourceObject, Mathf.Max(clip.length, accent != null ? accent.length : 0f) / Mathf.Max(0.01f, playbackPitch) + 0.25f);
        return true;
    }

    public bool PlayProgressAccent(EquippableItemSO item, ActionImpactSurfaceType surfaceType, Vector3 position)
    {
        if (!IsConfiguredFor(item)) return false;
        AudioClip accent = item.itemType == EquippableItemType.Axe && surfaceType == ActionImpactSurfaceType.Wood
            ? woodWorkAccent
            : item.itemType == EquippableItemType.IndustrialHammer && surfaceType == ActionImpactSurfaceType.Metal
                ? nailWorkAccent
                : item.itemType == EquippableItemType.Pickaxe
                    && (surfaceType == ActionImpactSurfaceType.Stone || surfaceType == ActionImpactSurfaceType.Metal)
                    ? pickaxeWorkAccent
                    : item.itemType == EquippableItemType.Shovel && surfaceType == ActionImpactSurfaceType.Soil
                        ? shovelWorkAccent
                        : item.itemType == EquippableItemType.Wrench && surfaceType == ActionImpactSurfaceType.Metal
                            ? wrenchWorkAccent : null;
        if (accent == null) return false;
        GameObject sourceObject = new GameObject("Tool Progress Accent Audio");
        sourceObject.transform.position = position;
        AudioSource source = sourceObject.AddComponent<AudioSource>();
        Configure(source, 1f);
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 1f;
        source.maxDistance = 12f;
        float playbackPitch = RandomPitch();
        source.pitch = playbackPitch;
        source.PlayOneShot(accent, IsStage3Tool(item.itemType) ? profiledToolProgressVolume : progressVolume);
        Destroy(sourceObject, accent.length / Mathf.Max(0.01f, playbackPitch) + 0.25f);
        return true;
    }

    private void EnsureOwnerSource()
    {
        if (ownerSource == null)
        {
            ownerSource = gameObject.AddComponent<AudioSource>();
            Configure(ownerSource, 0f);
        }
    }

    private void Configure(AudioSource source, float spatialBlend)
    {
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = spatialBlend;
        source.outputAudioMixerGroup = toolsMixerGroup;
    }

    private float RandomPitch() => 1f + ((float)random.NextDouble() * 2f - 1f) * pitchVariation;
    private static bool IsStage3Tool(EquippableItemType itemType) =>
        itemType == EquippableItemType.Pickaxe || itemType == EquippableItemType.Shovel
        || itemType == EquippableItemType.Wrench || itemType == EquippableItemType.Crowbar;
    private float GetWhooshVolume(EquippableItemType itemType) =>
        IsStage3Tool(itemType) ? profiledToolWhooshVolume : whooshVolume;
    private AudioClip SelectWhoosh(EquippableItemType itemType) => itemType switch
    {
        EquippableItemType.Axe => Select(axeWhooshes, ref lastAxeWhoosh),
        EquippableItemType.IndustrialHammer => Select(hammerWhooshes, ref lastHammerWhoosh),
        EquippableItemType.Pickaxe => Select(pickaxeWhooshes, ref lastPickaxeWhoosh),
        EquippableItemType.Shovel => Select(shovelWhooshes, ref lastShovelWhoosh),
        EquippableItemType.Wrench => Select(wrenchWhooshes, ref lastWrenchWhoosh),
        EquippableItemType.Crowbar => Select(crowbarWhooshes, ref lastCrowbarWhoosh),
        _ => null
    };

    private AudioClip SelectContact(ActionImpactSurfaceType surfaceType) => surfaceType switch
    {
        ActionImpactSurfaceType.Wood => Select(woodContacts, ref lastWoodContact),
        ActionImpactSurfaceType.Metal => Select(metalContacts, ref lastMetalContact),
        ActionImpactSurfaceType.Stone => Select(stoneContacts, ref lastStoneContact),
        ActionImpactSurfaceType.Soil => Select(soilContacts, ref lastSoilContact),
        _ => Select(defaultContacts, ref lastDefaultContact)
    };
    private static bool HasAny(AudioClip[] clips)
    {
        if (clips == null) return false;
        for (int i = 0; i < clips.Length; i++) if (clips[i] != null) return true;
        return false;
    }

    private AudioClip Select(AudioClip[] clips, ref int previous)
    {
        if (clips == null || clips.Length == 0) return null;
        int validCount = 0;
        for (int i = 0; i < clips.Length; i++) if (clips[i] != null) validCount++;
        if (validCount == 0) return null;
        int selected = random.Next(validCount);
        if (validCount > 1 && selected == previous) selected = (selected + 1) % validCount;
        int index = -1;
        for (int i = 0; i < clips.Length; i++)
        {
            if (clips[i] == null) continue;
            if (++index == selected)
            {
                previous = selected;
                return clips[i];
            }
        }
        return null;
    }
}
