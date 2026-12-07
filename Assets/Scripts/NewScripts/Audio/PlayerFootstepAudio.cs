using StarterAssets;
using Unity.Netcode;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class PlayerFootstepAudio : MonoBehaviour
{
    private const float MinimumLandingAirTime = 0.12f;
    private const float MinimumRemoteTravelPerStep = 0.05f;
    private static readonly RaycastHit[] ContactHits = new RaycastHit[24];

    [SerializeField] private FootstepAudioSettings settings;
    [SerializeField] private AudioSource ownerAudioSource;
    [SerializeField] private AudioSource remoteAudioSource;
    [SerializeField, Min(0f)] private float remoteProbeDistance = 0.35f;

    private FirstPersonController firstPersonController;
    private PlayerTemporaryStatusController statuses;
    private NetworkObject networkObject;
    private PlayerHealth playerHealth;
    private DownedPlayerCarryable downedPlayerCarryable;
    private PlayerRopeConstraintController ropeConstraintController;
    private PlayerActionController actionController;
    private PlayerInteractionNew interaction;
    private SharedCarryPlayerVisualOverride sharedCarryOverride;
    private CarriedPlayerVisualOverride carriedOverride;
    private WheelbarrowPassengerVisualOverride wheelbarrowPassengerOverride;
    private Animator remoteAnimator;
    private CharacterController characterController;
    private AudioClip lastSurfaceClip;
    private AudioClip lastMudClip;
    private int lowMudStepCount;
    private bool skipNextOwnerFootstep;
    private float lastRemoteStepTime = float.NegativeInfinity;
    private Vector3 previousRemotePosition;
    private float remoteTravelSinceStep;
    private float remoteAirborneTime;
    private bool remotePositionInitialized;
    private bool remoteHadSupportSample;
    private bool remoteWasSupported;
    private bool remoteLandingThisFrame;
    private int remoteLandingFrame = -1;

    private bool IsOwnerPresentation => networkObject != null && networkObject.IsSpawned
        ? networkObject.IsOwner
        : NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening;
    private bool IsRemotePresentation => networkObject != null && networkObject.IsSpawned && !networkObject.IsOwner;

    private void Awake()
    {
        TryGetComponent(out firstPersonController);
        TryGetComponent(out statuses);
        TryGetComponent(out networkObject);
        TryGetComponent(out playerHealth);
        TryGetComponent(out downedPlayerCarryable);
        TryGetComponent(out ropeConstraintController);
        TryGetComponent(out actionController);
        TryGetComponent(out interaction);
        TryGetComponent(out sharedCarryOverride);
        TryGetComponent(out carriedOverride);
        TryGetComponent(out wheelbarrowPassengerOverride);
        TryGetComponent(out characterController);
        remoteAnimator = GetComponentInChildren<Animator>(true);
        TryGetComponent(out characterController);
        previousRemotePosition = transform.position;
        remotePositionInitialized = true;
        ConfigureSources();
    }

    private void OnEnable()
    {
        if (firstPersonController == null) TryGetComponent(out firstPersonController);
        if (firstPersonController != null)
        {
            firstPersonController.OnFootstep += HandleOwnerFootstep;
            firstPersonController.OnConfirmedGroundContact += HandleOwnerLanding;
        }
        if (statuses != null) statuses.StatusChanged += HandleStatusChanged;
    }

    private void OnDisable()
    {
        if (firstPersonController != null)
        {
            firstPersonController.OnFootstep -= HandleOwnerFootstep;
            firstPersonController.OnConfirmedGroundContact -= HandleOwnerLanding;
        }
        if (statuses != null) statuses.StatusChanged -= HandleStatusChanged;
        lowMudStepCount = 0;
        skipNextOwnerFootstep = false;
        lastRemoteStepTime = float.NegativeInfinity;
        ResetRemoteTracking();
    }

    private void Update()
    {
        remoteLandingThisFrame = false;
        if (!IsRemotePresentation || settings == null || IsPresentationExcluded() || !CanPlayOnThisPeer() || !IsListenerNearby())
        {
            ResetRemoteSupportTracking();
            return;
        }

        if (remoteAnimator == null) remoteAnimator = GetComponentInChildren<Animator>(true);
        if (remoteAnimator != null && remoteAnimator.cullingMode != AnimatorCullingMode.AlwaysAnimate)
            remoteAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        Vector3 position = transform.position;
        if (remotePositionInitialized)
        {
            Vector3 delta = position - previousRemotePosition;
            if (delta.sqrMagnitude > 2.25f)
            {
                remoteTravelSinceStep = 0f;
                remoteHadSupportSample = false;
                remoteWasSupported = false;
                remoteAirborneTime = 0f;
            }
            else
            {
                delta.y = 0f;
                remoteTravelSinceStep += delta.magnitude;
            }
        }
        previousRemotePosition = position;
        remotePositionInitialized = true;
        if (statuses == null || statuses.MudAmount <= 0f || statuses.MudAmount >= settings.MudHighPacingThreshold) lowMudStepCount = 0;

        Vector3 supportOrigin = GetBodyBottomOrigin();
        bool supported = TryGetGround(supportOrigin, 0.35f, out _, out Vector3 supportPoint);
        if (!supported)
        {
            if (remoteHadSupportSample && remoteWasSupported) remoteAirborneTime = 0f;
            else remoteAirborneTime += Time.deltaTime;
            remoteWasSupported = false;
            remoteHadSupportSample = true;
            remoteTravelSinceStep = 0f;
            return;
        }

        if (remoteHadSupportSample && !remoteWasSupported && remoteAirborneTime >= MinimumLandingAirTime)
        {
            PlayLanding(supportPoint);
            remoteLandingThisFrame = true;
            remoteLandingFrame = Time.frameCount;
            remoteTravelSinceStep = 0f;
        }
        remoteWasSupported = true;
        remoteHadSupportSample = true;
        remoteAirborneTime = 0f;
    }

    private void HandleStatusChanged(PlayerTemporaryStatusSnapshot _)
    {
        if (settings == null || statuses == null || statuses.MudAmount <= 0f || statuses.MudAmount >= settings.MudHighPacingThreshold)
            lowMudStepCount = 0;
    }

    private void HandleOwnerFootstep(object sender, FirstPersonController.FootstepEventArgs e)
    {
        if (!IsOwnerPresentation || !CanPlayOnThisPeer() || settings == null || e == null) return;
        if (skipNextOwnerFootstep)
        {
            skipNextOwnerFootstep = false;
            return;
        }
        skipNextOwnerFootstep = true;
        PlaySurface(e.GroundCollider, e.Position, ownerAudioSource);
    }

    private void HandleOwnerLanding(object sender, FirstPersonController.LandedEventArgs e)
    {
        if (!IsOwnerPresentation || !CanPlayOnThisPeer() || settings == null || e == null) return;
        PlayLanding(e.Position);
    }

    public void PlayRemoteAnimationFootstep(AnimationEvent animationEvent, Animator animator)
    {
        if (!isActiveAndEnabled || animationEvent == null || !animationEvent.isFiredByAnimator
            || settings == null || animator == null || remoteLandingThisFrame || Time.frameCount == remoteLandingFrame
            || (remoteHadSupportSample && !remoteWasSupported && remoteAirborneTime >= MinimumLandingAirTime)
            || !IsRemotePresentation || !CanPlayOnThisPeer() || !IsListenerNearby() || IsPresentationExcluded()
            || remoteTravelSinceStep < MinimumRemoteTravelPerStep) return;
        if (Time.unscaledTime - lastRemoteStepTime < settings.RemoteMinimumStepInterval) return;
        if (!TryGetDominantLocomotionClip(animator, out AnimationClip dominantClip)) return;
        if (animationEvent != null && animationEvent.animatorClipInfo.clip != null
            && animationEvent.animatorClipInfo.clip != dominantClip) return;

        int marker = animationEvent != null ? animationEvent.intParameter : 0;
        if (marker != 1 && marker != 2) return;
        Transform foot = animator.isHuman
            ? animator.GetBoneTransform(marker == 1 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot)
            : null;
        Vector3 origin = foot != null ? foot.position + Vector3.up * 0.08f : transform.position + Vector3.up * 0.15f;
        if (!TryGetGround(origin, Mathf.Max(0.12f, remoteProbeDistance), out RaycastHit hit, out Vector3 point)) return;

        lastRemoteStepTime = Time.unscaledTime;
        remoteTravelSinceStep = 0f;
        PlaySurface(hit.collider, point, remoteAudioSource);
    }

    public static bool TryAcceptMudStep(float amount, float highPacingThreshold, int stepsPerLowMudSound, ref int lowMudStepCount)
    {
        amount = float.IsNaN(amount) || float.IsInfinity(amount) ? 0f : Mathf.Clamp01(amount);
        highPacingThreshold = Mathf.Clamp(highPacingThreshold, 0.01f, 0.99f);
        stepsPerLowMudSound = Mathf.Max(1, stepsPerLowMudSound);
        if (amount <= 0f) { lowMudStepCount = 0; return false; }
        if (amount >= highPacingThreshold) { lowMudStepCount = 0; return true; }
        lowMudStepCount++;
        if (lowMudStepCount < stepsPerLowMudSound) return false;
        lowMudStepCount = 0;
        return true;
    }

    private void PlaySurface(Collider groundCollider, Vector3 point, AudioSource source)
    {
        if (settings == null || source == null) return;
        if (source == remoteAudioSource) source.transform.position = point;
        FootstepSurfaceProfile profile = settings.Resolve(groundCollider, point);
        AudioClip surfaceClip = profile != null ? profile.ChooseClip(lastSurfaceClip, Random.Range(0, 100000)) : null;
        if (surfaceClip != null)
        {
            source.PlayOneShot(surfaceClip, profile.BaseGain);
            lastSurfaceClip = surfaceClip;
        }

        float mudAmount = statuses != null ? statuses.MudAmount : 0f;
        if (!TryAcceptMudStep(mudAmount, settings.MudHighPacingThreshold, settings.StepsPerLowMudSound, ref lowMudStepCount)) return;
        AudioClip mudClip = settings.ChooseMudClip(lastMudClip, Random.Range(0, 100000));
        if (mudClip != null)
        {
            source.PlayOneShot(mudClip, settings.GetMudGain(mudAmount));
            lastMudClip = mudClip;
        }
    }

    private void PlayLanding(Vector3 point)
    {
        if (settings == null || settings.LandingClip == null) return;
        AudioSource source = IsOwnerPresentation ? ownerAudioSource : remoteAudioSource;
        if (source == null) return;
        if (!IsOwnerPresentation) source.transform.position = point;
        source.PlayOneShot(settings.LandingClip, settings.LandingGain);
    }

    private bool TryGetGround(Vector3 origin, float distance, out RaycastHit closestHit, out Vector3 point)
    {
        closestHit = default;
        point = origin + Vector3.down * distance;
        int mask = firstPersonController != null ? firstPersonController.GroundLayers.value : ~0;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, ContactHits, distance, mask, QueryTriggerInteraction.Ignore);
        float best = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = ContactHits[i];
            if (hit.collider == null || hit.normal.y < 0.35f || hit.collider.transform == transform
                || hit.collider.transform.IsChildOf(transform)) continue;
            if (hit.distance < best) { best = hit.distance; closestHit = hit; }
        }
        if (float.IsPositiveInfinity(best)) return false;
        point = closestHit.point;
        return true;
    }

    private static bool TryGetDominantLocomotionClip(Animator animator, out AnimationClip clip)
    {
        clip = null;
        AnimatorClipInfo[] current = animator.GetCurrentAnimatorClipInfo(0);
        AnimationClip dominant = null;
        float bestWeight = -1f;
        // Current-state clips are examined first, so exact transition ties prefer current.
        for (int i = 0; i < current.Length; i++)
            if (current[i].clip != null && current[i].weight > bestWeight) { bestWeight = current[i].weight; dominant = current[i].clip; }
        if (animator.IsInTransition(0))
        {
            AnimatorClipInfo[] next = animator.GetNextAnimatorClipInfo(0);
            for (int i = 0; i < next.Length; i++)
                if (next[i].clip != null && next[i].weight > bestWeight) { bestWeight = next[i].weight; dominant = next[i].clip; }
        }
        if (dominant == null || dominant.name.Contains("Land")
            || !(dominant.name.Contains("Walk_N") || dominant.name.Contains("Run_N") || dominant.name.Contains("Run_S"))) return false;
        clip = dominant;
        return true;
    }

    private bool IsPresentationExcluded()
    {
        Vector3 position;
        Quaternion rotation;
        return (playerHealth != null && playerHealth.IsDowned)
            || (downedPlayerCarryable != null && downedPlayerCarryable.IsCarried)
            || (ropeConstraintController != null && ropeConstraintController.IsSuspended)
            || (actionController != null && actionController.IsActionInProgress)
            || (interaction != null && (interaction.IsSharedCarryMovementActive || interaction.IsFlexibleSaplingInteractionActive))
            || (statuses != null && (statuses.BlocksMovement || statuses.IsTumbleweedCaptured))
            || (sharedCarryOverride != null && sharedCarryOverride.IsOverriding)
            || (carriedOverride != null && carriedOverride.TryGetPresentedPlayerPose(out position, out rotation))
            || (wheelbarrowPassengerOverride != null && wheelbarrowPassengerOverride.IsOverriding);
    }

    private Vector3 GetBodyBottomOrigin()
    {
        return characterController == null
            ? transform.position + Vector3.up * 0.12f
            : transform.TransformPoint(characterController.center + Vector3.down * (characterController.height * 0.5f) + Vector3.up * 0.12f);
    }

    private bool IsListenerNearby()
    {
        Camera listener = Camera.main;
        return listener == null || Vector3.Distance(listener.transform.position, transform.position) <= settings.RemoteMaximumDistance;
    }

    private bool CanPlayOnThisPeer() => NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening || NetworkManager.Singleton.IsClient;

    private void ResetRemoteSupportTracking()
    {
        remoteWasSupported = false;
        remoteHadSupportSample = false;
        remoteAirborneTime = 0f;
        remoteTravelSinceStep = 0f;
        previousRemotePosition = transform.position;
        remotePositionInitialized = true;
    }

    private void ResetRemoteTracking() => ResetRemoteSupportTracking();

    private void ConfigureSources()
    {
        if (ownerAudioSource == null) ownerAudioSource = CreateSource("Owner Footsteps");
        if (remoteAudioSource == null) remoteAudioSource = CreateSource("Remote Footsteps");
        if (ownerAudioSource != null) { ownerAudioSource.spatialBlend = 0f; ownerAudioSource.playOnAwake = false; }
        if (remoteAudioSource != null)
        {
            remoteAudioSource.spatialBlend = 1f;
            remoteAudioSource.rolloffMode = AudioRolloffMode.Linear;
            remoteAudioSource.minDistance = settings != null ? settings.RemoteMinimumDistance : 1f;
            remoteAudioSource.maxDistance = settings != null ? settings.RemoteMaximumDistance : 12f;
            remoteAudioSource.playOnAwake = false;
        }
    }

    private AudioSource CreateSource(string objectName)
    {
        GameObject sourceObject = new GameObject(objectName);
        sourceObject.transform.SetParent(transform, false);
        AudioSource source = sourceObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        return source;
    }
}
