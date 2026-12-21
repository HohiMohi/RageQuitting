using Unity.Netcode;
using UnityEngine;
using System.Collections.Generic;

[DisallowMultipleComponent]
[RequireComponent(typeof(WheelbarrowController))]
public sealed class WheelbarrowAudioEmitter : MonoBehaviour
{
    public enum Loop { Silent, Rolling, Dragging }
    public enum CargoSound { None, Wet, Solid }

    [SerializeField] private WheelbarrowAudioProfile profile;
    private WheelbarrowController wheelbarrow;
    private AudioSource loopSource;
    private AudioSource accentSource;
    private AudioSource cueSource;
    private AudioSource pourSource;
    private AudioSource uiSource;
    private WheelbarrowPouringMinigame pourOwner;
    private bool pourClipResolved;
    private static readonly System.Random AudioRandom = new System.Random();
    private readonly Dictionary<WheelbarrowAudioCue, AudioClip> previousCues = new Dictionary<WheelbarrowAudioCue, AudioClip>();
    private Loop currentLoop;
    private AudioClip previousAccent;
    private float nextAccent;
    private bool tracking;
    private bool previousLocalAuthority;
    private uint previousEpoch;
    private CargoSound previousCargo;
    private int previousAmount;

    public static Loop ResolveLoop(WheelbarrowState state, bool grounded, bool towed, float planarSpeed, float threshold)
    {
        if (!grounded || !float.IsFinite(planarSpeed) || planarSpeed <= threshold) return Loop.Silent;
        if (state == WheelbarrowState.Free || state == WheelbarrowState.Driven) return Loop.Rolling;
        return state == WheelbarrowState.Tipped && towed ? Loop.Dragging : Loop.Silent;
    }

    public static CargoSound ResolveCargo(int concreteLoads, int resources, bool hardenedPassenger)
    {
        if (concreteLoads > 0) return hardenedPassenger ? CargoSound.Solid : CargoSound.Wet;
        return resources > 0 ? CargoSound.Solid : CargoSound.None;
    }

    public static float AccentInterval(float baseline, float speedRatio, int amount)
    {
        float load = Mathf.Clamp01(amount / 3f);
        return Mathf.Max(0.1f, baseline * Mathf.Lerp(1f, 0.6f, Mathf.Clamp01(speedRatio) * load));
    }

    public static AudioClip ChooseClip(AudioClip[] clips, AudioClip previous)
    {
        if (clips == null) return null;
        int alternatives = 0;
        AudioClip selected = null;
        foreach (AudioClip clip in clips)
        {
            if (clip == null || clip == previous) continue;
            if (AudioRandom.Next(++alternatives) == 0) selected = clip;
        }
        if (selected != null) return selected;
        foreach (AudioClip clip in clips) if (clip != null) return clip;
        return null;
    }

    private void Awake()
    {
        wheelbarrow = GetComponent<WheelbarrowController>();
    }

    public void PlayConfirmedCue(WheelbarrowAudioCue cue)
    {
        if (!CanPresent()) return;
        AudioClip[] clips = profile.GetCue(cue, out float gain);
        previousCues.TryGetValue(cue, out AudioClip previous);
        AudioClip clip = ChooseClip(clips, previous);
        if (clip == null) return;
        if (cueSource == null) cueSource = CreateSource("Wheelbarrow Cues");
        WheelbarrowPresentationController presentation = wheelbarrow.AudioPresentation;
        cueSource.transform.position = presentation != null && presentation.IsActive
            ? presentation.PresentedPosition : wheelbarrow.transform.position;
        cueSource.PlayOneShot(clip, gain);
        previousCues[cue] = clip;
    }

    public void PlayPourUiCue(WheelbarrowAudioCue cue)
    {
        if (cue != WheelbarrowAudioCue.UiWarning && cue != WheelbarrowAudioCue.UiSuccess) return;
        if (!CanPresent()) return;
        AudioClip clip = ChooseClip(profile.GetCue(cue, out float gain), null);
        if (clip == null) return;
        if (uiSource == null)
        {
            uiSource = CreateSource("Wheelbarrow Pour UI");
            uiSource.spatialBlend = 0f;
        }
        uiSource.PlayOneShot(clip, gain);
    }

