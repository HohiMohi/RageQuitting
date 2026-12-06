using UnityEngine;

public enum EquippableActionPhase
{
    None,
    WindUp,
    Strike,
    ImpactFreeze,
    Recovery
}

[CreateAssetMenu(fileName = "EquippableActionProfile", menuName = "Scriptable Objects/Equippable Action Profile")]
public class EquippableActionProfileSO : ScriptableObject
{
    [Header("Timing")]
    [Min(0f)] public float windUpDuration = 0.15f;
    [Min(0f)] public float strikeDuration = 0.12f;
    [Min(0f)] public float impactFreezeDuration = 0.03f;
    [Min(0f)] public float recoveryDuration = 0.25f;

    [Header("Tool pose")]
    public Vector3 toolWindUpPositionOffset;
    public Vector3 toolWindUpEulerOffset;
    public Vector3 toolImpactPositionOffset;
    public Vector3 toolImpactEulerOffset;
    public Vector3 rightArmWindUpEulerOffset;
    public Vector3 rightArmImpactEulerOffset;
    [Range(0f, 1f)] public float leftArmActionWeight = 0.35f;

    [Header("Profiled swing presentation")]
    public bool useProfiledSwingPresentation;
    public AnimationCurve windUpEaseOut = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 1f));
    public AnimationCurve strikeAcceleration = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 1f));
    public AnimationCurve recoveryEaseOut = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 1f));
    [Range(0f, 1f)] public float hitReboundFraction = 0.03f;
    [Range(0f, 1f)] public float missFollowThroughFraction = 0.08f;

    [Header("Movement and camera")]
    [Range(0f, 1f)] public float movementMultiplierDuringAction = 0.9f;
    public Vector3 cameraKickPosition;
    public Vector3 cameraKickEuler;
    [Min(0.01f)] public float cameraKickRecoveryDuration = 0.12f;
    [Min(0f)] public float impactFeedbackStrength = 1f;

    [Header("Crowbar extraction")]
    [Min(0.01f)] public float crowbarExtractionDuration = 1.5f;

    [Header("Audio")]
    public AudioClip swingClip;
    [Range(0f, 1f)] public float swingVolume = 0.6f;
    [Range(0.25f, 2f)] public float swingPitch = 1f;

    public float GetPhaseDuration(EquippableActionPhase phase)
    {
        return phase switch
        {
            EquippableActionPhase.WindUp => Mathf.Max(0f, windUpDuration),
            EquippableActionPhase.Strike => Mathf.Max(0f, strikeDuration),
            EquippableActionPhase.ImpactFreeze => Mathf.Max(0f, impactFreezeDuration),
            EquippableActionPhase.Recovery => Mathf.Max(0f, recoveryDuration),
            _ => 0f
        };
    }

    public static float EvaluateNormalizedCurve(AnimationCurve curve, float normalizedTime)
    {
        float time = Mathf.Clamp01(normalizedTime);
        return curve == null || curve.length == 0 ? time : Mathf.Clamp01(curve.Evaluate(time));
    }
}
