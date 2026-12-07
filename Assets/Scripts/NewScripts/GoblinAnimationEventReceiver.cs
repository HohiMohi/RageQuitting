using UnityEngine;

public class GoblinAnimationEventReceiver : MonoBehaviour
{
    private Animator animator;
    private PlayerFootstepAudio footsteps;

    protected void Awake()
    {
        animator = GetComponentInChildren<Animator>(true);
        footsteps = GetComponentInParent<PlayerFootstepAudio>();
    }

    protected void OnFootstep(AnimationEvent animationEvent)
    {
        if (footsteps == null) footsteps = GetComponentInParent<PlayerFootstepAudio>();
        if (animator == null) animator = GetComponentInChildren<Animator>(true);
        if (footsteps != null) footsteps.PlayRemoteAnimationFootstep(animationEvent, animator);
    }

    protected void OnFootstep()
    {
    }

    protected void OnLand(AnimationEvent animationEvent)
    {
    }

    protected void OnLand()
    {
    }
}
