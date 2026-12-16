using System.Collections;
using Unity.Netcode;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class CarryAudioEmitter : NetworkBehaviour
{
    private enum Cue : byte { Pickup, Impact, Placement }
    [SerializeField] private CarryAudioProfile profile;
    [SerializeField] private Rigidbody body;
    private bool impactPending;
    private Coroutine settleRoutine;

    private void Awake()
    {
        if (body == null && TryGetComponent(out Rigidbody attachedBody)) body = attachedBody;
    }

    public void PlayPickup()
    {
        CancelPendingImpact();
        if (profile == null || profile.PickupClip == null || !CanInitiate()) return;
        PlayCue(Cue.Pickup, transform.position, profile.PickupGain);
    }

    public void PlayPlacement(Vector3 position)
    {
        CancelPendingImpact();
        if (profile == null || profile.PlacementClip == null || !CanInitiate()) return;
        PlayCue(Cue.Placement, position, profile.PlacementGain);
    }

    public void ArmImpact()
    {
        if (!isActiveAndEnabled || !gameObject.activeInHierarchy || !CanInitiate() || profile == null || !profile.HasImpactClips) return;
        CancelPendingImpact();
        impactPending = true;
        settleRoutine = StartCoroutine(CancelIfSettled());
    }

    public void CancelPendingImpact()
    {
        impactPending = false;
        if (settleRoutine != null)
        {
            StopCoroutine(settleRoutine);
            settleRoutine = null;
        }
    }

    private bool CanInitiate()
    {
        NetworkManager manager = IsSpawned ? NetworkManager : NetworkManager.Singleton;
        if (manager == null || !manager.IsListening) return true;
        return IsSpawned && IsServer;
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!impactPending || collision == null || collision.collider == null || collision.contactCount == 0
            || profile == null || !CanInitiate()) return;
        float strongestSpeed = 0f;
        ContactPoint strongestContact = collision.GetContact(0);
        for (int i = 0; i < collision.contactCount; i++)
        {
            ContactPoint contact = collision.GetContact(i);
            float normalSpeed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, contact.normal));
            if (normalSpeed > strongestSpeed)
            {
                strongestSpeed = normalSpeed;
                strongestContact = contact;
            }
        }

        if (strongestSpeed < profile.ImpactMinSpeed) return;
        impactPending = false;
        if (settleRoutine != null) StopCoroutine(settleRoutine);
        settleRoutine = null;
        Collider other = strongestContact.otherCollider != null ? strongestContact.otherCollider : collision.collider;
        ActionImpactSurfaceType surface = profile.ResolveSurface(other, strongestContact.point);
        PlayCue(Cue.Impact, strongestContact.point, profile.GetImpactGain(strongestSpeed), surface);
    }

    private IEnumerator CancelIfSettled()
    {
        yield return new WaitForFixedUpdate();
        while (impactPending)
        {
            if (body == null || !body.gameObject.activeInHierarchy || body.IsSleeping())
            {
                CancelPendingImpact();
                yield break;
            }
            yield return new WaitForFixedUpdate();
        }
        settleRoutine = null;
    }

    private void PlayCue(Cue cue, Vector3 position, float gain, ActionImpactSurfaceType surface = ActionImpactSurfaceType.Default)
    {
        NetworkManager manager = IsSpawned ? NetworkManager : NetworkManager.Singleton;
        if (manager != null && manager.IsListening)
        {
            if (!IsSpawned || !IsServer) return;
            PlayCueRpc(cue, position, gain, surface);
            return;
        }
        PlayLocally(cue, position, gain, surface);
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PlayCueRpc(Cue cue, Vector3 position, float gain, ActionImpactSurfaceType surface)
    {
        PlayLocally(cue, position, gain, surface);
    }

    private void PlayLocally(Cue cue, Vector3 position, float gain, ActionImpactSurfaceType surface)
    {
        if (profile == null) return;
        AudioClip clip = cue == Cue.Pickup ? profile.PickupClip : cue == Cue.Impact ? profile.GetImpactClip(surface) : profile.PlacementClip;
        if (clip == null) return;
        GameObject sourceObject = new GameObject("Carry One Shot Audio");
        sourceObject.transform.position = position;
        AudioSource source = sourceObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = profile.MinDistance;
        source.maxDistance = profile.MaxDistance;
        source.volume = Mathf.Clamp01(gain);
        source.clip = clip;
        source.loop = false;
        source.Play();
        Destroy(sourceObject, clip.length + 0.25f);
    }

    private void OnDisable() => CancelPendingImpact();

    public override void OnNetworkDespawn() => CancelPendingImpact();
}


