using Unity.Netcode;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class NPCAudioEmitter : NetworkBehaviour
{
    private static readonly RaycastHit[] GroundHits = new RaycastHit[12];
    [SerializeField] private NPCAudioProfile profile;
    [SerializeField] private AudioSource stepSource;
    [SerializeField] private AudioSource cueSource;
    [SerializeField] private AudioSource windupSource;
    private Vector3 previousPosition;
    private float travelled;
    private float nextStepAt;
    private float lastMovementAt;
    private AudioClip previousStep;
    private NPCAquaticLocomotionController aquatic;
    private NPCHealth health;

    public NPCAudioProfile Profile => profile;

    private void Awake()
    {
        if (profile != null)
        {
            ConfigureSource(ref stepSource, "NPC Steps");
            ConfigureSource(ref cueSource, "NPC Cues");
            ConfigureSource(ref windupSource, "NPC Windup");
        }
        TryGetComponent(out aquatic);
        TryGetComponent(out health);
        previousPosition = transform.position;
    }

    private void OnEnable()
    {
        if (health == null) TryGetComponent(out health);
        SubscribeToHealth();
    }

    private void OnDisable()
    {
        if (health != null) health.OnDamaged -= HandleDamaged;
        StopWindup();
        if (stepSource != null) stepSource.Stop();
        if (cueSource != null) cueSource.Stop();
        ResetStepTracking();
    }

    private void HandleDamaged(object sender, NPCHealth.DamageEventArgs eventArgs)
    {
        if (eventArgs == null || eventArgs.CurrentHealth <= 0f || eventArgs.CurrentHealth >= eventArgs.PreviousHealth || !IsAuthority()) return;
        PlayConfirmedCue(NPCAudioCue.Hurt);
    }

    private void Update()
    {
        if (profile == null || profile.FootstepSettings == null || !CanPresent())
        {
            ResetStepTracking();
            return;
        }

        Vector3 position = transform.position;
        Vector3 delta = position - previousPosition;
        previousPosition = position;
        if (delta.sqrMagnitude > 2.25f || aquatic != null && aquatic.IsSwimming)
        {
            ResetStepTracking();
            return;
        }
        delta.y = 0f;
        if (delta.sqrMagnitude < 0.000001f)
        {
            if (Time.time - lastMovementAt > 0.15f) travelled = 0f;
            return;
        }
        lastMovementAt = Time.time;
        travelled += delta.magnitude;
        if (Time.time < nextStepAt || travelled < profile.StepDistance) return;

        Vector3 origin = position + Vector3.up * 0.25f;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, GroundHits, 0.25f + profile.StepProbeDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        Collider ground = null;
        Vector3 point = default;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = GroundHits[i];
            if (hit.collider == null || hit.collider.transform.root == transform.root || hit.normal.y < 0.25f || hit.distance >= nearest) continue;
            nearest = hit.distance;
            ground = hit.collider;
            point = hit.point;
        }
        if (ground != null)
        {
            stepSource.volume = 1f;
            stepSource.outputAudioMixerGroup = profile.OutputMixer;
            stepSource.minDistance = profile.StepMinimumDistance;
            stepSource.maxDistance = profile.StepMaximumDistance;
            FootstepSurfaceProfile surface = profile.FootstepSettings.Resolve(ground, point);
            AudioClip clip = surface != null ? surface.ChooseClip(previousStep, NPCAudioProfile.NextRandomIndex()) : null;
            if (clip != null)
            {
                stepSource.transform.position = point;
                stepSource.PlayOneShot(clip, surface.BaseGain * profile.StepGain);
                previousStep = clip;
            }
        }
        travelled = 0f;
        nextStepAt = Time.time + profile.FootstepInterval;
    }

    public void PlayConfirmedCue(NPCAudioCue cue)
    {
        if (!isActiveAndEnabled || profile == null || !IsAuthority()) return;
        int selected = profile.ChooseClipIndex(cue, NPCAudioProfile.NextRandomIndex(), out float gain);
        if (selected < 0) return;
        if (IsSpawned && NetworkManager != null && NetworkManager.IsListening)
            ConfirmCueRpc((int)cue, selected, gain);
        else PlayCue(cue, selected, gain);
    }

    public void PlayConfirmedCueAtPoint(NPCAudioCue cue, Vector3 position)
    {
        if (!isActiveAndEnabled || profile == null || !IsAuthority()) return;
        int selected = profile.ChooseClipIndex(cue, NPCAudioProfile.NextRandomIndex(), out _);
        if (selected < 0) return;
        if (IsSpawned && NetworkManager != null && NetworkManager.IsListening)
            ConfirmCueAtPointRpc((int)cue, selected, position);
        else PlayAtPoint(profile, cue, position, selected);
    }

    public void BeginWindup()
    {
        if (!isActiveAndEnabled || profile == null || windupSource == null || !CanPresent()) return;
        StopWindup();
        int selected = profile.ChooseClipIndex(NPCAudioCue.Windup, 0, out float gain);
        AudioClip clip = profile.GetClip(NPCAudioCue.Windup, selected);
        if (clip == null) return;
        windupSource.volume = gain;
        windupSource.outputAudioMixerGroup = profile.OutputMixer;
        ConfigureDistance(windupSource, profile.MinimumDistance, profile.MaximumDistance);
        windupSource.clip = clip;
        windupSource.Play();
    }

    public void StopWindup()
    {
        if (windupSource != null) windupSource.Stop();
    }

    public static void PlayAtPoint(NPCAudioProfile sourceProfile, NPCAudioCue cue, Vector3 position, int selectedIndex)
    {
        if (sourceProfile == null || selectedIndex < 0) return;
        float gain = sourceProfile.GetGain(cue);
        AudioClip clip = sourceProfile.GetClip(cue, selectedIndex);
        if (clip == null) return;
        GameObject go = new GameObject("NPC Audio " + cue);
        go.transform.position = position;
        AudioSource source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = gain;
        ConfigureDistance(source, sourceProfile.MinimumDistance, sourceProfile.MaximumDistance);
        source.outputAudioMixerGroup = sourceProfile.OutputMixer;
        source.Play();
        Destroy(go, clip.length);
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void ConfirmCueRpc(int cue, int clipIndex, float gain)
    {
        PlayCue((NPCAudioCue)cue, clipIndex, gain);
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void ConfirmCueAtPointRpc(int cue, int clipIndex, Vector3 position)
    {
        if (!isActiveAndEnabled || profile == null || !CanPresent()) return;
        PlayAtPoint(profile, (NPCAudioCue)cue, position, clipIndex);
    }

    private void PlayCue(NPCAudioCue cue, int clipIndex, float gain)
    {
        if (!isActiveAndEnabled || profile == null || clipIndex < 0 || cueSource == null || !CanPresent()) return;
        AudioClip clip = profile.GetClip(cue, clipIndex);
        if (clip == null) return;
        cueSource.transform.position = transform.position;
        cueSource.volume = 1f;
        ConfigureDistance(cueSource, profile.MinimumDistance, profile.MaximumDistance);
        cueSource.outputAudioMixerGroup = profile.OutputMixer;
        cueSource.PlayOneShot(clip, gain);
    }

    private bool CanPresent()
    {
        NetworkManager manager = IsSpawned ? NetworkManager : Unity.Netcode.NetworkManager.Singleton;
        if (manager == null || !manager.IsListening) return true;
        return IsSpawned && manager.IsClient;
    }

    private bool IsAuthority()
    {
        NetworkManager manager = IsSpawned ? NetworkManager : Unity.Netcode.NetworkManager.Singleton;
        return manager == null || !manager.IsListening || IsSpawned && IsServer;
    }

    private void ResetStepTracking()
    {
        travelled = 0f;
        nextStepAt = 0f;
        previousPosition = transform.position;
    }

    private void SubscribeToHealth()
    {
        if (health == null) return;
        health.OnDamaged -= HandleDamaged;
        health.OnDamaged += HandleDamaged;
    }

    private void ConfigureSource(ref AudioSource source, string sourceName)
    {
        if (source == null)
        {
            GameObject go = new GameObject(sourceName);
            go.transform.SetParent(transform, false);
            source = go.AddComponent<AudioSource>();
        }
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.dopplerLevel = 0f;
        source.minDistance = 1.5f;
        source.maxDistance = 14f;
        source.playOnAwake = false;
        source.outputAudioMixerGroup = profile != null ? profile.OutputMixer : null;
    }

    private static void ConfigureDistance(AudioSource source, float minimum, float maximum)
    {
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.dopplerLevel = 0f;
        source.minDistance = minimum;
        source.maxDistance = maximum;
    }

    public override void OnNetworkDespawn()
    {
        if (health != null) health.OnDamaged -= HandleDamaged;
        StopWindup();
        if (stepSource != null) stepSource.Stop();
        if (cueSource != null) cueSource.Stop();
        ResetStepTracking();
        base.OnNetworkDespawn();
    }

    public override void OnNetworkSpawn()
    {
        if (health == null) TryGetComponent(out health);
        SubscribeToHealth();
        base.OnNetworkSpawn();
    }
}
