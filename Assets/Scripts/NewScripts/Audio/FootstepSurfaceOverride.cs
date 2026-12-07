using UnityEngine;

[DisallowMultipleComponent]
public sealed class FootstepSurfaceOverride : MonoBehaviour
{
    [SerializeField] private FootstepSurfaceProfile profile;
    public FootstepSurfaceProfile Profile => profile;
}
