using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Rage Quitting/Audio/Footstep Audio Settings")]
public sealed class FootstepAudioSettings : ScriptableObject
{
    [Serializable]
    public struct TerrainProfileBinding
    {
        public TerrainLayer layer;
        public FootstepSurfaceProfile profile;
    }

    [SerializeField] private FootstepSurfaceProfile soil;
    [SerializeField] private FootstepSurfaceProfile water;
    [SerializeField] private FootstepSurfaceProfile looseSoil;
    [SerializeField] private List<TerrainProfileBinding> terrainProfiles = new List<TerrainProfileBinding>();
    [SerializeField] private List<AudioClip> mudClips = new List<AudioClip>();
    [SerializeField, Range(0.01f, 0.99f)] private float mudHighPacingThreshold = 0.5f;
    [SerializeField, Min(1)] private int stepsPerLowMudSound = 3;
    [SerializeField, Range(0f, 1f)] private float maximumMudGain = 0.55f;
    [SerializeField] private AnimationCurve mudGainByAmount = AnimationCurve.Linear(0f, 0f, 1f, 1f);
    [SerializeField] private AudioClip landingClip;
    [SerializeField, Min(0f)] private float landingGain = 0.85f;
    [SerializeField, Min(0f)] private float remoteMinimumDistance = 1f;
    [SerializeField, Min(0.1f)] private float remoteMaximumDistance = 12f;
    [SerializeField, Min(0.1f)] private float remoteMinimumStepInterval = 0.1f;

    public FootstepSurfaceProfile Soil => soil;
    public FootstepSurfaceProfile Water => water;
    public FootstepSurfaceProfile LooseSoil => looseSoil;
    public AudioClip LandingClip => landingClip;
    public float LandingGain => landingGain;
    public float RemoteMinimumDistance => remoteMinimumDistance;
    public float RemoteMaximumDistance => Mathf.Max(remoteMinimumDistance + 0.1f, remoteMaximumDistance);
    public float RemoteMinimumStepInterval => remoteMinimumStepInterval;
    public float MudHighPacingThreshold => Mathf.Clamp(mudHighPacingThreshold, 0.01f, 0.99f);
    public int StepsPerLowMudSound => Mathf.Max(1, stepsPerLowMudSound);

    public FootstepSurfaceProfile Resolve(Collider collider, Vector3 hitPoint) =>
        ResolveStep(collider, hitPoint, WaterExposureState.None);

    public FootstepSurfaceProfile ResolveStep(Collider collider, Vector3 hitPoint, WaterExposureState waterState)
    {
        if (collider != null && waterState == WaterExposureState.Wading && water != null
            && WaterBody.TryGetContaining(hitPoint + Vector3.up * 0.02f, out WaterBody waterBody)
            && hitPoint.y < waterBody.SurfaceHeight - 0.01f)
            return water;

        if (collider != null)
        {
            if (looseSoil != null
                && FoundationLooseSoilField.TryGetSiteForSupportCollider(collider, out BridgeConstructionSite site)
                && site != null && site.ExcavationVolume != null
                && site.ExcavationVolume.LooseSoilField != null
                && site.ExcavationVolume.LooseSoilField.TryGetImmersion(hitPoint + Vector3.up * 0.005f, out float immersion)
                && immersion > 0f)
                return looseSoil;

            FootstepSurfaceOverride explicitOverride = collider.GetComponentInParent<FootstepSurfaceOverride>();
            if (explicitOverride != null && explicitOverride.Profile != null) return explicitOverride.Profile;

            TerrainCollider terrainCollider = collider as TerrainCollider;
            if (terrainCollider != null && terrainCollider.terrainData != null)
            {
                TerrainData data = terrainCollider.terrainData;
                int dominantLayer = GetDominantTerrainLayer(data, terrainCollider.transform, hitPoint);
                TerrainLayer[] terrainLayers = data.terrainLayers;
                if (dominantLayer >= 0 && dominantLayer < terrainLayers.Length)
                {
                    TerrainLayer terrainLayer = terrainLayers[dominantLayer];
                    for (int i = 0; i < terrainProfiles.Count; i++)
                        if (terrainProfiles[i].layer == terrainLayer && terrainProfiles[i].profile != null)
                            return terrainProfiles[i].profile;
                    if (terrainLayer == null) return soil;
                }
            }
        }
        return soil;
    }

    public AudioClip ChooseMudClip(AudioClip previous, int randomIndex)
    {
        return Choose(mudClips, previous, randomIndex);
    }

    public float GetMudGain(float amount)
    {
        return maximumMudGain * (mudGainByAmount != null ? Mathf.Clamp01(mudGainByAmount.Evaluate(Mathf.Clamp01(amount))) : Mathf.Clamp01(amount));
    }

    private static int GetDominantTerrainLayer(TerrainData data, Transform terrainTransform, Vector3 point)
    {
        if (data.alphamapLayers == 0 || data.alphamapWidth == 0 || data.alphamapHeight == 0) return -1;
        Vector3 local = terrainTransform.InverseTransformPoint(point);
        int x = Mathf.Clamp(Mathf.RoundToInt(local.x / data.size.x * (data.alphamapWidth - 1)), 0, data.alphamapWidth - 1);
        int z = Mathf.Clamp(Mathf.RoundToInt(local.z / data.size.z * (data.alphamapHeight - 1)), 0, data.alphamapHeight - 1);
        float[,,] weights = data.GetAlphamaps(x, z, 1, 1);
        int best = 0;
        for (int i = 1; i < data.alphamapLayers; i++)
            if (weights[0, 0, i] > weights[0, 0, best]) best = i;
        return best;
    }

    private static AudioClip Choose(List<AudioClip> clips, AudioClip previous, int randomIndex)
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
