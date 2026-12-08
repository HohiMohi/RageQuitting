using UnityEngine;

public class LookAtCamera : MonoBehaviour
{
    public enum FacingMode
    {
        LookAt,
        LookAtInverted,
        CameraForward,
        CameraForwardInverted
    }

    [SerializeField] private FacingMode mode;

    private void LateUpdate()
    {
        Camera camera = Camera.main;
        if (camera != null)
        {
            FaceCamera(transform, camera, mode);
        }
    }

    public static void FaceCamera(Transform target, Camera camera, FacingMode facingMode)
    {
        if (target == null || camera == null) return;
        switch (facingMode)
        {
            case FacingMode.LookAt:
                target.LookAt(camera.transform);
                break;
            case FacingMode.LookAtInverted:
                Vector3 directionToCamera = target.position - camera.transform.position;
                target.LookAt(target.position + directionToCamera);
                break;
            case FacingMode.CameraForward:
                target.forward = camera.transform.forward;
                break;
            case FacingMode.CameraForwardInverted:
                target.forward = -camera.transform.forward;
                break;
        }
    }
}
