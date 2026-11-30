using UnityEngine;

public class Billboard : MonoBehaviour
{
    private Transform cachedCameraTransform;

    private void LateUpdate()
    {
        Transform targetCamera = Player.Movement.CameraMovement.Instance != null
            ? Player.Movement.CameraMovement.Instance.transform
            : GetFallbackCameraTransform();

        if (targetCamera == null) return;

        transform.LookAt(targetCamera.position, -Vector3.up);
    }

    private Transform GetFallbackCameraTransform()
    {
        if (cachedCameraTransform == null)
        {
            Camera mainCamera = Camera.main;
            if (mainCamera != null)
            {
                cachedCameraTransform = mainCamera.transform;
            }
        }

        return cachedCameraTransform;
    }
}