    private bool CanPresent()
    {
        if (!isActiveAndEnabled || profile == null || wheelbarrow == null ||
            !wheelbarrow.isActiveAndEnabled || !wheelbarrow.AudioLifecycleActive) return false;
        NetworkManager manager = wheelbarrow.NetworkManager != null ? wheelbarrow.NetworkManager : NetworkManager.Singleton;
        return manager == null || !manager.IsListening ||
            wheelbarrow.IsSpawned && (!manager.IsServer || manager.IsClient);
    }

    public void SetPouringLoop(WheelbarrowPouringMinigame owner, bool active)
    {
        if (!active || Time.timeScale <= 0f || owner == null || !CanPresent())
        {
            StopPouringLoop(owner);
            return;
        }
        if (pourOwner != owner) StopPouringLoop(pourOwner);
        pourOwner = owner;
        if (pourSource == null) pourSource = CreateSource("Wheelbarrow Pour");
        if (!pourClipResolved)
        {
            pourSource.clip = ChooseClip(profile.PouringLoop, null);
            pourClipResolved = true;
            pourSource.loop = true;
            pourSource.volume = 0f;
            if (pourSource.clip != null) pourSource.Play();
        }
        WheelbarrowPresentationController presentation = wheelbarrow.AudioPresentation;
        pourSource.transform.position = presentation != null && presentation.IsActive
            ? presentation.PresentedPosition : wheelbarrow.transform.position;
        pourSource.volume = Mathf.MoveTowards(pourSource.volume, profile.PouringGain, Time.unscaledDeltaTime * 3f);
    }

    public void StopPouringLoop(WheelbarrowPouringMinigame owner)
    {
        if (pourOwner != owner) return;
        if (pourSource != null) pourSource.Stop();
        pourOwner = null;
        pourClipResolved = false;
    }

    private void LateUpdate()
    {
        NetworkManager manager = wheelbarrow != null && wheelbarrow.NetworkManager != null
            ? wheelbarrow.NetworkManager : NetworkManager.Singleton;
        if (Time.timeScale <= 0f || profile == null || wheelbarrow == null || !wheelbarrow.isActiveAndEnabled || !wheelbarrow.AudioLifecycleActive ||
            (manager != null && manager.IsListening && (manager.IsServer && !manager.IsClient || !wheelbarrow.IsSpawned)))
        {
            StopAudio();
            return;
        }

        bool local = wheelbarrow.HasLocalPhysicsAuthority;
        uint epoch = wheelbarrow.AuthorityEpoch;
        if (tracking && (local != previousLocalAuthority || epoch != previousEpoch)) StopMovementAudio();
        previousLocalAuthority = local;
        previousEpoch = epoch;
        Vector3 velocity;
        bool grounded, towed;
        Vector3 position;
        if (local)
        {
            velocity = wheelbarrow.AudioPhysicsVelocity;
            grounded = wheelbarrow.AudioGrounded;
            towed = wheelbarrow.IsRopeTowActive;
            position = wheelbarrow.transform.position;
        }
        else
        {
            WheelbarrowPresentationController presentation = wheelbarrow.AudioPresentation;
            if (presentation == null || !presentation.HasFreshMotion || presentation.ObservedEpoch != epoch)
            {
                StopMovementAudio();
                return;
            }
            velocity = presentation.ObservedVelocity;
            grounded = presentation.ObservedGrounded;
            towed = presentation.ObservedTowed;
            position = presentation.PresentedPosition;
        }

        float speed = Vector3.ProjectOnPlane(velocity, Vector3.up).magnitude;
        Loop loop = ResolveLoop(wheelbarrow.State, grounded, towed, speed, profile.MovementThreshold);
        if (loop == Loop.Silent)
        {
            StopMovementAudio();
            return;
        }
        WheelbarrowAudioProfile.Surface surface = profile.ResolveSurface();
        if (surface == null) { StopMovementAudio(); return; }
        EnsureSources();
        float ratio = Mathf.Clamp01(speed / profile.ReferenceSpeed);
        if (!tracking)
        {
            tracking = true;
            nextAccent = 0f;
        }
        loopSource.transform.position = position;
        accentSource.transform.position = position;
        if (loop != currentLoop)
        {
            loopSource.Stop();
            loopSource.clip = ChooseClip(loop == Loop.Rolling ? surface.rolling : surface.dragging, null);
            loopSource.loop = true;
            if (loopSource.clip != null) loopSource.Play();
            currentLoop = loop;
        }
        loopSource.volume = Mathf.Lerp(profile.MinimumGain, profile.MaximumGain, ratio);
        loopSource.pitch = Mathf.Lerp(profile.MinimumPitch, profile.MaximumPitch, ratio);

        int amount = wheelbarrow.ConcreteLoads > 0 ? 3 : wheelbarrow.CargoCount;
        CargoSound cargo = ResolveCargo(wheelbarrow.ConcreteLoads, wheelbarrow.CargoCount,
            wheelbarrow.HasHardenedPassengerConcrete);
        if (cargo != previousCargo || amount != previousAmount)
        {
            accentSource.Stop();
            nextAccent = 0f;
            previousCargo = cargo;
            previousAmount = amount;
        }
        if (cargo == CargoSound.None)
        {
            nextAccent = 0f;
            return;
        }
        if (nextAccent <= 0f) ScheduleAccent(ratio, amount);
        if (Time.unscaledTime < nextAccent) return;
        AudioClip clip = ChooseClip(cargo == CargoSound.Wet ? surface.wetCargo : surface.solidCargo, previousAccent);
        if (clip != null)
        {
            accentSource.pitch = Mathf.Lerp(profile.MinimumPitch, profile.MaximumPitch, ratio);
            accentSource.PlayOneShot(clip, Mathf.Lerp(profile.MinimumGain, profile.MaximumGain,
                ratio * Mathf.Clamp01(amount / 3f)));
            previousAccent = clip;
        }
        ScheduleAccent(ratio, amount);
    }

