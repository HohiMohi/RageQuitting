using UnityEngine;

[CreateAssetMenu(menuName = "RageQuitting/Audio/Impact Surface Resolver")]
public sealed class ImpactSurfaceResolver : ScriptableObject
{
    [SerializeField] private FootstepAudioSettings footstepSettings;
    [SerializeField] private FootstepSurfaceProfile woodSurface;
    [SerializeField] private FootstepSurfaceProfile roadSurface;

    public ActionImpactSurfaceType Resolve(Collider collider, Vector3 point) =>
        Resolve(collider, point, footstepSettings, woodSurface, roadSurface, true);

    public static ActionImpactSurfaceType Resolve(Collider collider, Vector3 point,
        FootstepAudioSettings settings, FootstepSurfaceProfile wood, FootstepSurfaceProfile road, bool includeLooseSoil = false)
    {
        if (collider == null) return ActionImpactSurfaceType.Default;
        BaseResourceNew resource = collider.GetComponentInParent<BaseResourceNew>();
        BaseResourceSO resourceSettings = resource != null ? resource.GetBaseResourceSO() : null;
        if (resourceSettings != null) return resourceSettings.impactSurfaceType;
        IActionImpactSurfaceProvider provider = collider.GetComponentInParent<IActionImpactSurfaceProvider>();
        if (provider is Component component && component != null) return provider.ImpactSurfaceType;
        FootstepSurfaceOverride surfaceOverride = collider.GetComponentInParent<FootstepSurfaceOverride>();
        if (surfaceOverride != null && surfaceOverride.Profile != null)
            return MapProfile(surfaceOverride.Profile, settings, wood, road);
        if (includeLooseSoil && settings != null && settings.LooseSoil != null &&
            FoundationLooseSoilField.TryGetSiteForSupportCollider(collider, out BridgeConstructionSite site) &&
            site != null && site.ExcavationVolume != null && site.ExcavationVolume.LooseSoilField != null &&
            site.ExcavationVolume.LooseSoilField.TryGetImmersion(point + Vector3.up * 0.005f, out float immersion) &&
            immersion > 0f)
            return ActionImpactSurfaceType.Soil;
        if (settings != null && collider is TerrainCollider)
            return MapProfile(settings.Resolve(collider, point), settings, wood, road);
        return ActionImpactSurfaceType.Default;
    }

    private static ActionImpactSurfaceType MapProfile(FootstepSurfaceProfile profile,
        FootstepAudioSettings settings, FootstepSurfaceProfile wood, FootstepSurfaceProfile road)
    {
        if (profile == null) return ActionImpactSurfaceType.Default;
        if (profile == wood) return ActionImpactSurfaceType.Wood;
        if (profile == road) return ActionImpactSurfaceType.Stone;
        if (settings != null && (profile == settings.Soil || profile == settings.LooseSoil))
            return ActionImpactSurfaceType.Soil;
        return ActionImpactSurfaceType.Default;
    }
}





