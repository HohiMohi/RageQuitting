using UnityEngine;

[CreateAssetMenu(menuName = "RageQuitting/Audio/Carry Audio Profile")]
public sealed class CarryAudioProfile : ScriptableObject
{
    [SerializeField] private AudioClip pickupClip;
    [SerializeField] private AudioClip impactClip;
    [SerializeField] private AudioClip placementClip;
    [SerializeField] private ImpactSurfaceResolver surfaceResolver;
    [SerializeField] private AudioClip woodImpactClip;
    [SerializeField] private AudioClip soilImpactClip;
    [SerializeField] private AudioClip stoneImpactClip;
    [SerializeField, Range(0f, 1f)] private float pickupGain = 0.6f;
    [SerializeField, Range(0f, 1f)] private float impactMinGain = 0.25f;
    [SerializeField, Range(0f, 1f)] private float impactMaxGain = 0.9f;
    [SerializeField, Range(0f, 1f)] private float placementGain = 0.25f;
    [SerializeField, Min(0.01f)] private float impactMinSpeed = 0.7f;
    [SerializeField, Min(0.02f)] private float impactFullSpeed = 5f;
    [SerializeField, Min(0.01f)] private float minDistance = 1f;
    [SerializeField, Min(0.02f)] private float maxDistance = 12f;

    public bool HasImpactClips => impactClip != null || woodImpactClip != null || soilImpactClip != null || stoneImpactClip != null;

    public ActionImpactSurfaceType ResolveSurface(Collider collider, Vector3 point) =>
        surfaceResolver != null ? surfaceResolver.Resolve(collider, point) : ActionImpactSurfaceType.Default;

    public AudioClip GetImpactClip(ActionImpactSurfaceType surface)
    {
        AudioClip variant = surface switch
        {
            ActionImpactSurfaceType.Wood => woodImpactClip,
            ActionImpactSurfaceType.Soil => soilImpactClip,
            ActionImpactSurfaceType.Stone => stoneImpactClip,
            _ => null
        };
        return variant != null ? variant : impactClip;
    }

    public AudioClip PickupClip => pickupClip;
    public AudioClip ImpactClip => impactClip;
    public AudioClip PlacementClip => placementClip;
    public float PickupGain => pickupGain;
    public float ImpactMinGain => impactMinGain;
    public float ImpactMaxGain => impactMaxGain;
    public float PlacementGain => placementGain;
    public float ImpactMinSpeed => impactMinSpeed;
    public float ImpactFullSpeed => Mathf.Max(impactMinSpeed + 0.01f, impactFullSpeed);
    public float MinDistance => minDistance;
    public float MaxDistance => Mathf.Max(minDistance + 0.01f, maxDistance);

    public float GetImpactGain(float speed)
    {
        float strength = Mathf.InverseLerp(ImpactMinSpeed, ImpactFullSpeed, speed);
        return Mathf.Lerp(impactMinGain, impactMaxGain, strength);
    }
}