    private void ScheduleAccent(float ratio, int amount)
    {
        nextAccent = Time.unscaledTime + Mathf.Max(profile.MinimumAccentInterval, AccentInterval(
            Mathf.Lerp(profile.MinimumAccentInterval, profile.MaximumAccentInterval, (float)AudioRandom.NextDouble()), ratio, amount));
    }

    private void EnsureSources()
    {
        if (loopSource == null) loopSource = CreateSource("Wheelbarrow Loop");
        if (accentSource == null) accentSource = CreateSource("Wheelbarrow Cargo");
    }

    private AudioSource CreateSource(string sourceName)
    {
        GameObject child = new GameObject(sourceName);
        child.transform.SetParent(transform, false);
        AudioSource source = child.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.dopplerLevel = 0f;
        source.minDistance = profile.MinimumDistance;
        source.maxDistance = profile.MaximumDistance;
        source.outputAudioMixerGroup = profile.OutputMixer;
        return source;
    }

    public void StopAudio()
    {
        StopMovementAudio();
        if (cueSource != null) cueSource.Stop();
        if (pourSource != null) pourSource.Stop();
        if (uiSource != null) uiSource.Stop();
        pourOwner = null;
        previousCues.Clear();
    }

    private void StopMovementAudio()
    {
        if (loopSource != null) loopSource.Stop();
        if (accentSource != null) accentSource.Stop();
        currentLoop = Loop.Silent;
        tracking = false;
        nextAccent = 0f;
        previousAccent = null;
        previousCargo = CargoSound.None;
        previousAmount = 0;
    }

    private void OnDisable() => StopAudio();
    private void OnDestroy()
    {
        if (loopSource != null) Destroy(loopSource.gameObject);
        if (accentSource != null) Destroy(accentSource.gameObject);
        if (cueSource != null) Destroy(cueSource.gameObject);
        if (pourSource != null) Destroy(pourSource.gameObject);
        if (uiSource != null) Destroy(uiSource.gameObject);
    }
}
